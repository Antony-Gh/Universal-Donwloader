"""Bilingual & Dual Subtitle Generator and Merger for Universal Media Downloader.

Allows parsing, aligning, and merging two subtitle tracks (e.g. English + Arabic,
or English + Spanish) into a synchronized bilingual dual-subtitle file (.srt).
Useful for language learners, international cinema, and multi-lingual households.
"""

from __future__ import annotations

import logging
import re
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple, Union

LOGGER = logging.getLogger("universal_downloader")

RTL_MARK = "\u200F"

SUBTITLE_COLOR_THEMES: Dict[str, Dict[str, Any]] = {
    "vibrant": {
        "label": "Vibrant Gold & Cyan",
        "primary_hex": "#FFD166",
        "secondary_hex": "#38BDF8",
        "outline_hex": "#0F172A",
        "back_hex": "#99000000",
        "palette": ["#FFD166", "#38BDF8"],
    },
    "neon": {
        "label": "Cyber Neon",
        "primary_hex": "#00F5D4",
        "secondary_hex": "#F72585",
        "outline_hex": "#120428",
        "back_hex": "#AA0B0418",
        "palette": ["#00F5D4", "#F72585"],
    },
    "emerald": {
        "label": "Emerald Mint",
        "primary_hex": "#34D399",
        "secondary_hex": "#A7F3D0",
        "outline_hex": "#022C22",
        "back_hex": "#99022C22",
        "palette": ["#34D399", "#6EE7B7"],
    },
    "royal": {
        "label": "Royal Amber & Violet",
        "primary_hex": "#FBBF24",
        "secondary_hex": "#A78BFA",
        "outline_hex": "#1E1B4B",
        "back_hex": "#990F0E26",
        "palette": ["#FBBF24", "#A78BFA"],
    },
    "sunset": {
        "label": "Coral Sunset",
        "primary_hex": "#FB7185",
        "secondary_hex": "#FDE68A",
        "outline_hex": "#270A12",
        "back_hex": "#991A050B",
        "palette": ["#FB7185", "#FDE68A"],
    },
    "rainbow": {
        "label": "Rainbow Alternating Cues",
        "primary_hex": "#38BDF8",
        "secondary_hex": "#F472B6",
        "outline_hex": "#09090B",
        "back_hex": "#9909090B",
        "palette": ["#38BDF8", "#FBBF24", "#34D399", "#F472B6", "#A78BFA", "#FB7185"],
    },
    "classic": {
        "label": "Classic High Contrast",
        "primary_hex": "#FFFFFF",
        "secondary_hex": "#E2E8F0",
        "outline_hex": "#000000",
        "back_hex": "#AA000000",
        "palette": ["#FFFFFF"],
    },
}


def resolve_color_theme(color_theme: str = "vibrant", custom_hex: Optional[str] = None) -> Dict[str, Any]:
    """Return a normalized subtitle color theme dictionary."""
    key = (color_theme or "vibrant").strip().lower()
    base = dict(SUBTITLE_COLOR_THEMES.get(key, SUBTITLE_COLOR_THEMES["vibrant"]))
    if custom_hex:
        cleaned = custom_hex.strip()
        if re.fullmatch(r"#?[0-9A-Fa-f]{6}", cleaned):
            normalized = cleaned if cleaned.startswith("#") else f"#{cleaned}"
            base["primary_hex"] = normalized.upper()
            base["palette"] = [normalized.upper()]
    return base


def hex_to_ass_bgr(hex_color: str, default_alpha: str = "00") -> str:
    """Convert '#RRGGBB' or '#AARRGGBB' CSS hex color into ASS '&HAABBGGRR' format."""
    cleaned = (hex_color or "#FFFFFF").strip().lstrip("#")
    if len(cleaned) == 8:
        aa, rr, gg, bb = cleaned[0:2], cleaned[2:4], cleaned[4:6], cleaned[6:8]
    elif len(cleaned) == 6:
        aa = default_alpha.upper()
        rr, gg, bb = cleaned[0:2], cleaned[2:4], cleaned[4:6]
    else:
        return f"&H{default_alpha.upper()}FFFFFF"
    return f"&H{aa.upper()}{bb.upper()}{gg.upper()}{rr.upper()}"


def parse_vtt(content: str) -> List[SubtitleCue]:
    """Parse WebVTT (.vtt) content into normalized SubtitleCue entries."""
    cleaned = content.replace("\r\n", "\n").replace("\r", "\n")
    cleaned = re.sub(r"^WEBVTT[^\n]*\n+", "", cleaned.strip())
    # Strip NOTE/STYLE/REGION blocks while retaining cues
    raw_cues = parse_srt(cleaned)
    normalized: List[SubtitleCue] = []
    for idx, cue in enumerate(raw_cues, start=1):
        # Remove inline VTT tags like <c>, <00:00:01.000>, etc.
        clean_text = re.sub(r"<[^>]+>", "", cue.text).strip()
        if not clean_text:
            continue
        normalized.append(
            SubtitleCue(
                index=idx,
                start_ms=cue.start_ms,
                end_ms=cue.end_ms,
                start_str=cue.start_str,
                end_str=cue.end_str,
                text=clean_text,
            )
        )
    return normalized


def load_subtitles(source: Union[List[SubtitleCue], Path, str]) -> List[SubtitleCue]:
    """Load subtitles cleanly from SubtitleCue list, .srt/.vtt file path, or raw string."""
    if isinstance(source, list):
        return list(source)
    if isinstance(source, Path) or (isinstance(source, str) and "\n" not in source and Path(source).is_file()):
        path = Path(source)
        raw = path.read_text(encoding="utf-8-sig", errors="ignore")
        if path.suffix.lower() == ".vtt" or raw.lstrip().startswith("WEBVTT"):
            return parse_vtt(raw)
        return parse_srt(raw)
    raw_str = str(source)
    if raw_str.lstrip().startswith("WEBVTT"):
        return parse_vtt(raw_str)
    return parse_srt(raw_str)


def shift_and_align_cues(
    cues: List[SubtitleCue],
    *,
    offset_ms: int = 0,
    min_duration_ms: int = 700,
) -> List[SubtitleCue]:
    """Shift subtitle timestamps by offset_ms while preventing negative/overlapping cues."""
    if not cues:
        return []

    shifted: List[SubtitleCue] = []
    for cue in cues:
        start = max(0, cue.start_ms + int(offset_ms))
        end = max(start + min_duration_ms, cue.end_ms + int(offset_ms))
        shifted.append(
            SubtitleCue(
                index=len(shifted) + 1,
                start_ms=start,
                end_ms=end,
                start_str=format_ms_to_srt(start),
                end_str=format_ms_to_srt(end),
                text=cue.text.strip(),
            )
        )

    # Resolve any overlap introduced by minimum-duration clamping
    for i in range(len(shifted) - 1):
        curr = shifted[i]
        nxt = shifted[i + 1]
        if curr.end_ms > nxt.start_ms:
            clamped_end = max(curr.start_ms + 250, nxt.start_ms - 20)
            if clamped_end > nxt.start_ms:
                clamped_end = nxt.start_ms
            shifted[i] = SubtitleCue(
                index=curr.index,
                start_ms=curr.start_ms,
                end_ms=clamped_end,
                start_str=format_ms_to_srt(curr.start_ms),
                end_str=format_ms_to_srt(clamped_end),
                text=curr.text,
            )

    return shifted


def _apply_rtl_markers(text: str) -> str:
    """Wrap each line with Unicode RLM so Arabic/Persian/Urdu punctuation renders on the left."""
    lines = []
    for line in text.splitlines():
        stripped = line.strip()
        if stripped and not stripped.startswith(RTL_MARK):
            lines.append(f"{RTL_MARK}{stripped}")
        elif stripped:
            lines.append(stripped)
    return "\n".join(lines)


def render_colorful_srt(
    cues: List[SubtitleCue],
    *,
    color_theme: str = "vibrant",
    rtl: bool = False,
    custom_hex: Optional[str] = None,
) -> str:
    """Serialize cues to SRT with high-contrast HTML <font color> styling per theme."""
    theme = resolve_color_theme(color_theme, custom_hex=custom_hex)
    palette = theme.get("palette") or [theme["primary_hex"]]
    use_cycle = (color_theme or "").strip().lower() == "rainbow"

    styled_cues: List[SubtitleCue] = []
    for idx, cue in enumerate(cues):
        color = palette[idx % len(palette)] if (use_cycle or len(palette) > 1 and idx % 2 == 1) else palette[0]
        if (color_theme or "").strip().lower() != "rainbow" and len(palette) > 1:
            # Keep primary hue on most lines and alternate on multi-line speaker dialogue
            lines = cue.text.splitlines()
            if len(lines) > 1:
                colored_lines = []
                for li, line in enumerate(lines):
                    body = f"{RTL_MARK}{line.strip()}" if (rtl and line.strip() and not line.strip().startswith(RTL_MARK)) else line.strip()
                    line_color = palette[li % len(palette)]
                    colored_lines.append(f"<font color=\"{line_color}\">{body}</font>")
                text = "\n".join(colored_lines)
            else:
                body = _apply_rtl_markers(cue.text) if rtl else cue.text.strip()
                text = f"<font color=\"{palette[0]}\">{body}</font>"
        else:
            body = _apply_rtl_markers(cue.text) if rtl else cue.text.strip()
            text = f"<font color=\"{color}\">{body}</font>"

        styled_cues.append(
            SubtitleCue(
                index=idx + 1,
                start_ms=cue.start_ms,
                end_ms=cue.end_ms,
                start_str=cue.start_str,
                end_str=cue.end_str,
                text=text,
            )
        )

    return format_srt(styled_cues)


def _format_ms_to_ass(ms: int) -> str:
    """Format milliseconds into ASS H:MM:SS.cc (centisecond) timestamp."""
    ms = max(0, int(ms))
    hours = ms // 3600000
    ms %= 3600000
    minutes = ms // 60000
    ms %= 60000
    seconds = ms // 1000
    centis = (ms % 1000) // 10
    return f"{hours}:{minutes:02d}:{seconds:02d}.{centis:02d}"


def render_colorful_ass(
    cues: List[SubtitleCue],
    *,
    color_theme: str = "vibrant",
    rtl: bool = False,
    cover_box: bool = False,
    font_name: str = "Arial",
    font_size: int = 58,
    play_res_x: int = 1920,
    play_res_y: int = 1080,
    custom_hex: Optional[str] = None,
    title: str = "Universal Media Downloader Colorful Subtitles",
) -> str:
    """Render styled SubStation Alpha (.ass) subtitles with vivid colors and optional opaque cover box."""
    theme = resolve_color_theme(color_theme, custom_hex=custom_hex)
    palette = theme.get("palette") or [theme["primary_hex"]]
    use_rainbow = (color_theme or "").strip().lower() == "rainbow"

    primary_ass = hex_to_ass_bgr(theme["primary_hex"], "00")
    secondary_ass = hex_to_ass_bgr(theme["secondary_hex"], "00")
    outline_ass = hex_to_ass_bgr(theme["outline_hex"], "00")
    # BorderStyle 3 draws an opaque box behind subtitles (ideal for covering hardcoded old English captions)
    border_style = 3 if cover_box else 1
    back_ass = "&H00000000" if cover_box else hex_to_ass_bgr(theme["back_hex"], "80")
    outline_width = 14 if cover_box else 4
    shadow_depth = 0 if cover_box else 2
    margin_v = 48 if cover_box else 56

    header = (
        "[Script Info]\n"
        f"Title: {title}\n"
        "ScriptType: v4.00+\n"
        "WrapStyle: 0\n"
        "ScaledBorderAndShadow: yes\n"
        f"PlayResX: {play_res_x}\n"
        f"PlayResY: {play_res_y}\n"
        "YCbCr Matrix: TV.709\n\n"
        "[V4+ Styles]\n"
        "Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, "
        "Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, "
        "Alignment, MarginL, MarginR, MarginV, Encoding\n"
        f"Style: Default,{font_name},{font_size},{primary_ass},{secondary_ass},{outline_ass},{back_ass},"
        f"-1,0,0,0,100,100,0,0,{border_style},{outline_width},{shadow_depth},2,45,45,{margin_v},1\n\n"
        "[Events]\n"
        "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n"
    )

    events: List[str] = []
    for idx, cue in enumerate(cues):
        start_ass = _format_ms_to_ass(cue.start_ms)
        end_ass = _format_ms_to_ass(cue.end_ms)
        clean_lines = [line.strip() for line in cue.text.splitlines() if line.strip()]
        if not clean_lines:
            continue

        styled_lines: List[str] = []
        if use_rainbow:
            cue_color_bgr = hex_to_ass_bgr(palette[idx % len(palette)], "00")
            # Strip existing alpha from inline override: {\c&HBBGGRR&}
            bgr_only = "&H" + cue_color_bgr[4:]
            for line in clean_lines:
                body = f"{RTL_MARK}{line}" if (rtl and not line.startswith(RTL_MARK)) else line
                styled_lines.append(f"{{\\c{bgr_only}&}}{body}")
        else:
            for li, line in enumerate(clean_lines):
                body = f"{RTL_MARK}{line}" if (rtl and not line.startswith(RTL_MARK)) else line
                if len(palette) > 1 and li > 0:
                    line_color = hex_to_ass_bgr(palette[li % len(palette)], "00")
                    bgr_only = "&H" + line_color[4:]
                    styled_lines.append(f"{{\\c{bgr_only}&}}{body}")
                else:
                    styled_lines.append(body)

        ass_text = "\\N".join(styled_lines)
        events.append(f"Dialogue: 0,{start_ass},{end_ass},Default,,0,0,0,,{ass_text}")

    return header + "\n".join(events) + ("\n" if events else "")


@dataclass
class SubtitleCue:
    index: int
    start_ms: int
    end_ms: int
    start_str: str
    end_str: str
    text: str


def parse_timestamp_to_ms(ts: str) -> int:
    """Convert SRT/VTT timestamp string (00:01:23,456 or 00:01:23.456) to milliseconds."""
    clean = ts.strip().replace(".", ",")
    parts = clean.split(":")
    if len(parts) == 3:
        h = int(parts[0])
        m = int(parts[1])
        s_parts = parts[2].split(",")
        s = int(s_parts[0])
        ms = int(s_parts[1]) if len(s_parts) > 1 else 0
        return (h * 3600 + m * 60 + s) * 1000 + ms
    elif len(parts) == 2:
        m = int(parts[0])
        s_parts = parts[1].split(",")
        s = int(s_parts[0])
        ms = int(s_parts[1]) if len(s_parts) > 1 else 0
        return (m * 60 + s) * 1000 + ms
    return 0


def format_ms_to_srt(ms: int) -> str:
    """Format millisecond integer into standard SRT timestamp HH:MM:SS,mmm."""
    ms = max(0, ms)
    hours = ms // 3600000
    ms %= 3600000
    minutes = ms // 60000
    ms %= 60000
    seconds = ms // 1000
    millis = ms % 1000
    return f"{hours:02d}:{minutes:02d}:{seconds:02d},{millis:03d}"


def parse_srt(content: str) -> List[SubtitleCue]:
    """Parse SRT string content into a list of SubtitleCue objects."""
    blocks = re.split(r"\n\s*\n", content.strip())
    cues: List[SubtitleCue] = []
    cue_idx = 1

    time_pattern = re.compile(
        r"(\d{1,2}:\d{2}:\d{2}[,\.]\d{1,3}|\d{2}:\d{2}[,\.]\d{1,3})\s*-->\s*(\d{1,2}:\d{2}:\d{2}[,\.]\d{1,3}|\d{2}:\d{2}[,\.]\d{1,3})"
    )

    for block in blocks:
        lines = [line.strip() for line in block.splitlines() if line.strip()]
        if not lines:
            continue

        match = None
        text_start_idx = 1
        for idx, line in enumerate(lines[:3]):
            m = time_pattern.search(line)
            if m:
                match = m
                text_start_idx = idx + 1
                break

        if not match:
            continue

        start_str = match.group(1).replace(".", ",")
        end_str = match.group(2).replace(".", ",")
        start_ms = parse_timestamp_to_ms(start_str)
        end_ms = parse_timestamp_to_ms(end_str)

        text = "\n".join(lines[text_start_idx:]).strip()
        if not text:
            continue

        cues.append(
            SubtitleCue(
                index=cue_idx,
                start_ms=start_ms,
                end_ms=end_ms,
                start_str=format_ms_to_srt(start_ms),
                end_str=format_ms_to_srt(end_ms),
                text=text,
            )
        )
        cue_idx += 1

    return cues


def format_srt(cues: List[SubtitleCue]) -> str:
    """Serialize a list of SubtitleCue objects into standard SRT formatted string."""
    output_blocks = []
    for idx, cue in enumerate(cues, start=1):
        output_blocks.append(
            f"{idx}\n{cue.start_str} --> {cue.end_str}\n{cue.text}\n"
        )
    return "\n".join(output_blocks).strip() + "\n"


def merge_dual_subtitles(
    primary_cues: Union[List[SubtitleCue], Path, str],
    secondary_cues: Union[List[SubtitleCue], Path, str],
    output_path: Optional[Path] = None,
    *,
    layout: str = "stacked",
    primary_color: Optional[str] = None,
    secondary_color: Optional[str] = "#38BDF8",
) -> List[SubtitleCue]:
    """Merge two subtitle tracks into synchronized bilingual dual subtitles.

    Matches cues from both tracks based on maximum temporal overlap.
    """
    # Load primary cues
    if isinstance(primary_cues, (str, Path)) and Path(primary_cues).is_file():
        p_cues = parse_srt(Path(primary_cues).read_text(encoding="utf-8", errors="ignore"))
    elif isinstance(primary_cues, str):
        p_cues = parse_srt(primary_cues)
    else:
        p_cues = list(primary_cues)

    # Load secondary cues
    if isinstance(secondary_cues, (str, Path)) and Path(secondary_cues).is_file():
        s_cues = parse_srt(Path(secondary_cues).read_text(encoding="utf-8", errors="ignore"))
    elif isinstance(secondary_cues, str):
        s_cues = parse_srt(secondary_cues)
    else:
        s_cues = list(secondary_cues)

    if not p_cues:
        return s_cues
    if not s_cues:
        return p_cues

    merged: List[SubtitleCue] = []

    for p in p_cues:
        # Find best matching secondary cue with time overlap
        best_match: Optional[SubtitleCue] = None
        best_overlap = 0

        for s in s_cues:
            overlap = min(p.end_ms, s.end_ms) - max(p.start_ms, s.start_ms)
            if overlap > best_overlap:
                best_overlap = overlap
                best_match = s

        p_text = p.text
        if primary_color:
            p_text = f"<font color=\"{primary_color}\">{p_text}</font>"

        if best_match and best_overlap > 200:
            s_text = best_match.text
            if secondary_color:
                s_text = f"<font color=\"{secondary_color}\">{s_text}</font>"

            if layout == "side_by_side":
                combined_text = f"{p_text}  |  {s_text}"
            else:  # stacked
                combined_text = f"{p_text}\n{s_text}"
        else:
            combined_text = p_text

        merged.append(
            SubtitleCue(
                index=len(merged) + 1,
                start_ms=p.start_ms,
                end_ms=p.end_ms,
                start_str=p.start_str,
                end_str=p.end_str,
                text=combined_text,
            )
        )

    if output_path:
        output_path = Path(output_path)
        output_path.parent.mkdir(parents=True, exist_ok=True)
        output_path.write_text(format_srt(merged), encoding="utf-8")
        LOGGER.info(f"Wrote merged dual-subtitles to: {output_path}")

    return merged
