"""Logging configuration, secret redaction, and error message classification."""

from __future__ import annotations

import logging
from pathlib import Path
import re
import sys
import tempfile
from typing import Optional

from universal_downloader.models import AppConfig, Platform
from universal_downloader.paths import get_default_log_dir

LOGGER = logging.getLogger("universal_downloader")
ANSI_ESCAPE_RE = re.compile(r"\x1b\[[0-9;]*m")


class SecretFilter(logging.Filter):
    """Prevent obvious credential-like values from entering logs."""

    SECRET_PATTERNS = (
        re.compile(r"(?i)(api[_-]?key\s*[=:]\s*)\S+"),
        re.compile(r"(?i)(api[_-]?secret\s*[=:]\s*)\S+"),
        re.compile(r"(?i)(access[_-]?token\s*[=:]\s*)\S+"),
        re.compile(r"(?i)(authorization\s*:\s*)\S+"),
        re.compile(r"(?i)(password\s*[=:]\s*)\S+"),
    )

    def filter(self, record: logging.LogRecord) -> bool:
        message = record.getMessage()
        for pattern in self.SECRET_PATTERNS:
            message = pattern.sub(r"\1[REDACTED]", message)
        record.msg = message
        record.args = ()
        return True


def configure_logging(config: AppConfig) -> None:
    level = logging.DEBUG if config.debug else (
        logging.INFO if config.verbose else logging.WARNING
    )

    LOGGER.setLevel(level)
    LOGGER.handlers.clear()

    formatter = logging.Formatter(
        "%(asctime)s | %(levelname)s | %(name)s | %(message)s"
    )

    console_handler = logging.StreamHandler(sys.stderr)
    console_handler.setLevel(level)
    console_handler.setFormatter(formatter)
    console_handler.addFilter(SecretFilter())
    LOGGER.addHandler(console_handler)

    # Candidate directories in priority order:
    # 1. Configured log directory
    # 2. Standard user LocalAppData / state log directory
    # 3. System temp directory
    candidate_dirs: list[Path] = [config.log_dir]
    default_log = get_default_log_dir()
    if default_log != config.log_dir:
        candidate_dirs.append(default_log)
    temp_log = Path(tempfile.gettempdir()) / "UniversalDownloader" / "logs"
    if temp_log not in candidate_dirs:
        candidate_dirs.append(temp_log)

    file_configured = False
    for candidate in candidate_dirs:
        try:
            candidate.mkdir(parents=True, exist_ok=True)
            log_file = candidate / "downloader.log"
            file_handler = logging.FileHandler(
                log_file,
                encoding="utf-8",
            )
            file_handler.setLevel(logging.DEBUG)
            file_handler.setFormatter(formatter)
            file_handler.addFilter(SecretFilter())
            LOGGER.addHandler(file_handler)
            config.log_dir = candidate
            file_configured = True
            break
        except (PermissionError, OSError):
            continue

    if not file_configured:
        LOGGER.warning("Could not initialize file logging; running in console-only mode")


def clean_error_message(message: str) -> str:
    """Remove terminal color codes and normalize yt-dlp error text."""
    cleaned = ANSI_ESCAPE_RE.sub("", message).strip()

    if cleaned.upper().startswith("ERROR:"):
        cleaned = cleaned[6:].strip()

    return cleaned


def format_download_error(
    exc: Exception,
    platform: Optional[Platform] = None,
) -> str:
    message = clean_error_message(str(exc))
    lowered = message.lower()

    if (
        platform == Platform.TIKTOK
        and "unable to extract universal data" in lowered
    ):
        return (
            f"{message}\n\n"
            "TikTok may be temporarily rate-limiting automated requests. Suggestions:\n"
            "  • Wait a few moments and retry\n"
            "  • Pass browser cookies: --cookies-from-browser edge (or chrome/firefox)\n"
            "  • Or export cookies to a Netscape file and pass: --cookies cookies.txt"
        )

    if (
        "dpapi" in lowered
        or "could not decrypt" in lowered
        or "app-bound" in lowered
        or "could not copy" in lowered
        or "cookie database" in lowered
    ):
        return (
            f"{message}\n\n"
            "Note: On Windows, Chrome/Edge/Brave lock their cookie database while running and use App-Bound Encryption.\n"
            "To fix this cleanly:\n"
            "  • Click 'Paste Cookies' in the desktop app (or import a Netscape cookies.txt file via --cookies)\n"
            "  • Or use Firefox cookies (--cookies-from-browser firefox)\n"
            "  • Or close the Chromium browser completely (including system tray) before retrying"
        )

    if "sign in to confirm you're not a bot" in lowered or "bot detection" in lowered or "the page needs to be reloaded" in lowered or "ssap" in lowered:
        return (
            f"{message}\n\n"
            "YouTube verification/SSAP reload triggered. Suggestions:\n"
            "  • The engine automatically rotates client player profiles (Android, iOS, mWeb)\n"
            "  • If issues persist, supply browser cookies: --cookies-from-browser chrome (or edge/firefox)\n"
            "  • Supply an exported Netscape cookie file: --cookies cookies.txt\n"
            "  • Use a proxy: --proxy http://username:password@proxyserver:port"
        )

    if (
        platform == Platform.UNKNOWN
        or "unsupported url" in lowered
        or "player engine" in lowered
    ):
        return (
            f"{message}\n\n"
            "Generic extractor could not resolve playable media streams. Suggestions:\n"
            "  • Check for a Universal Media Downloader update to get the latest bundled extractors\n"
            "  • If the site requires login or anti-bot checks, pass cookies (--cookies-from-browser or --cookies)"
        )

    return message


def is_tiktok_rehydration_error(message: str) -> bool:
    lowered = clean_error_message(message).lower()
    return "unable to extract universal data" in lowered


TIKTOK_INTERNAL_RETRIES = 8
TIKTOK_RETRY_DELAYS = (1, 2, 3, 5, 8, 10, 12, 15)


def is_non_retryable_error(message: str) -> bool:
    """
    Check if an error is permanently unrecoverable.
    Note: Transient issues like HTTP 429 and rate limits are intentionally
    EXCLUDED so they can be retried with exponential backoff.
    """
    message = clean_error_message(message).lower()

    if "certificate verify failed" in message or "certificateverifyerror" in message or "ssl: " in message:
        return False

    permanent_markers = (
        "unable to extract webpage video data",
        "unable to extract webpage",
        "unsupported url",
        "private",
        "login required",
        "sign in",
        "authentication",
        "captcha",
        "http error 401",
        "http error 403",
        "http error 404",
        "video unavailable",
        "your ip address is blocked",
        "video not available",
    )

    return any(marker in message for marker in permanent_markers)
