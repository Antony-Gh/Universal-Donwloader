"""Direct local media converter and audio extractor powered by FFmpeg.

Allows converting local video/audio files (e.g. extracting MP3 from MP4/MKV or
remuxing MKV/AVI into MP4) using the bundled or system FFmpeg binary without
requiring external tools or yt-dlp.
"""

from __future__ import annotations

import json
import logging
import re
import subprocess
import zipfile
from pathlib import Path
from typing import Optional

from universal_downloader.exceptions import DependencyError, DownloadError
from universal_downloader.ffmpeg_manager import ensure_ffmpeg, find_ffmpeg
from universal_downloader.utils.fs import unique_path

LOGGER = logging.getLogger("universal_downloader")

AUDIO_FORMATS = {"mp3", "m4a", "flac", "opus", "wav", "aac"}
VIDEO_FORMATS = {"mp4", "mkv", "mov", "webm"}
SUPPORTED_FORMATS = AUDIO_FORMATS | VIDEO_FORMATS


_GPU_ENCODERS_CACHE: Optional[dict[str, str]] = None


def detect_gpu_video_encoders(ffmpeg_bin: Optional[Path] = None) -> dict[str, str]:
    """Probe FFmpeg for available GPU/hardware-accelerated video encoders.

    Returns mapping such as {'h264': 'h264_nvenc', 'hevc': 'hevc_nvenc'}.
    Supports NVENC (NVIDIA), QSV (Intel), AMF (AMD), and VideoToolbox (Apple).
    """
    global _GPU_ENCODERS_CACHE
    if _GPU_ENCODERS_CACHE is not None:
        return _GPU_ENCODERS_CACHE

    bin_path = ffmpeg_bin or find_ffmpeg() or ensure_ffmpeg(auto_download=False)
    if not bin_path:
        return {}

    detected: dict[str, str] = {}
    try:
        proc = subprocess.run(
            [str(bin_path), "-hide_banner", "-encoders"],
            capture_output=True,
            text=True,
            check=False,
            timeout=5,
        )
        output = (proc.stdout or "") + (proc.stderr or "")

        for enc in ("h264_nvenc", "h264_qsv", "h264_amf", "h264_videotoolbox"):
            if enc in output:
                detected["h264"] = enc
                break

        for enc in ("hevc_nvenc", "hevc_qsv", "hevc_amf", "hevc_videotoolbox"):
            if enc in output:
                detected["hevc"] = enc
                break
    except Exception as exc:
        LOGGER.debug("GPU encoder detection error: %s", exc)

    _GPU_ENCODERS_CACHE = detected
    return detected


def build_ffmpeg_convert_cmd(
    ffmpeg_bin: Path,
    input_path: Path,
    output_path: Path,
    target_format: str,
    *,
    audio_quality: str = "192k",
    remux_only: bool = False,
    normalize_audio: bool = False,
    gpu_transcode: bool = False,
) -> list[str]:
    """Build a safe argv list for FFmpeg conversion or lossless container remuxing."""
    fmt = (target_format or "").strip().lower().lstrip(".")
    if fmt not in SUPPORTED_FORMATS:
        raise ValueError(
            f"Unsupported target format '{target_format}'. Supported: {', '.join(sorted(SUPPORTED_FORMATS))}."
        )

    cmd: list[str] = [
        str(ffmpeg_bin),
        "-y",
        "-hide_banner",
        "-loglevel",
        "error",
        "-i",
        str(input_path),
        "-map_metadata",
        "0",
    ]

    if fmt in AUDIO_FORMATS:
        cmd.append("-vn")
        if fmt == "mp3":
            cmd.extend(["-c:a", "libmp3lame", "-b:a", audio_quality])
        elif fmt in {"m4a", "aac"}:
            cmd.extend(["-c:a", "aac", "-b:a", audio_quality])
        elif fmt == "flac":
            cmd.extend(["-c:a", "flac"])
        elif fmt == "opus":
            cmd.extend(["-c:a", "libopus", "-b:a", audio_quality])
        elif fmt == "wav":
            cmd.extend(["-c:a", "pcm_s16le"])
        if normalize_audio:
            cmd.extend(["-af", "loudnorm=I=-14:TP=-1.5:LRA=11"])
    else:
        if remux_only:
            cmd.extend(["-c", "copy"])
        elif fmt == "webm":
            cmd.extend(["-c:v", "libvpx-vp9", "-c:a", "libopus", "-b:a", audio_quality])
            if normalize_audio:
                cmd.extend(["-af", "loudnorm=I=-14:TP=-1.5:LRA=11"])
        else:
            gpu_enc = detect_gpu_video_encoders(ffmpeg_bin).get("h264") if gpu_transcode else None
            if gpu_enc == "h264_nvenc":
                cmd.extend(["-c:v", "h264_nvenc", "-preset", "p4", "-cq", "20", "-c:a", "aac", "-b:a", audio_quality])
            elif gpu_enc == "h264_qsv":
                cmd.extend(["-c:v", "h264_qsv", "-global_quality", "20", "-c:a", "aac", "-b:a", audio_quality])
            elif gpu_enc == "h264_amf":
                cmd.extend(["-c:v", "h264_amf", "-rc", "cqp", "-qp_p", "20", "-c:a", "aac", "-b:a", audio_quality])
            elif gpu_enc == "h264_videotoolbox":
                cmd.extend(["-c:v", "h264_videotoolbox", "-q:v", "60", "-c:a", "aac", "-b:a", audio_quality])
            else:
                cmd.extend(["-c:v", "libx264", "-preset", "medium", "-crf", "20", "-c:a", "aac", "-b:a", audio_quality])

            if normalize_audio:
                cmd.extend(["-af", "loudnorm=I=-14:TP=-1.5:LRA=11"])

        if fmt in {"mp4", "mov"}:
            cmd.extend(["-movflags", "+faststart"])

    cmd.append(str(output_path))
    return cmd


def convert_media_file(
    input_path: Path,
    target_format: str,
    *,
    output_dir: Optional[Path] = None,
    audio_quality: str = "192k",
    remux_only: bool = False,
    normalize_audio: bool = False,
    gpu_transcode: bool = False,
    ffmpeg_path: Optional[Path] = None,
) -> Path:
    """Convert or remux a local media file into ``target_format`` using FFmpeg."""
    src = Path(input_path).expanduser()
    if not src.exists() or not src.is_file():
        raise FileNotFoundError(f"Input media file not found: {src}")

    fmt = (target_format or "").strip().lower().lstrip(".")
    if fmt not in SUPPORTED_FORMATS:
        raise ValueError(
            f"Unsupported target format '{target_format}'. Supported: {', '.join(sorted(SUPPORTED_FORMATS))}."
        )

    ffmpeg_bin = ffmpeg_path or find_ffmpeg() or ensure_ffmpeg(auto_download=False)
    if not ffmpeg_bin:
        raise DependencyError(
            "FFmpeg is required for local media conversion but was not found on PATH or in local cache."
        )

    dest_dir = Path(output_dir).expanduser() if output_dir else src.parent
    dest_dir.mkdir(parents=True, exist_ok=True)
    output_path = unique_path(dest_dir / f"{src.stem}.{fmt}")

    cmd = build_ffmpeg_convert_cmd(
        ffmpeg_bin,
        src,
        output_path,
        fmt,
        audio_quality=audio_quality,
        remux_only=remux_only,
        normalize_audio=normalize_audio,
        gpu_transcode=gpu_transcode,
    )
    LOGGER.debug("Running FFmpeg convert command: %s", cmd)

    try:
        proc = subprocess.run(
            cmd,
            capture_output=True,
            text=True,
            check=False,
        )
    except OSError as exc:
        raise DownloadError(f"Failed to launch FFmpeg: {exc}") from exc

    # If hardware-accelerated transcoding failed, retry with software encoder
    if proc.returncode != 0 and gpu_transcode:
        LOGGER.warning("GPU transcoding failed (exit %d), retrying with CPU software encoding", proc.returncode)
        if output_path.exists():
            try:
                output_path.unlink()
            except OSError:
                pass
        fallback_cmd = build_ffmpeg_convert_cmd(
            ffmpeg_bin,
            src,
            output_path,
            fmt,
            audio_quality=audio_quality,
            remux_only=remux_only,
            normalize_audio=normalize_audio,
            gpu_transcode=False,
        )
        try:
            proc = subprocess.run(fallback_cmd, capture_output=True, text=True, check=False)
        except OSError as exc:
            raise DownloadError(f"Failed to launch FFmpeg fallback: {exc}") from exc

    if proc.returncode != 0:
        err_detail = (proc.stderr or proc.stdout or "").strip() or f"FFmpeg exited with code {proc.returncode}"
        if output_path.exists():
            try:
                output_path.unlink()
            except OSError:
                pass
        raise DownloadError(f"Media conversion failed: {err_detail}")

    return output_path.resolve()


def build_ffmpeg_gif_cmd(
    ffmpeg_bin: Path,
    input_path: Path,
    output_path: Path,
    *,
    start_time: Optional[str] = None,
    duration: Optional[str] = None,
    fps: int = 15,
    width: int = 480,
) -> list[str]:
    """Build FFmpeg command for two-pass palette-optimized animated GIF generation."""
    cmd: list[str] = [
        str(ffmpeg_bin),
        "-y",
        "-hide_banner",
        "-loglevel",
        "error",
    ]
    if start_time:
        cmd.extend(["-ss", str(start_time)])
    if duration:
        cmd.extend(["-t", str(duration)])
    cmd.extend(["-i", str(input_path)])

    vf = f"fps={fps},scale={width}:-1:flags=lanczos,split[s0][s1];[s0]palettegen=stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=5"
    cmd.extend(["-filter_complex", vf, str(output_path)])
    return cmd


def video_to_gif(
    input_path: Path,
    output_path: Optional[Path] = None,
    *,
    start_time: Optional[str] = None,
    duration: Optional[str] = None,
    fps: int = 15,
    width: int = 480,
    ffmpeg_path: Optional[Path] = None,
) -> Path:
    """Convert input video into a high-quality animated GIF using FFmpeg."""
    src = Path(input_path).expanduser()
    if not src.exists() or not src.is_file():
        raise FileNotFoundError(f"Input media file not found: {src}")

    ffmpeg_bin = ffmpeg_path or find_ffmpeg() or ensure_ffmpeg(auto_download=False)
    if not ffmpeg_bin:
        raise DependencyError("FFmpeg is required for GIF generation but was not found on PATH or in cache.")

    dest = output_path or unique_path(src.parent / f"{src.stem}.gif")
    dest.parent.mkdir(parents=True, exist_ok=True)

    cmd = build_ffmpeg_gif_cmd(
        ffmpeg_bin,
        src,
        dest,
        start_time=start_time,
        duration=duration,
        fps=fps,
        width=width,
    )
    LOGGER.debug("Running FFmpeg GIF command: %s", cmd)

    try:
        proc = subprocess.run(cmd, capture_output=True, text=True, check=False)
    except OSError as exc:
        raise DownloadError(f"Failed to launch FFmpeg: {exc}") from exc

    if proc.returncode != 0:
        err = (proc.stderr or proc.stdout or "").strip() or f"FFmpeg exited with code {proc.returncode}"
        if dest.exists():
            try:
                dest.unlink()
            except OSError:
                pass
        raise DownloadError(f"GIF generation failed: {err}")

    return dest.resolve()


def build_ffmpeg_frame_cmd(
    ffmpeg_bin: Path,
    input_path: Path,
    output_path: Path,
    *,
    timestamp: str = "00:00:01",
) -> list[str]:
    """Build FFmpeg command to capture a single frame at a specific timestamp."""
    return [
        str(ffmpeg_bin),
        "-y",
        "-hide_banner",
        "-loglevel",
        "error",
        "-ss",
        str(timestamp),
        "-i",
        str(input_path),
        "-vframes",
        "1",
        "-q:v",
        "2",
        str(output_path),
    ]


def extract_frame(
    input_path: Path,
    output_path: Optional[Path] = None,
    *,
    timestamp: str = "00:00:01",
    ffmpeg_path: Optional[Path] = None,
) -> Path:
    """Capture a single frame from video at timestamp and save as an image."""
    src = Path(input_path).expanduser()
    if not src.exists() or not src.is_file():
        raise FileNotFoundError(f"Input media file not found: {src}")

    ffmpeg_bin = ffmpeg_path or find_ffmpeg() or ensure_ffmpeg(auto_download=False)
    if not ffmpeg_bin:
        raise DependencyError("FFmpeg is required for frame extraction but was not found on PATH or in cache.")

    dest = output_path or unique_path(src.parent / f"{src.stem}_frame.png")
    dest.parent.mkdir(parents=True, exist_ok=True)

    cmd = build_ffmpeg_frame_cmd(ffmpeg_bin, src, dest, timestamp=timestamp)
    LOGGER.debug("Running FFmpeg frame capture command: %s", cmd)

    try:
        proc = subprocess.run(cmd, capture_output=True, text=True, check=False)
    except OSError as exc:
        raise DownloadError(f"Failed to launch FFmpeg: {exc}") from exc

    if proc.returncode != 0:
        err = (proc.stderr or proc.stdout or "").strip() or f"FFmpeg exited with code {proc.returncode}"
        if dest.exists():
            try:
                dest.unlink()
            except OSError:
                pass
        raise DownloadError(f"Frame extraction failed: {err}")

    return dest.resolve()


def build_ffmpeg_clip_cmd(
    ffmpeg_bin: Path,
    input_path: Path,
    output_path: Path,
    *,
    start_time: str,
    end_time: Optional[str] = None,
    duration: Optional[str] = None,
    copy_codec: bool = True,
) -> list[str]:
    """Build FFmpeg command to extract a media clip."""
    cmd: list[str] = [
        str(ffmpeg_bin),
        "-y",
        "-hide_banner",
        "-loglevel",
        "error",
        "-ss",
        str(start_time),
    ]
    if end_time:
        cmd.extend(["-to", str(end_time)])
    elif duration:
        cmd.extend(["-t", str(duration)])
    cmd.extend(["-i", str(input_path)])

    if copy_codec:
        cmd.extend(["-c", "copy"])
    else:
        cmd.extend(["-c:v", "libx264", "-c:a", "aac"])

    cmd.append(str(output_path))
    return cmd


def create_clip(
    input_path: Path,
    output_path: Optional[Path] = None,
    *,
    start_time: str,
    end_time: Optional[str] = None,
    duration: Optional[str] = None,
    copy_codec: bool = True,
    ffmpeg_path: Optional[Path] = None,
) -> Path:
    """Extract a time-range clip from a media file."""
    src = Path(input_path).expanduser()
    if not src.exists() or not src.is_file():
        raise FileNotFoundError(f"Input media file not found: {src}")

    ffmpeg_bin = ffmpeg_path or find_ffmpeg() or ensure_ffmpeg(auto_download=False)
    if not ffmpeg_bin:
        raise DependencyError("FFmpeg is required for clip extraction but was not found on PATH or in cache.")

    dest = output_path or unique_path(src.parent / f"{src.stem}_clip{src.suffix}")
    dest.parent.mkdir(parents=True, exist_ok=True)

    cmd = build_ffmpeg_clip_cmd(
        ffmpeg_bin,
        src,
        dest,
        start_time=start_time,
        end_time=end_time,
        duration=duration,
        copy_codec=copy_codec,
    )
    LOGGER.debug("Running FFmpeg clip extraction command: %s", cmd)

    try:
        proc = subprocess.run(cmd, capture_output=True, text=True, check=False)
    except OSError as exc:
        raise DownloadError(f"Failed to launch FFmpeg: {exc}") from exc

    if proc.returncode != 0:
        err = (proc.stderr or proc.stdout or "").strip() or f"FFmpeg exited with code {proc.returncode}"
        if dest.exists():
            try:
                dest.unlink()
            except OSError:
                pass
        raise DownloadError(f"Clip extraction failed: {err}")

    return dest.resolve()


def probe_codecs(file_path: Path, ffprobe_bin: Optional[Path] = None) -> tuple[Optional[str], Optional[str]]:
    """Probe (video_codec, audio_codec) of a media file via ffprobe or ffmpeg."""
    from universal_downloader.ffmpeg_manager import find_ffprobe
    probe = ffprobe_bin or find_ffprobe()
    if probe:
        try:
            cmd = [
                str(probe),
                "-v", "error",
                "-show_entries", "stream=codec_type,codec_name",
                "-of", "json",
                str(file_path),
            ]
            res = subprocess.run(cmd, capture_output=True, text=True, check=False, timeout=10)
            if res.returncode == 0 and res.stdout:
                data = json.loads(res.stdout)
                v_codec = None
                a_codec = None
                for stream in data.get("streams", []):
                    ctype = stream.get("codec_type")
                    cname = stream.get("codec_name")
                    if ctype == "video" and not v_codec:
                        v_codec = cname.lower() if cname else None
                    elif ctype == "audio" and not a_codec:
                        a_codec = cname.lower() if cname else None
                return v_codec, a_codec
        except Exception as e:
            LOGGER.debug("ffprobe codec probe failed: %s", e)

    # Fallback to file extension heuristic
    ext = file_path.suffix.lower().lstrip(".")
    if ext in {"mp4", "m4v"}:
        return "h264", "aac"
    if ext == "mp3":
        return None, "mp3"
    if ext in {"m4a", "aac"}:
        return None, "aac"
    if ext == "flac":
        return None, "flac"
    return None, None


def can_stream_copy(
    input_path: Path,
    target_format: str,
    video_codec: Optional[str] = None,
    audio_codec: Optional[str] = None,
) -> bool:
    """Return True if source codecs are compatible with target container without re-encoding."""
    fmt = (target_format or "").strip().lower().lstrip(".")
    v_enc = video_codec
    a_enc = audio_codec
    if v_enc is None and a_enc is None:
        v_enc, a_enc = probe_codecs(input_path)

    # Audio extraction stream copy
    if fmt in AUDIO_FORMATS:
        if fmt == "aac" and a_enc == "aac":
            return True
        if fmt == "mp3" and a_enc == "mp3":
            return True
        if fmt == "flac" and a_enc == "flac":
            return True
        if fmt == "opus" and a_enc == "opus":
            return True
        return False

    # Video container remuxing stream copy
    if fmt in {"mp4", "mov"}:
        v_ok = v_enc in {"h264", "hevc", "av1", "mpeg4"}
        a_ok = a_enc in {"aac", "mp3", "ac3", "eac3", None}
        return v_ok and a_ok

    if fmt == "mkv":
        # Matroska accepts virtually all common video and audio codecs
        return True

    if fmt == "webm":
        v_ok = v_enc in {"vp8", "vp9", "av1"}
        a_ok = a_enc in {"opus", "vorbis", None}
        return v_ok and a_ok

    return False


def pack_to_zip(sources: list[Path] | Path, zip_output_path: Path) -> Path:
    """Pack a directory or a list of files into a compressed ZIP archive."""
    dest = Path(zip_output_path).resolve()
    dest.parent.mkdir(parents=True, exist_ok=True)

    items: list[Path] = [sources] if isinstance(sources, Path) else sources
    with zipfile.ZipFile(dest, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for item in items:
            p = Path(item).resolve()
            if not p.exists():
                continue
            if p.is_dir():
                for root, _, files in p.walk() if hasattr(p, "walk") else [(r, d, f) for r, d, f in __import__("os").walk(p)]:
                    for f in files:
                        file_path = Path(root) / f
                        arcname = file_path.relative_to(p.parent)
                        zf.write(file_path, arcname)
            else:
                zf.write(p, p.name)

    return dest

