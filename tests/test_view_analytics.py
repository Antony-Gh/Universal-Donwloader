"""Tests for maintainer analytics viewer script (scripts/view_analytics.py)."""

import csv
import json
from pathlib import Path
from unittest.mock import MagicMock, patch

from scripts.view_analytics import (
    build_device_where_clause,
    collect_all_analytics,
    export_csv_bundle,
    render_report,
    resolve_credentials,
)


def test_resolve_credentials_reads_dotenv_and_cli_override(tmp_path: Path, monkeypatch):
    monkeypatch.delenv("NEON_DATABASE_URL", raising=False)
    monkeypatch.delenv("NEON_TELEMETRY_KEY", raising=False)

    env_file = tmp_path / ".env"
    env_file.write_text(
        'NEON_DATABASE_URL="postgresql://owner:pass@ep-test.neon.tech/neondb?sslmode=require"\n'
        "NEON_TELEMETRY_KEY=secret-tok\n",
        encoding="utf-8",
    )

    dsn, key = resolve_credentials(env_path=env_file)
    assert dsn == "postgresql://owner:pass@ep-test.neon.tech/neondb?sslmode=require"
    assert key == "secret-tok"

    dsn2, _ = resolve_credentials(dsn_override="postgresql://override/db", env_path=env_file)
    assert dsn2 == "postgresql://override/db"


def test_build_device_where_clause_escapes_inputs():
    where = build_device_where_clause(
        device_prefix="9f3c",
        device_type="Android",
        version="v5.2.1",
        friend="O'Reilly",
        search="Samsung",
    )
    assert "LOWER(install_id::TEXT) LIKE '9f3c%'" in where
    assert "LOWER(device_type) = 'android'" in where
    assert "app_version = '5.2.1'" in where
    assert "LOWER(COALESCE(friend_tag, '')) = 'o''reilly'" in where
    assert "LOWER(COALESCE(device_model, '')) LIKE '%samsung%'" in where


def test_collect_render_and_export_analytics(tmp_path: Path):
    def fake_urlopen(req, timeout=12.0):
        body = json.loads(req.data.decode("utf-8"))
        q = body["query"]
        if "FROM v_device_stats" in q:
            rows = [{
                "total_unique_devices": "4",
                "desktop_pcs": "2",
                "laptops": "1",
                "android_devices": "1",
                "other_devices": "0",
                "identified_friends_count": "1",
                "active_last_7_days": "3",
                "active_last_30_days": "4",
                "avg_ram_gb": "16.0",
                "avg_cpu_cores": "8.0",
            }]
        elif "total_heartbeats" in q:
            rows = [{
                "total_heartbeats": "42",
                "active_last_24_hours": "2",
                "github_actions_devices": "2",
                "total_crashes": "1",
                "crashes_last_7_days": "1",
            }]
        elif "FROM device_installs" in q:
            rows = [{
                "install_id": "12345678-1234-1234-1234-1234567890ab",
                "device_type": "Android",
                "os_name": "Android 15 (API 35)",
                "device_model": "Samsung SM-S928B",
                "app_version": "5.2.1",
                "locale": "en-US",
                "timezone": "Africa/Cairo",
                "cpu_cores": 8,
                "cpu_arch": "arm64-v8a",
                "total_ram_gb": "12.0",
                "screen_res": "1080x2340",
                "connection_type": "Wi-Fi",
                "client_surface": "Android APK",
                "country_code": "EG",
                "country_region": "Cairo",
                "gpu_model": "Adreno 750",
                "cpu_brand": "SM8650",
                "power_source": "Battery",
                "disk_free_bucket": "20-100GB",
                "downloads_ok": 15,
                "downloads_failed": 1,
                "feature_flags": ["playlist_picker", "shrink_studio"],
                "friend_tag": "ahmed",
                "heartbeat_count": "12",
                "first_seen_at": "2026-12-01T10:00:00+00:00",
                "last_seen_at": "2026-12-06T01:00:00+00:00",
            }]
        elif "FROM v_geo_country_stats" in q:
            rows = [{"country_code": "EG", "country_region": "Cairo", "device_count": "3", "percentage": "75.0", "active_30d": "3"}]
        elif "FROM v_extractor_health" in q:
            rows = [{"extractor": "youtube", "ok_count": "15", "fail_count": "1", "total_attempts": "16", "success_rate_pct": "93.8"}]
        elif "FROM v_feature_adoption" in q:
            rows = [{"feature_name": "shrink_studio", "device_count": "2", "adoption_pct": "50.0"}]
        elif "FROM v_retention_cohorts" in q:
            rows = [{"cohort_week": "2026-12-01", "new_devices": "4", "returning_devices": "3", "power_devices": "1", "retention_pct": "75.0", "avg_heartbeats": "10.5"}]
        elif "FROM v_crash_rate_by_version" in q:
            rows = [{"app_version": "5.2.1", "device_count": "4", "total_heartbeats": "42", "crash_count": "1", "crashes_per_1000_runs": "23.81"}]
        elif "FROM v_policy_traffic" in q:
            rows = [{"check_date": "2026-12-06", "client_version": "5.2.1", "client_surface": "Android APK", "country_code": "EG", "check_count": "12"}]
        elif "GROUP BY client_platform" in q:
            rows = [{
                "client_platform": "Desktop",
                "app_version": "5.2.0",
                "error_type": "TimeoutException",
                "occurrences": "1",
                "last_seen": "2026-12-05T18:30:00+00:00",
            }]
        elif "FROM app_crash_reports" in q:
            rows = [{
                "crash_id": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
                "install_id": "12345678-1234-1234-1234-1234567890ab",
                "app_version": "5.2.0",
                "client_platform": "Desktop",
                "os_name": "Windows 11",
                "error_type": "TimeoutException",
                "error_message": "Upstream timeout",
                "stack_trace": "at DownloaderClient.Run()\nat MainWindow.Start()",
                "occurred_at": "2026-12-05T18:30:00+00:00",
            }]
        elif "FROM app_version_policy" in q:
            rows = [{
                "min_supported_version": "3.6.0",
                "latest_version": "5.2.0",
                "blocked_versions": [],
                "enforcement_mode": "block",
                "download_url": "https://github.com/Antony-Gh/Universal-Donwloader/releases/latest",
                "sunset_message": "Update required",
                "updated_at": "2026-12-06T00:00:52+00:00",
            }]
        else:
            rows = []

        resp = MagicMock()
        resp.read.return_value = json.dumps({"rows": rows}).encode("utf-8")
        resp.__enter__.return_value = resp
        return resp

    dsn = "postgresql://owner:pw@ep-test.aws.neon.tech/neondb?sslmode=require"
    with patch("urllib.request.urlopen", side_effect=fake_urlopen):
        data = collect_all_analytics(dsn, include_github=False, limit=20)

    assert len(data["devices"]) == 1
    assert len(data["crashes"]) == 1

    text = render_report(data, full_ids=True, full_traces=True)
    assert "Samsung SM-S928B" in text
    assert "Adreno 750" in text
    assert "93.8%" in text
    assert "shrink_studio" in text
    assert "23.81/1k" in text
    assert "GitHub Actions CI: 2" in text
    assert "12345678-1234-1234-1234-1234567890ab" in text
    assert "TimeoutException" in text
    assert "at DownloaderClient.Run()" in text
    assert "Latest: v5.2.0" in text

    out_dir = tmp_path / "export"
    written = export_csv_bundle(data, out_dir)
    assert len(written) == 4
    with (out_dir / "devices.csv").open(encoding="utf-8") as handle:
        rows = list(csv.DictReader(handle))
    assert len(rows) == 1
    assert rows[0]["device_model"] == "Samsung SM-S928B"
