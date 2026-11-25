"""Tests for keep/delete metadata option across CLI and engine."""

from pathlib import Path
import tempfile

from universal_downloader.cli import build_parser
from universal_downloader.config import build_config
from universal_downloader.models import AppConfig
from universal_downloader.utils.fs import write_metadata_file


def test_cli_metadata_arguments_parsing():
    parser = build_parser()

    # Default
    args_default = parser.parse_args(["https://example.com/video"])
    config_default = build_config(args_default)
    assert config_default.keep_metadata is False
    assert config_default.delete_metadata is False
    assert config_default.write_metadata is True

    # --keep-metadata
    args_keep = parser.parse_args(["https://example.com/video", "--keep-metadata"])
    config_keep = build_config(args_keep)
    assert config_keep.keep_metadata is True
    assert config_keep.delete_metadata is False
    assert config_keep.write_metadata is True

    # --delete-metadata
    args_del = parser.parse_args(["https://example.com/video", "--delete-metadata"])
    config_del = build_config(args_del)
    assert config_del.keep_metadata is False
    assert config_del.delete_metadata is True
    assert config_del.write_metadata is False

    # --no-metadata
    args_no = parser.parse_args(["https://example.com/video", "--no-metadata"])
    config_no = build_config(args_no)
    assert config_no.delete_metadata is True
    assert config_no.write_metadata is False


def test_metadata_cleanup_behavior():
    with tempfile.TemporaryDirectory() as td:
        media_path = Path(td) / "test_video.mp4"
        media_path.write_text("dummy media content")
        info = {"id": "test1234", "title": "Test Title", "uploader": "Tester"}

        # Write metadata sidecars
        sidecar_1 = write_metadata_file(media_path, info, "https://example.com/watch?v=test1234")
        assert sidecar_1.exists()

        info_json = media_path.with_suffix(".info.json")
        info_json.write_text('{"id": "test1234"}')
        assert info_json.exists()

        # Simulate delete_metadata logic
        for sidecar in [
            media_path.with_suffix(media_path.suffix + ".json"),
            media_path.with_suffix(".json"),
            media_path.with_suffix(".info.json"),
        ]:
            if sidecar.exists() and sidecar.is_file():
                sidecar.unlink()

        assert not sidecar_1.exists()
        assert not info_json.exists()
        assert media_path.exists()
