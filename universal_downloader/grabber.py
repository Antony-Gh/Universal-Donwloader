"""Site Grabber: recursive, bounded web crawler for discovering downloadable assets."""

from __future__ import annotations

import collections
import re
import urllib.parse
import urllib.request
from typing import Any, Dict, List, Optional, Set

HREF_REGEX = re.compile(r'<a\s+(?:[^>]*?\s+)?href=["\']([^"\'#]+)["\']', re.IGNORECASE)
MEDIA_REGEX = re.compile(r'<(?:img|video|audio|source)\s+(?:[^>]*?\s+)?src=["\']([^"\'#]+)["\']', re.IGNORECASE)

COMMON_EXTENSIONS = {
    "pdf", "zip", "rar", "7z", "tar", "gz", "iso", "exe", "msi", "dmg", "apk",
    "mp4", "mkv", "webm", "avi", "mov", "flv", "mp3", "m4a", "flac", "wav", "ogg",
    "jpg", "jpeg", "png", "webp", "gif", "svg"
}


def crawl_site(
    start_url: str,
    max_depth: int = 2,
    extensions: Optional[List[str]] = None,
    include_embedded: bool = True,
    max_pages: int = 30,
    timeout: float = 8.0,
) -> List[Dict[str, Any]]:
    """Crawl a website starting at start_url to discover files matching target extensions."""
    parsed_start = urllib.parse.urlparse(start_url)
    if not parsed_start.scheme or not parsed_start.netloc:
        return []

    target_exts = set(e.lower().lstrip(".") for e in extensions) if extensions else COMMON_EXTENSIONS

    visited_pages: Set[str] = set([start_url])
    seen_files: Set[str] = set()
    found: List[Dict[str, Any]] = []

    queue = collections.deque([(start_url, 0)])

    while queue and len(visited_pages) <= max_pages:
        current_url, depth = queue.popleft()

        try:
            req = urllib.request.Request(current_url, headers={"User-Agent": "UniversalDownloader/2.0 (SiteGrabber)"})
            with urllib.request.urlopen(req, timeout=timeout) as resp:
                content_type = resp.headers.get("Content-Type", "").lower()
                if not any(t in content_type for t in ("html", "xml", "text")):
                    # Direct file encountered
                    _add_file(current_url, current_url, depth)
                    continue

                html = resp.read().decode("utf-8", errors="replace")
        except Exception:
            continue

        # Extract anchor links
        for m in HREF_REGEX.finditer(html):
            raw = m.group(1).strip()
            resolved = urllib.parse.urljoin(current_url, raw)
            parsed_res = urllib.parse.urlparse(resolved)
            if parsed_res.scheme not in ("http", "https"):
                continue

            path_clean = parsed_res.path.rstrip("/")
            ext = path_clean.split(".")[-1].lower() if "." in path_clean else ""

            if ext in target_exts:
                _add_file(resolved, current_url, depth + 1)
            elif depth < max_depth and parsed_res.netloc.lower() == parsed_start.netloc.lower():
                if resolved not in visited_pages:
                    visited_pages.add(resolved)
                    queue.append((resolved, depth + 1))

        # Extract embedded media
        if include_embedded:
            for m in MEDIA_REGEX.finditer(html):
                raw = m.group(1).strip()
                resolved = urllib.parse.urljoin(current_url, raw)
                parsed_res = urllib.parse.urlparse(resolved)
                if parsed_res.scheme in ("http", "https"):
                    _add_file(resolved, current_url, depth + 1)

    def _add_file(file_url: str, source_page: str, d: int) -> None:
        if file_url not in seen_files:
            seen_files.add(file_url)
            parsed_f = urllib.parse.urlparse(file_url)
            name = parsed_f.path.split("/")[-1] or "download"
            found.append(
                {
                    "url": file_url,
                    "filename": name,
                    "source_page": source_page,
                    "depth": d,
                }
            )

    return found
