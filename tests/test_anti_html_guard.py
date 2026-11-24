from pathlib import Path
import pytest
from universal_downloader.integrity import (
    is_binary_file_name,
    is_html_or_challenge,
    verify_anti_html_guard,
)


def test_is_binary_file_name():
    assert is_binary_file_name("video.mp4") is True
    assert is_binary_file_name("archive.tar.gz") is True
    assert is_binary_file_name("archive.zip") is True
    assert is_binary_file_name("app.exe") is True
    assert is_binary_file_name("song.flac") is True
    assert is_binary_file_name("page.html") is False
    assert is_binary_file_name("notes.txt") is False
    assert is_binary_file_name("data.json") is False


def test_is_html_or_challenge_headers():
    is_html, reason = is_html_or_challenge(headers={"cf-mitigated": "challenge"})
    assert is_html is True
    assert "Cloudflare" in reason

    is_html, reason = is_html_or_challenge(headers={"Content-Type": "text/html; charset=utf-8"}, size=1024)
    assert is_html is True
    assert "HTML content-type" in reason

    is_html, _ = is_html_or_challenge(headers={"Content-Type": "video/mp4"}, size=50000)
    assert is_html is False


def test_is_html_or_challenge_body():
    sample = b"<!DOCTYPE html><html><head><title>Access Denied</title></head><body>Login required</body></html>"
    is_html, reason = is_html_or_challenge(body_sample=sample)
    assert is_html is True

    turnstile_sample = b"<script>window._cf_chl_opt = {};</script>"
    is_html, reason = is_html_or_challenge(body_sample=turnstile_sample)
    assert is_html is True

    valid_media_sample = b"\x00\x00\x00 ftypisom\x00\x00\x02\x00isomiso2avc1mp41"
    is_html, _ = is_html_or_challenge(body_sample=valid_media_sample)
    assert is_html is False


def test_verify_anti_html_guard_on_disk(tmp_path: Path):
    # Test valid binary
    binary_file = tmp_path / "sample.mp4"
    binary_file.write_bytes(b"\x00\x00\x00 ftypisom" + b"\x00" * 2000)
    ok, _ = verify_anti_html_guard(binary_file)
    assert ok is True

    # Test false 200 html file masquerading as mp4
    fake_mp4 = tmp_path / "fake.mp4"
    fake_mp4.write_text("<!DOCTYPE html><html><head><title>Just a moment...</title></head></html>", encoding="utf-8")
    ok, reason = verify_anti_html_guard(fake_mp4)
    assert ok is False
    assert "Paywall/Challenge" in reason

    # Non-binary file should be ignored by the guard
    html_file = tmp_path / "index.html"
    html_file.write_text("<!DOCTYPE html><html></html>", encoding="utf-8")
    ok, _ = verify_anti_html_guard(html_file)
    assert ok is True
