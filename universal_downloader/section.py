"""Video section and time range clipping utilities."""

from __future__ import annotations

import re
from dataclasses import dataclass
from typing import Optional


def parse_time(time_str: str) -> float:
    """Parse a time string into seconds.

    Supports:
      - '83' or '83.5' (seconds)
      - '1:23' (minutes:seconds)
      - '01:02:03' (hours:minutes:seconds)
    """
    s = time_str.strip().lstrip("*")
    if not s:
        raise ValueError("Empty time string")

    parts = s.split(":")
    if len(parts) > 3:
        raise ValueError(f"Invalid time format: '{time_str}'")

    try:
        if len(parts) == 3:
            return float(parts[0]) * 3600.0 + float(parts[1]) * 60.0 + float(parts[2])
        if len(parts) == 2:
            return float(parts[0]) * 60.0 + float(parts[1])
        return float(parts[0])
    except ValueError as exc:
        raise ValueError(f"Could not parse time value '{time_str}': {exc}") from exc


def compact_time(secs: float) -> str:
    """Format seconds into compact display like 5s, 1m23s, 1h02m03s."""
    t = int(round(max(0.0, secs)))
    h = t // 3600
    m = (t % 3600) // 60
    s = t % 60
    if h == 0 and m == 0:
        return f"{s}s"
    if h == 0:
        return f"{m}m{s:02d}s"
    return f"{h}h{m:02d}m{s:02d}s"


@dataclass
class VideoSection:
    start: float
    end: Optional[float] = None

    @classmethod
    def parse(cls, spec: str) -> VideoSection:
        """Parse section specification like '1:23-2:45', '83-165', '00:10:00-', or '*1:00-2:00'."""
        cleaned = spec.strip().lstrip("*")
        if "-" in cleaned:
            start_str, end_str = cleaned.split("-", 1)
            start_sec = parse_time(start_str) if start_str.strip() else 0.0
            end_sec = parse_time(end_str) if end_str.strip() else None
            return cls(start=start_sec, end=end_sec)
        return cls(start=parse_time(cleaned), end=None)

    def file_suffix(self) -> str:
        """Generate Windows-safe file suffix like ' (1m23s–2m45s)' or ' (from 1m23s)'."""
        start_txt = compact_time(self.start)
        if self.end is not None:
            end_txt = compact_time(self.end)
            return f" ({start_txt}–{end_txt})"
        return f" (from {start_txt})"

    def ytdlp_arg(self) -> str:
        """Format as yt-dlp --download-sections argument, e.g., '*83-165'."""
        start_num = f"{self.start:.3f}".rstrip("0").rstrip(".") or "0"
        if self.end is not None:
            end_num = f"{self.end:.3f}".rstrip("0").rstrip(".")
            return f"*{start_num}-{end_num}"
        return f"*{start_num}-"
