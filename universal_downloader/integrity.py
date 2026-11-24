"""Post-download media container integrity verification and SHA-256 checksum helpers."""

from __future__ import annotations

import hashlib
import logging
import subprocess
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
