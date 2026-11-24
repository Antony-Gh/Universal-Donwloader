"""SponsorBlock integration with privacy-preserving hash-prefix queries and category mapping."""

from __future__ import annotations

import hashlib
import json
import logging
import urllib.parse
import urllib.request
from typing import Any, Dict, List, Optional

LOGGER = logging.getLogger("universal_downloader")

DEFAULT_API_URL = "https://sponsor.ajay.app"

SPONSORBLOCK_CATEGORIES: Dict[str, str] = {
    "sponsor": "Sponsor Segment",
    "intro": "Intermission / Intro Animation",
    "outro": "Endcards / Credits",
    "selfpromo": "Unpaid / Self Promotion",
    "preview": "Preview / Recap",
    "filler": "Filler Tangent",
    "interaction": "Interaction Reminder (Subscribe/Like)",
    "music_offtopic": "Non-Music Section",
    "hook": "Hook / Greetings",
}

DEFAULT_SKIP_CATEGORIES = ["sponsor", "intro", "outro", "selfpromo", "interaction"]


def get_hash_prefix(video_id: str) -> str:
    """Return the first 4 hex characters of SHA-256 hash of the video ID for k-anonymity."""
    return hashlib.sha256(video_id.encode("utf-8")).hexdigest()[:4]


def parse_segments_response(data: Any, target_video_id: str) -> List[Dict[str, Any]]:
    """Parse segments from either direct list or hash-prefix array."""
    out: List[Dict[str, Any]] = []
    if not isinstance(data, list):
        return out

    for item in data:
        if isinstance(item, dict):
            # Prefix endpoint structure: [{"videoID": "...", "segments": [...]}]
            if "segments" in item and isinstance(item["segments"], list):
                if item.get("videoID") != target_video_id:
                    continue
                for seg in item["segments"]:
                    parsed = _parse_segment_dict(seg)
                    if parsed:
                        out.append(parsed)
            else:
                # Direct endpoint structure
                parsed = _parse_segment_dict(item)
                if parsed:
                    out.append(parsed)

    return sorted(out, key=lambda s: s["start"])


def _parse_segment_dict(seg: Dict[str, Any]) -> Optional[Dict[str, Any]]:
    """Extract standard segment tuple from segment dict."""
    bounds = seg.get("segment")
    if not isinstance(bounds, list) or len(bounds) < 2:
        return None
    try:
        start = float(bounds[0])
        end = float(bounds[1])
        if end <= start or start < 0:
            return None
        cat = seg.get("category", "sponsor")
        action = seg.get("actionType", "skip")
        return {
            "start": start,
            "end": end,
            "category": cat,
            "category_name": SPONSORBLOCK_CATEGORIES.get(cat, cat.title()),
            "action_type": action,
            "duration": round(end - start, 2),
        }
    except (ValueError, TypeError):
        return None


def fetch_sponsorblock_segments(
    video_id: str,
    categories: Optional[List[str]] = None,
    api_url: str = DEFAULT_API_URL,
    timeout: float = 4.0,
) -> List[Dict[str, Any]]:
    """Fetch video skip segments from SponsorBlock using privacy-preserving hash prefix."""
    if not video_id:
        return []

    cats = categories or DEFAULT_SKIP_CATEGORIES
    prefix = get_hash_prefix(video_id)
    encoded_cats = urllib.parse.quote(json.dumps(cats))
    encoded_actions = urllib.parse.quote(json.dumps(["skip", "mute"]))
    url = f"{api_url.rstrip('/')}/api/skipSegments/{prefix}?categories={encoded_cats}&actionTypes={encoded_actions}"

    req = urllib.request.Request(
        url,
        headers={
            "User-Agent": "UniversalDownloader/2.0 (https://github.com/Antony-Gh/Universal-Donwloader)",
            "Accept": "application/json",
        },
    )

    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            if resp.status == 200:
                raw = resp.read().decode("utf-8")
                data = json.loads(raw)
                return parse_segments_response(data, video_id)
    except urllib.error.HTTPError as http_err:
        if http_err.code == 404:
            # 404 from SponsorBlock means no segments submitted for this video
            return []
        LOGGER.debug("SponsorBlock HTTP %d: %s", http_err.code, http_err.reason)
    except Exception as exc:
        LOGGER.debug("Failed to query SponsorBlock for '%s': %s", video_id, exc)

    return []
