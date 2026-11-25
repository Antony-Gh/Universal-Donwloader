"""Adaptive host concurrency limits and rate-limit backoff registry."""

from __future__ import annotations

import threading
import time
from typing import Optional
from urllib.parse import urlparse


class HostLimits:
    """Thread-safe per-host connection and rate-limit throttle registry."""

    def __init__(self, default_ttl: float = 300.0) -> None:
        self.default_ttl = default_ttl
        self._lock = threading.Lock()
        # host -> (limit, expires_at)
        self._limits: dict[str, tuple[int, float]] = {}

    @staticmethod
    def normalize_host(url_or_host: str) -> str:
        s = url_or_host.strip().lower()
        if "://" in s:
            parsed = urlparse(s)
            return parsed.netloc or parsed.hostname or s
        return s.split("/")[0]

    def record_rate_limit(
        self,
        url_or_host: str,
        safe_concurrency: int = 1,
        ttl_seconds: Optional[float] = None,
    ) -> None:
        host = self.normalize_host(url_or_host)
        ttl = ttl_seconds if ttl_seconds is not None else self.default_ttl
        expires_at = time.time() + ttl
        with self._lock:
            self._limits[host] = (max(1, safe_concurrency), expires_at)

    def get_limit(self, url_or_host: str) -> Optional[int]:
        host = self.normalize_host(url_or_host)
        now = time.time()
        with self._lock:
            entry = self._limits.get(host)
            if not entry:
                return None
            limit, expires_at = entry
            if now >= expires_at:
                del self._limits[host]
                return None
            return limit

    def is_throttled(self, url_or_host: str) -> bool:
        return self.get_limit(url_or_host) is not None

    def clear(self, url_or_host: Optional[str] = None) -> None:
        with self._lock:
            if url_or_host:
                self._limits.pop(self.normalize_host(url_or_host), None)
            else:
                self._limits.clear()


HOST_LIMITS = HostLimits()
