"""Persistent SQLite download history storage and query engine."""

from __future__ import annotations

import datetime
import json
import logging
from pathlib import Path
import sqlite3
import tempfile
from typing import Any, Optional

from universal_downloader.paths import get_default_data_dir, is_directory_writable

LOGGER = logging.getLogger("universal_downloader")


def get_db_path(output_dir: Optional[Path] = None) -> Path:
    if output_dir is not None:
        try:
            output_dir.mkdir(parents=True, exist_ok=True)
            if is_directory_writable(output_dir):
                return output_dir / "downloads.db"
        except (PermissionError, OSError):
            LOGGER.warning(
                "Output directory '%s' is not writable; using user data directory for history database",
                output_dir,
            )

    fallback_dir = get_default_data_dir()
    try:
        fallback_dir.mkdir(parents=True, exist_ok=True)
        return fallback_dir / "downloads.db"
    except (PermissionError, OSError):
        temp_dir = Path(tempfile.gettempdir()) / "UniversalDownloader"
        try:
            temp_dir.mkdir(parents=True, exist_ok=True)
            return temp_dir / "downloads.db"
        except (PermissionError, OSError):
            return Path("downloads.db")


def init_db(db_path: Path) -> sqlite3.Connection:
    conn = sqlite3.connect(str(db_path))
    conn.row_factory = sqlite3.Row
    with conn:
        conn.execute(
            """
            CREATE TABLE IF NOT EXISTS downloads (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                url TEXT NOT NULL,
                title TEXT,
                uploader TEXT,
                uploader_id TEXT,
                platform TEXT,
                content_type TEXT,
                duration INTEGER,
                filesize INTEGER,
                format_id TEXT,
                primary_filepath TEXT,
                all_filepaths TEXT,
                thumbnail_url TEXT,
                file_fingerprint TEXT,
                status TEXT NOT NULL,
                error TEXT,
                downloaded_at TEXT NOT NULL
            )
            """
        )
        cols = {row["name"] for row in conn.execute("PRAGMA table_info(downloads)").fetchall()}
        if "file_fingerprint" not in cols:
            conn.execute("ALTER TABLE downloads ADD COLUMN file_fingerprint TEXT")
        conn.execute("CREATE INDEX IF NOT EXISTS idx_downloads_url ON downloads(url)")
        conn.execute("CREATE INDEX IF NOT EXISTS idx_downloads_downloaded_at ON downloads(downloaded_at)")
        conn.execute("CREATE INDEX IF NOT EXISTS idx_downloads_fingerprint ON downloads(file_fingerprint)")
    return conn


def record_download(
    db_path: Path,
    url: str,
    files: list[Path],
    metadata: dict[str, Any],
    status: str = "completed",
    error: Optional[str] = None,
) -> None:
    try:
        conn = init_db(db_path)
        with conn:
            now_iso = datetime.datetime.now(datetime.timezone.utc).isoformat()
            primary_file = str(files[0]) if files else ""
            all_files_json = json.dumps([str(p) for p in files])
            fingerprint = ""
            if files and Path(files[0]).is_file():
                try:
                    from universal_downloader.integrity import compute_fast_fingerprint

                    fingerprint = compute_fast_fingerprint(Path(files[0]))
                except Exception:
                    fingerprint = ""

            conn.execute(
                """
                INSERT INTO downloads (
                    url, title, uploader, uploader_id, platform, content_type,
                    duration, filesize, format_id, primary_filepath, all_filepaths,
                    thumbnail_url, file_fingerprint, status, error, downloaded_at
                ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                """,
                (
                    url,
                    metadata.get("title") or "unknown",
                    metadata.get("uploader") or "unknown",
                    metadata.get("uploader_id") or "unknown",
                    metadata.get("extractor") or metadata.get("platform") or "unknown",
                    metadata.get("content_type") or "video",
                    int(metadata.get("duration") or 0),
                    int(metadata.get("filesize") or metadata.get("filesize_approx") or 0),
                    str(metadata.get("format_id") or ""),
                    primary_file,
                    all_files_json,
                    metadata.get("thumbnail") or "",
                    fingerprint,
                    status,
                    error,
                    now_iso,
                ),
            )
        conn.close()
    except Exception as exc:
        LOGGER.warning("Could not record download to history database: %s", exc)


def get_history(
    db_path: Path,
    limit: int = 50,
    search: Optional[str] = None,
) -> list[dict[str, Any]]:
    if not db_path.exists():
        return []

    try:
        conn = init_db(db_path)
        with conn:
            if search:
                pattern = f"%{search.strip()}%"
                cursor = conn.execute(
                    """
                    SELECT * FROM downloads
                    WHERE title LIKE ? OR uploader LIKE ? OR url LIKE ?
                    ORDER BY id DESC LIMIT ?
                    """,
                    (pattern, pattern, pattern, limit),
                )
            else:
                cursor = conn.execute(
                    "SELECT * FROM downloads ORDER BY id DESC LIMIT ?",
                    (limit,),
                )
            rows = cursor.fetchall()

        results = [dict(row) for row in rows]
        conn.close()
        return results
    except Exception as exc:
        LOGGER.warning("Could not retrieve download history: %s", exc)
        return []


def clear_history(db_path: Path) -> int:
    if not db_path.exists():
        return 0

    try:
        conn = init_db(db_path)
        with conn:
            cursor = conn.execute("DELETE FROM downloads")
            count = max(0, int(cursor.rowcount or 0))
        conn.close()
        return count
    except Exception as exc:
        LOGGER.warning("Could not clear download history: %s", exc)
        return 0


def purge_missing_files(db_path: Path, delete_entry: bool = True) -> int:
    """Scan history and clean up entries whose files were deleted or moved outside the app."""
    if not db_path.exists():
        return 0

    purged_count = 0
    try:
        conn = init_db(db_path)
        with conn:
            cursor = conn.execute("SELECT id, primary_filepath, all_filepaths FROM downloads WHERE status = 'completed'")
            rows = cursor.fetchall()
            ids_to_purge: list[int] = []
            ids_to_mark_missing: list[int] = []

            for row in rows:
                row_id = row["id"]
                p_path = row["primary_filepath"]
                if p_path and not Path(p_path).exists():
                    all_exist = False
                    raw_all = row["all_filepaths"]
                    if raw_all:
                        try:
                            fpaths = json.loads(raw_all)
                            if any(Path(p).exists() for p in fpaths):
                                all_exist = True
                        except Exception:
                            pass
                    if not all_exist:
                        if delete_entry:
                            ids_to_purge.append(row_id)
                        else:
                            ids_to_mark_missing.append(row_id)

            if ids_to_purge:
                conn.executemany("DELETE FROM downloads WHERE id = ?", [(i,) for i in ids_to_purge])
                purged_count += len(ids_to_purge)

            if ids_to_mark_missing:
                conn.executemany("UPDATE downloads SET status = 'missing' WHERE id = ?", [(i,) for i in ids_to_mark_missing])
                purged_count += len(ids_to_mark_missing)

        conn.close()
        return purged_count
    except Exception as exc:
        LOGGER.warning("Could not purge missing files from history: %s", exc)
        return 0
