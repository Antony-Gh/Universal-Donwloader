"""Generic webpage media sniffer and harvester.

Scans arbitrary webpage HTML for embedded HTML5 <video>/<audio>/<source> tags,
OpenGraph / Twitter media meta tags, JSON-LD contentUrl entries, Dean Edwards
packed player scripts, recursive embed <iframe> players, and direct HLS (.m3u8),
DASH (.mpd), or progressive media links.
"""

from __future__ import annotations

import html
import json
import logging
import re
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import asdict, dataclass, field
from html.parser import HTMLParser
from typing import Any, Optional

from universal_downloader.exceptions import ExtractionError

LOGGER = logging.getLogger("universal_downloader")

MAX_HTML_BYTES = 5 * 1024 * 1024  # 5 MB guard
DEFAULT_UA = (
    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
    "(KHTML, like Gecko) Chrome/136.0.0.0 Safari/537.36"
)

_STREAM_URL_RE = re.compile(
    r"""(?P<url>https?:\\?/\\?/[^\s"'<>\\)]+?\.(?:m3u8|mpd|mp4|webm|m4v|mov|mp3|m4a|aac|ogg|opus|flac)(?:\?[^\s"'<>\\)]*)?)""",
    re.IGNORECASE,
)

_PACKED_JS_RE = re.compile(
    r"""eval\(\s*function\(\s*p\s*,\s*a\s*,\s*c\s*,\s*k\s*,\s*e\s*,\s*[rd]\s*\).*?return\s+p\s*\}\(\s*(?P<q1>['"])(?P<payload>.*?)(?P=q1)\s*,\s*(?P<base>\d+)\s*,\s*(?P<count>\d+)\s*,\s*(?P<q2>['"])(?P<symtab>.*?)(?P=q2)\.split\(\s*['"]\|['"]\s*\)""",
    re.DOTALL,
)

_JS_EMBED_URL_RE = re.compile(
    r"""embed_url\s*[:=]\s*["'](?P<url>[^"']+)["']""",
    re.IGNORECASE,
)

_AUDIO_EXTS = {".mp3", ".m4a", ".aac", ".ogg", ".opus", ".flac", ".wav"}
_VIDEO_EXTS = {".mp4", ".webm", ".m4v", ".mov", ".mkv", ".ts"}
_HTML_PAGE_EXTS = {".php", ".html", ".htm", ".asp", ".aspx", ".jsp"}
_IGNORED_EMBED_SUBSTRINGS = (
    "cloudflareinsights.com",
    "doubleclick.net",
    "googlesyndication.com",
    "googletagmanager.com",
    "google-analytics.com",
    "facebook.com/plugins",
    "platform.twitter.com",
    "disqus.com",
    "recaptcha",
    "hcaptcha",
    "challenges.cloudflare.com",
)
_CAPTCHA_BODY_MARKERS = (
    "cf-turnstile",
    "challenges.cloudflare.com/turnstile",
    "just a moment...",
    "_cf_chl_opt",
    "g-recaptcha",
    "h-captcha",
)


@dataclass(frozen=True)
class SniffedMedia:
    url: str
    media_type: str  # "hls", "dash", "video", "audio"
    source: str
    mime_type: Optional[str] = None
    title: Optional[str] = None
    referer: Optional[str] = None

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)


@dataclass(frozen=True)
class ResolvedEmbedResult:
    page_url: str
    title: Optional[str] = None
    thumbnail: Optional[str] = None
    referer: Optional[str] = None
    media: list[SniffedMedia] = field(default_factory=list)


def _encode_base_n(num: int, base: int) -> str:
    alphabet = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ"
    if base < 2 or base > len(alphabet):
        return str(num)
    if num == 0:
        return "0"
    chars: list[str] = []
    n = num
    while n > 0:
        n, rem = divmod(n, base)
        chars.append(alphabet[rem])
    return "".join(reversed(chars))


def unpack_packed_js(script_text: str) -> str:
    """Decode Dean Edwards eval(function(p,a,c,k,e,d){...}) packed JavaScript payloads."""
    if not script_text or "function(p,a,c,k,e," not in script_text.replace(" ", ""):
        return ""

    unpacked_chunks: list[str] = []
    for match in _PACKED_JS_RE.finditer(script_text):
        payload = match.group("payload").replace("\\'", "'").replace('\\"', '"')
        base = int(match.group("base"))
        count = int(match.group("count"))
        symtab = match.group("symtab").split("|")

        if base < 2 or base > 62 or count <= 0 or count > 20000:
            continue

        lookup: dict[str, str] = {}
        for idx in range(min(count, len(symtab))):
            word = symtab[idx]
            if word:
                lookup[_encode_base_n(idx, base)] = word

        if not lookup:
            continue

        decoded = re.sub(
            r"\b[0-9A-Za-z]+\b",
            lambda tok: lookup.get(tok.group(0), tok.group(0)),
            payload,
        )
        unpacked_chunks.append(decoded)

    return "\n".join(unpacked_chunks)


def _is_captcha_challenge(status_code: int, headers: dict[str, str], html_text: str) -> bool:
    lowered_headers = {str(k).lower(): str(v).lower() for k, v in (headers or {}).items()}
    if "challenge" in lowered_headers.get("cf-mitigated", ""):
        return True
    lowered_body = (html_text or "").lower()
    if status_code in (403, 429, 503) and any(marker in lowered_body for marker in _CAPTCHA_BODY_MARKERS):
        return True
    return "<title>just a moment...</title>" in lowered_body and "cloudflare" in lowered_body


def fetch_page_html(
    page_url: str,
    *,
    referer: Optional[str] = None,
    timeout: int = 20,
    user_agent: Optional[str] = None,
) -> tuple[str, str]:
    """Fetch HTML using urllib first, falling back to Chrome TLS impersonation on bot-TLS 403s."""
    headers = {
        "User-Agent": user_agent or DEFAULT_UA,
        "Accept": "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
        "Accept-Language": "en-US,en;q=0.9",
    }
    if referer:
        headers["Referer"] = referer

    request = urllib.request.Request(page_url, headers=headers)
    urllib_exc: Optional[Exception] = None

    try:
        with urllib.request.urlopen(request, timeout=min(max(1, timeout), 6)) as response:
            final_url = response.geturl() or page_url
            raw_bytes = response.read(MAX_HTML_BYTES)
            resp_headers = dict(getattr(response, "headers", {}) or {})
            html_text = raw_bytes.decode("utf-8", errors="replace")
            if _is_captcha_challenge(200, resp_headers, html_text):
                raise ExtractionError(
                    "This webpage presented a CAPTCHA / human verification challenge. "
                    "Pass browser cookies (--cookies-from-browser or --cookies) after verifying in your browser."
                )
            return final_url, html_text
    except ExtractionError:
        raise
    except Exception as exc:
        urllib_exc = exc

    try:
        from curl_cffi import CurlOpt, requests as curl_requests
    except ImportError:
        raise ExtractionError(f"Failed to fetch page for sniffing: {urllib_exc}") from urllib_exc

    last_curl_exc: Optional[Exception] = None
    for curl_opts in (None, {CurlOpt.IPRESOLVE: 1}):
        try:
            kwargs: dict[str, Any] = {
                "impersonate": "chrome",
                "headers": headers,
                "timeout": max(8, timeout),
                "allow_redirects": True,
            }
            if curl_opts is not None:
                kwargs["curl_options"] = curl_opts
            resp = curl_requests.get(page_url, **kwargs)
            resp_headers = dict(resp.headers or {})
            html_text = resp.text or ""
            if _is_captcha_challenge(resp.status_code, resp_headers, html_text):
                raise ExtractionError(
                    "This webpage presented a CAPTCHA / human verification challenge. "
                    "Pass browser cookies (--cookies-from-browser or --cookies) after verifying in your browser."
                )
            if resp.status_code >= 400:
                raise ExtractionError(f"HTTP Error {resp.status_code}: webpage rejected the request")
            return str(resp.url or page_url), html_text
        except ExtractionError:
            raise
        except Exception as c_exc:
            last_curl_exc = c_exc

    raise ExtractionError(f"Failed to fetch page for sniffing: {last_curl_exc or urllib_exc}") from (last_curl_exc or urllib_exc)


def _classify_media_type(url: str, mime_type: Optional[str] = None, default: str = "video") -> str:
    lower_url = url.lower().split("?", 1)[0].split("#", 1)[0]
    lower_mime = (mime_type or "").lower()

    if lower_url.endswith(".m3u8") or "mpegurl" in lower_mime:
        return "hls"
    if lower_url.endswith(".mpd") or "dash+xml" in lower_mime:
        return "dash"
    if any(lower_url.endswith(ext) for ext in _AUDIO_EXTS) or lower_mime.startswith("audio/"):
        return "audio"
    if any(lower_url.endswith(ext) for ext in _VIDEO_EXTS) or lower_mime.startswith("video/"):
        return "video"
    return default


def _normalize_candidate_url(raw_url: str, base_url: str) -> Optional[str]:
    cleaned = html.unescape((raw_url or "").strip()).replace("\\/", "/")
    if not cleaned:
        return None
    lower = cleaned.lower()
    if lower.startswith(("blob:", "data:", "javascript:", "mailto:", "#")):
        return None
    if cleaned.startswith("//"):
        base_scheme = urllib.parse.urlparse(base_url).scheme or "https"
        cleaned = f"{base_scheme}:{cleaned}"
    resolved = urllib.parse.urljoin(base_url, cleaned)
    parsed = urllib.parse.urlparse(resolved)
    if parsed.scheme.lower() not in {"http", "https"} or not parsed.netloc:
        return None
    return resolved


def _is_direct_stream_candidate(item: SniffedMedia) -> bool:
    path = urllib.parse.urlparse(item.url).path.lower()
    if item.media_type in {"hls", "dash"}:
        return True
    if any(path.endswith(ext) for ext in _VIDEO_EXTS | _AUDIO_EXTS):
        return True
    if item.source in {"html_video", "html_audio", "html_source", "stream_regex", "packed_js"}:
        return not any(path.endswith(ext) for ext in _HTML_PAGE_EXTS)
    if item.mime_type and (item.mime_type.lower().startswith("video/") or item.mime_type.lower().startswith("audio/")):
        return True
    return False


class _MediaHTMLParser(HTMLParser):
    def __init__(self, base_url: str) -> None:
        super().__init__()
        self.base_url = base_url
        self.page_title: Optional[str] = None
        self.og_image: Optional[str] = None
        self._in_title = False
        self._in_json_ld = False
        self._json_ld_chunks: list[str] = []
        self._tag_stack: list[str] = []
        self.candidates: list[tuple[str, str, str, Optional[str]]] = []
        self.embed_urls: list[str] = []

    def handle_starttag(self, tag: str, attrs: list[tuple[str, Optional[str]]]) -> None:
        tag_l = tag.lower()
        attr_map = {k.lower(): (v or "") for k, v in attrs}
        self._tag_stack.append(tag_l)

        if tag_l == "title":
            self._in_title = True
        elif tag_l == "script" and "ld+json" in attr_map.get("type", "").lower():
            self._in_json_ld = True
            self._json_ld_chunks = []
        elif tag_l == "video":
            src = attr_map.get("src") or attr_map.get("data-src") or ""
            if src:
                self.candidates.append((src, "video", "html_video", attr_map.get("type") or None))
            poster = attr_map.get("poster") or ""
            if poster and not self.og_image:
                self.og_image = poster
        elif tag_l == "audio":
            src = attr_map.get("src") or attr_map.get("data-src") or ""
            if src:
                self.candidates.append((src, "audio", "html_audio", attr_map.get("type") or None))
        elif tag_l == "source":
            src = attr_map.get("src") or attr_map.get("data-src") or ""
            mime = attr_map.get("type") or None
            parent = self._tag_stack[-2] if len(self._tag_stack) >= 2 else ""
            default_type = "audio" if parent == "audio" else "video"
            if src:
                self.candidates.append((src, default_type, "html_source", mime))
        elif tag_l in {"iframe", "embed"}:
            src = attr_map.get("src") or attr_map.get("data-src") or attr_map.get("data-lazy-src") or ""
            if src:
                self.embed_urls.append(src)
        elif tag_l == "meta":
            prop = (attr_map.get("property") or attr_map.get("name") or "").lower()
            content = attr_map.get("content") or ""
            if not content:
                return
            if prop in {"og:title", "twitter:title"} and not self.page_title:
                self.page_title = html.unescape(content.strip())
            elif prop in {"og:image", "twitter:image", "og:image:secure_url"} and not self.og_image:
                self.og_image = content
            elif prop in {"og:video", "og:video:url", "og:video:secure_url"}:
                self.candidates.append((content, "video", "opengraph", None))
            elif prop in {"og:audio", "og:audio:url", "og:audio:secure_url"}:
                self.candidates.append((content, "audio", "opengraph", None))
            elif prop == "twitter:player:stream":
                self.candidates.append((content, "video", "twitter_card", None))
            elif prop == "twitter:player":
                self.embed_urls.append(content)

    def handle_endtag(self, tag: str) -> None:
        tag_l = tag.lower()
        if tag_l == "title":
            self._in_title = False
        elif tag_l == "script" and self._in_json_ld:
            self._in_json_ld = False
            raw_json = "".join(self._json_ld_chunks).strip()
            self._extract_json_ld(raw_json)
            self._json_ld_chunks = []
        if self._tag_stack and self._tag_stack[-1] == tag_l:
            self._tag_stack.pop()

    def handle_data(self, data: str) -> None:
        if self._in_title and not self.page_title:
            text = data.strip()
            if text:
                self.page_title = html.unescape(text)
        elif self._in_json_ld:
            self._json_ld_chunks.append(data)

    def _extract_json_ld(self, raw_json: str) -> None:
        if not raw_json:
            return
        try:
            obj = json.loads(raw_json)
        except json.JSONDecodeError:
            return

        def _walk(node: Any) -> None:
            if isinstance(node, list):
                for item in node:
                    _walk(item)
            elif isinstance(node, dict):
                node_type = str(node.get("@type") or "").lower()
                default_type = "audio" if "audio" in node_type or "podcast" in node_type else "video"
                content_url = node.get("contentUrl")
                if isinstance(content_url, str) and content_url.strip():
                    self.candidates.append((content_url.strip(), default_type, "json_ld", node.get("encodingFormat")))
                embed_url = node.get("embedUrl")
                if isinstance(embed_url, str) and embed_url.strip():
                    self.embed_urls.append(embed_url.strip())
                for value in node.values():
                    if isinstance(value, (dict, list)):
                        _walk(value)

        _walk(obj)


def extract_embed_urls_from_html(html_text: str, base_url: str) -> list[str]:
    """Extract normalized <iframe>/<embed>/player URLs while ignoring tracker/ad frames."""
    parser = _MediaHTMLParser(base_url)
    try:
        parser.feed(html_text or "")
        parser.close()
    except Exception:
        pass

    raw_candidates = list(parser.embed_urls)
    for match in _JS_EMBED_URL_RE.finditer(html_text or ""):
        raw_candidates.append(match.group("url"))

    seen: set[str] = set()
    embeds: list[str] = []
    base_norm = _normalize_candidate_url(base_url, base_url)
    for raw in raw_candidates:
        resolved = _normalize_candidate_url(raw, base_url)
        if not resolved or resolved == base_norm or resolved in seen:
            continue
        lowered = resolved.lower()
        if any(skip in lowered for skip in _IGNORED_EMBED_SUBSTRINGS):
            continue
        seen.add(resolved)
        embeds.append(resolved)
    return embeds


def extract_page_metadata_from_html(html_text: str, base_url: str) -> tuple[Optional[str], Optional[str]]:
    """Extract (title, thumbnail_url) metadata from an HTML document."""
    parser = _MediaHTMLParser(base_url)
    try:
        parser.feed(html_text or "")
        parser.close()
    except Exception:
        pass
    thumb = _normalize_candidate_url(parser.og_image, base_url) if parser.og_image else None
    return parser.page_title, thumb


def extract_media_from_html(html_text: str, base_url: str) -> list[SniffedMedia]:
    """Parse HTML text and return deduplicated media stream candidates."""
    parser = _MediaHTMLParser(base_url)
    try:
        parser.feed(html_text or "")
        parser.close()
    except Exception as exc:
        LOGGER.debug("HTML parser encountered error while sniffing %s: %s", base_url, exc)

    results: list[SniffedMedia] = []
    seen: set[str] = set()

    def _add(raw_url: str, default_type: str, source: str, mime: Optional[str]) -> None:
        normalized = _normalize_candidate_url(raw_url, base_url)
        if not normalized or normalized in seen:
            return
        seen.add(normalized)
        mtype = _classify_media_type(normalized, mime_type=mime, default=default_type)
        results.append(
            SniffedMedia(
                url=normalized,
                media_type=mtype,
                source=source,
                mime_type=mime,
                title=parser.page_title,
                referer=base_url,
            )
        )

    for raw_url, default_type, source, mime in parser.candidates:
        _add(raw_url, default_type, source, mime)

    unescaped_html = (html_text or "").replace("\\/", "/")
    for match in _STREAM_URL_RE.finditer(unescaped_html):
        _add(match.group("url"), "video", "stream_regex", None)

    unpacked = unpack_packed_js(html_text or "")
    if unpacked:
        unescaped_unpacked = unpacked.replace("\\/", "/")
        for match in _STREAM_URL_RE.finditer(unescaped_unpacked):
            _add(match.group("url"), "video", "packed_js", None)

    return results


def resolve_embedded_media_recursive(
    page_url: str,
    *,
    max_depth: int = 3,
    timeout: int = 20,
    user_agent: Optional[str] = None,
) -> ResolvedEmbedResult:
    """Recursively follow video <iframe>/<embed> layers to locate playable media streams."""
    normalized_start = (page_url or "").strip()
    if not normalized_start:
        raise ValueError("Page URL is empty.")
    if "://" not in normalized_start:
        normalized_start = "https://" + normalized_start

    root_title: Optional[str] = None
    root_thumb: Optional[str] = None
    visited: set[str] = set()
    queue: list[tuple[str, Optional[str], int]] = [(normalized_start, None, 0)]
    discovered: list[SniffedMedia] = []
    seen_streams: set[str] = set()

    while queue:
        current_url, referer, depth = queue.pop(0)
        if current_url in visited:
            continue
        visited.add(current_url)

        final_url, html_text = fetch_page_html(
            current_url,
            referer=referer,
            timeout=timeout,
            user_agent=user_agent,
        )
        visited.add(final_url)

        page_title, page_thumb = extract_page_metadata_from_html(html_text, final_url)
        if not root_title and page_title:
            root_title = page_title
        if not root_thumb and page_thumb:
            root_thumb = page_thumb

        candidates = extract_media_from_html(html_text, final_url)
        direct_streams = [item for item in candidates if _is_direct_stream_candidate(item)]
        for item in direct_streams:
            if item.url not in seen_streams:
                seen_streams.add(item.url)
                discovered.append(
                    SniffedMedia(
                        url=item.url,
                        media_type=item.media_type,
                        source=item.source,
                        mime_type=item.mime_type,
                        title=root_title or item.title,
                        referer=final_url,
                    )
                )

        if direct_streams:
            break

        if depth < max_depth:
            for embed_url in extract_embed_urls_from_html(html_text, final_url):
                if embed_url not in visited:
                    queue.append((embed_url, final_url, depth + 1))

    priority = {"hls": 0, "dash": 1, "video": 2, "audio": 3}
    discovered.sort(key=lambda item: priority.get(item.media_type, 9))
    best_ref = discovered[0].referer if discovered else normalized_start
    return ResolvedEmbedResult(
        page_url=normalized_start,
        title=root_title,
        thumbnail=root_thumb,
        referer=best_ref,
        media=discovered,
    )


def sniff_page_media(
    page_url: str,
    *,
    timeout: int = 20,
    user_agent: Optional[str] = None,
) -> list[SniffedMedia]:
    """Fetch a webpage and sniff embedded video, audio, HLS, and DASH streams."""
    page_url = (page_url or "").strip()
    if not page_url:
        raise ValueError("Page URL is empty.")
    if "://" not in page_url:
        page_url = "https://" + page_url

    final_url, html_text = fetch_page_html(
        page_url,
        timeout=timeout,
        user_agent=user_agent,
    )
    items = extract_media_from_html(html_text, final_url)
    if any(_is_direct_stream_candidate(item) for item in items):
        return items

    for embed_url in extract_embed_urls_from_html(html_text, final_url)[:4]:
        try:
            nested = resolve_embedded_media_recursive(
                embed_url,
                max_depth=2,
                timeout=timeout,
                user_agent=user_agent,
            )
            if nested.media:
                existing = {item.url for item in items}
                for m in nested.media:
                    if m.url not in existing:
                        existing.add(m.url)
                        items.append(m)
                break
        except Exception:
            continue

    return items
