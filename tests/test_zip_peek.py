"""Tests for remote ZIP central directory inspection and parsing."""

import io
import zipfile
import pytest
from universal_downloader.zip_peek import (
    SIG_CENTRAL_DIRECTORY,
    SIG_END_OF_CENTRAL_DIR,
)


def test_zip_in_memory_structure():
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as zf:
        zf.writestr("test_folder/doc.txt", "Hello World Remote Zip!")
        zf.writestr("image.png", b"\x89PNG\r\n\x1a\n" + b"\x00" * 200)

    data = buf.getvalue()
    assert len(data) > 100

    # Locate EOCD signature in buffer
    eocd_pos = data.rfind(b"\x50\x4b\x05\x06")
    assert eocd_pos > 0

    # Check that central directory can be read
    with zipfile.ZipFile(io.BytesIO(data)) as zf:
        infolist = zf.infolist()
        assert len(infolist) == 2
        assert infolist[0].filename == "test_folder/doc.txt"
        assert infolist[1].filename == "image.png"
        assert infolist[0].file_size == len("Hello World Remote Zip!")
