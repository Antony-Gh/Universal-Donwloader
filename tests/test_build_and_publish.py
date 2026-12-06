"""Tests for build_and_publish.py CLI flags and --exe-only build-and-run workflow."""

from __future__ import annotations

import subprocess
import sys
from pathlib import Path
from unittest.mock import MagicMock

import build_and_publish as bap


def test_cli_exe_only_builds_and_launches_without_tests_or_artifacts(monkeypatch, tmp_path):
    """--exe-only must skip tests, other OS targets, .7z/MSI/Android packaging, checksums, and GitHub publish."""
    fake_root = tmp_path / "repo"
    (fake_root / "src" / "UniversalDownloader.Avalonia").mkdir(parents=True)
    (fake_root / "src" / "UniversalDownloader.Avalonia" / "UniversalDownloader.Avalonia.csproj").write_text("<Project/>", encoding="utf-8")
    (fake_root / "dist").mkdir()
    (fake_root / "app_config.json").write_text('{"version_name": "5.4.0", "github_owner": "Antony-Gh", "github_repo": "Universal-Donwloader"}\n', encoding="utf-8")

    monkeypatch.setattr(bap, "ROOT_DIR", fake_root)
    monkeypatch.setattr(bap, "APP_CONFIG_FILE", fake_root / "app_config.json")
    monkeypatch.setattr(bap, "BUILD_TMP_DIR", fake_root / "build_temp")
    monkeypatch.setattr(bap, "RELEASES_DIR", fake_root / "releases")

    calls: list[str] = []

    def fail_if_called(name: str):
        def _inner(*args, **kwargs):
            raise AssertionError(f"{name} must not be called in --exe-only mode")
        return _inner

    monkeypatch.setattr(bap, "run_preflight_checks", fail_if_called("run_preflight_checks"))
    monkeypatch.setattr(bap, "package_windows_release", fail_if_called("package_windows_release"))
    monkeypatch.setattr(bap, "package_tar_release", fail_if_called("package_tar_release"))
    monkeypatch.setattr(bap, "build_and_package_android_release", fail_if_called("build_and_package_android_release"))
    monkeypatch.setattr(bap, "package_browser_extension", fail_if_called("package_browser_extension"))
    monkeypatch.setattr(bap, "generate_checksums", fail_if_called("generate_checksums"))
    monkeypatch.setattr(bap, "verify_release_archives", fail_if_called("verify_release_archives"))
    monkeypatch.setattr(bap, "publish_github_release", fail_if_called("publish_github_release"))

    monkeypatch.setattr(bap, "ensure_release_assets", lambda: calls.append("assets"))
    monkeypatch.setattr(bap, "ensure_release_ffmpeg", lambda: calls.append("ffmpeg"))
    monkeypatch.setattr(bap, "build_python_backend", lambda: calls.append("backend") or (fake_root / "dist" / "downloader.exe"))

    built_rids: list[str] = []

    def fake_publish_dotnet(project_path: Path, rid: str, output_dir: Path) -> bool:
        built_rids.append(rid)
        output_dir.mkdir(parents=True, exist_ok=True)
        exe = output_dir / "UniversalDownloader.exe"
        exe.write_bytes(b"MZ" + b"\x00" * (1024 * 1024 + 64))
        return True

    monkeypatch.setattr(bap, "publish_dotnet_target", fake_publish_dotnet)
    monkeypatch.setattr(bap.subprocess, "run", lambda *a, **kw: subprocess.CompletedProcess(args=[], returncode=0))

    launched_paths: list[Path] = []
    fake_popen = MagicMock()

    def fake_launch(exe_path: Path):
        launched_paths.append(exe_path)
        return fake_popen

    monkeypatch.setattr(bap, "launch_executable", fake_launch)
    monkeypatch.setattr(sys, "argv", ["build_and_publish.py", "--exe-only"])

    bap.main()

    assert built_rids == ["win-x64"]
    assert "backend" in calls
    assert launched_paths == [fake_root / "UniversalDownloader.exe"]
    assert (fake_root / "UniversalDownloader.exe").exists()
    assert not (fake_root / "releases").exists()


def test_exe_only_skip_backend_reuses_existing_binary(monkeypatch, tmp_path):
    """--exe-only --skip-backend must skip PyInstaller when dist/downloader(.exe) already exists."""
    fake_root = tmp_path / "repo"
    (fake_root / "src" / "UniversalDownloader.Avalonia").mkdir(parents=True)
    (fake_root / "src" / "UniversalDownloader.Avalonia" / "UniversalDownloader.Avalonia.csproj").write_text("<Project/>", encoding="utf-8")
    (fake_root / "dist").mkdir()
    exe_name = "downloader.exe" if sys.platform.startswith("win") else "downloader"
    (fake_root / "dist" / exe_name).write_bytes(b"ok")

    monkeypatch.setattr(bap, "ROOT_DIR", fake_root)
    monkeypatch.setattr(bap, "BUILD_TMP_DIR", fake_root / "build_temp")
    monkeypatch.setattr(bap, "ensure_release_assets", lambda: None)
    monkeypatch.setattr(bap, "ensure_release_ffmpeg", lambda: None)

    def fail_backend():
        raise AssertionError("build_python_backend must not run when --skip-backend and dist binary exists")

    monkeypatch.setattr(bap, "build_python_backend", fail_backend)

    def fake_publish_dotnet(project_path: Path, rid: str, output_dir: Path) -> bool:
        output_dir.mkdir(parents=True, exist_ok=True)
        (output_dir / "UniversalDownloader.exe").write_bytes(b"MZ" + b"\x00" * (1024 * 1024 + 32))
        return True

    monkeypatch.setattr(bap, "publish_dotnet_target", fake_publish_dotnet)
    monkeypatch.setattr(bap.subprocess, "run", lambda *a, **kw: subprocess.CompletedProcess(args=[], returncode=0))

    launched: list[Path] = []
    monkeypatch.setattr(bap, "launch_executable", lambda p: launched.append(p))

    out = bap.build_and_run_windows_exe(skip_backend=True, launch=True)
    assert out == fake_root / "UniversalDownloader.exe"
    assert launched == [fake_root / "UniversalDownloader.exe"]
