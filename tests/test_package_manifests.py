"""Tests for package manager manifest and F-Droid screenshot generators."""

from pathlib import Path

from scripts.generate_fdroid_screenshots import generate_all
from scripts.generate_package_manifests import generate_manifests, parse_sha256sums


def test_generate_package_manifests(tmp_path):
    ver = "6.2.0"
    sha_win = "a" * 64
    sha_arm = "b" * 64
    sha_x64 = "c" * 64
    checksum_file = tmp_path / "SHA256SUMS.txt"
    checksum_file.write_text(
        f"{sha_win}  UniversalDownloader-v{ver}-windows-online-setup-x64.exe\n"
        f"{sha_arm}  UniversalDownloader-v{ver}-macos-arm64.dmg\n"
        f"{sha_x64}  UniversalDownloader-v{ver}-macos-x64.dmg\n",
        encoding="utf-8",
    )

    checksums = parse_sha256sums(checksum_file.read_text(encoding="utf-8"))
    out_files = generate_manifests(ver, checksums, tmp_path / "packaging", release_date="2026-12-27")
    assert len(out_files) == 6

    installer_yaml = (
        tmp_path / "packaging/winget/manifests/a/Antony-Gh/UniversalDownloader/6.2.0/Antony-Gh.UniversalDownloader.installer.yaml"
    ).read_text(encoding="utf-8")
    assert f"InstallerSha256: {sha_win.upper()}" in installer_yaml
    assert f"UniversalDownloader-v{ver}-windows-online-setup-x64.exe" in installer_yaml
    assert "--silent --current-user --no-launch" in installer_yaml

    cask = (tmp_path / "packaging/homebrew/Casks/universal-downloader.rb").read_text(encoding="utf-8")
    assert f'version "{ver}"' in cask
    assert sha_arm in cask
    assert sha_x64 in cask
    assert 'app "Universal Media Downloader.app"' in cask

    fdroid = (tmp_path / "packaging/fdroid/com.universaldownloader.app.yml").read_text(encoding="utf-8")
    assert f"CurrentVersion: {ver}" in fdroid
    assert "CurrentVersionCode: 620" in fdroid
    assert "subdir: android/app" in fdroid


def test_generate_fdroid_screenshots(tmp_path):
    files = generate_all(tmp_path / "fastlane")
    assert len(files) == 6
    for f in files:
        assert f.is_file()
        assert f.stat().st_size > 10_000
