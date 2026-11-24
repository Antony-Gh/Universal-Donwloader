from pathlib import Path
import pytest
from universal_downloader.shrink import (
    ShrinkGrade,
    ShrinkVerdict,
    parse_target_size,
    plan_shrink,
)


def test_parse_target_size():
    assert parse_target_size("discord") == 25 * 1024 * 1024
    assert parse_target_size("discord_10mb") == 10 * 1024 * 1024
    assert parse_target_size("whatsapp") == 16 * 1024 * 1024
    assert parse_target_size("email") == 20 * 1024 * 1024
    assert parse_target_size("50M") == 50 * 1024 * 1024
    assert parse_target_size("500K") == 500 * 1024
    assert parse_target_size(12345) == 12345


def test_plan_shrink_already_small(tmp_path: Path):
    small_file = tmp_path / "test.mp4"
    small_file.write_bytes(b"0" * 5000)

    plan = plan_shrink(small_file, target_spec="10M", duration_secs=10.0)
    assert plan.verdict == ShrinkVerdict.ALREADY_SMALL
    assert plan.current_bytes == 5000
    assert plan.target_bytes == 10 * 1024 * 1024


def test_plan_shrink_too_long(tmp_path: Path):
    big_file = tmp_path / "big.mp4"
    big_file.write_bytes(b"0" * (30 * 1024 * 1024))

    # 2 hours (7200s) video into 10MB -> bitrate way below 150 kbps
    plan = plan_shrink(big_file, target_spec="10M", duration_secs=7200.0)
    assert plan.verdict == ShrinkVerdict.TOO_LONG
    assert plan.video_kbps is not None
    assert plan.video_kbps < 150


def test_plan_shrink_ok(tmp_path: Path):
    med_file = tmp_path / "med.mp4"
    med_file.write_bytes(b"0" * (50 * 1024 * 1024))

    # 60s video into 25MB -> plenty of bitrate -> Good grade
    plan = plan_shrink(med_file, target_spec="discord", duration_secs=60.0)
    assert plan.verdict == ShrinkVerdict.OK
    assert plan.grade == ShrinkGrade.GOOD
    assert plan.video_kbps is not None and plan.video_kbps > 1500
    assert plan.max_height is not None and plan.max_height >= 720
