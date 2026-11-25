"""URL Refresher and Expired Address Swapper module.

Allows probing and swapping expired download URLs for active or interrupted
downloads without losing already downloaded chunks.
"""

from __future__ import annotations

import logging
from typing import Any, Dict, Optional, Tuple
import urllib.parse
import urllib.request

LOGGER = logging.getLogger("universal_downloader.url_refresher")


def probe_download_url(
    url: str,
    timeout: float = 8.0,
    headers: Optional[Dict[str, str]] = None,
) -> Dict[str, Any]:
    """Probe a candidate download URL via HTTP HEAD / Range request to inspect headers."""
    req_headers = {
        "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36",
        "Accept": "*/*",
    }
    if headers:
        req_headers.update(headers)

    req = urllib.request.Request(url, headers=req_headers)
    req.get_method = lambda: "HEAD"  # type: ignore

    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            status = getattr(resp, "status", 200)
            headers_dict = dict(resp.headers)
            content_length = resp.headers.get("Content-Length")
            accept_ranges = resp.headers.get("Accept-Ranges", "")
            content_type = resp.headers.get("Content-Type", "")
            cl_int = int(content_length) if content_length and content_length.isdigit() else None
            return {
                "ok": True,
                "status": status,
                "content_length": cl_int,
                "accepts_ranges": "bytes" in accept_ranges.lower(),
                "content_type": content_type,
                "headers": headers_dict,
                "url": resp.geturl() or url,
            }
    except Exception as exc:
        # Fallback to GET with Range: bytes=0-0 in case server forbids HEAD
        try:
            req_headers["Range"] = "bytes=0-0"
            req_get = urllib.request.Request(url, headers=req_headers)
            with urllib.request.urlopen(req_get, timeout=timeout) as resp:
                status = getattr(resp, "status", 206)
                content_range = resp.headers.get("Content-Range", "")
                cl_int = None
                if content_range and "/" in content_range:
                    total_str = content_range.split("/")[-1].strip()
                    if total_str.isdigit():
                        cl_int = int(total_str)
                return {
                    "ok": True,
                    "status": status,
                    "content_length": cl_int,
                    "accepts_ranges": True,
                    "content_type": resp.headers.get("Content-Type", ""),
                    "headers": dict(resp.headers),
                    "url": resp.geturl() or url,
                }
        except Exception as get_exc:
            LOGGER.debug("Failed to probe URL %s: %s (HEAD exc: %s)", url, get_exc, exc)
            return {
                "ok": False,
                "error": str(get_exc),
                "status": getattr(get_exc, "code", 0),
            }


def validate_refresh_match(
    new_url: str,
    expected_size: Optional[int] = None,
    timeout: float = 8.0,
) -> Tuple[bool, str]:
    """Validate that new URL is accessible and matches the expected size."""
    if not new_url or not new_url.strip():
        return False, "New URL cannot be empty."

    parsed = urllib.parse.urlparse(new_url.strip())
    if not parsed.scheme or not parsed.netloc:
        return False, f"Invalid URL scheme or format: {new_url}"

    probe = probe_download_url(new_url.strip(), timeout=timeout)
    if not probe.get("ok"):
        return False, f"Server returned error or could not be reached: {probe.get('error', 'unknown error')}"

    new_size = probe.get("content_length")
    if expected_size is not None and expected_size > 0 and new_size is not None and new_size > 0:
        if new_size != expected_size:
            return (
                False,
                f"File size mismatch: original was {expected_size} bytes, new URL reports {new_size} bytes.",
            )

    return True, "URL validated successfully."
