#!/usr/bin/env python3
"""Lightweight, zero-dependency Neon telemetry HTTP proxy for VPS hosting (/opt/universal_downloader).

Accepts client telemetry requests on POST /sql, strictly validates that the query only invokes
one of the four safe stored procedures (record_device_heartbeat, record_crash_report,
delete_device_telemetry, get_version_policy) with literal arguments, enforces rate limits and
payload caps, and forwards authenticated requests to Neon using the server-side NEON_DATABASE_URL.
"""

from __future__ import annotations

import argparse
import http.server
import json
import logging
import os
import re
import signal
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from collections import defaultdict, deque
from pathlib import Path
from typing import Any, Deque, Dict, Optional, Tuple

logging.basicConfig(
    level=os.environ.get("LOG_LEVEL", "INFO").upper(),
    format="%(asctime)s [%(levelname)s] %(message)s",
)
LOGGER = logging.getLogger("ud-telemetry-worker")

ALLOWED_RPC_FUNCTIONS = frozenset({
    "record_device_heartbeat",
    "record_crash_report",
    "delete_device_telemetry",
    "get_version_policy",
})

_RPC_CALL_RE = re.compile(
    r"^\s*SELECT\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*\((.*)\)\s*;?\s*$",
    re.IGNORECASE | re.DOTALL,
)
_NUMBER_RE = re.compile(r"^-?\d+(?:\.\d+)?$")


def load_env_file(env_path: Path) -> Dict[str, str]:
    """Load simple KEY=VALUE lines from a .env file into a dict without external deps."""
    loaded: Dict[str, str] = {}
    if not env_path.is_file():
        return loaded
    for line in env_path.read_text(encoding="utf-8", errors="ignore").splitlines():
        stripped = line.strip()
        if not stripped or stripped.startswith("#") or "=" not in stripped:
            continue
        key, val = stripped.split("=", 1)
        val = val.strip()
        if len(val) >= 2 and val[0] == val[-1] and val[0] in ("'", '"'):
            val = val[1:-1]
        loaded[key.strip()] = val
    return loaded


def resolve_neon_target(neon_url: str, neon_key: Optional[str] = None) -> Tuple[str, Dict[str, str]]:
    """Resolve upstream Neon HTTPS /sql target and auth headers."""
    clean_url = (neon_url or "").strip()
    clean_key = (neon_key or "").strip()
    headers = {
        "Content-Type": "application/json",
        "User-Agent": "UniversalDownloader-TelemetryWorker/1.0",
    }
    if clean_url.lower().startswith(("postgres://", "postgresql://")):
        parsed = urllib.parse.urlparse(clean_url)
        if not parsed.hostname:
            raise ValueError("Invalid NEON_DATABASE_URL: missing hostname.")
        headers["Neon-Connection-String"] = clean_url
        return f"https://{parsed.hostname}/sql", headers
    if clean_key.lower().startswith(("postgres://", "postgresql://")):
        headers["Neon-Connection-String"] = clean_key
        return clean_url, headers
    if clean_key:
        headers["Authorization"] = f"Bearer {clean_key}"
    return clean_url, headers


def validate_rpc_sql(query: str) -> Tuple[bool, str]:
    """Ensure SQL strictly matches a single scalar-argument RPC call to an allowlisted function."""
    if not isinstance(query, str) or not query.strip():
        return False, "Empty SQL query."

    match = _RPC_CALL_RE.match(query)
    if not match:
        return False, "Only SELECT <allowed_rpc>(...) statements are permitted."

    fn_name = match.group(1).lower()
    if fn_name not in ALLOWED_RPC_FUNCTIONS:
        return False, f"Function '{fn_name}' is not allowlisted."

    arg_str = match.group(2).strip()
    if fn_name == "get_version_policy":
        if arg_str:
            return False, "get_version_policy() takes no arguments."
        return True, fn_name

    if not arg_str:
        return False, f"{fn_name}() requires scalar arguments."

    # Strictly parse comma-separated scalar literals ('...'[::UUID], NULL, numeric)
    i = 0
    n = len(arg_str)
    expect_arg = True
    while i < n:
        while i < n and arg_str[i].isspace():
            i += 1
        if i >= n:
            break

        if not expect_arg:
            if arg_str[i] == ",":
                expect_arg = True
                i += 1
                continue
            return False, "Unexpected token between RPC arguments."

        ch = arg_str[i]
        if ch == "'":
            i += 1
            closed = False
            while i < n:
                if arg_str[i] == "'":
                    if i + 1 < n and arg_str[i + 1] == "'":
                        i += 2
                    else:
                        i += 1
                        closed = True
                        break
                else:
                    i += 1
            if not closed:
                return False, "Unterminated string literal in RPC arguments."

            # Allow optional PostgreSQL ::UUID / ::uuid cast immediately after string literal
            rest = arg_str[i:]
            cast_match = re.match(r"^\s*::\s*UUID\b", rest, re.IGNORECASE)
            if cast_match:
                i += cast_match.end()
            expect_arg = False
            continue

        # Must be NULL or numeric literal up to next comma/whitespace
        start = i
        while i < n and not arg_str[i].isspace() and arg_str[i] != ",":
            i += 1
        token = arg_str[start:i]
        if token.upper() == "NULL" or _NUMBER_RE.match(token):
            expect_arg = False
            continue

        return False, f"Disallowed SQL token in arguments: {token[:32]}"

    if expect_arg:
        return False, "Trailing comma in RPC arguments."

    return True, fn_name


class SlidingWindowRateLimiter:
    """Thread-safe per-IP sliding window rate limiter."""

    def __init__(self, max_requests: int = 60, window_seconds: float = 60.0) -> None:
        self.max_requests = max(1, max_requests)
        self.window_seconds = max(1.0, window_seconds)
        self._hits: Dict[str, Deque[float]] = defaultdict(deque)
        self._lock = threading.Lock()

    def allow(self, client_ip: str) -> bool:
        now = time.monotonic()
        cutoff = now - self.window_seconds
        with self._lock:
            dq = self._hits[client_ip]
            while dq and dq[0] < cutoff:
                dq.popleft()
            if len(dq) >= self.max_requests:
                return False
            dq.append(now)
            return True


class WorkerConfig:
    """Runtime settings for the telemetry proxy HTTP server."""

    def __init__(
        self,
        neon_database_url: str,
        neon_telemetry_key: Optional[str] = None,
        public_bearer_token: Optional[str] = None,
        rate_limit_per_min: int = 60,
        max_body_bytes: int = 16384,
        upstream_timeout: float = 8.0,
    ) -> None:
        self.neon_database_url = neon_database_url.strip()
        self.neon_telemetry_key = (neon_telemetry_key or "").strip() or None
        self.public_bearer_token = (public_bearer_token or "").strip() or None
        self.max_body_bytes = max_body_bytes
        self.upstream_timeout = upstream_timeout
        self.rate_limiter = SlidingWindowRateLimiter(max_requests=rate_limit_per_min, window_seconds=60.0)
        self._policy_cache_lock = threading.Lock()
        self._cached_policy: Optional[Tuple[float, Any]] = None

    def execute_upstream_sql(self, sql_query: str) -> Tuple[int, bytes]:
        if not self.neon_database_url:
            raise RuntimeError("Server missing NEON_DATABASE_URL configuration.")
        target_url, headers = resolve_neon_target(self.neon_database_url, self.neon_telemetry_key)
        payload = json.dumps({"query": sql_query}).encode("utf-8")
        req = urllib.request.Request(target_url, data=payload, headers=headers, method="POST")
        try:
            with urllib.request.urlopen(req, timeout=self.upstream_timeout) as resp:
                return resp.status, resp.read()
        except urllib.error.HTTPError as exc:
            return exc.code, exc.read()

    def get_cached_policy(self) -> Tuple[int, bytes]:
        now = time.monotonic()
        with self._policy_cache_lock:
            if self._cached_policy and (now - self._cached_policy[0]) < 60.0:
                return 200, self._cached_policy[1]
        status, raw = self.execute_upstream_sql("SELECT get_version_policy() AS policy;")
        if 200 <= status < 300:
            try:
                parsed = json.loads(raw.decode("utf-8"))
                rows = parsed.get("rows") or []
                policy_obj = rows[0].get("policy") if rows and isinstance(rows[0], dict) else parsed
                encoded = json.dumps(policy_obj).encode("utf-8")
                with self._policy_cache_lock:
                    self._cached_policy = (now, encoded)
                return 200, encoded
            except Exception:
                pass
        return status, raw


def make_handler_class(config: WorkerConfig):
    """Create a HTTPRequestHandler class bound cleanly to a WorkerConfig instance."""

    class TelemetryProxyHandler(http.server.BaseHTTPRequestHandler):
        server_version = "UDTelemetryProxy/1.0"

        def log_message(self, format: str, *args: Any) -> None:
            LOGGER.info("%s - %s", self._client_ip(), format % args)

        def _client_ip(self) -> str:
            fwd = self.headers.get("X-Forwarded-For", "").split(",")[0].strip()
            real_ip = self.headers.get("X-Real-IP", "").strip()
            return fwd or real_ip or self.client_address[0]

        def _send_json(self, status: int, obj: Any) -> None:
            body = json.dumps(obj).encode("utf-8")
            self._send_raw(status, body)

        def _send_raw(self, status: int, body: bytes, content_type: str = "application/json") -> None:
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(body)

        def do_GET(self) -> None:
            path = urllib.parse.urlparse(self.path).path
            if path == "/health":
                self._send_json(200, {
                    "status": "ok",
                    "service": "universal-downloader-telemetry",
                    "neon_configured": bool(config.neon_database_url),
                })
                return

            if path == "/version-policy":
                if not config.rate_limiter.allow(self._client_ip()):
                    self._send_json(429, {"error": "Rate limit exceeded."})
                    return
                try:
                    status, raw = config.get_cached_policy()
                    self._send_raw(status, raw)
                except Exception as exc:
                    LOGGER.warning("Version policy fetch error: %s", exc)
                    self._send_json(502, {"error": "Upstream database unavailable."})
                return

            self._send_json(404, {"error": "Not found."})

        def do_POST(self) -> None:
            path = urllib.parse.urlparse(self.path).path
            if path != "/sql":
                self._send_json(404, {"error": "Not found."})
                return

            if config.public_bearer_token:
                auth_header = self.headers.get("Authorization", "")
                if auth_header != f"Bearer {config.public_bearer_token}":
                    self._send_json(401, {"error": "Unauthorized."})
                    return

            if not config.rate_limiter.allow(self._client_ip()):
                self._send_json(429, {"error": "Rate limit exceeded."})
                return

            try:
                content_len = int(self.headers.get("Content-Length", "0"))
            except ValueError:
                self._send_json(400, {"error": "Invalid Content-Length."})
                return

            if content_len <= 0 or content_len > config.max_body_bytes:
                status = 413 if content_len > config.max_body_bytes else 400
                self._send_json(status, {"error": f"Request body must be between 1 and {config.max_body_bytes} bytes."})
                return

            raw_body = self.rfile.read(content_len)
            try:
                payload = json.loads(raw_body.decode("utf-8"))
            except Exception:
                self._send_json(400, {"error": "Invalid JSON body."})
                return

            query = payload.get("query") if isinstance(payload, dict) else None
            allowed, detail = validate_rpc_sql(query or "")
            if not allowed:
                LOGGER.warning("Blocked disallowed SQL from %s: %s", self._client_ip(), detail)
                self._send_json(403, {"error": detail})
                return

            try:
                status, upstream_raw = config.execute_upstream_sql(query)
                self._send_raw(status, upstream_raw)
            except Exception as exc:
                LOGGER.warning("Upstream Neon forward error: %s", exc)
                self._send_json(502, {"error": "Upstream telemetry database error."})

    return TelemetryProxyHandler


def main() -> int:
    parser = argparse.ArgumentParser(description="Universal Downloader VPS Telemetry Proxy Worker")
    parser.add_argument("--env-file", type=Path, default=Path("/opt/universal_downloader/.env"))
    parser.add_argument("--host", default=None)
    parser.add_argument("--port", type=int, default=None)
    args = parser.parse_args()

    file_env = load_env_file(args.env_file)

    def env_get(key: str, default: str = "") -> str:
        return os.environ.get(key) or file_env.get(key, default)

    neon_url = env_get("NEON_DATABASE_URL")
    neon_key = env_get("NEON_TELEMETRY_KEY") or None
    public_token = env_get("PUBLIC_BEARER_TOKEN") or None
    host = args.host or env_get("HOST", "127.0.0.1")
    port = args.port or int(env_get("PORT", "8787"))
    rate_limit = int(env_get("RATE_LIMIT_PER_MIN", "60"))
    max_body = int(env_get("MAX_BODY_BYTES", "16384"))

    if not neon_url:
        LOGGER.error("NEON_DATABASE_URL is not set (checked env and %s).", args.env_file)
        return 1

    cfg = WorkerConfig(
        neon_database_url=neon_url,
        neon_telemetry_key=neon_key,
        public_bearer_token=public_token,
        rate_limit_per_min=rate_limit,
        max_body_bytes=max_body,
    )
    httpd = http.server.ThreadingHTTPServer((host, port), make_handler_class(cfg))

    def _handle_signal(_sig: int, _frame: Any) -> None:
        LOGGER.info("Shutting down telemetry proxy worker...")
        threading.Thread(target=httpd.shutdown, daemon=True).start()

    signal.signal(signal.SIGTERM, _handle_signal)
    signal.signal(signal.SIGINT, _handle_signal)

    LOGGER.info("Universal Downloader Telemetry Worker listening on http://%s:%d (Neon configured)", host, port)
    try:
        httpd.serve_forever()
    finally:
        httpd.server_close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
