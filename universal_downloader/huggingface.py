"""Hugging Face AI model and dataset repository resolver and downloader."""

from __future__ import annotations

import json
import re
import urllib.parse
import urllib.request
from typing import Any, Dict, List, Optional

REPO_ID_REGEX = re.compile(r"^(?:https?://[^/]+/)?([a-zA-Z0-9\-_.]+/[a-zA-Z0-9\-_.]+)")
GGUF_QUANT_REGEX = re.compile(r"\b(Q\d+_[A-Z0-9_]+|F16|BF16|FP16|IQ\d+_[A-Z0-9_]+)\b", re.IGNORECASE)


def parse_repo_id(input_str: str) -> Optional[str]:
    """Parse 'owner/repo-name' from raw ID or Hugging Face URL."""
    clean = (input_str or "").strip().rstrip("/")
    match = REPO_ID_REGEX.match(clean)
    if match:
        return match.group(1)
    return None


def fetch_hf_model(
    repo_id_or_url: str,
    api_token: Optional[str] = None,
    endpoint: str = "https://huggingface.co",
    timeout: float = 15.0,
) -> Optional[Dict[str, Any]]:
    """Fetch model metadata, tags, and downloadable files tree from Hugging Face."""
    repo_id = parse_repo_id(repo_id_or_url)
    if not repo_id:
        return None

    headers = {"User-Agent": "UniversalDownloader/2.0"}
    if api_token:
        headers["Authorization"] = f"Bearer {api_token.strip()}"

    base_url = endpoint.rstrip("/")
    api_url = f"{base_url}/api/models/{repo_id}"
    req = urllib.request.Request(api_url, headers=headers)

    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            data = json.loads(resp.read().decode("utf-8"))
    except Exception:
        return None

    # Fetch file tree
    tree_url = f"{base_url}/api/models/{repo_id}/tree/main"
    tree_req = urllib.request.Request(tree_url, headers=headers)
    files: List[Dict[str, Any]] = []
    quants: set[str] = set()

    try:
        with urllib.request.urlopen(tree_req, timeout=timeout) as resp:
            tree_data = json.loads(resp.read().decode("utf-8"))
            if isinstance(tree_data, list):
                for item in tree_data:
                    if item.get("type") == "file":
                        path = item.get("path", "")
                        is_gguf = path.lower().endswith(".gguf")
                        quant = None
                        if is_gguf:
                            m = GGUF_QUANT_REGEX.search(path)
                            if m:
                                quant = m.group(1).upper()
                                quants.add(quant)

                        files.append(
                            {
                                "path": path,
                                "size": item.get("size", 0),
                                "sha256": item.get("oid"),
                                "is_gguf": is_gguf,
                                "is_safetensors": path.lower().endswith(".safetensors"),
                                "quantization": quant,
                                "download_url": f"{base_url}/{repo_id}/resolve/main/{path}",
                            }
                        )
    except Exception:
        pass

    return {
        "id": repo_id,
        "author": repo_id.split("/")[0],
        "name": repo_id.split("/")[1] if "/" in repo_id else repo_id,
        "pipeline_tag": data.get("pipeline_tag"),
        "downloads": data.get("downloads", 0),
        "likes": data.get("likes", 0),
        "files": files,
        "quantizations": sorted(list(quants)),
    }
