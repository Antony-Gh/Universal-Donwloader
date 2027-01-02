#!/usr/bin/env python3
"""
One-click Build, Packaging, and GitHub Release Publishing Orchestrator.

Compiles:
  - Python Backend: Standalone executable via PyInstaller
  - C# Avalonia Frontend: Self-contained single-file binaries for Windows (x64), Linux (x64), and macOS (x64 & ARM64)

Packages (Ultra LZMA2 .7z Compression):
  - UniversalDownloader-v<version>-windows-x64.7z
  - UniversalDownloader-v<version>-windows-setup-x64.7z
  - UniversalDownloader-v<version>-linux-x64.7z
  - UniversalDownloader-v<version>-macos-x64.7z
  - UniversalDownloader-v<version>-macos-arm64.7z
  - UniversalDownloader-v<version>-android-arm64.7z
  - UniversalDownloader-v<version>-android-universal.7z
  - UniversalDownloader-v<version>-browser-extension.7z
  - SHA256SUMS.txt

Publishes:
  - Creates git release tag and pushes to GitHub
  - Publishes a full GitHub Release via `gh` CLI or GitHub REST API
  - Triggers automated GitHub Actions matrix build for cloud-native compilation
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile
import time
import urllib.error
import urllib.request
import zipfile
from pathlib import Path
from typing import Dict, List, Optional, Tuple

ROOT_DIR = Path(__file__).resolve().parent
RELEASES_DIR = ROOT_DIR / "releases"
BUILD_TMP_DIR = ROOT_DIR / "build_temp"

# ANSI Terminal Colors
class Colors:
    CYAN = "\033[96m"
    GREEN = "\033[92m"
    YELLOW = "\033[93m"
    RED = "\033[91m"
    BOLD = "\033[1m"
    RESET = "\033[0m"


def print_step(title: str) -> None:
    print(f"\n{Colors.BOLD}{Colors.CYAN}==> {title}{Colors.RESET}")


def print_success(msg: str) -> None:
    print(f"{Colors.GREEN}[✓] {msg}{Colors.RESET}")


def print_warning(msg: str) -> None:
    print(f"{Colors.YELLOW}[!] {msg}{Colors.RESET}")


def print_error(msg: str) -> None:
    print(f"{Colors.RED}[✗] {msg}{Colors.RESET}")


def run_command(
    cmd: List[str],
    cwd: Optional[Path] = None,
    check: bool = True,
    capture_output: bool = False,
) -> subprocess.CompletedProcess:
    """Execute a system command and stream or capture output."""
    cmd_str = " ".join(cmd)
    print(f"  {Colors.BOLD}$ {cmd_str}{Colors.RESET}")
    proc = subprocess.run(
        cmd,
        cwd=str(cwd or ROOT_DIR),
        text=True,
        capture_output=capture_output,
    )
    if check and proc.returncode != 0:
        raise RuntimeError(f"Command failed with exit code {proc.returncode}: {cmd_str}")
    return proc


APP_CONFIG_FILE = ROOT_DIR / "app_config.json"


def load_app_config() -> dict:
    """Load the single shared app_config.json used across Desktop, Android, and Python."""
    if APP_CONFIG_FILE.exists():
        try:
            return json.loads(APP_CONFIG_FILE.read_text(encoding="utf-8"))
        except Exception as exc:
            print_warning(f"Failed to parse {APP_CONFIG_FILE}: {exc}")
    return {}


def sync_app_config(version: str, version_code: Optional[int] = None) -> None:
    """Update app_config.json (if overridden via CLI) and keep pyproject.toml version synced."""
    cfg = load_app_config()
    if cfg:
        changed = False
        if cfg.get("version_name") != version:
            cfg["version_name"] = version
            changed = True
        if version_code is not None and cfg.get("version_code") != version_code:
            cfg["version_code"] = version_code
            changed = True
        elif changed:
            parts = [int(p) if p.isdigit() else 0 for p in version.lstrip("v").split(".")]
            major = parts[0] if len(parts) > 0 else 1
            minor = parts[1] if len(parts) > 1 else 0
            patch = parts[2] if len(parts) > 2 else 0
            cfg["version_code"] = major * 100 + minor * 10 + patch
        if changed:
            APP_CONFIG_FILE.write_text(json.dumps(cfg, indent=2) + "\n", encoding="utf-8")
            print_success(f"Updated app_config.json -> version_name={cfg['version_name']}, version_code={cfg['version_code']}")

    pyproj = ROOT_DIR / "pyproject.toml"
    if pyproj.exists():
        text = pyproj.read_text(encoding="utf-8")
        updated = re.sub(r'(?m)^version\s*=\s*"[^"]+"', f'version = "{version}"', text)
        if updated != text:
            pyproj.write_text(updated, encoding="utf-8")
            print_success(f"Synced pyproject.toml -> version={version}")


def detect_repo_info() -> Tuple[str, str]:
    """Read GitHub owner/repo from app_config.json, falling back to git remote origin."""
    cfg = load_app_config()
    if cfg.get("github_owner") and cfg.get("github_repo"):
        return str(cfg["github_owner"]), str(cfg["github_repo"])
    try:
        proc = subprocess.run(["git", "remote", "get-url", "origin"], capture_output=True, text=True, check=True)
        url = proc.stdout.strip()
        match = re.search(r"github\.com[/:](?P<owner>[^/]+)/(?P<repo>[^/.]+)", url)
        if match:
            return match.group("owner"), match.group("repo")
    except Exception as exc:
        print_warning(f"Could not automatically detect git remote origin: {exc}")
    return "Antony-Gh", "Universal-Donwloader"


def get_default_version() -> str:
    """Read default version_name directly from shared app_config.json."""
    cfg = load_app_config()
    if cfg.get("version_name"):
        return str(cfg["version_name"]).lstrip("v")
    pyproj = ROOT_DIR / "pyproject.toml"
    if pyproj.exists():
        text = pyproj.read_text(encoding="utf-8")
        match = re.search(r'version\s*=\s*["\']([^"\']+)["\']', text)
        if match:
            return match.group(1).lstrip("v")
    return "6.10.0"


def compute_sha256(filepath: Path) -> str:
    """Compute SHA-256 hash of a file."""
    h = hashlib.sha256()
    with open(filepath, "rb") as f:
        while chunk := f.read(1024 * 1024):
            h.update(chunk)
    return h.hexdigest()


def _prepare_backend_output_path(dist_bin: Path) -> None:
    """Ensure dist/downloader(.exe) is writable before PyInstaller runs, clearing stale or orphaned locks."""
    dist_dir = dist_bin.parent
    if dist_dir.exists():
        for stale in dist_dir.glob(f"{dist_bin.stem}.old.*{dist_bin.suffix}"):
            try:
                stale.unlink()
            except OSError:
                pass

    if not dist_bin.exists():
        return

    try:
        dist_bin.unlink()
        return
    except PermissionError:
        pass

    # Terminate orphaned child/bootloader processes running this exact repo dist binary
    if sys.platform.startswith("win"):
        resolved = str(dist_bin.resolve()).replace("'", "''")
        ps_cmd = (
            f"Get-CimInstance Win32_Process | "
            f"Where-Object {{ $_.ExecutablePath -eq '{resolved}' }} | "
            f"ForEach-Object {{ Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }}"
        )
        subprocess.run(["powershell", "-NoProfile", "-Command", ps_cmd], check=False, capture_output=True)
        time.sleep(0.4)
        try:
            if dist_bin.exists():
                dist_bin.unlink()
            return
        except PermissionError:
            pass

    # Windows NTFS allows renaming a mapped executable when deletion is temporarily held
    fallback_old = dist_bin.with_name(f"{dist_bin.stem}.old.{os.getpid()}{dist_bin.suffix}")
    try:
        dist_bin.replace(fallback_old)
        print_warning(f"Moved locked previous binary aside -> {fallback_old.name}")
    except OSError as exc:
        print_warning(f"Could not clear existing {dist_bin}: {exc}")


def build_python_backend() -> Optional[Path]:
    """Build optional C++17 native accelerator and standalone Python executable via PyInstaller."""
    build_native_script = ROOT_DIR / "scripts" / "build_native.py"
    if build_native_script.exists():
        print_step("Building C++17 Native Accelerator (ud_native)")
        run_command([sys.executable, str(build_native_script)], check=False)

    print_step("Compiling Python Backend with PyInstaller")
    try:
        # Check if pyinstaller is installed
        import PyInstaller
    except ImportError:
        print("  Installing PyInstaller...")
        run_command([sys.executable, "-m", "pip", "install", "pyinstaller", "pillow"])

    spec_file = ROOT_DIR / "downloader.spec"
    if not spec_file.exists():
        raise FileNotFoundError(f"Missing spec file: {spec_file}")

    exe_name = "downloader.exe" if sys.platform.startswith("win") else "downloader"
    dist_bin = ROOT_DIR / "dist" / exe_name
    _prepare_backend_output_path(dist_bin)

    run_command([sys.executable, "-m", "PyInstaller", "downloader.spec", "--noconfirm", "--clean"])

    if dist_bin.exists():
        print_success(f"Built Python standalone binary: {dist_bin} ({dist_bin.stat().st_size / 1024 / 1024:.1f} MB)")
        # Verify compiled backend execution sanity
        try:
            test_proc = run_command([str(dist_bin), "--version"], check=False, capture_output=True)
            if test_proc.returncode == 0:
                out_ver = (test_proc.stdout or "").strip()
                print_success(f"Verified backend execution sanity: {out_ver}")
            else:
                err_msg = (test_proc.stderr or "").strip()
                print_warning(f"Backend verification returned non-zero code {test_proc.returncode}: {err_msg}")
        except Exception as test_err:
            print_warning(f"Backend smoke test encountered error: {test_err}")
        return dist_bin

    raise RuntimeError(f"Compiled binary not found at expected location: {dist_bin}")


def ensure_release_assets() -> None:
    """Ensure author and branding assets are in sync across desktop and android."""
    print_step("Synchronizing Release Assets & Brand Graphics")
    author_src = ROOT_DIR / "assets" / "img.jpg"
    if author_src.exists():
        avalonia_asset = ROOT_DIR / "src" / "UniversalDownloader.Avalonia" / "Assets" / "author.jpg"
        avalonia_asset.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(author_src, avalonia_asset)

        android_drawable = ROOT_DIR / "android" / "app" / "src" / "main" / "res" / "drawable" / "author_img.jpg"
        android_drawable.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(author_src, android_drawable)
        print_success("Synchronized author credit photo across Desktop and Android.")
    else:
        print_warning(f"Author photo not found at {author_src}; keeping existing assets.")


def run_preflight_checks() -> bool:
    """Run unit tests and verification checks before building and publishing releases."""
    print_step("Running Pre-flight Quality & Test Suite")

    # 1. Run Python unit tests
    print("  Running Python pytest suite...")
    res = run_command([sys.executable, "-m", "pytest", "tests/"], check=False)
    if res.returncode != 0:
        print_error("Python pytest suite failed! Aborting release build to prevent broken binaries.")
        return False
    print_success("Python test suite passed.")

    # 2. Run C# Core Unit tests
    test_proj = ROOT_DIR / "tests" / "UniversalDownloader.Core.Tests" / "UniversalDownloader.Core.Tests.csproj"
    if test_proj.exists():
        print("  Running .NET Core test suite...")
        res_dotnet = run_command(["dotnet", "run", "--no-restore", "--project", str(test_proj)], check=False)
        if res_dotnet.returncode != 0:
            print_error(".NET Core test suite failed! Aborting release build to prevent broken binaries.")
            return False
        print_success(".NET Core test suite passed.")

    # 3. Run C# Avalonia Headless UI tests
    ui_test_proj = ROOT_DIR / "tests" / "UniversalDownloader.Avalonia.Tests" / "UniversalDownloader.Avalonia.Tests.csproj"
    if ui_test_proj.exists():
        print("  Running .NET Avalonia Headless UI test suite...")
        res_ui = run_command(["dotnet", "run", "--no-restore", "--project", str(ui_test_proj)], check=False)
        if res_ui.returncode != 0:
            print_error(".NET Avalonia Headless UI test suite failed! Aborting release build to prevent broken binaries.")
            return False
        print_success(".NET Avalonia Headless UI test suite passed.")

    return True


def ensure_release_ffmpeg() -> None:
    """Stage static FFmpeg into dist/ for zero-friction turnkey releases."""
    print_step("Checking Standalone FFmpeg Engine")
    dist_dir = ROOT_DIR / "dist"
    dist_dir.mkdir(parents=True, exist_ok=True)

    exe_name = "ffmpeg.exe" if sys.platform.startswith("win") else "ffmpeg"
    probe_name = "ffprobe.exe" if sys.platform.startswith("win") else "ffprobe"

    if (dist_dir / exe_name).exists():
        print_success(f"FFmpeg binary ready at {dist_dir / exe_name}")
        return

    try:
        from universal_downloader.ffmpeg_manager import find_ffmpeg, ensure_ffmpeg
        found = find_ffmpeg() or ensure_ffmpeg(auto_download=True)
        if found and found.exists():
            shutil.copy2(found, dist_dir / exe_name)
            probe = found.with_name(probe_name)
            if probe.exists():
                shutil.copy2(probe, dist_dir / probe_name)
            print_success(f"Staged {exe_name} into dist/ for embedded single-file packaging.")
        else:
            print_warning("FFmpeg not staged locally; runtime will auto-download when needed.")
    except Exception as exc:
        print_warning(f"FFmpeg staging skipped: {exc}")


def publish_dotnet_target(project_path: Path, rid: str, output_dir: Path) -> bool:
    """Publish a self-contained, single-file .NET 9 application for a target RID with fallback."""
    print(f"  Building {project_path.stem} for {rid}...")
    # Clean previous output binaries to ensure no stale artifacts are packaged
    if output_dir.exists():
        for old_file in output_dir.glob("UniversalDownloader*"):
            try:
                if old_file.is_file():
                    old_file.unlink()
            except Exception:
                pass
    output_dir.mkdir(parents=True, exist_ok=True)

    # 1. Try single-file self-contained publish (disable inner deflate when packaging into ultra LZMA2 .7z)
    cmd = [
        "dotnet",
        "publish",
        str(project_path),
        "-c", "Release",
        "-r", rid,
        "--self-contained", "true",
        "-p:PublishSingleFile=true",
        "-p:IncludeNativeLibrariesForSelfExtract=true",
        "-p:EnableCompressionInSingleFile=false",
        "-p:PublishTrimmed=true",
        "-p:TrimMode=partial",
        "-o", str(output_dir),
    ]

    try:
        proc = run_command(cmd, check=False)
        if proc.returncode == 0:
            print_success(f"Published {project_path.stem} [{rid}] -> {output_dir}")
            return True
    except Exception as exc:
        print_warning(f"Self-contained publish for {rid} encountered error: {exc}")

    # 2. Fallback to framework-dependent publish
    print(f"  Attempting framework-dependent publish for {rid}...")
    fallback_cmd = [
        "dotnet",
        "publish",
        str(project_path),
        "-c", "Release",
        "-r", rid,
        "--self-contained", "false",
        "-o", str(output_dir),
    ]

    try:
        proc = run_command(fallback_cmd, check=False)
        if proc.returncode == 0:
            print_success(f"Published {project_path.stem} (framework-dependent) [{rid}] -> {output_dir}")
            return True
    except Exception as exc:
        print_warning(f"Fallback publish failed for {rid}: {exc}")

    print_warning(f"Note: Native binary for {rid} will be compiled automatically in the cloud via GitHub Actions runners.")
    return False


def create_linux_launcher_script(dest_path: Path) -> None:
    """Create a helper shell script for Linux distribution."""
    script_content = """#!/usr/bin/env bash
# Universal Media Downloader Linux Launcher
set -e
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# Ensure executables have execute permission
chmod +x "$DIR/UniversalDownloader.Avalonia" 2>/dev/null || true
if [ -f "$DIR/downloader" ]; then
    chmod +x "$DIR/downloader" 2>/dev/null || true
fi

# Run the GUI application
exec "$DIR/UniversalDownloader.Avalonia" "$@"
"""
    dest_path.write_text(script_content, encoding="utf-8")


def _find_windows_executable(avalonia_dir: Path) -> Optional[Path]:
    """Locate the compiled Windows Avalonia executable across build_temp and bin/Release."""
    search_dirs = [
        avalonia_dir,
        ROOT_DIR / "src" / "UniversalDownloader.Avalonia" / "bin" / "Release" / "net9.0" / "win-x64" / "publish",
        ROOT_DIR / "src" / "UniversalDownloader.Avalonia" / "bin" / "Release" / "net9.0" / "win-x64",
    ]

    for sdir in search_dirs:
        if not sdir.exists():
            continue
        for name in ["UniversalDownloader.exe", "UniversalDownloader.Avalonia.exe"]:
            target = sdir / name
            if target.exists() and target.is_file() and target.stat().st_size > 1024 * 1024:
                return target

    for sdir in search_dirs:
        if not sdir.exists():
            continue
        for item in sdir.glob("*.exe"):
            if item.is_file() and item.stat().st_size > 1024 * 1024:
                return item
    return None


def _sync_windows_executable_to_outputs(candidate_exe: Path) -> Path:
    """Stop any running instance and copy the built .exe to root and build_out/win-x64."""
    if sys.platform.startswith("win"):
        try:
            subprocess.run(["taskkill", "/F", "/IM", "UniversalDownloader.exe"], capture_output=True)
            time.sleep(0.5)
        except Exception:
            pass

    root_exe = ROOT_DIR / "UniversalDownloader.exe"
    build_out_exe = ROOT_DIR / "build_out" / "win-x64" / "UniversalDownloader.exe"
    primary_exe = candidate_exe

    try:
        shutil.copy2(candidate_exe, root_exe)
        print_success(f"Synchronized root repository executable: {root_exe.name}")
        primary_exe = root_exe
    except Exception as copy_err:
        print_warning(f"Could not copy to root {root_exe.name}: {copy_err}")

    try:
        build_out_exe.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(candidate_exe, build_out_exe)
    except Exception:
        pass

    return primary_exe


def launch_executable(exe_path: Path) -> subprocess.Popen:
    """Launch the built executable directly without blocking the build script."""
    print_step(f"Launching {exe_path.name} directly")
    print(f"  {Colors.BOLD}$ {exe_path}{Colors.RESET}")
    return subprocess.Popen([str(exe_path)], cwd=str(exe_path.parent))


def build_and_run_windows_exe(skip_backend: bool = False, launch: bool = True) -> Path:
    """Build only the Windows UniversalDownloader.exe (no tests, packaging, or publishing) and run it directly."""
    ensure_release_assets()

    exe_name = "downloader.exe" if sys.platform.startswith("win") else "downloader"
    existing_backend = ROOT_DIR / "dist" / exe_name
    if skip_backend and existing_backend.exists():
        print_step("Skipping Python Backend Rebuild (--skip-backend)")
        print_success(f"Reusing existing backend binary: {existing_backend}")
    else:
        build_python_backend()

    ensure_release_ffmpeg()

    avalonia_proj = ROOT_DIR / "src" / "UniversalDownloader.Avalonia" / "UniversalDownloader.Avalonia.csproj"
    win_out_dir = BUILD_TMP_DIR / "win-x64-avalonia"
    print_step("Building Self-Contained Windows .exe (win-x64)")
    ok = publish_dotnet_target(avalonia_proj, "win-x64", win_out_dir)
    if not ok:
        raise RuntimeError("Failed to build Windows UniversalDownloader.exe (win-x64).")

    candidate_exe = _find_windows_executable(win_out_dir)
    if not candidate_exe or not candidate_exe.exists():
        raise RuntimeError(f"Compiled UniversalDownloader.exe not found under {win_out_dir}")

    exe_path = _sync_windows_executable_to_outputs(candidate_exe)
    print_success(f"Ready Windows Executable: {exe_path} ({exe_path.stat().st_size / 1024 / 1024:.1f} MB)")

    if launch:
        launch_executable(exe_path)
    return exe_path


def build_custom_setup_target(rid: str, payload_dir: Path, output_dir: Path, dest_name: str) -> Optional[Path]:
    """Compress payload_dir as LZMA2 .7z (or .zip fallback) and compile UniversalDownloader.Setup with embedded payload."""
    setup_proj = ROOT_DIR / "src" / "UniversalDownloader.Setup" / "UniversalDownloader.Setup.csproj"
    if not setup_proj.exists() or not payload_dir.exists():
        return None

    payload_archive = BUILD_TMP_DIR / f"setup_payload_{rid}.7z"
    try:
        compress_to_7z(payload_dir, payload_archive, preserve_root_dir=False)
    except Exception:
        import zipfile

        payload_archive = BUILD_TMP_DIR / f"setup_payload_{rid}.zip"
        if payload_archive.exists():
            payload_archive.unlink()
        with zipfile.ZipFile(payload_archive, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
            for item in sorted(payload_dir.rglob("*")):
                if item.is_file():
                    zf.write(item, arcname=item.relative_to(payload_dir).as_posix())

    if output_dir.exists():
        shutil.rmtree(output_dir, ignore_errors=True)
    output_dir.mkdir(parents=True, exist_ok=True)

    # Always publish Setup as self-contained single-file with IncludeNativeLibrariesForSelfExtract=true
    # so SkiaSharp / HarfBuzzSharp / ANGLE native binaries are bundled inside the single Setup executable.
    single_file_cmd = [
        "dotnet",
        "publish",
        str(setup_proj),
        "-c", "Release",
        "-r", rid,
        "--self-contained", "true",
        "-p:PublishSingleFile=true",
        "-p:IncludeNativeLibrariesForSelfExtract=true",
        "-p:EnableCompressionInSingleFile=true",
        "-p:PublishTrimmed=true",
        "-p:TrimMode=partial",
        f"-p:SetupPayloadArchive={payload_archive.resolve()}",
        "-o", str(output_dir),
    ]
    proc = run_command(single_file_cmd, check=False)
    if proc.returncode != 0:
        print_warning(f"Trimmed Setup publish fell back to untrimmed single-file for {rid}.")
        fallback_cmd = [
            "dotnet",
            "publish",
            str(setup_proj),
            "-c", "Release",
            "-r", rid,
            "--self-contained", "true",
            "-p:PublishSingleFile=true",
            "-p:IncludeNativeLibrariesForSelfExtract=true",
            "-p:EnableCompressionInSingleFile=false",
            f"-p:SetupPayloadArchive={payload_archive.resolve()}",
            "-o", str(output_dir),
        ]
        proc = run_command(fallback_cmd, check=False)
        if proc.returncode != 0:
            print_warning(f"Custom Setup publish failed for {rid}.")
            return None

    src_name = "UniversalDownloader-Setup.exe" if rid.startswith("win") else "UniversalDownloader-Setup"
    built = output_dir / src_name
    if not built.exists():
        return None

    renamed = output_dir / dest_name
    if built != renamed:
        shutil.copy2(built, renamed)
    if not rid.startswith("win"):
        try:
            renamed.chmod(0o755)
        except Exception:
            pass
    return renamed


def package_windows_release(version: str, include_raw: bool = False) -> List[Path]:
    """Create Windows ultra-compressed .7z distribution packages and optional raw binaries."""
    print_step("Packaging Windows x64 Standalone Executable")
    RELEASES_DIR.mkdir(parents=True, exist_ok=True)
    BUILD_TMP_DIR.mkdir(parents=True, exist_ok=True)

    avalonia_dir = BUILD_TMP_DIR / "win-x64-avalonia"
    candidate_exe = _find_windows_executable(avalonia_dir)

    results: List[Path] = []
    if candidate_exe and candidate_exe.exists():
        _sync_windows_executable_to_outputs(candidate_exe)
        direct_exe = RELEASES_DIR / "UniversalDownloader.exe"

        if include_raw:
            try:
                shutil.copy2(candidate_exe, direct_exe)
                print_success(f"Generated Standalone Windows Executable: {direct_exe.name} ({direct_exe.stat().st_size / 1024 / 1024:.1f} MB)")
                results.append(direct_exe)
            except Exception as copy_err:
                print_warning(f"Could not copy to {direct_exe.name} (may be in use): {copy_err}")
                results.append(candidate_exe)

        # 2. Package ultra-compressed .7z containing UniversalDownloader.exe and documentation
        pkg_name = f"UniversalDownloader-v{version}-windows-x64"
        staging = BUILD_TMP_DIR / pkg_name
        if staging.exists():
            shutil.rmtree(staging, ignore_errors=True)
        staging.mkdir(parents=True, exist_ok=True)
        shutil.copy2(candidate_exe, staging / "UniversalDownloader.exe")
        if (ROOT_DIR / "README.md").exists():
            shutil.copy2(ROOT_DIR / "README.md", staging / "README.md")

        archive_7z = RELEASES_DIR / f"{pkg_name}.7z"
        compress_to_7z(staging, archive_7z, preserve_root_dir=False)
        results.append(archive_7z)

        # 3. Build Custom Avalonia Windows Setup Executable (.7z Ultra LZMA2)
        print_step("Building Windows x64 Custom Avalonia Setup Installer")
        setup_exe = build_custom_setup_target(
            "win-x64",
            staging,
            BUILD_TMP_DIR / "win-x64-setup",
            "UniversalDownloader-Setup-x64.exe",
        )
        if setup_exe and setup_exe.exists():
            print_success(f"Built Custom Avalonia Setup: {setup_exe.name} ({setup_exe.stat().st_size / 1024 / 1024:.1f} MB)")
            setup_7z = RELEASES_DIR / f"UniversalDownloader-v{version}-windows-setup-x64.7z"
            compress_to_7z(setup_exe, setup_7z, preserve_root_dir=False)
            results.append(setup_7z)
            if include_raw:
                raw_setup = RELEASES_DIR / "UniversalDownloader-Setup-x64.exe"
                shutil.copy2(setup_exe, raw_setup)
                results.append(raw_setup)
    else:
        print_warning("No compiled Windows executable found to package.")

    return results


def package_tar_release(platform_name: str, rid: str, version: str, include_raw: bool = False) -> List[Path]:
    """Create Linux or macOS GUI distribution .7z package (ultra LZMA2) and optional standalone binary."""
    print_step(f"Packaging {platform_name} ({rid}) GUI Distribution")
    RELEASES_DIR.mkdir(parents=True, exist_ok=True)
    BUILD_TMP_DIR.mkdir(parents=True, exist_ok=True)

    pkg_name = f"UniversalDownloader-v{version}-{platform_name}"
    staging = BUILD_TMP_DIR / pkg_name
    if staging.exists():
        shutil.rmtree(staging, ignore_errors=True)
    staging.mkdir(parents=True, exist_ok=True)

    rid_dir = BUILD_TMP_DIR / rid
    candidate_bin: Optional[Path] = None
    search_dirs = [
        rid_dir,
        ROOT_DIR / "src" / "UniversalDownloader.Avalonia" / "bin" / "Release" / "net9.0" / rid / "publish",
        ROOT_DIR / "src" / "UniversalDownloader.Avalonia" / "bin" / "Release" / "net9.0" / rid,
    ]

    for sdir in search_dirs:
        if not sdir.exists():
            continue
        for name in ["UniversalDownloader", "UniversalDownloader.Avalonia"]:
            target = sdir / name
            if target.exists() and target.is_file():
                candidate_bin = target
                break
        if candidate_bin:
            break

    results: List[Path] = []
    if candidate_bin and candidate_bin.exists():
        # Copy GUI binary into staging
        dest_bin = staging / "UniversalDownloader"
        shutil.copy2(candidate_bin, dest_bin)
        try:
            dest_bin.chmod(0o755)
        except Exception:
            pass

        # Also copy runtime dependencies / dylibs if present
        for item in (candidate_bin.parent).glob("*.dylib"):
            shutil.copy2(item, staging / item.name)

        # Standalone binary for Linux (only when --include-raw is requested)
        if include_raw and "linux" in rid:
            direct_bin = RELEASES_DIR / "UniversalDownloader-linux-x64"
            try:
                shutil.copy2(candidate_bin, direct_bin)
                direct_bin.chmod(0o755)
                print_success(f"Generated Standalone Linux Executable: {direct_bin.name} ({direct_bin.stat().st_size / 1024 / 1024:.1f} MB)")
                results.append(direct_bin)
            except Exception as copy_err:
                print_warning(f"Could not copy standalone Linux binary: {copy_err}")
                results.append(candidate_bin)

    # Launcher script on Linux
    if "linux" in rid:
        create_linux_launcher_script(staging / "run.sh")

    # Documentation and assets
    if (ROOT_DIR / "README.md").exists():
        shutil.copy2(ROOT_DIR / "README.md", staging / "README.md")
    if (ROOT_DIR / "assets").exists():
        shutil.copytree(ROOT_DIR / "assets", staging / "assets", dirs_exist_ok=True)

    # Create ultra-compressed .7z archive if files are present in staging
    if any(staging.iterdir()):
        archive_7z = RELEASES_DIR / f"{pkg_name}.7z"
        compress_to_7z(staging, archive_7z, preserve_root_dir=True)
        results.append(archive_7z)

        # Build custom Avalonia Setup installer for Linux/macOS with embedded payload
        setup_bin_name = f"UniversalDownloader-Setup-{platform_name}"
        setup_bin = build_custom_setup_target(
            rid,
            staging,
            BUILD_TMP_DIR / f"{rid}-setup",
            setup_bin_name,
        )
        if setup_bin and setup_bin.exists():
            setup_pkg_name = f"UniversalDownloader-v{version}-{platform_name.replace('-', '-setup-', 1)}"
            setup_7z = RELEASES_DIR / f"{setup_pkg_name}.7z"
            compress_to_7z(setup_bin, setup_7z, preserve_root_dir=False)
            results.append(setup_7z)
            if include_raw:
                raw_setup = RELEASES_DIR / setup_bin_name
                shutil.copy2(setup_bin, raw_setup)
                results.append(raw_setup)
    else:
        print_warning(f"No binaries found to package for {platform_name} ({rid}).")

    return results


def sync_android_version(version: str) -> None:
    """Ensure shared app_config.json (read directly by android/app/build.gradle.kts) matches the target version."""
    sync_app_config(version)


def detect_android_sdk() -> Optional[Path]:
    """Locate an installed Android SDK directory across Windows, Linux, and macOS."""
    for env_key in ("ANDROID_HOME", "ANDROID_SDK_ROOT"):
        val = os.environ.get(env_key)
        if val and Path(val).exists():
            return Path(val)

    local_props = ROOT_DIR / "android" / "local.properties"
    if local_props.exists():
        for line in local_props.read_text(encoding="utf-8", errors="ignore").splitlines():
            if line.strip().startswith("sdk.dir="):
                raw_path = line.split("=", 1)[1].strip().replace("\\:", ":").replace("\\\\", "\\")
                if Path(raw_path).exists():
                    return Path(raw_path)

    candidates = [
        Path.home() / "AppData" / "Local" / "Android" / "Sdk",
        Path.home() / "Android" / "Sdk",
        Path.home() / "Library" / "Android" / "sdk",
    ]
    for cand in candidates:
        try:
            if cand.exists():
                return cand
        except OSError:
            continue
    return None


def build_and_package_android_release(version: str, include_raw: bool = False) -> List[Path]:
    """Compile Android APKs (ARM64 & Universal) via Gradle if SDK is available and compress to .7z in releases/."""
    print_step("Building & Packaging Android APKs (ARM64 & Universal)")
    RELEASES_DIR.mkdir(parents=True, exist_ok=True)
    android_dir = ROOT_DIR / "android"
    if not android_dir.exists():
        print_warning("Android project directory (android/) not found; skipping Android build.")
        return []

    sync_android_version(version)

    # Locate Gradle executable (wrapper preferred, then PATH)
    gradle_cmd: Optional[List[str]] = None
    wrapper_name = "gradlew.bat" if sys.platform.startswith("win") else "gradlew"
    wrapper_path = android_dir / wrapper_name
    wrapper_jar = android_dir / "gradle" / "wrapper" / "gradle-wrapper.jar"
    if wrapper_path.exists() and wrapper_jar.exists():
        gradle_cmd = [str(wrapper_path)]
    elif shutil.which("gradle"):
        gradle_cmd = [shutil.which("gradle") or "gradle"]

    sdk_dir = detect_android_sdk()

    if gradle_cmd and sdk_dir:
        print(f"  Using Android SDK: {sdk_dir}")
        env = os.environ.copy()
        env["ANDROID_HOME"] = str(sdk_dir)
        env["ANDROID_SDK_ROOT"] = str(sdk_dir)
        cmd = gradle_cmd + ["assembleRelease", "--no-daemon"]
        print(f"  {Colors.BOLD}$ {' '.join(cmd)}{Colors.RESET}")
        proc = subprocess.run(cmd, cwd=str(android_dir), env=env, text=True)
        if proc.returncode == 0:
            print_success("Android Gradle assembleRelease succeeded!")
        else:
            print_warning(f"Android Gradle build exited with code {proc.returncode}.")
    else:
        missing = []
        if not sdk_dir:
            missing.append("Android SDK (ANDROID_HOME)")
        if not gradle_cmd:
            missing.append("Gradle CLI")
        print_warning(
            f"Local Android build skipped (missing {', '.join(missing)}). "
            "GitHub Actions 'build-android' workflow will automatically compile & attach both APKs when the tag is pushed."
        )

    # Collect any built APKs (freshly compiled or pre-built via Android Studio)
    apk_dir = android_dir / "app" / "build" / "outputs" / "apk" / "release"
    results: List[Path] = []
    if apk_dir.exists():
        arm64_candidates = sorted(apk_dir.glob("*arm64-v8a*.apk"))
        univ_candidates = sorted(apk_dir.glob("*universal*.apk"))

        if arm64_candidates:
            stage_arm64 = (RELEASES_DIR if include_raw else BUILD_TMP_DIR) / "UniversalDownloader-android-arm64.apk"
            shutil.copy2(arm64_candidates[0], stage_arm64)
            arm64_7z = RELEASES_DIR / f"UniversalDownloader-v{version}-android-arm64.7z"
            compress_to_7z(stage_arm64, arm64_7z, preserve_root_dir=False)
            results.append(arm64_7z)
            if include_raw:
                results.append(stage_arm64)

        if univ_candidates:
            stage_univ = (RELEASES_DIR if include_raw else BUILD_TMP_DIR) / "UniversalDownloader-android-universal.apk"
            shutil.copy2(univ_candidates[0], stage_univ)
            univ_7z = RELEASES_DIR / f"UniversalDownloader-v{version}-android-universal.7z"
            compress_to_7z(stage_univ, univ_7z, preserve_root_dir=False)
            results.append(univ_7z)
            if include_raw:
                results.append(stage_univ)

    return results


def package_browser_extension(version: str) -> Optional[Path]:
    """Package the Manifest V3 browser companion extension into a .7z archive for GitHub Releases."""
    print_step(f"Packaging Browser Companion Extension (Manifest V3) for v{version}")
    ext_dir = ROOT_DIR / "browser" / "extension"
    if not ext_dir.exists():
        print_warning(f"Browser extension directory not found: {ext_dir}")
        return None

    # Sync manifest.json version
    manifest_file = ext_dir / "manifest.json"
    if manifest_file.exists():
        try:
            m_data = json.loads(manifest_file.read_text(encoding="utf-8"))
            if m_data.get("version") != version:
                m_data["version"] = version
                manifest_file.write_text(json.dumps(m_data, indent=2) + "\n", encoding="utf-8")
                print_success(f"Synced manifest.json version to {version}")
        except Exception as exc:
            print_warning(f"Failed to sync manifest.json version: {exc}")

    RELEASES_DIR.mkdir(parents=True, exist_ok=True)
    archive_7z = RELEASES_DIR / f"UniversalDownloader-v{version}-browser-extension.7z"
    compress_to_7z(ext_dir, archive_7z, preserve_root_dir=False)

    pkg_script = ROOT_DIR / "scripts" / "package_extension.py"
    if pkg_script.exists():
        run_command([sys.executable, str(pkg_script), version, "--ext-dir", str(ext_dir), "--out-dir", str(RELEASES_DIR)], check=False)

    return archive_7z


def generate_checksums(archives: List[Path]) -> Path:
    """Generate SHA256SUMS.txt file."""
    print_step("Generating SHA-256 Checksums")
    RELEASES_DIR.mkdir(parents=True, exist_ok=True)
    checksum_file = RELEASES_DIR / "SHA256SUMS.txt"
    lines = []
    for archive in archives:
        if archive.exists() and archive.is_file():
            h = compute_sha256(archive)
            lines.append(f"{h}  {archive.name}")
            print(f"  {h[:16]}...  {archive.name}")

    checksum_file.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print_success(f"Wrote checksums to: {checksum_file}")
    return checksum_file


def verify_release_archives(archives: List[Path], checksum_file: Path) -> None:
    """Verify every release .7z archive extracts cleanly and matches SHA256SUMS.txt."""
    print_step("Verifying Release Archive Integrity & Checksums")
    seven_zip = find_7zip_binary()

    # Parse expected SHA-256 digests from SHA256SUMS.txt
    expected_hashes: Dict[str, str] = {}
    if checksum_file.exists():
        for line in checksum_file.read_text(encoding="utf-8").splitlines():
            parts = line.strip().split(None, 1)
            if len(parts) == 2:
                expected_hashes[parts[1].strip()] = parts[0].strip().lower()

    for item in archives:
        if not item.exists() or not item.is_file():
            raise RuntimeError(f"Missing release asset for verification: {item}")

        actual_hash = compute_sha256(item).lower()
        exp_hash = expected_hashes.get(item.name)
        if not exp_hash or actual_hash != exp_hash:
            raise RuntimeError(f"Checksum mismatch for {item.name}: expected {exp_hash}, got {actual_hash}")

        if item.suffix.lower() == ".7z":
            if seven_zip:
                proc = subprocess.run([seven_zip, "t", str(item)], capture_output=True, text=True)
                if proc.returncode != 0:
                    raise RuntimeError(f"7z integrity test failed for {item.name}: {proc.stderr or proc.stdout}")
            else:
                import py7zr
                with py7zr.SevenZipFile(item, "r") as zf:
                    if not zf.test():
                        raise RuntimeError(f"py7zr integrity test failed for {item.name}")

        print_success(f"Verified {item.name} ({_format_size(item)}, SHA-256 OK)")


def _format_size(path: Path) -> str:
    size = path.stat().st_size
    if size >= 1024 * 1024:
        return f"{size / (1024 * 1024):.1f} MB"
    if size >= 1024:
        return f"{size / 1024:.1f} KB"
    return f"{size} B"


def _compute_source_size(source: Path) -> int:
    if source.is_file():
        return source.stat().st_size
    total = 0
    for root, _, files in os.walk(source):
        for fname in files:
            fpath = Path(root) / fname
            try:
                total += fpath.stat().st_size
            except OSError:
                pass
    return total


def find_7zip_binary() -> Optional[str]:
    """Locate the native 7-Zip CLI executable for maximum LZMA2 ultra compression."""
    for exe_name in ("7z", "7zz", "7za"):
        found = shutil.which(exe_name)
        if found:
            return found

    if sys.platform.startswith("win"):
        for candidate in (
            Path(r"C:\Program Files\7-Zip\7z.exe"),
            Path(r"C:\Program Files (x86)\7-Zip\7z.exe"),
        ):
            if candidate.exists():
                return str(candidate)

    return None


def compress_to_7z(
    source: Path,
    dest_7z: Path,
    preserve_root_dir: bool = False,
) -> Path:
    """Compress a file or directory into a maximum-compression LZMA2 .7z archive.

    Uses native 7-Zip CLI (`-mx=9 -m0=lzma2 -mfb=64 -md=64m -ms=on -mmt=on`) when available,
    falling back to `py7zr` (LZMA2 preset 9).
    """
    dest_7z.parent.mkdir(parents=True, exist_ok=True)
    if dest_7z.exists():
        dest_7z.unlink()

    orig_size = _compute_source_size(source)
    seven_zip = find_7zip_binary()

    if seven_zip:
        if source.is_dir():
            if preserve_root_dir:
                cwd = source.parent
                target_arg = source.name
            else:
                cwd = source
                target_arg = "*"
        else:
            cwd = source.parent
            target_arg = source.name

        cmd = [
            seven_zip,
            "a",
            "-t7z",
            "-m0=lzma2",
            "-mx=9",
            "-mfb=64",
            "-md=64m",
            "-ms=on",
            "-mmt=on",
            "-y",
            str(dest_7z.resolve()),
            target_arg,
        ]
        proc = subprocess.run(cmd, cwd=str(cwd), capture_output=True, text=True)
        if proc.returncode != 0 or not dest_7z.exists():
            print_warning(f"Native 7-Zip failed ({proc.returncode}): {proc.stderr.strip() or proc.stdout.strip()}. Falling back to py7zr...")
            if dest_7z.exists():
                dest_7z.unlink()
            seven_zip = None

    if not seven_zip:
        try:
            import py7zr
        except ImportError as exc:
            raise RuntimeError(
                "Neither 7-Zip CLI (7z) nor Python 'py7zr' is installed. "
                "Install 7-Zip or run 'pip install py7zr' to build .7z release archives."
            ) from exc

        filters = [{"id": py7zr.FILTER_LZMA2, "preset": 9}]
        with py7zr.SevenZipFile(dest_7z, "w", filters=filters) as archive:
            if source.is_dir():
                arc_prefix = source.name if preserve_root_dir else ""
                archive.writeall(source, arcname=arc_prefix)
            else:
                archive.write(source, arcname=source.name)

    comp_size = dest_7z.stat().st_size
    if orig_size > 0:
        savings = (1.0 - (comp_size / orig_size)) * 100.0
        print_success(
            f"Created {dest_7z.name} ({_format_size(dest_7z)} — "
            f"{savings:.1f}% smaller than {orig_size / (1024 * 1024):.1f} MB)"
        )
    else:
        print_success(f"Created {dest_7z.name} ({_format_size(dest_7z)})")
    return dest_7z


def _upload_asset_via_gh_with_retry(
    tag: str,
    file_path: Path,
    index: int,
    total: int,
    max_attempts: int = 3,
) -> None:
    """Upload a single release asset via `gh release upload --clobber` with clear progress & retry."""
    size_str = _format_size(file_path)
    for attempt in range(1, max_attempts + 1):
        suffix = f" (retry {attempt}/{max_attempts})" if attempt > 1 else ""
        print(f"  [{index}/{total}] Uploading {Colors.BOLD}{file_path.name}{Colors.RESET} ({size_str}){suffix}...")
        proc = subprocess.run(
            ["gh", "release", "upload", tag, str(file_path), "--clobber"],
            cwd=str(ROOT_DIR),
            text=True,
        )
        if proc.returncode == 0:
            print_success(f"Uploaded [{index}/{total}] {file_path.name} ({size_str})")
            return
        if attempt < max_attempts:
            wait_sec = attempt * 3
            print_warning(f"Upload failed for {file_path.name} (exit {proc.returncode}); retrying in {wait_sec}s...")
            time.sleep(wait_sec)

    raise RuntimeError(f"Failed to upload {file_path.name} after {max_attempts} attempts.")


def publish_github_release(
    owner: str,
    repo: str,
    tag: str,
    release_name: str,
    notes: str,
    files: List[Path],
    token: Optional[str] = None,
    draft: bool = False,
    prerelease: bool = False,
) -> bool:
    """Publish or update a GitHub release using `gh` CLI (with per-file upload & retry) or GitHub REST API."""
    print_step(f"Publishing Release to GitHub ({owner}/{repo} @ {tag})")

    # 1. Ensure git tag exists & is pushed (avoid noisy 'tag already exists' errors)
    try:
        tag_check = subprocess.run(
            ["git", "rev-parse", "-q", "--verify", f"refs/tags/{tag}"],
            cwd=str(ROOT_DIR),
            capture_output=True,
            text=True,
        )
        if tag_check.returncode != 0:
            run_command(["git", "tag", "--no-sign", "-a", tag, "-m", release_name], check=False)
        else:
            print(f"  Git tag '{tag}' already exists locally; keeping existing tag.")
        print("  Pushing git tag to remote origin...")
        run_command(["git", "push", "origin", tag], check=False)
    except Exception as exc:
        print_warning(f"Git tag push skipped or warning: {exc}")

    valid_files = [f for f in files if f.exists() and f.is_file()]

    # 2. Try GitHub CLI first if available
    if shutil.which("gh"):
        gh_auth = subprocess.run(["gh", "auth", "status"], capture_output=True, text=True)
        if gh_auth.returncode == 0:
            print("  Using authenticated GitHub CLI (gh)...")
            notes_path: Optional[Path] = None
            try:
                # Write notes to a temp file so Windows CLI never truncates multi-line release notes
                with tempfile.NamedTemporaryFile(
                    mode="w",
                    encoding="utf-8",
                    suffix=".md",
                    prefix="ud_release_notes_",
                    delete=False,
                ) as tf:
                    tf.write(notes)
                    notes_path = Path(tf.name)

                # Check whether the release already exists before creating
                view_proc = subprocess.run(
                    ["gh", "release", "view", tag],
                    cwd=str(ROOT_DIR),
                    capture_output=True,
                    text=True,
                )
                if view_proc.returncode == 0:
                    print(f"  Release '{tag}' already exists — updating release notes & uploading assets...")
                    edit_cmd = ["gh", "release", "edit", tag, "--title", release_name, "--notes-file", str(notes_path)]
                    if draft:
                        edit_cmd.append("--draft")
                    if prerelease:
                        edit_cmd.append("--prerelease")
                    run_command(edit_cmd, check=False)
                else:
                    create_cmd = ["gh", "release", "create", tag, "--title", release_name, "--notes-file", str(notes_path)]
                    if draft:
                        create_cmd.append("--draft")
                    if prerelease:
                        create_cmd.append("--prerelease")
                    run_command(create_cmd)
                    print_success(f"Created release container {tag}")

                # Upload assets one-by-one with clear per-file progress and retry
                total_mb = sum(f.stat().st_size for f in valid_files) / (1024 * 1024)
                print(f"  Uploading {len(valid_files)} asset(s) ({total_mb:.1f} MB total)...")
                for idx, file_path in enumerate(valid_files, start=1):
                    _upload_asset_via_gh_with_retry(tag, file_path, idx, len(valid_files))

                print_success(f"Successfully published release {tag} via GitHub CLI!")
                print(f"  View online: https://github.com/{owner}/{repo}/releases/tag/{tag}")
                return True
            except Exception as exc:
                print_warning(f"gh CLI release publish encountered an issue: {exc}")
            finally:
                if notes_path and notes_path.exists():
                    try:
                        notes_path.unlink()
                    except Exception:
                        pass

    # 3. Fallback to GitHub REST API with Token
    auth_token = token or os.environ.get("GITHUB_TOKEN")
    if auth_token:
        print("  Using GitHub REST API with authorization token...")
        api_url = f"https://api.github.com/repos/{owner}/{repo}/releases"
        payload = {
            "tag_name": tag,
            "name": release_name,
            "body": notes,
            "draft": draft,
            "prerelease": prerelease,
        }

        req = urllib.request.Request(
            api_url,
            data=json.dumps(payload).encode("utf-8"),
            headers={
                "Authorization": f"Bearer {auth_token}",
                "Accept": "application/vnd.github+json",
                "User-Agent": "Universal-Downloader-Release-Bot",
            },
            method="POST",
        )

        try:
            with urllib.request.urlopen(req) as resp:
                res_data = json.loads(resp.read().decode("utf-8"))
                upload_url = res_data["upload_url"].split("{")[0]
                release_html = res_data.get("html_url", f"https://github.com/{owner}/{repo}/releases/tag/{tag}")
                print_success(f"Created release container at {release_html}")

            # Upload each asset file
            for f in files:
                print(f"  Uploading asset: {f.name}...")
                upload_endpoint = f"{upload_url}?name={f.name}"
                with open(f, "rb") as asset_data:
                    upload_req = urllib.request.Request(
                        upload_endpoint,
                        data=asset_data.read(),
                        headers={
                            "Authorization": f"Bearer {auth_token}",
                            "Content-Type": "application/octet-stream",
                            "User-Agent": "Universal-Downloader-Release-Bot",
                        },
                        method="POST",
                    )
                    with urllib.request.urlopen(upload_req):
                        print_success(f"Uploaded {f.name}")

            print_success(f"All assets uploaded! Release live at: {release_html}")
            return True
        except urllib.error.HTTPError as http_err:
            print_error(f"GitHub API Error ({http_err.code}): {http_err.read().decode('utf-8')}")
        except Exception as exc:
            print_error(f"Failed to publish via GitHub API: {exc}")

    # 4. Manual Fallback Instructions
    print_warning("Could not automatically upload release due to missing GitHub authorization.")
    print(f"\n{Colors.BOLD}You can publish the release manually in seconds:{Colors.RESET}")
    print(f"1. Open: {Colors.CYAN}https://github.com/{owner}/{repo}/releases/new?tag={tag}{Colors.RESET}")
    print(f"2. Set Title: {Colors.BOLD}{release_name}{Colors.RESET}")
    print(f"3. Drag & Drop the built archives from:")
    for f in files:
        print(f"   - {f.resolve()}")
    return False


def main() -> None:
    parser = argparse.ArgumentParser(
        description="One-click Build, Packaging, and GitHub Release Publisher for Universal Media Downloader"
    )
    parser.add_argument("-v", "--version", default=None, help="Release version (e.g. 1.1.0 or v1.1.0)")
    parser.add_argument("--no-publish", action="store_true", help="Build local packages without publishing to GitHub")
    parser.add_argument("--publish-only", action="store_true", help="Skip building and publish existing files from releases/")
    parser.add_argument("--token", default=None, help="GitHub Personal Access Token for API publishing")
    parser.add_argument("--draft", action="store_true", help="Publish release as a draft")
    parser.add_argument("--prerelease", action="store_true", help="Mark release as a pre-release")
    parser.add_argument("--skip-android", action="store_true", help="Skip Android APK build and packaging")
    parser.add_argument("--skip-browser-extension", action="store_true", help="Skip packaging browser companion extension")
    parser.add_argument("--skip-tests", action="store_true", help="Skip pre-flight test suites")
    parser.add_argument("--include-raw", action="store_true", help="Also upload uncompressed raw .exe/.msi/.apk binaries alongside .7z archives")
    parser.add_argument(
        "--exe-only",
        action="store_true",
        help="Build only UniversalDownloader.exe and run it directly without testing, publishing, or building other artifacts",
    )
    parser.add_argument(
        "--skip-backend",
        action="store_true",
        help="When used with --exe-only, reuse existing dist/downloader.exe without rebuilding Python backend",
    )
    args = parser.parse_args()

    version = (args.version or get_default_version()).lstrip("v")
    sync_app_config(version)
    tag = f"v{version}"
    owner, repo = detect_repo_info()

    print(f"{Colors.BOLD}{Colors.GREEN}")
    print("=" * 70)
    print(f"  Universal Media Downloader — Build & Release Orchestrator")
    print(f"  Target Version: {tag} | Repository: {owner}/{repo}")
    print("=" * 70)
    print(f"{Colors.RESET}")

    BUILD_TMP_DIR.mkdir(parents=True, exist_ok=True)

    if args.exe_only:
        exe_path = build_and_run_windows_exe(skip_backend=args.skip_backend, launch=True)
        print_success(f"Done! Built and launched {exe_path.name} cleanly (skipped tests, other artifacts, and publishing).")
        return

    RELEASES_DIR.mkdir(parents=True, exist_ok=True)

    archives: List[Path] = []
    if args.publish_only:
        expected_names = [
            f"UniversalDownloader-v{version}-windows-x64.7z",
            f"UniversalDownloader-v{version}-windows-setup-x64.7z",
            f"UniversalDownloader-v{version}-linux-x64.7z",
            f"UniversalDownloader-v{version}-linux-setup-x64.7z",
            f"UniversalDownloader-v{version}-macos-arm64.7z",
            f"UniversalDownloader-v{version}-macos-setup-arm64.7z",
            f"UniversalDownloader-v{version}-macos-x64.7z",
            f"UniversalDownloader-v{version}-macos-setup-x64.7z",
            f"UniversalDownloader-v{version}-android-arm64.7z",
            f"UniversalDownloader-v{version}-android-universal.7z",
            f"UniversalDownloader-v{version}-browser-extension.7z",
        ]
        if args.include_raw:
            expected_names.extend([
                "UniversalDownloader.exe",
                "UniversalDownloader-Setup-x64.exe",
                "UniversalDownloader-Setup-x64.msi",
                "UniversalDownloader-Setup-linux-x64",
                "UniversalDownloader-Setup-macos-arm64",
                "UniversalDownloader-Setup-macos-x64",
                "UniversalDownloader-linux-x64",
                "UniversalDownloader-android-arm64.apk",
                "UniversalDownloader-android-universal.apk",
            ])
        for name in expected_names:
            candidate = RELEASES_DIR / name
            if candidate.exists() and candidate.is_file():
                archives.append(candidate)
        if not archives:
            print_error(f"No built release files found in {RELEASES_DIR} for v{version}. Run without --publish-only first.")
            sys.exit(1)
    else:
        # Pre-flight quality gates
        if not args.skip_tests:
            if not run_preflight_checks():
                sys.exit(1)

        # Synchronize credit and branding assets
        ensure_release_assets()

        # 1. Build Standalone Python Backend
        python_bin = build_python_backend()
        ensure_release_ffmpeg()

        # 2. Build C# Avalonia for all platforms
        avalonia_proj = ROOT_DIR / "src" / "UniversalDownloader.Avalonia" / "UniversalDownloader.Avalonia.csproj"

        print_step("Publishing Self-Contained .NET 9 Frontend Executables")
        # Windows
        publish_dotnet_target(avalonia_proj, "win-x64", BUILD_TMP_DIR / "win-x64-avalonia")

        # Linux & macOS
        publish_dotnet_target(avalonia_proj, "linux-x64", BUILD_TMP_DIR / "linux-x64")
        publish_dotnet_target(avalonia_proj, "osx-x64", BUILD_TMP_DIR / "osx-x64")
        publish_dotnet_target(avalonia_proj, "osx-arm64", BUILD_TMP_DIR / "osx-arm64")

        # 3. Create Ultra-Compressed .7z Distribution Archives (LZMA2 -mx=9)
        archives.extend(package_windows_release(version, include_raw=args.include_raw))
        archives.extend(package_tar_release("linux-x64", "linux-x64", version, include_raw=args.include_raw))
        archives.extend(package_tar_release("macos-arm64", "osx-arm64", version, include_raw=args.include_raw))
        archives.extend(package_tar_release("macos-x64", "osx-x64", version, include_raw=args.include_raw))
        if not args.skip_android:
            archives.extend(build_and_package_android_release(version, include_raw=args.include_raw))
        if not args.skip_browser_extension:
            ext_pkg = package_browser_extension(version)
            if ext_pkg:
                archives.append(ext_pkg)
            for suffix in ("browser-extension-chrome.zip", "browser-extension-firefox.xpi"):
                candidate = RELEASES_DIR / f"UniversalDownloader-v{version}-{suffix}"
                if candidate.is_file() and candidate not in archives:
                    archives.append(candidate)

    # 4. Generate & verify SHA256 Checksums + archive integrity
    checksum_file = generate_checksums(archives)
    verify_release_archives(archives, checksum_file)
    all_release_files = archives + [checksum_file]

    # Summary
    print_step("Build Summary & Generated Release Files")
    for f in all_release_files:
        size_str = f"{f.stat().st_size / 1024 / 1024:.2f} MB" if f.name.endswith((".7z", ".zip", ".tar.gz", ".exe", ".msi", ".apk")) or f.stat().st_size > 1024 * 1024 else f"{f.stat().st_size} bytes"
        print(f"  • {Colors.BOLD}{f.name:<50}{Colors.RESET} ({size_str})")

    # 5. Publish to GitHub
    if not args.no_publish:
        release_notes = (
            f"## Universal Media Downloader {tag}\n\n"
            f"Production-grade media downloader with native cross-platform GUIs for Desktop (Windows, Linux, macOS) and Android.\n"
            f"All release packages are compressed using **7-Zip Ultra LZMA2 (`.7z`)** for minimum download size.\n\n"
            f"### Downloads (Ultra-Compressed `.7z` Archives):\n"
            f"- **Windows Setup Installer (MSI in `.7z` — Recommended)**: [`UniversalDownloader-v{version}-windows-setup-x64.7z`](https://github.com/{owner}/{repo}/releases/download/{tag}/UniversalDownloader-v{version}-windows-setup-x64.7z)\n"
            f"  *Extract and run `UniversalDownloader-Setup-x64.msi` for Start Menu & Desktop shortcuts, Add/Remove Programs integration, and clean upgrades.*\n"
            f"- **Windows Portable (Single `.exe` in `.7z`)**: [`UniversalDownloader-v{version}-windows-x64.7z`](https://github.com/{owner}/{repo}/releases/download/{tag}/UniversalDownloader-v{version}-windows-x64.7z)\n"
            f"  *Extract `UniversalDownloader.exe` and run directly — no installer, Python, or .NET runtime required.*\n"
            f"- **Android (ARM64 APK in `.7z` — Recommended)**: [`UniversalDownloader-v{version}-android-arm64.7z`](https://github.com/{owner}/{repo}/releases/download/{tag}/UniversalDownloader-v{version}-android-arm64.7z)\n"
            f"- **Android (Universal APK in `.7z` — All Devices)**: [`UniversalDownloader-v{version}-android-universal.7z`](https://github.com/{owner}/{repo}/releases/download/{tag}/UniversalDownloader-v{version}-android-universal.7z)\n"
            f"  *Native Kotlin + Jetpack Compose app with embedded yt-dlp + FFmpeg, Share Sheet support, and background notifications.*\n"
            f"- **Linux (Full GUI in `.7z`)**: [`UniversalDownloader-v{version}-linux-x64.7z`](https://github.com/{owner}/{repo}/releases/download/{tag}/UniversalDownloader-v{version}-linux-x64.7z)\n"
            f"  *Full Avalonia GUI running on Wayland and X11.*\n"
            f"- **macOS (Apple Silicon M-series in `.7z`)**: [`UniversalDownloader-v{version}-macos-arm64.7z`](https://github.com/{owner}/{repo}/releases/download/{tag}/UniversalDownloader-v{version}-macos-arm64.7z)\n"
            f"- **macOS (Intel x64 in `.7z`)**: [`UniversalDownloader-v{version}-macos-x64.7z`](https://github.com/{owner}/{repo}/releases/download/{tag}/UniversalDownloader-v{version}-macos-x64.7z)\n"
            f"- **Browser Companion Extension (Manifest V3 in `.7z`)**: [`UniversalDownloader-v{version}-browser-extension.7z`](https://github.com/{owner}/{repo}/releases/download/{tag}/UniversalDownloader-v{version}-browser-extension.7z)\n\n"
            f"### Features:\n"
            f"- **Built-in Update Checker**: Automatically checks GitHub Releases for newer Desktop & Android versions\n"
            f"- **Cross-Platform GUIs**: Avalonia 11 (Windows/Linux/macOS) + Native Jetpack Compose (Android)\n"
            f"- **Embedded Media Engine**: Multi-fragment concurrent streaming, auto metadata & thumbnail preview, stream explorer, codec selection\n"
            f"- **Profile & Cover Image Downloads**: Download HD profile pictures and cover/banner photos from Facebook, Snapchat, Instagram, X, and more\n"
            f"- **SQLite Download History & Live Logs**: Search, play/view downloaded media & images, and view copyable color-coded real-time logs\n"
        )
        publish_github_release(
            owner=owner,
            repo=repo,
            tag=tag,
            release_name=f"Universal Media Downloader {tag}",
            notes=release_notes,
            files=all_release_files,
            token=args.token,
            draft=args.draft,
            prerelease=args.prerelease,
        )
    else:
        print_success("Built release packages locally (--no-publish specified).")


if __name__ == "__main__":
    main()
