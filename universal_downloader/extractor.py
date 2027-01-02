"""yt-dlp wrapper, dependency inspection, and download pipeline configuration."""

from __future__ import annotations

import logging
import os
import re
import shutil
import sys
from pathlib import Path
from typing import Any, Callable, Optional

from universal_downloader.exceptions import DependencyError, DownloadError, ExtractionError
from universal_downloader.ffmpeg_manager import (
    ensure_ffmpeg,
    find_ffmpeg,
    find_ffprobe,
    is_ffmpeg_available,
)
from universal_downloader.logging_utils import clean_error_message
from universal_downloader.models import AppConfig, Platform

LOGGER = logging.getLogger("universal_downloader")


def import_yt_dlp():
    try:
        import yt_dlp
        return yt_dlp
    except ImportError as exc:
        raise DependencyError(
            "Missing dependency: yt-dlp\n\n"
            "Install it with:\n"
            'python -m pip install "yt-dlp[default]"'
        ) from exc


def check_ffmpeg() -> bool:
    return is_ffmpeg_available()


def check_ffprobe() -> bool:
    return find_ffprobe() is not None


def discover_js_runtimes() -> dict[str, dict[str, str]]:
    """Return installed JS runtimes for yt-dlp challenge solving."""
    from universal_downloader.ffmpeg_manager import get_local_bin_dir, _ensure_in_path

    runtimes: dict[str, dict[str, str]] = {}
    candidate_names = ("deno", "node", "bun", "quickjs")

    for name in candidate_names:
        executable = shutil.which(name)
        search_paths: list[Path] = []
        if not executable and sys.platform == "win32":
            if name == "node":
                search_paths = [
                    Path(r"C:\Program Files\nodejs\node.exe"),
                    Path(r"C:\Program Files (x86)\nodejs\node.exe"),
                    Path(os.environ.get("LOCALAPPDATA", "")) / "Programs" / "node" / "node.exe",
                    Path(os.environ.get("APPDATA", "")) / "nvm" / "current" / "node.exe",
                    Path(os.environ.get("LOCALAPPDATA", "")) / "Microsoft" / "WinGet" / "Links" / "node.exe",
                    Path.home() / "AppData" / "Local" / "Programs" / "node" / "node.exe",
                ]
            elif name == "deno":
                search_paths = [
                    Path(os.environ.get("USERPROFILE", "")) / ".deno" / "bin" / "deno.exe",
                    Path.home() / ".deno" / "bin" / "deno.exe",
                    Path(r"C:\Program Files\deno\deno.exe"),
                    Path(os.environ.get("LOCALAPPDATA", "")) / "Microsoft" / "WinGet" / "Links" / "deno.exe",
                ]
            elif name == "bun":
                search_paths = [
                    Path(os.environ.get("USERPROFILE", "")) / ".bun" / "bin" / "bun.exe",
                    Path.home() / ".bun" / "bin" / "bun.exe",
                ]
            elif name == "quickjs":
                search_paths = [
                    Path(r"C:\Program Files\quickjs\qjs.exe"),
                    Path(r"C:\Program Files\quickjs\quickjs.exe"),
                ]

        try:
            ext = ".exe" if sys.platform == "win32" else ""
            search_paths = list(locals().get("search_paths", []))
            search_paths.append(get_local_bin_dir() / f"{name}{ext}")
        except Exception:
            search_paths = list(locals().get("search_paths", []))

        if not executable:
            for sp in search_paths:
                if sp and sp.is_file():
                    executable = str(sp)
                    break

        if executable and Path(executable).is_file():
            runtimes[name] = {"path": str(executable)}
            try:
                _ensure_in_path(Path(executable).parent)
            except Exception:
                pass

    return runtimes


def parse_timestamp_seconds(val: Optional[str]) -> Optional[float]:
    """Convert timestamp strings like '01:30:15', '03:15', or '90' to seconds."""
    if not val:
        return None
    val = val.strip().lstrip("*")
    try:
        parts = val.split(":")
        if len(parts) == 3:
            return float(parts[0]) * 3600 + float(parts[1]) * 60 + float(parts[2])
        if len(parts) == 2:
            return float(parts[0]) * 60 + float(parts[1])
        if len(parts) == 1:
            return float(parts[0])
    except ValueError:
        return None
    return None


_HUMAN_DURATION_RE = re.compile(
    r"^\s*(?:(?P<h>\d+(?:\.\d+)?)\s*h)?\s*(?:(?P<m>\d+(?:\.\d+)?)\s*m)?\s*(?:(?P<s>\d+(?:\.\d+)?)\s*s)?\s*$",
    re.IGNORECASE,
)


def parse_duration_seconds(val: Optional[str]) -> Optional[float]:
    """Parse recording duration specs like '00:10:00', '5:00', '300', '5m', or '1h30m' into positive seconds."""
    if not val:
        return None
    raw = str(val).strip()
    if not raw:
        return None

    seconds = parse_timestamp_seconds(raw)
    if seconds is None:
        match = _HUMAN_DURATION_RE.match(raw)
        if match and any(match.group(k) for k in ("h", "m", "s")):
            hours = float(match.group("h") or 0)
            minutes = float(match.group("m") or 0)
            secs = float(match.group("s") or 0)
            seconds = hours * 3600 + minutes * 60 + secs

    if seconds is None or seconds <= 0:
        raise ValueError(
            f"Invalid record duration '{val}'. Use HH:MM:SS, MM:SS, seconds (e.g. '300'), or shorthand (e.g. '5m', '1h30m')."
        )
    return seconds


def parse_rate_limit(rate_str: Optional[str]) -> Optional[int]:
    """Parse strings like '5M', '500K', '1024' into bytes per second."""
    if not rate_str:
        return None
    rate_str = rate_str.strip().upper()
    match = re.match(r"^(\d+(?:\.\d+)?)\s*([KMGT]?B?)?$", rate_str)
    if not match:
        return None
    val, unit = match.groups()
    multiplier = 1
    if unit:
        prefix = unit[0]
        if prefix == "K":
            multiplier = 1024
        elif prefix == "M":
            multiplier = 1024 ** 2
        elif prefix == "G":
            multiplier = 1024 ** 3
        elif prefix == "T":
            multiplier = 1024 ** 4
    return int(float(val) * multiplier)


class YTDLPLogger:
    """Route yt-dlp log output through the application logger."""

    IGNORED_WARNING_PATTERNS = (
        "ssap (server-side ads) experiment",
        "sabr-only streaming experiment",
        "missing required visitor data",
        "android client https formats require a gvs po token",
        "no gvs po token provided",
        "this client will be deprioritized",
        "some web client https formats have been skipped",
        "some ios client https formats have been skipped",
        "formats have been skipped as they are missing a url",
        "unavailable video is hidden",
        "unavailable videos are hidden",
        "general metadata extraction failed",
        "unable to extract shared data",
        "unable to extract additional data",
        "main webpage is locked behind the login page",
        "no supported javascript runtime could be found",
        "youtube extraction without a js runtime has been deprecated",
        "webm doesn't support embedding a thumbnail",
        "n challenge solving failed",
        "gvs po token which was not provided",
        "falling back on generic information extractor",
        "untested major version (",
        "live hls streams are not supported by the native downloader",
    )

    def __init__(self, config: AppConfig) -> None:
        self.config = config
        self.last_error: Optional[str] = None

    def debug(self, message: str) -> None:
        if self.config.debug:
            LOGGER.debug(clean_error_message(message))

    def info(self, message: str) -> None:
        if self.config.verbose:
            LOGGER.info(clean_error_message(message))

    def warning(self, message: str) -> None:
        cleaned = clean_error_message(message)
        lowered = cleaned.lower()
        if any(pattern in lowered for pattern in self.IGNORED_WARNING_PATTERNS):
            LOGGER.debug(cleaned)
            return
        LOGGER.warning(cleaned)

    def error(self, message: str) -> None:
        cleaned = clean_error_message(message)
        if cleaned:
            self.last_error = cleaned
        LOGGER.debug(cleaned)


class YTDLPExtractor:
    def __init__(self, config: AppConfig) -> None:
        self.config = config
        self.last_error: Optional[str] = None
        self.yt_dlp = import_yt_dlp()

    def base_options(self) -> dict[str, Any]:
        options: dict[str, Any] = {
            "quiet": True,
            "no_warnings": not self.config.verbose,
            "noprogress": True,
            "socket_timeout": max(30, self.config.timeout),
            "retries": max(10, self.config.retries),
            "fragment_retries": max(10, self.config.retries),
            "file_access_retries": 5,
            "http_chunk_size": 10485760,
            "continuedl": True,
            "noplaylist": False,
            "restrictfilenames": False,
            "windowsfilenames": True,
            "overwrites": False,
            "logger": YTDLPLogger(self.config),
            "no_color": self.config.no_color,
        }

        try:
            import certifi
            ca_file = certifi.where()
            if Path(ca_file).is_file():
                options["ca_certificates_file"] = ca_file
        except Exception:
            pass

        if self.config.no_check_certificate:
            options["nocheckcertificate"] = True

        # Allow yt-dlp to fetch/refresh YouTube EJS challenge solver components when needed
        options["remote_components"] = ["ejs:github"]

        js_runtimes = discover_js_runtimes()
        if js_runtimes:
            options["js_runtimes"] = js_runtimes

        ffmpeg_bin = find_ffmpeg()
        if ffmpeg_bin:
            options["ffmpeg_location"] = str(ffmpeg_bin.parent)

        # Let yt-dlp use its native default YouTube client selection & PO-token format filtering
        # (avoids deprecated 'tv_embedded' warnings and 'missing_pot' HTTP 403 Forbidden failures).
        # Fallback client rotation is handled in platform_extra_options() on retry attempts.

        if self.config.cookies_file:
            options["cookiefile"] = str(self.config.cookies_file)

        if self.config.cookies_from_browser:
            browser_spec = self.config.cookies_from_browser
            if ":" in browser_spec:
                browser_name, profile = browser_spec.split(":", 1)
                options["cookiesfrombrowser"] = (browser_name.strip(), profile.strip())
            else:
                options["cookiesfrombrowser"] = (browser_spec,)

        if self.config.proxy:
            options["proxy"] = self.config.proxy

        if self.config.geo_bypass:
            options["geo_bypass"] = True

        if self.config.download_archive:
            options["download_archive"] = str(self.config.download_archive)

        rate_limit = parse_rate_limit(self.config.limit_rate)
        if rate_limit:
            options["ratelimit"] = rate_limit

        if self.config.playlist_items:
            options["playlist_items"] = self.config.playlist_items

        if self.config.max_downloads:
            options["max_downloads"] = self.config.max_downloads

        if self.config.concurrent_fragments:
            options["concurrent_fragment_downloads"] = max(1, self.config.concurrent_fragments)

        if getattr(self.config, "aria2", False):
            from universal_downloader.ffmpeg_manager import get_local_bin_dir, _ensure_in_path
            aria2_bin = shutil.which("aria2c")
            if not aria2_bin:
                exe_name = "aria2c.exe" if sys.platform == "win32" else "aria2c"
                local_aria2 = get_local_bin_dir() / exe_name
                if local_aria2.is_file():
                    aria2_bin = str(local_aria2.resolve())
                    _ensure_in_path(local_aria2.parent)
                elif Path(exe_name).is_file():
                    aria2_bin = str(Path(exe_name).resolve())
                    _ensure_in_path(Path(exe_name).resolve().parent)

            if aria2_bin:
                options["external_downloader"] = {"default": "aria2c"}
                options["external_downloader_args"] = {
                    "aria2c": [
                        "-j", str(max(4, self.config.concurrent_fragments * 2)),
                        "-s", "16",
                        "-x", "16",
                        "-k", "1M",
                        "--min-split-size=1M",
                        "--summary-interval=0",
                    ]
                }
            else:
                LOGGER.debug("aria2c requested but executable not found on PATH or in local bin; falling back to built-in multi-connection engine")

        min_fs = parse_rate_limit(self.config.min_filesize)
        if min_fs:
            options["min_filesize"] = min_fs

        max_fs = parse_rate_limit(self.config.max_filesize)
        if max_fs:
            options["max_filesize"] = max_fs

        return options

    def platform_extra_options(
        self,
        platform: Platform,
        attempt: int = 1,
    ) -> dict[str, Any]:
        if platform in (Platform.TIKTOK, Platform.INSTAGRAM):
            return {
                "extractor_retries": 2,
            }
        if platform == Platform.YOUTUBE:
            # Ensure a JS runtime is available for YouTube EJS signature/n-challenge solving
            if not discover_js_runtimes():
                try:
                    from universal_downloader.ffmpeg_manager import ensure_js_runtime
                    ensure_js_runtime(auto_download=True)
                except Exception:
                    pass

            # Attempt 1 uses yt-dlp's native default clients & PO-token filtering (no missing_pot)
            # to avoid HTTP 403 Forbidden on PO-token-gated DASH formats and deprecated client warnings.
            if attempt <= 1:
                return {}

            has_auth = bool(self.config.cookies_file or self.config.cookies_from_browser)
            if attempt == 2:
                clients = (
                    ["web_creator", "mweb", "web"]
                    if has_auth
                    else ["mweb", "android", "web"]
                )
            elif attempt == 3:
                clients = (
                    ["web_safari", "ios", "web_creator", "web"]
                    if has_auth
                    else ["ios", "mweb", "web"]
                )
            else:
                clients = (
                    ["android", "mweb", "web"]
                    if has_auth
                    else ["android", "ios", "web_safari", "web"]
                )

            js_runtimes = discover_js_runtimes()
            yt_opts: dict[str, Any] = {
                "extractor_args": {
                    "youtube": {
                        "player_client": clients,
                    }
                },
                **({"source_address": "0.0.0.0"} if attempt >= 3 else {}),
            }
            if js_runtimes:
                yt_opts["js_runtimes"] = js_runtimes
            return yt_opts
        if attempt >= 3:
            return {"source_address": "0.0.0.0"}
        return {}

    @staticmethod
    def get_chrome_impersonate_target() -> Any:
        try:
            import curl_cffi  # noqa: F401
            from yt_dlp.networking.impersonate import ImpersonateTarget
            return ImpersonateTarget("chrome")
        except Exception:
            return None

    @staticmethod
    def _is_forbidden_or_tls_error(exc: Exception) -> bool:
        lowered = str(exc).lower()
        if any(marker in lowered for marker in ("captcha", "turnstile", "login required", "sign in")):
            return False
        return any(
            token in lowered
            for token in (
                "http error 403",
                "403: forbidden",
                "cloudflare",
                "unable to download webpage",
            )
        )

    @staticmethod
    def _is_network_transport_error(exc: Exception) -> bool:
        lowered = str(exc).lower()
        return any(
            token in lowered
            for token in (
                "10054",
                "connectionreset",
                "connection aborted",
                "connection timed out",
                "timed out",
                "remotedisconnected",
                "failed to perform",
                "transporterror",
                "network is unreachable",
                "name resolution",
            )
        )

    def extract_info(
        self,
        url: str,
        download: bool = False,
        extra: Optional[dict[str, Any]] = None,
        platform: Platform = Platform.UNKNOWN,
    ) -> dict[str, Any]:
        options = self.base_options()
        options.update(self.platform_extra_options(platform))
        if not download:
            # Fail fast on unreachable IPv6 routes so IPv4 fallback engages immediately
            options["socket_timeout"] = min(15, int(options.get("socket_timeout", 15)))
            options["retries"] = min(2, int(options.get("retries", 2)))
            options["extractor_retries"] = min(2, int(options.get("extractor_retries", 2)))
        if extra:
            options.update(extra)

        LOGGER.debug("Extracting URL: %s", url)

        def _extract_error_message(opts: dict[str, Any]) -> str:
            ydl_logger = opts.get("logger")
            last_err = getattr(ydl_logger, "last_error", None)
            return last_err or "The extractor returned no usable metadata."

        try:
            with self.yt_dlp.YoutubeDL(options) as ydl:
                info = ydl.extract_info(url, download=download)

            if not isinstance(info, dict):
                raise ExtractionError(_extract_error_message(options))

            return info

        except Exception as exc:
            if options.get("source_address") != "0.0.0.0" and self._is_network_transport_error(exc):
                LOGGER.info("Retrying extraction over IPv4 after transport error: %s", exc)
                ipv4_options = dict(options)
                ipv4_options["source_address"] = "0.0.0.0"
                ipv4_options["logger"] = YTDLPLogger(self.config)
                try:
                    with self.yt_dlp.YoutubeDL(ipv4_options) as ydl:
                        info = ydl.extract_info(url, download=download)
                    if isinstance(info, dict):
                        return info
                    raise ExtractionError(_extract_error_message(ipv4_options))
                except self.yt_dlp.utils.DownloadError as retry_exc:
                    exc = retry_exc
                except Exception as retry_exc:
                    exc = retry_exc

            if platform != Platform.YOUTUBE and "impersonate" not in options and self._is_forbidden_or_tls_error(exc):
                impersonate_target = self.get_chrome_impersonate_target()
                if impersonate_target is not None:
                    LOGGER.info("Retrying extraction with Chrome TLS impersonation after 403/forbidden...")
                    imp_options = dict(options)
                    imp_options["impersonate"] = impersonate_target
                    imp_options["logger"] = YTDLPLogger(self.config)
                    try:
                        with self.yt_dlp.YoutubeDL(imp_options) as ydl:
                            info = ydl.extract_info(url, download=download)
                        if isinstance(info, dict):
                            return info
                        raise ExtractionError(_extract_error_message(imp_options))
                    except self.yt_dlp.utils.DownloadError as imp_exc:
                        exc = imp_exc
                    except Exception as imp_exc:
                        exc = imp_exc

            if isinstance(exc, ExtractionError):
                raise
            if isinstance(exc, self.yt_dlp.utils.DownloadError):
                raise ExtractionError(clean_error_message(str(exc))) from exc
            LOGGER.exception("Unexpected extraction failure.")
            raise ExtractionError(clean_error_message(str(exc))) from exc

    def download(
        self,
        url: str,
        output_template: str,
        format_selector: str,
        progress_hook: Callable[[dict[str, Any]], None],
        platform: Platform = Platform.UNKNOWN,
        attempt: int = 1,
        is_playlist: bool = False,
        extra: Optional[dict[str, Any]] = None,
    ) -> dict[str, Any]:
        options = self.base_options()
        options.update(self.platform_extra_options(platform, attempt=attempt))

        postprocessors: list[dict[str, Any]] = []

        options.update(
            {
                "format": format_selector,
                "outtmpl": output_template,
                "progress_hooks": [progress_hook],
                "retries": 0,
                "fragment_retries": 0,
                # On playlists, skip deleted/private/unavailable videos instead of aborting the whole playlist
                "ignoreerrors": "only_download" if is_playlist else False,
                "writethumbnail": self.config.write_thumbnail or self.config.embed_thumbnail,
                "writeinfojson": False,
            }
        )

        # Time range / Section slicing
        range_start: Optional[float] = None
        range_end: Optional[float] = None

        if self.config.download_sections:
            sec_spec = self.config.download_sections.strip().lstrip("*")
            if "-" in sec_spec:
                s_part, e_part = sec_spec.split("-", 1)
                range_start = parse_timestamp_seconds(s_part) or 0.0
                range_end = parse_timestamp_seconds(e_part)
            else:
                range_start = parse_timestamp_seconds(sec_spec) or 0.0

        if self.config.start_time is not None:
            range_start = parse_timestamp_seconds(self.config.start_time) or 0.0

        if self.config.end_time is not None:
            range_end = parse_timestamp_seconds(self.config.end_time)

        if range_start is not None or range_end is not None:
            from yt_dlp.utils import download_range_func
            start_val = range_start or 0.0
            options["download_ranges"] = download_range_func(None, [(start_val, range_end)])
            options["force_keyframes_at_cuts"] = True

        # Live stream recording duration cap
        if getattr(self.config, "live_from_start", False):
            options["live_from_start"] = True

        if getattr(self.config, "record_duration", None):
            cap_seconds = parse_duration_seconds(self.config.record_duration)
            if cap_seconds is not None:
                duration_str = str(int(cap_seconds)) if cap_seconds.is_integer() else f"{cap_seconds:.2f}"
                options["hls_use_mpegts"] = True
                options["external_downloader"] = "ffmpeg"
                ext_args = dict(options.get("external_downloader_args") or {})
                ffmpeg_out_args = list(ext_args.get("ffmpeg") or [])
                ffmpeg_out_args.extend(["-t", duration_str])
                ext_args["ffmpeg"] = ffmpeg_out_args
                options["external_downloader_args"] = ext_args

        wants_audio = (
            self.config.audio_only
            or self.config.quality.strip().lower() in {"audio", "audio-only"}
        )

        # Auto-detect or transparently bootstrap FFmpeg if missing
        ffmpeg_bin = find_ffmpeg()
        if not ffmpeg_bin:
            ffmpeg_bin = ensure_ffmpeg(auto_download=True)

        has_ffmpeg = ffmpeg_bin is not None
        if has_ffmpeg:
            options["ffmpeg_location"] = str(ffmpeg_bin.parent)

        if wants_audio:
            options["format"] = "bestaudio/best"
            if has_ffmpeg:
                if self.config.audio_format != "best":
                    postprocessors.append(
                        {
                            "key": "FFmpegExtractAudio",
                            "preferredcodec": self.config.audio_format,
                            "preferredquality": self.config.audio_quality,
                        }
                    )
            else:
                LOGGER.info("FFmpeg not detected; saving original audio stream in native format.")

        elif "+" in format_selector:
            if has_ffmpeg:
                options["format"] = format_selector
            else:
                LOGGER.info("FFmpeg not detected; downloading best pre-merged video+audio stream.")
                options["format"] = "best[acodec!=none][vcodec!=none]/best"

        # EBU R128 (-14 LUFS) audio loudness normalization
        if getattr(self.config, "normalize_audio", False) and has_ffmpeg:
            pp_args = dict(options.get("postprocessor_args") or {})
            ff_args = list(pp_args.get("ffmpeg") or [])
            ff_args.extend(["-af", "loudnorm=I=-14:TP=-1.5:LRA=11"])
            pp_args["ffmpeg"] = ff_args
            options["postprocessor_args"] = pp_args

        # Metadata embedding
        if self.config.embed_metadata:
            if has_ffmpeg:
                postprocessors.append(
                    {
                        "key": "FFmpegMetadata",
                        "add_metadata": True,
                        "add_chapters": True,
                    }
                )
            else:
                LOGGER.info("FFmpeg not detected; preserving metadata as companion JSON file.")
                self.config.no_metadata = False

        # Thumbnail embedding
        if self.config.embed_thumbnail:
            if has_ffmpeg:
                postprocessors.append(
                    {
                        "key": "EmbedThumbnail",
                        "already_have_thumbnail": False,
                    }
                )
            else:
                LOGGER.info("FFmpeg not detected; saving standalone thumbnail image.")
                options["writethumbnail"] = True

        # Subtitles configuration
        if self.config.write_subs or self.config.embed_subs or self.config.auto_subs:
            options["writesubtitles"] = self.config.write_subs or self.config.embed_subs
            if self.config.auto_subs:
                options["writeautomaticsub"] = True

            if self.config.sub_langs:
                options["subtitleslangs"] = [
                    lang.strip()
                    for lang in self.config.sub_langs.split(",")
                    if lang.strip()
                ]
            else:
                options["subtitleslangs"] = ["all", "-live_chat"]

            if self.config.embed_subs:
                if has_ffmpeg:
                    postprocessors.append(
                        {
                            "key": "FFmpegEmbedSubtitle",
                        }
                    )
                else:
                    LOGGER.info("FFmpeg not detected; saving external subtitle file.")
                    options["writesubtitles"] = True

        # Video remuxing
        if self.config.remux_video and not wants_audio:
            if has_ffmpeg:
                postprocessors.append(
                    {
                        "key": "FFmpegVideoRemuxer",
                        "preferedformat": self.config.remux_video,
                    }
                )
            else:
                LOGGER.info("FFmpeg not detected; preserving original container format.")

        # Chapter splitting
        if self.config.split_chapters:
            if has_ffmpeg:
                postprocessors.append(
                    {
                        "key": "FFmpegSplitChapters",
                    }
                )
            else:
                LOGGER.info("FFmpeg not detected; skipping chapter splitting.")

        # SponsorBlock removal or chapter marking
        if self.config.sponsorblock_remove:
            categories = [
                c.strip()
                for c in self.config.sponsorblock_remove.split(",")
                if c.strip()
            ]
            postprocessors.append(
                {
                    "key": "SponsorBlock",
                    "categories": set(categories),
                    "when": "after_filter",
                }
            )
            postprocessors.append(
                {
                    "key": "ModifyChapters",
                    "remove_sponsor_segments": set(categories),
                }
            )
        elif getattr(self.config, "sponsorblock_mark", None):
            categories = [
                c.strip()
                for c in self.config.sponsorblock_mark.split(",")
                if c.strip()
            ]
            postprocessors.append(
                {
                    "key": "SponsorBlock",
                    "categories": set(categories),
                    "when": "after_filter",
                }
            )
            postprocessors.append(
                {
                    "key": "ModifyChapters",
                    "sponsor_sponsor_segments": set(categories),
                }
            )

        if postprocessors:
            options["postprocessors"] = postprocessors

        if extra:
            options.update(extra)

        LOGGER.info(
            "Downloading URL=%s format=%s",
            url,
            format_selector,
        )

        try:
            with self.yt_dlp.YoutubeDL(options) as ydl:
                info = ydl.extract_info(url, download=True)

            if not isinstance(info, dict):
                raise DownloadError("yt-dlp did not return download metadata.")

            return info

        except self.yt_dlp.utils.DownloadError as exc:
            if platform != Platform.YOUTUBE and "impersonate" not in options and self._is_forbidden_or_tls_error(exc):
                impersonate_target = self.get_chrome_impersonate_target()
                if impersonate_target is not None:
                    LOGGER.info("Retrying download with Chrome TLS impersonation after 403/forbidden...")
                    imp_options = dict(options)
                    imp_options["impersonate"] = impersonate_target
                    imp_options["logger"] = YTDLPLogger(self.config)
                    try:
                        with self.yt_dlp.YoutubeDL(imp_options) as ydl:
                            info = ydl.extract_info(url, download=True)
                        if isinstance(info, dict):
                            return info
                    except self.yt_dlp.utils.DownloadError as imp_exc:
                        exc = imp_exc
            raise DownloadError(clean_error_message(str(exc))) from exc
        except Exception as exc:
            LOGGER.exception("Unexpected download failure.")
            raise DownloadError(clean_error_message(str(exc))) from exc
