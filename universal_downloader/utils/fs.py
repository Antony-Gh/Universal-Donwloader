"""Filesystem helpers, filename sanitization, and path safety checks."""

from __future__ import annotations

import html
import json
import logging
import re
import subprocess
import sys
from pathlib import Path
from typing import Any, Optional

from universal_downloader.exceptions import DownloadError
from universal_downloader.models import Platform

LOGGER = logging.getLogger("universal_downloader")

INVALID_FILENAME_CHARS = re.compile(r'[<>:"/\\|?*\x00-\x1f]')
WINDOWS_RESERVED_NAMES = {
    "CON",
    "PRN",
    "AUX",
    "NUL",
    *(f"COM{i}" for i in range(1, 10)),
    *(f"LPT{i}" for i in range(1, 10)),
}


UNICODE_WINDOWS_REPLACEMENTS: dict[str, str] = {
    '"': "＂",  # U+FF02 Fullwidth Quotation Mark
    ":": "：",  # U+FF1A Fullwidth Colon
    "?": "？",  # U+FF1F Fullwidth Question Mark
    "*": "＊",  # U+FF0A Fullwidth Asterisk
    "|": "｜",  # U+FF5C Fullwidth Vertical Line
    "<": "＜",  # U+FF1C Fullwidth Less-Than Sign
    ">": "＞",  # U+FF1E Fullwidth Greater-Than Sign
    "/": "⧸",  # U+29F8 Big Solidus
    "\\": "⧹",  # U+29F9 Big Reverse Solidus
}


def sanitize_filename_unicode(name: str, fallback: str = "download", max_length: int = 180) -> str:
    """Sanitize arbitrary strings into safe Windows filesystem basenames using visual full-width Unicode characters.

    Preserves exact human readability instead of destructive underscores:
    e.g. 'Episode 1: Who Are You? [1080p]' -> 'Episode 1： Who Are You？ [1080p]'
    """
    raw = html.unescape(name or "")
    out_chars: list[str] = []
    for c in raw:
        if c in UNICODE_WINDOWS_REPLACEMENTS:
            out_chars.append(UNICODE_WINDOWS_REPLACEMENTS[c])
        elif ord(c) < 0x20 or ord(c) == 0x7F:
            out_chars.append(" ")
        else:
            out_chars.append(c)
    out = "".join(out_chars)
    while "  " in out:
        out = out.replace("  ", " ")
    out = out.strip(" .")
    if len(out) > max_length:
        out = out[:max_length].rstrip(" .")

    stem = out.split(".")[0].upper()
    if stem in WINDOWS_RESERVED_NAMES or any(
        stem.startswith(prefix) and len(stem) == 4 and stem[3].isdigit() for prefix in ("COM", "LPT")
    ):
        out = "_" + out
    return out or fallback


def sanitize_filename(name: str, fallback: str = "download", unicode_replace: bool = False) -> str:
    """Sanitize arbitrary strings into safe filesystem basenames."""
    if unicode_replace:
        return sanitize_filename_unicode(name, fallback=fallback)
    name = html.unescape(name or "")
    name = INVALID_FILENAME_CHARS.sub("_", name)
    name = re.sub(r"\s+", " ", name)
    name = name.strip(" .")

    if not name:
        name = fallback

    if name.upper() in WINDOWS_RESERVED_NAMES:
        name = "_" + name

    return name[:180].rstrip(" .") or fallback


_CLICKBAIT_TAGS_RE = re.compile(
    r"[\(\[\{]\s*(?:"
    r"official\s+(?:music\s+|lyric\s+|hd\s+|4k\s+)?(?:video|audio|visualizer|mv)"
    r"|music\s+video|lyric\s+video|lyrics?|audio\s+only|full\s+(?:video|song|hd)"
    r"|visualizer|remastered(?:\s+\d{4})?|mv|hd|hq|uhd|4k|8k|1080p|720p|60\s*fps|4k\s*60\s*fps"
    r"|explicit|clean\s+version|radio\s+edit"
    r")\s*[\)\]\}]",
    re.IGNORECASE,
)
_EMOJI_RE = re.compile(
    "["
    "\U0001F300-\U0001FAFF"
    "\U00002600-\U000027BF"
    "\U0000FE00-\U0000FE0F"
    "\U0001F1E6-\U0001F1FF"
    "]+",
    flags=re.UNICODE,
)


def clean_title(title: str, fallback: str = "download") -> str:
    """Strip clickbait brackets, resolution badges, and emojis from media titles."""
    raw = html.unescape(title or "")
    cleaned = _CLICKBAIT_TAGS_RE.sub("", raw)
    cleaned = _EMOJI_RE.sub("", cleaned)
    # Remove empty brackets or stray separator sequences left behind
    cleaned = re.sub(r"[\(\[\{]\s*[\)\]\}]", "", cleaned)
    cleaned = re.sub(r"\s*[\|]\s*$", "", cleaned)
    cleaned = re.sub(r"\s+-\s*$", "", cleaned)
    cleaned = re.sub(r"\s+", " ", cleaned).strip(" -|.")

    if not cleaned:
        return sanitize_filename(raw, fallback=fallback)
    return sanitize_filename(cleaned, fallback=fallback)


def rename_with_clean_title(path: Path, title: Optional[str] = None) -> Path:
    """Rename a downloaded file in-place using its sanitized, de-cluttered title."""
    if not path.exists() or not path.is_file():
        return path

    target_stem = clean_title(title or path.stem, fallback=path.stem or "download")
    if target_stem == path.stem:
        return path

    candidate = path.parent / f"{target_stem}{path.suffix}"
    if candidate.resolve() == path.resolve():
        return path

    final_path = unique_path(candidate)
    ensure_inside_directory(path.parent, final_path)
    try:
        path.rename(final_path)
        return final_path.resolve()
    except OSError as exc:
        LOGGER.debug("Could not rename '%s' to '%s': %s", path, final_path, exc)
        return path


def ensure_inside_directory(base: Path, candidate: Path) -> Path:
    """Enforce that candidate path stays securely inside base directory."""
    base_resolved = base.resolve()
    candidate_resolved = candidate.resolve()

    try:
        candidate_resolved.relative_to(base_resolved)
    except ValueError as exc:
        raise DownloadError(
            f"Security violation: path {candidate} escaped boundary {base}."
        ) from exc

    return candidate_resolved


def unique_path(path: Path) -> Path:
    """Return non-colliding path by incrementing numeric suffix if needed."""
    if not path.exists():
        return path

    stem = path.stem
    suffix = path.suffix
    parent = path.parent

    for index in range(1, 100000):
        candidate = parent / f"{stem} ({index}){suffix}"
        if not candidate.exists():
            return candidate

    raise DownloadError(f"Could not create a unique filename for: {path.name}")


def send_to_trash(file_path: Path | str) -> bool:
    """Send a file or directory to the OS Recycle Bin / Trash rather than permanently deleting."""
    path = Path(file_path).resolve()
    if not path.exists():
        return False

    # 1. Try send2trash if available
    try:
        import send2trash
        send2trash.send2trash(str(path))
        return True
    except ImportError:
        pass
    except Exception as exc:
        LOGGER.debug("send2trash library error: %s", exc)

    # 2. Windows shell Recycle Bin via PowerShell / VisualBasic FileSystem
    if sys.platform.startswith("win"):
        try:
            cmd = [
                "powershell.exe",
                "-NoProfile",
                "-NonInteractive",
                "-Command",
                f'Add-Type -AssemblyName Microsoft.VisualBasic; [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile("{path}", "OnlyErrorDialogs", "SendToRecycleBin")',
            ]
            res = subprocess.run(cmd, capture_output=True, text=True, check=False, timeout=10)
            if res.returncode == 0:
                return True
        except Exception as exc:
            LOGGER.debug("Windows PowerShell trash failed: %s", exc)

    # 3. macOS Finder trash
    elif sys.platform == "darwin":
        try:
            cmd = ["osascript", "-e", f'tell application "Finder" to delete POSIX file "{path}"']
            res = subprocess.run(cmd, capture_output=True, text=True, check=False, timeout=10)
            if res.returncode == 0:
                return True
        except Exception as exc:
            LOGGER.debug("macOS trash failed: %s", exc)

    # 4. Linux gio trash
    else:
        try:
            cmd = ["gio", "trash", str(path)]
            res = subprocess.run(cmd, capture_output=True, text=True, check=False, timeout=10)
            if res.returncode == 0:
                return True
        except Exception as exc:
            LOGGER.debug("Linux gio trash failed: %s", exc)

    # Fallback to standard deletion
    try:
        if path.is_dir():
            import shutil
            shutil.rmtree(path)
        else:
            path.unlink()
        return True
    except OSError:
        return False


def platform_directory(platform: Platform) -> str:
    if platform == Platform.TWITTER:
        return "twitter"
    return platform.value


def safe_json_value(value: Any) -> Any:
    if value is None:
        return None

    if isinstance(value, (str, int, float, bool)):
        return value

    if isinstance(value, (list, tuple)):
        return [safe_json_value(item) for item in value]

    if isinstance(value, dict):
        return {str(key): safe_json_value(val) for key, val in value.items()}

    return str(value)


def compact_metadata(info: dict[str, Any], original_url: str) -> dict[str, Any]:
    keys = (
        "id",
        "title",
        "description",
        "uploader",
        "uploader_id",
        "channel",
        "channel_id",
        "creator",
        "webpage_url",
        "upload_date",
        "timestamp",
        "duration",
        "width",
        "height",
        "fps",
        "ext",
        "format_id",
        "format",
        "resolution",
        "thumbnail",
        "playlist",
        "playlist_index",
        "playlist_title",
        "categories",
        "tags",
    )

    result: dict[str, Any] = {
        "original_url": original_url,
    }

    for key in keys:
        if key in info and info[key] is not None:
            result[key] = safe_json_value(info[key])

    return result


def write_metadata_file(
    path: Path,
    info: dict[str, Any],
    original_url: str,
) -> Optional[Path]:
    metadata = compact_metadata(info, original_url)
    metadata_path = path.with_suffix(path.suffix + ".json")

    try:
        metadata_path.write_text(
            json.dumps(metadata, ensure_ascii=False, indent=2),
            encoding="utf-8",
        )
        return metadata_path
    except OSError:
        LOGGER.exception("Unable to write metadata: %s", metadata_path)
        return None


def preferred_media_filename(info: dict[str, Any]) -> Optional[str]:
    """Build uploader_uploader_id_id.ext from download metadata."""
    media_id = info.get("id")
    if media_id is None:
        return None

    uploader = sanitize_filename(
        str(info.get("uploader") or "unknown"),
        "unknown",
    )
    uploader_id = sanitize_filename(
        str(info.get("uploader_id") or "unknown"),
        "unknown",
    )
    video_id = sanitize_filename(str(media_id), "unknown")
    extension = str(info.get("ext") or "mp4").lstrip(".")

    return f"{uploader}_{uploader_id}_{video_id}.{extension}"


def rename_media_file(
    path: Path,
    info: dict[str, Any],
    base_dir: Path,
) -> Path:
    """Rename a downloaded file to metadata-based filename if appropriate."""
    preferred_name = preferred_media_filename(info)
    if not preferred_name:
        return path

    destination = ensure_inside_directory(
        base_dir,
        path.parent / preferred_name,
    )
    destination = unique_path(destination)

    if path.resolve() == destination.resolve():
        return path

    metadata_path = path.with_suffix(path.suffix + ".json")
    path.replace(destination)

    if metadata_path.exists():
        metadata_destination = destination.with_suffix(
            destination.suffix + ".json"
        )
        metadata_path.replace(unique_path(metadata_destination))

    return destination


def set_sparse_file(path: Path | str, sparse: bool = True) -> bool:
    """Mark or unmark a file as sparse on Windows NTFS/ReFS using FSCTL_SET_SPARSE."""
    import sys
    if sys.platform != "win32":
        return False
    try:
        import ctypes
        from ctypes import wintypes

        target = Path(path).resolve()
        if not target.exists():
            return False

        FSCTL_SET_SPARSE = 0x000900C4
        kernel32 = ctypes.windll.kernel32

        FILE_GENERIC_READ = 0x80000000
        FILE_GENERIC_WRITE = 0x40000000
        OPEN_EXISTING = 3
        FILE_ATTRIBUTE_NORMAL = 0x80
        FILE_SHARE_READ = 1
        FILE_SHARE_WRITE = 2

        handle = kernel32.CreateFileW(
            str(target),
            FILE_GENERIC_READ | FILE_GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            None,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            None,
        )
        if handle == -1 or handle == 0:
            return False

        try:
            class FILE_SET_SPARSE_BUFFER(ctypes.Structure):
                _fields_ = [("SetSparse", wintypes.BOOLEAN)]

            buf = FILE_SET_SPARSE_BUFFER(SetSparse=bool(sparse))
            bytes_returned = wintypes.DWORD(0)

            res = kernel32.DeviceIoControl(
                handle,
                FSCTL_SET_SPARSE,
                ctypes.byref(buf),
                ctypes.sizeof(buf),
                None,
                0,
                ctypes.byref(bytes_returned),
                None,
            )
            return bool(res)
        finally:
            kernel32.CloseHandle(handle)
    except Exception as exc:
        LOGGER.debug("Could not set sparse file flag on '%s': %s", path, exc)
        return False


def preallocate_file(path: Path | str, size_bytes: int) -> bool:
    """Pre-allocate a file to the desired length instantly using sparse file support on Windows."""
    import sys
    try:
        target = Path(path).resolve()
        target.parent.mkdir(parents=True, exist_ok=True)
        with open(target, "a+b") as f:
            if sys.platform == "win32":
                set_sparse_file(target, True)
            f.truncate(size_bytes)
        return True
    except Exception as exc:
        LOGGER.debug("Failed to preallocate file '%s': %s", path, exc)
        return False


def read_windows_clipboard_unicode_text() -> Optional[str]:
    """Read CF_UNICODETEXT from Windows clipboard via isolated WinDLL 64-bit prototypes."""
    if not sys.platform.startswith("win"):
        return None

    import ctypes
    from ctypes import wintypes

    try:
        user32 = ctypes.WinDLL("user32", use_last_error=True)
        kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)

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

        if not user32.OpenClipboard(None):
            return None

        try:
            CF_UNICODETEXT = 13
            h_data = user32.GetClipboardData(CF_UNICODETEXT)
            if not h_data:
                return None
            p_data = kernel32.GlobalLock(h_data)
            if not p_data:
                return None
            try:
                return ctypes.c_wchar_p(p_data).value
            finally:
                kernel32.GlobalUnlock(h_data)
        finally:
            user32.CloseClipboard()
    except Exception as exc:
        LOGGER.debug("Win32 clipboard read failed: %s", exc)
        return None
