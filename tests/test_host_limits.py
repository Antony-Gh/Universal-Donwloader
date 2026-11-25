import time
import pytest
from universal_downloader.host_limits import HostLimits


def test_host_limits_normalization():
    hl = HostLimits()
    assert hl.normalize_host("https://example.com/video/123") == "example.com"
    assert hl.normalize_host("http://cdn.example.com:8080/file.zip") == "cdn.example.com:8080"
    assert hl.normalize_host("example.com") == "example.com"


def test_host_limits_throttle_and_expiry():
    hl = HostLimits(default_ttl=0.1)  # 100ms TTL

    assert hl.is_throttled("https://example.com/test") is False
    assert hl.get_limit("https://example.com/test") is None

    hl.record_rate_limit("https://example.com/test", safe_concurrency=2)
    assert hl.is_throttled("https://example.com/test") is True
    assert hl.get_limit("https://example.com/test") == 2

    # Different host is not affected
    assert hl.is_throttled("https://other.com/test") is False

    # Wait for expiry
    time.sleep(0.15)
    assert hl.is_throttled("https://example.com/test") is False
    assert hl.get_limit("https://example.com/test") is None


def test_host_limits_clear():
    hl = HostLimits()
    hl.record_rate_limit("https://host1.com", safe_concurrency=1)
    hl.record_rate_limit("https://host2.com", safe_concurrency=1)

    hl.clear("https://host1.com")
    assert hl.is_throttled("https://host1.com") is False
    assert hl.is_throttled("https://host2.com") is True

    hl.clear()
    assert hl.is_throttled("https://host2.com") is False
