import pytest
from universal_downloader.section import VideoSection, compact_time, parse_time


def test_parse_time():
    assert parse_time("83") == 83.0
    assert parse_time("83.5") == 83.5
    assert parse_time("1:23") == 83.0
    assert parse_time("01:02:03") == 3723.0
    assert parse_time("*1:30") == 90.0

    with pytest.raises(ValueError):
        parse_time("")

    with pytest.raises(ValueError):
        parse_time("1:2:3:4")


def test_compact_time():
    assert compact_time(5) == "5s"
    assert compact_time(83) == "1m23s"
    assert compact_time(165) == "2m45s"
    assert compact_time(3723) == "1h02m03s"


def test_video_section_parse_and_formatting():
    sec1 = VideoSection.parse("1:23-2:45")
    assert sec1.start == 83.0
    assert sec1.end == 165.0
    assert sec1.file_suffix() == " (1m23s–2m45s)"
    assert sec1.ytdlp_arg() == "*83-165"

    sec2 = VideoSection.parse("00:05:00-")
    assert sec2.start == 300.0
    assert sec2.end is None
    assert sec2.file_suffix() == " (from 5m00s)"
    assert sec2.ytdlp_arg() == "*300-"

    sec3 = VideoSection.parse("*45-90")
    assert sec3.start == 45.0
    assert sec3.end == 90.0
    assert sec3.file_suffix() == " (45s–1m30s)"
    assert sec3.ytdlp_arg() == "*45-90"
