"""Comprehensive unit tests for models, exceptions, console, protocol, notify, watcher, and direct fallback engine paths."""

from __future__ import annotations

import io
import json
import sys
from pathlib import Path
from unittest.mock import MagicMock, patch

import pytest

from universal_downloader import __version__, console, notify, protocol, watcher
from universal_downloader.engine import DownloadEngine
from universal_downloader.exceptions import (
    ConfigurationError,
    DependencyError,
    DownloadError,
    DownloaderError,
    ExtractionError,
    ProfileError,
    UnsupportedPlatformError,
)
from universal_downloader.models import (
    AppConfig,
    BatchSummary,
    ContentType,
    DetectedTarget,
    DownloadResult,
    FormatInfo,
    Platform,
)
from universal_downloader.progress import ProgressRenderer


# ---------------------------------------------------------------------------
# exceptions & models
# ---------------------------------------------------------------------------


def test_exception_hierarchy() -> None:
    for exc_cls in (
        ConfigurationError,
        DependencyError,
        UnsupportedPlatformError,
        ExtractionError,
        DownloadError,
        ProfileError,
    ):
        err = exc_cls("boom")
        assert isinstance(err, DownloaderError)
        assert isinstance(err, Exception)
        assert str(err) == "boom"


def test_models_enums_and_format_info_capabilities() -> None:
    assert Platform.YOUTUBE.value == "youtube"
    assert ContentType.PLAYLIST.value == "playlist"

    cfg = AppConfig()
    assert cfg.retries == 3
    assert cfg.concurrent_fragments == 4
    assert cfg.organize == "platform"

    target = DetectedTarget(
        original_url="https://youtu.be/abc",
        normalized_url="https://youtu.be/abc",
        platform=Platform.YOUTUBE,
        content_type=ContentType.VIDEO,
    )
    assert not target.is_profile_candidate

    av_fmt = FormatInfo("22", "mp4", "1280x720", 720, 1280, 30.0, 1024, "avc1", "mp4a", "720p")
    assert av_fmt.has_video is True
    assert av_fmt.has_audio is True

    audio_only = FormatInfo("140", "m4a", "audio", None, None, None, 512, "none", "mp4a", "audio")
    assert audio_only.has_video is False
    assert audio_only.has_audio is True

    empty_fmt = FormatInfo("0", "bin", "unknown", None, None, None, None, "", "", "")
    assert empty_fmt.has_video is False
    assert empty_fmt.has_audio is False

    res = DownloadResult(success=True, url="https://example.com")
    summary = BatchSummary(successful=1, failed=0, skipped=0)
    assert res.files == []
    assert summary.failures == []


# ---------------------------------------------------------------------------
# console
# ---------------------------------------------------------------------------


def test_console_color_messages_and_banner(capsys: pytest.CaptureFixture[str]) -> None:
    cfg = AppConfig(no_color=True, json_output=False)
    assert console.supports_color(cfg) is False
    assert console.ctext("hello", "32", cfg) == "hello"

    with patch.object(sys.stdout, "isatty", return_value=True):
        color_cfg = AppConfig(no_color=False)
        assert console.supports_color(color_cfg) is True
        assert console.ctext("ok", "32", color_cfg) == "\033[32mok\033[0m"

    console.success("done", cfg)
    console.failure("err", cfg)
    console.info("note", cfg)
    console.warning("warn", cfg)
    console.print_banner(cfg)
    out = capsys.readouterr().out
    assert "✓ done" in out
    assert "✗ err" in out
    assert "• note" in out
    assert "! warn" in out
    assert f"v{__version__}" in out

    json_cfg = AppConfig(json_output=True)
    console.print_banner(json_cfg)
    assert capsys.readouterr().out == ""


# ---------------------------------------------------------------------------
# protocol
# ---------------------------------------------------------------------------


def test_clean_protocol_url_variants() -> None:
    assert protocol.clean_protocol_url("  downloader://https://youtu.be/123 ") == "https://youtu.be/123"
    assert protocol.clean_protocol_url("DOWNLOADER:https://vimeo.com/1") == "https://vimeo.com/1"
    assert protocol.clean_protocol_url("udloader://https://tiktok.com/@a/video/1") == "https://tiktok.com/@a/video/1"
    assert protocol.clean_protocol_url("UDLOADER:https://example.com") == "https://example.com"
    assert protocol.clean_protocol_url("https://plain.example.com") == "https://plain.example.com"


def test_protocol_register_and_unregister_linux_and_unsupported(tmp_path: Path) -> None:
    fake_script = tmp_path / "downloader.py"
    fake_script.write_text("# stub", encoding="utf-8")

    with (
        patch.object(sys, "platform", "linux"),
        patch.object(Path, "home", return_value=tmp_path),
        patch("shutil.which", return_value="/usr/bin/xdg-mime"),
        patch("subprocess.run") as mock_run,
    ):
        ok, msg = protocol.register_protocol(fake_script)
        assert ok is True
        desktop = tmp_path / ".local" / "share" / "applications" / "universal-downloader-handler.desktop"
        assert desktop.is_file()
        assert "MimeType=x-scheme-handler/downloader;" in desktop.read_text(encoding="utf-8")
        assert f'"{fake_script.resolve()}" %u' in msg or desktop.name in msg
        assert mock_run.call_count >= 1

        ok_unreg, _ = protocol.unregister_protocol()
        assert ok_unreg is True
        assert not desktop.exists()

    with patch.object(sys, "platform", "freebsd14"):
        ok_bad, msg_bad = protocol.register_protocol(fake_script)
        assert ok_bad is False
        assert "freebsd14" in msg_bad
        ok_unreg_bad, _ = protocol.unregister_protocol()
        assert ok_unreg_bad is False


# ---------------------------------------------------------------------------
# notify
# ---------------------------------------------------------------------------


def test_notify_platforms_without_spawning_real_os_popups() -> None:
    with patch.object(sys, "platform", "linux"), patch("shutil.which", return_value="/usr/bin/notify-send"), patch("subprocess.Popen") as mock_popen:
        assert notify.send_notification("Done", "Saved video.mp4", sound=False) is True
        mock_popen.assert_called_once()

    with patch.object(sys, "platform", "darwin"), patch("subprocess.Popen") as mock_popen:
        assert notify.send_notification("Done", 'Clip "One"', sound=True) is True
        assert mock_popen.call_count >= 1

    with patch.object(sys, "platform", "win32"), patch("subprocess.Popen") as mock_popen:
        assert notify.send_notification("Title's", 'Body "Msg"', sound=False) is True
        mock_popen.assert_called_once()

    with patch.object(sys, "platform", "unknownos"):
        assert notify.send_notification("Title", "Body", sound=False) is False


# ---------------------------------------------------------------------------
# watcher
# ---------------------------------------------------------------------------


def test_watcher_posix_clipboard_and_debounce_loop() -> None:
    proc_ok = MagicMock(returncode=0, stdout="https://www.youtube.com/watch?v=dQw4w9WgXcQ")
    with patch.object(sys, "platform", "darwin"), patch("shutil.which", return_value="/usr/bin/pbpaste"), patch("subprocess.run", return_value=proc_ok):
        assert watcher.get_posix_clipboard_text() == "https://www.youtube.com/watch?v=dQw4w9WgXcQ"

    engine = MagicMock(spec=DownloadEngine)
    engine.config = AppConfig(json_output=True)
    seen_urls: list[str] = []

    samples = iter([
        "not a link",
        "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
        "https://www.youtube.com/watch?v=dQw4w9WgXcQ",  # duplicate debounced
    ])

    def fake_sleep(_seconds: float) -> None:
        if len(seen_urls) >= 1 and next_call_counter[0] >= 3:
            raise KeyboardInterrupt()

    next_call_counter = [0]

    def fake_clipboard() -> str:
        next_call_counter[0] += 1
        return next(samples, "https://www.youtube.com/watch?v=dQw4w9WgXcQ")

    with (
        patch("universal_downloader.watcher.get_clipboard_text", side_effect=fake_clipboard),
        patch("universal_downloader.watcher.time.sleep", side_effect=fake_sleep),
    ):
        watcher.watch_clipboard(engine, interval=0.01, auto_download=True, callback=seen_urls.append)

    assert seen_urls == ["https://www.youtube.com/watch?v=dQw4w9WgXcQ"]
    engine.download.assert_called_once_with("https://www.youtube.com/watch?v=dQw4w9WgXcQ")


# ---------------------------------------------------------------------------
# engine direct HTTP fallback
# ---------------------------------------------------------------------------


class _FakeHttpResponse:
    def __init__(self, headers: dict[str, str], chunks: list[bytes], status: int = 200) -> None:
        self.headers = headers
        self.status = status
        self._chunks = iter(chunks)

    def read(self, _size: int = -1) -> bytes:
        nxt = next(self._chunks, b"")
        if isinstance(nxt, BaseException):
            raise nxt
        return nxt

    def __enter__(self) -> "_FakeHttpResponse":
        return self

    def __exit__(self, *args) -> None:
        return None


def test_engine_direct_fallback_streams_progress_and_writes_file(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    cfg = AppConfig(output_dir=tmp_path, json_stream=True, audio_only=False)
    engine = DownloadEngine(cfg)
    target = DetectedTarget(
        original_url="https://www.tiktok.com/@u/video/1",
        normalized_url="https://www.tiktok.com/@u/video/1",
        platform=Platform.TIKTOK,
        content_type=ContentType.VIDEO,
    )
    info_data = {
        "title": "Test:Video/Title",
        "_fallback_download_url": "https://cdn.example.com/clip.mp4",
    }
    payload = b"ABCD" * 512
    resp = _FakeHttpResponse(
        headers={"Content-Type": "video/mp4", "Content-Length": str(len(payload))},
        chunks=[payload[:1024], payload[1024:]],
    )
    progress = ProgressRenderer(cfg)

    with patch("urllib.request.urlopen", return_value=resp):
        result = engine._download_direct_fallback(target, info_data, "", progress)

    out_path = Path(result["_filename"])
    assert out_path.is_file()
    assert out_path.read_bytes() == payload
    assert not out_path.with_suffix(".mp4.part").exists()

    lines = [json.loads(line) for line in capsys.readouterr().out.strip().splitlines() if line.strip()]
    events = [item["event"] for item in lines]
    progress_events = [item for item in lines if item.get("event") == "progress"]
    assert "stage" in events
    assert len(progress_events) >= 1
    assert progress_events[-1]["status"] == "downloading"
    assert progress_events[-1]["percent"] == 100.0
    assert lines[-1]["event"] == "postprocess"
    assert lines[-1]["status"] == "processing"


def test_engine_direct_fallback_resumes_from_part_file_with_range(tmp_path: Path) -> None:
    cfg = AppConfig(output_dir=tmp_path, json_stream=False, audio_only=False, retries=3)
    engine = DownloadEngine(cfg)
    target = DetectedTarget(
        original_url="https://www.tiktok.com/@u/video/3",
        normalized_url="https://www.tiktok.com/@u/video/3",
        platform=Platform.TIKTOK,
        content_type=ContentType.VIDEO,
    )
    info_data = {
        "title": "ResumeVideo",
        "_fallback_download_url": "https://cdn.example.com/resume.mp4",
    }

    part_dir = tmp_path / "tiktok"
    part_dir.mkdir(parents=True, exist_ok=True)
    part_file = part_dir / "ResumeVideo.mp4.part"
    part_file.write_bytes(b"HEAD-")

    seen_ranges: list[str | None] = []
    # Attempt 1 fails partway after writing "MID-"; Attempt 2 sends Range and finishes with "TAIL"
    resp1 = _FakeHttpResponse(
        headers={"Content-Type": "video/mp4", "Content-Range": "bytes 5-8/13", "Content-Length": "8"},
        chunks=[b"MID-", TimeoutError("transient drop")],
        status=206,
    )
    resp2 = _FakeHttpResponse(
        headers={"Content-Type": "video/mp4", "Content-Range": "bytes 9-12/13", "Content-Length": "4"},
        chunks=[b"TAIL"],
        status=206,
    )
    responses = iter([resp1, resp2])

    def fake_urlopen(req, timeout=45):
        seen_ranges.append(req.headers.get("Range"))
        return next(responses)

    with patch("urllib.request.urlopen", side_effect=fake_urlopen):
        result = engine._download_direct_fallback(target, info_data, "", ProgressRenderer(cfg))

    out_path = Path(result["_filename"])
    assert out_path.is_file()
    assert out_path.read_bytes() == b"HEAD-MID-TAIL"
    assert not part_file.exists()
    assert seen_ranges == ["bytes=5-", "bytes=9-"]


def test_watcher_win32_clipboard_sets_64bit_ctypes_prototypes() -> None:
    import ctypes
    from ctypes import wintypes

    if not sys.platform.startswith("win"):
        return

    text_buf = ctypes.create_unicode_buffer("https://youtu.be/win64test")
    ptr_addr = ctypes.addressof(text_buf)
    recorded: dict[str, int] = {}

    class FakeFn:
        def __init__(self, impl):
            self._impl = impl
            self.argtypes = None
            self.restype = None

        def __call__(self, *args):
            return self._impl(*args)

    fake_user32 = type(
        "FakeUser32",
        (),
        {
            "OpenClipboard": FakeFn(lambda _hwnd: True),
            "CloseClipboard": FakeFn(lambda: recorded.__setitem__("closed", 1) or True),
            "GetClipboardData": FakeFn(lambda _fmt: 0x000001FA00005678),
        },
    )()
    fake_kernel32 = type(
        "FakeKernel32",
        (),
        {
            "GlobalLock": FakeFn(lambda h: recorded.__setitem__("handle", h) or ptr_addr),
            "GlobalUnlock": FakeFn(lambda _h: recorded.__setitem__("unlocked", 1) or True),
        },
    )()

    with patch.object(
        ctypes,
        "WinDLL",
        side_effect=lambda name, use_last_error=True: fake_user32 if "user32" in name.lower() else fake_kernel32,
    ):
        clip_text = watcher.get_windows_clipboard_text()

    assert clip_text == "https://youtu.be/win64test"
    assert fake_user32.GetClipboardData.restype == ctypes.wintypes.HANDLE
    assert fake_kernel32.GlobalLock.restype == ctypes.wintypes.LPVOID
    assert recorded["handle"] == 0x000001FA00005678
    assert recorded["unlocked"] == 1
    assert recorded["closed"] == 1


def test_engine_direct_fallback_rejects_html_challenge(tmp_path: Path) -> None:
    cfg = AppConfig(output_dir=tmp_path, json_stream=False, audio_only=False)
    engine = DownloadEngine(cfg)
    target = DetectedTarget(
        original_url="https://www.tiktok.com/@u/video/2",
        normalized_url="https://www.tiktok.com/@u/video/2",
        platform=Platform.TIKTOK,
        content_type=ContentType.VIDEO,
    )
    info_data = {
        "title": "Blocked",
        "_fallback_download_url": "https://cdn.example.com/challenge.html",
    }
    resp = _FakeHttpResponse(headers={"Content-Type": "text/html; charset=utf-8"}, chunks=[b"<html></html>"])
    progress = ProgressRenderer(cfg)

    with patch("urllib.request.urlopen", return_value=resp):
        with pytest.raises(DownloadError, match="HTML/challenge"):
            engine._download_direct_fallback(target, info_data, "", progress)
