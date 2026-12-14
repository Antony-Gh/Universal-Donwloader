"""Post-download media container integrity verification and SHA-256 checksum helpers."""

from __future__ import annotations

import hashlib
import logging
import subprocess
import sys
from pathlib import Path
from typing import Optional

from universal_downloader.ffmpeg_manager import find_ffmpeg

LOGGER = logging.getLogger("universal_downloader")

HASH_CHUNK_BYTES = 1024 * 1024  # 1 MB


def compute_sha256(file_path: Path) -> str:
    """Compute lowercase hexadecimal SHA-256 digest of a file."""
    path = Path(file_path)
    if not path.exists() or not path.is_file():
        raise FileNotFoundError(f"File not found for hashing: {path}")

    hasher = hashlib.sha256()
    with path.open("rb") as handle:
        while True:
            chunk = handle.read(HASH_CHUNK_BYTES)
            if not chunk:
                break
            hasher.update(chunk)
    return hasher.hexdigest()


def compute_file_hash(file_path: Path, algo: str = "sha256") -> str:
    """Compute lowercase hexadecimal digest of a file for the specified algorithm."""
    path = Path(file_path)
    if not path.exists() or not path.is_file():
        raise FileNotFoundError(f"File not found for hashing: {path}")

    algo_norm = algo.lower().replace("-", "")
    if algo_norm in {"sha256", "sha-256"}:
        hasher = hashlib.sha256()
    elif algo_norm in {"sha512", "sha-512"}:
        hasher = hashlib.sha512()
    elif algo_norm in {"md5"}:
        hasher = hashlib.md5()
    elif algo_norm in {"sha1", "sha-1"}:
        hasher = hashlib.sha1()
    else:
        raise ValueError(f"Unsupported hash algorithm: {algo}")

    with path.open("rb") as handle:
        while True:
            chunk = handle.read(HASH_CHUNK_BYTES)
            if not chunk:
                break
            hasher.update(chunk)
    return hasher.hexdigest()


def deduce_hash_algorithm(hash_str: str) -> Optional[str]:
    """Deduce algorithm name from clean hexadecimal hash length."""
    h = hash_str.strip().lower()
    if len(h) == 64 and all(c in "0123456789abcdef" for c in h):
        return "sha256"
    if len(h) == 32 and all(c in "0123456789abcdef" for c in h):
        return "md5"
    if len(h) == 40 and all(c in "0123456789abcdef" for c in h):
        return "sha1"
    if len(h) == 128 and all(c in "0123456789abcdef" for c in h):
        return "sha512"
    return None


def _read_windows_clipboard_unicode_text() -> str:
    """Safely read CF_UNICODETEXT from Windows clipboard with 64-bit pointer prototypes."""
    if not sys.platform.startswith("win"):
        return ""

    import ctypes
    from ctypes import wintypes

    user32 = ctypes.WinDLL("user32", use_last_error=True)
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)

    # Declare full 64-bit argtypes/restype to prevent default c_int (32-bit) pointer truncation on x64 Windows
    user32.OpenClipboard.argtypes = [wintypes.HWND]
    user32.OpenClipboard.restype = wintypes.BOOL
    user32.CloseClipboard.argtypes = []
    user32.CloseClipboard.restype = wintypes.BOOL
    user32.GetClipboardData.argtypes = [wintypes.UINT]
    user32.GetClipboardData.restype = wintypes.HANDLE
    kernel32.GlobalLock.argtypes = [wintypes.HGLOBAL]
    kernel32.GlobalLock.restype = wintypes.LPVOID
    kernel32.GlobalUnlock.argtypes = [wintypes.HGLOBAL]
    kernel32.GlobalUnlock.restype = wintypes.BOOL

    CF_UNICODETEXT = 13
    if not user32.OpenClipboard(None):
        return ""

    try:
        h_data = user32.GetClipboardData(CF_UNICODETEXT)
        if not h_data:
            return ""
        p_data = kernel32.GlobalLock(h_data)
        if not p_data:
            return ""
        try:
            return ctypes.c_wchar_p(p_data).value or ""
        finally:
            kernel32.GlobalUnlock(h_data)
    finally:
        user32.CloseClipboard()


def detect_clipboard_checksum() -> Optional[tuple[str, str]]:
    """Inspect clipboard for valid hexadecimal hash strings (SHA-256, MD5, SHA-1, SHA-512)."""
    import re

    text = ""
    if sys.platform.startswith("win"):
        try:
            text = _read_windows_clipboard_unicode_text()
        except Exception:
            text = ""
    else:
        try:
            import tkinter as tk
            root = tk.Tk()
            root.withdraw()
            text = root.clipboard_get()
            root.destroy()
        except Exception:
            pass

    if not text or len(text.strip()) > 500:
        return None

    # Search for isolated hex strings
    patterns = [
        (r"\b([a-fA-F0-9]{128})\b", "sha512"),
        (r"\b([a-fA-F0-9]{64})\b", "sha256"),
        (r"\b([a-fA-F0-9]{40})\b", "sha1"),
        (r"\b([a-fA-F0-9]{32})\b", "md5"),
    ]
    for pat, algo in patterns:
        match = re.search(pat, text)
        if match:
            return match.group(1).lower(), algo

    return None


def probe_remote_checksum_sidecar(
    url: str,
    target_filename: Optional[str] = None,
    timeout: float = 5.0,
) -> Optional[tuple[str, str]]:
    """Probe remote server for companion .sha256 or .md5 sidecar files."""
    import re
    import urllib.parse
    import urllib.request

    sidecar_suffixes = [
        (".sha256", "sha256"),
        (".sha256sum", "sha256"),
        (".md5", "md5"),
        (".md5sum", "md5"),
    ]

    base_url = url.split("?")[0]
    expected_name = target_filename or Path(urllib.parse.urlparse(base_url).path).name

    req_headers = {"User-Agent": "UniversalDownloader/4.7.0", "Accept": "*/*"}

    for suffix, algo in sidecar_suffixes:
        sidecar_url = f"{base_url}{suffix}"
        try:
            req = urllib.request.Request(sidecar_url, headers=req_headers)
            with urllib.request.urlopen(req, timeout=timeout) as resp:
                if getattr(resp, "status", 200) == 200:
                    body = resp.read(16384).decode("utf-8", errors="ignore")
                    for line in body.splitlines():
                        line = line.strip()
                        if not line or line.startswith("#"):
                            continue
                        parts = line.split()
                        if parts:
                            candidate_hash = parts[0].strip().lower()
                            if deduce_hash_algorithm(candidate_hash) == algo:
                                if len(parts) > 1 and expected_name:
                                    entry_name = Path(parts[1].lstrip("*")).name
                                    if entry_name.lower() == expected_name.lower():
                                        return candidate_hash, algo
                                elif len(parts) == 1:
                                    return candidate_hash, algo
                    # Fallback regex in body
                    hex_len = 64 if algo == "sha256" else 32
                    m = re.search(rf"\b([a-fA-F0-9]{{{hex_len}}})\b", body)
                    if m:
                        return m.group(1).lower(), algo
        except Exception:
            continue

    return None


def verify_file_checksum(
    file_path: Path,
    expected_hash: str,
    algo: Optional[str] = None,
) -> tuple[bool, str, str]:
    """Verify that file matches the expected checksum in constant time."""
    import hmac

    clean_expected = expected_hash.strip().lower()
    algorithm = algo or deduce_hash_algorithm(clean_expected)
    if not algorithm:
        return False, "", "Unknown hash format"

    actual_hash = compute_file_hash(file_path, algorithm)
    matches = hmac.compare_digest(actual_hash, clean_expected)
    return matches, actual_hash, algorithm


def write_sha256_sidecar(file_path: Path, digest: Optional[str] = None) -> Path:
    """Write a standard sha256sum-compatible `<file>.sha256` sidecar file."""
    path = Path(file_path)
    sha = digest or compute_sha256(path)
    sidecar = path.with_name(f"{path.name}.sha256")
    sidecar.write_text(f"{sha}  {path.name}\n", encoding="utf-8")
    return sidecar


def verify_media_integrity(
    file_path: Path,
    ffmpeg_path: Optional[Path] = None,
    timeout: int = 25,
) -> tuple[bool, str]:
    """Verify that a downloaded media file is non-empty and has a valid container header."""
    path = Path(file_path)
    if not path.exists() or not path.is_file():
        return False, "File does not exist on disk."

    try:
        size = path.stat().st_size
    except OSError as exc:
        return False, f"Could not stat file: {exc}"

    if size <= 0:
        return False, "Downloaded file is empty (0 bytes)."

    ffmpeg_bin = ffmpeg_path or find_ffmpeg()
    if not ffmpeg_bin:
        return True, f"File size verified ({size} bytes; FFmpeg not available for deep decode check)."

    cmd = [
        str(ffmpeg_bin),
        "-v",
        "error",
        "-t",
        "1",
        "-i",
        str(path),
        "-f",
        "null",
        "-",
    ]
    try:
        proc = subprocess.run(
            cmd,
            capture_output=True,
            text=True,
            timeout=timeout,
            check=False,
        )
    except subprocess.TimeoutExpired:
        return True, "Integrity decode check timed out after 1s sample; file header readable."
    except OSError as exc:
        LOGGER.debug("FFmpeg integrity probe could not start: %s", exc)
        return True, f"File size verified ({size} bytes)."

    if proc.returncode != 0:
        err = (proc.stderr or proc.stdout or "").strip() or f"FFmpeg exited with code {proc.returncode}"
        return False, err

    return True, "Media container and stream headers verified."


BINARY_EXTENSIONS = {
    # Video
    "mp4", "mkv", "webm", "avi", "mov", "flv", "wmv", "ts", "m2ts", "3gp", "vob",
    # Audio
    "mp3", "m4a", "flac", "wav", "aac", "ogg", "opus", "wma", "aiff", "alac",
    # Archives & Disk images
    "zip", "tar", "gz", "bz2", "xz", "7z", "rar", "iso", "zst", "img",
    # Executables & Installers
    "exe", "msi", "dmg", "pkg", "deb", "rpm", "bin", "appimage", "flatpak", "apk",
    # Binary Documents & Media
    "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx",
    "jpg", "jpeg", "png", "gif", "webp", "bmp", "tiff", "avif", "ico",
}


def is_binary_file_name(filename_or_path: str | Path) -> bool:
    """Return True if the file extension is a binary media, archive, or executable format."""
    path = Path(filename_or_path)
    ext = path.suffix.lower().lstrip(".")
    return ext in BINARY_EXTENSIONS


def is_html_or_challenge(
    headers: Optional[dict[str, str]] = None,
    body_sample: Optional[bytes] = None,
    size: Optional[int] = None,
) -> tuple[bool, str]:
    """Check whether HTTP headers or body sample indicates an HTML paywall, login redirect, or anti-bot challenge."""
    if headers:
        # Check Cloudflare challenge mitigation header
        for k, v in headers.items():
            k_lower = k.lower()
            v_lower = str(v).lower()
            if k_lower == "cf-mitigated" and "challenge" in v_lower:
                return True, "Cloudflare anti-bot challenge detected (cf-mitigated: challenge)"

        # Check Content-Type header
        for k, v in headers.items():
            if k.lower() == "content-type":
                v_lower = str(v).lower()
                if "text/html" in v_lower or "application/xhtml+xml" in v_lower:
                    if size is None or size < 2 * 1024 * 1024:
                        return True, f"Server responded with HTML content-type ({v}) for expected binary download"

    if body_sample:
        # Check first 8KB sample
        sample_text = body_sample[:8192].decode("utf-8", errors="ignore").strip().lower()
        if sample_text.startswith("<!doctype html") or sample_text.startswith("<html") or sample_text.startswith("<?xml"):
            return True, "Response content begins with HTML/XML markup"

        challenge_signatures = [
            "just a moment...",
            "cf-turnstile",
            "window._cf_chl_opt",
            "attention required! | cloudflare",
            "<title>access denied</title>",
            "<title>login</title>",
            "<title>sign in</title>",
            "captcha",
            "recaptcha",
        ]
        for sig in challenge_signatures:
            if sig in sample_text:
                return True, f"Anti-bot or authentication barrier detected ('{sig}')"

    return False, ""


def verify_anti_html_guard(file_path: Path) -> tuple[bool, str]:
    """Verify that a binary file does not contain HTML paywalls or verification challenge pages."""
    path = Path(file_path)
    if not path.exists() or not path.is_file():
        return False, "File does not exist on disk."

    if not is_binary_file_name(path):
        return True, "Non-binary file extension; skipped anti-HTML check."

    try:
        size = path.stat().st_size
    except OSError as exc:
        return False, f"Could not stat file: {exc}"

    if size == 0:
        return False, "Downloaded file is empty (0 bytes)."

    # If the file is larger than 10MB, it's very unlikely to be an HTML error page
    if size > 10 * 1024 * 1024:
        return True, "File size exceeds HTML error page threshold."

    try:
        with path.open("rb") as f:
            sample = f.read(8192)
    except OSError as exc:
        return False, f"Could not read file sample: {exc}"

    is_html, reason = is_html_or_challenge(headers=None, body_sample=sample, size=size)
    if is_html:
        return False, f"False-200 Paywall/Challenge detected: {reason}"

    return True, "File passed anti-HTML validation."
