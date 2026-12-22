"""Tests for maintainer analytics viewer script (scripts/view_analytics.py)."""

import csv
import json
from pathlib import Path
from unittest.mock import MagicMock, patch

from scripts.view_analytics import (
    build_device_where_clause,
    collect_all_analytics,
    evaluate_policy_for_version,
    export_csv_bundle,
    render_report,
    resolve_credentials,
    save_local_version_policy_file,
    save_version_policy_to_neon,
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


def test_analytics_dashboard_ui_renders_and_filters():
    import tkinter as tk
    import pytest
    from scripts.view_analytics import AnalyticsDashboardApp

    try:
        root = tk.Tk()
        root.withdraw()
    except tk.TclError as exc:
        pytest.skip(f"Headless display unavailable for Tkinter UI test: {exc}")

    sample_data = {
        "github": {
            "success": True,
            "total_downloads": 400,
            "windows_downloads": 180,
            "android_downloads": 120,
            "other_downloads": 100,
            "releases": [{"tag": "v5.3.0", "published_at": "2026-12-06T00:00:00Z", "downloads": 25, "asset_count": 9}],
        },
        "summary": {
            "total_unique_devices": "2",
            "github_actions_devices": "1",
            "active_last_24_hours": "2",
            "active_last_7_days": "2",
            "active_last_30_days": "2",
            "total_heartbeats": "15",
            "total_downloads_ok": "10",
            "total_downloads_failed": "1",
            "total_crashes": "1",
            "crashes_last_7_days": "1",
            "avg_ram_gb": "24.0",
            "avg_cpu_cores": "8.0",
        },
        "version_policy": {
            "latest_version": "5.3.0",
            "min_supported_version": "5.2.0",
            "enforcement_mode": "block",
            "blocked_versions": [],
            "download_url": "https://github.com/Antony-Gh/Universal-Donwloader/releases/latest",
            "updated_at": "2026-12-06T02:00:00+00:00",
        },
        "version_breakdown": [{"app_version": "5.3.0", "install_count": "2", "percentage": "100.0"}],
        "platform_breakdown": [{"device_type": "Laptop", "os_name": "Windows 11", "install_count": "1", "percentage": "50.0", "active_30d": "1"}],
        "geo_countries": [{"country_code": "EG", "country_region": "Cairo", "device_count": "1", "percentage": "50.0", "active_30d": "1"}],
        "geo_demographics": [{"locale": "en_US", "timezone": "UTC", "count": "2", "percentage": "100.0"}],
        "hardware_specs": [{"cpu_arch": "AMD64", "screen_res": "1920x1080", "connection_type": "Wi-Fi", "count": "1", "percentage": "50.0"}],
        "extractor_health": [{"extractor": "youtube", "ok_count": "10", "fail_count": "1", "total_attempts": "11", "success_rate_pct": "90.9"}],
        "feature_adoption": [{"feature_name": "shrink_studio", "device_count": "1", "adoption_pct": "50.0"}],
        "retention_cohorts": [{"cohort_week": "2026-12-01", "new_devices": "2", "returning_devices": "2", "power_devices": "1", "retention_pct": "100.0", "avg_heartbeats": "7.5"}],
        "crash_rates": [{"app_version": "5.3.0", "device_count": "2", "total_heartbeats": "15", "crash_count": "1", "crashes_per_1000_runs": "66.67"}],
        "policy_traffic": [{"check_date": "2026-12-06", "client_version": "5.3.0", "client_surface": "Desktop MSI", "country_code": "EG", "check_count": "4"}],
        "friends": [{"friend_tag": "github-actions", "device_type": "Desktop PC", "device_model": "GitHub Actions (ubuntu24)", "os_name": "Ubuntu", "heartbeat_count": "13", "last_seen_at": "2026-12-06T02:00:00+00:00"}],
        "devices": [
            {
                "install_id": "11111111-1111-1111-1111-111111111111",
                "client_surface": "Desktop MSI",
                "app_version": "5.3.0",
                "os_name": "Windows 11",
                "device_model": "Dell Precision 7520",
                "gpu_model": "NVIDIA Quadro M2200",
                "cpu_brand": "Intel Core i7-7820HQ",
                "total_ram_gb": "32.0",
                "disk_free_bucket": "20-100GB",
                "country_code": "EG",
                "locale": "en-US",
                "connection_type": "Wi-Fi",
                "power_source": "AC",
                "downloads_ok": 10,
                "downloads_failed": 1,
                "feature_flags": ["shrink_studio"],
                "friend_tag": None,
                "heartbeat_count": 2,
                "last_seen_at": "2026-12-06T02:00:00+00:00",
            },
            {
                "install_id": "22222222-2222-2222-2222-222222222222",
                "client_surface": "GitHub Actions",
                "app_version": "5.3.0",
                "os_name": "Ubuntu 26.04.1 LTS",
                "device_model": "GitHub Actions (ubuntu24)",
                "total_ram_gb": "16.0",
                "country_code": "US",
                "friend_tag": "github-actions",
                "heartbeat_count": 13,
                "last_seen_at": "2026-12-06T02:05:00+00:00",
            },
        ],
        "crash_summary": [{"client_platform": "Desktop", "app_version": "5.3.0", "error_type": "IOError", "occurrences": "1", "last_seen": "2026-12-06T01:00:00+00:00"}],
        "crashes": [{
            "crash_id": "cccccccc-cccc-cccc-cccc-cccccccccccc",
            "install_id": "11111111-1111-1111-1111-111111111111",
            "client_platform": "Desktop",
            "app_version": "5.3.0",
            "os_name": "Windows 11",
            "error_type": "IOError",
            "error_message": "Disk full",
            "stack_trace": "at Saver.Write()",
            "occurred_at": "2026-12-06T01:00:00+00:00",
        }],
    }

    try:
        app = AnalyticsDashboardApp(root, initial_data=sample_data, auto_fetch=False)
        assert app.kpi_devices[0].get() == "2"
        assert app.kpi_devices[1].get() == "Real: 1 | CI: 1"
        assert len(app.tree_devices.get_children()) == 2
        assert len(app.tree_extractors.get_children()) == 1
        assert len(app.tree_crashes.get_children()) == 1
        assert str(app.tree_devices.column("model", "anchor")) == "center"
        assert str(app.tree_devices.heading("model", "anchor")) == "center"
        assert len(getattr(app.tree_devices, "_col_dividers", [])) == 15

        # Filter to Real Users Only
        app.surface_filter_var.set("Real Users Only")
        app._apply_device_filters()
        children = app.tree_devices.get_children()
        assert len(children) == 1
        app.tree_devices.selection_set(children[0])
        app._on_device_selected()
        assert "Dell Precision 7520" in app.device_detail_text.get("1.0", "end")

        # Select crash row
        crash_children = app.tree_crashes.get_children()
        app.tree_crashes.selection_set(crash_children[0])
        app._on_crash_selected()
        assert "at Saver.Write()" in app.crash_trace_text.get("1.0", "end")

        # Verify Policy Editor & Live Impact Preview
        assert app.policy_latest_var.get() == "5.3.0"
        assert app.policy_min_var.get() == "5.2.0"
        assert len(app.tree_policy_preview.get_children()) == 1
        app.policy_min_var.set("5.4.0")
        app._refresh_policy_preview()
        preview_vals = app.tree_policy_preview.item(app.tree_policy_preview.get_children()[0], "values")
        assert "Blocked" in preview_vals[3]

        # Verify Crash filter & Inspect Device jump
        app.crash_platform_var.set("Android")
        app._apply_crash_filters()
        assert len(app.tree_crashes.get_children()) == 0
        app._clear_crash_filters()
        assert len(app.tree_crashes.get_children()) == 1
        app.tree_crashes.selection_set(app.tree_crashes.get_children()[0])
        app._inspect_crash_device()
        assert len(app.tree_devices.get_children()) == 1
    finally:
        root.destroy()


def test_version_policy_evaluation_and_persistence(tmp_path: Path):
    policy = {
        "min_supported_version": "5.2.0",
        "latest_version": "5.8.0",
        "blocked_versions": ["5.3.0"],
        "enforcement_mode": "block",
        "download_url": "https://github.com/Antony-Gh/Universal-Donwloader/releases/latest",
        "sunset_message": "Please update.",
    }
    assert evaluate_policy_for_version("5.8.0", policy) == "Supported"
    assert evaluate_policy_for_version("5.1.0", policy) == "Blocked (< Min)"
    assert evaluate_policy_for_version("5.3.0", policy) == "Blocked (Explicit)"

    warn_policy = dict(policy, enforcement_mode="warn")
    assert evaluate_policy_for_version("5.1.0", warn_policy) == "Warned"

    allow_policy = dict(policy, enforcement_mode="allow")
    assert "Allowed" in evaluate_policy_for_version("1.0.0", allow_policy)

    captured_sql = []

    def fake_urlopen(req, timeout=12.0):
        body = json.loads(req.data.decode("utf-8"))
        captured_sql.append(body["query"])
        resp = MagicMock()
        resp.read.return_value = json.dumps({"rows": [policy]}).encode("utf-8")
        resp.__enter__.return_value = resp
        return resp

    with patch("urllib.request.urlopen", side_effect=fake_urlopen):
        saved = save_version_policy_to_neon("postgresql://owner:pw@ep-test.aws.neon.tech/neondb?sslmode=require", policy)

    assert saved["latest_version"] == "5.8.0"
    assert "INSERT INTO app_version_policy" in captured_sql[0]
    assert "ARRAY['5.3.0']::TEXT[]" in captured_sql[0]

    local_file = tmp_path / "version_policy.json"
    save_local_version_policy_file(policy, local_file)
    written = json.loads(local_file.read_text(encoding="utf-8"))
    assert written["blocked_versions"] == ["5.3.0"]
    assert written["enforcement_mode"] == "block"
