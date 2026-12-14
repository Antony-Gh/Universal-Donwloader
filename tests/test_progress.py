"""Tests for streaming JSON progress stage transitions, fallback speed calculation, and ETA reporting."""

import json
import sys

from universal_downloader.models import AppConfig
from universal_downloader.progress import ProgressRenderer


def test_progress_renderer_emits_downloading_stage_and_computes_speed_and_eta(capsys, monkeypatch):
    cfg = AppConfig(json_stream=True)
    renderer = ProgressRenderer(cfg)

    ticks = iter([10.0, 10.2, 10.5])
    monkeypatch.setattr("universal_downloader.progress.time.monotonic", lambda: next(ticks))

    # First chunk (speed omitted, simulating direct HTTP fallback like TikTok)
    renderer({
        "status": "downloading",
        "downloaded_bytes": 1_048_576,
        "total_bytes": 4_194_304,
        "filename": "clip.mp4",
    })
    # Second chunk at t=10.2
    renderer({
        "status": "downloading",
        "downloaded_bytes": 4_194_304,
        "total_bytes": 4_194_304,
        "filename": "clip.mp4",
    })
    # Finished event
    renderer({"status": "finished", "filename": "clip.mp4"})

    lines = [json.loads(line) for line in capsys.readouterr().out.strip().splitlines() if line.strip()]
    events = [(obj.get("event"), obj) for obj in lines]

    progress_events = [obj for ev, obj in events if ev == "progress"]
    assert len(progress_events) == 2
    assert progress_events[0]["speed"] is not None and progress_events[0]["speed"] > 0
    assert progress_events[0]["eta"] is not None and progress_events[0]["eta"] >= 0
    assert progress_events[1]["percent"] == 100.0
    assert progress_events[1]["speed"] is not None and progress_events[1]["speed"] > 0
    assert progress_events[1]["eta"] == 0

    stage_events = [obj for ev, obj in events if ev == "stage"]
    post_events = [obj for ev, obj in events if ev == "postprocess"]
    assert len(stage_events) == 1 and stage_events[0]["stage"] == "converting"
    assert len(post_events) == 1
