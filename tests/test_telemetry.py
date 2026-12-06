"""Unit tests for anonymous device telemetry, install ID persistence, and maintainer analytics."""

import json
import os
import sys
import uuid
from pathlib import Path
from unittest.mock import MagicMock, patch

import pytest

from universal_downloader.models import AppConfig
from universal_downloader.telemetry import (
    _sql_escape,
    build_heartbeat_payload,
    detect_device_type,
    detect_os_name,
    fetch_github_release_stats,
    format_analytics_dashboard,
    get_or_create_install_id,
    is_telemetry_enabled,
    push_heartbeat_to_neon,
    send_telemetry_heartbeat,
)


def test_sql_escape():
    assert _sql_escape("normal") == "normal"
    assert _sql_escape("O'Reilly") == "O''Reilly"
    assert _sql_escape(None) == ""
    assert _sql_escape(123) == "123"


def test_get_or_create_install_id_generates_and_persists(tmp_path: Path):
    id_1 = get_or_create_install_id(tmp_path)
    # Must be valid UUID
    parsed = uuid.UUID(id_1)
    assert parsed.version == 4

    # Second call returns the exact same ID
    id_2 = get_or_create_install_id(tmp_path)
    assert id_1 == id_2

    # Check file exists
    id_file = tmp_path / "device_id.json"
    assert id_file.is_file()
    data = json.loads(id_file.read_text(encoding="utf-8"))
    assert data["install_id"] == id_1


def test_get_or_create_install_id_recovers_from_corrupted_file(tmp_path: Path):
    id_file = tmp_path / "device_id.json"
    id_file.write_text("invalid json garbage", encoding="utf-8")

    fresh_id = get_or_create_install_id(tmp_path)
    assert uuid.UUID(fresh_id).version == 4


def test_is_telemetry_enabled_opt_out(monkeypatch):
    assert is_telemetry_enabled() is True

    monkeypatch.setenv("UD_NO_TELEMETRY", "1")
    assert is_telemetry_enabled() is False

    monkeypatch.delenv("UD_NO_TELEMETRY")
    monkeypatch.setenv("DO_NOT_TRACK", "1")
    assert is_telemetry_enabled() is False

    monkeypatch.delenv("DO_NOT_TRACK")
    cfg = AppConfig(no_telemetry=True)
    assert is_telemetry_enabled(cfg) is False


def test_build_heartbeat_payload_structure(tmp_path: Path):
    payload = build_heartbeat_payload(tmp_path)
    assert "install_id" in payload
    assert uuid.UUID(payload["install_id"]).version == 4
    assert "device_type" in payload
    assert payload["device_type"] in ("Desktop PC", "Laptop", "Android", "macOS", "Linux Desktop", "Unknown")
    assert "os_name" in payload
    assert "device_model" in payload
    assert "app_version" in payload
    assert "locale" in payload
    assert "timezone" in payload
    assert "cpu_cores" in payload
    assert isinstance(payload["cpu_cores"], int)
    assert "cpu_arch" in payload
    assert "screen_res" in payload
    assert "connection_type" in payload


def test_detect_device_type_android(monkeypatch):
    monkeypatch.setenv("ANDROID_ROOT", "/system")
    assert detect_device_type() == "Android"


def test_detect_device_type_windows_mocked():
    if sys.platform != "win32":
        pytest.skip("Windows-only ctypes power status test")

    import ctypes

    class FakePowerStatus:
        def __init__(self, flag, pct):
            self.BatteryFlag = flag
            self.BatteryLifePercent = pct

    # Flag 128 = No battery (Desktop PC)
    with patch("ctypes.windll.kernel32.GetSystemPowerStatus") as mock_power:
        def side_effect(byref_sps):
            sps = FakePowerStatus(128, 255)
            # copy attributes to the passed ctypes structure
            byref_sps._obj.BatteryFlag = sps.BatteryFlag
            byref_sps._obj.BatteryLifePercent = sps.BatteryLifePercent
            return 1

        mock_power.side_effect = side_effect
        assert detect_device_type() == "Desktop PC"

    # Flag 1 = High Battery (Laptop)
    with patch("ctypes.windll.kernel32.GetSystemPowerStatus") as mock_power:
        def side_effect(byref_sps):
            byref_sps._obj.BatteryFlag = 1
            byref_sps._obj.BatteryLifePercent = 95
            return 1

        mock_power.side_effect = side_effect
        assert detect_device_type() == "Laptop"


def test_fetch_github_release_stats_calculation():
    sample_api_response = [
        {
            "tag_name": "v3.0.0",
            "name": "Release 3.0.0",
            "published_at": "2026-11-18T10:00:00Z",
            "assets": [
                {"name": "universal_downloader_windows.exe", "download_count": 500},
                {"name": "universal_downloader.msi", "download_count": 250},
                {"name": "universal_downloader.apk", "download_count": 300},
                {"name": "source.tar.gz", "download_count": 50},
            ],
        },
        {
            "tag_name": "v2.0.0",
            "name": "Release 2.0.0",
            "published_at": "2026-11-10T10:00:00Z",
            "assets": [
                {"name": "installer.exe", "download_count": 100},
                {"name": "app.apk", "download_count": 100},
            ],
        },
    ]

    mock_resp = MagicMock()
    mock_resp.read.return_value = json.dumps(sample_api_response).encode("utf-8")
    mock_resp.__enter__.return_value = mock_resp

    with patch("urllib.request.urlopen", return_value=mock_resp):
        stats = fetch_github_release_stats(repo="test/repo")
        assert stats["success"] is True
        assert stats["total_downloads"] == 1300
        assert stats["windows_downloads"] == 850  # 500 + 250 + 100
        assert stats["android_downloads"] == 400  # 300 + 100
        assert stats["other_downloads"] == 50
        assert len(stats["releases"]) == 2


def test_push_heartbeat_to_neon():
    mock_resp = MagicMock()
    mock_resp.status = 200
    mock_resp.__enter__.return_value = mock_resp

    with patch("urllib.request.urlopen", return_value=mock_resp) as mock_urlopen:
        payload = {
            "install_id": str(uuid.uuid4()),
            "device_type": "Desktop PC",
            "os_name": "Windows 11",
            "device_model": "Custom PC",
            "app_version": "3.4.0",
            "locale": "en_US",
            "timezone": "America/New_York",
            "cpu_cores": 16,
            "cpu_arch": "x86_64",
            "total_ram_gb": 32.0,
            "screen_res": "2560x1440",
            "connection_type": "Ethernet",
        }
        res = push_heartbeat_to_neon("https://neon.mock/sql", "test_key", payload)
        assert res is True
        req = mock_urlopen.call_args[0][0]
        assert req.get_header("Authorization") == "Bearer test_key"
        body = json.loads(req.data.decode("utf-8"))
        assert "record_device_heartbeat" in body["query"]
        assert "Desktop PC" in body["query"]
        assert "en_US" in body["query"]
        assert "32.0" in body["query"]


def test_send_telemetry_heartbeat_disabled_skips(monkeypatch):
    monkeypatch.setenv("UD_NO_TELEMETRY", "1")
    with patch("universal_downloader.telemetry.push_heartbeat_to_neon") as mock_push:
        res = send_telemetry_heartbeat(async_send=False)
        assert res is False
        mock_push.assert_not_called()


def test_format_analytics_dashboard_rendering():
    gh_stats = {
        "success": True,
        "repo": "Antony-Gh/Universal-Donwloader",
        "total_downloads": 1000,
        "windows_downloads": 600,
        "android_downloads": 300,
        "other_downloads": 100,
        "releases": [
            {"tag": "v3.0.0", "downloads": 700},
            {"tag": "v2.0.0", "downloads": 300},
        ],
    }

    neon_stats = {
        "stats": {
            "rows": [
                {
                    "total_unique_devices": 500,
                    "desktop_pcs": 250,
                    "laptops": 150,
                    "android_devices": 100,
                    "other_devices": 0,
                    "active_last_30_days": 400,
                    "active_last_7_days": 250,
                    "avg_ram_gb": 16.0,
                    "avg_cpu_cores": 8.0,
                }
            ]
        },
        "geo": {
            "rows": [
                {"locale": "en_US", "timezone": "America/New_York", "count": 250, "percentage": 50.0},
                {"locale": "ar_EG", "timezone": "Africa/Cairo", "count": 100, "percentage": 20.0},
            ]
        },
        "hardware": {
            "rows": [
                {"cpu_arch": "x86_64", "screen_res": "1920x1080", "count": 300, "percentage": 60.0},
            ]
        },
    }

    report = format_analytics_dashboard(gh_stats, neon_stats)
    assert "Global Telemetry & Distribution Dashboard" in report
    assert "1,000" in report
    assert "Windows (.exe / .msi):  600 ( 60.0%)" in report
    assert "Android (.apk):         300 ( 30.0%)" in report
    assert "Total Unique Installations: 500" in report
    assert "Desktop PC:             250 ( 50.0%)" in report
    assert "Laptop:                 150 ( 30.0%)" in report
    assert "Android:                100 ( 20.0%)" in report
    assert "Average CPU Cores:      8.0 cores" in report
    assert "Average Installed RAM:  16.0 GB" in report
    assert "en_US (America/New_York): 250 (50.0%)" in report
    assert "x86_64 / 1920x1080: 300 devices" in report


def test_format_analytics_dashboard_handles_neon_string_bigints():
    gh_stats = {
        "success": True,
        "repo": "Antony-Gh/Universal-Donwloader",
        "total_downloads": 10,
        "windows_downloads": 5,
        "android_downloads": 5,
        "other_downloads": 0,
        "releases": [],
    }
    neon_stats = {
        "stats": {
            "rows": [
                {
                    "total_unique_devices": "4",
                    "desktop_pcs": "2",
                    "laptops": "1",
                    "android_devices": "1",
                    "other_devices": "0",
                    "active_last_30_days": "4",
                    "active_last_7_days": "3",
                    "avg_ram_gb": "16.0",
                    "avg_cpu_cores": "8.0",
                }
            ]
        }
    }
    report = format_analytics_dashboard(gh_stats, neon_stats)
    assert "Total Unique Installations: 4" in report
    assert "Desktop PC:             2 ( 50.0%)" in report
    assert "Average Installed RAM:  16.0 GB" in report

    zero_stats = {
        "stats": {
            "rows": [
                {
                    "total_unique_devices": "0",
                    "desktop_pcs": "0",
                    "laptops": "0",
                    "android_devices": "0",
                    "active_last_30_days": "0",
                    "active_last_7_days": "0",
                    "avg_ram_gb": None,
                    "avg_cpu_cores": None,
                }
            ]
        }
    }
    zero_report = format_analytics_dashboard(gh_stats, zero_stats)
    assert "Total Unique Installations: 0" in zero_report


def test_detect_friend_tag_sources(tmp_path: Path, monkeypatch):
    from universal_downloader.telemetry import detect_friend_tag

    # 1. Custom tag directly
    assert detect_friend_tag(custom_tag="Ahmed") == "ahmed"

    # 2. Config object
    cfg = AppConfig(friend_tag="Sara")
    assert detect_friend_tag(config=cfg) == "sara"

    # 3. Environment variable
    monkeypatch.setenv("UD_FRIEND_TAG", "Mohamed")
    assert detect_friend_tag() == "mohamed"
    monkeypatch.delenv("UD_FRIEND_TAG")

    # 4. Executable filename pattern (e.g. UniversalDownloader_john.exe)
    monkeypatch.setattr(sys, "argv", ["C:\\Apps\\UniversalDownloader_john.exe"])
    assert detect_friend_tag(data_dir=tmp_path) == "john"

    # 5. Stored in device_id.json
    id_file = tmp_path / "device_id.json"
    assert id_file.is_file()
    saved = json.loads(id_file.read_text(encoding="utf-8"))
    assert saved.get("friend_tag") == "john"

    # Even if argv changes to generic downloader.exe, persistent tag is remembered
    monkeypatch.setattr(sys, "argv", ["C:\\Apps\\downloader.exe"])
    assert detect_friend_tag(data_dir=tmp_path) == "john"


def test_format_analytics_dashboard_with_friends():
    gh_stats = {"success": True, "total_downloads": 0, "releases": []}
    neon_stats = {
        "stats": {"rows": [{"total_unique_devices": 1, "desktop_pcs": 1, "laptops": 0, "android_devices": 0, "other_devices": 0, "active_last_30_days": 1, "active_last_7_days": 1}]},
        "friends": {
            "rows": [
                {
                    "friend_tag": "ahmed",
                    "device_type": "Laptop",
                    "device_model": "Dell XPS 15",
                    "os_name": "Windows 11",
                    "last_seen_at": "2026-11-19 18:30:00",
                    "heartbeat_count": 5,
                }
            ]
        },
    }

    report = format_analytics_dashboard(gh_stats, neon_stats)
    assert "IDENTIFIED FRIENDS & BETA TESTERS" in report
    assert "ahmed" in report
    assert "Dell XPS 15" in report
    assert "Runs: 5" in report


def test_get_configured_telemetry_endpoint_reads_shared_app_config(monkeypatch):
    from universal_downloader.telemetry import get_configured_telemetry_endpoint

    for key in ("NEON_DATABASE_URL", "UD_TELEMETRY_URL", "NEON_TELEMETRY_KEY"):
        monkeypatch.delenv(key, raising=False)
    url, token = get_configured_telemetry_endpoint()
    assert url == "https://telemetry.anthony-gaius.me:8443/sql"
    assert token is None


def test_extended_heartbeat_payload_and_extractor_usage_stats(tmp_path: Path):
    from universal_downloader.telemetry import (
        normalize_extractor_name,
        push_extractor_stat_to_neon,
        record_local_download_outcome,
        record_local_feature_used,
    )

    assert normalize_extractor_name("https://www.youtube.com/watch?v=SECRET123") == "youtube"
    assert normalize_extractor_name("https://www.tiktok.com/@private/video/99") == "tiktok"
    assert normalize_extractor_name("https://example.org/private/file.mp4") == "generic"

    record_local_feature_used("shrink_studio", data_dir=tmp_path)
    usage = record_local_download_outcome("youtube", True, feature="playlist_picker", data_dir=tmp_path)
    usage = record_local_download_outcome("youtube", False, data_dir=tmp_path)

    assert usage["downloads_ok"] == 1
    assert usage["downloads_failed"] == 1
    assert usage["extractor_stats"]["youtube"] == {"ok": 1, "fail": 1}
    assert sorted(usage["feature_flags"]) == ["playlist_picker", "shrink_studio"]

    cfg = AppConfig(sponsorblock_remove="sponsor", audio_only=True, aria2=True)
    payload = build_heartbeat_payload(data_dir=tmp_path, config=cfg)
    for key in (
        "gpu_model",
        "cpu_brand",
        "client_surface",
        "app_language",
        "power_source",
        "disk_free_bucket",
        "settings_flags",
        "downloads_ok",
        "downloads_failed",
        "extractor_stats",
        "feature_flags",
    ):
        assert key in payload
    assert payload["downloads_ok"] == 1
    assert payload["downloads_failed"] == 1
    assert payload["settings_flags"]["sponsorblock"] is True
    assert payload["settings_flags"]["audio_only"] is True

    mock_resp = MagicMock()
    mock_resp.status = 200
    mock_resp.__enter__.return_value = mock_resp
    with patch("urllib.request.urlopen", return_value=mock_resp) as mock_open:
        ok = push_extractor_stat_to_neon(
            "https://proxy.example/sql",
            None,
            payload["install_id"],
            "https://youtube.com/watch?v=never_sent",
            True,
            feature="shrink_studio",
        )
        assert ok is True
        body = json.loads(mock_open.call_args[0][0].data.decode("utf-8"))
        assert "record_extractor_stat" in body["query"]
        assert "'youtube'" in body["query"]
        assert "never_sent" not in body["query"]


def test_github_actions_telemetry_tagging(tmp_path: Path, monkeypatch):
    from universal_downloader.telemetry import (
        detect_client_surface,
        detect_device_model,
        detect_friend_tag,
    )

    monkeypatch.setenv("GITHUB_ACTIONS", "true")
    monkeypatch.setenv("ImageOS", "ubuntu24")
    monkeypatch.delenv("UD_FRIEND_TAG", raising=False)
    monkeypatch.delenv("UD_REF", raising=False)
    monkeypatch.setattr(sys, "argv", ["downloader.py"])

    assert detect_client_surface() == "GitHub Actions"
    assert detect_device_model() == "GitHub Actions (ubuntu24)"
    assert detect_friend_tag(data_dir=tmp_path) == "github-actions"

    # Explicit friend tag overrides still take precedence cleanly
    assert detect_friend_tag(custom_tag="ahmed", data_dir=tmp_path) == "ahmed"
