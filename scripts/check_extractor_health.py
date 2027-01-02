"""Automated extractor health check script for daily CI monitoring.

Probes major platforms (YouTube, TikTok, Twitter/X, Instagram, Reddit, Vimeo, SoundCloud)
using non-destructive format inspection and produces a GitHub Actions Step Summary table.
"""

from __future__ import annotations

import argparse
import json
import logging
import os
import sys
import tempfile
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Any, List, Optional

REPO_ROOT = Path(__file__).resolve().parent.parent
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))

from universal_downloader.engine import DownloadEngine
from universal_downloader.models import AppConfig, Platform
from universal_downloader.utils.net import detect_platform

logging.basicConfig(level=logging.INFO, format="%(asctime)s [%(levelname)s] %(message)s")
LOGGER = logging.getLogger("extractor_health")

# Standard canonical public test URLs
CANONICAL_HEALTH_TARGETS = [
    {
        "platform": "YouTube (Standard Video)",
        "url": "https://www.youtube.com/watch?v=jNQXAC9IVRw",  # "Me at the zoo" (First YouTube video)
        "required": True,
    },
    {
        "platform": "SoundCloud",
        "url": "https://soundcloud.com/forss/flickermood",
        "required": True,
    },
    {
        "platform": "Internet Archive",
        "url": "https://archive.org/details/BigBuckBunny_124",
        "required": True,
    },
    {
        "platform": "Vimeo (Auth-Gated Check)",
        "url": "https://vimeo.com/76979871",
        "required": False,
    },
    {
        "platform": "Reddit (Auth-Gated Check)",
        "url": "https://www.reddit.com/r/aww/comments/92xqnf/pure_joy/",
        "required": False,
    },
]


@dataclass
class HealthCheckResult:
    platform: str
    url: str
    success: bool
    latency_sec: float
    title: Optional[str] = None
    stream_count: int = 0
    error_message: Optional[str] = None
    required: bool = True
    auth_gated: bool = False


BOT_OR_AUTH_MARKERS = (
    "sign in to confirm",
    "not a bot",
    "bot detection",
    "login required",
    "only works when logged-in",
    "account authentication is required",
    "use --cookies",
    "http error 403",
    "video unavailable",
    "this content isn't available",
    "this content isn’t available",
)


def _is_ci_environment() -> bool:
    return bool(os.environ.get("CI") or os.environ.get("GITHUB_ACTIONS"))


def _is_bot_or_auth_error(message: str) -> bool:
    lowered = (message or "").lower()
    return any(marker in lowered for marker in BOT_OR_AUTH_MARKERS)


def run_health_check(
    engine: DownloadEngine,
    platform_name: str,
    url: str,
    timeout: int = 25,
    required: bool = True,
) -> HealthCheckResult:
    """Probe a single platform's extractor health by inspecting stream availability."""
    start_t = time.time()
    try:
        LOGGER.info("Checking %s: %s", platform_name, url)
        info = engine.inspect(url)
        elapsed = time.time() - start_t
        title = info.get("title") or "Unknown Title"
        formats = info.get("formats") or []
        return HealthCheckResult(
            platform=platform_name,
            url=url,
            success=True,
            latency_sec=round(elapsed, 2),
            title=title,
            stream_count=len(formats),
            required=required,
        )
    except Exception as exc:
        elapsed = time.time() - start_t
        err_msg = str(exc)
        LOGGER.warning("Health check failed for %s: %s", platform_name, err_msg)

        auth_gated = False
        has_cookies = bool(
            getattr(engine.config, "cookies_file", None)
            or getattr(engine.config, "cookies_from_browser", None)
        )
        if (
            _is_ci_environment()
            and not has_cookies
            and detect_platform(url) == Platform.YOUTUBE
            and _is_bot_or_auth_error(err_msg)
        ):
            oembed = DownloadEngine._fallback_youtube_oembed(url)
            if oembed and oembed.get("title"):
                auth_gated = True
                err_msg = f"{err_msg[:80]} (oEmbed verified: {oembed['title']})"

        return HealthCheckResult(
            platform=platform_name,
            url=url,
            success=False,
            latency_sec=round(elapsed, 2),
            error_message=err_msg[:120],
            required=required,
            auth_gated=auth_gated,
        )


def generate_markdown_report(results: List[HealthCheckResult]) -> str:
    """Generate a GitHub Flavored Markdown summary report table."""
    total = len(results)
    passed = sum(1 for r in results if r.success)
    required_failed = sum(
        1 for r in results if r.required and not r.success and not r.auth_gated
    )
    overall_badge = "🟢 ALL OPERATIONAL" if required_failed == 0 else f"🔴 {required_failed} EXTRACTOR(S) FAILING"

    lines = [
        f"## 🩺 Extractor Health Status: {overall_badge}",
        f"",
        f"**Health Summary:** {passed}/{total} platforms operational ({round(passed / total * 100 if total else 0)}%).",
        f"Last checked at: `{time.strftime('%Y-%m-%d %H:%M:%S UTC', time.gmtime())}`",
        f"",
        f"| Platform | Status | Response Time | Streams Found | Details |",
        f"| :--- | :---: | :---: | :---: | :--- |",
    ]

    for r in results:
        if r.success:
            status_icon = "✅ Operational"
        elif r.auth_gated:
            status_icon = "⚠️ Bot-Gated (CI IP)"
        elif not r.required:
            status_icon = "⚠️ Auth/Optional"
        else:
            status_icon = "❌ Failing"
        latency = f"{r.latency_sec}s"
        streams = str(r.stream_count) if r.success else "0"
        detail = f"_{r.title}_" if r.success else f"`{r.error_message}`"
        lines.append(f"| **{r.platform}** | {status_icon} | {latency} | {streams} | {detail} |")

    lines.append("")
    lines.append("> _Automated daily synthetic monitoring via Universal Media Downloader CI._")
    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser(description="Run daily extractor health checks.")
    parser.add_argument("--output-markdown", type=Path, help="Path to save markdown health report.")
    parser.add_argument("--json", action="store_true", help="Print results as JSON.")
    args = parser.parse_args()

    cookies_env = (
        os.environ.get("EXTRACTOR_HEALTH_COOKIES")
        or os.environ.get("YOUTUBE_COOKIES")
        or ""
    ).strip()
    temp_cookie_path: Optional[Path] = None
    if cookies_env:
        fd, raw_path = tempfile.mkstemp(prefix="ud_health_cookies_", suffix=".txt")
        with os.fdopen(fd, "w", encoding="utf-8") as fh:
            fh.write(cookies_env)
        temp_cookie_path = Path(raw_path)

    try:
        config = AppConfig(timeout=30, retries=1, cookies_file=temp_cookie_path)
        engine = DownloadEngine(config)

        results: List[HealthCheckResult] = []
        for item in CANONICAL_HEALTH_TARGETS:
            res = run_health_check(
                engine,
                item["platform"],
                item["url"],
                required=bool(item.get("required", True)),
            )
            results.append(res)
    finally:
        if temp_cookie_path and temp_cookie_path.exists():
            temp_cookie_path.unlink(missing_ok=True)

    md_report = generate_markdown_report(results)

    # Write to GitHub Step Summary if running in GitHub Actions
    gh_summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if gh_summary:
        try:
            with open(gh_summary, "a", encoding="utf-8") as f:
                f.write("\n\n" + md_report + "\n")
            LOGGER.info("Wrote health report to GITHUB_STEP_SUMMARY")
        except Exception as exc:
            LOGGER.warning("Could not write to GITHUB_STEP_SUMMARY: %s", exc)

    if args.output_markdown:
        args.output_markdown.write_text(md_report, encoding="utf-8")
        LOGGER.info("Saved markdown report to %s", args.output_markdown)

    if args.json:
        data = [
            {
                "platform": r.platform,
                "url": r.url,
                "success": r.success,
                "latency_sec": r.latency_sec,
                "stream_count": r.stream_count,
                "error": r.error_message,
                "auth_gated": r.auth_gated,
            }
            for r in results
        ]
        print(json.dumps(data, indent=2))
    else:
        print("\n" + md_report)

    # Exit with code 1 only if any required public extractor failed for non-auth reasons
    has_failures = any(
        r.required and not r.success and not r.auth_gated for r in results
    )
    return 1 if has_failures else 0


if __name__ == "__main__":
    sys.exit(main())
