"""Tests for URL Refresher and Expired Address Swapper."""

from unittest.mock import MagicMock, patch

from universal_downloader.cli import build_parser
from universal_downloader.config import build_config
from universal_downloader.url_refresher import probe_download_url, validate_refresh_match


def test_cli_refresh_url_parsing():
    parser = build_parser()
    args = parser.parse_args(["https://old.example.com/file.mp4", "--refresh-url", "https://new.example.com/fresh.mp4"])
    config = build_config(args)
    assert config.refresh_url == "https://new.example.com/fresh.mp4"


def test_validate_refresh_match_empty_and_malformed():
    ok, msg = validate_refresh_match("")
    assert not ok
    assert "empty" in msg.lower()

    ok, msg = validate_refresh_match("not_a_valid_url")
    assert not ok
    assert "invalid" in msg.lower()


@patch("urllib.request.urlopen")
def test_probe_download_url_success(mock_urlopen):
    mock_resp = MagicMock()
    mock_resp.status = 200
    mock_resp.headers = {
        "Content-Length": "10485760",
        "Accept-Ranges": "bytes",
        "Content-Type": "video/mp4",
    }
    mock_resp.geturl.return_value = "https://cdn.example.com/video.mp4"
    mock_resp.__enter__.return_value = mock_resp

    mock_urlopen.return_value = mock_resp

    res = probe_download_url("https://cdn.example.com/video.mp4")
    assert res["ok"] is True
    assert res["content_length"] == 10485760
    assert res["accepts_ranges"] is True
    assert res["content_type"] == "video/mp4"


@patch("urllib.request.urlopen")
def test_validate_refresh_match_size_check(mock_urlopen):
    mock_resp = MagicMock()
    mock_resp.status = 200
    mock_resp.headers = {"Content-Length": "5000", "Accept-Ranges": "bytes"}
    mock_resp.geturl.return_value = "https://cdn.example.com/video.mp4"
    mock_resp.__enter__.return_value = mock_resp
    mock_urlopen.return_value = mock_resp

    # Matching size
    ok, msg = validate_refresh_match("https://cdn.example.com/video.mp4", expected_size=5000)
    assert ok is True

    # Mismatched size
    ok, msg = validate_refresh_match("https://cdn.example.com/video.mp4", expected_size=9999)
    assert ok is False
    assert "mismatch" in msg.lower()
