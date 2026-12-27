#!/usr/bin/env python3
"""Generate rich GitHub Release notes from CHANGELOG.md + standardized .7z asset links.

Used both by `.github/workflows/release.yml` on tag pushes (`body_path`) and locally
to backfill or preview release descriptions without bash-quoting issues.

Usage:
    python scripts/generate_release_notes.py 5.3.0
    python scripts/generate_release_notes.py 5.3.0 --out release_notes.md
"""

from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path
from typing import Optional

REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_CHANGELOG_PATH = REPO_ROOT / "CHANGELOG.md"
DEFAULT_OWNER = "Antony-Gh"
DEFAULT_REPO = "Universal-Donwloader"


def extract_changelog_section(changelog_text: str, version: str) -> tuple[Optional[str], Optional[str]]:
    """Return (current_section_body, previous_version) for `## [<version>]` in CHANGELOG.md."""
    clean_ver = version.strip().lstrip("vV")
    headers = list(re.finditer(r"^## \[([^\]]+)\].*$", changelog_text, re.MULTILINE))
    for idx, match in enumerate(headers):
        found_ver = match.group(1).strip().lstrip("vV")
        if found_ver != clean_ver:
            continue
        start = match.end()
        end = headers[idx + 1].start() if (idx + 1) < len(headers) else len(changelog_text)
        section = changelog_text[start:end].strip()
        # Trim trailing markdown horizontal rules (`---`)
        section = re.sub(r"\n+---\s*$", "", section).strip()
        prev_ver = headers[idx + 1].group(1).strip().lstrip("vV") if (idx + 1) < len(headers) else None
        return section, prev_ver
    return None, None


def build_release_notes(
    version: str,
    *,
    tag: Optional[str] = None,
    changelog_path: Path = DEFAULT_CHANGELOG_PATH,
    owner: str = DEFAULT_OWNER,
    repo: str = DEFAULT_REPO,
) -> str:
    """Compose complete GitHub Release Markdown combining CHANGELOG details and asset links."""
    clean_ver = version.strip().lstrip("vV")
    clean_tag = (tag or f"v{clean_ver}").strip()
    if not clean_tag.startswith("v"):
        clean_tag = f"v{clean_tag}"

    section: Optional[str] = None
    prev_ver: Optional[str] = None
    if changelog_path.is_file():
        text = changelog_path.read_text(encoding="utf-8")
        section, prev_ver = extract_changelog_section(text, clean_ver)

    base_dl = f"https://github.com/{owner}/{repo}/releases/download/{clean_tag}"
    lines = [
        f"## Universal Media Downloader {clean_tag}",
        "",
        "Production-grade media downloader with native cross-platform GUIs for Desktop (Windows, Linux, macOS) and Android.",
        "All release packages are compressed using **7-Zip Ultra LZMA2 (`.7z`)** for minimum download size.",
        "",
    ]

    if section:
        lines.append(section)
        lines.append("")

    lines.extend([
        "### Downloads (Ultra-Compressed `.7z` Archives)",
        f"- **Windows Setup Installer (Custom Avalonia Wizard in `.7z` — Recommended)**: [`UniversalDownloader-v{clean_ver}-windows-setup-x64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-windows-setup-x64.7z)",
        f"- **Windows Slim Online Setup (Lightweight ~23 MB direct `.exe`)**: [`UniversalDownloader-v{clean_ver}-windows-online-setup-x64.exe`]({base_dl}/UniversalDownloader-v{clean_ver}-windows-online-setup-x64.exe)",
        "  *Extract and run `UniversalDownloader-Setup-x64.exe` for Start Menu & Desktop shortcuts, protocol handlers, Add/Remove Programs integration, and clean upgrades/uninstalls.*",
        f"- **Windows Portable (Single `.exe` in `.7z`)**: [`UniversalDownloader-v{clean_ver}-windows-x64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-windows-x64.7z)",
        "  *Extract `UniversalDownloader.exe` and run directly — no installer, Python, or .NET runtime required.*",
        f"- **Android (ARM64 APK in `.7z` — Recommended)**: [`UniversalDownloader-v{clean_ver}-android-arm64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-android-arm64.7z)",
        f"- **Android (Universal APK in `.7z` — All Devices)**: [`UniversalDownloader-v{clean_ver}-android-universal.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-android-universal.7z)",
        "  *Native Kotlin + Jetpack Compose app with embedded yt-dlp + FFmpeg, Share Sheet support, and background notifications.*",
        f"- **Linux Setup Installer (Custom Avalonia Wizard in `.7z`)**: [`UniversalDownloader-v{clean_ver}-linux-setup-x64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-linux-setup-x64.7z)",
        f"- **Linux Slim Online Setup (Lightweight in `.7z`)**: [`UniversalDownloader-v{clean_ver}-linux-online-setup-x64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-linux-online-setup-x64.7z)",
        f"- **Linux Debian/Ubuntu Package (`.deb`)**: [`UniversalDownloader-v{clean_ver}-linux-x64.deb`]({base_dl}/UniversalDownloader-v{clean_ver}-linux-x64.deb)",
        f"- **Linux Portable (Full GUI in `.7z`)**: [`UniversalDownloader-v{clean_ver}-linux-x64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-linux-x64.7z)",
        "  *Full Avalonia GUI running on Wayland and X11 with `.desktop` integration via Setup.*",
        f"- **macOS Setup Installer (Apple Silicon / Intel in `.7z`)**: [`UniversalDownloader-v{clean_ver}-macos-setup-arm64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-macos-setup-arm64.7z) | [`UniversalDownloader-v{clean_ver}-macos-setup-x64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-macos-setup-x64.7z)",
        f"- **macOS Drag-to-Applications Disk Image (`.dmg`)**: [`UniversalDownloader-v{clean_ver}-macos-arm64.dmg`]({base_dl}/UniversalDownloader-v{clean_ver}-macos-arm64.dmg) | [`UniversalDownloader-v{clean_ver}-macos-x64.dmg`]({base_dl}/UniversalDownloader-v{clean_ver}-macos-x64.dmg)",
        f"- **macOS Portable (Apple Silicon M-series in `.7z`)**: [`UniversalDownloader-v{clean_ver}-macos-arm64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-macos-arm64.7z)",
        f"- **macOS Portable (Intel x64 in `.7z`)**: [`UniversalDownloader-v{clean_ver}-macos-x64.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-macos-x64.7z)",
        f"- **Browser Companion Extension (Manifest V3 in `.7z`)**: [`UniversalDownloader-v{clean_ver}-browser-extension.7z`]({base_dl}/UniversalDownloader-v{clean_ver}-browser-extension.7z)",
        f"- **SHA-256 Checksums**: [`SHA256SUMS.txt`]({base_dl}/SHA256SUMS.txt)",
        "",
    ])

    if prev_ver:
        lines.append(
            f"**Full Changelog**: [`v{prev_ver}...{clean_tag}`](https://github.com/{owner}/{repo}/compare/v{prev_ver}...{clean_tag})"
        )

    return "\n".join(lines).rstrip() + "\n"


def main(argv: Optional[list[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Generate GitHub release notes from CHANGELOG.md.")
    parser.add_argument("version", help="Release version (e.g. 5.3.0 or v5.3.0)")
    parser.add_argument("--tag", default=None, help="Git tag (defaults to v<version>)")
    parser.add_argument("--changelog", type=Path, default=DEFAULT_CHANGELOG_PATH)
    parser.add_argument("--owner", default=DEFAULT_OWNER)
    parser.add_argument("--repo", default=DEFAULT_REPO)
    parser.add_argument("--out", type=Path, default=None, help="Optional output Markdown file path")
    args = parser.parse_args(argv)

    notes = build_release_notes(
        args.version,
        tag=args.tag,
        changelog_path=args.changelog,
        owner=args.owner,
        repo=args.repo,
    )
    if args.out:
        args.out.parent.mkdir(parents=True, exist_ok=True)
        args.out.write_text(notes, encoding="utf-8")
    else:
        if hasattr(sys.stdout, "reconfigure"):
            sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        print(notes, end="")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
