"""Tests for batch URL pattern expansion."""

import pytest
from universal_downloader.batch import expand_url_pattern


def test_expand_numeric_pattern():
    pattern = "https://example.com/item_[01-04].mp4"
    expanded = expand_url_pattern(pattern)
    assert expanded == [
        "https://example.com/item_01.mp4",
        "https://example.com/item_02.mp4",
        "https://example.com/item_03.mp4",
        "https://example.com/item_04.mp4",
    ]


def test_expand_alphabetic_pattern():
    pattern = "https://example.com/doc_[a-c].pdf"
    expanded = expand_url_pattern(pattern)
    assert expanded == [
        "https://example.com/doc_a.pdf",
        "https://example.com/doc_b.pdf",
        "https://example.com/doc_c.pdf",
    ]


def test_expand_multiple_patterns():
    pattern = "https://example.com/s[1-2]e[01-02].mkv"
    expanded = expand_url_pattern(pattern)
    assert expanded == [
        "https://example.com/s1e01.mkv",
        "https://example.com/s1e02.mkv",
        "https://example.com/s2e01.mkv",
        "https://example.com/s2e02.mkv",
    ]


def test_expand_plain_url():
    pattern = "https://example.com/video.mp4"
    assert expand_url_pattern(pattern) == [pattern]
