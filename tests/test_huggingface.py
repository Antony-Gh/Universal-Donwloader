"""Tests for Hugging Face model repository parsing and quant resolution."""

from universal_downloader.huggingface import parse_repo_id, GGUF_QUANT_REGEX


def test_parse_repo_id_formats():
    assert parse_repo_id("TheBloke/Llama-2-7B-GGUF") == "TheBloke/Llama-2-7B-GGUF"
    assert parse_repo_id("https://huggingface.co/Qwen/Qwen2.5-Coder-7B-GGUF") == "Qwen/Qwen2.5-Coder-7B-GGUF"
    assert parse_repo_id("https://hf-mirror.com/meta-llama/Llama-3-8B") == "meta-llama/Llama-3-8B"
    assert parse_repo_id("invalid-repo") is None
    assert parse_repo_id("") is None


def test_gguf_quantization_regex():
    sample1 = "qwen2.5-coder-7b-instruct-q4_k_m.gguf"
    m1 = GGUF_QUANT_REGEX.search(sample1)
    assert m1 is not None
    assert m1.group(1).upper() == "Q4_K_M"

    sample2 = "model.Q8_0.gguf"
    m2 = GGUF_QUANT_REGEX.search(sample2)
    assert m2 is not None
    assert m2.group(1).upper() == "Q8_0"

    sample3 = "weights-fp16.gguf"
    m3 = GGUF_QUANT_REGEX.search(sample3)
    assert m3 is not None
    assert m3.group(1).upper() == "FP16"
