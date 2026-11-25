import sys
import pytest
from universal_downloader.sound import play_sound


def test_play_sound_events():
    # Calling play_sound with async_play=True should not block or throw
    assert play_sound("complete", async_play=True) in (True, False)
    assert play_sound("failed", async_play=True) in (True, False)
    assert play_sound("queue", async_play=True) in (True, False)
