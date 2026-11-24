"""Media shrink and target-size fitting utilities (e.g. Discord 25MB, WhatsApp 16MB)."""

from __future__ import annotations

import json
import logging
from dataclasses import dataclass
from enum import Enum
from pathlib import Path
import re
import subprocess
from typing import Optional

from universal_downloader.exceptions import DependencyError, DownloadError
from universal_downloader.ffmpeg_manager import ensure_ffmpeg, find_ffmpeg, find_ffprobe

LOGGER = logging.getLogger("universal_downloader")

SAFETY = 0.95
MIN_VIDEO_KBPS = 150.0
MIN_AUDIO_KBPS = 32.0
MAX_AUDIO_KBPS = 192.0

SHRINK_PRESETS: dict[str, int] = {
    "discord_10mb": 10 * 1024 * 1024,
    "discord_25mb": 25 * 1024 * 1024,
    "whatsapp_16mb": 16 * 1024 * 1024,
    "email_20mb": 20 * 1024 * 1024,
    "discord": 25 * 1024 * 1024,
    "whatsapp": 16 * 1024 * 1024,
    "email": 20 * 1024 * 1024,
}


class ShrinkVerdict(str, Enum):
    OK = "ok"
    ALREADY_SMALL = "already_small"
    TOO_LONG = "too_long"
    UNKNOWN = "unknown"


class ShrinkGrade(str, Enum):
    GOOD = "good"
    OK = "ok"
    LOW = "low"


@dataclass
class ShrinkPlan:
    verdict: ShrinkVerdict
    grade: Optional[ShrinkGrade]
    target_bytes: int
    current_bytes: int
    duration_secs: float
    video_kbps: Optional[int] = None
    audio_kbps: Optional[int] = None
    max_height: Optional[int] = None
    max_fps: Optional[int] = None
    estimated_size_bytes: Optional[int] = None


def parse_target_size(target_spec: str | int) -> int:
    """Parse size specification like '25M', '10MB', '16M', or preset names like 'discord'."""
    if isinstance(target_spec, int):
        return target_spec

    s = target_spec.strip().lower()
    if s in SHRINK_PRESETS:
        return SHRINK_PRESETS[s]

    m = re.match(r"^(\d+(?:\.\d+)?)\s*([kmgt]?b?)$", s)
    if not m:
        raise ValueError(f"Unrecognized target size: '{target_spec}'")

    val = float(m.group(1))
    unit = m.group(2)
    multiplier = 1024 * 1024
    if unit.startswith("k"):
        multiplier = 1024
    elif unit.startswith("g"):
        multiplier = 1024 * 1024 * 1024
    elif unit.startswith("t"):
        multiplier = 1024 * 1024 * 1024 * 1024
    elif unit == "b":
        multiplier = 1

    return int(val * multiplier)


def probe_duration(file_path: Path, ffprobe_bin: Optional[Path] = None) -> float:
    """Probe duration in seconds using ffprobe or ffmpeg."""
    probe = ffprobe_bin or find_ffprobe()
    if probe:
        try:
            cmd = [
                str(probe),
                "-v", "error",
                "-show_entries", "format=duration",
                "-of", "json",
                str(file_path),
            ]
            res = subprocess.run(cmd, capture_output=True, text=True, check=False, timeout=10)
            if res.returncode == 0 and res.stdout:
                data = json.loads(res.stdout)
                d_str = data.get("format", {}).get("duration")
                if d_str:
                    return float(d_str)
        except Exception as e:
            LOGGER.debug("ffprobe duration probe failed: %s", e)

    # Fallback to ffmpeg -i parsing
    ffmpeg = find_ffmpeg()
    if ffmpeg:
        try:
            cmd = [str(ffmpeg), "-i", str(file_path)]
            res = subprocess.run(cmd, capture_output=True, text=True, check=False, timeout=10)
            output = (res.stderr or "") + (res.stdout or "")
            m = re.search(r"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)", output)
            if m:
                h, mi, s = float(m.group(1)), float(m.group(2)), float(m.group(3))
                return h * 3600.0 + mi * 60.0 + s
        except Exception as e:
            LOGGER.debug("ffmpeg duration parse failed: %s", e)

    return 0.0


def plan_shrink(
    file_path: Path,
    target_spec: str | int,
    duration_secs: Optional[float] = None,
    ffprobe_bin: Optional[Path] = None,
) -> ShrinkPlan:
    """Calculate the compression bitrate budget and feasibility plan for a file."""
    path = Path(file_path)
    if not path.exists() or not path.is_file():
        raise FileNotFoundError(f"File not found: {path}")

    current_size = path.stat().st_size
    target_bytes = parse_target_size(target_spec)

    if current_size <= target_bytes:
        return ShrinkPlan(
            verdict=ShrinkVerdict.ALREADY_SMALL,
            grade=ShrinkGrade.GOOD,
            target_bytes=target_bytes,
            current_bytes=current_size,
            duration_secs=duration_secs or 0.0,
            estimated_size_bytes=current_size,
        )

    duration = duration_secs or probe_duration(path, ffprobe_bin=ffprobe_bin)
    if duration <= 0.0:
        return ShrinkPlan(
            verdict=ShrinkVerdict.UNKNOWN,
            grade=None,
            target_bytes=target_bytes,
            current_bytes=current_size,
            duration_secs=0.0,
        )

    available_bits = target_bytes * 8.0 * SAFETY
    total_kbps = (available_bits / duration) / 1000.0

    audio_kbps = min(MAX_AUDIO_KBPS, max(MIN_AUDIO_KBPS, total_kbps * 0.15))
    video_kbps = total_kbps - audio_kbps

    if video_kbps < MIN_VIDEO_KBPS:
        return ShrinkPlan(
            verdict=ShrinkVerdict.TOO_LONG,
            grade=None,
            target_bytes=target_bytes,
            current_bytes=current_size,
            duration_secs=duration,
            video_kbps=int(video_kbps),
            audio_kbps=int(audio_kbps),
        )

    if video_kbps >= 2500.0:
        max_height = 1080
        grade = ShrinkGrade.GOOD
    elif video_kbps >= 1200.0:
        max_height = 720
        grade = ShrinkGrade.GOOD
    elif video_kbps >= 600.0:
        max_height = 480
        grade = ShrinkGrade.OK
    else:
        max_height = 360
        grade = ShrinkGrade.LOW

    max_fps = 30 if video_kbps < 1500.0 else 60
    v_kbps_int = int(video_kbps)
    a_kbps_int = int(audio_kbps)
    estimated_bytes = int(((v_kbps_int + a_kbps_int) * 1000.0 / 8.0) * duration / SAFETY)

    return ShrinkPlan(
        verdict=ShrinkVerdict.OK,
        grade=grade,
        target_bytes=target_bytes,
        current_bytes=current_size,
        duration_secs=duration,
        video_kbps=v_kbps_int,
        audio_kbps=a_kbps_int,
        max_height=max_height,
        max_fps=max_fps,
        estimated_size_bytes=min(estimated_bytes, target_bytes),
    )


def shrink_media(
    file_path: Path,
    target_spec: str | int,
    output_path: Optional[Path] = None,
    ffmpeg_bin: Optional[Path] = None,
) -> Path:
    """Compress and downscale media to fit strictly under target_spec byte size."""
    src = Path(file_path).resolve()
    plan = plan_shrink(src, target_spec)

    if plan.verdict == ShrinkVerdict.ALREADY_SMALL:
        return src

    if plan.verdict == ShrinkVerdict.TOO_LONG:
        raise DownloadError(
            f"File duration ({plan.duration_secs:.1f}s) is too long to fit within {plan.target_bytes // (1024*1024)} MB "
            f"without severe degradation (bitrate would be < {MIN_VIDEO_KBPS} kbps)."
        )

    if plan.verdict != ShrinkVerdict.OK or plan.video_kbps is None or plan.audio_kbps is None:
        raise DownloadError(f"Cannot shrink media: verdict={plan.verdict}")

    bin_path = ffmpeg_bin or find_ffmpeg() or ensure_ffmpeg(auto_download=False)
    if not bin_path:
        raise DependencyError("FFmpeg is required for media shrinking.")

    dest = output_path or src.with_name(f"{src.stem}_shrunk.mp4")

    vf_filters: list[str] = []
    if plan.max_height:
        vf_filters.append(f"scale=-2:'min({plan.max_height},ih)'")
    if plan.max_fps and plan.max_fps < 60:
        vf_filters.append(f"fps={plan.max_fps}")

    cmd = [
        str(bin_path),
        "-y",
        "-hide_banner",
        "-loglevel", "error",
        "-i", str(src),
        "-c:v", "libx264",
        "-b:v", f"{plan.video_kbps}k",
        "-maxrate", f"{int(plan.video_kbps * 1.2)}k",
        "-bufsize", f"{int(plan.video_kbps * 2)}k",
        "-preset", "medium",
        "-c:a", "aac",
        "-b:a", f"{plan.audio_kbps}k",
    ]

    if vf_filters:
        cmd.extend(["-vf", ",".join(vf_filters)])

    cmd.append(str(dest))

    res = subprocess.run(cmd, capture_output=True, text=True, check=False)
    if res.returncode != 0:
        err = (res.stderr or res.stdout or "").strip()
        raise DownloadError(f"FFmpeg shrink failed: {err}")

    return dest
