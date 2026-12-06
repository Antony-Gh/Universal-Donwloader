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
    crash_limit: int = 25,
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
    limit_sql = f" LIMIT {max(1, int(limit))}" if limit is not None else ""
    devices = execute_neon_sql(
        endpoint_url,
        (
            "SELECT install_id::TEXT AS install_id, device_type, os_name, device_model, "
            "app_version, client_surface, country_code, country_region, locale, timezone, "
            "cpu_cores, cpu_arch, cpu_brand, gpu_model, total_ram_gb, "
            "screen_res, connection_type, power_source, disk_free_bucket, "
            "app_language, theme_preset, yt_dlp_version, ffmpeg_version, "
            "downloads_ok, downloads_failed, feature_flags, settings_flags, "
            "friend_tag, heartbeat_count, "
            "first_seen_at::TEXT AS first_seen_at, last_seen_at::TEXT AS last_seen_at "
            f"FROM device_installs {where_sql} "
            f"ORDER BY last_seen_at DESC{limit_sql};"
        ),
        auth_token,
    )

    crash_where = ""
    if device_prefix:
        clean = _sql_escape(device_prefix.strip().lower())
        crash_where = f"WHERE LOWER(COALESCE(install_id::TEXT, '')) LIKE '{clean}%' "
    elif version:
        clean = _sql_escape(version.strip().lstrip("vV"))
        crash_where = f"WHERE app_version = '{clean}' "

    crashes = execute_neon_sql(
        endpoint_url,
        (
            "SELECT id::TEXT AS crash_id, install_id::TEXT AS install_id, app_version, "
            "client_platform, os_name, error_type, error_message, stack_trace, "
            "occurred_at::TEXT AS occurred_at "
            f"FROM app_crash_reports {crash_where}"
            f"ORDER BY occurred_at DESC LIMIT {max(1, int(crash_limit))};"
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
            "ORDER BY occurrences DESC, last_seen DESC LIMIT 20;"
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
        "geo_demographics": execute_neon_sql(endpoint_url, "SELECT * FROM v_geo_demographics LIMIT 25;", auth_token),
        "geo_countries": execute_neon_sql(endpoint_url, "SELECT * FROM v_geo_country_stats LIMIT 25;", auth_token),
        "hardware_specs": execute_neon_sql(endpoint_url, "SELECT * FROM v_hardware_specs LIMIT 25;", auth_token),
        "retention_cohorts": execute_neon_sql(endpoint_url, "SELECT * FROM v_retention_cohorts LIMIT 12;", auth_token),
        "crash_rates": execute_neon_sql(endpoint_url, "SELECT * FROM v_crash_rate_by_version LIMIT 15;", auth_token),
        "extractor_health": execute_neon_sql(endpoint_url, "SELECT * FROM v_extractor_health LIMIT 20;", auth_token),
        "feature_adoption": execute_neon_sql(endpoint_url, "SELECT * FROM v_feature_adoption LIMIT 20;", auth_token),
        "policy_traffic": execute_neon_sql(endpoint_url, "SELECT * FROM v_policy_traffic LIMIT 30;", auth_token),
        "friends": execute_neon_sql(endpoint_url, "SELECT * FROM v_friend_installs;", auth_token),
        "devices": devices,
        "crash_summary": crash_summary,
        "crashes": crashes,
    }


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
        ttk.Button(btn_box, text="Export CSV / JSON", style="Secondary.TButton", command=self.export_dialog).pack(side="left")

        # Main notebook tabs
        self.notebook = ttk.Notebook(self.root, style="Dark.TNotebook")
        self.notebook.pack(fill="both", expand=True, padx=14, pady=(4, 12))

        self._build_overview_tab()
        self._build_devices_tab()
        self._build_geo_hardware_tab()
        self._build_extractors_features_tab()
        self._build_cohorts_policy_tab()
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
        self.policy_title_var = tk.StringVar(value="Remote Version Policy: Loading...")
        self.policy_detail_var = tk.StringVar(value="-")
        ttk.Label(policy_card, textvariable=self.policy_title_var, style="CardTitle.TLabel").pack(anchor="w")
        ttk.Label(policy_card, textvariable=self.policy_detail_var, style="CardSub.TLabel").pack(anchor="w", pady=(4, 0))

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
            width=32,
        )
        search_entry.pack(side="left", ipady=4, padx=(0, 12))
        search_entry.bind("<KeyRelease>", lambda _e: self._apply_device_filters())

        ttk.Label(filter_bar, text="Surface Filter:", style="Dark.TLabel").pack(side="left", padx=(0, 6))
        self.surface_filter_var = tk.StringVar(value="All")
        self.surface_combo = ttk.Combobox(
            filter_bar,
            textvariable=self.surface_filter_var,
            values=["All", "Real Users Only", "GitHub Actions", "CLI", "Desktop MSI", "Desktop Portable", "Android APK"],
            state="readonly",
            width=18,
        )
        self.surface_combo.pack(side="left", padx=(0, 12))
        self.surface_combo.bind("<<ComboboxSelected>>", lambda _e: self._apply_device_filters())

        self.device_count_var = tk.StringVar(value="0 devices")
        ttk.Label(filter_bar, textvariable=self.device_count_var, style="SubHeader.TLabel").pack(side="left", padx=(4, 0))

        ttk.Button(filter_bar, text="Delete Selected Device", style="Danger.TButton", command=self._delete_selected_device).pack(side="right")
        ttk.Button(filter_bar, text="Copy Install UUID", style="Secondary.TButton", command=self._copy_selected_uuid).pack(side="right", padx=(0, 8))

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
            height=15,
        )
        dev_box.pack(fill="both", expand=True)
        self.tree_devices.bind("<<TreeviewSelect>>", self._on_device_selected)

        ttk.Label(tab, text="Selected Device Full Record (JSON)", style="Section.TLabel").pack(anchor="w", pady=(8, 4))
        self.device_detail_text = tk.Text(
            tab,
            height=8,
            bg=self.BG_CARD,
            fg=self.FG_PRIMARY,
            insertbackground=self.FG_PRIMARY,
            relief="flat",
            font=("Consolas", 9),
            wrap="word",
        )
        self.device_detail_text.pack(fill="x")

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

    def _build_crashes_tab(self) -> None:
        tk, ttk = self.tk, self.ttk
        tab = ttk.Frame(self.notebook, style="Dark.TFrame", padding=12)
        self.notebook.add(tab, text="Crashes")

        ttk.Label(tab, text="Top Error Groups", style="Section.TLabel").pack(anchor="w", pady=(0, 4))
        sum_box, self.tree_crash_groups = _build_treeview(
            tab,
            [("platform", "Platform", 100), ("version", "Version", 90), ("error_type", "Error Type", 220), ("count", "Occurrences", 100), ("last_seen", "Last Seen", 160)],
            height=5,
        )
        sum_box.pack(fill="x", pady=(0, 10))

        ttk.Label(tab, text="Recent Crash Reports (Click row to inspect stack trace)", style="Section.TLabel").pack(anchor="w", pady=(0, 4))
        crash_box, self.tree_crashes = _build_treeview(
            tab,
            [("occurred_at", "Occurred At", 150), ("install_id", "Device ID", 110), ("platform", "Platform", 95), ("version", "Ver", 70), ("os", "OS", 150), ("error_type", "Error Type", 170), ("message", "Message", 360)],
            height=8,
        )
        crash_box.pack(fill="both", expand=True)
        self.tree_crashes.bind("<<TreeviewSelect>>", self._on_crash_selected)

        ttk.Label(tab, text="Stack Trace Inspector", style="Section.TLabel").pack(anchor="w", pady=(8, 4))
        self.crash_trace_text = tk.Text(
            tab,
            height=9,
            bg=self.BG_CARD,
            fg=self.FG_PRIMARY,
            insertbackground=self.FG_PRIMARY,
            relief="flat",
            font=("Consolas", 9),
            wrap="none",
        )
        self.crash_trace_text.pack(fill="x")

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

        self._apply_device_filters()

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

        self._crashes_by_iid.clear()
        for child in self.tree_crashes.get_children():
            self.tree_crashes.delete(child)
        for idx, c in enumerate(data.get("crashes") or []):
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
                tags=("even" if idx % 2 == 0 else "odd",),
            )
            self._crashes_by_iid[iid] = c
        self.tree_crashes.event_generate("<Configure>")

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
            elif surf_filter not in ("All", "Real Users Only") and surf_filter.lower() not in surface.lower():
                continue

            if query:
                haystack = " ".join(
                    str(d.get(k) or "")
                    for k in ("install_id", "device_model", "gpu_model", "cpu_brand", "os_name", "country_code", "locale", "timezone", "friend_tag", "client_surface", "app_version")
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

    def _on_device_selected(self, _event: Any = None) -> None:
        sel = self.tree_devices.selection()
        if not sel:
            return
        dev = self._devices_by_id.get(sel[0])
        if not dev:
            return
        self.device_detail_text.delete("1.0", "end")
        self.device_detail_text.insert("1.0", json.dumps(dev, indent=2, default=str))

    def _on_crash_selected(self, _event: Any = None) -> None:
        sel = self.tree_crashes.selection()
        if not sel:
            return
        crash = self._crashes_by_iid.get(sel[0])
        if not crash:
            return
        self.crash_trace_text.delete("1.0", "end")
        header = (
            f"Crash ID: {crash.get('crash_id')} | Device: {crash.get('install_id')} | "
            f"Platform: {crash.get('client_platform')} v{crash.get('app_version')} ({crash.get('os_name')})\n"
            f"Error: {crash.get('error_type')}: {crash.get('error_message')}\n"
            + ("-" * 80)
            + "\n"
        )
        self.crash_trace_text.insert("1.0", header + str(crash.get("stack_trace") or "(No stack trace recorded)"))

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
                    crash_limit=100,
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
    parser.add_argument("--limit", type=int, default=50, help="Max device rows to show (default: 50)")
    parser.add_argument("--all", action="store_true", help="Show all device rows without limit")
    parser.add_argument("--crash-limit", type=int, default=25, help="Max crash rows to show (default: 25)")
    parser.add_argument("--device", help="Filter devices & crashes by install_id UUID prefix")
    parser.add_argument("--device-type", help="Filter by device_type (e.g. Android, Desktop PC, Laptop)")
    parser.add_argument("--version", help="Filter by app_version (e.g. 5.2.1)")
    parser.add_argument("--friend", help="Filter by friend_tag")
    parser.add_argument("--search", help="Substring search across model, OS, locale, timezone, friend tag, or ID")
    parser.add_argument("--crashes", action="store_true", help="Show only crash summary and crash reports")
    parser.add_argument("--full-ids", action="store_true", help="Show full install_id UUIDs")
    parser.add_argument("--full-traces", action="store_true", help="Print full crash stack traces")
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

    data = collect_all_analytics(
        dsn,
        key,
        include_github=not args.no_github,
        limit=None if args.all else args.limit,
        crash_limit=args.crash_limit,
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
                crashes_only=args.crashes,
            )
        )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
