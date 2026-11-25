import pytest
from universal_downloader.utils.fs import (
    sanitize_filename,
    sanitize_filename_unicode,
)


def test_sanitize_filename_unicode():
    raw = 'Episode 1: Who Are You? [1080p] *Official* <Clip> | "Best Scene"'
    res = sanitize_filename_unicode(raw)

    # All illegal characters are replaced with visually identical full-width Unicode characters
    assert "：" in res
    assert "？" in res
    assert "＊" in res
    assert "＜" in res
    assert "＞" in res
    assert "｜" in res
    assert "＂" in res

    # No forbidden Windows ASCII characters
    for forbidden in [':', '?', '*', '<', '>', '|', '"', '/', '\\']:
        assert forbidden not in res


def test_sanitize_filename_unicode_reserved_names():
    assert sanitize_filename_unicode("CON") == "_CON"
    assert sanitize_filename_unicode("aux.mp4") == "_aux.mp4"
    assert sanitize_filename_unicode("com1.txt") == "_com1.txt"


def test_sanitize_filename_unicode_fallback():
    assert sanitize_filename_unicode("") == "download"
    assert sanitize_filename_unicode("   ") == "download"


def test_sanitize_filename_backward_compatibility():
    # Default is ASCII replacement (_)
    assert sanitize_filename("hello:world") == "hello_world"
    # With unicode_replace=True
    assert sanitize_filename("hello:world", unicode_replace=True) == "hello：world"
