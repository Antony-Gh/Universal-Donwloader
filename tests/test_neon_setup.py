"""Tests for Neon SQL schema splitter and automated setup script."""

import json
from pathlib import Path
from unittest.mock import MagicMock, patch

from scripts.setup_neon_db import (
    DEFAULT_SCHEMA_PATH,
    normalize_dsn,
    run_setup,
    split_sql_statements,
    sync_version_policy,
    write_env_file,
)
from universal_downloader.telemetry import resolve_neon_http_request


def test_normalize_dsn_strips_psql_wrapper_and_quotes():
    raw = "psql 'postgresql://owner:secret@ep-rapid-123.us-east-2.aws.neon.tech/neondb?sslmode=require'"
    assert normalize_dsn(raw) == "postgresql://owner:secret@ep-rapid-123.us-east-2.aws.neon.tech/neondb?sslmode=require"
    assert normalize_dsn('"https://example.com/sql"') == "https://example.com/sql"


def test_resolve_neon_http_request_supports_direct_dsn_and_bearer():
    dsn = "postgresql://owner:secret@ep-test.us-east-2.aws.neon.tech/neondb?sslmode=require"
    url, headers = resolve_neon_http_request(dsn, None)
    assert url == "https://ep-test.us-east-2.aws.neon.tech/sql"
    assert headers["Neon-Connection-String"] == dsn
    assert "Authorization" not in headers

    url2, headers2 = resolve_neon_http_request("https://proxy.example.com/sql", "bearer_tok")
    assert url2 == "https://proxy.example.com/sql"
    assert headers2["Authorization"] == "Bearer bearer_tok"


def test_split_sql_statements_parses_full_neon_schema_without_breaking_dollar_quotes():
    sql_text = DEFAULT_SCHEMA_PATH.read_text(encoding="utf-8")
    statements = split_sql_statements(sql_text)

    # Full schema should keep PL/pgSQL $$ functions intact as single statements
    assert len(statements) >= 20
    joined = "\n---\n".join(statements)
    assert "CREATE TABLE IF NOT EXISTS device_installs" in joined
    assert "CREATE TABLE IF NOT EXISTS app_crash_reports" in joined
    assert "CREATE TABLE IF NOT EXISTS version_policy_checks" in joined
    assert "DROP FUNCTION IF EXISTS record_device_heartbeat" in joined
    assert "CREATE OR REPLACE FUNCTION record_device_heartbeat" in joined
    assert "CREATE OR REPLACE FUNCTION record_extractor_stat" in joined
    assert "CREATE OR REPLACE FUNCTION update_device_geo" in joined
    assert "CREATE OR REPLACE FUNCTION record_policy_check" in joined
    assert "CREATE OR REPLACE FUNCTION delete_device_telemetry" in joined
    for view_name in (
        "v_retention_cohorts",
        "v_crash_rate_by_version",
        "v_extractor_health",
        "v_feature_adoption",
        "v_geo_country_stats",
        "v_policy_traffic",
    ):
        assert f"CREATE OR REPLACE VIEW {view_name}" in joined

    func_stmts = [s for s in statements if "CREATE OR REPLACE FUNCTION record_device_heartbeat" in s]
    assert len(func_stmts) == 1
    assert "RETURNING (xmax = 0) INTO v_is_new;" in func_stmts[0]
    assert "$json$" not in func_stmts[0]


def test_run_setup_executes_all_statements_and_writes_env(tmp_path: Path):
    mock_resp = MagicMock()
    mock_resp.read.return_value = json.dumps({"rows": [{"total_unique_devices": 0}]}).encode("utf-8")
    mock_resp.__enter__.return_value = mock_resp

    dsn = "postgresql://owner:pw@ep-test.aws.neon.tech/neondb?sslmode=require"
    with patch("urllib.request.urlopen", return_value=mock_resp) as mock_urlopen:
        count, _ = run_setup(dsn, schema_path=DEFAULT_SCHEMA_PATH)
        assert count >= 20
        # Schema statements + 2 verification queries
        assert mock_urlopen.call_count == count + 2
        first_req = mock_urlopen.call_args_list[0][0][0]
        assert first_req.full_url == "https://ep-test.aws.neon.tech/sql"
        assert first_req.get_header("Neon-connection-string") == dsn

    env_path = tmp_path / ".env"
    write_env_file(env_path, dsn)
    assert f"NEON_DATABASE_URL={dsn}" in env_path.read_text(encoding="utf-8")


def test_sync_version_policy_upserts_newer_version_and_prevents_downgrade(tmp_path: Path):
    policy_file = tmp_path / "version_policy.json"
    policy_file.write_text(
        json.dumps(
            {
                "min_supported_version": "5.2.0",
                "latest_version": "5.4.0",
                "blocked_versions": [],
                "sunset_message": "Please update to v5.4.0+ to continue downloading media.",
                "download_url": "https://github.com/Antony-Gh/Universal-Donwloader/releases/latest",
                "enforcement_mode": "block",
            }
        ),
        encoding="utf-8",
    )

    executed_sql: list[str] = []

    def fake_execute(dsn, token, sql, timeout=15.0):
        executed_sql.append(sql)
        if sql.strip().startswith("SELECT get_version_policy()"):
            return {
                "rows": [
                    {
                        "policy": {
                            "min_supported_version": "5.2.0",
                            "latest_version": "5.3.0",
                            "blocked_versions": ["3.6.2"],
                        }
                    }
                ]
            }
        return {"rows": []}

    with patch("scripts.setup_neon_db.execute_neon_sql", side_effect=fake_execute):
        sync_version_policy(
            "postgresql://owner:pw@ep-test.aws.neon.tech/neondb?sslmode=require",
            version_override="v5.4.0",
            policy_path=policy_file,
        )

    upserts = [s for s in executed_sql if s.startswith("INSERT INTO app_version_policy")]
    assert len(upserts) == 1
    assert "'5.4.0'" in upserts[0]
    assert "v5.4.0+" in upserts[0]
    assert "'3.6.2'" in upserts[0]  # Preserves live blocked_versions if local list empty

    # Never downgrade if DB already points to newer 6.0.0
    executed_sql.clear()

    def fake_execute_newer(dsn, token, sql, timeout=15.0):
        executed_sql.append(sql)
        if sql.strip().startswith("SELECT get_version_policy()"):
            return {"rows": [{"policy": {"latest_version": "6.0.0", "blocked_versions": []}}]}
        return {"rows": []}

    with patch("scripts.setup_neon_db.execute_neon_sql", side_effect=fake_execute_newer):
        sync_version_policy(
            "postgresql://owner:pw@ep-test.aws.neon.tech/neondb?sslmode=require",
            version_override="5.4.0",
            policy_path=policy_file,
        )

    upserts_downgrade = [s for s in executed_sql if s.startswith("INSERT INTO app_version_policy")]
    assert "'6.0.0'" in upserts_downgrade[0]
