"""Tests for time-of-day speed schedule and bandwidth limiter."""

from datetime import time

from universal_downloader.cli import build_parser
from universal_downloader.config import build_config
from universal_downloader.speed_schedule import SpeedScheduleRule


def test_cli_speed_schedule_arguments():
    parser = build_parser()
    args = parser.parse_args([
        "https://example.com/video.mp4",
        "--speed-schedule",
        "--peak-window", "08:30-17:30",
        "--peak-rate", "1.5M",
        "--offpeak-rate", "20M",
    ])
    cfg = build_config(args)
    assert cfg.speed_schedule is True
    assert cfg.peak_window == "08:30-17:30"
    assert cfg.peak_rate == "1.5M"
    assert cfg.offpeak_rate == "20M"


def test_speed_schedule_daytime_window():
    rule = SpeedScheduleRule.from_window_string(
        window="09:00-18:00",
        peak_rate="2M",
        offpeak_rate=None,
    )
    assert rule.is_peak(time(9, 0)) is True
    assert rule.is_peak(time(12, 30)) is True
    assert rule.is_peak(time(17, 59)) is True
    assert rule.is_peak(time(18, 0)) is False
    assert rule.is_peak(time(22, 0)) is False
    assert rule.is_peak(time(6, 0)) is False

    assert rule.get_effective_rate(time(14, 0)) == "2M"
    assert rule.get_effective_rate(time(20, 0)) is None


def test_speed_schedule_overnight_window():
    rule = SpeedScheduleRule.from_window_string(
        window="22:00-06:00",
        peak_rate="500K",
        offpeak_rate="10M",
    )
    assert rule.is_peak(time(23, 0)) is True
    assert rule.is_peak(time(2, 0)) is True
    assert rule.is_peak(time(5, 59)) is True
    assert rule.is_peak(time(6, 0)) is False
    assert rule.is_peak(time(15, 0)) is False

    assert rule.get_effective_rate(time(23, 30)) == "500K"
    assert rule.get_effective_rate(time(12, 0)) == "10M"
