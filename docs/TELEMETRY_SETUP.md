# Neon Serverless Postgres Telemetry & Analytics Setup

Universal Media Downloader includes an anonymous device telemetry system that enables the project maintainer to know:

1. **Total Unique Device Installations**
2. **Device Form Factor Breakdown**: Desktop PC vs. Laptop vs. Android
3. **Regional Demographics**: System locale/language (e.g. `en_US`, `ar_EG`) and system timezone
4. **Hardware Specs**: CPU cores, architecture (`x86_64`, `arm64`), total RAM, and primary screen resolution
5. **Operating System Distribution**: Windows (11/10), Android, macOS, Linux
6. **App Version Adoption**: Active versions across the user base
7. **Combined GitHub Download Stats**: Release asset download counts (.exe, .msi, .apk)

---

## 🔒 Privacy Guarantee

* **Zero Personally Identifiable Information (PII)**: No IP addresses, usernames, MAC addresses, or machine names are stored.
* **Zero User Activity Logging**: No downloaded URLs, media titles, search terms, or paths are ever logged or sent.
* **Anonymous Installation UUID**: Each installation generates a cryptographically random UUIDv4 (`install_id`) stored locally in `~/.universal_downloader/device_id.json`.
* **Full Opt-Out Support**: Users can opt out anytime via:

  ```bash
  python downloader.py --no-telemetry <URL>
  # or environment variable:
  export UD_NO_TELEMETRY=1
  # or in config.json:
  { "telemetry_enabled": false }
  ```

---

## ⚡ 1-Minute Neon Setup

### 1. Create a Free Neon Account

1. Visit [neon.tech](https://neon.tech) and create a free serverless PostgreSQL database.
2. Create a project named `universal-downloader`.

### 2. Automated Database Setup (Recommended)

Instead of running SQL manually in the browser, you can provision all tables, functions, and views automatically in one command using your Neon `postgresql://...` connection string:

```bash
python scripts/setup_neon_db.py --dsn "postgresql://<user>:<password>@<endpoint>.neon.tech/neondb?sslmode=require" --write-env
```

Or run `python scripts/setup_neon_db.py` with no flags and paste the connection string securely when prompted (even `psql 'postgresql://...'` strings copied from the Neon Connect dialog are accepted).

#### Manual Alternative (Neon SQL Editor)

1. In the Neon Console, open the **SQL Editor**.
2. Copy and paste the contents of [`scripts/neon_schema.sql`](../scripts/neon_schema.sql).
3. Click **Run** (do **not** click **Explain / Analyze**, because PostgreSQL `EXPLAIN` rejects `CREATE TABLE` DDL statements).

This creates:
* `device_installs`, `app_version_policy`, and `app_crash_reports` tables
* `record_device_heartbeat(...)`, `get_version_policy()`, `record_crash_report(...)`, and `delete_device_telemetry(...)` stored functions
* `v_device_stats`, `v_device_breakdown`, `v_friend_installs`, `v_geo_demographics`, `v_hardware_specs`, and `v_version_breakdown` views.

### 3. Configure Client / Ingest Access

You can either pass your Neon connection string (`NEON_DATABASE_URL=postgresql://...`, automatically translated to Neon's `https://<endpoint>/sql` API using the `Neon-Connection-String` header) or point `NEON_DATABASE_URL` to a HTTPS proxy (`Authorization: Bearer <token>`):

Set the following environment variables (or save in your untracked `.env` file via `--write-env`):

```env
# Direct Neon connection string OR custom HTTPS /sql proxy endpoint
NEON_DATABASE_URL=postgresql://neondb_owner:password@ep-rapid-sound-123456.us-east-2.aws.neon.tech/neondb?sslmode=require
```

---

## 📊 Viewing Analytics

Maintainers can view the consolidated analytics dashboard directly from the CLI:

```bash
# View combined GitHub releases download count + active device installs
python downloader.py --analytics

# View release assets download stats only from GitHub
python downloader.py --release-stats
```

Example CLI Output:

```text
================================================================================
Universal Media Downloader — Global Telemetry & Distribution Dashboard
================================================================================

📦 GITHUB RELEASE DOWNLOADS (Antony-Gh/Universal-Donwloader)
--------------------------------------------------------------------------------
Total Downloads:        14,820
  • Windows Executable (.exe / .msi):  8,450 (57.0%)
  • Android APK (.apk):                4,920 (33.2%)
  • Source & Linux Archives:           1,450 ( 9.8%)

💻 ACTIVE DEVICE INSTALLATIONS (Neon Serverless Postgres)
--------------------------------------------------------------------------------
Total Unique Installations: 3,420
Active (Past 30 Days):      2,810 (82.2%)
Active (Past 7 Days):       1,940 (56.7%)

Form Factor Breakdown:
  • Desktop PC:             1,710 (50.0%)
  • Laptop:                 1,026 (30.0%)
  • Android:                  684 (20.0%)

Top Operating Systems:
  1. Windows 11             1,620 (47.4%)
  2. Android 15               580 (17.0%)
  3. Windows 10               510 (14.9%)
  4. Ubuntu 24.04             420 (12.3%)
  5. macOS Sonoma             290 ( 8.5%)
================================================================================
```

For full maintainer inspection (all registered devices, GPU/CPU/storage/power specs, coarse GeoIP countries, extractor reliability, feature adoption, retention cohorts, crash rates per 1,000 runs, and `/version-policy` traffic), run:

```bash
python scripts/view_analytics.py --all --full-ids
```
