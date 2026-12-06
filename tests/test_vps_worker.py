"""Security, validation, and end-to-end HTTP round-trip tests for the VPS telemetry proxy worker."""

import http.server
import json
import threading
import urllib.error
import urllib.request
from pathlib import Path
from unittest.mock import MagicMock, patch

from deploy.vps_telemetry_worker.worker import (
    GeoIPResolver,
    SlidingWindowRateLimiter,
    WorkerConfig,
    load_env_file,
    make_handler_class,
    parse_policy_client_info,
    resolve_neon_target,
    validate_rpc_sql,
)
from universal_downloader.telemetry import push_heartbeat_to_neon


def test_validate_rpc_sql_allows_valid_rpcs():
    ok, fn = validate_rpc_sql(
        "SELECT record_device_heartbeat('550e8400-e29b-41d4-a716-446655440000'::UUID, 'Desktop PC', 'Windows 11', 'O''Reilly PC', '5.2.0', 'en_US', 'UTC', 16, 'AMD64', 32.0, '1920x1080', 'Connected', NULL);"
    )
    assert ok is True
    assert fn == "record_device_heartbeat"

    ok2, fn2 = validate_rpc_sql(
        "SELECT record_crash_report('550e8400-e29b-41d4-a716-446655440000'::UUID, '5.2.0', 'Desktop', 'Win11', 'Err', 'msg', 'trace');"
    )
    assert ok2 is True
    assert fn2 == "record_crash_report"

    ok3, fn3 = validate_rpc_sql("SELECT delete_device_telemetry('550e8400-e29b-41d4-a716-446655440000'::UUID);")
    assert ok3 is True
    assert fn3 == "delete_device_telemetry"

    ok4, fn4 = validate_rpc_sql("SELECT get_version_policy()")
    assert ok4 is True
    assert fn4 == "get_version_policy"

    ok5, fn5 = validate_rpc_sql(
        "SELECT record_extractor_stat('550e8400-e29b-41d4-a716-446655440000'::UUID, 'youtube', 1, 'shrink_studio');"
    )
    assert ok5 is True
    assert fn5 == "record_extractor_stat"


def test_validate_rpc_sql_blocks_injection_and_unauthorized_queries():
    malicious = [
        "SELECT * FROM device_installs;",
        "DROP TABLE device_installs;",
        "SELECT record_device_heartbeat('550e8400-e29b-41d4-a716-446655440000'::UUID); DROP TABLE device_installs;",
        "SELECT record_device_heartbeat((SELECT current_user), 'Desktop PC');",
        "SELECT pg_sleep(10);",
        "SELECT get_version_policy(1);",
        "SELECT record_device_heartbeat('abc' || 'def');",
        "SELECT update_device_geo('550e8400-e29b-41d4-a716-446655440000'::UUID, 'US');",
        "SELECT record_policy_check('5.2.1', 'CLI', 'US', 999);",
        "",
    ]
    for query in malicious:
        ok, _ = validate_rpc_sql(query)
        assert ok is False, f"Expected SQL to be blocked: {query!r}"


def test_resolve_neon_target_and_load_env(tmp_path: Path):
    env_file = tmp_path / ".env"
    env_file.write_text("# comment\nNEON_DATABASE_URL='postgresql://u:p@ep-vps.neon.tech/neondb?sslmode=require'\nPORT=8787\n", encoding="utf-8")
    loaded = load_env_file(env_file)
    assert loaded["PORT"] == "8787"
    target, headers = resolve_neon_target(loaded["NEON_DATABASE_URL"])
    assert target == "https://ep-vps.neon.tech/sql"
    assert headers["Neon-Connection-String"] == loaded["NEON_DATABASE_URL"]


def test_rate_limiter_enforces_limit():
    rl = SlidingWindowRateLimiter(max_requests=2, window_seconds=60.0)
    assert rl.allow("1.2.3.4") is True
    assert rl.allow("1.2.3.4") is True
    assert rl.allow("1.2.3.4") is False
    assert rl.allow("5.6.7.8") is True


def test_live_http_proxy_roundtrip_and_security(monkeypatch):
    # Ensure sandbox proxy env vars do not intercept loopback 127.0.0.1 HTTP calls
    for proxy_key in ("HTTP_PROXY", "http_proxy", "HTTPS_PROXY", "https_proxy", "ALL_PROXY", "all_proxy"):
        monkeypatch.delenv(proxy_key, raising=False)
    monkeypatch.setenv("NO_PROXY", "127.0.0.1,localhost")

    cfg = WorkerConfig(
        neon_database_url="postgresql://owner:secret@ep-mock.aws.neon.tech/neondb?sslmode=require",
        rate_limit_per_min=50,
    )
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), make_handler_class(cfg))
    port = server.server_address[1]
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))

    try:
        # 1. Health endpoint
        with opener.open(f"http://127.0.0.1:{port}/health", timeout=5) as resp:
            assert resp.status == 200
            health = json.loads(resp.read().decode("utf-8"))
            assert health["status"] == "ok"
            assert health["neon_configured"] is True

        # 2. Malicious SQL rejected with 403 before touching upstream Neon
        bad_req = urllib.request.Request(
            f"http://127.0.0.1:{port}/sql",
            data=json.dumps({"query": "SELECT * FROM device_installs;"}).encode("utf-8"),
            headers={"Content-Type": "application/json"},
            method="POST",
        )
        try:
            opener.open(bad_req, timeout=5)
            assert False, "Expected HTTPError 403"
        except urllib.error.HTTPError as err:
            assert err.code == 403

        # 3. Real telemetry heartbeat client push succeeds through local proxy
        with patch.object(cfg, "execute_upstream_sql", return_value=(200, b'{"rows":[{"ok":true}]}')) as mock_fwd, \
             patch("urllib.request.urlopen", side_effect=opener.open):
            pushed = push_heartbeat_to_neon(
                f"http://127.0.0.1:{port}/sql",
                None,
                {
                    "install_id": "550e8400-e29b-41d4-a716-446655440000",
                    "device_type": "Desktop PC",
                    "os_name": "Windows 11",
                    "device_model": "PC",
                    "app_version": "5.2.0",
                    "locale": "en_US",
                    "timezone": "UTC",
                    "cpu_cores": 8,
                    "cpu_arch": "x86_64",
                    "total_ram_gb": 16.0,
                    "screen_res": "1920x1080",
                    "connection_type": "Connected",
                },
            )
            assert pushed is True
            assert mock_fwd.call_count == 1
    finally:
        server.shutdown()
        server.server_close()


def test_geoip_headers_and_policy_check_tracking(monkeypatch):
    for proxy_key in ("HTTP_PROXY", "http_proxy", "HTTPS_PROXY", "https_proxy", "ALL_PROXY", "all_proxy"):
        monkeypatch.delenv(proxy_key, raising=False)
    monkeypatch.setenv("NO_PROXY", "127.0.0.1,localhost")

    geo = GeoIPResolver()
    assert geo.lookup({"CF-IPCountry": "eg", "X-Geo-Region": "Cairo"}, "127.0.0.1") == ("EG", "Cairo")
    assert geo.lookup({"CF-IPCountry": "XX"}, "127.0.0.1") == (None, None)
    assert parse_policy_client_info("ver=5.2.1&surface=Desktop+MSI", "") == ("5.2.1", "Desktop MSI")
    assert parse_policy_client_info("", "UniversalDownloader-Android/5.2.1") == ("5.2.1", "Android")

    cfg = WorkerConfig(
        neon_database_url="postgresql://owner:secret@ep-mock.aws.neon.tech/neondb?sslmode=require",
        policy_flush_interval=3600.0,
    )
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), make_handler_class(cfg))
    port = server.server_address[1]
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))

    executed_queries = []

    def fake_upstream(sql: str):
        executed_queries.append(sql)
        if "get_version_policy" in sql:
            return 200, json.dumps({"rows": [{"policy": {"latest_version": "5.2.1"}}]}).encode("utf-8")
        return 200, b'{"rows":[{"ok":true}]}'

    try:
        with patch.object(cfg, "execute_upstream_sql", side_effect=fake_upstream):
            req = urllib.request.Request(
                f"http://127.0.0.1:{port}/version-policy?ver=5.2.1&surface=CLI",
                headers={"CF-IPCountry": "EG"},
                method="GET",
            )
            with opener.open(req, timeout=5) as resp:
                assert resp.status == 200
                body = json.loads(resp.read().decode("utf-8"))
                assert body["latest_version"] == "5.2.1"

            flushed = cfg.flush_policy_checks()
            assert flushed == 1
            assert any("SELECT record_policy_check('5.2.1', 'CLI', 'EG', 1);" in q for q in executed_queries)

            hb_req = urllib.request.Request(
                f"http://127.0.0.1:{port}/sql",
                data=json.dumps({
                    "query": "SELECT record_device_heartbeat('550e8400-e29b-41d4-a716-446655440000'::UUID, 'Android', 'Android 15', 'Pixel 9', '5.2.1');"
                }).encode("utf-8"),
                headers={
                    "Content-Type": "application/json",
                    "X-Geo-Country": "DE",
                    "X-Geo-Region": "Berlin",
                },
                method="POST",
            )
            with opener.open(hb_req, timeout=5) as resp:
                assert resp.status == 200

            import time
            deadline = time.monotonic() + 2.0
            while time.monotonic() < deadline and not any("update_device_geo" in q for q in executed_queries):
                time.sleep(0.05)
            assert any(
                "SELECT update_device_geo('550e8400-e29b-41d4-a716-446655440000'::UUID, 'DE', 'Berlin');" in q
                for q in executed_queries
            )
    finally:
        server.shutdown()
        server.server_close()


def test_worker_auto_syncs_latest_version_from_published_github_release():
    from deploy.vps_telemetry_worker.worker import WorkerConfig, fetch_latest_published_github_version

    # 1. Verify redirect Location parsing for published GitHub tag URLs
    mock_exc = urllib.error.HTTPError(
        url="https://github.com/Antony-Gh/Universal-Donwloader/releases/latest",
        code=302,
        msg="Found",
        hdrs={"Location": "https://github.com/Antony-Gh/Universal-Donwloader/releases/tag/v5.4.0"},
        fp=None,
    )
    mock_opener = MagicMock()
    mock_opener.open.side_effect = mock_exc
    with patch("deploy.vps_telemetry_worker.worker.urllib.request.build_opener", return_value=mock_opener):
        assert fetch_latest_published_github_version("Antony-Gh/Universal-Donwloader") == "5.4.0"

    # 2. When Neon DB is still at 5.3.0 but GitHub release is v5.4.0, get_cached_policy upgrades both response and DB
    cfg = WorkerConfig(
        neon_database_url="postgresql://owner:secret@ep-mock.aws.neon.tech/neondb?sslmode=require",
        github_repo="Antony-Gh/Universal-Donwloader",
    )
    queries: list[str] = []

    def fake_sql(sql: str):
        queries.append(sql)
        if "get_version_policy" in sql:
            return 200, json.dumps(
                {
                    "rows": [
                        {
                            "policy": {
                                "min_supported_version": "5.2.0",
                                "latest_version": "5.3.0",
                                "sunset_message": "Please update to v5.3.0+ to continue downloading media.",
                            }
                        }
                    ]
                }
            ).encode("utf-8")
        return 200, b'{"rows":[]}'

    with (
        patch.object(cfg, "execute_upstream_sql", side_effect=fake_sql),
        patch("deploy.vps_telemetry_worker.worker.fetch_latest_published_github_version", return_value="5.4.0"),
    ):
        status, raw = cfg.get_cached_policy()
        assert status == 200
        policy = json.loads(raw.decode("utf-8"))
        assert policy["latest_version"] == "5.4.0"
        assert "v5.4.0+" in policy["sunset_message"]

        import time
        deadline = time.monotonic() + 2.0
        while time.monotonic() < deadline and not any("UPDATE app_version_policy" in q for q in queries):
            time.sleep(0.05)
        assert any("SET latest_version = '5.4.0'" in q for q in queries)
