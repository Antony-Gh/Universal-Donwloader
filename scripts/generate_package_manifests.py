"""Generate WinGet and Homebrew Cask manifests from release version and SHA256SUMS.txt."""

from __future__ import annotations

import argparse
from pathlib import Path
import re


REPO_OWNER = "Antony-Gh"
REPO_NAME = "Universal-Donwloader"
PACKAGE_ID = "Antony-Gh.UniversalDownloader"
ANDROID_APP_ID = "com.universaldownloader.app"
APP_NAME = "Universal Media Downloader"
PUBLISHER = "Antony-Gh"
HOMEPAGE = f"https://github.com/{REPO_OWNER}/{REPO_NAME}"


def parse_sha256sums(text: str) -> dict[str, str]:
    """Parse standard sha256sum output lines into {filename: lowercase_sha256}."""
    hashes: dict[str, str] = {}
    for raw_line in text.splitlines():
        line = raw_line.strip()
        if not line:
            continue
        match = re.match(r"^([0-9a-fA-F]{64})\s+\*?(.+)$", line)
        if match:
            digest, fname = match.groups()
            hashes[Path(fname.strip()).name] = digest.lower()
    return hashes


def render_winget_version_yaml(version: str) -> str:
    clean_ver = version.lstrip("vV")
    return (
        f"PackageIdentifier: {PACKAGE_ID}\n"
        f"PackageVersion: {clean_ver}\n"
        "DefaultLocale: en-US\n"
        "ManifestType: version\n"
        "ManifestVersion: 1.9.0\n"
    )


def render_winget_installer_yaml(
    version: str,
    installer_url: str,
    installer_sha256: str,
    release_date: str | None = None,
) -> str:
    clean_ver = version.lstrip("vV")
    date_line = f"ReleaseDate: {release_date}\n" if release_date else ""
    return (
        f"PackageIdentifier: {PACKAGE_ID}\n"
        f"PackageVersion: {clean_ver}\n"
        "InstallerLocale: en-US\n"
        "MinimumOSVersion: 10.0.17763.0\n"
        "InstallerType: exe\n"
        "Scope: user\n"
        "InstallModes:\n"
        "  - interactive\n"
        "  - silent\n"
        "  - silentWithProgress\n"
        "InstallerSwitches:\n"
        "  Silent: --silent --current-user --no-launch\n"
        "  SilentWithProgress: --silent --current-user --no-launch\n"
        "  Custom: --install-dir \"<DIR>\"\n"
        "UpgradeBehavior: install\n"
        "Protocols:\n"
        "  - udloader\n"
        "  - downloader\n"
        f"{date_line}"
        "Installers:\n"
        "  - Architecture: x64\n"
        f"    InstallerUrl: {installer_url}\n"
        f"    InstallerSha256: {installer_sha256.upper()}\n"
        "ManifestType: installer\n"
        "ManifestVersion: 1.9.0\n"
    )


def render_winget_locale_en_yaml(version: str) -> str:
    clean_ver = version.lstrip("vV")
    return (
        f"PackageIdentifier: {PACKAGE_ID}\n"
        f"PackageVersion: {clean_ver}\n"
        "PackageLocale: en-US\n"
        f"Publisher: {PUBLISHER}\n"
        f"PublisherUrl: https://github.com/{REPO_OWNER}\n"
        f"PublisherSupportUrl: {HOMEPAGE}/issues\n"
        f"PackageName: {APP_NAME}\n"
        f"PackageUrl: {HOMEPAGE}\n"
        "License: MIT\n"
        f"LicenseUrl: {HOMEPAGE}/blob/master/LICENSE\n"
        "ShortDescription: High-speed cross-platform media downloader supporting 1,000+ platforms.\n"
        "Description: >-\n"
        "  Universal Media Downloader is a modern Avalonia desktop application backed by\n"
        "  yt-dlp and FFmpeg for downloading video, audio, playlists, clips, and metadata\n"
        "  from 1,000+ platforms with bilingual EN/AR RTL support.\n"
        "Moniker: universal-downloader\n"
        "Tags:\n"
        "  - downloader\n"
        "  - yt-dlp\n"
        "  - ffmpeg\n"
        "  - media\n"
        "  - video\n"
        "  - audio\n"
        f"ReleaseNotesUrl: {HOMEPAGE}/releases/tag/v{clean_ver}\n"
        "ManifestType: defaultLocale\n"
        "ManifestVersion: 1.9.0\n"
    )


def render_winget_locale_ar_yaml(version: str) -> str:
    clean_ver = version.lstrip("vV")
    return (
        f"PackageIdentifier: {PACKAGE_ID}\n"
        f"PackageVersion: {clean_ver}\n"
        "PackageLocale: ar-SA\n"
        f"Publisher: {PUBLISHER}\n"
        f"PackageName: {APP_NAME}\n"
        f"PackageUrl: {HOMEPAGE}\n"
        "License: MIT\n"
        "ShortDescription: أداة تنزيل وسائط عالية السرعة تدعم أكثر من 1000 منصة بواجهة عربية وإنجليزية.\n"
        f"ReleaseNotesUrl: {HOMEPAGE}/releases/tag/v{clean_ver}\n"
        "ManifestType: locale\n"
        "ManifestVersion: 1.9.0\n"
    )


def render_homebrew_cask(version: str, sha256_arm64: str, sha256_x64: str) -> str:
    clean_ver = version.lstrip("vV")
    return (
        'cask "universal-downloader" do\n'
        "  arch arm: \"arm64\", intel: \"x64\"\n\n"
        f'  version "{clean_ver}"\n'
        f'  sha256 arm:   "{sha256_arm64.lower()}",\n'
        f'         intel: "{sha256_x64.lower()}"\n\n'
        f'  url "{HOMEPAGE}/releases/download/v#{{version}}/UniversalDownloader-v#{{version}}-macos-#{{arch}}.dmg",\n'
        '      verified: "github.com/Antony-Gh/Universal-Donwloader/"\n'
        f'  name "{APP_NAME}"\n'
        '  desc "Cross-platform video, audio, and playlist downloader backed by yt-dlp and FFmpeg"\n'
        f'  homepage "{HOMEPAGE}"\n\n'
        "  livecheck do\n"
        "    url :url\n"
        "    strategy :github_latest\n"
        "  end\n\n"
        "  depends_on macos: \">= :monterey\"\n\n"
        '  app "Universal Media Downloader.app"\n\n'
        "  zap trash: [\n"
        '    "~/.config/universal-downloader",\n'
        '    "~/.universal_downloader",\n'
        '    "~/Library/Application Support/UniversalDownloader",\n'
        "  ]\n"
        "end\n"
    )


def render_fdroid_recipe(version: str, version_code: int | None = None) -> str:
    clean_ver = version.lstrip("vV")
    if version_code is None:
        parts = [int(p) for p in re.findall(r"\d+", clean_ver)[:3]]
        while len(parts) < 3:
            parts.append(0)
        version_code = parts[0] * 100 + parts[1] * 10 + parts[2]

    return (
        "Categories:\n"
        "  - Multimedia\n"
        "  - Internet\n"
        "License: MIT\n"
        f"AuthorName: {PUBLISHER}\n"
        f"WebSite: {HOMEPAGE}\n"
        f"SourceCode: {HOMEPAGE}\n"
        f"IssueTracker: {HOMEPAGE}/issues\n"
        f"Changelog: {HOMEPAGE}/releases\n\n"
        f"AutoName: {APP_NAME}\n\n"
        f"RepoType: git\n"
        f"Repo: {HOMEPAGE}.git\n\n"
        "Builds:\n"
        f"  - versionName: {clean_ver}\n"
        f"    versionCode: {version_code}\n"
        f"    commit: v{clean_ver}\n"
        "    subdir: android/app\n"
        "    gradle:\n"
        "      - yes\n"
        "    prebuild:\n"
        "      - rm -f ../release-keystore.jks\n\n"
        "AutoUpdateMode: Version\n"
        "UpdateCheckMode: Tags ^v[0-9]+\\.[0-9]+\\.[0-9]+$\n"
        f"CurrentVersion: {clean_ver}\n"
        f"CurrentVersionCode: {version_code}\n"
    )


def generate_manifests(
    version: str,
    checksums: dict[str, str],
    out_dir: Path,
    release_date: str | None = None,
) -> list[Path]:
    clean_ver = version.lstrip("vV")
    placeholder = "0" * 64

    win_exe_name = f"UniversalDownloader-v{clean_ver}-windows-online-setup-x64.exe"
    win_setup_7z = f"UniversalDownloader-v{clean_ver}-windows-setup-x64.7z"
    win_sha = checksums.get(win_exe_name) or checksums.get(win_setup_7z) or placeholder
    win_url = f"{HOMEPAGE}/releases/download/v{clean_ver}/{win_exe_name}"

    mac_arm_dmg = f"UniversalDownloader-v{clean_ver}-macos-arm64.dmg"
    mac_x64_dmg = f"UniversalDownloader-v{clean_ver}-macos-x64.dmg"
    arm_sha = checksums.get(mac_arm_dmg) or placeholder
    x64_sha = checksums.get(mac_x64_dmg) or placeholder

    winget_dir = out_dir / "winget" / "manifests" / "a" / "Antony-Gh" / "UniversalDownloader" / clean_ver
    homebrew_dir = out_dir / "homebrew" / "Casks"
    fdroid_dir = out_dir / "fdroid"
    winget_dir.mkdir(parents=True, exist_ok=True)
    homebrew_dir.mkdir(parents=True, exist_ok=True)
    fdroid_dir.mkdir(parents=True, exist_ok=True)

    outputs: list[tuple[Path, str]] = [
        (winget_dir / f"{PACKAGE_ID}.yaml", render_winget_version_yaml(clean_ver)),
        (
            winget_dir / f"{PACKAGE_ID}.installer.yaml",
            render_winget_installer_yaml(clean_ver, win_url, win_sha, release_date=release_date),
        ),
        (winget_dir / f"{PACKAGE_ID}.locale.en-US.yaml", render_winget_locale_en_yaml(clean_ver)),
        (winget_dir / f"{PACKAGE_ID}.locale.ar-SA.yaml", render_winget_locale_ar_yaml(clean_ver)),
        (homebrew_dir / "universal-downloader.rb", render_homebrew_cask(clean_ver, arm_sha, x64_sha)),
        (fdroid_dir / f"{ANDROID_APP_ID}.yml", render_fdroid_recipe(clean_ver)),
    ]

    written: list[Path] = []
    for path, content in outputs:
        path.write_text(content, encoding="utf-8", newline="\n")
        written.append(path)
    return written


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Generate WinGet and Homebrew Cask manifests.")
    parser.add_argument("version", help="Release version (e.g. 6.2.0 or v6.2.0)")
    parser.add_argument("--checksums", type=Path, help="Path to SHA256SUMS.txt")
    parser.add_argument("--out-dir", type=Path, default=Path("packaging"), help="Output directory (default: packaging)")
    parser.add_argument("--release-date", help="ISO release date (YYYY-MM-DD)")
    args = parser.parse_args(argv)

    checksums: dict[str, str] = {}
    if args.checksums and args.checksums.is_file():
        checksums = parse_sha256sums(args.checksums.read_text(encoding="utf-8"))

    written = generate_manifests(args.version, checksums, args.out_dir, release_date=args.release_date)
    for path in written:
        print(f"Generated {path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
