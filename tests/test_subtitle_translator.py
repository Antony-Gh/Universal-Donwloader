import io
import json
from pathlib import Path
from unittest.mock import MagicMock, patch

import pytest

from universal_downloader.cli import main as cli_main
from universal_downloader.subtitles import (
    SubtitleCue,
    hex_to_ass_bgr,
    load_subtitles,
    parse_vtt,
    render_colorful_ass,
    render_colorful_srt,
    shift_and_align_cues,
)
from universal_downloader.subtitle_translator import (
    NLLB_DEFAULT_MODEL_ID,
    _select_preferred_subtitle_stream,
    build_remux_subtitles_ffmpeg_command,
    download_translation_model,
    extract_subtitles_from_video,
    is_model_downloaded,
    probe_subtitle_streams,
    resolve_language_spec,
    resolve_translation_model_id,
    translate_and_align_video_subtitles,
)


SAMPLE_VTT = """WEBVTT

00:00:01.000 --> 00:00:03.500
<c>Hello world!</c>

00:00:04.000 --> 00:00:07.000
Second subtitle line.
"""


def test_parse_vtt_and_shift_alignment(tmp_path: Path):
    vtt_file = tmp_path / "sample.vtt"
    vtt_file.write_text(SAMPLE_VTT, encoding="utf-8")

    cues = load_subtitles(vtt_file)
    assert len(cues) == 2
    assert cues[0].text == "Hello world!"
    assert cues[0].start_ms == 1000

    # Shift -1500ms -> first start clamps to 0, minimum duration avoids overlap with cue 2
    shifted = shift_and_align_cues(cues, offset_ms=-1500, min_duration_ms=700)
    assert shifted[0].start_ms == 0
    assert shifted[0].end_ms >= 700
    assert shifted[1].start_ms >= shifted[0].end_ms


def test_colorful_srt_and_ass_generation():
    cues = [
        SubtitleCue(1, 1000, 3500, "00:00:01,000", "00:00:03,500", "مرحباً بكم جميعاً!"),
        SubtitleCue(2, 4000, 6500, "00:00:04,000", "00:00:06,500", "هذا اختبار ترجمة ملونة."),
    ]
    srt = render_colorful_srt(cues, color_theme="rainbow", rtl=True)
    assert "<font color=\"#38BDF8\">\u200Fمرحباً بكم جميعاً!</font>" in srt
    assert "<font color=\"#FBBF24\">\u200Fهذا اختبار ترجمة ملونة.</font>" in srt

    assert hex_to_ass_bgr("#FFD166") == "&H0066D1FF"

    ass = render_colorful_ass(cues, color_theme="neon", rtl=True, cover_box=True)
    assert "[V4+ Styles]" in ass
    assert ",3,14,0,2," in ass  # BorderStyle=3 opaque box for covering hardcoded subtitles
    assert "&H00D4F500" in ass  # #00F5D4 BGR
    assert "Dialogue: 0,0:00:01.00,0:00:03.50,Default,,0,0,0,,\u200Fمرحباً بكم جميعاً!" in ass


def test_language_and_model_resolution(tmp_path: Path, monkeypatch):
    monkeypatch.setenv("LOCALAPPDATA", str(tmp_path))
    ar_spec = resolve_language_spec("Arabic")
    assert ar_spec.code == "ar" and ar_spec.rtl is True and ar_spec.nllb_code == "arb_Arab"
    fr_spec = resolve_language_spec("fr")
    assert fr_spec.code == "fr" and fr_spec.rtl is False and fr_spec.nllb_code == "fra_Latn"

    backend_ar, repo_ar = resolve_translation_model_id("en", "ar", backend="marian")
    assert backend_ar == "marian" and repo_ar == "Helsinki-NLP/opus-mt-en-ar"

    backend_fr, repo_fr = resolve_translation_model_id("en", "fr", backend="marian")
    assert backend_fr == "marian" and repo_fr == "Helsinki-NLP/opus-mt-en-fr"

    # Korean has no direct Marian pair here -> automatically routes to NLLB-200
    backend_ko, repo_ko = resolve_translation_model_id("en", "ko", backend="marian")
    assert backend_ko == "nllb" and repo_ko == NLLB_DEFAULT_MODEL_ID


def test_on_demand_huggingface_model_download_skips_duplicate_weights(tmp_path: Path):
    repo_id = "Helsinki-NLP/opus-mt-en-ar"
    fake_meta = {
        "id": repo_id,
        "files": [
            {"path": "config.json", "size": 12, "download_url": "https://hf.co/config.json"},
            {"path": "tokenizer_config.json", "size": 10, "download_url": "https://hf.co/tok.json"},
            {"path": "model.safetensors", "size": 16, "download_url": "https://hf.co/model.safetensors"},
            {"path": "pytorch_model.bin", "size": 999, "download_url": "https://hf.co/pytorch_model.bin"},
            {"path": "tf_model.h5", "size": 999, "download_url": "https://hf.co/tf_model.h5"},
        ],
    }

    downloaded_urls = []

    def fake_urlopen(req, timeout=120):
        downloaded_urls.append(req.full_url)
        return io.BytesIO(b'{"ok": true}\n')

    # Force direct HTTP fallback even if huggingface_hub isn't mocked
    with patch("universal_downloader.subtitle_translator.fetch_hf_model", return_value=fake_meta), \
         patch("urllib.request.urlopen", side_effect=fake_urlopen), \
         patch.dict("sys.modules", {"huggingface_hub": None}):
        local_dir = download_translation_model(repo_id, models_dir=tmp_path)

    assert is_model_downloaded(repo_id, models_dir=tmp_path)
    assert (local_dir / "config.json").is_file()
    assert (local_dir / "model.safetensors").is_file()
    assert not any("tf_model.h5" in u or "pytorch_model.bin" in u for u in downloaded_urls)


def test_probe_streams_and_extract_whisper_fallback(tmp_path: Path):
    video = tmp_path / "lecture.mp4"
    video.write_bytes(b"fake_mp4")
    out_srt = tmp_path / "out.srt"

    ffprobe_json = json.dumps({
        "streams": [
            {"index": 1, "codec_name": "hdmv_pgs_subtitle", "tags": {"language": "eng"}},
            {"index": 2, "codec_name": "subrip", "tags": {"language": "spa"}},
            {"index": 3, "codec_name": "ass", "tags": {"language": "eng"}},
        ]
    })

    streams = []
    with patch("universal_downloader.subtitle_translator._run_subprocess_hidden") as mock_run:
        mock_run.return_value = MagicMock(returncode=0, stdout=ffprobe_json, stderr="")
        streams = probe_subtitle_streams(video, ffprobe_path=Path("ffprobe"))

    assert len(streams) == 3
    chosen = _select_preferred_subtitle_stream(streams, source_lang="en")
    assert chosen is not None and chosen["subtitle_index"] == 2  # ASS English stream skipped PGS bitmap stream

    # When no soft subtitle exists, falls back cleanly to Whisper transcribe_media
    def fake_transcribe(media_path, output_dir=None, **_kwargs):
        srt_path = Path(output_dir) / f"{media_path.stem}.srt"
        srt_path.write_text("1\n00:00:00,500 --> 00:00:02,500\nSpoken English audio\n", encoding="utf-8")
        return {"srt": srt_path}

    with patch("universal_downloader.subtitle_translator.probe_subtitle_streams", return_value=[]), \
         patch("universal_downloader.transcriber.transcribe_media", side_effect=fake_transcribe):
        extracted_path, mode = extract_subtitles_from_video(video, out_srt, source_lang="en")

    assert mode == "whisper_ai"
    assert extracted_path.is_file()
    assert "Spoken English audio" in extracted_path.read_text(encoding="utf-8")


def test_build_ffmpeg_commands_strip_old_subs_and_mux_or_burn(tmp_path: Path):
    ff = Path("ffmpeg")
    vid_mp4 = tmp_path / "movie.mp4"
    vid_mkv = tmp_path / "movie.mkv"
    srt = tmp_path / "movie.ar.colorful.srt"
    ass = tmp_path / "movie.ar.colorful.ass"

    # Default lossless MP4 soft-mux strips old subs (-map -0:s) and copies video/audio
    cmd_mp4 = build_remux_subtitles_ffmpeg_command(ff, vid_mp4, srt, ass, tmp_path / "out.mp4", target_lang="ar", burn_in=False)
    assert "-map" in cmd_mp4 and "-0:s" in cmd_mp4
    assert "copy" in cmd_mp4
    assert "mov_text" in cmd_mp4
    assert "language=ara" in cmd_mp4

    # MKV lossless soft-mux uses colorful ASS directly
    cmd_mkv = build_remux_subtitles_ffmpeg_command(ff, vid_mkv, srt, ass, tmp_path / "out.mkv", target_lang="fr", burn_in=False)
    assert str(ass) in cmd_mkv
    assert "ass" in cmd_mkv
    assert "language=fra" in cmd_mkv

    # Burn-in strips soft subs and uses ASS filter
    cmd_burn = build_remux_subtitles_ffmpeg_command(ff, vid_mp4, srt, ass, tmp_path / "burned.mp4", target_lang="ar", burn_in=True)
    assert "-0:s" in cmd_burn
    assert "-vf" in cmd_burn
    assert "libx264" in cmd_burn


def test_translate_and_align_end_to_end_and_cli(tmp_path: Path):
    srt_in = tmp_path / "clip.srt"
    srt_in.write_text("1\n00:00:01,000 --> 00:00:03,000\nHello friends\n", encoding="utf-8")

    video_in = tmp_path / "clip.mp4"
    video_in.write_bytes(b"video_bytes")

    def fake_extract(video_path, output_srt, **_kwargs):
        output_srt.write_text(srt_in.read_text(encoding="utf-8"), encoding="utf-8")
        return output_srt, "embedded_stream"

    def fake_translate(texts, src, tgt, model_dir, backend):
        if tgt == "fr":
            return ["Bonjour les amis" for _ in texts]
        return ["أهلاً بكم يا أصدقاء" for _ in texts]

    def fake_remux(video_path, srt_path, ass_path, output_video, **_kwargs):
        output_video.write_bytes(b"remuxed_video")
        return output_video

    with patch("universal_downloader.subtitle_translator.extract_subtitles_from_video", side_effect=fake_extract), \
         patch("universal_downloader.subtitle_translator.remux_video_with_subtitles", side_effect=fake_remux):
        result = translate_and_align_video_subtitles(
            video_in,
            source_lang="en",
            target_lang="fr",
            color_theme="neon",
            offset_ms=500,
            burn_in=True,
            cover_hardcoded=True,
            output_dir=tmp_path / "out",
            models_dir=tmp_path / "models",
            translator_fn=fake_translate,
        )

    assert result["target_lang"] == "fr"
    assert result["mux_mode"] == "burn_in"
    assert result["cue_count"] == 1
    ass_content = Path(result["outputs"]["ass"]).read_text(encoding="utf-8")
    assert "Bonjour les amis" in ass_content
    assert "0:00:01.50" in ass_content  # +500ms aligned shift applied
    assert ",3,14,0,2," in ass_content  # cover_hardcoded opaque box enabled

    # Verify CLI --translate-subs-file JSON contract on standalone .srt
    buf = io.StringIO()
    with patch("universal_downloader.subtitle_translator.translate_texts_offline", return_value=["مرحبا"]), \
         patch("universal_downloader.subtitle_translator.is_model_downloaded", return_value=True), \
         patch("sys.stdout", buf):
        rc = cli_main([
            "--translate-subs-file", str(srt_in),
            "--sub-target-lang", "ar",
            "--sub-color-theme", "vibrant",
            "--sub-no-mux",
            "--json",
        ])

    assert rc == 0
    payload = json.loads(buf.getvalue())
    assert payload["success"] is True
    assert payload["target_lang"] == "ar"
    assert Path(payload["outputs"]["ass"]).is_file()
