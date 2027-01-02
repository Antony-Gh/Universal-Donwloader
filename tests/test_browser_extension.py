"""Tests for the standalone Manifest V3 Browser Extension (browser/extension/)."""

from __future__ import annotations

import json
from pathlib import Path

from universal_downloader.native_host import DEFAULT_FIREFOX_EXTENSIONS, HOST_NAME

EXT_DIR = Path(__file__).resolve().parent.parent / "browser" / "extension"


def test_extension_manifest_v3_structure() -> None:
    manifest_path = EXT_DIR / "manifest.json"
    assert manifest_path.is_file()

    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    assert manifest["manifest_version"] == 3
    assert "nativeMessaging" in manifest["permissions"]
    assert "contextMenus" in manifest["permissions"]
    assert "activeTab" in manifest["permissions"]
    assert "scripting" in manifest["permissions"]

    # Service worker, popup, and content script files exist
    bg_script = EXT_DIR / manifest["background"]["service_worker"]
    popup_html = EXT_DIR / manifest["action"]["default_popup"]
    popup_js = EXT_DIR / "popup.js"
    content_js = EXT_DIR / "content.js"
    assert bg_script.is_file()
    assert popup_html.is_file()
    assert popup_js.is_file()
    assert content_js.is_file()
    assert "content_scripts" in manifest

    # Firefox gecko extension ID matches DEFAULT_FIREFOX_EXTENSIONS in native_host.py
    gecko_id = manifest["browser_specific_settings"]["gecko"]["id"]
    assert gecko_id in DEFAULT_FIREFOX_EXTENSIONS


def test_extension_scripts_reference_matching_native_host() -> None:
    bg_text = (EXT_DIR / "background.js").read_text(encoding="utf-8")
    popup_text = (EXT_DIR / "popup.js").read_text(encoding="utf-8")

    assert HOST_NAME in bg_text
    assert HOST_NAME in popup_text
    assert "downloader://" in bg_text
    assert "downloader://" in popup_text


def test_extension_bypass_modifier_support() -> None:
    bg_text = (EXT_DIR / "background.js").read_text(encoding="utf-8")
    content_text = (EXT_DIR / "content.js").read_text(encoding="utf-8")

    assert "register_bypass" in bg_text
    assert "isBypassed" in bg_text
    assert "isBypassHeld" in content_text
    assert "register_bypass" in content_text


def test_package_extension_creates_valid_chrome_zip_and_firefox_xpi(tmp_path: Path) -> None:
    import zipfile
    from scripts.package_extension import build_extension_packages

    built = build_extension_packages("6.9.0", out_dir=tmp_path, extension_dir=EXT_DIR)
    chrome_zip = built["chrome_zip"]
    firefox_xpi = built["firefox_xpi"]

    assert chrome_zip.name == "UniversalDownloader-v6.9.0-browser-extension-chrome.zip"
    assert firefox_xpi.name == "UniversalDownloader-v6.9.0-browser-extension-firefox.xpi"
    assert chrome_zip.is_file() and chrome_zip.stat().st_size > 1000
    assert firefox_xpi.is_file() and firefox_xpi.stat().st_size > 1000

    for archive_path in (chrome_zip, firefox_xpi):
        with zipfile.ZipFile(archive_path, "r") as zf:
            names = set(zf.namelist())
            assert "manifest.json" in names
            assert "background.js" in names
            assert "content.js" in names
            assert "popup.html" in names
            assert "popup.js" in names
            assert not any(n.endswith((".pyc", ".tmp")) for n in names)
