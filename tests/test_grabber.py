"""Tests for SiteGrabber link extraction and scope evaluation."""

from universal_downloader.grabber import HREF_REGEX, MEDIA_REGEX, COMMON_EXTENSIONS


def test_grabber_regex_link_extraction():
    sample_html = """
    <html>
        <body>
            <a href="/downloads/manual.pdf">User Manual</a>
            <a href="https://example.com/archive.zip">Source Archive</a>
            <img src="/images/banner.png" />
            <video src="https://cdn.example.com/promo.mp4"></video>
            <a href="#section2">Internal Anchor</a>
        </body>
    </html>
    """

    hrefs = [m.group(1) for m in HREF_REGEX.finditer(sample_html)]
    assert "/downloads/manual.pdf" in hrefs
    assert "https://example.com/archive.zip" in hrefs
    assert "#section2" not in hrefs

    media = [m.group(1) for m in MEDIA_REGEX.finditer(sample_html)]
    assert "/images/banner.png" in media
    assert "https://cdn.example.com/promo.mp4" in media


def test_grabber_common_extensions():
    assert "pdf" in COMMON_EXTENSIONS
    assert "zip" in COMMON_EXTENSIONS
    assert "mp4" in COMMON_EXTENSIONS
    assert "mp3" in COMMON_EXTENSIONS
