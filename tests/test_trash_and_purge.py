from pathlib import Path
import pytest
from universal_downloader.history import (
    clear_history,
    get_history,
    init_db,
    purge_missing_files,
    record_download,
)
from universal_downloader.utils.fs import send_to_trash


def test_send_to_trash(tmp_path: Path):
    test_file = tmp_path / "to_delete.txt"
    test_file.write_text("Hello Trash", encoding="utf-8")
    assert test_file.exists()

    success = send_to_trash(test_file)
    assert success is True
    assert not test_file.exists()


def test_purge_missing_files(tmp_path: Path):
    db_path = tmp_path / "test_history.db"

    # Create real existing file
    existing_file = tmp_path / "exists.mp4"
    existing_file.write_bytes(b"data")

    # Path to non-existent file
    missing_file = tmp_path / "deleted.mp4"

    record_download(db_path, "https://example.com/1", [existing_file], {"title": "Existing"})
    record_download(db_path, "https://example.com/2", [missing_file], {"title": "Missing"})

    hist_before = get_history(db_path)
    assert len(hist_before) == 2

    # Purge missing entries (delete_entry=True)
    purged = purge_missing_files(db_path, delete_entry=True)
    assert purged == 1

    hist_after = get_history(db_path)
    assert len(hist_after) == 1
    assert hist_after[0]["title"] == "Existing"
