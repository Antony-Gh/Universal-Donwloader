"""Tests for scripts/generate_release_notes.py."""

from pathlib import Path

from scripts.generate_release_notes import build_release_notes, extract_changelog_section


def test_extract_changelog_section_reads_exact_version_and_prev():
    sample = (
        "# Changelog\n\n"
        "## [5.3.0] - 2026-12-06\n\n"
        "### Rich Diagnostics\n\n"
        "- Added XYZ.\n\n"
        "---\n\n"
        "## [5.2.1] - 2026-12-06\n\n"
        "- Older line.\n"
    )
    body, prev = extract_changelog_section(sample, "v5.3.0")
    assert prev == "5.2.1"
    assert body is not None
    assert "### Rich Diagnostics" in body
    assert "- Added XYZ." in body
    assert "Older line" not in body
    assert not body.endswith("---")


def test_build_release_notes_includes_changelog_assets_and_fallback(tmp_path: Path):
    notes = build_release_notes("5.3.0")
    assert "## Universal Media Downloader v5.3.0" in notes
    assert "Maintainer Analytics & Database Inspector" in notes
    assert "UniversalDownloader-v5.3.0-windows-setup-x64.7z" in notes
    assert "SHA256SUMS.txt" in notes
    assert "compare/v5.2.1...v5.3.0" in notes

    empty_notes = build_release_notes("9.9.9", changelog_path=tmp_path / "missing.md")
    assert "## Universal Media Downloader v9.9.9" in empty_notes
    assert "UniversalDownloader-v9.9.9-windows-x64.7z" in empty_notes
