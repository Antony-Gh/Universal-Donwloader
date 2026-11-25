"""Tests for BitTorrent and magnet link ingestion via aria2."""

from pathlib import Path

from universal_downloader.models import ContentType, Platform
from universal_downloader.torrent import (
    build_aria2_torrent_cmd,
    is_torrent_target,
    parse_magnet_info,
)
from universal_downloader.utils.net import detect_target


def test_is_torrent_target():
    assert is_torrent_target("magnet:?xt=urn:btih:d540fc48eb12f2833163eed6421d449dd7f58d77&dn=Ubuntu") is True
    assert is_torrent_target("https://releases.ubuntu.com/24.04/ubuntu-24.04-desktop-amd64.iso.torrent") is True
    assert is_torrent_target("https://example.com/video.mp4") is False
    assert is_torrent_target("https://www.youtube.com/watch?v=dQw4w9WgXcQ") is False


def test_parse_magnet_info():
    magnet = "magnet:?xt=urn:btih:abcdef1234567890&dn=ArchLinux_2026.01.iso&tr=http://tracker.example.com/announce"
    info = parse_magnet_info(magnet)
    assert info["title"] == "ArchLinux_2026.01.iso"
    assert "http://tracker.example.com/announce" in info["trackers"]

    # Without dn parameter
    magnet_no_dn = "magnet:?xt=urn:btih:112233445566778899aabbccddeeff0011223344"
    info_no_dn = parse_magnet_info(magnet_no_dn)
    assert "1122334455" in info_no_dn["title"]


def test_build_aria2_torrent_cmd():
    cmd = build_aria2_torrent_cmd(
        target="magnet:?xt=urn:btih:test",
        output_dir=Path("/downloads"),
        seed_time=0,
        limit_rate="5M",
    )
    cmd_str = " ".join(cmd)
    assert "--seed-time=0" in cmd_str
    assert "--follow-torrent=mem" in cmd_str
    assert "--max-download-limit=5M" in cmd_str


def test_detect_target_torrent():
    magnet = "magnet:?xt=urn:btih:d540fc48eb12f2833163eed6421d449dd7f58d77&dn=TestTorrent"
    target = detect_target(magnet)
    assert target.platform == Platform.TORRENT
    assert target.content_type == ContentType.TORRENT
    assert target.normalized_url == magnet
