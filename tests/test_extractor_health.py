from unittest.mock import MagicMock, patch
from pathlib import Path
import pytest

from scripts.check_extractor_health import (
    HealthCheckResult,
    generate_markdown_report,
    run_health_check,
)
from universal_downloader.engine import DownloadEngine
from universal_downloader.exceptions import ExtractionError
from universal_downloader.extractor import YTDLPExtractor, YTDLPLogger
from universal_downloader.models import AppConfig, Platform


def test_generate_markdown_report():
    results = [
        HealthCheckResult(
            platform="YouTube",
            url="https://youtube.com/watch?v=123",
            success=True,
            latency_sec=1.2,
            title="Sample Video",
            stream_count=5,
        ),
        HealthCheckResult(
            platform="TikTok",
            url="https://tiktok.com/@u/video/456",
            success=False,
            latency_sec=2.5,
            error_message="HTTP 403 Forbidden",
        ),
    ]

    report = generate_markdown_report(results)
    assert "Extractor Health Status" in report
    assert "YouTube" in report
    assert "Operational" in report
    assert "TikTok" in report
    assert "HTTP 403 Forbidden" in report


def test_run_health_check_success():
    mock_engine = MagicMock()
    mock_engine.inspect.return_value = {
        "title": "Test Title",
        "formats": [{"format_id": "18"}, {"format_id": "22"}],
    }

    res = run_health_check(mock_engine, "TestPlatform", "https://example.com/video")
    assert res.success is True
    assert res.platform == "TestPlatform"
    assert res.title == "Test Title"
    assert res.stream_count == 2
    assert res.latency_sec >= 0


def test_run_health_check_failure():
    mock_engine = MagicMock()
    mock_engine.inspect.side_effect = RuntimeError("Extraction failed")

    res = run_health_check(mock_engine, "FailingPlatform", "https://example.com/fail")
    assert res.success is False
    assert res.platform == "FailingPlatform"
    assert "Extraction failed" in res.error_message


def test_ydlp_logger_error_surfaces_instead_of_generic_metadata_error():
    cfg = AppConfig()
    extractor = YTDLPExtractor(cfg)

    class FakeYoutubeDL:
        def __init__(self, opts):
            self.opts = opts

        def __enter__(self):
            return self

        def __exit__(self, *args):
            return False

        def extract_info(self, url, download=False):
            self.opts["logger"].error("ERROR: [youtube] jNQXAC9IVRw: Sign in to confirm you're not a bot.")
            return None

    with patch.object(extractor.yt_dlp, "YoutubeDL", FakeYoutubeDL):
        with pytest.raises(ExtractionError, match="Sign in to confirm you're not a bot"):
            extractor.extract_info("https://www.youtube.com/watch?v=jNQXAC9IVRw", download=False)


def test_engine_inspect_auto_detects_youtube_and_rotates_clients():
    cfg = AppConfig()
    engine = DownloadEngine(cfg)
    calls = []

    def fake_extract_info(url, download=False, extra=None, platform=Platform.UNKNOWN):
        calls.append((platform, extra.get("extractor_args")))
        if len(calls) < 2:
            raise ExtractionError("Sign in to confirm you're not a bot")
        return {"title": "Me at the zoo", "formats": [{"format_id": "18"}]}

    with patch.object(engine.extractor, "extract_info", side_effect=fake_extract_info):
        info = engine.inspect("https://www.youtube.com/watch?v=jNQXAC9IVRw")

    assert info["title"] == "Me at the zoo"
    assert len(calls) == 2
    assert calls[0][0] == Platform.YOUTUBE
    assert calls[0][1] is None
    assert calls[1][1]["youtube"]["player_client"] == ["mweb", "android", "web"]


def test_run_health_check_ci_youtube_bot_gate_with_oembed_fallback(monkeypatch):
    monkeypatch.setenv("GITHUB_ACTIONS", "true")
    mock_engine = MagicMock()
    mock_engine.config = AppConfig()
    mock_engine.inspect.side_effect = ExtractionError(
        "[youtube] jNQXAC9IVRw: Sign in to confirm you're not a bot."
    )

    with patch.object(
        DownloadEngine,
        "_fallback_youtube_oembed",
        return_value={"title": "Me at the zoo", "uploader": "jawed"},
    ):
        res = run_health_check(
            mock_engine,
            "YouTube (Standard Video)",
            "https://www.youtube.com/watch?v=jNQXAC9IVRw",
            required=True,
        )

    assert res.success is False
    assert res.auth_gated is True
    assert "oEmbed verified: Me at the zoo" in res.error_message
    report = generate_markdown_report([res])
    assert "ALL OPERATIONAL" in report
    assert "Bot-Gated (CI IP)" in report


def test_run_health_check_ci_youtube_real_failure_still_fails(monkeypatch):
    monkeypatch.setenv("GITHUB_ACTIONS", "true")
    mock_engine = MagicMock()
    mock_engine.config = AppConfig()
    mock_engine.inspect.side_effect = ExtractionError("HTTP Error 404: Not Found")

    res = run_health_check(
        mock_engine,
        "YouTube (Standard Video)",
        "https://www.youtube.com/watch?v=jNQXAC9IVRw",
        required=True,
    )
    assert res.success is False
    assert res.auth_gated is False
    report = generate_markdown_report([res])
    assert "1 EXTRACTOR(S) FAILING" in report


def test_run_health_check_ci_youtube_403_unavailable_with_oembed(monkeypatch):
    monkeypatch.setenv("GITHUB_ACTIONS", "true")
    mock_engine = MagicMock()
    mock_engine.config = AppConfig()
    mock_engine.inspect.side_effect = ExtractionError(
        "[youtube] jNQXAC9IVRw: Video unavailable. This content isn\u2019t available."
    )

    with patch.object(
        DownloadEngine,
        "_fallback_youtube_oembed",
        return_value={"title": "Me at the zoo", "uploader": "jawed"},
    ):
        res = run_health_check(
            mock_engine,
            "YouTube (Standard Video)",
            "https://www.youtube.com/watch?v=jNQXAC9IVRw",
            required=True,
        )

    assert res.success is False
    assert res.auth_gated is True
    report = generate_markdown_report([res])
    assert "ALL OPERATIONAL" in report


def test_ydlp_logger_suppresses_spurious_live_hls_native_warning():
    logger = YTDLPLogger(AppConfig())
    with patch("universal_downloader.extractor.LOGGER") as mock_logger:
        logger.warning(
            '2027-01-02 14:11:23,740 | WARNING | universal_downloader | Live HLS streams are not supported by the native downloader. If this is a livestream, please add "--downloader ffmpeg --hls-use-mpegts" to your command'
        )
        mock_logger.warning.assert_not_called()
        mock_logger.debug.assert_called_once()

        logger.warning("Real warning message that should still surface")
        mock_logger.warning.assert_called_once_with("Real warning message that should still surface")
