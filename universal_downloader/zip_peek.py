"""Remote ZIP archive table-of-contents inspection via HTTP Range requests."""

from __future__ import annotations

import io
import struct
import urllib.request
import zlib
from typing import Any, Dict, List, Optional


SIG_LOCAL_HEADER = 0x04034B50
SIG_CENTRAL_DIRECTORY = 0x02014B50
SIG_END_OF_CENTRAL_DIR = 0x06054B50
SIG_ZIP64_LOCATOR = 0x07064B50
SIG_ZIP64_END = 0x06064B50


def fetch_http_range(url: str, start: int, length: int, timeout: float = 15.0) -> bytes:
    """Fetch an exact range of bytes from a remote URL."""
    req = urllib.request.Request(
        url,
        headers={
            "Range": f"bytes={start}-{start + length - 1}",
            "User-Agent": "UniversalDownloader/2.0",
        },
    )
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return resp.read()


def get_remote_content_length(url: str, timeout: float = 10.0) -> int:
    """Fetch content length via HEAD request."""
    req = urllib.request.Request(
        url,
        method="HEAD",
        headers={"User-Agent": "UniversalDownloader/2.0"},
    )
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        length_header = resp.headers.get("Content-Length")
        if length_header:
            return int(length_header)
    return 0


def peek_remote_zip(url: str, timeout: float = 15.0) -> List[Dict[str, Any]]:
    """Inspect and list all entries inside a remote ZIP archive without downloading it."""
    total_len = get_remote_content_length(url, timeout=timeout)
    if total_len <= 22:
        return []

    fetch_len = min(65536, total_len)
    tail_start = total_len - fetch_len
    tail = fetch_http_range(url, tail_start, fetch_len, timeout=timeout)

    eocd_pos = tail.rfind(b"\x50\x4b\x05\x06")
    if eocd_pos < 0:
        return []

    if eocd_pos >= 20 and tail[eocd_pos - 20 : eocd_pos - 16] == b"\x50\x4b\x06\x07":
        loc_pos = eocd_pos - 20
        zip64_end_offset = struct.unpack_from("<Q", tail, loc_pos + 8)[0]
        zip64_bytes = fetch_http_range(url, zip64_end_offset, 56, timeout=timeout)
        if zip64_bytes[:4] != b"\x50\x4b\x06\x06":
            return []
        total_entries = struct.unpack_from("<Q", zip64_bytes, 32)[0]
        cd_len = struct.unpack_from("<Q", zip64_bytes, 40)[0]
        cd_offset = struct.unpack_from("<Q", zip64_bytes, 48)[0]
    else:
        total_entries = struct.unpack_from("<H", tail, eocd_pos + 10)[0]
        cd_len = struct.unpack_from("<I", tail, eocd_pos + 12)[0]
        cd_offset = struct.unpack_from("<I", tail, eocd_pos + 16)[0]

    if cd_len <= 0 or total_entries <= 0:
        return []

    if cd_offset >= tail_start and (cd_offset + cd_len) <= (tail_start + len(tail)):
        local_offset = cd_offset - tail_start
        cd_bytes = tail[local_offset : local_offset + cd_len]
    else:
        cd_bytes = fetch_http_range(url, cd_offset, cd_len, timeout=timeout)

    entries: List[Dict[str, Any]] = []
    ptr = 0
    while ptr + 46 <= len(cd_bytes):
        if cd_bytes[ptr : ptr + 4] != b"\x50\x4b\x01\x02":
            break

        flags, method = struct.unpack_from("<HH", cd_bytes, ptr + 8)
        crc32, comp_size, uncomp_size = struct.unpack_from("<III", cd_bytes, ptr + 16)
        name_len, extra_len, comment_len = struct.unpack_from("<HHH", cd_bytes, ptr + 28)
        local_header_offset = struct.unpack_from("<I", cd_bytes, ptr + 42)[0]

        name = cd_bytes[ptr + 46 : ptr + 46 + name_len].decode("utf-8", errors="replace")

        # Parse ZIP64 extra field if needed
        extra_ptr = ptr + 46 + name_len
        extra_end = extra_ptr + extra_len
        while extra_ptr + 4 <= extra_end:
            tag, tag_len = struct.unpack_from("<HH", cd_bytes, extra_ptr)
            if tag == 0x0001:
                z_ptr = extra_ptr + 4
                if uncomp_size == 0xFFFFFFFF and z_ptr + 8 <= extra_end:
                    uncomp_size = struct.unpack_from("<Q", cd_bytes, z_ptr)[0]
                    z_ptr += 8
                if comp_size == 0xFFFFFFFF and z_ptr + 8 <= extra_end:
                    comp_size = struct.unpack_from("<Q", cd_bytes, z_ptr)[0]
                    z_ptr += 8
                if local_header_offset == 0xFFFFFFFF and z_ptr + 8 <= extra_end:
                    local_header_offset = struct.unpack_from("<Q", cd_bytes, z_ptr)[0]
                break
            extra_ptr += 4 + tag_len

        entries.append(
            {
                "path": name,
                "name": name.rstrip("/\\").split("/")[-1].split("\\")[-1],
                "uncompressed_size": uncomp_size,
                "compressed_size": comp_size,
                "compression_method": method,
                "crc32": crc32,
                "local_header_offset": local_header_offset,
                "is_dir": name.endswith("/") or name.endswith("\\"),
                "is_encrypted": bool(flags & 1),
            }
        )

        ptr += 46 + name_len + extra_len + comment_len

    return entries
