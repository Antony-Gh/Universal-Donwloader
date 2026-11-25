"""Tests for automatic checksum verification and hash detection."""

import hashlib
from pathlib import Path
import tempfile

from universal_downloader.cli import build_parser
from universal_downloader.config import build_config
from universal_downloader.integrity import (
    compute_file_hash,
    deduce_hash_algorithm,
    verify_file_checksum,
)


def test_cli_checksum_arguments():
    parser = build_parser()
    args = parser.parse_args([
        "https://example.com/file.iso",
        "--checksum",
        "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
        "--auto-checksum",
    ])
    cfg = build_config(args)
    assert cfg.checksum == "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
    assert cfg.auto_checksum is True


def test_deduce_hash_algorithm():
    assert deduce_hash_algorithm("a" * 64) == "sha256"
    assert deduce_hash_algorithm("b" * 32) == "md5"
    assert deduce_hash_algorithm("c" * 40) == "sha1"
    assert deduce_hash_algorithm("d" * 128) == "sha512"
    assert deduce_hash_algorithm("invalid_hex") is None


def test_compute_and_verify_file_hash():
    with tempfile.TemporaryDirectory() as td:
        sample_file = Path(td) / "sample.bin"
        sample_file.write_bytes(b"Universal Downloader Checksum Test Content 2026")

        expected_sha256 = hashlib.sha256(b"Universal Downloader Checksum Test Content 2026").hexdigest()
        expected_md5 = hashlib.md5(b"Universal Downloader Checksum Test Content 2026").hexdigest()

        # SHA-256 match
        assert compute_file_hash(sample_file, "sha256") == expected_sha256
        ok, computed, algo = verify_file_checksum(sample_file, expected_sha256)
        assert ok is True
        assert algo == "sha256"
        assert computed == expected_sha256

        # MD5 match
        assert compute_file_hash(sample_file, "md5") == expected_md5
        ok_md5, computed_md5, algo_md5 = verify_file_checksum(sample_file, expected_md5)
        assert ok_md5 is True
        assert algo_md5 == "md5"
        assert computed_md5 == expected_md5

        # Mismatch
        bad_hash = "0" * 64
        ok_bad, _, _ = verify_file_checksum(sample_file, bad_hash)
        assert ok_bad is False
