from pathlib import Path
import zipfile
from universal_downloader.converter import can_stream_copy, pack_to_zip


def test_can_stream_copy():
    p_mp4 = Path("sample.mp4")
    p_mkv = Path("sample.mkv")

    # MKV destination accepts streams losslessly
    assert can_stream_copy(p_mp4, "mkv", video_codec="h264", audio_codec="aac") is True
    # MP4 accepts h264 + aac
    assert can_stream_copy(p_mkv, "mp4", video_codec="h264", audio_codec="aac") is True
    # MP4 does not accept vp9 without re-encoding
    assert can_stream_copy(p_mkv, "mp4", video_codec="vp9", audio_codec="opus") is False
    # WebM accepts vp9 + opus
    assert can_stream_copy(p_mkv, "webm", video_codec="vp9", audio_codec="opus") is True


def test_pack_to_zip(tmp_path: Path):
    file1 = tmp_path / "video.mp4"
    file1.write_bytes(b"dummy video data")

    file2 = tmp_path / "audio.mp3"
    file2.write_bytes(b"dummy audio data")

    zip_out = tmp_path / "bundle.zip"
    pack_to_zip([file1, file2], zip_out)

    assert zip_out.exists()
    with zipfile.ZipFile(zip_out, "r") as zf:
        namelist = zf.namelist()
        assert "video.mp4" in namelist
        assert "audio.mp3" in namelist
        assert zf.read("video.mp4") == b"dummy video data"
