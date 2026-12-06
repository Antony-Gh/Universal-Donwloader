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
