"""Tests for universal_downloader.sniffer (generic webpage media sniffer)."""

from __future__ import annotations

import json
from unittest.mock import MagicMock, patch

import pytest

from universal_downloader.cli import main
from universal_downloader.exceptions import ExtractionError
from universal_downloader.sniffer import (
    SniffedMedia,
    extract_embed_urls_from_html,
    extract_media_from_html,
    resolve_embedded_media_recursive,
    sniff_page_media,
    unpack_packed_js,
)

SAMPLE_HTML = """<!doctype html>
<html>
<head>
  <title>Sample News Article</title>
  <meta property="og:video" content="https://cdn.example.com/og-clip.mp4" />
  <meta property="og:audio" content="/media/podcast.mp3" />
  <meta name="twitter:player:stream" content="https://cdn.example.com/tw-stream.m3u8?token=abc" />
  <script type="application/ld+json">
  {
    "@context": "https://schema.org",
    "@type": "VideoObject",
    "contentUrl": "https://cdn.example.com/ld-video.webm",
    "encodingFormat": "video/webm"
  }
  </script>
</head>
<body>
  <video src="/clips/intro.mp4">
    <source src="https://cdn.example.com/alt.mp4" type="video/mp4" />
    <source src="blob:https://example.com/ignored-blob" type="video/mp4" />
  </video>
  <audio>
    <source src="data:audio/mp3;base64,AAA" />
    <source src="https://cdn.example.com/theme.m4a" type="audio/mp4" />
  </audio>
  <script>
    var playerConfig = {
      "hls": "https:\\/\\/stream.example.com\\/live\\/master.m3u8?sig=1",
      "dash": "https://stream.example.com/vod/manifest.mpd"
    };
  </script>
</body>
</html>
"""


def test_extract_media_from_html_all_sources() -> None:
    items = extract_media_from_html(SAMPLE_HTML, "https://news.example.com/articles/1")
    by_url = {item.url: item for item in items}

    assert "https://cdn.example.com/og-clip.mp4" in by_url
    assert by_url["https://cdn.example.com/og-clip.mp4"].media_type == "video"
    assert by_url["https://cdn.example.com/og-clip.mp4"].source == "opengraph"
    assert by_url["https://cdn.example.com/og-clip.mp4"].title == "Sample News Article"

    # Relative URL resolved against base_url
    assert "https://news.example.com/media/podcast.mp3" in by_url
    assert by_url["https://news.example.com/media/podcast.mp3"].media_type == "audio"

    assert "https://news.example.com/clips/intro.mp4" in by_url
    assert by_url["https://news.example.com/clips/intro.mp4"].source == "html_video"

    assert "https://cdn.example.com/alt.mp4" in by_url
    assert "https://cdn.example.com/theme.m4a" in by_url
    assert by_url["https://cdn.example.com/theme.m4a"].media_type == "audio"

    assert "https://cdn.example.com/ld-video.webm" in by_url
    assert by_url["https://cdn.example.com/ld-video.webm"].source == "json_ld"

    # Escaped HLS + DASH in inline JS
    assert "https://stream.example.com/live/master.m3u8?sig=1" in by_url
    assert by_url["https://stream.example.com/live/master.m3u8?sig=1"].media_type == "hls"
    assert "https://stream.example.com/vod/manifest.mpd" in by_url
    assert by_url["https://stream.example.com/vod/manifest.mpd"].media_type == "dash"

    # blob: and data: URIs excluded
    assert not any(u.startswith(("blob:", "data:")) for u in by_url)


@patch("urllib.request.urlopen")
def test_sniff_page_media_fetches_and_parses(mock_urlopen: MagicMock) -> None:
    mock_resp = MagicMock()
    mock_resp.geturl.return_value = "https://blog.example.com/post"
    mock_resp.read.return_value = b'<video src="/v.mp4"></video>'
    mock_resp.__enter__.return_value = mock_resp
    mock_urlopen.return_value = mock_resp

    found = sniff_page_media("blog.example.com/post")
    assert len(found) == 1
    assert found[0].url == "https://blog.example.com/v.mp4"
    assert found[0].media_type == "video"


@patch("universal_downloader.cli.sniff_page_media")
def test_cli_sniff_json(mock_sniff: MagicMock, capsys: pytest.CaptureFixture[str]) -> None:
    mock_sniff.return_value = [
        SniffedMedia(
            url="https://cdn.example.com/stream.m3u8",
            media_type="hls",
            source="stream_regex",
            title="Live Page",
        )
    ]

    with patch("sys.argv", ["downloader.py", "--sniff", "https://example.com/live", "--json"]):
        code = main()

    assert code == 0
    data = json.loads(capsys.readouterr().out)
    assert data["success"] is True
    assert data["count"] == 1
    assert data["media"][0]["media_type"] == "hls"
    assert data["media"][0]["url"] == "https://cdn.example.com/stream.m3u8"


def test_unpack_packed_js_and_extract_hls_from_jwplayer() -> None:
    packed = (
        "<script>eval(function(p,a,c,k,e,d){while(c--)if(k[c])"
        "p=p.replace(new RegExp('\\\\b'+c.toString(a)+'\\\\b','g'),k[c]);return p}"
        "('3(\"4\").5({6:[{7:\"8://2.1.0/a/b.9?t=99\"}]});',12,12,"
        "'online|cdn|media|jwplayer|vplayer|setup|sources|file|https|m3u8|hls|master'.split('|')))</script>"
    )
    unpacked = unpack_packed_js(packed)
    assert "https://media.cdn.online/hls/master.m3u8?t=99" in unpacked

    items = extract_media_from_html(packed, "https://embed.example.net/player.html")
    assert any(
        item.url == "https://media.cdn.online/hls/master.m3u8?t=99"
        and item.media_type == "hls"
        and item.source == "packed_js"
        for item in items
    )


def test_resolve_embedded_media_recursive_follows_nested_iframes_and_tls_403_fallback() -> None:
    watch_html = """<!doctype html>
    <html><head>
      <title>Sample Feature Film HD</title>
      <meta property="og:image" content="https://site.example.org/poster.jpg" />
    </head><body>
      <iframe src="https://static.cloudflareinsights.com/beacon.html"></iframe>
      <iframe src="https://site.example.org/embed.php?vid=42"></iframe>
    </body></html>"""

    embed_html = """<!doctype html>
    <html><body>
      <iframe src="https://player.example.net/e/42.html"></iframe>
    </body></html>"""

    leaf_html = """<script>eval(function(p,a,c,k,e,d){while(c--)if(k[c])p=p.replace(new RegExp('\\\\b'+c.toString(a)+'\\\\b','g'),k[c]);return p}('0("1").2({3:[{4:"5://6.7.8/v/9.a"}]});',11,11,'jwplayer|vplayer|setup|sources|file|https|edge|stream|net|master|m3u8'.split('|')))</script>"""

    page_map = {
        "https://site.example.org/play.php?vid=42": ("https://site.example.org/watch.php?vid=42", watch_html),
        "https://site.example.org/embed.php?vid=42": ("https://site.example.org/embed.php?vid=42", embed_html),
        "https://player.example.net/e/42.html": ("https://player.example.net/e/42.html", leaf_html),
    }

    embeds = extract_embed_urls_from_html(watch_html, "https://site.example.org/watch.php?vid=42")
    assert embeds == ["https://site.example.org/embed.php?vid=42"]

    with patch("universal_downloader.sniffer.fetch_page_html", side_effect=lambda u, **_kw: page_map[u]):
        resolved = resolve_embedded_media_recursive("https://site.example.org/play.php?vid=42")

    assert resolved.title == "Sample Feature Film HD"
    assert resolved.thumbnail == "https://site.example.org/poster.jpg"
    assert resolved.referer == "https://player.example.net/e/42.html"
    assert len(resolved.media) == 1
    assert resolved.media[0].url == "https://edge.stream.net/v/master.m3u8"
    assert resolved.media[0].media_type == "hls"


def test_fetch_page_html_falls_back_to_curl_cffi_on_403_and_blocks_captcha() -> None:
    import urllib.error
    from universal_downloader.sniffer import fetch_page_html

    err_403 = urllib.error.HTTPError("https://blocked.example/play", 403, "Forbidden", {}, None)
    mock_curl_resp = MagicMock()
    mock_curl_resp.status_code = 200
    mock_curl_resp.url = "https://blocked.example/watch"
    mock_curl_resp.headers = {"content-type": "text/html"}
    mock_curl_resp.text = "<html><title>OK</title></html>"

    with patch("urllib.request.urlopen", side_effect=err_403), patch("curl_cffi.requests.get", return_value=mock_curl_resp):
        final_url, html_text = fetch_page_html("https://blocked.example/play")
    assert final_url == "https://blocked.example/watch"
    assert "<title>OK</title>" in html_text

    mock_captcha_resp = MagicMock()
    mock_captcha_resp.status_code = 403
    mock_captcha_resp.url = "https://blocked.example/play"
    mock_captcha_resp.headers = {"cf-mitigated": "challenge"}
    mock_captcha_resp.text = "<html><title>Just a moment...</title><div class='cf-turnstile'></div></html>"

    with patch("urllib.request.urlopen", side_effect=err_403), patch("curl_cffi.requests.get", return_value=mock_captcha_resp):
        with pytest.raises(ExtractionError, match="CAPTCHA"):
            fetch_page_html("https://blocked.example/play")
