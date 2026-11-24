"""Post-download antivirus scan hooks for Windows Defender and ClamAV."""

from __future__ import annotations

import logging
import os
from pathlib import Path
import platform
import shutil
import subprocess
from typing import NamedTuple, Optional

LOGGER = logging.getLogger("universal_downloader")


class ScanResult(NamedTuple):
    status: str  # "clean", "infected", "error", "skipped"
    scanner: str
    details: str

    @property
    def is_clean(self) -> bool:
        return self.status == "clean"

    @property
    def is_infected(self) -> bool:
        return self.status == "infected"


def locate_windows_defender() -> Optional[Path]:
    """Find MpCmdRun.exe in Windows Defender Platform or Program Files."""
    if platform.system().lower() != "windows":
        return None

    # Check Windows Defender Platform folder (active engine)
    platform_dir = Path(r"C:\ProgramData\Microsoft\Windows Defender\Platform")
    if platform_dir.exists() and platform_dir.is_dir():
        try:
            candidates = sorted(
                platform_dir.glob("*/MpCmdRun.exe"),
                key=lambda p: p.parent.name,
                reverse=True,
            )
            if candidates:
                return candidates[0]
        except Exception:
            pass

    classic = Path(r"C:\Program Files\Windows Defender\MpCmdRun.exe")
    if classic.exists():
        return classic

    return None


def scan_file(file_path: Path | str, custom_command: Optional[str] = None) -> ScanResult:
    """Scan a target file with Windows Defender, ClamAV, or custom scanner."""
    target = Path(file_path).resolve()
    if not target.exists() or not target.is_file():
        return ScanResult("skipped", "none", "File does not exist.")

    if custom_command:
        cmd_str = (
            custom_command.replace("{file}", f'"{target}"')
            if "{file}" in custom_command
            else f'{custom_command} "{target}"'
        )
        try:
            res = subprocess.run(cmd_str, shell=True, capture_output=True, text=True, timeout=60)
            status = "clean" if res.returncode == 0 else "infected"
            return ScanResult(status, "custom", res.stdout.strip() or res.stderr.strip())
        except Exception as exc:
            return ScanResult("error", "custom", str(exc))

    os_name = platform.system().lower()
    if os_name == "windows":
        defender = locate_windows_defender()
        if not defender:
            return ScanResult("skipped", "Windows Defender", "MpCmdRun.exe not found.")

        try:
            cmd = [str(defender), "-Scan", "-ScanType", "3", "-File", str(target), "-DisableRemediation"]
            proc = subprocess.run(cmd, capture_output=True, text=True, timeout=60)
            if proc.returncode == 0:
                return ScanResult("clean", "Windows Defender", "No threats found.")
            elif proc.returncode == 2:
                return ScanResult("infected", "Windows Defender", f"Threat detected:\n{proc.stdout.strip()}")
            else:
                return ScanResult("error", "Windows Defender", f"Exit code {proc.returncode}: {proc.stderr.strip()}")
        except Exception as exc:
            return ScanResult("error", "Windows Defender", str(exc))

    # Linux / macOS ClamAV
    clam = shutil.which("clamscan")
    if clam:
        try:
            proc = subprocess.run([clam, "--no-summary", str(target)], capture_output=True, text=True, timeout=60)
            if proc.returncode == 0:
                return ScanResult("clean", "ClamAV", "No threats found.")
            elif proc.returncode == 1:
                return ScanResult("infected", "ClamAV", proc.stdout.strip())
            return ScanResult("error", "ClamAV", proc.stderr.strip())
        except Exception as exc:
            return ScanResult("error", "ClamAV", str(exc))

    return ScanResult("skipped", "none", "No antivirus engine available.")
