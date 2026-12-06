#!/usr/bin/env python3
"""Automated Neon Serverless PostgreSQL schema provisioner for Universal Media Downloader.

Executes scripts/neon_schema.sql statement-by-statement over Neon's SQL-over-HTTPS
API using a standard Neon connection string (`postgresql://...`) — no psql or extra
Python database packages required.

Usage:
    python scripts/setup_neon_db.py
    python scripts/setup_neon_db.py --dsn "postgresql://user:pass@ep-xyz.neon.tech/neondb?sslmode=require" --write-env
    python scripts/setup_neon_db.py --dry-run
"""

from __future__ import annotations

import argparse
import getpass
import json
import os
import re
import sys
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any, List, Optional, Tuple

REPO_ROOT = Path(__file__).resolve().parent.parent
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))

from universal_downloader.telemetry import resolve_neon_http_request

DEFAULT_SCHEMA_PATH = REPO_ROOT / "scripts" / "neon_schema.sql"
DEFAULT_POLICY_PATH = REPO_ROOT / "version_policy.json"
DEFAULT_ENV_PATH = REPO_ROOT / ".env"
_DOLLAR_TAG_RE = re.compile(r"\$([A-Za-z_][A-Za-z0-9_]*)?\$")


def _parse_semver_tuple(ver: str) -> tuple[int, ...]:
    clean = str(ver or "").strip().lstrip("vV")
    clean = re.split(r"[-+]", clean)[0]
    nums: list[int] = []
    for part in clean.split("."):
        m = re.match(r"^(\d+)", part.strip())
        if not m:
            break
        nums.append(int(m.group(1)))
    return tuple(nums) if nums else (0,)


def _sql_text_literal(val: str) -> str:
    return "'" + str(val).replace("'", "''") + "'"


def sync_version_policy(
    dsn_or_url: str,
    auth_token: Optional[str] = None,
    version_override: Optional[str] = None,
    policy_path: Path = DEFAULT_POLICY_PATH,
    timeout: float = 15.0,
) -> dict[str, Any]:
    """Sync live Neon `app_version_policy` row from version_policy.json (and optional release version).

    Never downgrades an existing higher `latest_version` in Neon unless it is older than target.
    """
    policy: dict[str, Any] = {}
    if policy_path.is_file():
        try:
            policy = json.loads(policy_path.read_text(encoding="utf-8"))
        except Exception:
            policy = {}

    target_latest = str(version_override or policy.get("latest_version") or "").strip().lstrip("vV")
    if not target_latest:
        raise ValueError("Missing latest_version (provide --version or valid version_policy.json).")

    min_supported = str(policy.get("min_supported_version") or "5.2.0").strip().lstrip("vV")
    sunset_msg = str(
        policy.get("sunset_message")
        or f"This version of Universal Media Downloader is deprecated and no longer supported. Please update to v{target_latest}+ to continue downloading media."
    )
    if version_override:
        sunset_msg = re.sub(r"v\d+\.\d+\.\d+", f"v{target_latest}", sunset_msg)
    download_url = str(policy.get("download_url") or "https://github.com/Antony-Gh/Universal-Donwloader/releases/latest")
    enforcement = str(policy.get("enforcement_mode") or "block").strip().lower()
    if enforcement not in ("block", "warn", "allow"):
        enforcement = "block"
    blocked_list = [str(v).strip().lstrip("vV") for v in (policy.get("blocked_versions") or []) if str(v).strip()]

    # Inspect current live policy so we never downgrade if Neon already points to a newer release
    current_db_policy: dict[str, Any] = {}
    try:
        cur_res = execute_neon_sql(dsn_or_url, auth_token, "SELECT get_version_policy() AS policy;", timeout=timeout)
        rows = cur_res.get("rows") if isinstance(cur_res, dict) else None
        if rows and isinstance(rows[0], dict):
            raw_p = rows[0].get("policy")
            if isinstance(raw_p, dict):
                current_db_policy = raw_p
    except Exception:
        current_db_policy = {}

    cur_latest = str(current_db_policy.get("latest_version") or "").strip().lstrip("vV")
    if cur_latest and _parse_semver_tuple(cur_latest) > _parse_semver_tuple(target_latest):
        target_latest = cur_latest
        sunset_msg = re.sub(r"v\d+\.\d+\.\d+", f"v{target_latest}", sunset_msg)

    cur_blocked = current_db_policy.get("blocked_versions")
    if isinstance(cur_blocked, list) and cur_blocked and not blocked_list:
        blocked_list = [str(v).strip().lstrip("vV") for v in cur_blocked if str(v).strip()]

    if blocked_list:
        arr_sql = "ARRAY[" + ", ".join(_sql_text_literal(item) for item in blocked_list) + "]::TEXT[]"
    else:
        arr_sql = "ARRAY[]::TEXT[]"

    upsert_sql = (
        "INSERT INTO app_version_policy "
        "(id, min_supported_version, latest_version, blocked_versions, sunset_message, download_url, enforcement_mode, updated_at) "
        f"VALUES (1, {_sql_text_literal(min_supported)}, {_sql_text_literal(target_latest)}, "
        f"{arr_sql}, {_sql_text_literal(sunset_msg)}, {_sql_text_literal(download_url)}, "
        f"{_sql_text_literal(enforcement)}, NOW()) "
        "ON CONFLICT (id) DO UPDATE SET "
        "min_supported_version = EXCLUDED.min_supported_version, "
        "latest_version = EXCLUDED.latest_version, "
        "blocked_versions = EXCLUDED.blocked_versions, "
        "sunset_message = EXCLUDED.sunset_message, "
        "download_url = EXCLUDED.download_url, "
        "enforcement_mode = EXCLUDED.enforcement_mode, "
        "updated_at = NOW();"
    )
    execute_neon_sql(dsn_or_url, auth_token, upsert_sql, timeout=timeout)
    verify = execute_neon_sql(dsn_or_url, auth_token, "SELECT get_version_policy() AS policy;", timeout=timeout)
    return verify if isinstance(verify, dict) else {"latest_version": target_latest}


def normalize_dsn(raw: str) -> str:
    """Clean pasted connection strings (e.g. `psql 'postgresql://...'`) into a bare URL/DSN."""
    text = (raw or "").strip()
    if text.lower().startswith("psql "):
        text = text[5:].strip()
    if (len(text) >= 2) and (text[0] == text[-1]) and text[0] in ("'", '"'):
        text = text[1:-1].strip()
    return text


def split_sql_statements(sql_text: str) -> List[str]:
    """Split a PostgreSQL script into executable top-level SQL statements.

    Handles `--` comments, nested `/* ... */` block comments, quoted strings,
    and PL/pgSQL dollar-quoted bodies (`$$ ... $$` or `$tag$ ... $tag$`).
    """
    statements: List[str] = []
    buf: List[str] = []
    n = len(sql_text)
    i = 0
    in_single = False
    in_double = False
    block_depth = 0
    dollar_tag: Optional[str] = None

    while i < n:
        ch = sql_text[i]
        nxt = sql_text[i + 1] if i + 1 < n else ""

        if block_depth > 0:
            if ch == "/" and nxt == "*":
                block_depth += 1
                i += 2
            elif ch == "*" and nxt == "/":
                block_depth -= 1
                i += 2
            else:
                i += 1
            continue

        if dollar_tag is not None:
            if sql_text.startswith(dollar_tag, i):
                buf.append(dollar_tag)
                i += len(dollar_tag)
                dollar_tag = None
            else:
                buf.append(ch)
                i += 1
            continue

        if in_single:
            buf.append(ch)
            if ch == "'" and nxt == "'":
                buf.append(nxt)
                i += 2
            elif ch == "'":
                in_single = False
                i += 1
            else:
                i += 1
            continue

        if in_double:
            buf.append(ch)
            if ch == '"' and nxt == '"':
                buf.append(nxt)
                i += 2
            elif ch == '"':
                in_double = False
                i += 1
            else:
                i += 1
            continue

        if ch == "-" and nxt == "-":
            newline_idx = sql_text.find("\n", i + 2)
            i = n if newline_idx == -1 else newline_idx + 1
            buf.append("\n")
            continue

        if ch == "/" and nxt == "*":
            block_depth = 1
            i += 2
            continue

        if ch == "$":
            m = _DOLLAR_TAG_RE.match(sql_text, i)
            if m:
                dollar_tag = m.group(0)
                buf.append(dollar_tag)
                i += len(dollar_tag)
                continue

        if ch == "'":
            in_single = True
            buf.append(ch)
            i += 1
            continue

        if ch == '"':
            in_double = True
            buf.append(ch)
            i += 1
            continue

        if ch == ";":
            stmt = "".join(buf).strip()
            if stmt:
                statements.append(stmt)
            buf = []
            i += 1
            continue

        buf.append(ch)
        i += 1

    trailing = "".join(buf).strip()
    if trailing:
        statements.append(trailing)
    return statements


def _summarize_statement(stmt: str) -> str:
    first_line = " ".join(stmt.split())
    return (first_line[:68] + "...") if len(first_line) > 71 else first_line


def execute_neon_sql(
    endpoint_url: str,
    auth_token: Optional[str],
    sql_query: str,
    timeout: float = 15.0,
) -> Any:
    """Execute a single SQL statement against Neon's HTTPS /sql endpoint."""
    target_url, headers = resolve_neon_http_request(endpoint_url, auth_token)
    body = json.dumps({"query": sql_query}).encode("utf-8")
    req = urllib.request.Request(target_url, data=body, headers=headers, method="POST")
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            raw = resp.read().decode("utf-8", errors="replace")
            return json.loads(raw) if raw.strip() else {}
    except urllib.error.HTTPError as exc:
        err_body = exc.read().decode("utf-8", errors="replace").strip()
        raise RuntimeError(f"HTTP {exc.code} executing SQL: {err_body or exc.reason}") from exc


def _load_dotenv_map(env_path: Path) -> dict[str, str]:
    values: dict[str, str] = {}
    if not env_path.is_file():
        return values
    for line in env_path.read_text(encoding="utf-8", errors="ignore").splitlines():
        stripped = line.strip()
        if not stripped or stripped.startswith("#") or "=" not in stripped:
            continue
        k, v = stripped.split("=", 1)
        values[k.strip()] = normalize_dsn(v.strip())
    return values


def write_env_file(env_path: Path, dsn_or_url: str, token: Optional[str] = None) -> None:
    """Create or update NEON_DATABASE_URL (and NEON_TELEMETRY_KEY if provided) in .env."""
    lines = env_path.read_text(encoding="utf-8").splitlines() if env_path.is_file() else []
    updated_url = False
    updated_key = False
    new_lines: List[str] = []

    for line in lines:
        key_part = line.split("=", 1)[0].strip() if "=" in line and not line.lstrip().startswith("#") else None
        if key_part == "NEON_DATABASE_URL":
            new_lines.append(f"NEON_DATABASE_URL={dsn_or_url}")
            updated_url = True
        elif key_part == "NEON_TELEMETRY_KEY" and token:
            new_lines.append(f"NEON_TELEMETRY_KEY={token}")
            updated_key = True
        else:
            new_lines.append(line)

    if not updated_url:
        new_lines.append(f"NEON_DATABASE_URL={dsn_or_url}")
    if token and not updated_key:
        new_lines.append(f"NEON_TELEMETRY_KEY={token}")

    env_path.write_text("\n".join(new_lines) + "\n", encoding="utf-8")


def run_setup(
    dsn_or_url: str,
    auth_token: Optional[str] = None,
    schema_path: Path = DEFAULT_SCHEMA_PATH,
    timeout: float = 15.0,
) -> Tuple[int, Any]:
    """Apply scripts/neon_schema.sql and verify tables/views/functions are live."""
    sql_text = schema_path.read_text(encoding="utf-8")
    statements = split_sql_statements(sql_text)
    if not statements:
        raise RuntimeError(f"No SQL statements found in {schema_path}")

    print(f"Applying {len(statements)} SQL statement(s) from {schema_path.name} to Neon...")
    for idx, stmt in enumerate(statements, start=1):
        print(f"  [{idx}/{len(statements)}] {_summarize_statement(stmt)}")
        execute_neon_sql(dsn_or_url, auth_token, stmt, timeout=timeout)

    print("Verifying installed schema & analytics views...")
    policy_res = execute_neon_sql(dsn_or_url, auth_token, "SELECT get_version_policy() AS policy;", timeout=timeout)
    stats_res = execute_neon_sql(dsn_or_url, auth_token, "SELECT * FROM v_device_stats;", timeout=timeout)
    print(f"[OK] Neon schema ready! Devices stats check: {stats_res}")
    return len(statements), policy_res


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Provision Neon Serverless Postgres tables, views, and functions for Universal Media Downloader."
    )
    parser.add_argument("--dsn", default=None, help="Neon postgresql:// connection string or /sql endpoint URL")
    parser.add_argument("--key", default=None, help="Optional Neon connection string / bearer token")
    parser.add_argument("--schema", type=Path, default=DEFAULT_SCHEMA_PATH, help="Path to neon_schema.sql")
    parser.add_argument("--policy-file", type=Path, default=DEFAULT_POLICY_PATH, help="Path to version_policy.json")
    parser.add_argument("--version", default=None, help="Explicit latest_version to sync into app_version_policy")
    parser.add_argument("--sync-policy", action="store_true", help="Update live Neon app_version_policy from version_policy.json / --version")
    parser.add_argument("--env-file", type=Path, default=DEFAULT_ENV_PATH, help="Optional .env file path")
    parser.add_argument("--write-env", action="store_true", help="Save NEON_DATABASE_URL into .env after setup")
    parser.add_argument("--dry-run", action="store_true", help="Parse and list SQL statements without executing")
    args = parser.parse_args()

    if args.dry_run:
        stmts = split_sql_statements(args.schema.read_text(encoding="utf-8"))
        print(f"Parsed {len(stmts)} executable SQL statement(s) cleanly from {args.schema}:")
        for idx, stmt in enumerate(stmts, start=1):
            print(f"  [{idx:02d}] {_summarize_statement(stmt)}")
        return 0

    dotenv = _load_dotenv_map(args.env_file)
    dsn = normalize_dsn(
        args.dsn
        or os.environ.get("NEON_DATABASE_URL")
        or os.environ.get("DATABASE_URL")
        or dotenv.get("NEON_DATABASE_URL", "")
        or dotenv.get("DATABASE_URL", "")
    )
    token = normalize_dsn(
        args.key
        or os.environ.get("NEON_TELEMETRY_KEY", "")
        or dotenv.get("NEON_TELEMETRY_KEY", "")
    ) or None

    if not dsn:
        print("Paste your Neon Postgres connection string (postgresql://user:pass@ep-...neon.tech/neondb?sslmode=require):")
        dsn = normalize_dsn(getpass.getpass("Neon DSN (input hidden): "))
        if not dsn:
            print("[ERROR] No Neon connection string provided.", file=sys.stderr)
            return 1

    if args.sync_policy:
        result = sync_version_policy(
            dsn,
            auth_token=token,
            version_override=args.version,
            policy_path=args.policy_file,
        )
        print(f"[OK] Live Neon app_version_policy synced: {json.dumps(result)}")
        return 0

    run_setup(dsn, auth_token=token, schema_path=args.schema)
    sync_version_policy(dsn, auth_token=token, version_override=args.version, policy_path=args.policy_file)

    if args.write_env:
        write_env_file(args.env_file, dsn, token)
        print(f"[OK] Saved NEON_DATABASE_URL into {args.env_file} (keep this file untracked!).")

    print("\nNext: run `python downloader.py --analytics` or `python downloader.py --privacy` to test live queries.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
