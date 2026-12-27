"""Generate F-Droid / IzzyOnDroid Fastlane phone screenshots for en-US and ar locales."""

from __future__ import annotations

from pathlib import Path
from typing import Optional

from PIL import Image, ImageDraw, ImageFont


WIDTH = 1080
HEIGHT = 2400

BG = (14, 14, 20)
CARD = (22, 22, 34)
CARD_ALT = (30, 30, 48)
BORDER = (52, 52, 82)
PRIMARY = (79, 70, 229)
PRIMARY_LIGHT = (129, 140, 248)
SUCCESS = (16, 185, 129)
TEXT = (244, 244, 248)
MUTED = (148, 163, 184)


def _load_font(size: int, bold: bool = False) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    candidates = (
        [
            "C:/Windows/Fonts/segoeuib.ttf",
            "C:/Windows/Fonts/arialbd.ttf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
        ]
        if bold
        else [
            "C:/Windows/Fonts/segoeui.ttf",
            "C:/Windows/Fonts/arial.ttf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
        ]
    )
    for path in candidates:
        if Path(path).is_file():
            try:
                return ImageFont.truetype(path, size=size)
            except Exception:
                pass
    return ImageFont.load_default()


def _base_canvas(title: str, subtitle: str, badge: str) -> tuple[Image.Image, ImageDraw.ImageDraw]:
    img = Image.new("RGB", (WIDTH, HEIGHT), BG)
    draw = ImageDraw.Draw(img)

    # Top Android status bar + app header card
    draw.rounded_rectangle((48, 110, WIDTH - 48, 290), radius=36, fill=CARD, outline=BORDER, width=2)

    icon_path = Path("assets/icon.png")
    if icon_path.is_file():
        try:
            with Image.open(icon_path).convert("RGBA") as ic:
                ic_resized = ic.resize((112, 112), Image.Resampling.LANCZOS)
                img.paste(ic_resized, (82, 144), ic_resized)
        except Exception:
            draw.rounded_rectangle((82, 144, 194, 256), radius=24, fill=PRIMARY)
    else:
        draw.rounded_rectangle((82, 144, 194, 256), radius=24, fill=PRIMARY)

    f_title = _load_font(44, bold=True)
    f_sub = _load_font(28, bold=False)
    f_badge = _load_font(24, bold=True)

    draw.text((222, 148), title, fill=TEXT, font=f_title)
    draw.text((222, 208), subtitle, fill=MUTED, font=f_sub)

    draw.rounded_rectangle((WIDTH - 240, 168, WIDTH - 78, 224), radius=22, fill=PRIMARY)
    draw.text((WIDTH - 216, 180), badge, fill=TEXT, font=f_badge)
    return img, draw


def _draw_download_screen(locale_label: str) -> Image.Image:
    img, draw = _base_canvas("Universal Media Downloader", "1,000+ Platforms | yt-dlp + FFmpeg", locale_label)
    f_h = _load_font(34, bold=True)
    f_b = _load_font(28)
    f_s = _load_font(24)

    # URL input card
    draw.rounded_rectangle((48, 330, WIDTH - 48, 620), radius=32, fill=CARD, outline=BORDER, width=2)
    draw.text((84, 366), "Media URL / Playlist / Share Intent", fill=PRIMARY_LIGHT, font=f_h)
    draw.rounded_rectangle((84, 426, WIDTH - 84, 510), radius=20, fill=(11, 11, 18), outline=PRIMARY, width=2)
    draw.text((110, 452), "https://youtube.com/watch?v=...", fill=TEXT, font=f_b)
    draw.rounded_rectangle((84, 530, 520, 594), radius=18, fill=PRIMARY)
    draw.text((146, 548), "Inspect Formats", fill=TEXT, font=f_b)
    draw.rounded_rectangle((548, 530, WIDTH - 84, 594), radius=18, fill=SUCCESS)
    draw.text((640, 548), "Start Download", fill=(10, 20, 16), font=f_h)

    # Quality pills card
    draw.rounded_rectangle((48, 660, WIDTH - 48, 980), radius=32, fill=CARD, outline=BORDER, width=2)
    draw.text((84, 696), "Format, Clip & Audio Pipeline", fill=TEXT, font=f_h)
    chips = [("4K 2160p", True), ("1080p HD", False), ("720p", False), ("Audio MP3/FLAC", False)]
    x = 84
    for label, active in chips:
        w = len(label) * 18 + 56
        draw.rounded_rectangle((x, 766, x + w, 834), radius=18, fill=PRIMARY if active else CARD_ALT, outline=BORDER, width=2)
        draw.text((x + 26, 784), label, fill=TEXT, font=f_s)
        x += w + 18

    draw.text((84, 874), "SponsorBlock + Chapters + Embedded Thumbnails + Normalize", fill=MUTED, font=f_s)
    draw.text((84, 920), "Foreground Download Service + Live Notification Progress", fill=PRIMARY_LIGHT, font=f_s)

    # Live progress card
    draw.rounded_rectangle((48, 1020, WIDTH - 48, 1460), radius=32, fill=CARD, outline=BORDER, width=2)
    draw.text((84, 1058), "Active Engine Telemetry", fill=TEXT, font=f_h)
    draw.rounded_rectangle((84, 1130, WIDTH - 84, 1166), radius=16, fill=(18, 18, 28))
    draw.rounded_rectangle((84, 1130, 810, 1166), radius=16, fill=PRIMARY_LIGHT)
    draw.text((84, 1198), "74.2%  •  8.4 MB/s  •  ETA 00:08  •  YouTube EJS Ready", fill=SUCCESS, font=f_b)
    draw.text((84, 1260), "FFmpeg Stream Merge: H.264/VP9 + AAC -> MP4", fill=MUTED, font=f_s)
    draw.text((84, 1320), "Target: /storage/emulated/0/Download/UniversalDownloader", fill=MUTED, font=f_s)

    return img


def _draw_queue_screen(locale_label: str) -> Image.Image:
    img, draw = _base_canvas("Download Queue & History", "Concurrent Multi-Stream Engine", locale_label)
    f_h = _load_font(34, bold=True)
    f_b = _load_font(28)
    f_s = _load_font(24)

    items = [
        ("4K Documentary Cut", "YouTube • 2160p VP9 • 100%", SUCCESS),
        ("Podcast Episode #42", "SoundCloud • FLAC Audio • 62%", PRIMARY_LIGHT),
        ("Conference Keynote Clip", "Vimeo • 1080p • Queued", MUTED),
    ]
    y = 330
    for idx, (title, status, color) in enumerate(items):
        draw.rounded_rectangle((48, y, WIDTH - 48, y + 230), radius=28, fill=CARD, outline=BORDER, width=2)
        draw.text((84, y + 36), f"{idx + 1}. {title}", fill=TEXT, font=f_h)
        draw.text((84, y + 96), status, fill=color, font=f_b)
        draw.rounded_rectangle((84, y + 156, WIDTH - 84, y + 184), radius=12, fill=(18, 18, 28))
        fill_w = 900 if idx == 0 else (620 if idx == 1 else 160)
        draw.rounded_rectangle((84, y + 156, 84 + fill_w, y + 184), radius=12, fill=color)
        y += 264

    return img


def _draw_features_screen(locale_label: str) -> Image.Image:
    img, draw = _base_canvas("Bilingual EN/AR & Privacy Controls", "FOSS Build • Material 3", locale_label)
    f_h = _load_font(34, bold=True)
    f_b = _load_font(28)

    cards = [
        ("Full English & Arabic RTL UI", "Seamless LTR/RTL switching synced across Android, Desktop, and Setup."),
        ("Built-in Deno EJS & FFmpeg", "Automatic YouTube challenge solving and on-device media muxing."),
        ("Zero Ads, No Tracking SDKs", "Strict MIT open-source build ready for F-Droid & IzzyOnDroid."),
        ("Share Sheet Integration", "Tap Share in any mobile app to queue downloads immediately."),
    ]
    y = 330
    for title, desc in cards:
        draw.rounded_rectangle((48, y, WIDTH - 48, y + 210), radius=28, fill=CARD, outline=BORDER, width=2)
        draw.text((84, y + 36), title, fill=PRIMARY_LIGHT, font=f_h)
        draw.text((84, y + 98), desc[:62], fill=TEXT, font=f_b)
        if len(desc) > 62:
            draw.text((84, y + 138), desc[62:].strip(), fill=TEXT, font=f_b)
        y += 242
    return img


def generate_all(base_dir: Path = Path("fastlane/metadata/android")) -> list[Path]:
    written: list[Path] = []
    for locale, badge in (("en-US", "EN"), ("ar", "EN / AR")):
        target_dir = base_dir / locale / "images" / "phoneScreenshots"
        target_dir.mkdir(parents=True, exist_ok=True)
        screens = {
            "1.png": _draw_download_screen(badge),
            "2.png": _draw_queue_screen(badge),
            "3.png": _draw_features_screen(badge),
        }
        for name, image in screens.items():
            out_path = target_dir / name
            image.save(out_path, format="PNG", optimize=True)
            written.append(out_path)
    return written


if __name__ == "__main__":
    for p in generate_all():
        print(f"Saved screenshot: {p}")
