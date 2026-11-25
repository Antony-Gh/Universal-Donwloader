"""Time-of-day Speed Schedule and Peak / Off-Peak bandwidth limiter."""

from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime, time
import logging
from typing import Optional

LOGGER = logging.getLogger("universal_downloader.speed_schedule")


@dataclass
class SpeedScheduleRule:
    """Represents a time-of-day peak window and associated download rate limits."""
    peak_start: time = time(9, 0)
    peak_end: time = time(18, 0)
    peak_rate: str = "2M"
    offpeak_rate: Optional[str] = None
    enabled: bool = True

    @classmethod
    def from_window_string(
        cls,
        window: str = "09:00-18:00",
        peak_rate: str = "2M",
        offpeak_rate: Optional[str] = None,
        enabled: bool = True,
    ) -> SpeedScheduleRule:
        """Parse window formatted as 'HH:MM-HH:MM' (e.g. '09:00-18:00' or '22:00-06:00')."""
        start_t = time(9, 0)
        end_t = time(18, 0)
        if window and "-" in window:
            parts = window.split("-", 1)
            try:
                sh, sm = map(int, parts[0].strip().split(":", 1))
                eh, em = map(int, parts[1].strip().split(":", 1))
                start_t = time(sh, sm)
                end_t = time(eh, em)
            except Exception as exc:
                LOGGER.debug("Could not parse speed schedule window %s: %s; using defaults.", window, exc)

        clean_offpeak = None
        if offpeak_rate and offpeak_rate.strip().lower() not in {"0", "none", "max", "unlimited"}:
            clean_offpeak = offpeak_rate.strip()

        return cls(
            peak_start=start_t,
            peak_end=end_t,
            peak_rate=peak_rate.strip() or "2M",
            offpeak_rate=clean_offpeak,
            enabled=enabled,
        )

    def is_peak(self, current_time: Optional[time] = None) -> bool:
        """Check whether the given time falls within the peak schedule window."""
        t = current_time or datetime.now().time()
        if self.peak_start <= self.peak_end:
            # Daytime window (e.g. 09:00 to 18:00)
            return self.peak_start <= t < self.peak_end
        else:
            # Overnight window (e.g. 22:00 to 06:00)
            return t >= self.peak_start or t < self.peak_end

    def get_effective_rate(self, current_time: Optional[time] = None) -> Optional[str]:
        """Return the active bandwidth limit string for the current time."""
        if not self.enabled:
            return None
        return self.peak_rate if self.is_peak(current_time) else self.offpeak_rate
