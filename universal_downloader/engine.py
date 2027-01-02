"""Download engine orchestration, output template selection, retries, and lifecycle management."""

from __future__ import annotations

import logging
from pathlib import Path
import random
import re
import tempfile
import time
from typing import Any, Optional

from universal_downloader.console import info, warning
from universal_downloader.exceptions import (
    DependencyError,
    DownloadError,
    ExtractionError,
    ProfileError,
    UnsupportedPlatformError,
)
from universal_downloader.extractor import YTDLPExtractor
from universal_downloader.formats import quality_to_selector
from universal_downloader.history import get_db_path, record_download
from universal_downloader.integrity import (
    compute_sha256,
    detect_clipboard_checksum,
    is_html_or_challenge,
    probe_remote_checksum_sidecar,
    verify_anti_html_guard,
    verify_file_checksum,
    verify_media_integrity,
    write_sha256_sidecar,
)
from universal_downloader.logging_utils import (
    TIKTOK_INTERNAL_RETRIES,
    TIKTOK_RETRY_DELAYS,
    clean_error_message,
    is_non_retryable_error,
    is_tiktok_rehydration_error,
)
from universal_downloader.models import (
    AppConfig,
    ContentType,
    DetectedTarget,
    DownloadResult,
    Platform,
)
from universal_downloader.notify import send_notification
from universal_downloader.paths import get_default_download_dir
from universal_downloader.profile import (
    ProfilePhotoResolver,
    extract_username_from_profile_url,
    resolve_profile_input,
)
from universal_downloader.progress import ProgressRenderer, emit_json_event
from universal_downloader.utils.fs import (
    ensure_inside_directory,
    platform_directory,
    rename_with_clean_title,
    write_metadata_file,
)
from universal_downloader.utils.net import detect_platform, detect_target

LOGGER = logging.getLogger("universal_downloader")


class DownloadEngine:
    def __init__(self, config: AppConfig) -> None:
        self.config = config
        self.extractor = YTDLPExtractor(config)
        self.profile_resolver = ProfilePhotoResolver(config, self.extractor)

    def choose_output_template(self, target: DetectedTarget) -> str:
        organize = (getattr(self.config, "organize", "platform") or "platform").strip().lower()

        def _base_for(root: Path) -> Path:
            if organize == "none":
                return root
            return root / platform_directory(target.platform)

        try:
            base = _base_for(self.config.output_dir)
            base.mkdir(parents=True, exist_ok=True)
        except (PermissionError, OSError):
            LOGGER.warning(
                "Configured output directory '%s' is not writable; falling back to Downloads folder",
                self.config.output_dir,
            )
            self.config.output_dir = get_default_download_dir()
            try:
                base = _base_for(self.config.output_dir)
                base.mkdir(parents=True, exist_ok=True)
            except (PermissionError, OSError):
                temp_dir = Path(tempfile.gettempdir()) / "UniversalDownloader" / "downloads"
                temp_dir.mkdir(parents=True, exist_ok=True)
                self.config.output_dir = temp_dir
                base = _base_for(temp_dir)
                base.mkdir(parents=True, exist_ok=True)

        if organize == "uploader":
            routed_base = base / "%(uploader,channel,uploader_id|Unknown)s"
        elif organize == "date":
            routed_base = base / "%(upload_date>%Y-%m|Undated)s"
        else:
            routed_base = base

        if self.config.output_template:
            # If the template is already an absolute path, respect it; otherwise nest in routed_base
            tmpl = self.config.output_template
            if not tmpl.startswith(("/", "\\")) and ":" not in tmpl[:2]:
                return str(routed_base / tmpl)
            return tmpl

        sec_suffix = ""
        sec_spec = getattr(self.config, "section", None) or getattr(self.config, "download_sections", None)
        if sec_spec:
            try:
                from universal_downloader.section import VideoSection
                sec = VideoSection.parse(sec_spec)
                sec_suffix = sec.file_suffix()
            except Exception:
                pass

        if target.content_type == ContentType.PLAYLIST:
            return str(routed_base / "%(playlist_title)s" / f"%(playlist_index)02d - %(title).150B{sec_suffix} [%(id)s].%(ext)s")

        if self.config.audio_only:
            if organize == "uploader":
                return str(routed_base / f"%(title).150B{sec_suffix}.%(ext)s")
            return str(routed_base / f"%(uploader)s - %(title).150B{sec_suffix}.%(ext)s")

        if organize == "uploader":
            return str(routed_base / f"%(title).150B{sec_suffix} [%(id)s].%(ext)s")
        return str(routed_base / f"%(uploader)s - %(title).150B{sec_suffix} [%(id)s].%(ext)s")

    def inspect(
        self,
        url: str,
        platform: Platform = Platform.UNKNOWN,
        flat_playlist: bool = False,
        playlist_items: Optional[str] = None,
    ) -> dict[str, Any]:
        if platform == Platform.UNKNOWN:
            platform = detect_platform(url)

        # Fast inspection for TikTok without cookies to avoid Cloudflare/Akamai bot detection & timeouts
        if (platform == Platform.TIKTOK or "tiktok.com" in url.lower()) and not getattr(self.config, "cookies_file", None) and not getattr(self.config, "cookies_from_browser", None):
            fb = self._fallback_tiktok_inspect(url)
            if fb:
                return fb

        max_attempts = 4 if platform == Platform.YOUTUBE else 1
        last_exc: Optional[Exception] = None

        for attempt in range(1, max_attempts + 1):
            extra_opts: dict[str, Any] = {
                "skip_download": True,
                "ignoreerrors": True,
                **self.extractor.platform_extra_options(platform, attempt=attempt),
            }
            if flat_playlist:
                extra_opts["extract_flat"] = "in_playlist"
            if playlist_items:
                extra_opts["playlist_items"] = playlist_items
            try:
                return self.extractor.extract_info(
                    url,
                    download=False,
                    extra=extra_opts,
                    platform=platform,
                )
            except Exception as exc:
                last_exc = exc
                if platform == Platform.TIKTOK or "tiktok.com" in url.lower():
                    fb = self._fallback_tiktok_inspect(url)
                    if fb:
                        return fb
                if platform == Platform.UNKNOWN and self._is_generic_recoverable_error(str(exc)):
                    fb_generic = self._fallback_generic_inspect(url)
                    if fb_generic:
                        return fb_generic
                if platform != Platform.YOUTUBE or attempt >= max_attempts:
                    raise
                lowered = str(exc).lower()
                if any(
                    marker in lowered
                    for marker in ("video unavailable", "private video", "unsupported url", "copyright")
                ):
                    raise
                LOGGER.info(
                    "YouTube inspection attempt %d failed (%s); rotating player client...",
                    attempt,
                    exc,
                )

        if last_exc:
            raise last_exc
        raise ExtractionError("The extractor returned no usable metadata.")

    @staticmethod
    def _fallback_tiktok_inspect(url: str) -> Optional[dict[str, Any]]:
        clean_url = url.split("?")[0].strip()
        import ssl
        ssl_ctx = None
        try:
            import certifi
            ssl_ctx = ssl.create_default_context(cafile=certifi.where())
        except Exception:
            try:
                ssl_ctx = ssl._create_unverified_context()
            except Exception:
                ssl_ctx = None

        # 1. TikWM lookup (faster & provides direct play links)
        try:
            import urllib.request
            import urllib.parse
            import json as _json
            import html as _html
            api_url = f"https://www.tikwm.com/api/?url={urllib.parse.quote(clean_url)}"
            req = urllib.request.Request(
                api_url,
                headers={"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"},
            )
            try:
                r = urllib.request.urlopen(req, timeout=5, context=ssl_ctx)
            except Exception:
                r = urllib.request.urlopen(req, timeout=5, context=ssl._create_unverified_context() if hasattr(ssl, "_create_unverified_context") else None)
            with r:
                res = _json.loads(r.read().decode("utf-8"))
                d = res.get("data")
                if res.get("code") == 0 and isinstance(d, dict):
                    author = (d.get("author") or {}).get("nickname") or "TikTok Creator"
                    raw_title = d.get("title") or f"TikTok Video by {author}"
                    desc = _html.unescape(raw_title)
                    cover = d.get("cover")
                    dl_url = d.get("play")
                    duration = d.get("duration")
                    formats = [
                        {
                            "format_id": "best",
                            "ext": "mp4",
                            "resolution": "1080p",
                            "vcodec": "h264",
                            "acodec": "aac",
                            "format_note": "Best (HD No Watermark)",
                            "url": dl_url,
                        }
                    ] if dl_url else []
                    return {
                        "id": str(d.get("id") or ""),
                        "title": desc,
                        "uploader": author,
                        "channel": author,
                        "creator": author,
                        "description": desc,
                        "thumbnail": cover,
                        "duration": duration,
                        "duration_string": f"{duration}s" if duration else None,
                        "view_count": d.get("play_count"),
                        "like_count": d.get("digg_count"),
                        "formats": formats,
                        "webpage_url": clean_url,
                        "extractor": "tiktok",
                        "extractor_key": "TikTok",
                        "_fallback_download_url": dl_url,
                    }
        except Exception as e:
            LOGGER.debug("TikWM fallback inspect failed: %s", e)

        # 2. TikMate lookup
        try:
            import urllib.request
            import urllib.parse
            import json as _json
            import html as _html
            data = urllib.parse.urlencode({"url": clean_url}).encode()
            req = urllib.request.Request(
                "https://api.tikmate.app/api/lookup",
                data=data,
                headers={"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"},
            )
            try:
                r = urllib.request.urlopen(req, timeout=6, context=ssl_ctx)
            except Exception:
                r = urllib.request.urlopen(req, timeout=6, context=ssl._create_unverified_context() if hasattr(ssl, "_create_unverified_context") else None)
            with r:
                res = _json.loads(r.read().decode("utf-8"))
                if res.get("success"):
                    author = res.get("author_name") or res.get("author_id") or "TikTok Creator"
                    raw_title = res.get("desc") or f"TikTok Video by {author}"
                    desc = _html.unescape(raw_title)
                    cover = res.get("cover") or res.get("dynamic_cover")
                    token = res.get("token")
                    vid_id = str(res.get("id") or "")
                    dl_url = f"https://tikmate.app/download/{token}/{vid_id}.mp4" if token and vid_id else None
                    formats = [
                        {
                            "format_id": "best",
                            "ext": "mp4",
                            "resolution": "1080p",
                            "vcodec": "h264",
                            "acodec": "aac",
                            "format_note": "Best (HD No Watermark)",
                            "url": dl_url,
                        }
                    ] if dl_url else []
                    return {
                        "id": vid_id,
                        "title": desc,
                        "uploader": author,
                        "channel": author,
                        "creator": author,
                        "description": desc,
                        "thumbnail": cover,
                        "duration": None,
                        "duration_string": None,
                        "view_count": res.get("like_count"),
                        "like_count": res.get("like_count"),
                        "comment_count": res.get("comment_count"),
                        "formats": formats,
                        "webpage_url": clean_url,
                        "extractor": "tiktok",
                        "extractor_key": "TikTok",
                        "_fallback_download_url": dl_url,
                    }
        except Exception as e:
            LOGGER.debug("TikMate fallback inspect failed: %s", e)

        return None

    @staticmethod
    def _fallback_facebook_inspect(url: str) -> Optional[dict[str, Any]]:
        clean_url = url.split("?")[0].strip()
        import ssl
        ssl_ctx = None
        try:
            import certifi
            ssl_ctx = ssl.create_default_context(cafile=certifi.where())
        except Exception:
            try:
                ssl_ctx = ssl._create_unverified_context()
            except Exception:
                ssl_ctx = None

        try:
            import urllib.request
            import re
            import html as _html
            req = urllib.request.Request(
                clean_url,
                headers={
                    "User-Agent": "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)",
                    "Accept": "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
                    "Accept-Language": "en-US,en;q=0.9",
                },
            )
            try:
                r = urllib.request.urlopen(req, timeout=6, context=ssl_ctx)
            except Exception:
                r = urllib.request.urlopen(req, timeout=6, context=ssl._create_unverified_context() if hasattr(ssl, "_create_unverified_context") else None)
            with r:
                raw = r.read().decode("utf-8", errors="ignore")
                title_m = re.search(r'property="og:title"\s+content="([^"]+)"', raw)
                desc_m = re.search(r'property="og:description"\s+content="([^"]+)"', raw)
                img_m = re.search(r'property="og:image"\s+content="([^"]+)"', raw)
                if title_m or img_m:
                    title = _html.unescape(title_m.group(1)) if title_m else ""
                    # Ignore Facebook login/error walls
                    lowered_title = title.lower()
                    if lowered_title.startswith("log in") or lowered_title.startswith("sign up") or lowered_title.startswith("login"):
                        title = ""

                    desc = _html.unescape(desc_m.group(1)) if desc_m else ""
                    cover = _html.unescape(img_m.group(1)) if img_m else None
                    if cover and "lookaside.fbsbx.com/lookaside/crawler" in cover.lower():
                        cover = None
                    if not title and not cover:
                        return None

                    author = "Facebook Creator"
                    if "|" in title:
                        parts = title.split("|")
                        last_p = parts[-1].strip()
                        if last_p and len(last_p) < 60:
                            author = last_p
                    return {
                        "id": clean_url.rstrip("/").split("/")[-1],
                        "title": title or f"Facebook Video by {author}",
                        "uploader": author,
                        "channel": author,
                        "creator": author,
                        "description": desc,
                        "thumbnail": cover,
                        "duration": None,
                        "duration_string": None,
                        "view_count": None,
                        "formats": [
                            {
                                "format_id": "best",
                                "ext": "mp4",
                                "resolution": "1080p",
                                "vcodec": "h264",
                                "acodec": "aac",
                                "format_note": "Best (HD)",
                            }
                        ],
                        "webpage_url": clean_url,
                        "extractor": "facebook",
                        "extractor_key": "Facebook",
                    }
        except Exception as e:
            LOGGER.debug("Facebook OpenGraph fallback inspect failed: %s", e)
        return None

    @staticmethod
    def _fallback_youtube_oembed(url: str) -> Optional[dict[str, Any]]:
        """Query YouTube oEmbed metadata over Chrome/IPv4-resilient transport when full extraction fails."""
        import json as _json
        import urllib.parse

        oembed_url = f"https://www.youtube.com/oembed?url={urllib.parse.quote(url, safe='')}&format=json"
        try:
            from curl_cffi import CurlOpt, requests as curl_requests

            for opts in (None, {CurlOpt.IPRESOLVE: 1}):
                try:
                    kwargs: dict[str, Any] = {"impersonate": "chrome", "timeout": 8}
                    if opts is not None:
                        kwargs["curl_options"] = opts
                    resp = curl_requests.get(oembed_url, **kwargs)
                    if resp.status_code == 200:
                        data = resp.json()
                        if isinstance(data, dict) and data.get("title"):
                            return {
                                "title": data.get("title"),
                                "uploader": data.get("author_name") or "YouTube",
                                "thumbnail": data.get("thumbnail_url"),
                                "description": "",
                            }
                except Exception:
                    continue
        except Exception:
            pass

        try:
            import urllib.request

            req = urllib.request.Request(
                oembed_url,
                headers={"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"},
            )
            with urllib.request.urlopen(req, timeout=8) as r:
                data = _json.loads(r.read().decode("utf-8", errors="replace"))
            if isinstance(data, dict) and data.get("title"):
                return {
                    "title": data.get("title"),
                    "uploader": data.get("author_name") or "YouTube",
                    "thumbnail": data.get("thumbnail_url"),
                    "description": "",
                }
        except Exception as e:
            LOGGER.debug("YouTube oEmbed fallback failed: %s", e)
        return None

    @staticmethod
    def _is_generic_recoverable_error(message: str) -> bool:
        lowered = clean_error_message(message).lower()
        if any(marker in lowered for marker in ("captcha", "human verification", "login required", "sign in to view")):
            return False
        return any(
            marker in lowered
            for marker in (
                "http error 403",
                "403: forbidden",
                "unsupported url",
                "unable to extract webpage",
                "unable to download webpage",
                "no video formats found",
                "no usable metadata",
            )
        )

    @staticmethod
    def _build_referer_headers(referer: Optional[str]) -> dict[str, str]:
        headers: dict[str, str] = {}
        if referer:
            headers["Referer"] = referer
            import urllib.parse
            parsed = urllib.parse.urlparse(referer)
            if parsed.scheme and parsed.netloc:
                headers["Origin"] = f"{parsed.scheme}://{parsed.netloc}"
        return headers

    def _fallback_generic_inspect(self, url: str) -> Optional[dict[str, Any]]:
        try:
            from universal_downloader.sniffer import resolve_embedded_media_recursive
            resolved = resolve_embedded_media_recursive(
                url,
                max_depth=3,
                timeout=min(20, max(10, int(self.config.timeout or 20))),
            )
        except ExtractionError as exc:
            if "captcha" in str(exc).lower() or "verification" in str(exc).lower():
                raise
            return None
        except Exception as exc:
            LOGGER.debug("Generic embed inspect fallback skipped: %s", exc)
            return None

        if not resolved.media:
            return None

        best = resolved.media[0]
        extra: dict[str, Any] = {
            "skip_download": True,
            "ignoreerrors": True,
        }
        headers = self._build_referer_headers(best.referer or resolved.referer)
        if headers:
            extra["http_headers"] = headers
        impersonate_target = self.extractor.get_chrome_impersonate_target()
        if impersonate_target is not None:
            extra["impersonate"] = impersonate_target

        import urllib.parse
        host = urllib.parse.urlparse(url).netloc or "media"
        try:
            stream_info = self.extractor.extract_info(
                best.url,
                download=False,
                extra=extra,
                platform=Platform.UNKNOWN,
            )
            if isinstance(stream_info, dict) and (stream_info.get("formats") or stream_info.get("url")):
                enriched = dict(stream_info)
                if resolved.title and (
                    not enriched.get("title")
                    or str(enriched.get("title")).strip().lower() in {"master", "index", "playlist", "video"}
                ):
                    enriched["title"] = resolved.title
                if not enriched.get("uploader"):
                    enriched["uploader"] = host
                if resolved.thumbnail and not enriched.get("thumbnail"):
                    enriched["thumbnail"] = resolved.thumbnail
                enriched["webpage_url"] = url
                enriched["_fallback_stream_url"] = best.url
                enriched["_fallback_referer"] = best.referer or resolved.referer
                return enriched
        except Exception as exc:
            LOGGER.debug("Stream format probing via embed URL failed (%s); returning direct sniffed format.", exc)

        ext = "mp3" if best.media_type == "audio" else "mp4"
        return {
            "title": resolved.title or host,
            "uploader": host,
            "thumbnail": resolved.thumbnail,
            "webpage_url": url,
            "extractor": "generic_embed",
            "extractor_key": "GenericEmbed",
            "_fallback_stream_url": best.url,
            "_fallback_referer": best.referer or resolved.referer,
            "formats": [
                {
                    "format_id": f"embed_{best.media_type}",
                    "ext": ext,
                    "url": best.url,
                    "format_note": f"Discovered {best.media_type.upper()} stream",
                    "vcodec": "none" if best.media_type == "audio" else "h264",
                    "acodec": "aac",
                }
            ],
        }

    def _fallback_generic_download(
        self,
        target: DetectedTarget,
        output_template: str,
        selector: str,
        progress: ProgressRenderer,
        attempt: int,
    ) -> dict[str, Any]:
        from universal_downloader.sniffer import resolve_embedded_media_recursive

        if self.config.json_stream:
            emit_json_event(
                "stage",
                {"stage": "extracting", "message": "Scanning embedded player for direct media stream..."},
            )

        resolved = resolve_embedded_media_recursive(
            target.normalized_url,
            max_depth=3,
            timeout=max(15, int(self.config.timeout or 20)),
        )
        if not resolved.media:
            raise DownloadError("Could not discover playable video/audio streams from embedded players.")

        last_err: Optional[Exception] = None
        for candidate in resolved.media[:4]:
            referer = candidate.referer or resolved.referer
            extra: dict[str, Any] = {}
            headers = self._build_referer_headers(referer)
            if headers:
                extra["http_headers"] = headers
            impersonate_target = self.extractor.get_chrome_impersonate_target()
            if impersonate_target is not None:
                extra["impersonate"] = impersonate_target

            import hashlib
            import urllib.parse

            parsed_target = urllib.parse.urlparse(target.normalized_url)
            safe_host = re.sub(r'[\\/*?:"<>|]', "_", (parsed_target.netloc or "media")).strip().replace("%", "%%")
            query_params = urllib.parse.parse_qs(parsed_target.query)
            raw_id = None
            for key in ("vid", "id", "v", "watch", "file"):
                vals = query_params.get(key)
                if vals and vals[0].strip():
                    raw_id = vals[0].strip()
                    break
            if not raw_id:
                leaf = Path(parsed_target.path).stem.strip()
                raw_id = leaf if (leaf and leaf.lower() not in {"play", "watch", "embed", "index"}) else hashlib.sha1(
                    target.normalized_url.encode("utf-8")
                ).hexdigest()[:10]
            safe_id = re.sub(r'[\\/*?:"<>|]', "_", raw_id)[:40].replace("%", "%%")
            safe_title = re.sub(r'[\\/*?:"<>|]', "_", (resolved.title or "")).strip().replace("%", "%%")

            custom_outtmpl = output_template
            if safe_host and "%(uploader)s" in custom_outtmpl:
                custom_outtmpl = custom_outtmpl.replace("%(uploader)s", safe_host)
            if safe_title and "%(title)" in custom_outtmpl:
                custom_outtmpl = custom_outtmpl.replace("%(title).150B", safe_title[:150]).replace("%(title)s", safe_title[:150])
            if safe_id and "%(id)s" in custom_outtmpl:
                custom_outtmpl = custom_outtmpl.replace("%(id)s", safe_id)

            progress.reset()
            try:
                info = self.extractor.download(
                    candidate.url,
                    custom_outtmpl,
                    selector,
                    progress,
                    platform=Platform.UNKNOWN,
                    attempt=attempt,
                    is_playlist=False,
                    extra=extra,
                )
                if resolved.title and (
                    not info.get("title")
                    or str(info.get("title")).strip().lower() in {"master", "index", "playlist", "video"}
                ):
                    info["title"] = resolved.title
                if resolved.thumbnail and not info.get("thumbnail"):
                    info["thumbnail"] = resolved.thumbnail
                info["webpage_url"] = target.normalized_url
                return info
            except Exception as exc:
                last_err = exc
                LOGGER.debug("Discovered stream candidate %s failed (%s); trying next if available.", candidate.url, exc)

        if last_err:
            raise last_err
        raise DownloadError("All discovered embedded media streams failed to download.")

    def download_once(self, target: DetectedTarget, attempt: int = 1) -> DownloadResult:
        if getattr(self.config, "refresh_url", None):
            LOGGER.info("Applying refreshed download URL: %s -> %s", target.normalized_url, self.config.refresh_url)
            target.normalized_url = self.config.refresh_url

        if target.platform == Platform.TORRENT or target.content_type == ContentType.TORRENT:
            from universal_downloader.torrent import download_torrent
            return download_torrent(
                target.normalized_url,
                self.config.output_dir,
                limit_rate=self.config.limit_rate,
            )

        if target.platform == Platform.WHATSAPP:
            raise UnsupportedPlatformError(
                "WhatsApp is not implemented as a private-client downloader. "
                "No private chat or session circumvention is attempted."
            )

        if target.platform == Platform.UNKNOWN:
            if not self.config.json_output and not self.config.json_stream:
                warning("Unknown domain; attempting generic extraction.", self.config)
            else:
                LOGGER.debug("Unknown domain; attempting generic extraction.")

        if target.content_type == ContentType.PROFILE:
            if target.platform in {
                Platform.FACEBOOK,
                Platform.INSTAGRAM,
                Platform.TWITTER,
                Platform.THREADS,
                Platform.SNAPCHAT,
            }:
                saved_profile = self.download_profile(target.normalized_url)
                filesize = saved_profile.stat().st_size if saved_profile.exists() else 0
                return DownloadResult(
                    success=True,
                    url=target.normalized_url,
                    files=[saved_profile],
                    metadata={
                        "title": f"Profile Picture: {saved_profile.name}",
                        "uploader": "Profile Picture",
                        "platform": target.platform.value,
                        "content_type": "profile",
                        "filesize": filesize,
                        "format_id": "image",
                        "thumbnail": str(saved_profile) if saved_profile.exists() else "",
                    },
                )
            if not self.config.json_output:
                warning(
                    "This appears to be a profile URL. Use --profile for profile-picture mode.",
                    self.config,
                )

        # Dry-run mode: extract metadata only and report
        if self.config.dry_run:
            info_data = self.inspect(target.normalized_url, platform=target.platform)
            if not self.config.json_output:
                info(f"[Dry-run] Title: {info_data.get('title') or 'unknown'}", self.config)
                info(f"[Dry-run] Uploader: {info_data.get('uploader') or 'unknown'}", self.config)
                info(f"[Dry-run] Simulated download for {target.normalized_url}", self.config)
            return DownloadResult(
                success=True,
                url=target.normalized_url,
                files=[],
                metadata=info_data,
            )

        output_template = self.choose_output_template(target)
        selector = quality_to_selector(self.config.quality, self.config.audio_only, self.config.prefer_codec)
        progress = ProgressRenderer(self.config)

        try:
            downloaded_info = self._download_media(
                target,
                output_template,
                selector,
                progress,
                attempt=attempt,
            )
        except (DownloadError, ExtractionError) as exc:
            lowered_dl_err = str(exc).lower()
            is_format_or_sig_err = (
                "requested format is not available" in lowered_dl_err
                or "signature solving failed" in lowered_dl_err
                or "formats may be missing" in lowered_dl_err
            )
            fallback_selector = (
                "bestaudio/best"
                if (self.config.audio_only or self.config.quality.strip().lower() in {"audio", "audio-only"})
                else "bestvideo*+bestaudio/best[ext=mp4]/best/best*"
            )
            if target.platform == Platform.YOUTUBE and is_format_or_sig_err and selector != fallback_selector:
                LOGGER.info(
                    "Format/signature error with selector '%s' on YouTube; retrying with universal fallback selector and alternate client...",
                    selector,
                )
                progress.reset()
                downloaded_info = self._download_media(
                    target,
                    output_template,
                    fallback_selector,
                    progress,
                    attempt=max(attempt + 1, 2),
                )
            else:
                raise

        files_and_info: list[tuple[Path, dict[str, Any]]] = []

        # Check if downloaded media is a playlist / collection
        is_playlist = (
            downloaded_info.get("_type") in ("playlist", "multi_video")
            or "entries" in downloaded_info
        )

        if is_playlist:
            raw_entries = downloaded_info.get("entries") or []
            entries = [e for e in raw_entries if isinstance(e, dict)]
            for entry in entries:
                entry_files: list[str] = []
                reqs = entry.get("requested_downloads")
                if isinstance(reqs, list):
                    for req in reqs:
                        if isinstance(req, dict) and req.get("filepath"):
                            entry_files.append(req["filepath"])
                if entry.get("_filename"):
                    entry_files.append(entry["_filename"])

                for fpath in entry_files:
                    path_obj = Path(fpath)
                    if path_obj.exists():
                        files_and_info.append((path_obj.resolve(), entry))

        else:
            # Single item extraction
            single_paths: list[str] = []
            requested = downloaded_info.get("requested_downloads")
            if isinstance(requested, list):
                for item in requested:
                    if isinstance(item, dict) and item.get("filepath"):
                        single_paths.append(item["filepath"])

            if downloaded_info.get("_filename"):
                single_paths.append(downloaded_info["_filename"])

            for fpath in single_paths:
                path_obj = Path(fpath)
                if path_obj.exists():
                    files_and_info.append((path_obj.resolve(), downloaded_info))

        # Fallback to inspecting output directory if yt-dlp did not report filenames
        if not files_and_info:
            output_dir = self.config.output_dir / platform_directory(target.platform)
            if output_dir.exists():
                candidates = sorted(
                    (
                        path
                        for path in output_dir.rglob("*")
                        if path.is_file()
                        and not path.name.endswith(".json")
                        and not path.name.endswith(".part")
                        and not path.name.endswith(".ytdl")
                    ),
                    key=lambda path: path.stat().st_mtime,
                    reverse=True,
                )
                if candidates:
                    files_and_info.append((candidates[0].resolve(), downloaded_info))

        if not files_and_info:
            raise DownloadError(
                "yt-dlp reported success but output files could not be located on disk."
            )

        unique_files: list[Path] = []
        seen: set[str] = set()

        for path, info_dict in files_and_info:
            key = str(path)
            if key in seen:
                continue
            seen.add(key)

            # Security boundary verification
            ensure_inside_directory(self.config.output_dir, path)

            if getattr(self.config, "clean_filenames", False):
                path = rename_with_clean_title(path, info_dict.get("title"))
                ensure_inside_directory(self.config.output_dir, path)

            # Anti-HTML paywall & False-200 check
            ok_guard, guard_reason = verify_anti_html_guard(path)
            if not ok_guard:
                raise DownloadError(f"Anti-HTML guard failed for '{path.name}': {guard_reason}")

            if getattr(self.config, "verify_integrity", False):
                ok_integrity, reason = verify_media_integrity(path)
                if not ok_integrity:
                    raise DownloadError(f"Media integrity check failed for '{path.name}': {reason}")

            if getattr(self.config, "write_checksum", False):
                digest = compute_sha256(path)
                write_sha256_sidecar(path, digest=digest)
                info_dict["sha256"] = digest
                downloaded_info["sha256"] = digest

            if getattr(self.config, "checksum", None) or getattr(self.config, "auto_checksum", False):
                expected_hash = getattr(self.config, "checksum", None)
                algo = None
                if not expected_hash and getattr(self.config, "auto_checksum", False):
                    sidecar_res = probe_remote_checksum_sidecar(target.normalized_url, path.name)
                    if sidecar_res:
                        expected_hash, algo = sidecar_res
                        LOGGER.info("Discovered remote checksum sidecar (%s): %s", algo, expected_hash)
                    else:
                        clip_res = detect_clipboard_checksum()
                        if clip_res:
                            expected_hash, algo = clip_res
                            LOGGER.info("Detected checksum in clipboard (%s): %s", algo, expected_hash)

                if expected_hash:
                    matches, computed, deduced_algo = verify_file_checksum(path, expected_hash, algo)
                    if matches:
                        LOGGER.info("[CHECKSUM VERIFIED] %s matched %s digest: %s", path.name, deduced_algo.upper(), computed)
                        if not self.config.json_output:
                            info(f"[Checksum] VERIFIED: {deduced_algo.upper()} matched ({computed[:16]}...)", self.config)
                    else:
                        LOGGER.warning("[CHECKSUM MISMATCH] %s failed %s validation! Expected %s, got %s", path.name, deduced_algo.upper(), expected_hash, computed)
                        if not self.config.json_output:
                            warning(f"[Checksum] MISMATCH: Expected {expected_hash[:16]}..., computed {computed[:16]}...", self.config)

            if getattr(self.config, "shrink_to", None):
                try:
                    from universal_downloader.shrink import shrink_media
                    path = shrink_media(path, self.config.shrink_to)
                except Exception as exc:
                    LOGGER.warning("Media shrink failed: %s", exc)

            unique_files.append(path)

            should_keep = getattr(self.config, "keep_metadata", None)
            if should_keep is None:
                should_keep = getattr(self.config, "write_metadata", True) and not getattr(self.config, "delete_metadata", False)
            elif getattr(self.config, "delete_metadata", False):
                should_keep = False

            if should_keep:
                write_metadata_file(path, info_dict, target.normalized_url)
            else:
                for sidecar in [
                    path.with_suffix(path.suffix + ".json"),
                    path.with_suffix(".json"),
                    path.with_suffix(".info.json"),
                ]:
                    if sidecar.exists() and sidecar.is_file():
                        try:
                            sidecar.unlink()
                        except OSError as e:
                            LOGGER.debug("Could not delete metadata file %s: %s", sidecar, e)

        if (getattr(self.config, "bundle_zip", False) or getattr(self.config, "zip_output", None)) and unique_files:
            try:
                from universal_downloader.converter import pack_to_zip
                zip_target = Path(self.config.zip_output) if getattr(self.config, "zip_output", None) else unique_files[0].with_suffix(".zip")
                pack_to_zip(unique_files, zip_target)
                unique_files.append(zip_target)
            except Exception as exc:
                LOGGER.warning("ZIP bundling failed: %s", exc)

        return DownloadResult(
            success=True,
            url=target.normalized_url,
            files=unique_files,
            metadata=downloaded_info,
        )

    def _download_media(
        self,
        target: DetectedTarget,
        output_template: str,
        selector: str,
        progress: ProgressRenderer,
        attempt: int = 1,
    ) -> dict[str, Any]:
        if self.config.json_stream:
            emit_json_event(
                "stage",
                {"stage": "extracting", "message": "Extracting media streams and stream metadata..."},
            )

        if target.platform != Platform.TIKTOK:
            try:
                return self.extractor.download(
                    target.normalized_url,
                    output_template,
                    selector,
                    progress,
                    platform=target.platform,
                    attempt=attempt,
                    is_playlist=(target.content_type == ContentType.PLAYLIST),
                )
            except (DownloadError, ExtractionError) as exc:
                if target.platform == Platform.UNKNOWN and self._is_generic_recoverable_error(str(exc)):
                    LOGGER.info("Generic webpage extraction hit %s; trying embedded-player stream resolution...", exc)
                    try:
                        return self._fallback_generic_download(
                            target,
                            output_template,
                            selector,
                            progress,
                            attempt=attempt,
                        )
                    except ExtractionError as fb_exc:
                        if "captcha" in str(fb_exc).lower() or "verification" in str(fb_exc).lower():
                            raise
                        raise exc from fb_exc
                raise

        if target.platform == Platform.TIKTOK:
            # If no cookies provided, use fast direct fallback first to avoid Cloudflare/Akamai bot blocking
            if not getattr(self.config, "cookies_file", None) and not getattr(self.config, "cookies_from_browser", None):
                fb_info = self._fallback_tiktok_inspect(target.normalized_url)
                if fb_info and fb_info.get("_fallback_download_url"):
                    LOGGER.info("Downloading TikTok video directly via HD stream...")
                    return self._download_direct_fallback(target, fb_info, output_template, progress)

            try:
                progress.reset()
                return self.extractor.download(
                    target.normalized_url,
                    output_template,
                    selector,
                    progress,
                    platform=target.platform,
                    attempt=attempt,
                    is_playlist=(target.content_type == ContentType.PLAYLIST),
                )
            except Exception as exc:
                LOGGER.info("Primary TikTok extraction failed (%s); downloading via direct HD stream...", exc)
                fb_info = self._fallback_tiktok_inspect(target.normalized_url)
                if fb_info and fb_info.get("_fallback_download_url"):
                    LOGGER.info("Falling back to direct stream download for TikTok video.")
                    return self._download_direct_fallback(target, fb_info, output_template, progress)
                raise

    def _download_direct_fallback(
        self,
        target: DetectedTarget,
        info_data: dict[str, Any],
        output_template: str,
        progress: ProgressRenderer,
    ) -> dict[str, Any]:
        import re
        import urllib.error
        import urllib.request

        dl_url = info_data["_fallback_download_url"]
        clean_title = re.sub(r'[\\/*?:"<>|]', "_", info_data.get("title") or "tiktok_video")[:60].strip() or "tiktok_video"
        out_dir = self.config.output_dir / platform_directory(target.platform)
        out_dir.mkdir(parents=True, exist_ok=True)
        dest_file = out_dir / f"{clean_title}.mp4"
        part_file = dest_file.with_suffix(".mp4.part")

        max_attempts = max(1, min(3, int(getattr(self.config, "retries", 3) or 1)))
        progress.reset()
        if self.config.json_stream:
            emit_json_event("stage", {"stage": "downloading", "message": "Downloading media stream..."})

        downloaded = 0
        total_size = 0

        for attempt in range(max_attempts):
            resume_offset = part_file.stat().st_size if part_file.is_file() else 0
            headers = {
                "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
                "Referer": "https://tikmate.app/",
                "Accept": "*/*",
                "Connection": "keep-alive",
            }
            if resume_offset > 0:
                headers["Range"] = f"bytes={resume_offset}-"

            req = urllib.request.Request(dl_url, headers=headers)
            try:
                with urllib.request.urlopen(req, timeout=45) as resp:
                    headers_dict = dict(resp.headers)
                    is_html, reason = is_html_or_challenge(headers=headers_dict)
                    if is_html:
                        raise DownloadError(f"Download server returned HTML/challenge instead of media: {reason}")

                    status_code = getattr(resp, "status", None) or getattr(resp, "code", 200)
                    content_length = int(resp.headers.get("Content-Length", 0) or 0)
                    content_range = str(resp.headers.get("Content-Range", "") or "")
                    is_resumed = resume_offset > 0 and (status_code == 206 or content_range.lower().startswith("bytes "))

                    if is_resumed:
                        downloaded = resume_offset
                        range_total = 0
                        if "/" in content_range:
                            tail = content_range.rsplit("/", 1)[-1].strip()
                            if tail.isdigit():
                                range_total = int(tail)
                        total_size = range_total if range_total > 0 else (
                            resume_offset + content_length if content_length > 0 else 0
                        )
                        mode = "ab"
                    else:
                        downloaded = 0
                        total_size = content_length
                        mode = "wb"

                    with open(part_file, mode) as f:
                        while True:
                            chunk = resp.read(64 * 1024)
                            if not chunk:
                                break
                            f.write(chunk)
                            downloaded += len(chunk)
                            progress({
                                "status": "downloading",
                                "downloaded_bytes": downloaded,
                                "total_bytes": total_size if total_size > 0 else None,
                                "filename": str(dest_file),
                            })
                    break
            except urllib.error.HTTPError as exc:
                if exc.code == 416 and part_file.is_file() and attempt + 1 < max_attempts:
                    # Stale .part length no longer valid on server; reset and restart from byte 0
                    part_file.unlink(missing_ok=True)
                    continue
                raise
            except (urllib.error.URLError, TimeoutError, OSError):
                if attempt + 1 >= max_attempts:
                    raise

        if part_file.is_file():
            part_file.replace(dest_file)

        progress({
            "status": "finished",
            "downloaded_bytes": downloaded,
            "total_bytes": total_size if total_size > 0 else downloaded,
            "filename": str(dest_file),
        })
        progress.clear_line()

        # Handle audio extraction if requested
        if self.config.audio_only:
            audio_dest = dest_file.with_suffix(".mp3")
            ffmpeg_bin = find_ffmpeg() or ensure_ffmpeg(auto_download=True)
            if ffmpeg_bin:
                import subprocess
                cmd = [
                    str(ffmpeg_bin),
                    "-y",
                    "-i", str(dest_file),
                    "-vn",
                    "-acodec", "libmp3lame",
                    "-q:a", "2",
                    str(audio_dest),
                ]
                subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
                if audio_dest.is_file() and audio_dest.stat().st_size > 0:
                    try:
                        dest_file.unlink(missing_ok=True)
                    except Exception:
                        pass
                    dest_file = audio_dest

        res = dict(info_data)
        res["_filename"] = str(dest_file.resolve())
        res["requested_downloads"] = [{"filepath": str(dest_file.resolve())}]
        return res

    def download(self, url: str) -> DownloadResult:
        if self.config.json_stream:
            emit_json_event(
                "stage",
                {"stage": "preparing", "message": "Initializing download engine and target validation..."},
            )

        target = detect_target(url, timeout=self.config.timeout)

        LOGGER.info(
            "Target detected platform=%s type=%s url=%s",
            target.platform.value,
            target.content_type.value,
            target.normalized_url,
        )

        if self.config.json_stream:
            emit_json_event(
                "stage",
                {
                    "stage": "checking",
                    "message": f"Target verified ({target.platform.value}). Resolving streams...",
                    "platform": target.platform.value,
                },
            )

        if self.config.rules_enabled:
            from universal_downloader.rules import RulesEngine
            try:
                engine_rules = RulesEngine(rules_path=self.config.rules_file)
                applied = engine_rules.apply(
                    config=self.config,
                    platform=target.platform.value,
                )
                if applied:
                    LOGGER.info("Applied platform smart rules: %s", applied)
            except Exception as rexc:
                LOGGER.warning("Initial rules evaluation error: %s", rexc)

        if self.config.check_duplicates:
            from universal_downloader.duplicate_detector import find_existing_duplicate
            dup = find_existing_duplicate(target.normalized_url, self.config.output_dir)
            if dup:
                dup_path = dup["path"]
                LOGGER.info("Duplicate download detected: %s", dup_path)
                if self.config.json_stream:
                    emit_json_event(
                        "duplicate",
                        {
                            "url": target.normalized_url,
                            "existing_file": str(dup_path),
                            "message": f"Duplicate file already exists: {dup_path.name}",
                        },
                    )
                if not self.config.json_output:
                    warning(f"Duplicate detected! You already downloaded this file:\n  • {dup_path}", self.config)
                return DownloadResult(
                    success=True,
                    url=target.normalized_url,
                    files=[dup_path],
                    metadata={"title": dup.get("title") or dup_path.stem, "duplicate": True},
                )

        last_error: Optional[Exception] = None
        max_attempts = self.config.retries + 1
        if target.platform == Platform.YOUTUBE and max_attempts < 4:
            max_attempts = 4

        for attempt in range(1, max_attempts + 1):
            try:
                res = self.download_once(target, attempt=attempt)

                # History tracking
                if not self.config.no_history:
                    record_download(
                        get_db_path(self.config.output_dir),
                        target.normalized_url,
                        res.files,
                        res.metadata,
                        status="completed",
                    )

                # Post-metadata rules evaluation (keywords, duration, uploader)
                if self.config.rules_enabled and res.metadata:
                    from universal_downloader.rules import RulesEngine
                    try:
                        engine_rules = RulesEngine(rules_path=self.config.rules_file)
                        post_applied = engine_rules.apply(
                            config=self.config,
                            platform=target.platform.value,
                            title=res.metadata.get("title", ""),
                            uploader=res.metadata.get("uploader", ""),
                            duration=res.metadata.get("duration"),
                        )
                        if post_applied:
                            LOGGER.info("Applied post-metadata smart rules: %s", post_applied)
                    except Exception as prexc:
                        LOGGER.warning("Post-metadata rules evaluation error: %s", prexc)

                # Automatic Whisper transcription
                if self.config.transcribe:
                    try:
                        from universal_downloader.transcriber import transcribe_media
                        formats_tuple = tuple(fmt.strip() for fmt in self.config.transcribe_format.split(",") if fmt.strip())
                        for f in list(res.files):
                            if f.suffix.lower() in {".mp4", ".mkv", ".webm", ".avi", ".mov", ".mp3", ".m4a", ".wav", ".aac", ".flac", ".ogg", ".opus"}:
                                if self.config.json_stream:
                                    emit_json_event(
                                        "stage",
                                        {"stage": "transcribing", "message": f"Transcribing {f.name} with Whisper..."},
                                    )
                                out_files = transcribe_media(
                                    f,
                                    output_dir=f.parent,
                                    model_name=self.config.whisper_model,
                                    language=self.config.whisper_lang,
                                    formats=formats_tuple,
                                    summarize=self.config.summarize,
                                )
                                for tf in out_files.values():
                                    if tf not in res.files:
                                        res.files.append(tf)
                    except Exception as texc:
                        LOGGER.warning("Automatic transcription skipped or failed: %s", texc)
                        if self.config.verbose:
                            warning(f"Transcription failed: {texc}", self.config)

                # Automatic GIF conversion & Frame Grab
                if self.config.to_gif or self.config.frame_grab:
                    from universal_downloader.converter import extract_frame, video_to_gif
                    for f in list(res.files):
                        if f.suffix.lower() in {".mp4", ".mkv", ".webm", ".mov", ".avi"}:
                            if self.config.to_gif:
                                try:
                                    gif_path = video_to_gif(
                                        f,
                                        start_time=self.config.start_time,
                                        duration=self.config.record_duration,
                                        fps=self.config.gif_fps,
                                        width=self.config.gif_width,
                                    )
                                    if gif_path not in res.files:
                                        res.files.append(gif_path)
                                except Exception as gexc:
                                    LOGGER.warning("GIF generation failed: %s", gexc)
                            if self.config.frame_grab:
                                try:
                                    frame_path = extract_frame(
                                        f,
                                        timestamp=str(self.config.frame_grab),
                                    )
                                    if frame_path not in res.files:
                                        res.files.append(frame_path)
                                except Exception as fexc:
                                    LOGGER.warning("Frame grab failed: %s", fexc)

                # Automatic MusicBrainz music tagging
                if self.config.tag_music:
                    from universal_downloader.music_tagger import auto_tag_music
                    for f in list(res.files):
                        if f.suffix.lower() in {".mp3", ".m4a", ".flac", ".opus", ".wav", ".aac"}:
                            try:
                                if self.config.json_stream:
                                    emit_json_event(
                                        "stage",
                                        {"stage": "tagging", "message": f"Tagging {f.name} with MusicBrainz..."},
                                    )
                                auto_tag_music(
                                    f,
                                    title_hint=res.metadata.get("title"),
                                    artist_hint=res.metadata.get("uploader"),
                                )
                            except Exception as m_exc:
                                LOGGER.warning("Music tagging skipped or failed: %s", m_exc)

                # Automatic Vocal & Instrumental Stem Separation / Karaoke
                if self.config.karaoke or self.config.isolate_vocals:
                    from universal_downloader.stems import separate_stems
                    stem_mode = "both" if (self.config.karaoke and self.config.isolate_vocals) else ("karaoke" if self.config.karaoke else "vocals")
                    for f in list(res.files):
                        if f.suffix.lower() in {".mp3", ".m4a", ".flac", ".wav", ".aac", ".ogg", ".opus", ".mp4", ".mkv", ".webm"}:
                            try:
                                if self.config.json_stream:
                                    emit_json_event(
                                        "stage",
                                        {"stage": "stems", "message": f"Separating stems for {f.name}..."},
                                    )
                                stem_files = separate_stems(f, output_dir=f.parent, mode=stem_mode)
                                for sf in stem_files.values():
                                    if sf not in res.files:
                                        res.files.append(sf)
                            except Exception as stem_exc:
                                LOGGER.warning("Stems separation failed: %s", stem_exc)

                # Desktop notification
                if self.config.notify:
                    title_str = res.metadata.get("title") or "Download Complete"
                    send_notification("Universal Downloader", f"Downloaded: {title_str}")

                # Local network file share
                if self.config.share and res.files:
                    try:
                        from universal_downloader.local_share import generate_qr_ascii, start_file_share
                        primary_file = res.files[0]
                        server = start_file_share(primary_file, port=self.config.share_port)
                        qr_ascii = generate_qr_ascii(server.url)
                        if self.config.json_stream:
                            emit_json_event(
                                "share",
                                {
                                    "share_url": server.url,
                                    "file": str(primary_file),
                                },
                            )
                        if not self.config.json_output and not self.config.json_stream:
                            print("\n" + "=" * 60)
                            print(f"📲 Sharing '{primary_file.name}' over Local Wi-Fi")
                            print(f"👉 Scan QR code with your phone camera or visit: {server.url}")
                            print("=" * 60)
                            print(qr_ascii)
                    except Exception as s_exc:
                        LOGGER.warning("Local file sharing failed: %s", s_exc)

                # Automatic NAS / Cloud Backup
                if self.config.backup_target and res.files:
                    from universal_downloader.backup import backup_media_file
                    for f in res.files:
                        try:
                            if self.config.json_stream:
                                emit_json_event(
                                    "stage",
                                    {"stage": "backup", "message": f"Backing up {f.name} to {self.config.backup_target}..."},
                                )
                            ok = backup_media_file(
                                f,
                                self.config.backup_target,
                                username=self.config.backup_user,
                                password=self.config.backup_pass,
                            )
                            if ok and not self.config.json_output and not self.config.json_stream:
                                success(f"Backed up {f.name} -> {self.config.backup_target}", self.config)
                        except Exception as b_exc:
                            LOGGER.warning("Automatic backup failed for %s: %s", f.name, b_exc)

                # JSON streaming event
                if self.config.json_stream:
                    emit_json_event(
                        "stage",
                        {"stage": "completed", "message": "Download and conversion finished successfully."},
                    )
                    emit_json_event(
                        "complete",
                        {
                            "url": target.normalized_url,
                            "files": [str(p) for p in res.files],
                            "title": res.metadata.get("title"),
                            "uploader": res.metadata.get("uploader"),
                        },
                    )

                return res

            except (
                DownloadError,
                ExtractionError,
                DependencyError,
            ) as exc:
                last_error = exc
                message = clean_error_message(str(exc))
                lowered_err = message.lower()

                if (
                    "certificate verify failed" in lowered_err
                    or "certificateverifyerror" in lowered_err
                    or "unable to get local issuer certificate" in lowered_err
                ):
                    LOGGER.info(
                        "SSL certificate verification issue encountered. Retrying with certificate verification disabled..."
                    )
                    self.config.no_check_certificate = True
                    self.extractor.config.no_check_certificate = True

                is_youtube_recoverable = target.platform == Platform.YOUTUBE and any(
                    marker in lowered_err
                    for marker in (
                        "http error 403",
                        "403: forbidden",
                        "signature solving failed",
                        "requested format is not available",
                        "formats may be missing",
                    )
                )

                if "429" in lowered_err or "too many requests" in lowered_err or "rate limit" in lowered_err:
                    from universal_downloader.host_limits import HOST_LIMITS
                    HOST_LIMITS.record_rate_limit(target.normalized_url, safe_concurrency=1, ttl_seconds=300.0)
                    LOGGER.info("Rate limit detected for %s; recorded host throttle limit.", target.normalized_url)

                if is_youtube_recoverable and attempt < max_attempts:
                    LOGGER.info(
                        "YouTube returned recoverable error on attempt %d (%s); rotating player client and retrying...",
                        attempt,
                        message,
                    )

                if is_non_retryable_error(message) and not is_youtube_recoverable:
                    break

                if (
                    target.platform == Platform.TIKTOK
                    and is_tiktok_rehydration_error(message)
                ):
                    break

                if attempt >= max_attempts:
                    break

                delay = min(2 ** (attempt - 1), 15)

                if self.config.verbose:
                    warning(
                        f"Transient failure. Retry "
                        f"{attempt}/{max_attempts - 1} in {delay}s...",
                        self.config,
                    )

                LOGGER.warning(
                    "Download attempt %d failed: %s",
                    attempt,
                    exc,
                )
                time.sleep(delay)

            except UnsupportedPlatformError:
                raise

            except Exception as exc:
                LOGGER.exception("Unexpected download failure.")
                last_error = exc
                break

        if last_error:
            if not self.config.no_history:
                record_download(
                    get_db_path(self.config.output_dir),
                    target.normalized_url,
                    [],
                    {},
                    status="failed",
                    error=str(last_error),
                )

            if self.config.notify:
                send_notification("Universal Downloader", f"Failed: {last_error}")

            if self.config.json_stream:
                emit_json_event(
                    "error",
                    {"url": target.normalized_url, "error": str(last_error)},
                )

            raise last_error

        raise DownloadError("Download failed for an unknown reason.")

    def download_profile(self, profile_value: str) -> Path:
        profile_url = resolve_profile_input(profile_value)
        target = detect_target(profile_url, timeout=self.config.timeout)

        if target.platform in {Platform.UNKNOWN, Platform.WHATSAPP}:
            raise ProfileError("The supplied profile cannot be resolved safely.")

        username = extract_username_from_profile_url(
            target.normalized_url,
            target.platform,
        )

        return self.profile_resolver.resolve(
            target.normalized_url,
            target.platform,
            username,
        )

    def download_cover(self, profile_value: str) -> Path:
        profile_url = resolve_profile_input(profile_value)
        target = detect_target(profile_url, timeout=self.config.timeout)

        if target.platform in {Platform.UNKNOWN, Platform.WHATSAPP}:
            raise ProfileError("The supplied profile cannot be resolved safely.")

        username = extract_username_from_profile_url(
            target.normalized_url,
            target.platform,
        )

        return self.profile_resolver.resolve_cover(
            target.normalized_url,
            target.platform,
            username,
        )
