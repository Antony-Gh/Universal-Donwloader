#!/usr/bin/env python3
"""Lightweight, zero-dependency Neon telemetry HTTP proxy for VPS hosting (/opt/universal_downloader).

Accepts client telemetry requests on POST /sql, strictly validates that the query only invokes
allowlisted stored procedures (record_device_heartbeat, record_crash_report,
delete_device_telemetry, get_version_policy, record_extractor_stat) with literal arguments,
enforces rate limits and payload caps, resolves coarse GeoIP country/region in memory without
persisting IP addresses, tracks GET /version-policy traffic, and forwards requests to Neon using
the server-side NEON_DATABASE_URL.
"""

from __future__ import annotations

import argparse
import http.server
import ipaddress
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
    "record_extractor_stat",
})

_RPC_CALL_RE = re.compile(
    r"^\s*SELECT\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*\((.*)\)\s*;?\s*$",
    re.IGNORECASE | re.DOTALL,
)
_NUMBER_RE = re.compile(r"^-?\d+(?:\.\d+)?$")
_UUID_ARG_RE = re.compile(
    r"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})"
)
_COUNTRY_CODE_RE = re.compile(r"^[A-Za-z]{2}$")
_UA_CLIENT_RE = re.compile(
    r"UniversalDownloader(?:[-/]([A-Za-z0-9_]+))?/(\d+\.\d+\.\d+)",
    re.IGNORECASE,
)


def _sql_lit(val: Optional[str]) -> str:
    if not val:
        return "NULL"
    cleaned = val.strip().replace("'", "''")[:64]
    return f"'{cleaned}'" if cleaned else "NULL"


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


DEFAULT_GITHUB_REPO = "Antony-Gh/Universal-Donwloader"
_TAG_URL_VER_RE = re.compile(r"/releases/tag/v?(\d+\.\d+\.\d+)\b", re.IGNORECASE)


def parse_semver_tuple(ver: str) -> Tuple[int, ...]:
    clean = str(ver or "").strip().lstrip("vV")
    clean = re.split(r"[-+]", clean)[0]
    parts: list[int] = []
    for seg in clean.split("."):
        m = re.match(r"^(\d+)", seg.strip())
        if not m:
            break
        parts.append(int(m.group(1)))
    return tuple(parts) if parts else (0,)


class _NoRedirectHandler(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req: Any, fp: Any, code: int, msg: str, headers: Any, newurl: str) -> None:
        return None


def fetch_latest_published_github_version(repo: str, timeout: float = 4.0) -> Optional[str]:
    """Resolve the newest published release tag via github.com/releases/latest redirect (zero API quota)."""
    clean_repo = (repo or "").strip().strip("/")
    if not clean_repo or "/" not in clean_repo:
        return None

    url = f"https://github.com/{clean_repo}/releases/latest"
    opener = urllib.request.build_opener(_NoRedirectHandler())
    req = urllib.request.Request(
        url,
        headers={"User-Agent": "UniversalDownloader-TelemetryWorker/1.1"},
        method="HEAD",
    )
    try:
        with opener.open(req, timeout=timeout) as resp:
            loc = resp.headers.get("Location") or resp.geturl() or ""
    except urllib.error.HTTPError as exc:
        loc = exc.headers.get("Location", "") if exc.headers else ""
    except Exception:
        return None

    m = _TAG_URL_VER_RE.search(loc)
    return m.group(1) if m else None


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


class GeoIPResolver:
    """In-memory coarse country/region resolver (never stores client IP addresses)."""

    def __init__(self, db_path: Optional[str] = None) -> None:
        self._reader: Any = None
        self._backend: Optional[str] = None
        clean = (db_path or "").strip()
        if not clean:
            return
        path = Path(clean)
        if not path.is_file():
            return
        try:
            import geoip2.database  # type: ignore
            self._reader = geoip2.database.Reader(str(path))
            self._backend = "geoip2"
            LOGGER.info("Loaded GeoIP2 database from %s", path)
            return
        except Exception:
            pass
        try:
            import maxminddb  # type: ignore
            self._reader = maxminddb.open_database(str(path))
            self._backend = "maxminddb"
            LOGGER.info("Loaded MaxMind MMDB database from %s", path)
        except Exception:
            pass

    def lookup(self, headers: Any, client_ip: str) -> Tuple[Optional[str], Optional[str]]:
        """Resolve (country_code, region) transiently from reverse-proxy headers or MMDB."""
        for header_name in ("CF-IPCountry", "X-Geo-Country", "X-Country-Code"):
            raw_cc = (headers.get(header_name) or "").strip().upper()
            if _COUNTRY_CODE_RE.match(raw_cc) and raw_cc not in ("XX", "T1"):
                region = (
                    headers.get("X-Geo-Region")
                    or headers.get("CF-Region")
                    or ""
                ).strip()[:64] or None
                return raw_cc, region

        if not self._reader or not client_ip:
            return None, None

        try:
            ip_obj = ipaddress.ip_address(client_ip.strip())
            if ip_obj.is_private or ip_obj.is_loopback or ip_obj.is_reserved or ip_obj.is_multicast:
                return None, None
        except ValueError:
            return None, None

        try:
            if self._backend == "geoip2":
                if hasattr(self._reader, "city"):
                    rec = self._reader.city(client_ip)
                    cc = getattr(rec.country, "iso_code", None)
                    reg = rec.subdivisions.most_specific.name if rec.subdivisions else None
                else:
                    rec = self._reader.country(client_ip)
                    cc = getattr(rec.country, "iso_code", None)
                    reg = None
                return (cc.upper()[:2] if cc else None), (reg[:64] if reg else None)

            if self._backend == "maxminddb":
                rec = self._reader.get(client_ip) or {}
                cc = (rec.get("country") or {}).get("iso_code")
                subdivs = rec.get("subdivisions") or []
                reg = None
                if subdivs and isinstance(subdivs[0], dict):
                    reg = (subdivs[0].get("names") or {}).get("en")
                return (cc.upper()[:2] if cc else None), (str(reg)[:64] if reg else None)
        except Exception:
            pass
        return None, None

    def close(self) -> None:
        try:
            if self._reader and hasattr(self._reader, "close"):
                self._reader.close()
        except Exception:
            pass


def parse_policy_client_info(query_string: str, user_agent: str) -> Tuple[str, str]:
    """Extract (client_version, client_surface) from GET /version-policy query/User-Agent."""
    params = urllib.parse.parse_qs(query_string or "", keep_blank_values=False)
    raw_ver = (params.get("ver") or params.get("version") or [""])[0].strip().lstrip("vV")[:32]
    raw_surface = (params.get("surface") or params.get("platform") or [""])[0].strip()[:32]

    ua_surface = ""
    ua_ver = ""
    ua_match = _UA_CLIENT_RE.search(user_agent or "")
    if ua_match:
        ua_surface = (ua_match.group(1) or "Client").strip()[:32]
        ua_ver = ua_match.group(2).strip()[:32]

    version = raw_ver or ua_ver or "Unknown"
    surface = raw_surface or ua_surface or "Unknown"
    return version, surface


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
        geoip_db_path: Optional[str] = None,
        anonymize_logs: bool = True,
        policy_flush_interval: float = 30.0,
        github_repo: Optional[str] = None,
        github_sync_interval: float = 300.0,
    ) -> None:
        self.neon_database_url = neon_database_url.strip()
        self.neon_telemetry_key = (neon_telemetry_key or "").strip() or None
        self.public_bearer_token = (public_bearer_token or "").strip() or None
        self.max_body_bytes = max_body_bytes
        self.upstream_timeout = upstream_timeout
        self.anonymize_logs = anonymize_logs
        self.geoip = GeoIPResolver(geoip_db_path)
        self.rate_limiter = SlidingWindowRateLimiter(max_requests=rate_limit_per_min, window_seconds=60.0)
        self._policy_cache_lock = threading.Lock()
        self._cached_policy: Optional[Tuple[float, Any]] = None
        self._policy_stats_lock = threading.Lock()
        self._policy_counts_total: int = 0
        self._pending_policy_counts: Dict[Tuple[str, str, str], int] = defaultdict(int)
        self._last_policy_flush: float = time.monotonic()
        self._policy_flush_interval = max(1.0, policy_flush_interval)
        self.github_repo = (github_repo or "").strip() or None
        self._github_sync_interval = max(5.0, github_sync_interval)
        self._last_github_sync: float = 0.0
        self._cached_github_version: Optional[str] = None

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

    def record_device_geo_async(
        self,
        sql_query: str,
        country_code: Optional[str],
        country_region: Optional[str],
    ) -> None:
        """Asynchronously tag device_installs row with coarse GeoIP country/region."""
        if not country_code:
            return
        match = _UUID_ARG_RE.search(sql_query)
        if not match:
            return
        install_uuid = match.group(1)
        geo_sql = (
            f"SELECT update_device_geo('{install_uuid}'::UUID, "
            f"{_sql_lit(country_code)}, {_sql_lit(country_region)});"
        )

        def _worker() -> None:
            try:
                self.execute_upstream_sql(geo_sql)
            except Exception as exc:
                LOGGER.debug("GeoIP update failed cleanly: %s", exc)

        threading.Thread(target=_worker, name="UD-GeoIP", daemon=True).start()

    def record_policy_hit(
        self,
        client_version: str,
        client_surface: str,
        country_code: Optional[str],
    ) -> None:
        """Increment policy-check telemetry and asynchronously flush batched counts to Neon."""
        key = (
            (client_version or "Unknown")[:32],
            (client_surface or "Unknown")[:32],
            (country_code or "Unknown").upper()[:8],
        )
        should_flush = False
        with self._policy_stats_lock:
            self._policy_counts_total += 1
            self._pending_policy_counts[key] += 1
            if (time.monotonic() - self._last_policy_flush) >= self._policy_flush_interval:
                should_flush = True
        if should_flush:
            threading.Thread(target=self.flush_policy_checks, name="UD-PolicyFlush", daemon=True).start()

    def flush_policy_checks(self) -> int:
        """Flush buffered policy-check increments to Neon PostgreSQL."""
        with self._policy_stats_lock:
            if not self._pending_policy_counts:
                return 0
            batch = dict(self._pending_policy_counts)
            self._pending_policy_counts.clear()
            self._last_policy_flush = time.monotonic()

        flushed = 0
        for (ver, surf, cc), count in batch.items():
            sql = (
                f"SELECT record_policy_check({_sql_lit(ver)}, {_sql_lit(surf)}, "
                f"{_sql_lit(cc)}, {int(count)});"
            )
            try:
                status, _ = self.execute_upstream_sql(sql)
                if 200 <= status < 300:
                    flushed += count
            except Exception as exc:
                LOGGER.debug("Policy check flush failed: %s", exc)
        return flushed

    def _persist_latest_version_async(self, new_latest: str) -> None:
        safe_ver = new_latest.strip().lstrip("vV").replace("'", "''")[:32]
        if not safe_ver:
            return
        sql = (
            "UPDATE app_version_policy "
            f"SET latest_version = '{safe_ver}', "
            + rf"sunset_message = regexp_replace(sunset_message, 'v\d+\.\d+\.\d+', 'v{safe_ver}', 'g'), "
            + "updated_at = NOW() "
            "WHERE id = 1;"
        )

        def _worker() -> None:
            try:
                status, _ = self.execute_upstream_sql(sql)
                if 200 <= status < 300:
                    LOGGER.info("Auto-updated Neon app_version_policy.latest_version -> %s", safe_ver)
            except Exception as exc:
                LOGGER.debug("Neon latest_version auto-update failed: %s", exc)

        threading.Thread(target=_worker, name="UD-PolicySync", daemon=True).start()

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

                if isinstance(policy_obj, dict) and self.github_repo:
                    if self._last_github_sync == 0.0 or (now - self._last_github_sync) >= self._github_sync_interval:
                        self._last_github_sync = now
                        gh_ver = fetch_latest_published_github_version(self.github_repo)
                        if gh_ver:
                            self._cached_github_version = gh_ver

                    gh_ver = self._cached_github_version
                    db_ver = str(policy_obj.get("latest_version") or "")
                    if gh_ver and parse_semver_tuple(gh_ver) > parse_semver_tuple(db_ver):
                        policy_obj = dict(policy_obj)
                        policy_obj["latest_version"] = gh_ver
                        sunset = policy_obj.get("sunset_message")
                        if isinstance(sunset, str) and sunset:
                            policy_obj["sunset_message"] = re.sub(r"v\d+\.\d+\.\d+", f"v{gh_ver}", sunset)
                        self._persist_latest_version_async(gh_ver)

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
        server_version = "UDTelemetryProxy/1.1"

        def log_message(self, format: str, *args: Any) -> None:
            if config.anonymize_logs:
                LOGGER.info(format % args)
            else:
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
            parsed_url = urllib.parse.urlparse(self.path)
            path = parsed_url.path
            if path == "/health":
                self._send_json(200, {
                    "status": "ok",
                    "service": "universal-downloader-telemetry",
                    "neon_configured": bool(config.neon_database_url),
                    "geoip_configured": bool(config.geoip._reader),
                    "policy_checks_total": config._policy_counts_total,
                })
                return

            if path == "/version-policy":
                client_ip = self._client_ip()
                if not config.rate_limiter.allow(client_ip):
                    self._send_json(429, {"error": "Rate limit exceeded."})
                    return
                cc, _ = config.geoip.lookup(self.headers, client_ip)
                ver, surface = parse_policy_client_info(
                    parsed_url.query,
                    self.headers.get("User-Agent", ""),
                )
                config.record_policy_hit(ver, surface, cc)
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

            client_ip = self._client_ip()
            if not config.rate_limiter.allow(client_ip):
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
                LOGGER.warning("Blocked disallowed SQL: %s", detail)
                self._send_json(403, {"error": detail})
                return

            cc: Optional[str] = None
            reg: Optional[str] = None
            if detail == "record_device_heartbeat":
                cc, reg = config.geoip.lookup(self.headers, client_ip)

            try:
                status, upstream_raw = config.execute_upstream_sql(query)
                self._send_raw(status, upstream_raw)
                if detail == "record_device_heartbeat" and 200 <= status < 300 and cc:
                    config.record_device_geo_async(query or "", cc, reg)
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
    geoip_db_path = env_get("GEOIP_DB_PATH") or "/opt/universal_downloader/GeoLite2-City.mmdb"
    anonymize_logs = env_get("ANONYMIZE_LOGS", "1").strip().lower() not in ("0", "false", "no")
    raw_github_repo = env_get("GITHUB_REPO", DEFAULT_GITHUB_REPO).strip()
    github_repo = None if raw_github_repo.lower() in ("none", "off", "disabled") else (raw_github_repo or None)

    if not neon_url:
        LOGGER.error("NEON_DATABASE_URL is not set (checked env and %s).", args.env_file)
        return 1

    cfg = WorkerConfig(
        neon_database_url=neon_url,
        neon_telemetry_key=neon_key,
        public_bearer_token=public_token,
        rate_limit_per_min=rate_limit,
        max_body_bytes=max_body,
        geoip_db_path=geoip_db_path,
        anonymize_logs=anonymize_logs,
        github_repo=github_repo,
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
        cfg.flush_policy_checks()
        cfg.geoip.close()
        httpd.server_close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
