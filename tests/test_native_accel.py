from __future__ import annotations

import tempfile
import zlib
from pathlib import Path
from unittest import mock

from universal_downloader import integrity, native_accel


def test_native_library_loads_and_reports_abi_v1() -> None:
    assert native_accel.is_native_available() is True
    assert native_accel.abi_version() == 1
    assert native_accel.loaded_library_path() is not None


def test_crc32_matches_standard_vector_and_fallback() -> None:
    sample = b"123456789"
    assert native_accel.crc32_bytes(sample) == 0xCBF43926
    assert native_accel.crc32_bytes(sample) == (zlib.crc32(sample) & 0xFFFFFFFF)

    payload = (b"UniversalMediaDownloader-NativeTest-" * 400) + b"\x00\xff\xd8\xff\xd9"
    with mock.patch.object(native_accel, "_LIB", None):
        fallback_crc = native_accel.crc32_bytes(payload, seed=12345)
    assert native_accel.crc32_bytes(payload, seed=12345) == fallback_crc


def test_fnv1a64_and_ascii_ci_match_pure_python_fallback() -> None:
    payload = b"<!DOCTYPE html><html><title>Just a Moment...</title></html>"
    assert native_accel.contains_ascii_ci(payload, b"just a moment...") is True
    assert native_accel.contains_ascii_ci(payload, b"cf-turnstile") is False

    with mock.patch.object(native_accel, "_LIB", None):
        fallback_hash = native_accel.fnv1a64_bytes(payload)
        assert native_accel.contains_ascii_ci(payload, b"JUST A MOMENT...") is True
    assert native_accel.fnv1a64_bytes(payload) == fallback_hash


def test_find_jpeg_bounds_handles_complete_partial_and_missing() -> None:
    buf = b"\x00\x01\xff\xd8FRAME1\xff\xd9\xff\xd8PARTIAL"
    assert native_accel.find_jpeg_bounds(buf, 0) == (1, 2, 12)
    assert native_accel.find_jpeg_bounds(buf, 12) == (0, 12, 0)
    assert native_accel.find_jpeg_bounds(b"no-markers-here", 0) == (-1, 0, 0)

    with mock.patch.object(native_accel, "_LIB", None):
        assert native_accel.find_jpeg_bounds(buf, 0) == (1, 2, 12)
        assert native_accel.find_jpeg_bounds(buf, 12) == (0, 12, 0)


def test_fast_file_fingerprint_matches_fallback_and_unicode_paths() -> None:
    with tempfile.TemporaryDirectory() as tmp:
        # Arabic / Unicode filename matching real-world media titles
        media_path = Path(tmp) / "فيديو_تجريبي_123.mp4"
        chunk = (b"FTYPMP4-STREAM-DATA-" * 12000) + b"TAIL-END"
        media_path.write_bytes(chunk)

        native_res = native_accel.fast_file_fingerprint(media_path, sample_bytes=16384)
        native_str = integrity.compute_fast_fingerprint(media_path, sample_bytes=16384)

        with mock.patch.object(native_accel, "_LIB", None):
            py_res = native_accel.fast_file_fingerprint(media_path, sample_bytes=16384)
            py_str = integrity.compute_fast_fingerprint(media_path, sample_bytes=16384)

        assert native_res == py_res
        assert native_res[0] == len(chunk)
        assert native_str == py_str
        assert native_str.startswith(f"{len(chunk)}:")
