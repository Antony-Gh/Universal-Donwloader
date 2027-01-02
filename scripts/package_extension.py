#!/usr/bin/env python3
"""
Package the MV3 browser companion (`browser/extension/`) into store-ready archives:
  - Chrome / Edge Web Store `.zip` (`UniversalDownloader-v<ver>-browser-extension-chrome.zip`)
  - Firefox Add-ons (AMO) `.xpi` (`UniversalDownloader-v<ver>-browser-extension-firefox.xpi`)
"""

from __future__ import annotations

import argparse
import json
import sys
import zipfile
from pathlib import Path

ROOT_DIR = Path(__file__).resolve().parent.parent
DEFAULT_EXT_DIR = ROOT_DIR / "browser" / "extension"
EXCLUDED_SUFFIXES = {".pyc", ".pyo", ".ds_store", ".tmp", ".bak"}
EXCLUDED_NAMES = {".DS_Store", "Thumbs.db", "__pycache__"}


def _should_include(path: Path, rel_parts: tuple[str, ...]) -> bool:
    if any(part in EXCLUDED_NAMES or part.startswith(".") for part in rel_parts):
        return False
    if path.suffix.lower() in EXCLUDED_SUFFIXES:
        return False
    return path.is_file()


def build_extension_packages(
    version: str,
    out_dir: Path,
    extension_dir: Path = DEFAULT_EXT_DIR,
) -> dict[str, Path]:
    """Validate `manifest.json` and create Chrome Web Store `.zip` and Firefox `.xpi` packages."""
    clean_ver = version.lstrip("v")
    manifest_path = extension_dir / "manifest.json"
    if not manifest_path.is_file():
        raise FileNotFoundError(f"Browser extension manifest.json not found in {extension_dir}")

    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    if manifest.get("manifest_version") != 3:
        raise ValueError("Expected Manifest V3 in browser/extension/manifest.json")
    gecko_id = (
        manifest.get("browser_specific_settings", {})
        .get("gecko", {})
        .get("id")
    )
    if not gecko_id:
        raise ValueError("Missing browser_specific_settings.gecko.id for Firefox .xpi packaging")

    out_dir.mkdir(parents=True, exist_ok=True)
    files = sorted(
        p for p in extension_dir.rglob("*")
        if _should_include(p, p.relative_to(extension_dir).parts)
    )

    chrome_zip = out_dir / f"UniversalDownloader-v{clean_ver}-browser-extension-chrome.zip"
    firefox_xpi = out_dir / f"UniversalDownloader-v{clean_ver}-browser-extension-firefox.xpi"

    for dest in (chrome_zip, firefox_xpi):
        with zipfile.ZipFile(dest, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
            for item in files:
                zf.write(item, arcname=item.relative_to(extension_dir).as_posix())

    return {"chrome_zip": chrome_zip, "firefox_xpi": firefox_xpi}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Package Chrome .zip and Firefox .xpi browser extensions.")
    parser.add_argument("version", help="Release version (e.g. 6.9.0)")
    parser.add_argument("--ext-dir", type=Path, default=DEFAULT_EXT_DIR, help="Path to extension source folder.")
    parser.add_argument("--out-dir", type=Path, default=ROOT_DIR / "releases", help="Destination directory.")
    args = parser.parse_args(argv)

    built = build_extension_packages(args.version, args.out_dir, extension_dir=args.ext_dir)
    for label, path in built.items():
        print(f"[extension] {label}: {path} ({path.stat().st_size:,} bytes)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
