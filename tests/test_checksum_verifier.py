"""Tests for automatic checksum verification and hash detection."""

import hashlib
from pathlib import Path
import tempfile

from universal_downloader.cli import build_parser
from universal_downloader.config import build_config
from universal_downloader.integrity import (
    _read_windows_clipboard_unicode_text,
    compute_file_hash,
    deduce_hash_algorithm,
    detect_clipboard_checksum,
    verify_file_checksum,
)


def test_cli_checksum_arguments():
    parser = build_parser()
    args = parser.parse_args([
        "https://example.com/file.iso",
        "--checksum",
        "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
        "--auto-checksum",
    ])
    cfg = build_config(args)
    assert cfg.checksum == "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
    assert cfg.auto_checksum is True


def test_deduce_hash_algorithm():
    assert deduce_hash_algorithm("a" * 64) == "sha256"
    assert deduce_hash_algorithm("b" * 32) == "md5"
    assert deduce_hash_algorithm("c" * 40) == "sha1"
    assert deduce_hash_algorithm("d" * 128) == "sha512"
    assert deduce_hash_algorithm("invalid_hex") is None


def test_compute_and_verify_file_hash():
    with tempfile.TemporaryDirectory() as td:
        sample_file = Path(td) / "sample.bin"
        sample_file.write_bytes(b"Universal Downloader Checksum Test Content 2026")

        expected_sha256 = hashlib.sha256(b"Universal Downloader Checksum Test Content 2026").hexdigest()
        expected_md5 = hashlib.md5(b"Universal Downloader Checksum Test Content 2026").hexdigest()

        # SHA-256 match
        assert compute_file_hash(sample_file, "sha256") == expected_sha256
        ok, computed, algo = verify_file_checksum(sample_file, expected_sha256)
        assert ok is True
        assert algo == "sha256"
        assert computed == expected_sha256

        # MD5 match
        assert compute_file_hash(sample_file, "md5") == expected_md5
        ok_md5, computed_md5, algo_md5 = verify_file_checksum(sample_file, expected_md5)
        assert ok_md5 is True
        assert algo_md5 == "md5"
        assert computed_md5 == expected_md5

        # Mismatch
        bad_hash = "0" * 64
        ok_bad, _, _ = verify_file_checksum(sample_file, bad_hash)
        assert ok_bad is False


def test_detect_clipboard_checksum_configures_64bit_ctypes_and_handles_null(monkeypatch):
    import sys

    fake_hash = "a" * 64
    monkeypatch.setattr(
        "universal_downloader.integrity._read_windows_clipboard_unicode_text",
        lambda: f"sha256 {fake_hash}",
    )
    if sys.platform.startswith("win"):
        detected = detect_clipboard_checksum()
        assert detected == (fake_hash, "sha256")
    else:
        assert isinstance(_read_windows_clipboard_unicode_text(), str)


def test_windows_clipboard_reader_uses_64bit_handle_and_pointer_restypes(monkeypatch):
    import ctypes
    import sys
    from ctypes import wintypes

    if not sys.platform.startswith("win"):
        return

    buf = ctypes.create_unicode_buffer("checksum: " + ("f" * 64))
    ptr_addr = ctypes.addressof(buf)
    recorded: dict[str, object] = {}
    unlock_called = {"count": 0}
    close_called = {"count": 0}

    class FakeFn:
        def __init__(self, impl):
            self.impl = impl
            self.argtypes = None
            self.restype = None

        def __call__(self, *args):
            return self.impl(*args)

    fake_user32 = type(
        "FakeUser32",
        (),
        {
            "OpenClipboard": FakeFn(lambda _hwnd: True),
            "CloseClipboard": FakeFn(lambda: close_called.__setitem__("count", close_called["count"] + 1) or True),
            "GetClipboardData": FakeFn(lambda _fmt: 0x000001EA00001234),
        },
    )()
    fake_kernel32 = type(
        "FakeKernel32",
        (),
        {
            "GlobalLock": FakeFn(lambda h: recorded.__setitem__("locked_handle", h) or ptr_addr),
            "GlobalUnlock": FakeFn(lambda _h: unlock_called.__setitem__("count", unlock_called["count"] + 1) or True),
        },
    )()

    monkeypatch.setattr(
        ctypes,
        "WinDLL",
        lambda name, use_last_error=True: fake_user32 if "user32" in name.lower() else fake_kernel32,
    )

    txt = _read_windows_clipboard_unicode_text()
    assert txt.endswith("f" * 64)
    assert fake_user32.GetClipboardData.restype == wintypes.HANDLE
    assert fake_kernel32.GlobalLock.restype == wintypes.LPVOID
    assert fake_kernel32.GlobalLock.argtypes == [wintypes.HGLOBAL]
    assert recorded["locked_handle"] == 0x000001EA00001234
    assert unlock_called["count"] == 1
    assert close_called["count"] == 1
