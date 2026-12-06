"""Tests for format parsing, sorting, and selector string mapping."""

import pytest

from universal_downloader.exceptions import ConfigurationError
from universal_downloader.formats import (
    parse_format,
    quality_to_selector,
    unique_video_heights,
)


def test_quality_to_selector():
    assert quality_to_selector("best", audio_only=False) == "bestvideo*+bestaudio/best"
    assert quality_to_selector("max", audio_only=False) == "bestvideo*+bestaudio/best"
    assert quality_to_selector("audio", audio_only=False) == "bestaudio/best"
    assert quality_to_selector("1080p", audio_only=False) == (
        "bestvideo*[height<=1080]+bestaudio/best[height<=1080]/best"
    )
    assert quality_to_selector("720p", audio_only=False) == (
        "bestvideo*[height<=720]+bestaudio/best[height<=720]/best"
    )
    assert quality_to_selector("best", audio_only=True) == "bestaudio/best"

    # Explicit yt-dlp selector
    assert quality_to_selector("bv[ext=mp4]+ba[ext=m4a]", audio_only=False) == "bv[ext=mp4]+ba[ext=m4a]"

    with pytest.raises(ConfigurationError):
        quality_to_selector("invalid quality string!@#", audio_only=False)


def test_parse_format_and_heights():
    raw_info = {
        "formats": [
            {
                "format_id": "18",
                "ext": "mp4",
                "height": 360,
                "width": 640,
                "fps": 30,
                "filesize": 10485760,
                "vcodec": "avc1",
                "acodec": "mp4a",
                "format_note": "medium",
            },
            {
                "format_id": "137",
                "ext": "mp4",
                "height": 1080,
                "width": 1920,
                "fps": 60,
                "filesize": 52428800,
                "vcodec": "avc1",
                "acodec": "none",
                "format_note": "1080p60",
            },
            {
                "format_id": "140",
                "ext": "m4a",
                "height": None,
                "width": None,
                "fps": None,
                "filesize": 5242880,
                "vcodec": "none",
                "acodec": "mp4a",
                "format_note": "audio",
            },
        ]
    }

    formats = parse_format(raw_info)
    assert len(formats) == 3

    assert formats[0].has_video is True
    assert formats[0].has_audio is True

    assert formats[1].has_video is True
    assert formats[1].has_audio is False

    assert formats[2].has_video is False
    assert formats[2].has_audio is True

    heights = unique_video_heights(formats)
    assert heights == [1080, 360]


def test_estimate_best_video_filesize_prefers_video_plus_audio_never_audio_only():
    from universal_downloader.cli import _estimate_best_video_filesize

    # Highest resolution 1080p (50MB, filesize_approx) + audio 140 (5MB), even if top-level filesize is wrong/small
    info = {
        "duration": 120,
        "filesize": 5_242_880,  # e.g. wrong/audio-only top-level hint
        "formats": [
            {"format_id": "140", "ext": "m4a", "vcodec": "none", "acodec": "mp4a", "filesize": 5_242_880, "abr": 128},
            {"format_id": "251", "ext": "webm", "vcodec": "none", "acodec": "opus", "filesize": 8_388_608, "abr": 160},
            {"format_id": "137", "ext": "mp4", "height": 1080, "fps": 60, "vcodec": "avc1", "acodec": "none", "filesize_approx": 52_428_800},
            {"format_id": "18", "ext": "mp4", "height": 360, "fps": 30, "vcodec": "avc1", "acodec": "mp4a", "filesize": 10_485_760},
        ],
    }
    assert _estimate_best_video_filesize(info) == 52_428_800 + 8_388_608

    # Video formats exist but highest video lacks size/tbr -> must return None, never fall back to audio-only size
    hls_info = {
        "duration": 120,
        "filesize": 8_388_608,
        "formats": [
            {"format_id": "251", "ext": "webm", "vcodec": "none", "acodec": "opus", "filesize": 8_388_608},
            {"format_id": "137", "ext": "m3u8", "height": 1080, "vcodec": "avc1", "acodec": "none"},
        ],
    }
    assert _estimate_best_video_filesize(hls_info) is None

    # Audio-only item -> returns highest audio stream size
    audio_info = {
        "duration": 120,
        "formats": [
            {"format_id": "140", "ext": "m4a", "vcodec": "none", "acodec": "mp4a", "filesize": 4_000_000, "abr": 128},
            {"format_id": "251", "ext": "webm", "vcodec": "none", "acodec": "opus", "filesize": 8_000_000, "abr": 160},
        ],
    }
    assert _estimate_best_video_filesize(audio_info) == 8_000_000
