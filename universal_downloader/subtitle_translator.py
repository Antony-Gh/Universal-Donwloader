"""Offline Subtitle Extraction, Translation (NLLB-200 / MarianMT), Colorful Styling, & FFmpeg Alignment."""

from __future__ import annotations

import json
import logging
import re
import shutil
import subprocess
import sys
import urllib.parse
import urllib.request
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Callable, Dict, List, Optional, Tuple

from universal_downloader.ffmpeg_manager import ensure_ffmpeg, find_ffmpeg, find_ffprobe
from universal_downloader.huggingface import fetch_hf_model
from universal_downloader.paths import get_default_data_dir
from universal_downloader.subtitles import (
    SubtitleCue,
    format_srt,
    load_subtitles,
    render_colorful_ass,
    render_colorful_srt,
    shift_and_align_cues,
)

LOGGER = logging.getLogger("universal_downloader.subtitle_translator")

NLLB_DEFAULT_MODEL_ID = "facebook/nllb-200-distilled-600M"


@dataclass(frozen=True)
class SubtitleLanguageSpec:
    code: str
    iso3: str
    name: str
    native_name: str
    rtl: bool
    nllb_code: str
    marian_from_en: Optional[str] = None


SUPPORTED_SUBTITLE_LANGUAGES: Dict[str, SubtitleLanguageSpec] = {
    "ar": SubtitleLanguageSpec("ar", "ara", "Arabic", "العربية", True, "arb_Arab", "Helsinki-NLP/opus-mt-en-ar"),
    "fr": SubtitleLanguageSpec("fr", "fra", "French", "Français", False, "fra_Latn", "Helsinki-NLP/opus-mt-en-fr"),
    "es": SubtitleLanguageSpec("es", "spa", "Spanish", "Español", False, "spa_Latn", "Helsinki-NLP/opus-mt-en-es"),
    "de": SubtitleLanguageSpec("de", "deu", "German", "Deutsch", False, "deu_Latn", "Helsinki-NLP/opus-mt-en-de"),
    "it": SubtitleLanguageSpec("it", "ita", "Italian", "Italiano", False, "ita_Latn", "Helsinki-NLP/opus-mt-en-it"),
    "pt": SubtitleLanguageSpec("pt", "por", "Portuguese", "Português", False, "por_Latn", "Helsinki-NLP/opus-mt-tc-big-en-pt"),
    "ru": SubtitleLanguageSpec("ru", "rus", "Russian", "Русский", False, "rus_Cyrl", "Helsinki-NLP/opus-mt-en-ru"),
    "zh": SubtitleLanguageSpec("zh", "zho", "Chinese", "中文", False, "zho_Hans", "Helsinki-NLP/opus-mt-en-zh"),
    "ja": SubtitleLanguageSpec("ja", "jpn", "Japanese", "日本語", False, "jpn_Jpan", "Helsinki-NLP/opus-mt-en-jap"),
    "ko": SubtitleLanguageSpec("ko", "kor", "Korean", "한국어", False, "kor_Hang", None),
    "tr": SubtitleLanguageSpec("tr", "tur", "Turkish", "Türkçe", False, "tur_Latn", "Helsinki-NLP/opus-mt-en-trk"),
    "hi": SubtitleLanguageSpec("hi", "hin", "Hindi", "हिन्दी", False, "hin_Deva", "Helsinki-NLP/opus-mt-en-hi"),
    "nl": SubtitleLanguageSpec("nl", "nld", "Dutch", "Nederlands", False, "nld_Latn", "Helsinki-NLP/opus-mt-en-nl"),
    "pl": SubtitleLanguageSpec("pl", "pol", "Polish", "Polski", False, "pol_Latn", None),
    "id": SubtitleLanguageSpec("id", "ind", "Indonesian", "Bahasa Indonesia", False, "ind_Latn", "Helsinki-NLP/opus-mt-en-id"),
    "uk": SubtitleLanguageSpec("uk", "ukr", "Ukrainian", "Українська", False, "ukr_Cyrl", "Helsinki-NLP/opus-mt-en-uk"),
    "fa": SubtitleLanguageSpec("fa", "fas", "Persian", "فارسی", True, "pes_Arab", None),
    "ur": SubtitleLanguageSpec("ur", "urd", "Urdu", "اردو", True, "urd_Arab", "Helsinki-NLP/opus-mt-en-ur"),
    "en": SubtitleLanguageSpec("en", "eng", "English", "English", False, "eng_Latn", None),
}

_LANGUAGE_ALIASES: Dict[str, str] = {
    "eng": "en", "english": "en",
    "ara": "ar", "arabic": "ar", "arb": "ar",
    "fra": "fr", "fre": "fr", "french": "fr",
    "spa": "es", "spanish": "es",
    "deu": "de", "ger": "de", "german": "de",
    "ita": "it", "italian": "it",
    "por": "pt", "portuguese": "pt",
    "rus": "ru", "russian": "ru",
    "zho": "zh", "chi": "zh", "chinese": "zh", "zh-cn": "zh", "zh-hans": "zh",
    "jpn": "ja", "japanese": "ja",
    "kor": "ko", "korean": "ko",
    "tur": "tr", "turkish": "tr",
    "hin": "hi", "hindi": "hi",
    "nld": "nl", "dut": "nl", "dutch": "nl",
    "pol": "pl", "polish": "pl",
    "ind": "id", "indonesian": "id",
    "ukr": "uk", "ukrainian": "uk",
    "fas": "fa", "per": "fa", "persian": "fa",
    "urd": "ur", "urdu": "ur",
}


def resolve_language_spec(lang_code: str) -> SubtitleLanguageSpec:
    """Resolve ISO-639-1, ISO-639-2/3, or language name to SubtitleLanguageSpec."""
    clean = (lang_code or "ar").strip().lower()
    if clean in _LANGUAGE_ALIASES:
        clean = _LANGUAGE_ALIASES[clean]
    if clean not in SUPPORTED_SUBTITLE_LANGUAGES:
        supported = ", ".join(sorted(SUPPORTED_SUBTITLE_LANGUAGES.keys()))
        raise ValueError(f"Unsupported subtitle language '{lang_code}'. Supported codes: {supported}")
    return SUPPORTED_SUBTITLE_LANGUAGES[clean]


def get_translation_models_dir(base_dir: Optional[Path] = None) -> Path:
    """Return user-writable cache directory for downloaded NLLB/MarianMT models."""
    root = Path(base_dir) if base_dir else get_default_data_dir() / "models" / "subtitles"
    root.mkdir(parents=True, exist_ok=True)
    return root


def _repo_slug(repo_id: str) -> str:
    return re.sub(r"[^A-Za-z0-9._-]+", "__", repo_id.strip())


def get_model_local_dir(repo_id: str, models_dir: Optional[Path] = None) -> Path:
    """Return local folder path for a given Hugging Face repo ID."""
    return get_translation_models_dir(models_dir) / _repo_slug(repo_id)


def resolve_translation_model_id(
    source_lang: str = "en",
    target_lang: str = "ar",
    backend: str = "auto",
) -> Tuple[str, str]:
    """Select the optimal offline translation backend ('nllb' or 'marian') and Hugging Face repo ID."""
    src_clean = "en" if (source_lang or "").strip().lower() in {"", "auto"} else resolve_language_spec(source_lang).code
    tgt_spec = resolve_language_spec(target_lang)
    mode = (backend or "auto").strip().lower()

    if mode == "marian":
        if src_clean == "en" and tgt_spec.marian_from_en:
            return "marian", tgt_spec.marian_from_en
        # Fall back cleanly to NLLB-200 when a direct EN->target Marian pair doesn't exist
        return "nllb", NLLB_DEFAULT_MODEL_ID

    if mode == "nllb":
        return "nllb", NLLB_DEFAULT_MODEL_ID

    # Auto mode: prefer compact fast MarianMT for single EN->target pairs when already downloaded or single target,
    # otherwise use NLLB-200 if already downloaded locally!
    if is_model_downloaded(NLLB_DEFAULT_MODEL_ID):
        return "nllb", NLLB_DEFAULT_MODEL_ID
    if src_clean == "en" and tgt_spec.marian_from_en:
        return "marian", tgt_spec.marian_from_en
    return "nllb", NLLB_DEFAULT_MODEL_ID


def is_model_downloaded(repo_id: str, models_dir: Optional[Path] = None) -> bool:
    """Check whether config + weights exist locally for an offline translation model."""
    local_dir = get_model_local_dir(repo_id, models_dir=models_dir)
    if not local_dir.is_dir():
        return False
    has_config = (local_dir / "config.json").is_file()
    has_weights = any(
        any(local_dir.glob(pattern))
        for pattern in ("*.safetensors", "pytorch_model*.bin", "model.bin")
    )
    return has_config and has_weights


def _should_download_model_file(filename: str) -> bool:
    """Keep config, tokenizers, and PyTorch/Safetensors weights while skipping duplicate TF/Flax/ONNX blobs."""
    lower = filename.lower()
    if lower.endswith((".h5", ".msgpack", ".tflite", ".ot")):
        return False
    if lower.startswith(("flax_model", "tf_model", "rust_model")):
        return False
    # Prefer safetensors or standard pytorch/spm assets; allow all config/tokenizer files
    if "/" in lower and not lower.startswith("onnx"):
        return False
    if lower.startswith("onnx"):
        return False
    return True


def download_translation_model(
    repo_id: str,
    models_dir: Optional[Path] = None,
    *,
    hf_token: Optional[str] = None,
    endpoint: str = "https://huggingface.co",
    progress_callback: Optional[Callable[[str], None]] = None,
) -> Path:
    """Download an offline NLLB-200 or MarianMT Hugging Face model on-demand into user data dir."""
    local_dir = get_model_local_dir(repo_id, models_dir=models_dir)
    local_dir.mkdir(parents=True, exist_ok=True)

    if is_model_downloaded(repo_id, models_dir=models_dir):
        if progress_callback:
            progress_callback(f"Offline model already cached: {repo_id}")
        return local_dir

    if progress_callback:
        progress_callback(f"Resolving model files on Hugging Face ({repo_id})...")

    # Try huggingface_hub if installed (supports fast Xet/LFS transfers & resumable cache)
    try:
        from huggingface_hub import snapshot_download  # type: ignore

        snapshot_download(
            repo_id=repo_id,
            local_dir=str(local_dir),
            token=hf_token,
            ignore_patterns=["*.h5", "*.msgpack", "tf_model*", "flax_model*", "rust_model*", "onnx/*"],
        )
        if is_model_downloaded(repo_id, models_dir=models_dir):
            return local_dir
    except ImportError:
        pass
    except Exception as hub_exc:
        LOGGER.debug("huggingface_hub download fell back to direct HTTP downloader: %s", hub_exc)

    # Zero-dependency fallback HTTP downloader via fetch_hf_model()
    meta = fetch_hf_model(repo_id, api_token=hf_token, endpoint=endpoint, timeout=20.0)
    if not meta or not meta.get("files"):
        raise RuntimeError(f"Could not fetch model file list for '{repo_id}' from {endpoint}.")

    all_files = [f for f in meta["files"] if _should_download_model_file(str(f.get("path", "")))]
    # Avoid downloading BOTH pytorch_model.bin AND model.safetensors when safetensors exists
    has_safetensors = any(str(f.get("path", "")).endswith(".safetensors") for f in all_files)
    if has_safetensors:
        all_files = [
            f for f in all_files
            if not str(f.get("path", "")).lower().startswith("pytorch_model")
        ]

    headers = {"User-Agent": "UniversalDownloader/8.0"}
    if hf_token:
        headers["Authorization"] = f"Bearer {hf_token.strip()}"

    for idx, entry in enumerate(all_files, start=1):
        rel = str(entry["path"])
        dest = local_dir / rel
        expected_size = int(entry.get("size") or 0)
        if dest.is_file() and (expected_size <= 0 or dest.stat().st_size == expected_size):
            continue

        dest.parent.mkdir(parents=True, exist_ok=True)
        part_file = dest.with_suffix(dest.suffix + ".part")
        url = str(entry.get("download_url") or f"{endpoint.rstrip('/')}/{repo_id}/resolve/main/{rel}")
        if progress_callback:
            mb_label = f" ({expected_size / (1024 * 1024):.1f} MB)" if expected_size > 1024 * 1024 else ""
            progress_callback(f"Downloading [{idx}/{len(all_files)}] {rel}{mb_label}...")

        req = urllib.request.Request(url, headers=headers)
        with urllib.request.urlopen(req, timeout=120) as resp, part_file.open("wb") as handle:
            shutil.copyfileobj(resp, handle, length=1024 * 256)
        part_file.replace(dest)

    if not is_model_downloaded(repo_id, models_dir=models_dir):
        raise RuntimeError(f"Downloaded files for '{repo_id}' are incomplete (missing config/weights).")
    return local_dir


def _run_subprocess_hidden(cmd: List[str], timeout: Optional[float] = None) -> subprocess.CompletedProcess[str]:
    kwargs: Dict[str, Any] = {
        "capture_output": True,
        "text": True,
        "encoding": "utf-8",
        "errors": "replace",
        "check": False,
    }
    if timeout is not None:
        kwargs["timeout"] = timeout
    if sys.platform == "win32":
        kwargs["creationflags"] = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
    return subprocess.run(cmd, **kwargs)


def probe_subtitle_streams(media_path: Path, ffprobe_path: Optional[Path] = None) -> List[Dict[str, Any]]:
    """Probe embedded subtitle streams inside a video container using ffprobe."""
    probe = ffprobe_path or find_ffprobe()
    if not probe:
        return []

    cmd = [
        str(probe),
        "-v", "quiet",
        "-print_format", "json",
        "-show_streams",
        "-select_streams", "s",
        str(media_path),
    ]
    proc = _run_subprocess_hidden(cmd, timeout=15)
    if proc.returncode != 0 or not proc.stdout.strip():
        return []

    try:
        payload = json.loads(proc.stdout)
    except json.JSONDecodeError:
        return []

    streams: List[Dict[str, Any]] = []
    for sub_idx, st in enumerate(payload.get("streams") or []):
        tags = st.get("tags") or {}
        streams.append(
            {
                "subtitle_index": sub_idx,
                "stream_index": st.get("index", sub_idx),
                "codec_name": str(st.get("codec_name") or ""),
                "language": str(tags.get("language") or tags.get("LANGUAGE") or "").lower(),
                "title": str(tags.get("title") or tags.get("TITLE") or ""),
            }
        )
    return streams


def _select_preferred_subtitle_stream(streams: List[Dict[str, Any]], source_lang: str = "en") -> Optional[Dict[str, Any]]:
    """Choose the best matching text-based embedded subtitle stream."""
    if not streams:
        return None
    # Bitmap PGS/VobSub tracks cannot be extracted straight to .srt text by FFmpeg alone
    image_codecs = {"hdmv_pgs_subtitle", "dvd_subtitle", "dvb_subtitle"}
    text_streams = [s for s in streams if s.get("codec_name", "").lower() not in image_codecs]
    if not text_streams:
        return None

    pref = (source_lang or "en").strip().lower()
    if pref in {"", "auto"}:
        candidates = ("en", "eng")
    else:
        spec = resolve_language_spec(pref)
        candidates = (spec.code, spec.iso3)

    for st in text_streams:
        if st.get("language") in candidates:
            return st
    return text_streams[0]


def extract_subtitles_from_video(
    video_path: Path,
    output_srt: Path,
    *,
    source_lang: str = "en",
    use_whisper_fallback: bool = True,
    whisper_model: str = "base",
    ffmpeg_path: Optional[Path] = None,
    ffprobe_path: Optional[Path] = None,
    progress_callback: Optional[Callable[[str], None]] = None,
) -> Tuple[Path, str]:
    """Extract subtitle cues from embedded video track or transcribe with offline Whisper AI."""
    if not video_path.is_file():
        raise FileNotFoundError(f"Media file not found: {video_path}")

    output_srt.parent.mkdir(parents=True, exist_ok=True)
    streams = probe_subtitle_streams(video_path, ffprobe_path=ffprobe_path)
    chosen = _select_preferred_subtitle_stream(streams, source_lang=source_lang)

    if chosen is not None:
        ff = ffmpeg_path or find_ffmpeg() or ensure_ffmpeg(auto_download=False)
        if ff:
            sub_idx = int(chosen["subtitle_index"])
            if progress_callback:
                progress_callback(f"Extracting embedded subtitle stream #{sub_idx} ({chosen.get('language') or 'und'})...")
            cmd = [
                str(ff),
                "-y",
                "-hide_banner",
                "-loglevel", "error",
                "-i", str(video_path),
                "-map", f"0:s:{sub_idx}",
                "-c:s", "srt",
                str(output_srt),
            ]
            proc = _run_subprocess_hidden(cmd, timeout=120)
            if proc.returncode == 0 and output_srt.is_file() and load_subtitles(output_srt):
                return output_srt, "embedded_stream"

    if not use_whisper_fallback:
        raise RuntimeError(
            "No extractable text subtitle stream found in video. Enable Whisper fallback or supply an .srt/.vtt file."
        )

    from universal_downloader.transcriber import transcribe_media

    if progress_callback:
        progress_callback(f"No soft subtitle track found; generating timed captions via Whisper ({whisper_model})...")
    lang_arg = None if (source_lang or "").strip().lower() in {"", "auto"} else resolve_language_spec(source_lang).code
    outputs = transcribe_media(
        media_path=video_path,
        output_dir=output_srt.parent,
        model_name=whisper_model or "base",
        language=lang_arg,
        formats=("srt",),
        summarize=False,
        progress_callback=progress_callback,
    )
    generated = outputs.get("srt")
    if not generated or not generated.is_file():
        raise RuntimeError("Whisper transcription completed without generating an SRT file.")
    if generated.resolve() != output_srt.resolve():
        generated.replace(output_srt)
    return output_srt, "whisper_ai"


def _cleanup_translated_text(text: str) -> str:
    cleaned = re.sub(r"\s+\n", "\n", text.replace("\r\n", "\n").strip())
    cleaned = re.sub(r"[ \t]{2,}", " ", cleaned)
    return cleaned


def _find_ai_python_executable() -> Optional[str]:
    """Locate a Python executable capable of running offline transformers/sentencepiece inference."""
    data_dir = get_default_data_dir()
    venv_candidates = [
        data_dir / "ai_venv" / "Scripts" / "python.exe",
        data_dir / "ai_venv" / "bin" / "python",
        data_dir / "ai_venv" / "bin" / "python3",
    ]
    for cand in venv_candidates:
        if cand.is_file():
            return str(cand)

    if not getattr(sys, "frozen", False):
        return sys.executable

    for name in ("python3", "python", "py"):
        found = shutil.which(name)
        if found:
            return found
    return None


def _translate_via_external_python(
    python_exe: str,
    texts: List[str],
    source_lang: str,
    target_lang: str,
    model_dir: Path,
    backend_used: str,
) -> Optional[List[str]]:
    """Run offline transformers translation inside an external Python / ai_venv when frozen."""
    worker_code = (
        "import json, sys\n"
        "from universal_downloader.subtitle_translator import _translate_texts_in_process\n"
        "payload = json.load(sys.stdin)\n"
        "res = _translate_texts_in_process(\n"
        "    payload['texts'], source_lang=payload['src'], target_lang=payload['tgt'],\n"
        "    model_dir=payload['model_dir'], backend_used=payload['backend']\n"
        ")\n"
        "json.dump({'translated': res}, sys.stdout, ensure_ascii=False)\n"
    )
    payload_str = json.dumps(
        {
            "texts": texts,
            "src": source_lang,
            "tgt": target_lang,
            "model_dir": str(model_dir),
            "backend": backend_used,
        },
        ensure_ascii=False,
    )
    cmd = [python_exe, "-c", worker_code] if not python_exe.endswith("py.exe") else [python_exe, "-3", "-c", worker_code]
    kwargs: Dict[str, Any] = {
        "input": payload_str,
        "capture_output": True,
        "text": True,
        "encoding": "utf-8",
        "errors": "replace",
        "check": False,
    }
    if sys.platform == "win32":
        kwargs["creationflags"] = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
    proc = subprocess.run(cmd, **kwargs)
    if proc.returncode != 0:
        return None
    try:
        parsed = json.loads(proc.stdout)
        out = parsed.get("translated")
        if isinstance(out, list) and len(out) == len(texts):
            return [str(x) for x in out]
    except Exception:
        pass
    return None


def _translate_texts_in_process(
    texts: List[str],
    *,
    source_lang: str = "en",
    target_lang: str = "ar",
    model_dir: Any,
    backend_used: str = "nllb",
    batch_size: int = 8,
) -> List[str]:
    """Run local Seq2Seq translation in the current Python interpreter using Hugging Face transformers."""
    from transformers import AutoModelForSeq2SeqLM, AutoTokenizer  # type: ignore

    src_code = "en" if (source_lang or "").strip().lower() in {"", "auto"} else source_lang
    src_spec = resolve_language_spec(src_code)
    tgt_spec = resolve_language_spec(target_lang)

    tokenizer_kwargs: Dict[str, Any] = {"local_files_only": True}
    if backend_used == "nllb":
        tokenizer_kwargs["src_lang"] = src_spec.nllb_code

    tokenizer = AutoTokenizer.from_pretrained(str(model_dir), **tokenizer_kwargs)
    model = AutoModelForSeq2SeqLM.from_pretrained(str(model_dir), local_files_only=True)
    model.eval()

    forced_bos_id: Optional[int] = None
    if backend_used == "nllb":
        if hasattr(tokenizer, "lang_code_to_id") and isinstance(tokenizer.lang_code_to_id, dict):
            forced_bos_id = tokenizer.lang_code_to_id.get(tgt_spec.nllb_code)
        if forced_bos_id is None and hasattr(tokenizer, "convert_tokens_to_ids"):
            tid = tokenizer.convert_tokens_to_ids(tgt_spec.nllb_code)
            if isinstance(tid, int) and tid >= 0:
                forced_bos_id = tid

    line_slots: List[Tuple[int, str]] = []
    for idx, item in enumerate(texts):
        parts = [p.strip() for p in item.splitlines() if p.strip()]
        if not parts:
            parts = [""]
        for p in parts:
            line_slots.append((idx, p))

    translated_lines: List[str] = [""] * len(line_slots)
    non_empty_indices = [i for i, (_, text) in enumerate(line_slots) if text]

    for start in range(0, len(non_empty_indices), max(1, batch_size)):
        chunk_idx = non_empty_indices[start : start + max(1, batch_size)]
        batch_texts = [line_slots[i][1] for i in chunk_idx]
        encoded = tokenizer(batch_texts, return_tensors="pt", padding=True, truncation=True, max_length=256)
        gen_kwargs: Dict[str, Any] = {"max_new_tokens": 256}
        if forced_bos_id is not None:
            gen_kwargs["forced_bos_token_id"] = forced_bos_id
        generated_tokens = model.generate(**encoded, **gen_kwargs)
        decoded = tokenizer.batch_decode(generated_tokens, skip_special_tokens=True)
        for slot_i, result_text in zip(chunk_idx, decoded):
            translated_lines[slot_i] = _cleanup_translated_text(result_text)

    grouped: List[List[str]] = [[] for _ in texts]
    for (item_idx, _), tr_line in zip(line_slots, translated_lines):
        if tr_line:
            grouped[item_idx].append(tr_line)

    return ["\n".join(parts) if parts else texts[i] for i, parts in enumerate(grouped)]


def translate_texts_offline(
    texts: List[str],
    *,
    source_lang: str = "en",
    target_lang: str = "ar",
    model_dir: Path,
    backend_used: str = "nllb",
    batch_size: int = 8,
) -> List[str]:
    """Translate text strings 100% offline using local NLLB-200 or MarianMT Hugging Face weights."""
    if not texts:
        return []

    try:
        return _translate_texts_in_process(
            texts,
            source_lang=source_lang,
            target_lang=target_lang,
            model_dir=model_dir,
            backend_used=backend_used,
            batch_size=batch_size,
        )
    except ImportError as exc:
        ai_py = _find_ai_python_executable()
        if ai_py and (getattr(sys, "frozen", False) or Path(ai_py).resolve() != Path(sys.executable).resolve()):
            bridged = _translate_via_external_python(
                ai_py,
                texts,
                source_lang,
                target_lang,
                model_dir,
                backend_used,
            )
            if bridged is not None:
                return bridged
        raise RuntimeError(
            "Offline NLLB/MarianMT inference requires 'transformers', 'sentencepiece', and 'torch'. Install once with:\n"
            "  pip install transformers sentencepiece torch"
        ) from exc


def translate_cues(
    cues: List[SubtitleCue],
    *,
    source_lang: str = "en",
    target_lang: str = "ar",
    backend: str = "auto",
    models_dir: Optional[Path] = None,
    hf_token: Optional[str] = None,
    auto_download_model: bool = True,
    translator_fn: Optional[Callable[[List[str], str, str, Path, str], List[str]]] = None,
    progress_callback: Optional[Callable[[str], None]] = None,
) -> Tuple[List[SubtitleCue], str, str]:
    """Translate SubtitleCue list offline while preserving exact timestamps and ordering."""
    if not cues:
        return [], NLLB_DEFAULT_MODEL_ID, "nllb"

    backend_used, repo_id = resolve_translation_model_id(
        source_lang=source_lang,
        target_lang=target_lang,
        backend=backend,
    )
    local_model_dir = get_model_local_dir(repo_id, models_dir=models_dir)

    if translator_fn is None:
        if not is_model_downloaded(repo_id, models_dir=models_dir):
            if not auto_download_model:
                raise RuntimeError(
                    f"Offline subtitle model '{repo_id}' is not downloaded yet. Run --download-sub-model first."
                )
            local_model_dir = download_translation_model(
                repo_id,
                models_dir=models_dir,
                hf_token=hf_token,
                progress_callback=progress_callback,
            )

        if progress_callback:
            tgt_spec = resolve_language_spec(target_lang)
            progress_callback(f"Translating {len(cues)} subtitle cues to {tgt_spec.name} ({backend_used.upper()})...")

        translated_texts = translate_texts_offline(
            [c.text for c in cues],
            source_lang=source_lang,
            target_lang=target_lang,
            model_dir=local_model_dir,
            backend_used=backend_used,
        )
    else:
        translated_texts = translator_fn(
            [c.text for c in cues],
            source_lang,
            target_lang,
            local_model_dir,
            backend_used,
        )

    if len(translated_texts) != len(cues):
        raise RuntimeError(
            f"Translation mismatch: expected {len(cues)} cues, received {len(translated_texts)}."
        )

    out_cues: List[SubtitleCue] = []
    for cue, tr_text in zip(cues, translated_texts):
        out_cues.append(
            SubtitleCue(
                index=cue.index,
                start_ms=cue.start_ms,
                end_ms=cue.end_ms,
                start_str=cue.start_str,
                end_str=cue.end_str,
                text=(tr_text or cue.text).strip(),
            )
        )
    return out_cues, repo_id, backend_used


def _escape_ffmpeg_filter_path(path: Path) -> str:
    """Escape local path for FFmpeg libass/subtitles filter on Windows & POSIX."""
    posix_str = str(path.resolve()).replace("\\", "/")
    posix_str = posix_str.replace(":", "\\:").replace("'", "\\'")
    return posix_str


def build_remux_subtitles_ffmpeg_command(
    ffmpeg_path: Path,
    video_path: Path,
    srt_path: Path,
    ass_path: Path,
    output_video: Path,
    *,
    target_lang: str = "ar",
    burn_in: bool = False,
) -> List[str]:
    """Build FFmpeg command that strips all old subtitles (-map -0:s) and attaches/burns colorful new subtitles."""
    spec = resolve_language_spec(target_lang)
    cmd = [
        str(ffmpeg_path),
        "-y",
        "-hide_banner",
        "-loglevel", "error",
        "-i", str(video_path),
    ]

    if burn_in:
        escaped_ass = _escape_ffmpeg_filter_path(ass_path)
        cmd.extend([
            "-map", "0:v:0",
            "-map", "0:a?",
            "-map", "-0:s",
            "-vf", f"ass='{escaped_ass}'",
            "-c:v", "libx264",
            "-crf", "18",
            "-preset", "medium",
            "-pix_fmt", "yuv420p",
            "-c:a", "copy",
            str(output_video),
        ])
        return cmd

    out_ext = output_video.suffix.lower()
    if out_ext in {".mkv", ".mka", ".mks"}:
        # Matroska preserves native colorful .ass styles losslessly without video re-encoding
        sub_input = ass_path
        sub_codec = "ass"
    elif out_ext == ".webm":
        sub_input = srt_path
        sub_codec = "webvtt"
    else:
        # Lossless MP4/MOV/M4V stream copy with mov_text subtitle atom
        sub_input = srt_path
        sub_codec = "mov_text"

    cmd.extend([
        "-i", str(sub_input),
        "-map", "0:v",
        "-map", "0:a?",
        "-map", "-0:s",
        "-map", "1:0",
        "-c:v", "copy",
        "-c:a", "copy",
        "-c:s", sub_codec,
        "-metadata:s:s:0", f"language={spec.iso3}",
        "-metadata:s:s:0", f"title={spec.name} ({spec.native_name})",
        "-disposition:s:0", "default",
        str(output_video),
    ])
    return cmd


def remux_video_with_subtitles(
    video_path: Path,
    srt_path: Path,
    ass_path: Path,
    output_video: Path,
    *,
    target_lang: str = "ar",
    burn_in: bool = False,
    ffmpeg_path: Optional[Path] = None,
) -> Path:
    """Execute FFmpeg to strip old subtitle streams (-map -0:s) and mux or burn new subtitles."""
    ff = ffmpeg_path or find_ffmpeg() or ensure_ffmpeg(auto_download=False)
    if not ff:
        raise RuntimeError("FFmpeg is required to strip old subtitles and attach translated subtitles.")

    output_video.parent.mkdir(parents=True, exist_ok=True)
    cmd = build_remux_subtitles_ffmpeg_command(
        ff,
        video_path,
        srt_path,
        ass_path,
        output_video,
        target_lang=target_lang,
        burn_in=burn_in,
    )
    proc = _run_subprocess_hidden(cmd)
    if proc.returncode != 0 or not output_video.is_file():
        err_detail = (proc.stderr or proc.stdout or f"exit code {proc.returncode}").strip()
        raise RuntimeError(f"FFmpeg subtitle mux failed: {err_detail}")
    return output_video


def translate_and_align_video_subtitles(
    input_path: Path,
    *,
    source_lang: str = "en",
    target_lang: str = "ar",
    backend: str = "auto",
    color_theme: str = "vibrant",
    custom_hex: Optional[str] = None,
    offset_ms: int = 0,
    burn_in: bool = False,
    cover_hardcoded: bool = False,
    mux_into_video: bool = True,
    whisper_model: str = "base",
    output_dir: Optional[Path] = None,
    models_dir: Optional[Path] = None,
    hf_token: Optional[str] = None,
    translator_fn: Optional[Callable[[List[str], str, str, Path, str], List[str]]] = None,
    progress_callback: Optional[Callable[[str], None]] = None,
) -> Dict[str, Any]:
    """End-to-end extract -> translate -> colorful style -> strip old subs & align pipeline."""
    if not input_path.is_file():
        raise FileNotFoundError(f"Input file not found: {input_path}")

    out_folder = Path(output_dir) if output_dir else input_path.parent
    out_folder.mkdir(parents=True, exist_ok=True)
    tgt_spec = resolve_language_spec(target_lang)
    stem = input_path.stem
    is_sub_input = input_path.suffix.lower() in {".srt", ".vtt"}

    if is_sub_input:
        source_srt = input_path
        source_mode = "subtitle_file"
    else:
        source_srt = out_folder / f"{stem}.source.srt"
        source_srt, source_mode = extract_subtitles_from_video(
            input_path,
            source_srt,
            source_lang=source_lang,
            use_whisper_fallback=True,
            whisper_model=whisper_model,
            progress_callback=progress_callback,
        )

    raw_cues = load_subtitles(source_srt)
    if not raw_cues:
        raise RuntimeError(f"No subtitle cues could be parsed from: {source_srt}")

    aligned_cues = shift_and_align_cues(raw_cues, offset_ms=offset_ms)
    translated_cues, model_id, backend_used = translate_cues(
        aligned_cues,
        source_lang=source_lang,
        target_lang=tgt_spec.code,
        backend=backend,
        models_dir=models_dir,
        hf_token=hf_token,
        auto_download_model=True,
        translator_fn=translator_fn,
        progress_callback=progress_callback,
    )

    translated_srt = out_folder / f"{stem}.{tgt_spec.code}.colorful.srt"
    translated_ass = out_folder / f"{stem}.{tgt_spec.code}.colorful.ass"

    translated_srt.write_text(
        render_colorful_srt(translated_cues, color_theme=color_theme, rtl=tgt_spec.rtl, custom_hex=custom_hex),
        encoding="utf-8",
    )
    translated_ass.write_text(
        render_colorful_ass(
            translated_cues,
            color_theme=color_theme,
            rtl=tgt_spec.rtl,
            cover_box=bool(burn_in and cover_hardcoded),
            custom_hex=custom_hex,
            title=f"{stem} ({tgt_spec.name})",
        ),
        encoding="utf-8",
    )

    outputs: Dict[str, str] = {
        "source_srt": str(source_srt),
        "srt": str(translated_srt),
        "ass": str(translated_ass),
    }

    mux_mode = "subtitles_only"
    if mux_into_video and not is_sub_input:
        suffix_ext = input_path.suffix or ".mp4"
        tag = f"{tgt_spec.code}_burned" if burn_in else tgt_spec.code
        output_video = out_folder / f"{stem}.{tag}{suffix_ext}"
        if progress_callback:
            action_msg = (
                "Burning colorful subtitles into video and stripping old subtitle streams..."
                if burn_in
                else "Losslessly remuxing video (stripping old subtitles via -map -0:s)..."
            )
            progress_callback(action_msg)
        remux_video_with_subtitles(
            input_path,
            translated_srt,
            translated_ass,
            output_video,
            target_lang=tgt_spec.code,
            burn_in=burn_in,
        )
        outputs["video"] = str(output_video)
        mux_mode = "burn_in" if burn_in else "lossless_soft_mux"

    return {
        "outputs": outputs,
        "model_id": model_id,
        "backend": backend_used,
        "source_mode": source_mode,
        "mux_mode": mux_mode,
        "target_lang": tgt_spec.code,
        "cue_count": len(translated_cues),
    }
