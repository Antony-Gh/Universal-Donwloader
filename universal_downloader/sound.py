"""Audio feedback and notification sound effects engine."""

from __future__ import annotations

import logging
import subprocess
import sys
from typing import Optional

LOGGER = logging.getLogger("universal_downloader")


def play_sound(event: str = "complete", async_play: bool = True) -> bool:
    """Play acoustic notification for events: 'complete', 'failed', 'queue'."""
    ev = event.lower().strip()

    # Windows
    if sys.platform.startswith("win"):
        try:
            import winsound
            flags = winsound.SND_ALIAS
            if async_play:
                flags |= winsound.SND_ASYNC

            if ev in ("complete", "success"):
                winsound.PlaySound("SystemAsterisk", flags)
            elif ev in ("failed", "error"):
                winsound.PlaySound("SystemHand", flags)
            elif ev in ("queue", "all"):
                winsound.PlaySound("SystemExclamation", flags)
            else:
                winsound.PlaySound("SystemDefault", flags)
            return True
        except Exception as exc:
            LOGGER.debug("Windows winsound failed: %s", exc)
            return False

    # macOS
    elif sys.platform == "darwin":
        sound_map = {
            "complete": "/System/Library/Sounds/Glass.aiff",
            "failed": "/System/Library/Sounds/Basso.aiff",
            "queue": "/System/Library/Sounds/Hero.aiff",
        }
        snd_file = sound_map.get(ev, "/System/Library/Sounds/Pop.aiff")
        try:
            cmd = ["afplay", snd_file]
            if async_play:
                subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            else:
                subprocess.run(cmd, check=False, timeout=3)
            return True
        except Exception as exc:
            LOGGER.debug("macOS afplay failed: %s", exc)
            return False

    # Linux
    else:
        sound_map = {
            "complete": "/usr/share/sounds/freedesktop/stereo/complete.oga",
            "failed": "/usr/share/sounds/freedesktop/stereo/dialog-error.oga",
            "queue": "/usr/share/sounds/freedesktop/stereo/service-login.oga",
        }
        snd_file = sound_map.get(ev, "/usr/share/sounds/freedesktop/stereo/bell.oga")
        for player in ("paplay", "pw-cat", "aplay"):
            try:
                cmd = [player, snd_file]
                if async_play:
                    subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                else:
                    subprocess.run(cmd, check=False, timeout=3)
                return True
            except FileNotFoundError:
                continue
            except Exception as exc:
                LOGGER.debug("Linux sound playback error: %s", exc)
                break
        return False
