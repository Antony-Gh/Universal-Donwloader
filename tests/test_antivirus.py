"""Tests for post-download antivirus scanning."""

import platform
import pytest
from pathlib import Path
from universal_downloader.antivirus import locate_windows_defender, scan_file


def test_locate_windows_defender_on_platform():
    if platform.system().lower() == "windows":
        res = locate_windows_defender()
        # If Defender is installed, path must exist and end with MpCmdRun.exe
        if res:
            assert res.name.lower() == "mpcmdrun.exe"
            assert res.exists()
    else:
        assert locate_windows_defender() is None


def test_scan_missing_file(tmp_path):
    missing = tmp_path / "non_existent.exe"
    res = scan_file(missing)
    assert res.status == "skipped"
    assert res.is_clean is False


def test_scan_custom_command(tmp_path):
    f = tmp_path / "sample.txt"
    f.write_text("Hello clean file")
    # Custom echo returns exit code 0
    res = scan_file(f, custom_command="python -c \"import sys; sys.exit(0)\"")
    assert res.status == "clean"
    assert res.is_clean is True
