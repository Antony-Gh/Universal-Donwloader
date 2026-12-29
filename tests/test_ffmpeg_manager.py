"""Tests for ffmpeg_manager: discovery, auto-bootstrap, and graceful degradation."""

import os
from pathlib import Path
from unittest.mock import MagicMock, patch

from universal_downloader.ffmpeg_manager import (
    _candidate_ffmpeg_paths,
    _ensure_in_path,
    find_ffmpeg,
    find_ffprobe,
    get_download_url,
    get_local_bin_dir,
    is_ffmpeg_available,
)
from universal_downloader.models import AppConfig
from universal_downloader.extractor import YTDLPExtractor


def test_get_local_bin_dir():
    bin_dir = get_local_bin_dir()
    assert isinstance(bin_dir, Path)
    assert bin_dir.exists()
    assert "universal" in str(bin_dir).lower()
    assert str(bin_dir).endswith("bin")


def test_candidate_ffmpeg_paths():
    paths = _candidate_ffmpeg_paths()
    assert isinstance(paths, list)
    assert len(paths) > 0
    # Every item must be a Path
    assert all(isinstance(p, Path) for p in paths)


def test_ensure_in_path():
    dummy = Path("C:/DummyFfmpegPath123")
    assert str(dummy) not in os.environ.get("PATH", "")
    _ensure_in_path(dummy)
    assert str(dummy) in os.environ["PATH"]


def test_get_download_url():
    url = get_download_url()
    assert url is not None
    assert "yt-dlp/FFmpeg-Builds" in url
    assert url.startswith("https://")


def test_find_ffmpeg_and_availability():
    # find_ffmpeg returns a Path or None
    res = find_ffmpeg()
    if res is not None:
        assert isinstance(res, Path)
        assert res.exists()
        assert is_ffmpeg_available() is True


def test_graceful_fallback_without_ffmpeg():
    """Verify that when FFmpeg is not installed, download does NOT raise DependencyError."""
    config = AppConfig(
        quality="best",
        audio_only=False,
        embed_metadata=True,
        embed_thumbnail=True,
        embed_subs=True,
        remux_video="mp4",
        split_chapters=True,
    )

    extractor = YTDLPExtractor(config)

    # Mock find_ffmpeg to simulate missing FFmpeg on user machine
    with patch("universal_downloader.extractor.find_ffmpeg", return_value=None), \
         patch("universal_downloader.extractor.ensure_ffmpeg", return_value=None):

        dummy_hook = MagicMock()
        mock_ydl = MagicMock()
        mock_ydl.extract_info.return_value = {"id": "test", "title": "Test Video"}
        extractor.yt_dlp.YoutubeDL = MagicMock(return_value=mock_ydl)
        mock_ydl.__enter__.return_value = mock_ydl

        # Calling download with video selector containing '+' must NOT raise DependencyError
        result = extractor.download(
            url="https://example.com/video",
            output_template="%(title)s.%(ext)s",
            format_selector="bestvideo+bestaudio/best",
            progress_hook=dummy_hook,
        )

        # Inspect the options passed to YoutubeDL
        called_options = extractor.yt_dlp.YoutubeDL.call_args[0][0]
        
        # Verify it fell back to single stream requiring no merge!
        assert called_options["format"] == "best[acodec!=none][vcodec!=none]/best"
        # Verify writethumbnail was set to True since EmbedThumbnail was skipped
        assert called_options["writethumbnail"] is True
        # Verify no ffmpeg-dependent postprocessors were attached that would crash
        postprocessor_keys = [p.get("key") for p in called_options.get("postprocessors", [])]
        assert "FFmpegExtractAudio" not in postprocessor_keys
        assert "FFmpegMetadata" not in postprocessor_keys
        assert "FFmpegVideoRemuxer" not in postprocessor_keys


def test_graceful_audio_fallback_without_ffmpeg():
    """Verify audio download without FFmpeg falls back to raw stream without crashing."""
    config = AppConfig(
        quality="audio",
        audio_only=True,
        audio_format="mp3",
    )

    extractor = YTDLPExtractor(config)

    with patch("universal_downloader.extractor.find_ffmpeg", return_value=None), \
         patch("universal_downloader.extractor.ensure_ffmpeg", return_value=None):

        dummy_hook = MagicMock()
        mock_ydl = MagicMock()
        mock_ydl.extract_info.return_value = {"id": "test", "title": "Test Audio"}
        extractor.yt_dlp.YoutubeDL = MagicMock(return_value=mock_ydl)
        mock_ydl.__enter__.return_value = mock_ydl

        extractor.download(
            url="https://example.com/audio",
            output_template="%(title)s.%(ext)s",
            format_selector="bestaudio/best",
            progress_hook=dummy_hook,
        )

        called_options = extractor.yt_dlp.YoutubeDL.call_args[0][0]
        assert called_options["format"] == "bestaudio/best"
        postprocessor_keys = [p.get("key") for p in called_options.get("postprocessors", [])]
        assert "FFmpegExtractAudio" not in postprocessor_keys


def test_suppress_windows_error_dialogs():
    """Verify suppress_windows_error_dialogs executes safely across platforms."""
    from universal_downloader.ffmpeg_manager import suppress_windows_error_dialogs
    # Must not raise any exceptions
    suppress_windows_error_dialogs()


def test_is_binary_runnable_handles_missing_dll_exit_codes(tmp_path: Path):
    """Verify is_binary_runnable rejects missing DLL NTSTATUS 0xC0000135 (-1073741515)."""
    from universal_downloader.ffmpeg_manager import is_binary_runnable

    # Non-existent file must return False
    assert is_binary_runnable(tmp_path / "nonexistent.exe") is False

    fake_exe = tmp_path / "ffprobe.exe"
    fake_exe.write_text("dummy", encoding="utf-8")

    # Simulate Windows STATUS_DLL_NOT_FOUND (0xC0000135 = -1073741515)
    with patch("subprocess.run") as mock_run:
        mock_run.return_value = MagicMock(returncode=-1073741515)
        assert is_binary_runnable(fake_exe) is False

    # Simulate success
    with patch("subprocess.run") as mock_run:
        mock_run.return_value = MagicMock(returncode=0)
        assert is_binary_runnable(fake_exe) is True


def test_sanitize_system_path_for_ffmpeg(tmp_path: Path):
    """Verify broken OEM FFmpeg directories with missing DLLs are purged from PATH."""
    from universal_downloader.ffmpeg_manager import sanitize_system_path_for_ffmpeg

    good_dir = tmp_path / "clean_bin"
    good_dir.mkdir()
    bad_dir = tmp_path / "lenovo_broken_bin"
    bad_dir.mkdir()
    probe_name = "ffprobe.exe" if os.name == "nt" else "ffprobe"
    (bad_dir / probe_name).write_text("broken", encoding="utf-8")

    original_path = os.environ.get("PATH", "")
    test_path = f"{bad_dir}{os.pathsep}{good_dir}{os.pathsep}{original_path}"

    with patch.dict(os.environ, {"PATH": test_path}):
        with patch("universal_downloader.ffmpeg_manager.is_binary_runnable") as mock_runnable:
            # bad_dir contains broken binary that fails runnable check
            mock_runnable.return_value = False
            sanitize_system_path_for_ffmpeg()
            current_path = os.environ.get("PATH", "")
            assert str(bad_dir) not in current_path
            assert str(good_dir) in current_path


def test_find_ffmpeg_skips_broken_binary_and_prefers_local(tmp_path: Path):
    """Verify find_ffmpeg rejects broken binaries and prioritizes runnable local ones."""
    local_dir = tmp_path / "local"
    local_dir.mkdir()
    exe_name = "ffmpeg.exe" if os.name == "nt" else "ffmpeg"
    local_ff = local_dir / exe_name
    local_ff.write_text("valid", encoding="utf-8")

    with patch("universal_downloader.ffmpeg_manager.get_local_bin_dir", return_value=local_dir), \
         patch("universal_downloader.ffmpeg_manager.is_binary_runnable", return_value=True):
        found = find_ffmpeg()
        assert found is not None
        assert found == local_ff


def test_repair_runtime_environment_and_cli_flag(monkeypatch, capsys, tmp_path):
    """Verify repair_runtime_environment() and `cli.main(['--repair-runtime', '--json'])`."""
    import json
    from universal_downloader.cli import main
    from universal_downloader.ffmpeg_manager import repair_runtime_environment

    fake_ff = tmp_path / "ffmpeg"
    fake_ff.write_text("ok", encoding="utf-8")
    fake_deno = tmp_path / "deno"
    fake_deno.write_text("ok", encoding="utf-8")

    monkeypatch.setattr("universal_downloader.ffmpeg_manager.ensure_ffmpeg", lambda auto_download=True: fake_ff)
    monkeypatch.setattr("universal_downloader.ffmpeg_manager.find_ffprobe", lambda: fake_ff)
    monkeypatch.setattr("universal_downloader.ffmpeg_manager.ensure_js_runtime", lambda auto_download=True: fake_deno)

    rep = repair_runtime_environment(auto_download=False)
    assert rep["success"] is True
    assert rep["ffmpeg_path"] == str(fake_ff)
    assert rep["js_runtime_path"] == str(fake_deno)
    assert "deno" in rep["js_runtimes"]
    assert isinstance(rep["ejs_available"], bool)

    with monkeypatch.context() as mp:
        import types
        fake_ejs = types.ModuleType("yt_dlp_ejs")
        fake_ejs.__version__ = "0.9.0"
        mp.setitem(os.sys.modules, "yt_dlp_ejs", fake_ejs)
        rep_with_ejs = repair_runtime_environment(auto_download=False)
        assert rep_with_ejs["ejs_available"] is True
        assert rep_with_ejs["ejs_version"] == "0.9.0"

    rc = main(["--repair-runtime", "--json"])
    assert rc == 0
    captured = json.loads(capsys.readouterr().out)
    assert captured["success"] is True
    assert captured["ffmpeg_path"] == str(fake_ff)
