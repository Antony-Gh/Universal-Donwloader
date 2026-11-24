"""Tests for SponsorBlock integration and hash-prefix privacy."""

from universal_downloader.sponsorblock import (
    get_hash_prefix,
    parse_segments_response,
    SPONSORBLOCK_CATEGORIES,
)


def test_sponsorblock_hash_prefix():
    # sha256("dQw4w9WgXcQ") = 612711671fc6ca94c9f1388d7f2b963bfbf44d8b6da2b7a3a83aebe9f52f4c39
    prefix = get_hash_prefix("dQw4w9WgXcQ")
    assert len(prefix) == 4
    assert prefix == "5f6b"


def test_sponsorblock_parse_segments():
    sample_prefix_data = [
        {
            "videoID": "otherVideoId",
            "segments": [
                {"category": "sponsor", "segment": [10.0, 30.0], "actionType": "skip"}
            ],
        },
        {
            "videoID": "targetVideo123",
            "segments": [
                {"category": "intro", "segment": [0.0, 15.5], "actionType": "skip"},
                {"category": "sponsor", "segment": [120.0, 160.0], "actionType": "skip"},
                {"category": "invalid", "segment": [50.0, 20.0], "actionType": "skip"},  # invalid end <= start
            ],
        },
    ]

    segments = parse_segments_response(sample_prefix_data, "targetVideo123")
    assert len(segments) == 2
    assert segments[0]["category"] == "intro"
    assert segments[0]["start"] == 0.0
    assert segments[0]["end"] == 15.5
    assert segments[0]["duration"] == 15.5

    assert segments[1]["category"] == "sponsor"
    assert segments[1]["start"] == 120.0
    assert segments[1]["end"] == 160.0
    assert segments[1]["duration"] == 40.0
