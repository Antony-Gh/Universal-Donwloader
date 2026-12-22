#!/usr/bin/env python3
"""Maintainer analytics & device telemetry viewer for Universal Media Downloader.

Queries Neon Serverless PostgreSQL directly over HTTPS (/sql) using NEON_DATABASE_URL
from environment or .env (never shipped in end-user binaries), combines it with public
GitHub release download stats, and displays full device inventory, breakdowns, crash
reports, and the active remote version policy.

Usage:
    python scripts/view_analytics.py
    python scripts/view_analytics.py --all --full-ids
    python scripts/view_analytics.py --device-type Android --limit 100
    python scripts/view_analytics.py --crashes --full-traces
    python scripts/view_analytics.py --device 9f3c1a
    python scripts/view_analytics.py --json
    python scripts/view_analytics.py --export-csv ./analytics_export
"""

from __future__ import annotations

import argparse
import csv
import json
import os
import sys
import threading
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple

REPO_ROOT = Path(__file__).resolve().parent.parent
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))

from universal_downloader.telemetry import (  # noqa: E402
    _safe_float,
    _safe_int,
    _sql_escape,
    fetch_github_release_stats,
    resolve_neon_http_request,
)

DEFAULT_ENV_PATH = REPO_ROOT / ".env"


def load_dotenv_file(env_path: Path = DEFAULT_ENV_PATH) -> Dict[str, str]:
    """Read simple KEY=VALUE lines from a local .env file without external packages."""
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


def resolve_credentials(
    dsn_override: Optional[str] = None,
    key_override: Optional[str] = None,
    env_path: Path = DEFAULT_ENV_PATH,
) -> Tuple[Optional[str], Optional[str]]:
    """Resolve maintainer Neon connection string / URL from CLI args, env vars, or .env."""
    dotenv = load_dotenv_file(env_path)
    dsn = (
        (dsn_override or "").strip()
        or os.environ.get("NEON_DATABASE_URL", "").strip()
        or dotenv.get("NEON_DATABASE_URL", "").strip()
    )
    key = (
        (key_override or "").strip()
        or os.environ.get("NEON_TELEMETRY_KEY", "").strip()
        or dotenv.get("NEON_TELEMETRY_KEY", "").strip()
    )
    return (dsn or None), (key or None)


def execute_neon_sql(
    endpoint_url: str,
    sql_query: str,
    auth_token: Optional[str] = None,
    timeout: float = 12.0,
) -> List[Dict[str, Any]]:
    """Execute a single SQL statement against Neon /sql and return normalized row dicts."""
    target_url, headers = resolve_neon_http_request(endpoint_url, auth_token)
    payload = json.dumps({"query": sql_query}).encode("utf-8")
    req = urllib.request.Request(target_url, data=payload, headers=headers, method="POST")
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            raw = resp.read().decode("utf-8")
    except urllib.error.HTTPError as exc:
        err_body = exc.read().decode("utf-8", errors="replace").strip()
        raise RuntimeError(f"Neon SQL HTTP {exc.code}: {err_body or exc.reason}") from exc
    except urllib.error.URLError as exc:
        raise RuntimeError(f"Neon connection failed: {exc.reason}") from exc

    parsed = json.loads(raw)
    rows = parsed.get("rows") or []
    if not rows:
        return []
    if isinstance(rows[0], dict):
        return rows
    fields = [f.get("name") if isinstance(f, dict) else str(f) for f in (parsed.get("fields") or [])]
    if not fields:
        return [{"col_" + str(i): v for i, v in enumerate(r)} for r in rows]
    return [dict(zip(fields, row)) for row in rows]


def build_device_where_clause(
    device_prefix: Optional[str] = None,
    device_type: Optional[str] = None,
    version: Optional[str] = None,
    friend: Optional[str] = None,
    search: Optional[str] = None,
) -> str:
    """Construct a sanitized SQL WHERE clause for filtering device_installs."""
    clauses: List[str] = []
    if device_prefix:
        clean = _sql_escape(device_prefix.strip().lower())
        clauses.append(f"LOWER(install_id::TEXT) LIKE '{clean}%'")
    if device_type:
        clean = _sql_escape(device_type.strip().lower())
        clauses.append(f"LOWER(device_type) = '{clean}'")
    if version:
        clean = _sql_escape(version.strip().lstrip("vV"))
        clauses.append(f"app_version = '{clean}'")
    if friend:
        clean = _sql_escape(friend.strip().lower())
        clauses.append(f"LOWER(COALESCE(friend_tag, '')) = '{clean}'")
    if search:
        clean = _sql_escape(search.strip().lower())
        clauses.append(
            "("
            f"LOWER(COALESCE(device_model, '')) LIKE '%{clean}%' "
            f"OR LOWER(COALESCE(os_name, '')) LIKE '%{clean}%' "
            f"OR LOWER(COALESCE(locale, '')) LIKE '%{clean}%' "
            f"OR LOWER(COALESCE(timezone, '')) LIKE '%{clean}%' "
            f"OR LOWER(COALESCE(friend_tag, '')) LIKE '%{clean}%' "
            f"OR LOWER(install_id::TEXT) LIKE '%{clean}%'"
            ")"
        )
    return ("WHERE " + " AND ".join(clauses)) if clauses else ""


def collect_all_analytics(
    endpoint_url: str,
    auth_token: Optional[str] = None,
    *,
    include_github: bool = True,
    limit: Optional[int] = 50,
    crash_limit: Optional[int] = 25,
    device_prefix: Optional[str] = None,
    device_type: Optional[str] = None,
    version: Optional[str] = None,
    friend: Optional[str] = None,
    search: Optional[str] = None,
) -> Dict[str, Any]:
    """Fetch complete Neon telemetry, devices, crashes, version policy, and GitHub stats."""
    github_stats = fetch_github_release_stats() if include_github else None

    stats_rows = execute_neon_sql(endpoint_url, "SELECT * FROM v_device_stats;", auth_token)
    extra_rows = execute_neon_sql(
        endpoint_url,
        (
            "SELECT "
            "COALESCE(SUM(heartbeat_count), 0) AS total_heartbeats, "
            "COUNT(*) FILTER (WHERE last_seen_at >= NOW() - INTERVAL '24 hours') AS active_last_24_hours, "
            "COUNT(*) FILTER (WHERE LOWER(COALESCE(client_surface, '')) = 'github actions' "
            "OR LOWER(COALESCE(friend_tag, '')) = 'github-actions' "
            "OR LOWER(COALESCE(device_model, '')) LIKE '%github actions%' "
            "OR LOWER(COALESCE(device_model, '')) LIKE '%microsoft corporation virtual machine%') AS github_actions_devices, "
            "(SELECT COUNT(*) FROM app_crash_reports) AS total_crashes, "
            "(SELECT COUNT(*) FROM app_crash_reports WHERE occurred_at >= NOW() - INTERVAL '7 days') AS crashes_last_7_days "
            "FROM device_installs;"
        ),
        auth_token,
    )

    summary: Dict[str, Any] = dict(stats_rows[0]) if stats_rows else {}
    if extra_rows:
        summary.update(extra_rows[0])

    where_sql = build_device_where_clause(
        device_prefix=device_prefix,
        device_type=device_type,
        version=version,
        friend=friend,
        search=search,
    )
    limit_sql = f" LIMIT {max(1, int(limit))}" if limit is not None and int(limit) > 0 else ""
    devices = execute_neon_sql(
        endpoint_url,
        (
            "SELECT install_id::TEXT AS install_id, device_type, os_name, device_model, "
            "app_version, client_surface, country_code, country_region, locale, timezone, "
            "cpu_cores, cpu_arch, cpu_brand, gpu_model, total_ram_gb, "
            "screen_res, connection_type, power_source, disk_free_bucket, "
            "app_language, theme_preset, yt_dlp_version, ffmpeg_version, "
            "downloads_ok, downloads_failed, extractor_stats, feature_flags, settings_flags, "
            "friend_tag, heartbeat_count, "
            "first_seen_at::TEXT AS first_seen_at, last_seen_at::TEXT AS last_seen_at "
            f"FROM device_installs {where_sql} "
            f"ORDER BY last_seen_at DESC{limit_sql};"
        ),
        auth_token,
    )

    crash_clauses: List[str] = []
    if device_prefix:
        clean = _sql_escape(device_prefix.strip().lower())
        crash_clauses.append(f"LOWER(COALESCE(c.install_id::TEXT, '')) LIKE '{clean}%'")
    if version:
        clean = _sql_escape(version.strip().lstrip("vV"))
        crash_clauses.append(f"c.app_version = '{clean}'")
    if device_type:
        clean = _sql_escape(device_type.strip().lower())
        crash_clauses.append(
            f"(LOWER(COALESCE(c.client_platform, '')) = '{clean}' OR LOWER(COALESCE(d.device_type, '')) = '{clean}')"
        )
    if friend:
        clean = _sql_escape(friend.strip().lower())
        crash_clauses.append(f"LOWER(COALESCE(d.friend_tag, '')) = '{clean}'")
    if search:
        clean = _sql_escape(search.strip().lower())
        crash_clauses.append(
            "("
            f"LOWER(COALESCE(c.error_type, '')) LIKE '%{clean}%' "
            f"OR LOWER(COALESCE(c.error_message, '')) LIKE '%{clean}%' "
            f"OR LOWER(COALESCE(c.os_name, '')) LIKE '%{clean}%' "
            f"OR LOWER(COALESCE(c.install_id::TEXT, '')) LIKE '%{clean}%' "
            f"OR LOWER(COALESCE(d.device_model, '')) LIKE '%{clean}%'"
            ")"
        )
    crash_where = ("WHERE " + " AND ".join(crash_clauses) + " ") if crash_clauses else ""
    crash_limit_sql = (
        f" LIMIT {max(1, int(crash_limit))}"
        if crash_limit is not None and int(crash_limit) > 0
        else ""
    )

    crashes = execute_neon_sql(
        endpoint_url,
        (
            "SELECT c.id::TEXT AS crash_id, c.install_id::TEXT AS install_id, c.app_version, "
            "c.client_platform, c.os_name, c.error_type, c.error_message, c.stack_trace, "
            "c.occurred_at::TEXT AS occurred_at, "
            "d.device_model, d.client_surface, d.friend_tag, d.country_code "
            "FROM app_crash_reports AS c "
            "LEFT JOIN device_installs AS d ON c.install_id = d.install_id "
            f"{crash_where}"
            f"ORDER BY c.occurred_at DESC{crash_limit_sql};"
        ),
        auth_token,
    )

    crash_summary = execute_neon_sql(
        endpoint_url,
        (
            "SELECT client_platform, app_version, error_type, COUNT(*) AS occurrences, "
            "MAX(occurred_at)::TEXT AS last_seen "
            "FROM app_crash_reports "
            "GROUP BY client_platform, app_version, error_type "
            "ORDER BY occurrences DESC, last_seen DESC LIMIT 100;"
        ),
        auth_token,
    )

    policy_rows = execute_neon_sql(
        endpoint_url,
        (
            "SELECT min_supported_version, latest_version, blocked_versions, "
            "enforcement_mode, download_url, sunset_message, updated_at::TEXT AS updated_at "
            "FROM app_version_policy WHERE id = 1;"
        ),
        auth_token,
    )

    return {
        "github": github_stats,
        "summary": summary,
        "version_policy": policy_rows[0] if policy_rows else None,
        "platform_breakdown": execute_neon_sql(endpoint_url, "SELECT * FROM v_device_breakdown;", auth_token),
        "version_breakdown": execute_neon_sql(endpoint_url, "SELECT * FROM v_version_breakdown;", auth_token),
        "geo_demographics": execute_neon_sql(endpoint_url, "SELECT * FROM v_geo_demographics LIMIT 100;", auth_token),
        "geo_countries": execute_neon_sql(endpoint_url, "SELECT * FROM v_geo_country_stats LIMIT 100;", auth_token),
        "hardware_specs": execute_neon_sql(endpoint_url, "SELECT * FROM v_hardware_specs LIMIT 100;", auth_token),
        "retention_cohorts": execute_neon_sql(endpoint_url, "SELECT * FROM v_retention_cohorts LIMIT 52;", auth_token),
        "crash_rates": execute_neon_sql(endpoint_url, "SELECT * FROM v_crash_rate_by_version LIMIT 50;", auth_token),
        "extractor_health": execute_neon_sql(endpoint_url, "SELECT * FROM v_extractor_health LIMIT 50;", auth_token),
        "feature_adoption": execute_neon_sql(endpoint_url, "SELECT * FROM v_feature_adoption LIMIT 50;", auth_token),
        "policy_traffic": execute_neon_sql(endpoint_url, "SELECT * FROM v_policy_traffic LIMIT 100;", auth_token),
        "friends": execute_neon_sql(endpoint_url, "SELECT * FROM v_friend_installs;", auth_token),
        "devices": devices,
        "crash_summary": crash_summary,
        "crashes": crashes,
    }


def _parse_version_tuple(ver: Any) -> Tuple[int, ...]:
    raw = str(ver or "").strip().lstrip("vV")
    raw = raw.split("-", 1)[0].split("+", 1)[0]
    parts: List[int] = []
    for seg in raw.split("."):
        digits = ""
        for ch in seg.strip():
            if ch.isdigit():
                digits += ch
            else:
                break
        if not digits:
            break
        parts.append(int(digits))
    return tuple(parts) if parts else (0,)


def evaluate_policy_for_version(version: str, policy: Dict[str, Any]) -> str:
    """Return 'Allowed', 'Warned', or 'Blocked' for a given version under policy."""
    mode = str(policy.get("enforcement_mode") or "block").strip().lower()
    if mode == "allow":
        return "Allowed (allow mode)"

    blocked_raw = policy.get("blocked_versions") or []
    blocked_norm = {_parse_version_tuple(v) for v in blocked_raw if str(v).strip()}
    ver_tup = _parse_version_tuple(version)
    min_tup = _parse_version_tuple(policy.get("min_supported_version") or "0.0.0")

    is_blocked = ver_tup in blocked_norm
    below_min = ver_tup < min_tup
    if not is_blocked and not below_min:
        return "Supported"
    return "Warned" if mode == "warn" else ("Blocked (Explicit)" if is_blocked else "Blocked (< Min)")


def save_version_policy_to_neon(
    endpoint_url: str,
    policy: Dict[str, Any],
    auth_token: Optional[str] = None,
) -> Dict[str, Any]:
    """Persist updated app_version_policy row (id=1) in Neon PostgreSQL and return stored row."""
    min_ver = str(policy.get("min_supported_version") or "").strip().lstrip("vV")
    latest_ver = str(policy.get("latest_version") or "").strip().lstrip("vV")
    mode = str(policy.get("enforcement_mode") or "block").strip().lower()
    download_url = str(policy.get("download_url") or "").strip()
    sunset_msg = str(policy.get("sunset_message") or "").strip()
    raw_blocked = policy.get("blocked_versions") or []
    if isinstance(raw_blocked, str):
        blocked_list = [x.strip().lstrip("vV") for x in raw_blocked.split(",") if x.strip()]
    else:
        blocked_list = [str(x).strip().lstrip("vV") for x in raw_blocked if str(x).strip()]

    if not min_ver or not latest_ver:
        raise ValueError("Both min_supported_version and latest_version are required.")
    if mode not in ("block", "warn", "allow"):
        raise ValueError("enforcement_mode must be one of: block, warn, allow.")
    if not download_url.startswith(("http://", "https://")):
        raise ValueError("download_url must start with http:// or https://.")
    if not sunset_msg:
        raise ValueError("sunset_message cannot be empty.")

    if blocked_list:
        arr_sql = "ARRAY[" + ", ".join(f"'{_sql_escape(v)}'" for v in blocked_list) + "]::TEXT[]"
    else:
        arr_sql = "ARRAY[]::TEXT[]"

    sql = (
        "INSERT INTO app_version_policy ("
        "id, min_supported_version, latest_version, blocked_versions, "
        "sunset_message, download_url, enforcement_mode, updated_at"
        ") VALUES ("
        f"1, '{_sql_escape(min_ver)}', '{_sql_escape(latest_ver)}', {arr_sql}, "
        f"'{_sql_escape(sunset_msg)}', '{_sql_escape(download_url)}', '{_sql_escape(mode)}', NOW()"
        ") "
        "ON CONFLICT (id) DO UPDATE SET "
        "min_supported_version = EXCLUDED.min_supported_version, "
        "latest_version = EXCLUDED.latest_version, "
        "blocked_versions = EXCLUDED.blocked_versions, "
        "sunset_message = EXCLUDED.sunset_message, "
        "download_url = EXCLUDED.download_url, "
        "enforcement_mode = EXCLUDED.enforcement_mode, "
        "updated_at = NOW() "
        "RETURNING min_supported_version, latest_version, blocked_versions, "
        "enforcement_mode, download_url, sunset_message, updated_at::TEXT AS updated_at;"
    )
    rows = execute_neon_sql(endpoint_url, sql, auth_token)
    if rows:
        return rows[0]
    return {
        "min_supported_version": min_ver,
        "latest_version": latest_ver,
        "blocked_versions": blocked_list,
        "enforcement_mode": mode,
        "download_url": download_url,
        "sunset_message": sunset_msg,
    }


def save_local_version_policy_file(
    policy: Dict[str, Any],
    policy_path: Path = REPO_ROOT / "version_policy.json",
) -> Path:
    """Write normalized version policy JSON to the repository's version_policy.json."""
    raw_blocked = policy.get("blocked_versions") or []
    if isinstance(raw_blocked, str):
        blocked_list = [x.strip().lstrip("vV") for x in raw_blocked.split(",") if x.strip()]
    else:
        blocked_list = [str(x).strip().lstrip("vV") for x in raw_blocked if str(x).strip()]

    payload = {
        "min_supported_version": str(policy.get("min_supported_version") or "").strip().lstrip("vV"),
        "latest_version": str(policy.get("latest_version") or "").strip().lstrip("vV"),
        "blocked_versions": blocked_list,
        "sunset_message": str(policy.get("sunset_message") or "").strip(),
        "download_url": str(policy.get("download_url") or "").strip(),
        "enforcement_mode": str(policy.get("enforcement_mode") or "block").strip().lower(),
    }
    policy_path.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")
    return policy_path


def _short_ts(val: Any) -> str:
    text = str(val or "-")
    return text[:19].replace("T", " ")


def _clip(val: Any, width: int) -> str:
    text = str(val if val is not None and val != "" else "-")
    if len(text) <= width:
        return text
    return text[: max(1, width - 3)] + "..."


def render_report(
    data: Dict[str, Any],
    *,
    full_ids: bool = False,
    full_traces: bool = False,
    full_devices: bool = False,
    crashes_only: bool = False,
) -> str:
    """Format full analytics & device inventory into a readable terminal dashboard."""
    lines: List[str] = []
    bar = "=" * 96
    sub = "-" * 96

    lines.append(bar)
    lines.append("Universal Media Downloader — Maintainer Analytics & Database Inspector")
    lines.append(bar)

    summary = data.get("summary") or {}
    policy = data.get("version_policy")
    github = data.get("github")

    if not crashes_only:
        lines.append("\n[1] DEVICE & TELEMETRY OVERVIEW (Neon PostgreSQL)")
        lines.append(sub)
        total_devs = _safe_int(summary.get("total_unique_devices"))
        ci_devs = _safe_int(summary.get("github_actions_devices"))
        real_devs = max(0, total_devs - ci_devs)
        lines.append(
            f"  Unique Devices:    {total_devs:<8} (Real Users: {real_devs}, GitHub Actions CI: {ci_devs}) | "
            f"Total Heartbeats: {_safe_int(summary.get('total_heartbeats')):<6} | "
            f"Crashes: {_safe_int(summary.get('total_crashes'))} ({_safe_int(summary.get('crashes_last_7_days'))} in 7d)"
        )
        lines.append(
            f"  Active (24h/7d/30d): {_safe_int(summary.get('active_last_24_hours'))} / "
            f"{_safe_int(summary.get('active_last_7_days'))} / {_safe_int(summary.get('active_last_30_days'))}   | "
            f"Avg RAM: {_safe_float(summary.get('avg_ram_gb')):.1f} GB | "
            f"Avg CPU Cores: {_safe_float(summary.get('avg_cpu_cores')):.1f}"
        )
        lines.append(
            f"  Device Types:      Desktop PC={_safe_int(summary.get('desktop_pcs'))}, "
            f"Laptop={_safe_int(summary.get('laptops'))}, "
            f"Android={_safe_int(summary.get('android_devices'))}, "
            f"Other={_safe_int(summary.get('other_devices'))}, "
            f"Friends={_safe_int(summary.get('identified_friends_count'))}"
        )
        lines.append(
            f"  Downloads Tracked: OK={_safe_int(summary.get('total_downloads_ok')):,} | "
            f"Failed={_safe_int(summary.get('total_downloads_failed')):,}"
        )

        if github and github.get("success"):
            lines.append("\n[2] GITHUB RELEASE DOWNLOADS")
            lines.append(sub)
            lines.append(
                f"  Total Downloads: {_safe_int(github.get('total_downloads')):,} "
                f"(Windows: {_safe_int(github.get('windows_downloads')):,} | "
                f"Android: {_safe_int(github.get('android_downloads')):,} | "
                f"Other/Archives: {_safe_int(github.get('other_downloads')):,})"
            )
            for rel in (github.get("releases") or [])[:6]:
                lines.append(
                    f"    - {str(rel.get('tag')):<10} | {rel.get('downloads', 0):>6} downloads | {rel.get('asset_count', 0)} assets"
                )

        if policy:
            lines.append("\n[3] REMOTE VERSION POLICY (app_version_policy)")
            lines.append(sub)
            lines.append(
                f"  Latest: v{policy.get('latest_version')} | Min Supported: v{policy.get('min_supported_version')} | "
                f"Mode: {policy.get('enforcement_mode')} | Blocked: {policy.get('blocked_versions') or []}"
            )
            lines.append(f"  Download URL: {policy.get('download_url')} | Updated: {_short_ts(policy.get('updated_at'))}")

        ver_rows = data.get("version_breakdown") or []
        if ver_rows:
            lines.append("\n[4] APP VERSION ADOPTION")
            lines.append(sub)
            for r in ver_rows:
                lines.append(
                    f"  v{str(r.get('app_version', '?')):<10} : {_safe_int(r.get('install_count')):>5} devices ({_safe_float(r.get('percentage')):>5.1f}%)"
                )

        plat_rows = data.get("platform_breakdown") or []
        if plat_rows:
            lines.append("\n[5] PLATFORM & OS BREAKDOWN")
            lines.append(sub)
            for r in plat_rows:
                lines.append(
                    f"  {str(r.get('device_type', '?')):<12} | {str(r.get('os_name', '?')):<34} | "
                    f"{_safe_int(r.get('install_count')):>4} ({_safe_float(r.get('percentage')):>5.1f}%) | "
                    f"30d Active: {_safe_int(r.get('active_30d'))}"
                )

        geo_rows = data.get("geo_demographics") or []
        if geo_rows:
            lines.append("\n[6] LOCALE & TIMEZONE DEMOGRAPHICS")
            lines.append(sub)
            for r in geo_rows:
                lines.append(
                    f"  {str(r.get('locale', '?')):<16} | {str(r.get('timezone', '?')):<32} | "
                    f"{_safe_int(r.get('count')):>4} ({_safe_float(r.get('percentage')):>5.1f}%)"
                )

        hw_rows = data.get("hardware_specs") or []
        if hw_rows:
            lines.append("\n[7] HARDWARE & NETWORK PROFILES")
            lines.append(sub)
            for r in hw_rows:
                lines.append(
                    f"  Arch: {str(r.get('cpu_arch', '?')):<12} | Screen: {str(r.get('screen_res', '?')):<14} | "
                    f"Net: {str(r.get('connection_type', '?')):<12} | {_safe_int(r.get('count')):>4} ({_safe_float(r.get('percentage')):>5.1f}%)"
                )

        geo_cc_rows = data.get("geo_countries") or []
        if geo_cc_rows:
            lines.append("\n[6b] COARSE GEOIP COUNTRIES (No IPs Stored)")
            lines.append(sub)
            for r in geo_cc_rows:
                lines.append(
                    f"  {str(r.get('country_code', '?')):<6} | {str(r.get('country_region', '?')):<24} | "
                    f"{_safe_int(r.get('device_count')):>4} ({_safe_float(r.get('percentage')):>5.1f}%) | "
                    f"30d Active: {_safe_int(r.get('active_30d'))}"
                )

        ext_rows = data.get("extractor_health") or []
        if ext_rows:
            lines.append("\n[7b] EXTRACTOR RELIABILITY IN THE WILD")
            lines.append(sub)
            for r in ext_rows:
                lines.append(
                    f"  {str(r.get('extractor', '?')):<14} | OK: {_safe_int(r.get('ok_count')):>5} | "
                    f"Fail: {_safe_int(r.get('fail_count')):>4} | Success Rate: {_safe_float(r.get('success_rate_pct')):>5.1f}%"
                )

        feat_rows = data.get("feature_adoption") or []
        if feat_rows:
            lines.append("\n[7c] FEATURE ADOPTION")
            lines.append(sub)
            for r in feat_rows:
                lines.append(
                    f"  {str(r.get('feature_name', '?')):<18} : {_safe_int(r.get('device_count')):>4} devices "
                    f"({_safe_float(r.get('adoption_pct')):>5.1f}%)"
                )

        cohort_rows = data.get("retention_cohorts") or []
        if cohort_rows:
            lines.append("\n[7d] RETENTION COHORTS (Weekly)")
            lines.append(sub)
            for r in cohort_rows:
                lines.append(
                    f"  Week {str(r.get('cohort_week', '?'))[:10]} | New: {_safe_int(r.get('new_devices')):>4} | "
                    f"Returning: {_safe_int(r.get('returning_devices')):>4} ({_safe_float(r.get('retention_pct')):>5.1f}%) | "
                    f"Power(>=10): {_safe_int(r.get('power_devices')):>3} | Avg Runs: {_safe_float(r.get('avg_heartbeats')):.1f}"
                )

        rate_rows = data.get("crash_rates") or []
        if rate_rows:
            lines.append("\n[7e] CRASH RATE BY VERSION (Per 1,000 Runs)")
            lines.append(sub)
            for r in rate_rows:
                lines.append(
                    f"  v{str(r.get('app_version', '?')):<10} | Devices: {_safe_int(r.get('device_count')):>4} | "
                    f"Runs: {_safe_int(r.get('total_heartbeats')):>6} | Crashes: {_safe_int(r.get('crash_count')):>4} | "
                    f"Rate: {_safe_float(r.get('crashes_per_1000_runs')):>6.2f}/1k"
                )

        pol_rows = data.get("policy_traffic") or []
        if pol_rows:
            lines.append("\n[7f] VERSION-POLICY CHECK TRAFFIC (Includes --no-telemetry)")
            lines.append(sub)
            for r in pol_rows[:15]:
                lines.append(
                    f"  {str(r.get('check_date', '?'))[:10]} | v{str(r.get('client_version', '?')):<8} | "
                    f"{_clip(r.get('client_surface'), 16):<16} | {str(r.get('country_code', '?')):<6} | "
                    f"Hits: {_safe_int(r.get('check_count')):>6}"
                )

        friend_rows = data.get("friends") or []
        if friend_rows:
            lines.append("\n[8] TAGGED FRIENDS & BETA TESTERS")
            lines.append(sub)
            for r in friend_rows:
                lines.append(
                    f"  {_clip(r.get('friend_tag'), 14):<14} | {_clip(r.get('device_type'), 10):<10} | "
                    f"{_clip(r.get('device_model'), 22):<22} | {_clip(r.get('os_name'), 20):<20} | "
                    f"Runs: {_safe_int(r.get('heartbeat_count')):<4} | Last: {_short_ts(r.get('last_seen_at'))}"
                )

        devices = data.get("devices") or []
        lines.append(f"\n[9] REGISTERED DEVICES ({len(devices)} shown)")
        lines.append(sub)
        if not devices:
            lines.append("  No devices match the current filters.")
        else:
            id_w = 36 if full_ids else 10
            header = (
                f"  {'Install ID':<{id_w}} | {'Surface':<16} | {'Ver':<7} | {'OS':<20} | "
                f"{'Model / GPU':<30} | {'RAM/Disk':<12} | {'Country/Locale':<16} | {'Net/Pwr':<11} | "
                f"{'DL OK/Fail':<10} | {'Features':<18} | {'Friend':<9} | {'Runs':<4} | {'Last Seen (UTC)'}"
            )
            lines.append(header)
            lines.append("  " + "-" * (len(header) - 2))
            for d in devices:
                raw_id = str(d.get("install_id") or "")
                disp_id = raw_id if full_ids else raw_id[:8]
                ram_s = f"{_safe_float(d.get('total_ram_gb')):.0f}G" if d.get("total_ram_gb") is not None else "-"
                disk_s = d.get("disk_free_bucket") or "-"
                ram_disk = f"{ram_s}/{disk_s}"
                surface = d.get("client_surface") or d.get("device_type") or "-"
                model_gpu = d.get("device_model") or "-"
                if d.get("gpu_model"):
                    model_gpu = f"{model_gpu} ({d.get('gpu_model')})"
                cc_loc = f"{d.get('country_code') or '-'} {d.get('locale') or ''}".strip()
                net_pwr = f"{d.get('connection_type') or '-'}/{d.get('power_source') or '-'}"
                dl_stats = f"{_safe_int(d.get('downloads_ok'))}/{_safe_int(d.get('downloads_failed'))}"
                feats = d.get("feature_flags") or []
                feats_s = ",".join(str(x) for x in feats) if isinstance(feats, list) else str(feats or "-")
                lines.append(
                    f"  {disp_id:<{id_w}} | {_clip(surface, 16):<16} | "
                    f"{_clip(d.get('app_version'), 7):<7} | {_clip(d.get('os_name'), 20):<20} | "
                    f"{_clip(model_gpu, 30):<30} | {_clip(ram_disk, 12):<12} | "
                    f"{_clip(cc_loc, 16):<16} | {_clip(net_pwr, 11):<11} | "
                    f"{dl_stats:<10} | {_clip(feats_s, 18):<18} | {_clip(d.get('friend_tag'), 9):<9} | "
                    f"{_safe_int(d.get('heartbeat_count')):<4} | {_short_ts(d.get('last_seen_at'))}"
                )
                if full_devices:
                    lines.append(
                        f"      CPU={d.get('cpu_brand') or '-'} ({d.get('cpu_cores') or '-'}c {d.get('cpu_arch') or '-'}) | "
                        f"Screen={d.get('screen_res') or '-'} | Region={d.get('country_region') or '-'} | "
                        f"TZ={d.get('timezone') or '-'} | Lang={d.get('app_language') or '-'} | Theme={d.get('theme_preset') or '-'}"
                    )
                    lines.append(
                        f"      Tools: yt-dlp={d.get('yt_dlp_version') or '-'}, ffmpeg={d.get('ffmpeg_version') or '-'} | "
                        f"FirstSeen={_short_ts(d.get('first_seen_at'))} | Settings={json.dumps(d.get('settings_flags') or {})} | "
                        f"Extractors={json.dumps(d.get('extractor_stats') or {})}"
                    )

    crash_summary = data.get("crash_summary") or []
    crashes = data.get("crashes") or []
    lines.append(f"\n[10] CRASH REPORTS ({len(crashes)} recent shown)")
    lines.append(sub)
    if crash_summary:
        lines.append("  Top Error Groups:")
        for c in crash_summary:
            lines.append(
                f"    - [{c.get('client_platform', '?')} v{c.get('app_version', '?')}] "
                f"{c.get('error_type', '?')} x{_safe_int(c.get('occurrences'))} (last: {_short_ts(c.get('last_seen'))})"
            )
    if not crashes:
        lines.append("  No crash reports recorded.")
    else:
        for c in crashes:
            cid = str(c.get("install_id") or "-")
            disp_cid = cid if full_ids else cid[:8]
            lines.append(
                f"  * {_short_ts(c.get('occurred_at'))} | dev={disp_cid} | "
                f"{c.get('client_platform', '?')} v{c.get('app_version', '?')} ({c.get('os_name') or '-'}) | "
                f"{c.get('error_type', '?')}: {_clip(c.get('error_message'), 110)}"
            )
            if full_traces and c.get("stack_trace"):
                for tline in str(c["stack_trace"]).splitlines():
                    lines.append(f"      {tline}")

    lines.append("\n" + bar)
    return "\n".join(lines)


def export_csv_bundle(data: Dict[str, Any], out_dir: Path) -> List[Path]:
    """Export devices, crashes, version policy, and full JSON snapshot to out_dir."""
    out_dir.mkdir(parents=True, exist_ok=True)
    written: List[Path] = []

    def _write_csv(filename: str, rows: List[Dict[str, Any]]) -> None:
        dest = out_dir / filename
        fieldnames = list(rows[0].keys()) if rows else []
        with dest.open("w", encoding="utf-8", newline="") as handle:
            if fieldnames:
                writer = csv.DictWriter(handle, fieldnames=fieldnames)
                writer.writeheader()
                writer.writerows(rows)
        written.append(dest)

    _write_csv("devices.csv", data.get("devices") or [])
    _write_csv("crashes.csv", data.get("crashes") or [])
    policy = data.get("version_policy")
    _write_csv("version_policy.csv", [policy] if policy else [])

    summary_path = out_dir / "analytics_snapshot.json"
    summary_path.write_text(json.dumps(data, indent=2, default=str), encoding="utf-8")
    written.append(summary_path)
    return written


def _restripe_tree(tree: Any) -> None:
    """Apply subtle alternating row colors across all items in a Treeview."""
    for idx, iid in enumerate(tree.get_children("")):
        tree.item(iid, tags=("even" if idx % 2 == 0 else "odd",))


def _build_treeview(
    parent: Any,
    columns: List[Tuple[str, str, int]],
    *,
    height: int = 12,
    border_color: str = "#334155",
) -> Tuple[Any, Any]:
    """Create a dark-styled scrollable ttk.Treeview with centered cells, column borders, and click-to-sort."""
    import tkinter as tk
    import tkinter.ttk as ttk

    container = ttk.Frame(parent, style="Dark.TFrame")
    col_ids = [c[0] for c in columns]
    tree = ttk.Treeview(container, columns=col_ids, show="headings", height=height, style="Dark.Treeview")
    tree.tag_configure("even", background="#162032")
    tree.tag_configure("odd", background="#1B283D")

    y_scroll = ttk.Scrollbar(container, orient="vertical", command=tree.yview)
    x_scroll = ttk.Scrollbar(container, orient="horizontal", command=tree.xview)

    dividers: List[Any] = [
        tk.Frame(tree, bg=border_color, width=1, bd=0, highlightthickness=0)
        for _ in range(max(0, len(col_ids) - 1))
    ]
    tree._col_dividers = dividers  # exposed for verification/testing

    def _detect_heading_bottom() -> int:
        first = tree.get_children("")
        if first:
            bbox = tree.bbox(first[0])
            if bbox and bbox[1] > 0:
                return int(bbox[1])
        for py in range(18, 48):
            if tree.identify_region(4, py) != "heading":
                return py
        return 26

    def _update_dividers(*_args: Any) -> None:
        w = tree.winfo_width()
        if w <= 2 or not dividers:
            for div in dividers:
                div.place_forget()
            return
        total_w = sum(int(tree.column(cid, "width")) for cid in col_ids)
        first_frac = float(tree.xview()[0]) if total_w > 0 else 0.0
        scroll_px = int(round(first_frac * total_w))
        top_y = _detect_heading_bottom()
        height_px = max(0, tree.winfo_height() - top_y - 2)
        cum_x = 0
        for idx, div in enumerate(dividers):
            cum_x += int(tree.column(col_ids[idx], "width"))
            x_pos = cum_x - scroll_px
            if 1 < x_pos < w - 1 and height_px > 0:
                div.place(x=x_pos, y=top_y, width=1, height=height_px)
                div.lift()
            else:
                div.place_forget()

    def _on_xscroll(first: str, last: str) -> None:
        x_scroll.set(first, last)
        _update_dividers()

    tree.configure(yscrollcommand=y_scroll.set, xscrollcommand=_on_xscroll)
    tree.bind("<Configure>", lambda _e: tree.after_idle(_update_dividers))
    tree.bind("<ButtonRelease-1>", lambda _e: tree.after(15, _update_dividers))
    tree.bind("<Map>", lambda _e: tree.after(20, _update_dividers))

    sort_state: Dict[str, bool] = {}

    def _sort_col(col_name: str) -> None:
        reverse = sort_state.get(col_name, False)
        items = [(tree.set(k, col_name), k) for k in tree.get_children("")]

        def _sort_key(item: Tuple[str, str]) -> Tuple[int, Any]:
            raw = str(item[0]).replace(",", "").rstrip("%").strip()
            try:
                return (0, float(raw))
            except ValueError:
                return (1, raw.lower())

        items.sort(key=_sort_key, reverse=reverse)
        for index, (_, k) in enumerate(items):
            tree.move(k, "", index)
        sort_state[col_name] = not reverse
        _restripe_tree(tree)
        _update_dividers()

    for col_id, heading, width in columns:
        tree.heading(col_id, text=heading, anchor="center", command=lambda c=col_id: _sort_col(c))
        tree.column(col_id, width=width, minwidth=max(50, min(width, 90)), stretch=True, anchor="center")

    tree.grid(row=0, column=0, sticky="nsew")
    y_scroll.grid(row=0, column=1, sticky="ns")
    x_scroll.grid(row=1, column=0, sticky="ew")
    container.grid_rowconfigure(0, weight=1)
    container.grid_columnconfigure(0, weight=1)
    return container, tree


class AnalyticsDashboardApp:
    """Interactive dark-themed Tkinter desktop UI for all Neon & GitHub analytics."""

    BG_DARK = "#0F172A"
    BG_CARD = "#1E293B"
    BG_CARD_ALT = "#162032"
    BORDER = "#334155"
    FG_PRIMARY = "#F8FAFC"
    FG_SECONDARY = "#CBD5E1"
    FG_MUTED = "#94A3B8"
    ACCENT = "#6366F1"
    ACCENT_SKY = "#38BDF8"

    def __init__(
        self,
        root: Any,
        dsn: Optional[str] = None,
        auth_token: Optional[str] = None,
        *,
        include_github: bool = True,
        initial_data: Optional[Dict[str, Any]] = None,
        auto_fetch: bool = True,
    ) -> None:
        import tkinter as tk
        import tkinter.ttk as ttk

        self.tk = tk
        self.ttk = ttk
        self.root = root
        self.dsn = dsn
        self.auth_token = auth_token
        self.include_github = include_github
        self.data: Dict[str, Any] = initial_data or {}
        self._devices_by_id: Dict[str, Dict[str, Any]] = {}
        self._crashes_by_iid: Dict[str, Dict[str, Any]] = {}

        self._configure_window()
        self._configure_styles()
        self._build_layout()

        if initial_data:
            self.populate_data(initial_data)
        if auto_fetch and dsn:
            self.refresh_async()

    def _configure_window(self) -> None:
        self.root.title("Universal Media Downloader — Maintainer Analytics & Telemetry Inspector")
        self.root.configure(bg=self.BG_DARK)
        self.root.geometry("1360x860")
        self.root.minsize(1024, 680)
        try:
            if sys.platform == "win32":
                self.root.state("zoomed")
        except Exception:
            pass

    def _configure_styles(self) -> None:
        style = self.ttk.Style(self.root)
        try:
            style.theme_use("clam")
        except Exception:
            pass
        style.configure("Dark.TFrame", background=self.BG_DARK)
        style.configure("Card.TFrame", background=self.BG_CARD)
        style.configure("Dark.TLabel", background=self.BG_DARK, foreground=self.FG_PRIMARY, font=("Segoe UI", 10))
        style.configure("Header.TLabel", background=self.BG_DARK, foreground=self.FG_PRIMARY, font=("Segoe UI", 15, "bold"))
        style.configure("SubHeader.TLabel", background=self.BG_DARK, foreground=self.FG_MUTED, font=("Segoe UI", 9))
        style.configure("CardTitle.TLabel", background=self.BG_CARD, foreground=self.FG_MUTED, font=("Segoe UI", 9, "bold"))
        style.configure("CardValue.TLabel", background=self.BG_CARD, foreground=self.FG_PRIMARY, font=("Segoe UI", 15, "bold"))
        style.configure("CardSub.TLabel", background=self.BG_CARD, foreground=self.ACCENT_SKY, font=("Segoe UI", 9))
        style.configure("Section.TLabel", background=self.BG_DARK, foreground=self.FG_SECONDARY, font=("Segoe UI", 10, "bold"))
        style.configure(
            "Accent.TButton",
            background=self.ACCENT,
            foreground=self.FG_PRIMARY,
            borderwidth=0,
            padding=(12, 6),
            font=("Segoe UI", 9, "bold"),
        )
        style.map("Accent.TButton", background=[("active", "#4F46E5")])
        style.configure(
            "Secondary.TButton",
            background=self.BG_CARD,
            foreground=self.FG_PRIMARY,
            borderwidth=1,
            padding=(10, 6),
            font=("Segoe UI", 9),
        )
        style.map("Secondary.TButton", background=[("active", self.BORDER)])
        style.configure(
            "Danger.TButton",
            background="#991B1B",
            foreground=self.FG_PRIMARY,
            borderwidth=0,
            padding=(10, 6),
            font=("Segoe UI", 9),
        )
        style.map("Danger.TButton", background=[("active", "#B91C1C")])
        style.configure("Dark.TNotebook", background=self.BG_DARK, borderwidth=0)
        style.configure(
            "Dark.TNotebook.Tab",
            background=self.BG_CARD,
            foreground=self.FG_MUTED,
            padding=(14, 7),
            font=("Segoe UI", 9, "bold"),
        )
        style.map(
            "Dark.TNotebook.Tab",
            background=[("selected", self.ACCENT), ("active", self.BORDER)],
            foreground=[("selected", self.FG_PRIMARY), ("active", self.FG_PRIMARY)],
        )
        style.configure(
            "Dark.Treeview",
            background=self.BG_CARD_ALT,
            fieldbackground=self.BG_CARD_ALT,
            foreground=self.FG_PRIMARY,
            rowheight=26,
            borderwidth=1,
            bordercolor=self.BORDER,
            relief="solid",
            font=("Segoe UI", 9),
        )
        style.map("Dark.Treeview", background=[("selected", "#312E81")], foreground=[("selected", self.FG_PRIMARY)])
        style.configure(
            "Dark.Treeview.Heading",
            background=self.BG_CARD,
            foreground=self.FG_SECONDARY,
            bordercolor=self.BORDER,
            lightcolor=self.BORDER,
            darkcolor=self.BORDER,
            borderwidth=1,
            relief="solid",
            padding=(4, 4),
            font=("Segoe UI", 9, "bold"),
        )
        style.map("Dark.Treeview.Heading", background=[("active", self.BORDER)])

    def _build_layout(self) -> None:
        tk, ttk = self.tk, self.ttk

        # Top bar
        top_bar = ttk.Frame(self.root, style="Dark.TFrame", padding=(16, 12, 16, 8))
        top_bar.pack(fill="x")

        title_box = ttk.Frame(top_bar, style="Dark.TFrame")
        title_box.pack(side="left", fill="x", expand=True)
        ttk.Label(title_box, text="Universal Media Downloader — Analytics & Database Inspector", style="Header.TLabel").pack(anchor="w")
        self.status_var = tk.StringVar(value="Ready.")
        ttk.Label(title_box, textvariable=self.status_var, style="SubHeader.TLabel").pack(anchor="w", pady=(2, 0))

        btn_box = ttk.Frame(top_bar, style="Dark.TFrame")
        btn_box.pack(side="right")
        self.refresh_btn = ttk.Button(btn_box, text="Refresh Live Data", style="Accent.TButton", command=self.refresh_async)
        self.refresh_btn.pack(side="left", padx=(0, 8))
        ttk.Button(btn_box, text="Connection / DSN...", style="Secondary.TButton", command=self._open_connection_dialog).pack(side="left", padx=(0, 8))
        ttk.Button(btn_box, text="Export CSV / JSON", style="Secondary.TButton", command=self.export_dialog).pack(side="left")

        # Main notebook tabs
        self.notebook = ttk.Notebook(self.root, style="Dark.TNotebook")
        self.notebook.pack(fill="both", expand=True, padx=14, pady=(4, 12))

        self._build_overview_tab()
        self._build_devices_tab()
        self._build_geo_hardware_tab()
        self._build_extractors_features_tab()
        self._build_cohorts_policy_tab()
        self._build_version_policy_tab()
        self._build_crashes_tab()
        self._build_github_friends_tab()

    def _make_kpi_card(self, parent: Any, title: str, col: int) -> Tuple[Any, Any]:
        card = self.tk.Frame(parent, bg=self.BG_CARD, highlightbackground=self.BORDER, highlightthickness=1, padx=12, pady=10)
        card.grid(row=0, column=col, sticky="nsew", padx=5)
        parent.grid_columnconfigure(col, weight=1)
        self.ttk.Label(card, text=title, style="CardTitle.TLabel").pack(anchor="w")
        val_var = self.tk.StringVar(value="-")
        sub_var = self.tk.StringVar(value="-")
        self.ttk.Label(card, textvariable=val_var, style="CardValue.TLabel").pack(anchor="w", pady=(4, 2))
        self.ttk.Label(card, textvariable=sub_var, style="CardSub.TLabel").pack(anchor="w")
        return val_var, sub_var

    def _build_overview_tab(self) -> None:
        tk, ttk = self.tk, self.ttk
        tab = ttk.Frame(self.notebook, style="Dark.TFrame", padding=12)
        self.notebook.add(tab, text="Overview")

        kpi_grid = ttk.Frame(tab, style="Dark.TFrame")
        kpi_grid.pack(fill="x", pady=(0, 10))
        self.kpi_devices = self._make_kpi_card(kpi_grid, "UNIQUE DEVICES", 0)
        self.kpi_active = self._make_kpi_card(kpi_grid, "ACTIVE (24H / 7D / 30D)", 1)
        self.kpi_downloads = self._make_kpi_card(kpi_grid, "TRACKED DOWNLOADS", 2)
        self.kpi_github = self._make_kpi_card(kpi_grid, "GITHUB DOWNLOADS", 3)
        self.kpi_crashes = self._make_kpi_card(kpi_grid, "CRASHES / AVG HARDWARE", 4)

        # Remote Version Policy banner card
        policy_card = tk.Frame(tab, bg=self.BG_CARD, highlightbackground=self.BORDER, highlightthickness=1, padx=14, pady=10)
        policy_card.pack(fill="x", pady=(0, 10))
        policy_left = ttk.Frame(policy_card, style="Card.TFrame")
        policy_left.pack(side="left", fill="x", expand=True)
        self.policy_title_var = tk.StringVar(value="Remote Version Policy: Loading...")
        self.policy_detail_var = tk.StringVar(value="-")
        ttk.Label(policy_left, textvariable=self.policy_title_var, style="CardTitle.TLabel").pack(anchor="w")
        ttk.Label(policy_left, textvariable=self.policy_detail_var, style="CardSub.TLabel").pack(anchor="w", pady=(4, 0))
        ttk.Button(
            policy_card,
            text="Edit Policy...",
            style="Accent.TButton",
            command=self._open_policy_editor_tab,
        ).pack(side="right", padx=(12, 0))

        split = ttk.Frame(tab, style="Dark.TFrame")
        split.pack(fill="both", expand=True)
        split.grid_columnconfigure(0, weight=1)
        split.grid_columnconfigure(1, weight=2)
        split.grid_rowconfigure(1, weight=1)

        ttk.Label(split, text="App Version Adoption", style="Section.TLabel").grid(row=0, column=0, sticky="w", pady=(0, 4), padx=(0, 8))
        ttk.Label(split, text="Platform & OS Breakdown", style="Section.TLabel").grid(row=0, column=1, sticky="w", pady=(0, 4))

        ver_box, self.tree_versions = _build_treeview(
            split,
            [("version", "Version", 110), ("count", "Devices", 80), ("pct", "Share %", 80)],
        )
        ver_box.grid(row=1, column=0, sticky="nsew", padx=(0, 10))

        plat_box, self.tree_platforms = _build_treeview(
            split,
            [
                ("device_type", "Type", 110),
                ("os_name", "Operating System", 240),
                ("count", "Installs", 80),
                ("pct", "Share %", 80),
                ("active_30d", "30d Active", 90),
            ],
        )
        plat_box.grid(row=1, column=1, sticky="nsew")
        self.tree_versions.bind("<Double-1>", lambda _e: self._drilldown_from_tree(self.tree_versions, 0, strip_v=True))
        self.tree_platforms.bind("<Double-1>", lambda _e: self._drilldown_from_tree(self.tree_platforms, 0))

    def _build_devices_tab(self) -> None:
        tk, ttk = self.tk, self.ttk
        tab = ttk.Frame(self.notebook, style="Dark.TFrame", padding=12)
        self.notebook.add(tab, text="Devices")

        filter_bar = ttk.Frame(tab, style="Dark.TFrame")
        filter_bar.pack(fill="x", pady=(0, 8))

        ttk.Label(filter_bar, text="Search:", style="Dark.TLabel").pack(side="left", padx=(0, 6))
        self.search_var = tk.StringVar()
        search_entry = tk.Entry(
            filter_bar,
            textvariable=self.search_var,
            bg=self.BG_CARD,
            fg=self.FG_PRIMARY,
            insertbackground=self.FG_PRIMARY,
            relief="flat",
            width=26,
        )
        search_entry.pack(side="left", ipady=4, padx=(0, 10))
        search_entry.bind("<KeyRelease>", lambda _e: self._apply_device_filters())

        ttk.Label(filter_bar, text="Surface:", style="Dark.TLabel").pack(side="left", padx=(0, 6))
        self.surface_filter_var = tk.StringVar(value="All")
        self.surface_combo = ttk.Combobox(
            filter_bar,
            textvariable=self.surface_filter_var,
            values=["All", "Real Users Only", "GitHub Actions", "CLI", "Desktop MSI", "Desktop Portable", "Desktop macOS", "Desktop Linux", "Android APK"],
            state="readonly",
            width=16,
        )
        self.surface_combo.pack(side="left", padx=(0, 10))
        self.surface_combo.bind("<<ComboboxSelected>>", lambda _e: self._apply_device_filters())

        ttk.Label(filter_bar, text="Ver:", style="Dark.TLabel").pack(side="left", padx=(0, 4))
        self.device_version_filter_var = tk.StringVar(value="All")
        self.device_version_combo = ttk.Combobox(
            filter_bar,
            textvariable=self.device_version_filter_var,
            values=["All"],
            state="readonly",
            width=9,
        )
        self.device_version_combo.pack(side="left", padx=(0, 8))
        self.device_version_combo.bind("<<ComboboxSelected>>", lambda _e: self._apply_device_filters())

        ttk.Button(filter_bar, text="Clear", style="Secondary.TButton", command=self._clear_device_filters).pack(side="left", padx=(0, 10))

        self.device_count_var = tk.StringVar(value="0 devices")
        ttk.Label(filter_bar, textvariable=self.device_count_var, style="SubHeader.TLabel").pack(side="left", padx=(4, 0))

        ttk.Button(filter_bar, text="Delete Device", style="Danger.TButton", command=self._delete_selected_device).pack(side="right")
        ttk.Button(filter_bar, text="View Crashes", style="Secondary.TButton", command=self._view_selected_device_crashes).pack(side="right", padx=(0, 6))
        ttk.Button(filter_bar, text="Edit Friend Tag", style="Secondary.TButton", command=self._edit_selected_friend_tag).pack(side="right", padx=(0, 6))
        ttk.Button(filter_bar, text="Copy JSON", style="Secondary.TButton", command=self._copy_selected_device_json).pack(side="right", padx=(0, 6))
        ttk.Button(filter_bar, text="Copy UUID", style="Secondary.TButton", command=self._copy_selected_uuid).pack(side="right", padx=(0, 6))

        dev_box, self.tree_devices = _build_treeview(
            tab,
            [
                ("install_id", "Install ID", 110),
                ("surface", "Surface", 120),
                ("version", "Ver", 65),
                ("os", "OS", 160),
                ("model", "Device Model", 180),
                ("gpu", "GPU", 160),
                ("cpu", "CPU Brand / Cores", 170),
                ("ram_disk", "RAM / Disk", 110),
                ("country", "Country", 100),
                ("locale_tz", "Locale / Timezone", 165),
                ("net_pwr", "Net / Power", 110),
                ("dl_stats", "DL OK/Fail", 85),
                ("features", "Features", 150),
                ("friend", "Friend", 95),
                ("runs", "Runs", 55),
                ("last_seen", "Last Seen (UTC)", 145),
            ],
            height=13,
        )
        dev_box.pack(fill="both", expand=True)
        self.tree_devices.bind("<<TreeviewSelect>>", self._on_device_selected)

        ttk.Label(tab, text="Selected Device Complete Telemetry & Hardware Profile (All Fields + Extractors + Settings + JSON)", style="Section.TLabel").pack(anchor="w", pady=(8, 4))
        detail_wrap = ttk.Frame(tab, style="Dark.TFrame")
        detail_wrap.pack(fill="x")
        self.device_detail_text = tk.Text(
            detail_wrap,
            height=10,
            bg=self.BG_CARD,
            fg=self.FG_PRIMARY,
            insertbackground=self.FG_PRIMARY,
            relief="flat",
            font=("Consolas", 9),
            wrap="word",
        )
        dev_y = ttk.Scrollbar(detail_wrap, orient="vertical", command=self.device_detail_text.yview)
        self.device_detail_text.configure(yscrollcommand=dev_y.set)
        self.device_detail_text.pack(side="left", fill="both", expand=True)
        dev_y.pack(side="right", fill="y")

    def _build_geo_hardware_tab(self) -> None:
        ttk = self.ttk
        tab = ttk.Frame(self.notebook, style="Dark.TFrame", padding=12)
        self.notebook.add(tab, text="GeoIP & Hardware")

        tab.grid_columnconfigure(0, weight=1)
        tab.grid_columnconfigure(1, weight=1)
        tab.grid_rowconfigure(1, weight=1)
        tab.grid_rowconfigure(3, weight=1)

        ttk.Label(tab, text="Coarse GeoIP Countries (Zero IPs Stored)", style="Section.TLabel").grid(row=0, column=0, sticky="w", pady=(0, 4), padx=(0, 10))
        ttk.Label(tab, text="Locale & Timezone Demographics", style="Section.TLabel").grid(row=0, column=1, sticky="w", pady=(0, 4))

        cc_box, self.tree_geo_cc = _build_treeview(
            tab,
            [("country", "Country", 80), ("region", "Region", 160), ("devices", "Devices", 80), ("pct", "Share %", 80), ("active_30d", "30d Active", 85)],
            height=9,
        )
        cc_box.grid(row=1, column=0, sticky="nsew", padx=(0, 10), pady=(0, 10))
        self.tree_geo_cc.bind("<Double-1>", lambda _e: self._drilldown_from_tree(self.tree_geo_cc, 0))

        loc_box, self.tree_geo_locale = _build_treeview(
            tab,
            [("locale", "Locale", 150), ("timezone", "Timezone", 200), ("count", "Devices", 80), ("pct", "Share %", 80)],
            height=9,
        )
        loc_box.grid(row=1, column=1, sticky="nsew", pady=(0, 10))

        ttk.Label(tab, text="Hardware & Network Profiles", style="Section.TLabel").grid(row=2, column=0, columnspan=2, sticky="w", pady=(0, 4))
        hw_box, self.tree_hardware = _build_treeview(
            tab,
            [("arch", "CPU Arch", 120), ("screen", "Screen Res", 140), ("net", "Connection", 130), ("count", "Devices", 90), ("pct", "Share %", 90)],
            height=9,
        )
        hw_box.grid(row=3, column=0, columnspan=2, sticky="nsew")

    def _build_extractors_features_tab(self) -> None:
        ttk = self.ttk
        tab = ttk.Frame(self.notebook, style="Dark.TFrame", padding=12)
        self.notebook.add(tab, text="Extractors & Features")

        tab.grid_columnconfigure(0, weight=1)
        tab.grid_columnconfigure(1, weight=1)
        tab.grid_rowconfigure(1, weight=1)

        ttk.Label(tab, text="Extractor Reliability (Zero URLs / Zero Filenames)", style="Section.TLabel").grid(row=0, column=0, sticky="w", pady=(0, 4), padx=(0, 10))
        ttk.Label(tab, text="Feature Adoption", style="Section.TLabel").grid(row=0, column=1, sticky="w", pady=(0, 4))

        ext_box, self.tree_extractors = _build_treeview(
            tab,
            [("extractor", "Extractor", 130), ("ok", "OK", 80), ("fail", "Failed", 80), ("total", "Total", 85), ("rate", "Success %", 95)],
        )
        ext_box.grid(row=1, column=0, sticky="nsew", padx=(0, 10))

        feat_box, self.tree_features = _build_treeview(
            tab,
            [("feature", "Feature", 180), ("devices", "Devices", 95), ("pct", "Adoption %", 100)],
        )
        feat_box.grid(row=1, column=1, sticky="nsew")
        self.tree_features.bind("<Double-1>", lambda _e: self._drilldown_from_tree(self.tree_features, 0))

    def _build_cohorts_policy_tab(self) -> None:
        ttk = self.ttk
        tab = ttk.Frame(self.notebook, style="Dark.TFrame", padding=12)
        self.notebook.add(tab, text="Retention & Policy")

        tab.grid_columnconfigure(0, weight=1)
        tab.grid_columnconfigure(1, weight=1)
        tab.grid_rowconfigure(1, weight=1)
        tab.grid_rowconfigure(3, weight=1)

        ttk.Label(tab, text="Weekly Retention Cohorts", style="Section.TLabel").grid(row=0, column=0, sticky="w", pady=(0, 4), padx=(0, 10))
        ttk.Label(tab, text="Crash Rate by Version (per 1,000 Runs)", style="Section.TLabel").grid(row=0, column=1, sticky="w", pady=(0, 4))

        coh_box, self.tree_cohorts = _build_treeview(
            tab,
            [
                ("week", "Week", 105),
                ("new", "New", 65),
                ("returning", "Returning", 85),
                ("power", "Power (>=10)", 95),
                ("retention", "Retention %", 95),
                ("avg_runs", "Avg Runs", 80),
            ],
            height=9,
        )
        coh_box.grid(row=1, column=0, sticky="nsew", padx=(0, 10), pady=(0, 10))

        rate_box, self.tree_crash_rates = _build_treeview(
            tab,
            [("version", "Version", 95), ("devices", "Devices", 80), ("runs", "Runs", 80), ("crashes", "Crashes", 80), ("rate", "Per 1k Runs", 100)],
            height=9,
        )
        rate_box.grid(row=1, column=1, sticky="nsew", pady=(0, 10))

        ttk.Label(tab, text="Version-Policy Check Traffic (GET /version-policy — Includes --no-telemetry)", style="Section.TLabel").grid(row=2, column=0, columnspan=2, sticky="w", pady=(0, 4))
        pol_box, self.tree_policy_traffic = _build_treeview(
            tab,
            [("date", "Date (UTC)", 110), ("version", "Client Ver", 110), ("surface", "Surface", 160), ("country", "Country", 100), ("hits", "Hits", 100)],
            height=9,
        )
        pol_box.grid(row=3, column=0, columnspan=2, sticky="nsew")

    def _build_version_policy_tab(self) -> None:
        tk, ttk = self.tk, self.ttk
        tab = ttk.Frame(self.notebook, style="Dark.TFrame", padding=14)
        self.policy_tab = tab
        self.notebook.add(tab, text="Version Policy")

        tab.grid_columnconfigure(0, weight=3)
        tab.grid_columnconfigure(1, weight=2)
        tab.grid_rowconfigure(1, weight=1)

        ttk.Label(
            tab,
            text="Remote Version Policy Editor (Neon app_version_policy + Optional version_policy.json Sync)",
            style="Section.TLabel",
        ).grid(row=0, column=0, sticky="w", pady=(0, 8), padx=(0, 12))
        ttk.Label(
            tab,
            text="Live Policy Impact Preview (Current Installed Versions)",
            style="Section.TLabel",
        ).grid(row=0, column=1, sticky="w", pady=(0, 8))

        form_card = tk.Frame(tab, bg=self.BG_CARD, highlightbackground=self.BORDER, highlightthickness=1, padx=16, pady=14)
        form_card.grid(row=1, column=0, sticky="nsew", padx=(0, 12))
        form_card.grid_columnconfigure(1, weight=1)

        self.policy_latest_var = tk.StringVar(value="5.8.0")
        self.policy_min_var = tk.StringVar(value="5.2.0")
        self.policy_mode_var = tk.StringVar(value="block")
        self.policy_blocked_var = tk.StringVar(value="")
        self.policy_url_var = tk.StringVar(value="https://github.com/Antony-Gh/Universal-Donwloader/releases/latest")
        self.policy_sync_file_var = tk.BooleanVar(value=(REPO_ROOT / "version_policy.json").is_file())
        self.policy_updated_var = tk.StringVar(value="Last updated: -")

        def _entry(parent: Any, var: Any, row: int, label: str) -> Any:
            ttk.Label(parent, text=label, style="CardTitle.TLabel").grid(row=row, column=0, sticky="w", pady=6, padx=(0, 12))
            ent = tk.Entry(
                parent,
                textvariable=var,
                bg=self.BG_CARD_ALT,
                fg=self.FG_PRIMARY,
                insertbackground=self.FG_PRIMARY,
                relief="flat",
                font=("Segoe UI", 10),
            )
            ent.grid(row=row, column=1, sticky="ew", ipady=5, pady=6)
            return ent

        e_latest = _entry(form_card, self.policy_latest_var, 0, "Latest Version:")
        e_min = _entry(form_card, self.policy_min_var, 1, "Min Supported Version:")

        ttk.Label(form_card, text="Enforcement Mode:", style="CardTitle.TLabel").grid(row=2, column=0, sticky="w", pady=6, padx=(0, 12))
        self.policy_mode_combo = ttk.Combobox(
            form_card,
            textvariable=self.policy_mode_var,
            values=["block", "warn", "allow"],
            state="readonly",
            width=18,
        )
        self.policy_mode_combo.grid(row=2, column=1, sticky="w", pady=6)

        e_blocked = _entry(form_card, self.policy_blocked_var, 3, "Blocked Versions (CSV):")
        _entry(form_card, self.policy_url_var, 4, "Download URL:")

        ttk.Label(form_card, text="Sunset Message:", style="CardTitle.TLabel").grid(row=5, column=0, sticky="nw", pady=6, padx=(0, 12))
        self.policy_msg_text = tk.Text(
            form_card,
            height=4,
            bg=self.BG_CARD_ALT,
            fg=self.FG_PRIMARY,
            insertbackground=self.FG_PRIMARY,
            relief="flat",
            font=("Segoe UI", 10),
            wrap="word",
        )
        self.policy_msg_text.grid(row=5, column=1, sticky="ew", pady=6)

        sync_chk = tk.Checkbutton(
            form_card,
            text="Also update local repo version_policy.json",
            variable=self.policy_sync_file_var,
            bg=self.BG_CARD,
            fg=self.FG_SECONDARY,
            selectcolor=self.BG_CARD_ALT,
            activebackground=self.BG_CARD,
            activeforeground=self.FG_PRIMARY,
            highlightthickness=0,
        )
        sync_chk.grid(row=6, column=1, sticky="w", pady=(6, 4))

        ttk.Label(form_card, textvariable=self.policy_updated_var, style="CardSub.TLabel").grid(row=7, column=1, sticky="w", pady=(2, 10))

        btn_row = ttk.Frame(form_card, style="Card.TFrame")
        btn_row.grid(row=8, column=0, columnspan=2, sticky="ew", pady=(6, 0))
        self.save_policy_btn = ttk.Button(btn_row, text="Save Policy to Neon DB", style="Accent.TButton", command=self._save_policy_clicked)
        self.save_policy_btn.pack(side="left", padx=(0, 8))
        ttk.Button(btn_row, text="Reload from DB", style="Secondary.TButton", command=self.refresh_async).pack(side="left", padx=(0, 8))
        ttk.Button(btn_row, text="Load version_policy.json", style="Secondary.TButton", command=self._load_policy_from_local_file).pack(side="left")

        for w in (e_latest, e_min, e_blocked):
            w.bind("<KeyRelease>", lambda _e: self._refresh_policy_preview())
        self.policy_mode_combo.bind("<<ComboboxSelected>>", lambda _e: self._refresh_policy_preview())

        preview_box, self.tree_policy_preview = _build_treeview(
            tab,
            [
                ("version", "Installed Ver", 110),
                ("devices", "Devices", 80),
                ("share", "Share %", 80),
                ("status", "Policy Effect", 150),
            ],
            height=14,
        )
        preview_box.grid(row=1, column=1, sticky="nsew")

    def _build_crashes_tab(self) -> None:
        tk, ttk = self.tk, self.ttk
        tab = ttk.Frame(self.notebook, style="Dark.TFrame", padding=12)
        self.crashes_tab = tab
        self.notebook.add(tab, text="Crashes")

        filter_bar = ttk.Frame(tab, style="Dark.TFrame")
        filter_bar.pack(fill="x", pady=(0, 8))

        ttk.Label(filter_bar, text="Search:", style="Dark.TLabel").pack(side="left", padx=(0, 6))
        self.crash_search_var = tk.StringVar()
        crash_search_entry = tk.Entry(
            filter_bar,
            textvariable=self.crash_search_var,
            bg=self.BG_CARD,
            fg=self.FG_PRIMARY,
            insertbackground=self.FG_PRIMARY,
            relief="flat",
            width=26,
        )
        crash_search_entry.pack(side="left", ipady=4, padx=(0, 10))
        crash_search_entry.bind("<KeyRelease>", lambda _e: self._apply_crash_filters())

        ttk.Label(filter_bar, text="Platform:", style="Dark.TLabel").pack(side="left", padx=(0, 6))
        self.crash_platform_var = tk.StringVar(value="All")
        self.crash_platform_combo = ttk.Combobox(
            filter_bar,
            textvariable=self.crash_platform_var,
            values=["All", "Desktop", "CLI", "Android"],
            state="readonly",
            width=12,
        )
        self.crash_platform_combo.pack(side="left", padx=(0, 10))
        self.crash_platform_combo.bind("<<ComboboxSelected>>", lambda _e: self._apply_crash_filters())

        ttk.Label(filter_bar, text="Ver:", style="Dark.TLabel").pack(side="left", padx=(0, 4))
        self.crash_version_var = tk.StringVar(value="All")
        self.crash_version_combo = ttk.Combobox(
            filter_bar,
            textvariable=self.crash_version_var,
            values=["All"],
            state="readonly",
            width=9,
        )
        self.crash_version_combo.pack(side="left", padx=(0, 8))
        self.crash_version_combo.bind("<<ComboboxSelected>>", lambda _e: self._apply_crash_filters())

        ttk.Button(filter_bar, text="Clear", style="Secondary.TButton", command=self._clear_crash_filters).pack(side="left", padx=(0, 10))
        self.crash_count_var = tk.StringVar(value="0 crashes")
        ttk.Label(filter_bar, textvariable=self.crash_count_var, style="SubHeader.TLabel").pack(side="left")

        ttk.Button(filter_bar, text="Delete Filtered", style="Danger.TButton", command=self._delete_filtered_crashes).pack(side="right")
        ttk.Button(filter_bar, text="Delete Crash", style="Danger.TButton", command=self._delete_selected_crash).pack(side="right", padx=(0, 6))
        ttk.Button(filter_bar, text="Inspect Device", style="Secondary.TButton", command=self._inspect_crash_device).pack(side="right", padx=(0, 6))
        ttk.Button(filter_bar, text="Copy Trace", style="Secondary.TButton", command=self._copy_selected_crash_trace).pack(side="right", padx=(0, 6))

        ttk.Label(tab, text="Top Error Groups (Click group to filter crash reports)", style="Section.TLabel").pack(anchor="w", pady=(0, 4))
        sum_box, self.tree_crash_groups = _build_treeview(
            tab,
            [("platform", "Platform", 100), ("version", "Version", 90), ("error_type", "Error Type", 220), ("count", "Occurrences", 100), ("last_seen", "Last Seen", 160)],
            height=5,
        )
        sum_box.pack(fill="x", pady=(0, 10))
        self.tree_crash_groups.bind("<<TreeviewSelect>>", self._on_crash_group_selected)

        ttk.Label(tab, text="All Crash Reports (Click row to inspect full stack trace)", style="Section.TLabel").pack(anchor="w", pady=(0, 4))
        crash_box, self.tree_crashes = _build_treeview(
            tab,
            [("occurred_at", "Occurred At", 150), ("install_id", "Device ID", 110), ("platform", "Platform", 95), ("version", "Ver", 70), ("os", "OS", 150), ("error_type", "Error Type", 170), ("message", "Message", 360)],
            height=8,
        )
        crash_box.pack(fill="both", expand=True)
        self.tree_crashes.bind("<<TreeviewSelect>>", self._on_crash_selected)

        ttk.Label(tab, text="Stack Trace Inspector", style="Section.TLabel").pack(anchor="w", pady=(8, 4))
        trace_wrap = ttk.Frame(tab, style="Dark.TFrame")
        trace_wrap.pack(fill="x")
        self.crash_trace_text = tk.Text(
            trace_wrap,
            height=9,
            bg=self.BG_CARD,
            fg=self.FG_PRIMARY,
            insertbackground=self.FG_PRIMARY,
            relief="flat",
            font=("Consolas", 9),
            wrap="none",
        )
        trace_y = ttk.Scrollbar(trace_wrap, orient="vertical", command=self.crash_trace_text.yview)
        trace_x = ttk.Scrollbar(trace_wrap, orient="horizontal", command=self.crash_trace_text.xview)
        self.crash_trace_text.configure(yscrollcommand=trace_y.set, xscrollcommand=trace_x.set)
        self.crash_trace_text.grid(row=0, column=0, sticky="nsew")
        trace_y.grid(row=0, column=1, sticky="ns")
        trace_x.grid(row=1, column=0, sticky="ew")
        trace_wrap.grid_rowconfigure(0, weight=1)
        trace_wrap.grid_columnconfigure(0, weight=1)

    def _build_github_friends_tab(self) -> None:
        ttk = self.ttk
        tab = ttk.Frame(self.notebook, style="Dark.TFrame", padding=12)
        self.notebook.add(tab, text="GitHub & Friends")

        tab.grid_columnconfigure(0, weight=1)
        tab.grid_columnconfigure(1, weight=1)
        tab.grid_rowconfigure(1, weight=1)

        ttk.Label(tab, text="GitHub Release Downloads", style="Section.TLabel").grid(row=0, column=0, sticky="w", pady=(0, 4), padx=(0, 10))
        ttk.Label(tab, text="Tagged Friends, Beta Testers & CI Runners", style="Section.TLabel").grid(row=0, column=1, sticky="w", pady=(0, 4))

        gh_box, self.tree_github = _build_treeview(
            tab,
            [("tag", "Release", 100), ("published", "Published", 120), ("downloads", "Downloads", 100), ("assets", "Assets", 80)],
        )
        gh_box.grid(row=1, column=0, sticky="nsew", padx=(0, 10))

        fr_box, self.tree_friends = _build_treeview(
            tab,
            [("friend_tag", "Tag", 110), ("type", "Type", 90), ("model", "Model", 160), ("os", "OS", 140), ("runs", "Runs", 60), ("last_seen", "Last Seen", 140)],
        )
        fr_box.grid(row=1, column=1, sticky="nsew")
        self.tree_friends.bind("<Double-1>", lambda _e: self._drilldown_from_tree(self.tree_friends, 0))

    def _replace_rows(self, tree: Any, rows: List[Tuple[Any, ...]]) -> None:
        for child in tree.get_children():
            tree.delete(child)
        for idx, row in enumerate(rows):
            tree.insert("", "end", values=row, tags=("even" if idx % 2 == 0 else "odd",))
        tree.event_generate("<Configure>")

    def populate_data(self, data: Dict[str, Any]) -> None:
        self.data = data
        summary = data.get("summary") or {}
        policy = data.get("version_policy") or {}
        github = data.get("github") or {}

        total_devs = _safe_int(summary.get("total_unique_devices"))
        ci_devs = _safe_int(summary.get("github_actions_devices"))
        real_devs = max(0, total_devs - ci_devs)
        self.kpi_devices[0].set(f"{total_devs}")
        self.kpi_devices[1].set(f"Real: {real_devs} | CI: {ci_devs}")

        self.kpi_active[0].set(
            f"{_safe_int(summary.get('active_last_24_hours'))} / {_safe_int(summary.get('active_last_7_days'))} / {_safe_int(summary.get('active_last_30_days'))}"
        )
        self.kpi_active[1].set(f"Total Runs: {_safe_int(summary.get('total_heartbeats')):,}")

        dl_ok = _safe_int(summary.get("total_downloads_ok"))
        dl_fail = _safe_int(summary.get("total_downloads_failed"))
        dl_tot = dl_ok + dl_fail
        dl_rate = (dl_ok * 100.0 / dl_tot) if dl_tot > 0 else 100.0
        self.kpi_downloads[0].set(f"{dl_ok:,} OK / {dl_fail:,} Fail")
        self.kpi_downloads[1].set(f"Success Rate: {dl_rate:.1f}%")

        if github.get("success"):
            self.kpi_github[0].set(f"{_safe_int(github.get('total_downloads')):,}")
            self.kpi_github[1].set(
                f"Win: {_safe_int(github.get('windows_downloads')):,} | APK: {_safe_int(github.get('android_downloads')):,}"
            )
        else:
            self.kpi_github[0].set("-")
            self.kpi_github[1].set("GitHub skipped or unavailable")

        self.kpi_crashes[0].set(
            f"{_safe_int(summary.get('total_crashes'))} ({_safe_int(summary.get('crashes_last_7_days'))} / 7d)"
        )
        self.kpi_crashes[1].set(
            f"Avg RAM: {_safe_float(summary.get('avg_ram_gb')):.1f} GB | Cores: {_safe_float(summary.get('avg_cpu_cores')):.1f}"
        )

        if policy:
            self.policy_title_var.set(
                f"Remote Version Policy — Latest: v{policy.get('latest_version', '?')} | Min Supported: v{policy.get('min_supported_version', '?')} | Mode: {policy.get('enforcement_mode', '?')}"
            )
            self.policy_detail_var.set(
                f"Blocked: {policy.get('blocked_versions') or []} | URL: {policy.get('download_url', '-')} | Updated: {_short_ts(policy.get('updated_at'))}"
            )
            self._populate_policy_editor(policy)
        else:
            self.policy_title_var.set("Remote Version Policy: Unavailable")
            self.policy_detail_var.set("-")

        self._replace_rows(
            self.tree_versions,
            [
                (f"v{r.get('app_version', '?')}", _safe_int(r.get("install_count")), f"{_safe_float(r.get('percentage')):.1f}%")
                for r in (data.get("version_breakdown") or [])
            ],
        )
        self._replace_rows(
            self.tree_platforms,
            [
                (
                    r.get("device_type", "?"),
                    r.get("os_name", "?"),
                    _safe_int(r.get("install_count")),
                    f"{_safe_float(r.get('percentage')):.1f}%",
                    _safe_int(r.get("active_30d")),
                )
                for r in (data.get("platform_breakdown") or [])
            ],
        )

        # Dynamically populate device & crash filter dropdowns from live rows
        surfaces = sorted(
            {
                str(d.get("client_surface") or d.get("device_type") or "").strip()
                for d in (data.get("devices") or [])
                if str(d.get("client_surface") or d.get("device_type") or "").strip()
            }
        )
        base_surfaces = ["All", "Real Users Only", "GitHub Actions"]
        self.surface_combo.configure(values=base_surfaces + [s for s in surfaces if s not in base_surfaces])

        dev_versions = sorted(
            {str(d.get("app_version") or "").strip() for d in (data.get("devices") or []) if str(d.get("app_version") or "").strip()},
            key=_parse_version_tuple,
            reverse=True,
        )
        self.device_version_combo.configure(values=["All"] + dev_versions)

        crash_platforms = sorted(
            {str(c.get("client_platform") or "").strip() for c in (data.get("crashes") or []) if str(c.get("client_platform") or "").strip()}
        )
        self.crash_platform_combo.configure(values=["All"] + crash_platforms)
        crash_versions = sorted(
            {str(c.get("app_version") or "").strip() for c in (data.get("crashes") or []) if str(c.get("app_version") or "").strip()},
            key=_parse_version_tuple,
            reverse=True,
        )
        self.crash_version_combo.configure(values=["All"] + crash_versions)

        self._apply_device_filters()
        self._refresh_policy_preview()

        self._replace_rows(
            self.tree_geo_cc,
            [
                (
                    r.get("country_code", "?"),
                    r.get("country_region", "?"),
                    _safe_int(r.get("device_count")),
                    f"{_safe_float(r.get('percentage')):.1f}%",
                    _safe_int(r.get("active_30d")),
                )
                for r in (data.get("geo_countries") or [])
            ],
        )
        self._replace_rows(
            self.tree_geo_locale,
            [
                (r.get("locale", "?"), r.get("timezone", "?"), _safe_int(r.get("count")), f"{_safe_float(r.get('percentage')):.1f}%")
                for r in (data.get("geo_demographics") or [])
            ],
        )
        self._replace_rows(
            self.tree_hardware,
            [
                (
                    r.get("cpu_arch", "?"),
                    r.get("screen_res", "?"),
                    r.get("connection_type", "?"),
                    _safe_int(r.get("count")),
                    f"{_safe_float(r.get('percentage')):.1f}%",
                )
                for r in (data.get("hardware_specs") or [])
            ],
        )

        self._replace_rows(
            self.tree_extractors,
            [
                (
                    r.get("extractor", "?"),
                    _safe_int(r.get("ok_count")),
                    _safe_int(r.get("fail_count")),
                    _safe_int(r.get("total_attempts")),
                    f"{_safe_float(r.get('success_rate_pct')):.1f}%",
                )
                for r in (data.get("extractor_health") or [])
            ],
        )
        self._replace_rows(
            self.tree_features,
            [
                (r.get("feature_name", "?"), _safe_int(r.get("device_count")), f"{_safe_float(r.get('adoption_pct')):.1f}%")
                for r in (data.get("feature_adoption") or [])
            ],
        )
        self._replace_rows(
            self.tree_cohorts,
            [
                (
                    str(r.get("cohort_week", "?"))[:10],
                    _safe_int(r.get("new_devices")),
                    _safe_int(r.get("returning_devices")),
                    _safe_int(r.get("power_devices")),
                    f"{_safe_float(r.get('retention_pct')):.1f}%",
                    f"{_safe_float(r.get('avg_heartbeats')):.1f}",
                )
                for r in (data.get("retention_cohorts") or [])
            ],
        )
        self._replace_rows(
            self.tree_crash_rates,
            [
                (
                    f"v{r.get('app_version', '?')}",
                    _safe_int(r.get("device_count")),
                    _safe_int(r.get("total_heartbeats")),
                    _safe_int(r.get("crash_count")),
                    f"{_safe_float(r.get('crashes_per_1000_runs')):.2f}",
                )
                for r in (data.get("crash_rates") or [])
            ],
        )
        self._replace_rows(
            self.tree_policy_traffic,
            [
                (
                    str(r.get("check_date", "?"))[:10],
                    r.get("client_version", "?"),
                    r.get("client_surface", "?"),
                    r.get("country_code", "?"),
                    _safe_int(r.get("check_count")),
                )
                for r in (data.get("policy_traffic") or [])
            ],
        )

        self._replace_rows(
            self.tree_crash_groups,
            [
                (
                    c.get("client_platform", "?"),
                    f"v{c.get('app_version', '?')}",
                    c.get("error_type", "?"),
                    _safe_int(c.get("occurrences")),
                    _short_ts(c.get("last_seen")),
                )
                for c in (data.get("crash_summary") or [])
            ],
        )

        self._apply_crash_filters()

        self._replace_rows(
            self.tree_github,
            [
                (
                    r.get("tag", "?"),
                    str(r.get("published_at") or "-")[:10],
                    _safe_int(r.get("downloads")),
                    _safe_int(r.get("asset_count")),
                )
                for r in (github.get("releases") or [])
            ],
        )
        self._replace_rows(
            self.tree_friends,
            [
                (
                    r.get("friend_tag", "-"),
                    r.get("device_type", "-"),
                    r.get("device_model") or "-",
                    r.get("os_name") or "-",
                    _safe_int(r.get("heartbeat_count")),
                    _short_ts(r.get("last_seen_at")),
                )
                for r in (data.get("friends") or [])
            ],
        )

    def _apply_device_filters(self) -> None:
        query = self.search_var.get().strip().lower()
        surf_filter = self.surface_filter_var.get()
        ver_filter = self.device_version_filter_var.get() if hasattr(self, "device_version_filter_var") else "All"
        devices = self.data.get("devices") or []
        self._devices_by_id.clear()
        for child in self.tree_devices.get_children():
            self.tree_devices.delete(child)

        shown = 0
        for d in devices:
            surface = str(d.get("client_surface") or d.get("device_type") or "-")
            is_ci = (
                surface.lower() == "github actions"
                or str(d.get("friend_tag") or "").lower() == "github-actions"
                or "github actions" in str(d.get("device_model") or "").lower()
                or "microsoft corporation virtual machine" in str(d.get("device_model") or "").lower()
            )
            if surf_filter == "Real Users Only" and is_ci:
                continue
            elif surf_filter not in ("All", "Real Users Only") and surf_filter.lower() not in surface.lower() and surf_filter.lower() != str(d.get("device_type") or "").lower():
                continue

            if ver_filter not in ("All", "") and str(d.get("app_version") or "").strip() != ver_filter:
                continue

            if query:
                haystack = " ".join(
                    str(d.get(k) or "")
                    for k in (
                        "install_id", "device_type", "device_model", "gpu_model", "cpu_brand",
                        "os_name", "country_code", "country_region", "locale", "timezone",
                        "friend_tag", "client_surface", "app_version", "yt_dlp_version",
                        "ffmpeg_version", "screen_res", "feature_flags", "extractor_stats",
                    )
                ).lower()
                if query not in haystack:
                    continue

            ram_s = f"{_safe_float(d.get('total_ram_gb')):.0f}G" if d.get("total_ram_gb") is not None else "-"
            disk_s = d.get("disk_free_bucket") or "-"
            cores = d.get("cpu_cores")
            arch = d.get("cpu_arch") or ""
            brand = d.get("cpu_brand") or ""
            cpu_s = brand or (f"{cores}c {arch}".strip() if cores else arch or "-")
            cc_loc = f"{d.get('country_code') or '-'} / {d.get('locale') or '-'}"
            net_pwr = f"{d.get('connection_type') or '-'} / {d.get('power_source') or '-'}"
            dl_s = f"{_safe_int(d.get('downloads_ok'))} / {_safe_int(d.get('downloads_failed'))}"
            feats = d.get("feature_flags") or []
            feats_s = ", ".join(str(x) for x in feats) if isinstance(feats, list) else str(feats or "-")

            iid = self.tree_devices.insert(
                "",
                "end",
                values=(
                    str(d.get("install_id") or "")[:12],
                    surface,
                    d.get("app_version") or "-",
                    d.get("os_name") or "-",
                    d.get("device_model") or "-",
                    d.get("gpu_model") or "-",
                    cpu_s,
                    f"{ram_s} / {disk_s}",
                    d.get("country_code") or "-",
                    cc_loc,
                    net_pwr,
                    dl_s,
                    feats_s or "-",
                    d.get("friend_tag") or "-",
                    _safe_int(d.get("heartbeat_count")),
                    _short_ts(d.get("last_seen_at")),
                ),
                tags=("even" if shown % 2 == 0 else "odd",),
            )
            self._devices_by_id[iid] = d
            shown += 1

        self.device_count_var.set(f"{shown} of {len(devices)} devices shown")
        self.tree_devices.event_generate("<Configure>")

    def _clear_device_filters(self) -> None:
        self.search_var.set("")
        self.surface_filter_var.set("All")
        self.device_version_filter_var.set("All")
        self._apply_device_filters()

    def _drilldown_from_tree(self, tree: Any, col_idx: int, *, strip_v: bool = False) -> None:
        sel = tree.selection()
        if not sel:
            return
        vals = tree.item(sel[0], "values")
        if not vals or col_idx >= len(vals):
            return
        token = str(vals[col_idx] or "").strip()
        if strip_v:
            token = token.lstrip("vV")
            if token and token in list(self.device_version_combo.cget("values")):
                self.device_version_filter_var.set(token)
                self.search_var.set("")
            else:
                self.search_var.set(token)
        else:
            self.search_var.set(token)
        self._apply_device_filters()
        self.notebook.select(1)

    def _on_device_selected(self, _event: Any = None) -> None:
        sel = self.tree_devices.selection()
        if not sel:
            return
        dev = self._devices_by_id.get(sel[0])
        if not dev:
            return
        dev_id = str(dev.get("install_id") or "")
        linked_crashes = [c for c in (self.data.get("crashes") or []) if str(c.get("install_id") or "") == dev_id]
        summary_lines = [
            f"Install ID:   {dev_id} | Surface: {dev.get('client_surface') or '-'} ({dev.get('device_type') or '-'}) | Friend: {dev.get('friend_tag') or '-'}",
            f"Version/Lang: v{dev.get('app_version') or '-'} | App Lang: {dev.get('app_language') or '-'} | Theme: {dev.get('theme_preset') or '-'}",
            f"OS / Model:   {dev.get('os_name') or '-'} | {dev.get('device_model') or '-'}",
            f"CPU / GPU:    {dev.get('cpu_brand') or '-'} ({dev.get('cpu_cores') or '-'} cores, {dev.get('cpu_arch') or '-'}) | GPU: {dev.get('gpu_model') or '-'}",
            f"RAM/Disk/Res: {dev.get('total_ram_gb') or '-'} GB | Disk: {dev.get('disk_free_bucket') or '-'} | Screen: {dev.get('screen_res') or '-'}",
            f"Net / Power:  {dev.get('connection_type') or '-'} | Power: {dev.get('power_source') or '-'}",
            f"Geo / Locale: Country={dev.get('country_code') or '-'} ({dev.get('country_region') or '-'}) | Locale={dev.get('locale') or '-'} | TZ={dev.get('timezone') or '-'}",
            f"Tools:        yt-dlp={dev.get('yt_dlp_version') or '-'} | ffmpeg={dev.get('ffmpeg_version') or '-'}",
            f"Activity:     Runs={_safe_int(dev.get('heartbeat_count'))} | DL OK={_safe_int(dev.get('downloads_ok'))} | DL Fail={_safe_int(dev.get('downloads_failed'))} | Crashes={len(linked_crashes)}",
            f"First / Last: {_short_ts(dev.get('first_seen_at'))} -> {_short_ts(dev.get('last_seen_at'))}",
            "-" * 88,
            json.dumps(dev, indent=2, default=str),
        ]
        self.device_detail_text.delete("1.0", "end")
        self.device_detail_text.insert("1.0", "\n".join(summary_lines))

    def _copy_selected_device_json(self) -> None:
        sel = self.tree_devices.selection()
        if not sel:
            return
        dev = self._devices_by_id.get(sel[0])
        if not dev:
            return
        self.root.clipboard_clear()
        self.root.clipboard_append(json.dumps(dev, indent=2, default=str))
        self.status_var.set(f"Copied full JSON for device {dev.get('install_id')}")

    def _edit_selected_friend_tag(self) -> None:
        import tkinter.messagebox as messagebox
        import tkinter.simpledialog as simpledialog

        sel = self.tree_devices.selection()
        if not sel:
            return
        dev = self._devices_by_id.get(sel[0])
        if not dev or not dev.get("install_id"):
            return
        if not self.dsn:
            messagebox.showwarning("No Database", "NEON_DATABASE_URL is not configured.")
            return

        install_id = str(dev["install_id"])
        current_tag = str(dev.get("friend_tag") or "")
        new_tag = simpledialog.askstring(
            "Edit Friend / Beta Tag",
            f"Enter friend_tag for device {install_id[:12]} (leave blank to clear):",
            initialvalue=current_tag,
            parent=self.root,
        )
        if new_tag is None:
            return
        clean_tag = new_tag.strip().lower()
        tag_sql = f"'{_sql_escape(clean_tag[:64])}'" if clean_tag else "NULL"

        def _worker() -> None:
            try:
                esc_id = _sql_escape(install_id)
                execute_neon_sql(
                    self.dsn,
                    f"UPDATE device_installs SET friend_tag = {tag_sql} WHERE install_id = '{esc_id}'::UUID;",
                    self.auth_token,
                )
                self.root.after(0, lambda: self.status_var.set(f"Updated friend_tag for {install_id[:12]} -> {clean_tag or '(cleared)'}"))
                self.root.after(0, self.refresh_async)
            except Exception as exc:
                self.root.after(0, lambda: messagebox.showerror("Update Failed", str(exc)))

        threading.Thread(target=_worker, daemon=True).start()

    def _view_selected_device_crashes(self) -> None:
        sel = self.tree_devices.selection()
        if not sel:
            return
        dev = self._devices_by_id.get(sel[0])
        if not dev:
            return
        install_id = str(dev.get("install_id") or "")
        if not install_id:
            return
        self.crash_platform_var.set("All")
        self.crash_version_var.set("All")
        self.crash_search_var.set(install_id)
        self._apply_crash_filters()
        self.notebook.select(self.crashes_tab)

    def _apply_crash_filters(self) -> None:
        query = self.crash_search_var.get().strip().lower() if hasattr(self, "crash_search_var") else ""
        plat_filter = self.crash_platform_var.get() if hasattr(self, "crash_platform_var") else "All"
        ver_filter = self.crash_version_var.get() if hasattr(self, "crash_version_var") else "All"
        crashes = self.data.get("crashes") or []

        self._crashes_by_iid.clear()
        for child in self.tree_crashes.get_children():
            self.tree_crashes.delete(child)

        shown = 0
        for c in crashes:
            if plat_filter not in ("All", "") and str(c.get("client_platform") or "").strip().lower() != plat_filter.lower():
                continue
            if ver_filter not in ("All", "") and str(c.get("app_version") or "").strip() != ver_filter:
                continue
            if query:
                haystack = " ".join(
                    str(c.get(k) or "")
                    for k in (
                        "crash_id", "install_id", "client_platform", "app_version",
                        "os_name", "error_type", "error_message", "stack_trace",
                        "device_model", "client_surface", "friend_tag",
                    )
                ).lower()
                if query not in haystack:
                    continue

            iid = self.tree_crashes.insert(
                "",
                "end",
                values=(
                    _short_ts(c.get("occurred_at")),
                    str(c.get("install_id") or "-")[:12],
                    c.get("client_platform", "?"),
                    f"v{c.get('app_version', '?')}",
                    c.get("os_name") or "-",
                    c.get("error_type", "?"),
                    c.get("error_message") or "-",
                ),
                tags=("even" if shown % 2 == 0 else "odd",),
            )
            self._crashes_by_iid[iid] = c
            shown += 1

        if hasattr(self, "crash_count_var"):
            self.crash_count_var.set(f"{shown} of {len(crashes)} crashes shown")
        self.tree_crashes.event_generate("<Configure>")

    def _clear_crash_filters(self) -> None:
        self.crash_search_var.set("")
        self.crash_platform_var.set("All")
        self.crash_version_var.set("All")
        self._apply_crash_filters()

    def _on_crash_group_selected(self, _event: Any = None) -> None:
        sel = self.tree_crash_groups.selection()
        if not sel:
            return
        vals = self.tree_crash_groups.item(sel[0], "values")
        if not vals or len(vals) < 3:
            return
        plat = str(vals[0] or "All")
        ver = str(vals[1] or "All").lstrip("vV")
        err_type = str(vals[2] or "")
        if plat in list(self.crash_platform_combo.cget("values")):
            self.crash_platform_var.set(plat)
        if ver in list(self.crash_version_combo.cget("values")):
            self.crash_version_var.set(ver)
        self.crash_search_var.set(err_type)
        self._apply_crash_filters()

    def _on_crash_selected(self, _event: Any = None) -> None:
        sel = self.tree_crashes.selection()
        if not sel:
            return
        crash = self._crashes_by_iid.get(sel[0])
        if not crash:
            return
        self.crash_trace_text.delete("1.0", "end")
        dev_ctx = ""
        if crash.get("device_model") or crash.get("client_surface") or crash.get("friend_tag"):
            dev_ctx = (
                f"Device Info: {crash.get('device_model') or '-'} | "
                f"Surface: {crash.get('client_surface') or '-'} | "
                f"Country: {crash.get('country_code') or '-'} | "
                f"Friend: {crash.get('friend_tag') or '-'}\n"
            )
        header = (
            f"Crash ID: {crash.get('crash_id')} | Device: {crash.get('install_id')} | "
            f"Platform: {crash.get('client_platform')} v{crash.get('app_version')} ({crash.get('os_name')})\n"
            f"{dev_ctx}"
            f"Error: {crash.get('error_type')}: {crash.get('error_message')}\n"
            + ("-" * 80)
            + "\n"
        )
        self.crash_trace_text.insert("1.0", header + str(crash.get("stack_trace") or "(No stack trace recorded)"))

    def _copy_selected_crash_trace(self) -> None:
        text = self.crash_trace_text.get("1.0", "end").strip()
        if text:
            self.root.clipboard_clear()
            self.root.clipboard_append(text)
            self.status_var.set("Copied crash details and stack trace to clipboard.")

    def _inspect_crash_device(self) -> None:
        sel = self.tree_crashes.selection()
        if not sel:
            return
        crash = self._crashes_by_iid.get(sel[0])
        if not crash:
            return
        install_id = str(crash.get("install_id") or "")
        if not install_id:
            return
        self.surface_filter_var.set("All")
        self.device_version_filter_var.set("All")
        self.search_var.set(install_id)
        self._apply_device_filters()
        children = self.tree_devices.get_children()
        if children:
            self.tree_devices.selection_set(children[0])
            self._on_device_selected()
        self.notebook.select(1)

    def _delete_selected_crash(self) -> None:
        import tkinter.messagebox as messagebox

        sel = self.tree_crashes.selection()
        if not sel or not self.dsn:
            return
        crash = self._crashes_by_iid.get(sel[0])
        if not crash or not crash.get("crash_id"):
            return
        crash_id = str(crash["crash_id"])
        if not messagebox.askyesno("Delete Crash Report", f"Delete crash report {crash_id}?"):
            return

        def _worker() -> None:
            try:
                esc = _sql_escape(crash_id)
                execute_neon_sql(self.dsn, f"DELETE FROM app_crash_reports WHERE id = '{esc}'::UUID;", self.auth_token)
                self.root.after(0, lambda: self.status_var.set(f"Deleted crash {crash_id}"))
                self.root.after(0, self.refresh_async)
            except Exception as exc:
                self.root.after(0, lambda: messagebox.showerror("Delete Crash Failed", str(exc)))

        threading.Thread(target=_worker, daemon=True).start()

    def _delete_filtered_crashes(self) -> None:
        import tkinter.messagebox as messagebox

        if not self.dsn:
            return
        crash_ids = [str(c["crash_id"]) for c in self._crashes_by_iid.values() if c.get("crash_id")]
        if not crash_ids:
            return
        if not messagebox.askyesno(
            "Delete Filtered Crash Reports",
            f"Permanently delete {len(crash_ids)} currently visible crash report(s) from Neon?",
        ):
            return

        def _worker() -> None:
            try:
                id_list = ", ".join(f"'{_sql_escape(cid)}'::UUID" for cid in crash_ids)
                execute_neon_sql(self.dsn, f"DELETE FROM app_crash_reports WHERE id IN ({id_list});", self.auth_token)
                self.root.after(0, lambda: self.status_var.set(f"Deleted {len(crash_ids)} crash report(s)"))
                self.root.after(0, self.refresh_async)
            except Exception as exc:
                self.root.after(0, lambda: messagebox.showerror("Bulk Delete Failed", str(exc)))

        threading.Thread(target=_worker, daemon=True).start()

    def _open_policy_editor_tab(self) -> None:
        self.notebook.select(self.policy_tab)

    def _populate_policy_editor(self, policy: Dict[str, Any]) -> None:
        if not hasattr(self, "policy_latest_var"):
            return
        self.policy_latest_var.set(str(policy.get("latest_version") or ""))
        self.policy_min_var.set(str(policy.get("min_supported_version") or ""))
        mode = str(policy.get("enforcement_mode") or "block").strip().lower()
        self.policy_mode_var.set(mode if mode in ("block", "warn", "allow") else "block")
        blocked = policy.get("blocked_versions") or []
        if isinstance(blocked, list):
            self.policy_blocked_var.set(", ".join(str(x) for x in blocked))
        else:
            self.policy_blocked_var.set(str(blocked))
        self.policy_url_var.set(str(policy.get("download_url") or ""))
        self.policy_msg_text.delete("1.0", "end")
        self.policy_msg_text.insert("1.0", str(policy.get("sunset_message") or ""))
        self.policy_updated_var.set(f"Last updated in DB: {_short_ts(policy.get('updated_at'))}")
        self._refresh_policy_preview()

    def _draft_policy_dict(self) -> Dict[str, Any]:
        raw_blocked = self.policy_blocked_var.get().strip()
        blocked_list = [x.strip().lstrip("vV") for x in raw_blocked.split(",") if x.strip()]
        return {
            "latest_version": self.policy_latest_var.get().strip().lstrip("vV"),
            "min_supported_version": self.policy_min_var.get().strip().lstrip("vV"),
            "enforcement_mode": self.policy_mode_var.get().strip().lower(),
            "blocked_versions": blocked_list,
            "download_url": self.policy_url_var.get().strip(),
            "sunset_message": self.policy_msg_text.get("1.0", "end").strip(),
        }

    def _refresh_policy_preview(self) -> None:
        if not hasattr(self, "tree_policy_preview"):
            return
        draft = self._draft_policy_dict()
        rows = []
        for r in (self.data.get("version_breakdown") or []):
            ver = str(r.get("app_version") or "?")
            rows.append(
                (
                    f"v{ver}",
                    _safe_int(r.get("install_count")),
                    f"{_safe_float(r.get('percentage')):.1f}%",
                    evaluate_policy_for_version(ver, draft),
                )
            )
        self._replace_rows(self.tree_policy_preview, rows)

    def _load_policy_from_local_file(self) -> None:
        import tkinter.messagebox as messagebox

        policy_path = REPO_ROOT / "version_policy.json"
        if not policy_path.is_file():
            messagebox.showwarning("Not Found", f"Local policy file not found:\n{policy_path}")
            return
        try:
            loaded = json.loads(policy_path.read_text(encoding="utf-8"))
            self._populate_policy_editor(loaded)
            self.status_var.set(f"Loaded draft policy from {policy_path.name} (not yet saved to Neon).")
        except Exception as exc:
            messagebox.showerror("Load Failed", str(exc))

    def _save_policy_clicked(self) -> None:
        import tkinter.messagebox as messagebox

        if not self.dsn:
            messagebox.showwarning("No Database", "NEON_DATABASE_URL is not configured.")
            return
        draft = self._draft_policy_dict()
        sync_local = bool(self.policy_sync_file_var.get())
        self.save_policy_btn.configure(state="disabled")
        self.status_var.set("Saving remote version policy to Neon PostgreSQL...")

        def _worker() -> None:
            try:
                saved = save_version_policy_to_neon(self.dsn, draft, self.auth_token)
                local_msg = ""
                if sync_local:
                    p = save_local_version_policy_file(saved)
                    local_msg = f" and {p.name}"
                self.root.after(0, lambda: self._on_policy_saved(saved, local_msg, None))
            except Exception as exc:
                self.root.after(0, lambda: self._on_policy_saved(None, "", str(exc)))

        threading.Thread(target=_worker, daemon=True).start()

    def _on_policy_saved(self, saved: Optional[Dict[str, Any]], local_msg: str, err: Optional[str]) -> None:
        import tkinter.messagebox as messagebox

        self.save_policy_btn.configure(state="normal")
        if err:
            self.status_var.set(f"Policy save failed: {err}")
            messagebox.showerror("Policy Save Failed", err)
            return
        if saved:
            self.data["version_policy"] = saved
            self.policy_title_var.set(
                f"Remote Version Policy — Latest: v{saved.get('latest_version', '?')} | Min Supported: v{saved.get('min_supported_version', '?')} | Mode: {saved.get('enforcement_mode', '?')}"
            )
            self.policy_detail_var.set(
                f"Blocked: {saved.get('blocked_versions') or []} | URL: {saved.get('download_url', '-')} | Updated: {_short_ts(saved.get('updated_at'))}"
            )
            self._populate_policy_editor(saved)
            self.status_var.set(f"Saved version policy to Neon PostgreSQL{local_msg}.")
            messagebox.showinfo("Policy Updated", f"Remote version policy updated in Neon PostgreSQL{local_msg}.")

    def _open_connection_dialog(self) -> None:
        import tkinter as tk
        import tkinter.ttk as ttk
        import tkinter.messagebox as messagebox

        dlg = tk.Toplevel(self.root)
        dlg.title("Neon / Telemetry Proxy Connection")
        dlg.configure(bg=self.BG_DARK)
        dlg.geometry("580x210")
        dlg.transient(self.root)
        dlg.grab_set()

        dsn_var = tk.StringVar(value=self.dsn or "")
        key_var = tk.StringVar(value=self.auth_token or "")

        frame = ttk.Frame(dlg, style="Dark.TFrame", padding=16)
        frame.pack(fill="both", expand=True)
        frame.grid_columnconfigure(1, weight=1)

        ttk.Label(frame, text="NEON_DATABASE_URL:", style="Dark.TLabel").grid(row=0, column=0, sticky="w", pady=6, padx=(0, 8))
        tk.Entry(frame, textvariable=dsn_var, bg=self.BG_CARD, fg=self.FG_PRIMARY, insertbackground=self.FG_PRIMARY, relief="flat").grid(row=0, column=1, sticky="ew", ipady=4, pady=6)

        ttk.Label(frame, text="NEON_TELEMETRY_KEY:", style="Dark.TLabel").grid(row=1, column=0, sticky="w", pady=6, padx=(0, 8))
        tk.Entry(frame, textvariable=key_var, bg=self.BG_CARD, fg=self.FG_PRIMARY, insertbackground=self.FG_PRIMARY, relief="flat", show="*").grid(row=1, column=1, sticky="ew", ipady=4, pady=6)

        def _apply() -> None:
            new_dsn = dsn_var.get().strip()
            if not new_dsn:
                messagebox.showwarning("Missing URL", "Please enter a Neon DSN or HTTPS /sql proxy URL.", parent=dlg)
                return
            self.dsn = new_dsn
            self.auth_token = key_var.get().strip() or None
            dlg.destroy()
            self.refresh_async()

        btns = ttk.Frame(frame, style="Dark.TFrame")
        btns.grid(row=2, column=0, columnspan=2, sticky="e", pady=(14, 0))
        ttk.Button(btns, text="Cancel", style="Secondary.TButton", command=dlg.destroy).pack(side="left", padx=(0, 8))
        ttk.Button(btns, text="Connect & Refresh", style="Accent.TButton", command=_apply).pack(side="left")

    def _copy_selected_uuid(self) -> None:
        sel = self.tree_devices.selection()
        if not sel:
            return
        dev = self._devices_by_id.get(sel[0])
        if not dev:
            return
        install_id = str(dev.get("install_id") or "")
        if install_id:
            self.root.clipboard_clear()
            self.root.clipboard_append(install_id)
            self.status_var.set(f"Copied install UUID: {install_id}")

    def _delete_selected_device(self) -> None:
        import tkinter.messagebox as messagebox

        sel = self.tree_devices.selection()
        if not sel or not self.dsn:
            return
        dev = self._devices_by_id.get(sel[0])
        if not dev or not dev.get("install_id"):
            return
        install_id = str(dev["install_id"])
        confirmed = messagebox.askyesno(
            "Delete Device Telemetry",
            f"Permanently delete Neon telemetry and crash reports for device:\n\n{install_id}\n({dev.get('device_model') or '-'})?",
        )
        if not confirmed:
            return

        def _worker() -> None:
            try:
                esc = _sql_escape(install_id)
                execute_neon_sql(self.dsn, f"SELECT delete_device_telemetry('{esc}'::UUID);", self.auth_token)
                self.root.after(0, lambda: self.status_var.set(f"Deleted telemetry for {install_id}"))
                self.root.after(0, self.refresh_async)
            except Exception as exc:
                self.root.after(0, lambda: messagebox.showerror("Delete Failed", str(exc)))

        threading.Thread(target=_worker, daemon=True).start()

    def export_dialog(self) -> None:
        import tkinter.filedialog as filedialog
        import tkinter.messagebox as messagebox

        target_dir = filedialog.askdirectory(title="Select folder for CSV & JSON export")
        if not target_dir:
            return
        written = export_csv_bundle(self.data, Path(target_dir))
        self.status_var.set(f"Exported {len(written)} analytics files to {target_dir}")
        messagebox.showinfo("Export Complete", "Saved:\n" + "\n".join(str(p) for p in written))

    def refresh_async(self) -> None:
        if not self.dsn:
            self.status_var.set("Error: NEON_DATABASE_URL is not configured.")
            return
        self.refresh_btn.configure(state="disabled")
        self.status_var.set("Refreshing Neon PostgreSQL & GitHub metrics...")

        def _worker() -> None:
            try:
                fresh = collect_all_analytics(
                    self.dsn,
                    self.auth_token,
                    include_github=self.include_github,
                    limit=None,
                    crash_limit=None,
                )
                self.root.after(0, lambda: self._on_refresh_done(fresh, None))
            except Exception as exc:
                self.root.after(0, lambda: self._on_refresh_done(None, str(exc)))

        threading.Thread(target=_worker, daemon=True).start()

    def _on_refresh_done(self, fresh: Optional[Dict[str, Any]], err: Optional[str]) -> None:
        self.refresh_btn.configure(state="normal")
        if err:
            self.status_var.set(f"Refresh failed: {err}")
            return
        if fresh is not None:
            self.populate_data(fresh)
            from datetime import datetime
            self.status_var.set(f"Live analytics updated at {datetime.now().strftime('%H:%M:%S')}")


def launch_analytics_ui(
    dsn: Optional[str],
    auth_token: Optional[str] = None,
    *,
    include_github: bool = True,
    initial_data: Optional[Dict[str, Any]] = None,
) -> int:
    """Launch the interactive Tkinter analytics desktop window."""
    import tkinter as tk

    root = tk.Tk()
    AnalyticsDashboardApp(
        root,
        dsn,
        auth_token,
        include_github=include_github,
        initial_data=initial_data,
        auto_fetch=initial_data is None and bool(dsn),
    )
    root.mainloop()
    return 0


def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Maintainer analytics dashboard & full Neon Postgres device/crash inspector."
    )
    parser.add_argument("--dsn", help="Override NEON_DATABASE_URL (otherwise read from env / .env)")
    parser.add_argument("--key", help="Optional NEON_TELEMETRY_KEY override")
    parser.add_argument("--limit", type=int, default=50, help="Max device rows to show (default: 50; 0 for all)")
    parser.add_argument("--all", action="store_true", help="Show all device and crash rows without limit")
    parser.add_argument("--crash-limit", type=int, default=25, help="Max crash rows to show (default: 25; 0 for all)")
    parser.add_argument("--all-crashes", action="store_true", help="Show all crash rows without limit")
    parser.add_argument("--device", help="Filter devices & crashes by install_id UUID prefix")
    parser.add_argument("--device-type", help="Filter by device_type (e.g. Android, Desktop PC, Laptop)")
    parser.add_argument("--version", help="Filter by app_version (e.g. 5.2.1)")
    parser.add_argument("--friend", help="Filter by friend_tag")
    parser.add_argument("--search", help="Substring search across model, OS, locale, timezone, friend tag, or ID")
    parser.add_argument("--crashes", action="store_true", help="Show only crash summary and crash reports")
    parser.add_argument("--full-ids", action="store_true", help="Show full install_id UUIDs")
    parser.add_argument("--full-traces", action="store_true", help="Print full crash stack traces")
    parser.add_argument("--full-devices", action="store_true", help="Print all hardware, tool, settings, and extractor fields per device")
    parser.add_argument("--no-github", action="store_true", help="Skip querying GitHub Releases API")
    parser.add_argument("--json", action="store_true", help="Print raw collected analytics as JSON")
    parser.add_argument("--export-csv", metavar="DIR", help="Export CSVs and JSON snapshot into DIR")
    parser.add_argument("--ui", "--gui", action="store_true", dest="ui", help="Launch interactive Tkinter desktop analytics UI")
    return parser


def main(argv: Optional[List[str]] = None) -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")

    args = build_arg_parser().parse_args(argv)
    dsn, key = resolve_credentials(dsn_override=args.dsn, key_override=args.key)
    if not dsn:
        print(
            "Error: NEON_DATABASE_URL is not configured in environment or .env.\n"
            "Add NEON_DATABASE_URL=postgresql://... to .env or pass --dsn '...'.",
            file=sys.stderr,
        )
        return 1

    if args.ui:
        return launch_analytics_ui(dsn, key, include_github=not args.no_github)

    dev_limit = None if (args.all or args.limit <= 0) else args.limit
    crash_limit = None if (args.all or args.all_crashes or args.crash_limit <= 0) else args.crash_limit

    data = collect_all_analytics(
        dsn,
        key,
        include_github=not args.no_github,
        limit=dev_limit,
        crash_limit=crash_limit,
        device_prefix=args.device,
        device_type=args.device_type,
        version=args.version,
        friend=args.friend,
        search=args.search,
    )

    if args.export_csv:
        written = export_csv_bundle(data, Path(args.export_csv))
        if not args.json:
            print("Exported analytics files:")
            for path in written:
                print(f"  - {path}")

    if args.json:
        print(json.dumps(data, indent=2, default=str))
    else:
        print(
            render_report(
                data,
                full_ids=args.full_ids,
                full_traces=args.full_traces,
                full_devices=args.full_devices or bool(args.device),
                crashes_only=args.crashes,
            )
        )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
