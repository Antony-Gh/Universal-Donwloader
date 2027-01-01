"""
Optional C++17 native acceleration wrapper (`ud_native`) for CPU-heavy byte scanning,
Slice-by-8 CRC-32, and multi-gigabyte media file fingerprinting.
Falls back transparently to bit-identical pure-Python implementations when absent.
"""

from __future__ import annotations

import ctypes
import os
import sys
import zlib
from pathlib import Path
from typing import Optional, Tuple

_FNV_OFFSET_BASIS_64 = 14695981039346656037
_FNV_PRIME_64 = 1099511628211
_UINT64_MASK = 0xFFFFFFFFFFFFFFFF
_EXPECTED_ABI_VERSION = 1


def _platform_library_name() -> str:
    if sys.platform.startswith("win"):
        return "ud_native.dll"
    if sys.platform == "darwin":
        return "libud_native.dylib"
    return "libud_native.so"


def _candidate_library_paths() -> list[Path]:
    lib_name = _platform_library_name()
    pkg_dir = Path(__file__).resolve().parent
    repo_root = pkg_dir.parent
    candidates = [
        pkg_dir / "_native" / lib_name,
        pkg_dir / lib_name,
        repo_root / "dist" / lib_name,
        repo_root / "native" / "build" / lib_name,
    ]
    meipass = getattr(sys, "_MEIPASS", None)
    if meipass:
        candidates.insert(0, Path(meipass) / "universal_downloader" / "_native" / lib_name)
        candidates.insert(1, Path(meipass) / lib_name)
    if getattr(sys, "frozen", False):
        candidates.insert(0, Path(sys.executable).resolve().parent / lib_name)
    return candidates


def _load_native_library() -> tuple[Optional[ctypes.CDLL], Optional[Path]]:
    for path in _candidate_library_paths():
        if not path.is_file():
            continue
        try:
            lib = ctypes.CDLL(str(path))
            lib.ud_native_abi_version.argtypes = []
            lib.ud_native_abi_version.restype = ctypes.c_uint32
            if lib.ud_native_abi_version() != _EXPECTED_ABI_VERSION:
                continue

            lib.ud_find_jpeg_bounds.argtypes = [
                ctypes.POINTER(ctypes.c_uint8),
                ctypes.c_size_t,
                ctypes.c_size_t,
                ctypes.POINTER(ctypes.c_size_t),
                ctypes.POINTER(ctypes.c_size_t),
            ]
            lib.ud_find_jpeg_bounds.restype = ctypes.c_int32

            lib.ud_crc32.argtypes = [
                ctypes.c_uint32,
                ctypes.POINTER(ctypes.c_uint8),
                ctypes.c_size_t,
            ]
            lib.ud_crc32.restype = ctypes.c_uint32

            lib.ud_fnv1a64.argtypes = [
                ctypes.c_uint64,
                ctypes.POINTER(ctypes.c_uint8),
                ctypes.c_size_t,
            ]
            lib.ud_fnv1a64.restype = ctypes.c_uint64

            lib.ud_contains_ascii_ci.argtypes = [
                ctypes.POINTER(ctypes.c_uint8),
                ctypes.c_size_t,
                ctypes.c_char_p,
                ctypes.c_size_t,
            ]
            lib.ud_contains_ascii_ci.restype = ctypes.c_int32

            lib.ud_fast_file_fingerprint.argtypes = [
                ctypes.c_char_p,
                ctypes.c_uint64,
                ctypes.POINTER(ctypes.c_uint64),
                ctypes.POINTER(ctypes.c_uint64),
            ]
            lib.ud_fast_file_fingerprint.restype = ctypes.c_int32
            return lib, path
        except OSError:
            continue
    return None, None


_LIB, _LIB_PATH = _load_native_library()


def is_native_available() -> bool:
    """Return True when the compiled C++17 `ud_native` library is loaded."""
    return _LIB is not None


def loaded_library_path() -> Optional[str]:
    """Return filesystem path of loaded native shared library, or None if using fallback."""
    return str(_LIB_PATH) if _LIB_PATH else None


def abi_version() -> int:
    """Return native ABI version when loaded, else expected baseline ABI version."""
    if _LIB is not None:
        return int(_LIB.ud_native_abi_version())
    return _EXPECTED_ABI_VERSION


def _as_uint8_ptr(data: bytes | bytearray | memoryview) -> tuple[ctypes.Array, int]:
    mv = memoryview(data)
    n = mv.nbytes
    if n == 0:
        return (ctypes.c_uint8 * 1)(), 0
    if isinstance(data, bytearray):
        return (ctypes.c_uint8 * n).from_buffer(data), n
    return (ctypes.c_uint8 * n).from_buffer_copy(data), n


def crc32_bytes(data: bytes | bytearray | memoryview, seed: int = 0) -> int:
    """Compute IEEE 802.3 CRC-32 using C++ Slice-by-8 when available."""
    if not data:
        return seed & 0xFFFFFFFF
    if _LIB is not None:
        arr, n = _as_uint8_ptr(data)
        return int(_LIB.ud_crc32(ctypes.c_uint32(seed & 0xFFFFFFFF), arr, ctypes.c_size_t(n)))
    return zlib.crc32(data, seed & 0xFFFFFFFF) & 0xFFFFFFFF


def fnv1a64_bytes(data: bytes | bytearray | memoryview, seed: int = 0) -> int:
    """Compute 64-bit FNV-1a digest over a byte buffer."""
    h = _FNV_OFFSET_BASIS_64 if seed == 0 else (seed & _UINT64_MASK)
    if not data:
        return h
    if _LIB is not None:
        arr, n = _as_uint8_ptr(data)
        return int(_LIB.ud_fnv1a64(ctypes.c_uint64(seed & _UINT64_MASK), arr, ctypes.c_size_t(n)))
    for b in data:
        h = ((h ^ b) * _FNV_PRIME_64) & _UINT64_MASK
    return h


def find_jpeg_bounds(data: bytes | bytearray | memoryview, start_offset: int = 0) -> Tuple[int, int, int]:
    """
    Scan bytes for complete JPEG frame [FF D8 .. FF D9).
    Returns (status, soi_index, eoi_exclusive) where status is 1 (complete), 0 (partial), or -1 (none).
    """
    n = len(data)
    if n < 4 or start_offset < 0 or start_offset + 1 >= n:
        return -1, 0, 0
    if _LIB is not None:
        arr, arr_len = _as_uint8_ptr(data)
        soi = ctypes.c_size_t(0)
        eoi = ctypes.c_size_t(0)
        rc = int(_LIB.ud_find_jpeg_bounds(arr, ctypes.c_size_t(arr_len), ctypes.c_size_t(start_offset), ctypes.byref(soi), ctypes.byref(eoi)))
        return rc, int(soi.value), int(eoi.value)

    raw = bytes(data) if not isinstance(data, (bytes, bytearray)) else data
    soi_idx = raw.find(b"\xff\xd8", start_offset)
    if soi_idx < 0:
        return -1, 0, 0
    eoi_idx = raw.find(b"\xff\xd9", soi_idx + 2)
    if eoi_idx < 0:
        return 0, soi_idx, 0
    return 1, soi_idx, eoi_idx + 2


def contains_ascii_ci(haystack: bytes | bytearray | memoryview, needle: bytes | str) -> bool:
    """Case-insensitive ASCII substring search over raw bytes."""
    needle_bytes = needle.encode("ascii") if isinstance(needle, str) else needle
    needle_lower = needle_bytes.lower()
    if not needle_lower:
        return True
    if len(haystack) < len(needle_lower):
        return False
    if _LIB is not None:
        arr, arr_len = _as_uint8_ptr(haystack)
        return _LIB.ud_contains_ascii_ci(arr, ctypes.c_size_t(arr_len), needle_lower, ctypes.c_size_t(len(needle_lower))) != 0
    return needle_lower in bytes(haystack).lower()


def fast_file_fingerprint(file_path: Path | str, sample_bytes: int = 65536) -> Tuple[int, int]:
    """
    Compute O(sample_bytes) 64-bit fingerprint `(file_size, digest64)` by sampling head, middle, and tail.
    Uses C++ 64-bit file I/O when `ud_native` is loaded, with pure-Python fallback.
    """
    path = Path(file_path)
    if not path.is_file():
        raise FileNotFoundError(f"File not found for fingerprinting: {path}")

    window = max(4096, min(sample_bytes or 65536, 1024 * 1024))
    if _LIB is not None:
        out_size = ctypes.c_uint64(0)
        out_digest = ctypes.c_uint64(0)
        rc = int(
            _LIB.ud_fast_file_fingerprint(
                os.fspath(path).encode("utf-8"),
                ctypes.c_uint64(window),
                ctypes.byref(out_size),
                ctypes.byref(out_digest),
            )
        )
        if rc == 0:
            return int(out_size.value), int(out_digest.value)

    file_size = path.stat().st_size
    size_le = int(file_size).to_bytes(8, "little", signed=False)
    h = fnv1a64_bytes(size_le, 0)
    if file_size > 0:
        offsets = [0]
        if file_size > window * 2:
            offsets.append((file_size - window) // 2)
        if file_size > window:
            offsets.append(file_size - window)
        with path.open("rb") as handle:
            for off in offsets:
                handle.seek(off)
                chunk = handle.read(min(window, file_size - off))
                h = fnv1a64_bytes(chunk, h)
    return int(file_size), int(h)
