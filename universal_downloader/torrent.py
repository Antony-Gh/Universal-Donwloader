"""BitTorrent and Magnet link ingestion and download manager via aria2c."""

from __future__ import annotations

import logging
from pathlib import Path
import re
import shutil
import subprocess
from typing import Any, Callable, Dict, List, Optional
import urllib.parse

from universal_downloader.models import DownloadResult
from universal_downloader.updater import ensure_aria2

LOGGER = logging.getLogger("universal_downloader.torrent")


def is_torrent_target(target: str) -> bool:
    """Return True if target is a magnet link or .torrent file/URL."""
    if not target or not isinstance(target, str):
        return False
    t = target.strip()
    if t.lower().startswith("magnet:?"):
        return True
    path_clean = t.split("?")[0].lower()
    if path_clean.endswith(".torrent"):
        return True
    try:
        p = Path(t)
        if p.is_file() and p.suffix.lower() == ".torrent":
            return True
    except Exception:
        pass
    return False


def parse_magnet_info(magnet_uri: str) -> Dict[str, Any]:
    """Parse display name, hash, and trackers from a magnet URI."""
    info: Dict[str, Any] = {"title": "Torrent Download", "hash": "", "trackers": []}
    if not magnet_uri.lower().startswith("magnet:?"):
        return info

    parsed = urllib.parse.urlparse(magnet_uri)
    query = urllib.parse.parse_qs(parsed.query)

    if "dn" in query and query["dn"]:
        info["title"] = query["dn"][0]
    elif "xt" in query and query["xt"]:
        xt = query["xt"][0]
        # e.g. urn:btih:ABCDEF123456
        parts = xt.split(":")
        hash_val = parts[-1] if parts else xt
        info["hash"] = hash_val
        info["title"] = f"Torrent [{hash_val[:10]}]"

    if "tr" in query:
        info["trackers"] = query["tr"]

    return info


def build_aria2_torrent_cmd(
    target: str,
    output_dir: Path,
    seed_time: int = 0,
    limit_rate: Optional[str] = None,
    aria2_path: Optional[Path] = None,
) -> List[str]:
    """Build the command line arguments for aria2c torrent download."""
    bin_path = str(aria2_path) if aria2_path else (shutil.which("aria2c") or "aria2c")
    cmd = [
        bin_path,
        target,
        f"--dir={output_dir.resolve()}",
        f"--seed-time={seed_time}",
        "--summary-interval=1",
        "--bt-stop-timeout=300",
        "--max-connection-per-server=16",
        "--split=16",
        "--min-split-size=1M",
        "--enable-dht=true",
        "--enable-peer-exchange=true",
        "--bt-enable-lpd=true",
        "--follow-torrent=mem",
    ]
    if limit_rate:
        cmd.append(f"--max-download-limit={limit_rate}")
    return cmd


def download_torrent(
    target: str,
    output_dir: Path,
    seed_time: int = 0,
    limit_rate: Optional[str] = None,
    timeout: int = 1800,
    callback: Optional[Callable[[Dict[str, Any]], None]] = None,
) -> DownloadResult:
    """Download a BitTorrent magnet link or .torrent file using aria2c."""
    aria2_bin = ensure_aria2()
    if not aria2_bin:
        raise RuntimeError(
            "aria2c executable not found on PATH or in local bin. "
            "Please ensure aria2 is available to download BitTorrent magnet links."
        )

    output_dir = Path(output_dir)
    output_dir.mkdir(parents=True, exist_ok=True)

    meta = parse_magnet_info(target) if target.lower().startswith("magnet:?") else {"title": Path(target.split("?")[0]).stem}
    cmd = build_aria2_torrent_cmd(
        target=target,
        output_dir=output_dir,
        seed_time=seed_time,
        limit_rate=limit_rate,
        aria2_path=aria2_bin,
    )

    LOGGER.info("Starting aria2c BitTorrent download for %s", meta.get("title"))
    before_files = set(output_dir.glob("**/*"))

    proc = subprocess.Popen(
        cmd,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        encoding="utf-8",
        errors="replace",
    )

    progress_pattern = re.compile(r"\((\d+)%\)\s+CN:(\d+)\s+DL:([^\s]+)\s+ETA:([^\s\]]+)")

    try:
        while True:
            line = proc.stdout.readline() if proc.stdout else ""
            if not line and proc.poll() is not None:
                break
            if not line:
                continue

            match = progress_pattern.search(line)
            if match and callback:
                pct = int(match.group(1))
                speed = match.group(3)
                eta = match.group(4)
                callback({
                    "status": "downloading",
                    "progress": pct,
                    "speed": speed,
                    "eta": eta,
                    "title": meta.get("title"),
                })
    finally:
        if proc.poll() is None:
            proc.terminate()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()

    if proc.returncode != 0:
        raise RuntimeError(f"aria2c exited with code {proc.returncode} during torrent download.")

    after_files = set(output_dir.glob("**/*"))
    new_files = [f for f in (after_files - before_files) if f.is_file() and not f.name.endswith(".aria2")]
    if not new_files:
        # Fallback to finding recently modified file in output dir
        all_files = [f for f in output_dir.glob("**/*") if f.is_file() and not f.name.endswith(".aria2")]
        if all_files:
            new_files = [max(all_files, key=lambda f: f.stat().st_mtime)]

    return DownloadResult(
        success=True,
        url=target,
        files=new_files,
        metadata={
            "title": meta.get("title", "Torrent Download"),
            "platform": "torrent",
            "protocol": "bittorrent",
        },
    )
