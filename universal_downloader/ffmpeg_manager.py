"""FFmpeg discovery, auto-download, and runtime dependency management.

Ensures FFmpeg and FFprobe are transparently available without requiring
manual user installation or interrupting the user workflow.
"""

from __future__ import annotations

import io
import logging
import os
import platform
import shutil
import stat
import subprocess
import sys
import tarfile
import tempfile
import urllib.request
import zipfile
from pathlib import Path
from typing import Callable, Optional

LOGGER = logging.getLogger("universal_downloader")

# Prebuilt static builds from official yt-dlp release repositories
FFMPEG_DOWNLOAD_URLS = {
    "windows_x64": "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip",
    "linux_x64": "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-linux64-gpl.tar.xz",
    "linux_arm64": "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-linuxarm64-gpl.tar.xz",
    "macos_universal": "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-osx64-gpl.zip",
}

FFMPEG_FALLBACK_URLS = {
    "windows_x64": [
        "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip",
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip",
    ]
}


def suppress_windows_error_dialogs() -> None:
    """Disable Windows modal dialog popups for missing DLLs and critical errors.

    Prevents blocking system error boxes (such as missing avdevice-62.dll,
    avfilter-11.dll, avcodec-62.dll, avformat-62.dll) when broken third-party or OEM
    binaries are encountered on PATH.
    """
    if sys.platform == "win32":
        try:
            import ctypes
            from ctypes import wintypes

            # SEM_FAILCRITICALERRORS = 0x0001: Return error code to caller, don't show message box
            # SEM_NOGPFAULTERRORBOX  = 0x0002: Do not display Windows Error Reporting dialog
            # SEM_NOOPENFILEERRORBOX = 0x8000: Do not show message box on missing files
            SEM_FAILCRITICALERRORS = 0x0001
            SEM_NOGPFAULTERRORBOX = 0x0002
            SEM_NOOPENFILEERRORBOX = 0x8000
            flags = SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX
            kernel32 = ctypes.WinDLL("kernel32", use_last_error=False)
            kernel32.SetErrorMode.argtypes = [wintypes.UINT]
            kernel32.SetErrorMode.restype = wintypes.UINT
            kernel32.SetErrorMode(flags)
            if hasattr(kernel32, "SetThreadErrorMode"):
                kernel32.SetThreadErrorMode.argtypes = [wintypes.DWORD, ctypes.POINTER(wintypes.DWORD)]
                kernel32.SetThreadErrorMode.restype = wintypes.BOOL
                kernel32.SetThreadErrorMode(flags, None)
        except Exception:
            pass


def is_binary_runnable(binary: Path) -> bool:
    """Verify an executable binary can run without missing DLL or system runtime faults.

    Guarantees no modal error dialogs pop up on Windows (e.g. avdevice-62.dll / avcodec-62.dll missing).
    """
    suppress_windows_error_dialogs()
    try:
        if not binary.is_file():
            return False

        creationflags = 0
        if sys.platform == "win32":
            creationflags |= getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)

        proc = subprocess.run(
            [str(binary), "-version"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=creationflags,
            timeout=3,
        )
        # On Windows, missing DLL returns STATUS_DLL_NOT_FOUND (0xC0000135 / -1073741515)
        # Any non-zero returncode indicates broken binary or missing libraries
        return proc.returncode == 0
    except Exception:
        return False


def sanitize_system_path_for_ffmpeg() -> None:
    """Inspect system PATH and remove directories containing broken ffmpeg/ffprobe binaries.

    Prevents third-party OEM software (e.g. Lenovo Vantage, Lenovo Legion/LOQ utilities,
    OBS Studio, Nahimic) with incomplete dynamic FFmpeg builds from triggering modal system
    error dialogs (e.g. missing avdevice-62.dll, avfilter-11.dll, avcodec-62.dll, avformat-62.dll)
    when invoked by yt-dlp or child processes.
    """
    suppress_windows_error_dialogs()
    current_path = os.environ.get("PATH", "")
    if not current_path:
        return

    exe_name = "ffmpeg.exe" if sys.platform == "win32" else "ffmpeg"
    probe_name = "ffprobe.exe" if sys.platform == "win32" else "ffprobe"

    cleaned_dirs: list[str] = []
    seen_dirs: set[str] = set()

    for dir_entry in current_path.split(os.pathsep):
        if not dir_entry:
            continue
        normalized = os.path.normpath(dir_entry).lower() if sys.platform == "win32" else os.path.normpath(dir_entry)
        if normalized in seen_dirs:
            continue
        seen_dirs.add(normalized)

        p = Path(dir_entry)
        ff_candidate = p / exe_name
        probe_candidate = p / probe_name

        has_ff = False
        has_probe = False
        try:
            has_ff = ff_candidate.is_file()
        except (PermissionError, OSError):
            pass
        try:
            has_probe = probe_candidate.is_file()
        except (PermissionError, OSError):
            pass

        if has_ff or has_probe:
            ff_ok = not has_ff or is_binary_runnable(ff_candidate)
            probe_ok = not has_probe or is_binary_runnable(probe_candidate)
            if not ff_ok or not probe_ok:
                LOGGER.info(
                    "Excluding broken FFmpeg/FFprobe directory from PATH to prevent DLL missing crashes: %s",
                    dir_entry,
                )
                continue

        cleaned_dirs.append(dir_entry)

    os.environ["PATH"] = os.pathsep.join(cleaned_dirs)


# Ensure Windows error suppression and PATH hygiene are active as soon as module loads
suppress_windows_error_dialogs()
sanitize_system_path_for_ffmpeg()


def get_local_bin_dir() -> Path:
    """Return the application binary cache directory across platforms."""
    system = sys.platform
    if system == "win32":
        base = os.environ.get("LOCALAPPDATA") or str(Path.home() / "AppData" / "Local")
        bin_dir = Path(base) / "UniversalDownloader" / "bin"
    elif system == "darwin":
        bin_dir = Path.home() / "Library" / "Application Support" / "UniversalDownloader" / "bin"
    else:
        # Linux and other Unixes
        data_home = os.environ.get("XDG_DATA_HOME") or str(Path.home() / ".local" / "share")
        bin_dir = Path(data_home) / "UniversalDownloader" / "bin"

    try:
        bin_dir.mkdir(parents=True, exist_ok=True)
    except (PermissionError, OSError):
        # Fallback to workspace bin directory if user directory has restricted access
        fallback = Path.cwd() / ".universal_downloader" / "bin"
        try:
            fallback.mkdir(parents=True, exist_ok=True)
            return fallback
        except (PermissionError, OSError):
            pass

    return bin_dir


def _candidate_ffmpeg_paths() -> list[Path]:
    """Return ordered list of locations where FFmpeg might reside."""
    system = sys.platform
    exe_name = "ffmpeg.exe" if system == "win32" else "ffmpeg"
    candidates: list[Path] = []

    # 1. Explicit environment variable override
    env_ffmpeg = os.environ.get("FFMPEG_PATH") or os.environ.get("FFMPEG_BINARY")
    if env_ffmpeg:
        candidates.append(Path(env_ffmpeg))

    # 2. Local app data bin cache
    candidates.append(get_local_bin_dir() / exe_name)

    # 3. Next to current running Python executable / PyInstaller standalone
    exe_dir = Path(sys.executable).parent
    candidates.append(exe_dir / exe_name)
    candidates.append(exe_dir / "bin" / exe_name)
    candidates.append(exe_dir / "ffmpeg" / exe_name)

    # 4. Next to downloader.py or project root
    cwd = Path.cwd()
    candidates.append(cwd / exe_name)
    candidates.append(cwd / "bin" / exe_name)

    # 5. Standard Windows installation paths
    if system == "win32":
        user_profile = Path(os.environ.get("USERPROFILE", Path.home()))
        local_app_data = Path(os.environ.get("LOCALAPPDATA", user_profile / "AppData" / "Local"))
        candidates.extend([
            Path(r"C:\ffmpeg\bin") / exe_name,
            Path(r"C:\Program Files\ffmpeg\bin") / exe_name,
            Path(r"C:\Program Files (x86)\ffmpeg\bin") / exe_name,
            Path(r"C:\ProgramData\chocolatey\bin") / exe_name,
            user_profile / "scoop" / "shims" / exe_name,
            user_profile / "scoop" / "apps" / "ffmpeg" / "current" / "bin" / exe_name,
            local_app_data / "Microsoft" / "WinGet" / "Links" / exe_name,
        ])
    elif system == "darwin":
        candidates.extend([
            Path("/opt/homebrew/bin") / exe_name,
            Path("/usr/local/bin") / exe_name,
            Path("/usr/bin") / exe_name,
        ])
    else:
        candidates.extend([
            Path("/usr/bin") / exe_name,
            Path("/usr/local/bin") / exe_name,
            Path("/opt/ffmpeg/bin") / exe_name,
        ])

    return candidates


def _heal_local_bin_dlls(target_dir: Path) -> None:
    """If target_dir contains dynamic ffmpeg/ffprobe, ensure all required DLLs are present."""
    if sys.platform != "win32":
        return
    suppress_windows_error_dialogs()
    ff = target_dir / "ffmpeg.exe"
    probe = target_dir / "ffprobe.exe"
    needs_repair = (ff.is_file() and not is_binary_runnable(ff)) or (probe.is_file() and not is_binary_runnable(probe))
    if not needs_repair:
        return

    donor_dirs = [
        Path(sys.executable).parent,
        Path(sys.executable).parent / "dist",
        Path.cwd(),
        Path.cwd() / "dist",
        Path(r"C:\ffmpeg\bin"),
        Path(r"C:\Program Files\ffmpeg\bin"),
        Path(r"C:\Program Files (x86)\ffmpeg\bin"),
        Path(os.environ.get("USERPROFILE", "")) / "scoop" / "apps" / "ffmpeg" / "current" / "bin",
        Path(r"C:\Program Files\Lenovo"),
        Path(r"C:\ProgramData\Lenovo"),
        Path(r"C:\Program Files\obs-studio\bin\64bit"),
    ]
    for donor in donor_dirs:
        try:
            if donor.is_dir():
                dlls = list(donor.glob("*.dll"))
                if dlls:
                    for dll in dlls:
                        target_file = target_dir / dll.name
                        if not target_file.exists():
                            shutil.copy2(dll, target_file)
                    if (not ff.is_file() or is_binary_runnable(ff)) and (not probe.is_file() or is_binary_runnable(probe)):
                        LOGGER.info("Restored missing FFmpeg dynamic libraries to %s from %s.", target_dir, donor)
                        break
        except Exception:
            continue

    # If still not runnable after donor search, clean broken binaries so fresh static build can install cleanly
    try:
        if ff.is_file() and not is_binary_runnable(ff):
            LOGGER.warning("Removing non-functional FFmpeg binary from %s to allow clean static download.", ff)
            ff.unlink()
        if probe.is_file() and not is_binary_runnable(probe):
            LOGGER.warning("Removing non-functional FFprobe binary from %s to allow clean static download.", probe)
            probe.unlink()
    except Exception:
        pass


def find_ffmpeg() -> Optional[Path]:
    """Search for a viable ffmpeg binary and ensure its folder is in PATH.

    Prioritizes isolated local application binaries over global PATH to avoid
    broken third-party or OEM shared builds.
    """
    suppress_windows_error_dialogs()
    system = sys.platform
    exe_name = "ffmpeg.exe" if system == "win32" else "ffmpeg"

    local_bin = get_local_bin_dir()
    _heal_local_bin_dlls(local_bin)

    # 1. Check candidate paths in priority order (local isolated cache first)
    for candidate in _candidate_ffmpeg_paths():
        try:
            if candidate.is_file() and is_binary_runnable(candidate):
                resolved = candidate.resolve()
                _ensure_in_path(resolved.parent)
                return resolved
        except (PermissionError, OSError):
            continue

    # 2. System PATH (fallback only if candidates in known locations were not found)
    found = shutil.which("ffmpeg") or (shutil.which(exe_name) if system == "win32" else None)
    if found:
        found_path = Path(found).resolve()
        if is_binary_runnable(found_path):
            _ensure_in_path(found_path.parent)
            return found_path

    return None


def find_ffprobe() -> Optional[Path]:
    """Search for a viable ffprobe binary.

    Prioritizes isolated local application binaries over global PATH to avoid
    broken third-party or OEM shared builds.
    """
    suppress_windows_error_dialogs()
    system = sys.platform
    exe_name = "ffprobe.exe" if system == "win32" else "ffprobe"

    local_bin = get_local_bin_dir()
    _heal_local_bin_dlls(local_bin)

    # 1. Check candidate paths in priority order (local isolated cache first)
    for candidate in _candidate_ffmpeg_paths():
        probe_candidate = candidate.with_name(exe_name)
        try:
            if probe_candidate.is_file() and is_binary_runnable(probe_candidate):
                return probe_candidate.resolve()
        except (PermissionError, OSError):
            continue

    # 2. System PATH (fallback only)
    found = shutil.which("ffprobe") or (shutil.which(exe_name) if system == "win32" else None)
    if found:
        found_path = Path(found).resolve()
        if is_binary_runnable(found_path):
            return found_path

    return None


def _ensure_in_path(directory: Path) -> None:
    """Prepend directory to process PATH if not already present."""
    dir_str = str(directory)
    current_path = os.environ.get("PATH", "")
    paths = current_path.split(os.pathsep)
    if dir_str not in paths:
        os.environ["PATH"] = f"{dir_str}{os.pathsep}{current_path}"


def get_download_url() -> Optional[str]:
    """Determine the appropriate static build URL for current OS and architecture."""
    system = sys.platform
    machine = platform.machine().lower()

    if system == "win32":
        return FFMPEG_DOWNLOAD_URLS["windows_x64"]
    if system == "darwin":
        return FFMPEG_DOWNLOAD_URLS["macos_universal"]
    if system.startswith("linux"):
        if "arm" in machine or "aarch64" in machine:
            return FFMPEG_DOWNLOAD_URLS["linux_arm64"]
        return FFMPEG_DOWNLOAD_URLS["linux_x64"]

    return None


def download_and_install_ffmpeg(
    progress_callback: Optional[Callable[[str], None]] = None,
) -> Optional[Path]:
    """Download and unpack static FFmpeg binaries into the local user cache directory."""
    suppress_windows_error_dialogs()
    url = get_download_url()
    if not url:
        LOGGER.warning("No prebuilt FFmpeg distribution URL available for platform '%s'.", sys.platform)
        return None

    candidate_urls = [url]
    system = sys.platform
    if system == "win32":
        candidate_urls.extend(FFMPEG_FALLBACK_URLS.get("windows_x64", []))

    bin_dir = get_local_bin_dir()
    exe_name = "ffmpeg.exe" if system == "win32" else "ffmpeg"
    probe_name = "ffprobe.exe" if system == "win32" else "ffprobe"
    final_ffmpeg = bin_dir / exe_name

    for target_url in candidate_urls:
        msg = f"Auto-downloading standalone FFmpeg engine from {target_url} to {bin_dir}..."
        LOGGER.info(msg)
        if progress_callback:
            progress_callback(msg)

        req = urllib.request.Request(
            target_url,
            headers={"User-Agent": "UniversalDownloader/1.0 (Turnkey Media Client)"},
        )

        try:
            with urllib.request.urlopen(req, timeout=60) as resp:
                total_size = resp.headers.get("Content-Length")
                total_bytes = int(total_size) if total_size else 0

                downloaded = 0
                temp_archive = tempfile.NamedTemporaryFile(delete=False, suffix=".download")
                try:
                    while True:
                        chunk = resp.read(1024 * 64)
                        if not chunk:
                            break
                        temp_archive.write(chunk)
                        downloaded += len(chunk)
                        if total_bytes and downloaded % (1024 * 1024 * 5) < 1024 * 64:
                            pct = (downloaded / total_bytes) * 100
                            p_msg = f"Downloading FFmpeg: {pct:.1f}% ({downloaded // (1024*1024)} MB)"
                            LOGGER.info(p_msg)
                            if progress_callback:
                                progress_callback(p_msg)

                    temp_archive.close()

                    # Extract ffmpeg, ffprobe, and any companion dynamic libraries (.dll, .so, .dylib)
                    if target_url.endswith(".zip"):
                        with zipfile.ZipFile(temp_archive.name, "r") as zf:
                            for member in zf.namelist():
                                base_member = os.path.basename(member).lower()
                                if base_member in (exe_name.lower(), probe_name.lower()) or base_member.endswith(".dll"):
                                    target_path = bin_dir / os.path.basename(member)
                                    with zf.open(member) as src, open(target_path, "wb") as dst:
                                        shutil.copyfileobj(src, dst)
                                    if system != "win32":
                                        target_path.chmod(target_path.stat().st_mode | stat.S_IEXEC | stat.S_IXGRP | stat.S_IXOTH)
                    elif target_url.endswith((".tar.xz", ".tar.gz", ".tar.bz2")):
                        with tarfile.open(temp_archive.name, "r:*") as tf:
                            for member in tf.getmembers():
                                base_member = os.path.basename(member.name).lower()
                                if base_member in (exe_name.lower(), probe_name.lower()) or base_member.endswith((".so", ".dylib")):
                                    extracted_file = tf.extractfile(member)
                                    if extracted_file:
                                        target_path = bin_dir / os.path.basename(member.name)
                                        with open(target_path, "wb") as dst:
                                            shutil.copyfileobj(extracted_file, dst)
                                        if system != "win32":
                                            target_path.chmod(target_path.stat().st_mode | stat.S_IEXEC | stat.S_IXGRP | stat.S_IXOTH)

                finally:
                    try:
                        os.unlink(temp_archive.name)
                    except OSError:
                        pass

            if final_ffmpeg.is_file() and is_binary_runnable(final_ffmpeg):
                _ensure_in_path(bin_dir)
                success_msg = f"Standalone FFmpeg ready at {final_ffmpeg}."
                LOGGER.info(success_msg)
                if progress_callback:
                    progress_callback(success_msg)
                return final_ffmpeg

        except Exception as exc:
            LOGGER.warning("Could not auto-download FFmpeg from %s: %s.", target_url, exc)
            continue

    return None


def ensure_ffmpeg(
    auto_download: bool = True,
    progress_callback: Optional[Callable[[str], None]] = None,
) -> Optional[Path]:
    """Ensure FFmpeg is available; automatically install static build if missing."""
    existing = find_ffmpeg()
    if existing:
        return existing

    if auto_download:
        return download_and_install_ffmpeg(progress_callback=progress_callback)

    return None


def is_ffmpeg_available() -> bool:
    """Check if FFmpeg is currently accessible."""
    return find_ffmpeg() is not None


DENO_DOWNLOAD_URLS = {
    "windows_x64": "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip",
    "windows_arm64": "https://github.com/denoland/deno/releases/latest/download/deno-aarch64-pc-windows-msvc.zip",
    "linux_x64": "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-unknown-linux-gnu.zip",
    "linux_arm64": "https://github.com/denoland/deno/releases/latest/download/deno-aarch64-unknown-linux-gnu.zip",
    "macos_x64": "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-apple-darwin.zip",
    "macos_arm64": "https://github.com/denoland/deno/releases/latest/download/deno-aarch64-apple-darwin.zip",
}


def get_deno_download_url() -> Optional[str]:
    """Determine the official Deno release zip URL for the current OS and CPU architecture."""
    system = sys.platform
    machine = platform.machine().lower()
    is_arm = "arm" in machine or "aarch64" in machine

    if system == "win32":
        return DENO_DOWNLOAD_URLS["windows_arm64" if is_arm else "windows_x64"]
    if system == "darwin":
        return DENO_DOWNLOAD_URLS["macos_arm64" if is_arm else "macos_x64"]
    if system.startswith("linux"):
        return DENO_DOWNLOAD_URLS["linux_arm64" if is_arm else "linux_x64"]
    return None


def find_deno() -> Optional[Path]:
    """Locate an existing Deno executable in the local bin cache, user profile, or PATH."""
    exe_name = "deno.exe" if sys.platform == "win32" else "deno"
    candidates: list[Path] = [
        get_local_bin_dir() / exe_name,
        Path.home() / ".deno" / "bin" / exe_name,
    ]
    if sys.platform == "win32":
        user_prof = os.environ.get("USERPROFILE", "")
        local_app = os.environ.get("LOCALAPPDATA", "")
        if user_prof:
            candidates.append(Path(user_prof) / ".deno" / "bin" / exe_name)
        if local_app:
            candidates.append(Path(local_app) / "Microsoft" / "WinGet" / "Links" / exe_name)

    for candidate in candidates:
        try:
            if candidate.is_file():
                _ensure_in_path(candidate.parent)
                return candidate.resolve()
        except OSError:
            continue

    which_deno = shutil.which("deno")
    if which_deno:
        p = Path(which_deno).resolve()
        if p.is_file():
            return p
    return None


def download_and_install_deno(
    progress_callback: Optional[Callable[[str], None]] = None,
) -> Optional[Path]:
    """Download and extract static Deno JS runtime into the local bin cache for YouTube EJS."""
    url = get_deno_download_url()
    if not url:
        LOGGER.warning("No prebuilt Deno distribution URL available for platform '%s'.", sys.platform)
        return None

    system = sys.platform
    bin_dir = get_local_bin_dir()
    exe_name = "deno.exe" if system == "win32" else "deno"
    final_deno = bin_dir / exe_name
    temp_archive = tempfile.NamedTemporaryFile(delete=False, suffix=".zip")

    try:
        msg = f"Auto-downloading standalone Deno JS runtime from {url} to {bin_dir}..."
        LOGGER.info(msg)
        if progress_callback:
            progress_callback(msg)

        req = urllib.request.Request(
            url,
            headers={"User-Agent": "UniversalDownloader/1.0 (Turnkey Media Client)"},
        )
        with urllib.request.urlopen(req, timeout=60) as resp:
            while True:
                chunk = resp.read(1024 * 64)
                if not chunk:
                    break
                temp_archive.write(chunk)
        temp_archive.close()

        with zipfile.ZipFile(temp_archive.name, "r") as zf:
            for member in zf.namelist():
                if os.path.basename(member).lower() == exe_name.lower():
                    with zf.open(member) as src, open(final_deno, "wb") as dst:
                        shutil.copyfileobj(src, dst)
                    if system != "win32":
                        final_deno.chmod(
                            final_deno.stat().st_mode | stat.S_IEXEC | stat.S_IXGRP | stat.S_IXOTH
                        )
                    break

        if final_deno.is_file():
            _ensure_in_path(bin_dir)
            LOGGER.info("Standalone Deno JS runtime ready at %s.", final_deno)
            return final_deno
    except Exception as exc:
        LOGGER.warning("Could not auto-download Deno JS runtime from %s: %s.", url, exc)
    finally:
        try:
            temp_archive.close()
        except Exception:
            pass
        try:
            os.unlink(temp_archive.name)
        except OSError:
            pass

    return None


def ensure_js_runtime(
    auto_download: bool = True,
    progress_callback: Optional[Callable[[str], None]] = None,
) -> Optional[Path]:
    """Ensure a JavaScript runtime is available for yt-dlp YouTube challenge solving."""
    existing = find_deno()
    if existing:
        return existing

    for runtime_name in ("node", "bun", "quickjs", "qjs"):
        found = shutil.which(runtime_name)
        if found and Path(found).is_file():
            return Path(found).resolve()

    if auto_download:
        return download_and_install_deno(progress_callback=progress_callback)

    return None


def repair_runtime_environment(auto_download: bool = True) -> dict[str, object]:
    """Verify and repair FFmpeg, Deno/JS runtime, and bundled yt-dlp + yt_dlp_ejs components."""
    yt_dlp_ver = ""
    try:
        import yt_dlp
        yt_dlp_ver = str(getattr(yt_dlp.version, "__version__", "") or "")
    except Exception:
        pass

    ejs_available = False
    ejs_ver = ""
    try:
        import yt_dlp_ejs
        ejs_available = True
        ejs_ver = str(getattr(yt_dlp_ejs, "__version__", "") or "bundled")
    except Exception:
        pass

    ff_path = ensure_ffmpeg(auto_download=auto_download)
    probe_path = find_ffprobe()
    js_path = ensure_js_runtime(auto_download=auto_download)

    discovered_runtimes: list[str] = []
    for candidate in ("deno", "node", "bun", "quickjs", "qjs"):
        if candidate == "deno" and js_path and js_path.name.lower().startswith("deno"):
            discovered_runtimes.append("deno")
        elif shutil.which(candidate):
            discovered_runtimes.append(candidate)

    ok = bool(ff_path or js_path or yt_dlp_ver)
    summary_parts = [
        f"yt-dlp={yt_dlp_ver or 'unavailable'}",
        f"EJS={'ready' if ejs_available else 'remote-only'}",
        f"FFmpeg={'ready' if ff_path else 'missing'}",
        f"JSRuntime={','.join(discovered_runtimes) if discovered_runtimes else 'missing'}",
    ]

    return {
        "success": ok,
        "yt_dlp_version": yt_dlp_ver,
        "ejs_available": ejs_available,
        "ejs_version": ejs_ver,
        "ffmpeg_path": str(ff_path) if ff_path else "",
        "ffprobe_path": str(probe_path) if probe_path else "",
        "js_runtime_path": str(js_path) if js_path else "",
        "js_runtimes": discovered_runtimes,
        "message": "Runtime check complete (" + ", ".join(summary_parts) + ").",
    }
