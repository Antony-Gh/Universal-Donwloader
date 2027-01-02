-- ==============================================================================
-- Universal Media Downloader - Neon Serverless Postgres Telemetry Schema
-- ==============================================================================
-- This schema tracks anonymous device installations and breakdown across
-- Desktop PCs, Laptops, Android devices, hardware specs, regional demographics,
-- optional identified friends / beta-testers, anonymous aggregate extractor/
-- feature metrics, and aggregated daily version-policy traffic.
--
-- Privacy Guarantee:
-- No personal information, IP addresses, downloaded URLs, filenames, or user
-- credentials are ever collected or stored. Only anonymous random install UUIDs,
-- hardware capabilities, coarse GeoIP country codes (resolved transiently in
-- memory), aggregate counters, and voluntary friend/referral tags are recorded.
-- ==============================================================================

-- 1. Device installations table
CREATE TABLE IF NOT EXISTS device_installs (
    install_id UUID PRIMARY KEY,
    device_type VARCHAR(32) NOT NULL DEFAULT 'Unknown', -- 'Desktop PC', 'Laptop', 'Android', 'macOS', 'Linux Desktop', etc.
    os_name VARCHAR(64) NOT NULL DEFAULT 'Unknown',     -- e.g. 'Windows 11 24H2', 'Android 15 (API 35)', 'Ubuntu 24.04'
    device_model VARCHAR(128) DEFAULT NULL,             -- e.g. 'Lenovo Legion', 'Samsung SM-S928B'
    app_version VARCHAR(32) NOT NULL DEFAULT '0.0.0',   -- e.g. '5.2.1'
    locale VARCHAR(32) DEFAULT NULL,                    -- e.g. 'en_US', 'ar_EG', 'fr_FR'
    timezone VARCHAR(64) DEFAULT NULL,                  -- e.g. 'America/New_York', 'Africa/Cairo', 'UTC+02:00'
    cpu_cores INT DEFAULT NULL,                         -- e.g. 4, 8, 16
    cpu_arch VARCHAR(32) DEFAULT NULL,                  -- e.g. 'x86_64', 'arm64-v8a', 'arm64'
    total_ram_gb NUMERIC(5, 1) DEFAULT NULL,            -- e.g. 8.0, 16.0, 32.0
    screen_res VARCHAR(32) DEFAULT NULL,                -- e.g. '1920x1080', '2560x1440', '1080x2340'
    connection_type VARCHAR(32) DEFAULT NULL,           -- e.g. 'Wi-Fi', 'Ethernet', 'Cellular'
    friend_tag VARCHAR(64) DEFAULT NULL,                -- e.g. 'ahmed', 'sara', 'beta-tester-1'
    gpu_model VARCHAR(128) DEFAULT NULL,                -- e.g. 'NVIDIA GeForce RTX 4060', 'Snapdragon 8 Gen 3'
    cpu_brand VARCHAR(128) DEFAULT NULL,                -- e.g. 'Intel Core i7-13700H', 'qcom sm8650'
    client_surface VARCHAR(32) DEFAULT NULL,            -- e.g. 'CLI', 'Desktop MSI', 'Desktop Portable', 'Android APK'
    app_language VARCHAR(16) DEFAULT NULL,              -- e.g. 'en', 'ar'
    theme_preset VARCHAR(32) DEFAULT NULL,              -- e.g. 'default', 'nord', 'amoled'
    power_source VARCHAR(16) DEFAULT NULL,              -- e.g. 'AC', 'Battery', 'Unknown'
    disk_free_bucket VARCHAR(16) DEFAULT NULL,          -- e.g. '<5GB', '5-20GB', '20-100GB', '100GB+'
    yt_dlp_version VARCHAR(32) DEFAULT NULL,            -- e.g. '2026.05.01'
    ffmpeg_version VARCHAR(32) DEFAULT NULL,            -- e.g. '7.1'
    settings_flags JSONB NOT NULL DEFAULT '{}'::JSONB,  -- e.g. {"gpu": true, "sponsorblock": false}
    downloads_ok INT NOT NULL DEFAULT 0,
    downloads_failed INT NOT NULL DEFAULT 0,
    extractor_stats JSONB NOT NULL DEFAULT '{}'::JSONB, -- e.g. {"youtube": {"ok": 12, "fail": 1}}
    feature_flags TEXT[] NOT NULL DEFAULT ARRAY[]::TEXT[],
    country_code VARCHAR(8) DEFAULT NULL,               -- e.g. 'EG', 'US', 'DE' (coarse VPS GeoIP, zero IPs stored)
    country_region VARCHAR(64) DEFAULT NULL,            -- optional coarse region / city from GeoIP
    first_seen_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    last_seen_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    heartbeat_count INT NOT NULL DEFAULT 1
);

-- Backward compatibility migrations for existing tables
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS locale VARCHAR(32) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS timezone VARCHAR(64) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS cpu_cores INT DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS cpu_arch VARCHAR(32) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS total_ram_gb NUMERIC(5, 1) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS screen_res VARCHAR(32) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS connection_type VARCHAR(32) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS friend_tag VARCHAR(64) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS gpu_model VARCHAR(128) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS cpu_brand VARCHAR(128) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS client_surface VARCHAR(32) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS app_language VARCHAR(16) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS theme_preset VARCHAR(32) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS power_source VARCHAR(16) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS disk_free_bucket VARCHAR(16) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS yt_dlp_version VARCHAR(32) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS ffmpeg_version VARCHAR(32) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS settings_flags JSONB NOT NULL DEFAULT '{}'::JSONB;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS downloads_ok INT NOT NULL DEFAULT 0;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS downloads_failed INT NOT NULL DEFAULT 0;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS extractor_stats JSONB NOT NULL DEFAULT '{}'::JSONB;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS feature_flags TEXT[] NOT NULL DEFAULT ARRAY[]::TEXT[];
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS country_code VARCHAR(8) DEFAULT NULL;
ALTER TABLE device_installs ADD COLUMN IF NOT EXISTS country_region VARCHAR(64) DEFAULT NULL;

-- Indexes for fast analytics queries
CREATE INDEX IF NOT EXISTS idx_device_installs_device_type ON device_installs (device_type);
CREATE INDEX IF NOT EXISTS idx_device_installs_last_seen ON device_installs (last_seen_at);
CREATE INDEX IF NOT EXISTS idx_device_installs_app_version ON device_installs (app_version);
CREATE INDEX IF NOT EXISTS idx_device_installs_os_name ON device_installs (os_name);
CREATE INDEX IF NOT EXISTS idx_device_installs_locale ON device_installs (locale);
CREATE INDEX IF NOT EXISTS idx_device_installs_friend_tag ON device_installs (friend_tag);
CREATE INDEX IF NOT EXISTS idx_device_installs_country_code ON device_installs (country_code);
CREATE INDEX IF NOT EXISTS idx_device_installs_client_surface ON device_installs (client_surface);

-- Remove previous 13-arg overload before redefining with trailing DEFAULT NULL args
-- so both legacy (13-arg) and current (27-arg) clients resolve unambiguously.
DROP FUNCTION IF EXISTS record_device_heartbeat(
    UUID, VARCHAR, VARCHAR, VARCHAR, VARCHAR,
    VARCHAR, VARCHAR, INT, VARCHAR, NUMERIC,
    VARCHAR, VARCHAR, VARCHAR
);

-- 2. Atomic Upsert Heartbeat Function (Supports legacy 13-arg + rich A/B/C telemetry)
CREATE OR REPLACE FUNCTION record_device_heartbeat(
    p_install_id UUID,
    p_device_type VARCHAR,
    p_os_name VARCHAR,
    p_device_model VARCHAR,
    p_app_version VARCHAR,
    p_locale VARCHAR DEFAULT NULL,
    p_timezone VARCHAR DEFAULT NULL,
    p_cpu_cores INT DEFAULT NULL,
    p_cpu_arch VARCHAR DEFAULT NULL,
    p_total_ram_gb NUMERIC DEFAULT NULL,
    p_screen_res VARCHAR DEFAULT NULL,
    p_connection_type VARCHAR DEFAULT NULL,
    p_friend_tag VARCHAR DEFAULT NULL,
    p_gpu_model VARCHAR DEFAULT NULL,
    p_cpu_brand VARCHAR DEFAULT NULL,
    p_client_surface VARCHAR DEFAULT NULL,
    p_app_language VARCHAR DEFAULT NULL,
    p_theme_preset VARCHAR DEFAULT NULL,
    p_power_source VARCHAR DEFAULT NULL,
    p_disk_free_bucket VARCHAR DEFAULT NULL,
    p_yt_dlp_version VARCHAR DEFAULT NULL,
    p_ffmpeg_version VARCHAR DEFAULT NULL,
    p_settings_flags TEXT DEFAULT NULL,
    p_downloads_ok INT DEFAULT NULL,
    p_downloads_failed INT DEFAULT NULL,
    p_extractor_stats TEXT DEFAULT NULL,
    p_feature_flags TEXT DEFAULT NULL
)
RETURNS JSONB
LANGUAGE plpgsql
SECURITY DEFINER
AS $$
DECLARE
    v_is_new BOOLEAN := FALSE;
    v_settings JSONB := '{}'::JSONB;
    v_extractor JSONB := '{}'::JSONB;
    v_features TEXT[] := ARRAY[]::TEXT[];
    v_ext_key TEXT;
    v_ext_val JSONB;
    v_existing_ext JSONB := '{}'::JSONB;
    v_merged_ext JSONB := '{}'::JSONB;
    v_cur_ok INT;
    v_cur_fail INT;
BEGIN
    IF p_settings_flags IS NOT NULL AND TRIM(p_settings_flags) <> '' THEN
        BEGIN
            v_settings := p_settings_flags::JSONB;
        EXCEPTION WHEN OTHERS THEN
            v_settings := '{}'::JSONB;
        END;
    END IF;

    IF p_extractor_stats IS NOT NULL AND TRIM(p_extractor_stats) <> '' THEN
        BEGIN
            v_extractor := p_extractor_stats::JSONB;
        EXCEPTION WHEN OTHERS THEN
            v_extractor := '{}'::JSONB;
        END;
    END IF;

    IF p_feature_flags IS NOT NULL AND TRIM(p_feature_flags) <> '' THEN
        SELECT COALESCE(ARRAY(
            SELECT DISTINCT LOWER(TRIM(item))
            FROM unnest(string_to_array(p_feature_flags, ',')) AS item
            WHERE TRIM(item) <> ''
        ), ARRAY[]::TEXT[])
        INTO v_features;
    END IF;

    SELECT COALESCE(extractor_stats, '{}'::JSONB)
    INTO v_existing_ext
    FROM device_installs
    WHERE install_id = p_install_id;

    v_merged_ext := COALESCE(v_existing_ext, '{}'::JSONB);
    IF jsonb_typeof(v_extractor) = 'object' THEN
        FOR v_ext_key, v_ext_val IN SELECT key, value FROM jsonb_each(v_extractor)
        LOOP
            IF jsonb_typeof(v_ext_val) = 'object' THEN
                v_cur_ok := GREATEST(
                    COALESCE((v_merged_ext -> v_ext_key ->> 'ok')::INT, 0),
                    COALESCE((v_ext_val ->> 'ok')::INT, 0)
                );
                v_cur_fail := GREATEST(
                    COALESCE((v_merged_ext -> v_ext_key ->> 'fail')::INT, 0),
                    COALESCE((v_ext_val ->> 'fail')::INT, 0)
                );
                v_merged_ext := jsonb_set(
                    v_merged_ext,
                    ARRAY[LOWER(TRIM(v_ext_key))],
                    jsonb_build_object('ok', v_cur_ok, 'fail', v_cur_fail),
                    TRUE
                );
            END IF;
        END LOOP;
    END IF;

    INSERT INTO device_installs (
        install_id,
        device_type,
        os_name,
        device_model,
        app_version,
        locale,
        timezone,
        cpu_cores,
        cpu_arch,
        total_ram_gb,
        screen_res,
        connection_type,
        friend_tag,
        gpu_model,
        cpu_brand,
        client_surface,
        app_language,
        theme_preset,
        power_source,
        disk_free_bucket,
        yt_dlp_version,
        ffmpeg_version,
        settings_flags,
        downloads_ok,
        downloads_failed,
        extractor_stats,
        feature_flags,
        first_seen_at,
        last_seen_at,
        heartbeat_count
    ) VALUES (
        p_install_id,
        COALESCE(NULLIF(p_device_type, ''), 'Unknown'),
        COALESCE(NULLIF(p_os_name, ''), 'Unknown'),
        NULLIF(p_device_model, ''),
        COALESCE(NULLIF(p_app_version, ''), '0.0.0'),
        NULLIF(p_locale, ''),
        NULLIF(p_timezone, ''),
        NULLIF(p_cpu_cores, 0),
        NULLIF(p_cpu_arch, ''),
        NULLIF(p_total_ram_gb, 0),
        NULLIF(p_screen_res, ''),
        NULLIF(p_connection_type, ''),
        NULLIF(LOWER(TRIM(p_friend_tag)), ''),
        NULLIF(p_gpu_model, ''),
        NULLIF(p_cpu_brand, ''),
        NULLIF(p_client_surface, ''),
        NULLIF(LOWER(TRIM(p_app_language)), ''),
        NULLIF(LOWER(TRIM(p_theme_preset)), ''),
        NULLIF(p_power_source, ''),
        NULLIF(p_disk_free_bucket, ''),
        NULLIF(p_yt_dlp_version, ''),
        NULLIF(p_ffmpeg_version, ''),
        v_settings,
        GREATEST(COALESCE(p_downloads_ok, 0), 0),
        GREATEST(COALESCE(p_downloads_failed, 0), 0),
        v_merged_ext,
        v_features,
        NOW(),
        NOW(),
        1
    )
    ON CONFLICT (install_id) DO UPDATE SET
        last_seen_at = NOW(),
        heartbeat_count = device_installs.heartbeat_count + 1,
        app_version = EXCLUDED.app_version,
        os_name = EXCLUDED.os_name,
        device_type = CASE
            WHEN EXCLUDED.device_type <> 'Unknown' THEN EXCLUDED.device_type
            ELSE device_installs.device_type
        END,
        device_model = COALESCE(EXCLUDED.device_model, device_installs.device_model),
        locale = COALESCE(EXCLUDED.locale, device_installs.locale),
        timezone = COALESCE(EXCLUDED.timezone, device_installs.timezone),
        cpu_cores = COALESCE(EXCLUDED.cpu_cores, device_installs.cpu_cores),
        cpu_arch = COALESCE(EXCLUDED.cpu_arch, device_installs.cpu_arch),
        total_ram_gb = COALESCE(EXCLUDED.total_ram_gb, device_installs.total_ram_gb),
        screen_res = COALESCE(EXCLUDED.screen_res, device_installs.screen_res),
        connection_type = COALESCE(EXCLUDED.connection_type, device_installs.connection_type),
        friend_tag = COALESCE(NULLIF(EXCLUDED.friend_tag, ''), device_installs.friend_tag),
        gpu_model = COALESCE(EXCLUDED.gpu_model, device_installs.gpu_model),
        cpu_brand = COALESCE(EXCLUDED.cpu_brand, device_installs.cpu_brand),
        client_surface = COALESCE(EXCLUDED.client_surface, device_installs.client_surface),
        app_language = COALESCE(EXCLUDED.app_language, device_installs.app_language),
        theme_preset = COALESCE(EXCLUDED.theme_preset, device_installs.theme_preset),
        power_source = COALESCE(EXCLUDED.power_source, device_installs.power_source),
        disk_free_bucket = COALESCE(EXCLUDED.disk_free_bucket, device_installs.disk_free_bucket),
        yt_dlp_version = COALESCE(EXCLUDED.yt_dlp_version, device_installs.yt_dlp_version),
        ffmpeg_version = COALESCE(EXCLUDED.ffmpeg_version, device_installs.ffmpeg_version),
        settings_flags = COALESCE(device_installs.settings_flags, '{}'::JSONB) || COALESCE(EXCLUDED.settings_flags, '{}'::JSONB),
        downloads_ok = GREATEST(device_installs.downloads_ok, EXCLUDED.downloads_ok),
        downloads_failed = GREATEST(device_installs.downloads_failed, EXCLUDED.downloads_failed),
        extractor_stats = v_merged_ext,
        feature_flags = COALESCE(ARRAY(
            SELECT DISTINCT f
            FROM unnest(COALESCE(device_installs.feature_flags, ARRAY[]::TEXT[]) || COALESCE(EXCLUDED.feature_flags, ARRAY[]::TEXT[])) AS f
            WHERE f IS NOT NULL AND f <> ''
        ), ARRAY[]::TEXT[])
    RETURNING (xmax = 0) INTO v_is_new;

    RETURN jsonb_build_object(
        'status', 'ok',
        'is_new', v_is_new,
        'server_time', NOW()
    );
END;
$$;

-- 2b. Aggregate Download & Feature Stat Increment RPC (Zero URLs, Zero Filenames)
CREATE OR REPLACE FUNCTION record_extractor_stat(
    p_install_id UUID,
    p_extractor VARCHAR,
    p_success INT DEFAULT 1,
    p_feature VARCHAR DEFAULT NULL
)
RETURNS JSONB
LANGUAGE plpgsql
SECURITY DEFINER
AS $$
DECLARE
    v_ext VARCHAR(64) := COALESCE(NULLIF(LOWER(TRIM(p_extractor)), ''), 'generic');
    v_feat VARCHAR(64) := NULLIF(LOWER(TRIM(p_feature)), '');
    v_ok_inc INT := CASE WHEN COALESCE(p_success, 1) > 0 THEN 1 ELSE 0 END;
    v_fail_inc INT := CASE WHEN COALESCE(p_success, 1) > 0 THEN 0 ELSE 1 END;
    v_cur_stats JSONB;
    v_next_ok INT;
    v_next_fail INT;
BEGIN
    INSERT INTO device_installs (install_id, device_type, os_name, app_version)
    VALUES (p_install_id, 'Unknown', 'Unknown', '0.0.0')
    ON CONFLICT (install_id) DO NOTHING;

    SELECT COALESCE(extractor_stats, '{}'::JSONB)
    INTO v_cur_stats
    FROM device_installs
    WHERE install_id = p_install_id;

    v_next_ok := COALESCE((v_cur_stats -> v_ext ->> 'ok')::INT, 0) + v_ok_inc;
    v_next_fail := COALESCE((v_cur_stats -> v_ext ->> 'fail')::INT, 0) + v_fail_inc;

    UPDATE device_installs
    SET
        downloads_ok = device_installs.downloads_ok + v_ok_inc,
        downloads_failed = device_installs.downloads_failed + v_fail_inc,
        extractor_stats = jsonb_set(
            COALESCE(device_installs.extractor_stats, '{}'::JSONB),
            ARRAY[v_ext],
            jsonb_build_object('ok', v_next_ok, 'fail', v_next_fail),
            TRUE
        ),
        feature_flags = CASE
            WHEN v_feat IS NOT NULL THEN COALESCE(ARRAY(
                SELECT DISTINCT f
                FROM unnest(COALESCE(device_installs.feature_flags, ARRAY[]::TEXT[]) || ARRAY[v_feat]) AS f
                WHERE f IS NOT NULL AND f <> ''
            ), ARRAY[]::TEXT[])
            ELSE device_installs.feature_flags
        END,
        last_seen_at = NOW()
    WHERE install_id = p_install_id;

    RETURN jsonb_build_object('status', 'ok', 'extractor', v_ext, 'ok', v_next_ok, 'fail', v_next_fail);
END;
$$;

-- 2c. Coarse GeoIP Enrichment RPC (Called transiently by VPS worker without storing IPs)
CREATE OR REPLACE FUNCTION update_device_geo(
    p_install_id UUID,
    p_country_code VARCHAR,
    p_country_region VARCHAR DEFAULT NULL
)
RETURNS JSONB
LANGUAGE plpgsql
SECURITY DEFINER
AS $$
BEGIN
    UPDATE device_installs
    SET
        country_code = NULLIF(UPPER(TRIM(p_country_code)), ''),
        country_region = COALESCE(NULLIF(TRIM(p_country_region), ''), device_installs.country_region)
    WHERE install_id = p_install_id;

    RETURN jsonb_build_object('status', 'ok');
END;
$$;

-- 3. Analytics Aggregation Views for Maintainer Dashboard
CREATE OR REPLACE VIEW v_device_stats AS
SELECT
    COUNT(*) AS total_unique_devices,
    COUNT(*) FILTER (WHERE device_type = 'Desktop PC') AS desktop_pcs,
    COUNT(*) FILTER (WHERE device_type = 'Laptop') AS laptops,
    COUNT(*) FILTER (WHERE device_type = 'Android') AS android_devices,
    COUNT(*) FILTER (WHERE device_type NOT IN ('Desktop PC', 'Laptop', 'Android')) AS other_devices,
    COUNT(*) FILTER (WHERE friend_tag IS NOT NULL AND friend_tag <> '') AS identified_friends_count,
    COUNT(*) FILTER (WHERE last_seen_at >= NOW() - INTERVAL '7 days') AS active_last_7_days,
    COUNT(*) FILTER (WHERE last_seen_at >= NOW() - INTERVAL '30 days') AS active_last_30_days,
    ROUND(AVG(total_ram_gb), 1) AS avg_ram_gb,
    ROUND(AVG(cpu_cores), 1) AS avg_cpu_cores,
    COALESCE(SUM(downloads_ok), 0) AS total_downloads_ok,
    COALESCE(SUM(downloads_failed), 0) AS total_downloads_failed
FROM device_installs;

CREATE OR REPLACE VIEW v_device_breakdown AS
SELECT
    device_type,
    os_name,
    COUNT(*) AS install_count,
    ROUND(COUNT(*) * 100.0 / NULLIF((SELECT COUNT(*) FROM device_installs), 0), 2) AS percentage,
    COUNT(*) FILTER (WHERE last_seen_at >= NOW() - INTERVAL '30 days') AS active_30d
FROM device_installs
GROUP BY device_type, os_name
ORDER BY install_count DESC;

CREATE OR REPLACE VIEW v_friend_installs AS
SELECT
    friend_tag,
    device_type,
    os_name,
    device_model,
    locale,
    timezone,
    first_seen_at,
    last_seen_at,
    heartbeat_count
FROM device_installs
WHERE friend_tag IS NOT NULL AND friend_tag <> ''
ORDER BY last_seen_at DESC;

CREATE OR REPLACE VIEW v_geo_demographics AS
SELECT
    COALESCE(locale, 'Unknown') AS locale,
    COALESCE(timezone, 'Unknown') AS timezone,
    COUNT(*) AS count,
    ROUND(COUNT(*) * 100.0 / NULLIF((SELECT COUNT(*) FROM device_installs), 0), 2) AS percentage
FROM device_installs
GROUP BY locale, timezone
ORDER BY count DESC;

CREATE OR REPLACE VIEW v_geo_country_stats AS
SELECT
    COALESCE(country_code, 'Unknown') AS country_code,
    COALESCE(country_region, 'Unknown') AS country_region,
    COUNT(*) AS device_count,
    ROUND(COUNT(*) * 100.0 / NULLIF((SELECT COUNT(*) FROM device_installs), 0), 2) AS percentage,
    COUNT(*) FILTER (WHERE last_seen_at >= NOW() - INTERVAL '30 days') AS active_30d
FROM device_installs
GROUP BY country_code, country_region
ORDER BY device_count DESC;

CREATE OR REPLACE VIEW v_hardware_specs AS
SELECT
    COALESCE(cpu_arch, 'Unknown') AS cpu_arch,
    COALESCE(screen_res, 'Unknown') AS screen_res,
    COALESCE(connection_type, 'Unknown') AS connection_type,
    COUNT(*) AS count,
    ROUND(COUNT(*) * 100.0 / NULLIF((SELECT COUNT(*) FROM device_installs), 0), 2) AS percentage
FROM device_installs
GROUP BY cpu_arch, screen_res, connection_type
ORDER BY count DESC;

CREATE OR REPLACE VIEW v_version_breakdown AS
SELECT
    app_version,
    COUNT(*) AS install_count,
    ROUND(COUNT(*) * 100.0 / NULLIF((SELECT COUNT(*) FROM device_installs), 0), 2) AS percentage
FROM device_installs
GROUP BY app_version
ORDER BY install_count DESC;

CREATE OR REPLACE VIEW v_retention_cohorts AS
SELECT
    DATE_TRUNC('week', first_seen_at)::DATE AS cohort_week,
    COUNT(*) AS new_devices,
    COUNT(*) FILTER (WHERE heartbeat_count >= 2) AS returning_devices,
    COUNT(*) FILTER (WHERE heartbeat_count >= 10) AS power_devices,
    COUNT(*) FILTER (WHERE last_seen_at >= NOW() - INTERVAL '7 days') AS active_7d,
    COUNT(*) FILTER (WHERE last_seen_at >= NOW() - INTERVAL '30 days') AS active_30d,
    ROUND(AVG(heartbeat_count), 1) AS avg_heartbeats,
    ROUND(COUNT(*) FILTER (WHERE heartbeat_count >= 2) * 100.0 / NULLIF(COUNT(*), 0), 1) AS retention_pct
FROM device_installs
GROUP BY DATE_TRUNC('week', first_seen_at)::DATE
ORDER BY cohort_week DESC;

CREATE OR REPLACE VIEW v_extractor_health AS
SELECT
    ext.key AS extractor,
    SUM(COALESCE((ext.value ->> 'ok')::BIGINT, 0)) AS ok_count,
    SUM(COALESCE((ext.value ->> 'fail')::BIGINT, 0)) AS fail_count,
    SUM(COALESCE((ext.value ->> 'ok')::BIGINT, 0) + COALESCE((ext.value ->> 'fail')::BIGINT, 0)) AS total_attempts,
    ROUND(
        SUM(COALESCE((ext.value ->> 'ok')::BIGINT, 0)) * 100.0 /
        NULLIF(SUM(COALESCE((ext.value ->> 'ok')::BIGINT, 0) + COALESCE((ext.value ->> 'fail')::BIGINT, 0)), 0),
        1
    ) AS success_rate_pct
FROM device_installs,
     LATERAL jsonb_each(COALESCE(device_installs.extractor_stats, '{}'::JSONB)) AS ext
GROUP BY ext.key
ORDER BY total_attempts DESC;

CREATE OR REPLACE VIEW v_feature_adoption AS
SELECT
    feat.feature_name,
    COUNT(DISTINCT d.install_id) AS device_count,
    ROUND(COUNT(DISTINCT d.install_id) * 100.0 / NULLIF((SELECT COUNT(*) FROM device_installs), 0), 1) AS adoption_pct
FROM device_installs AS d
CROSS JOIN LATERAL unnest(COALESCE(d.feature_flags, ARRAY[]::TEXT[])) AS feat(feature_name)
WHERE feat.feature_name IS NOT NULL AND feat.feature_name <> ''
GROUP BY feat.feature_name
ORDER BY device_count DESC;


-- 4. Dynamic Remote Version Policy (End of Life & Deprecation Gate)
CREATE TABLE IF NOT EXISTS app_version_policy (
    id INT PRIMARY KEY DEFAULT 1,
    min_supported_version VARCHAR(32) NOT NULL DEFAULT '5.2.0',
    latest_version VARCHAR(32) NOT NULL DEFAULT '6.11.0',
    blocked_versions TEXT[] DEFAULT ARRAY[]::TEXT[],
    sunset_message TEXT NOT NULL DEFAULT 'This version has reached End of Life and is no longer supported. Please update to the latest release.',
    download_url TEXT NOT NULL DEFAULT 'https://github.com/Antony-Gh/Universal-Donwloader/releases/latest',
    enforcement_mode VARCHAR(16) NOT NULL DEFAULT 'block', -- 'block', 'warn', 'allow'
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- Insert or keep singleton policy row
INSERT INTO app_version_policy (id, min_supported_version, latest_version, blocked_versions, sunset_message, download_url, enforcement_mode, updated_at)
VALUES (
    1,
    '5.2.0',
    '6.11.0',
    ARRAY[]::TEXT[],
    'This version of Universal Media Downloader is deprecated and no longer supported. Please update to continue downloading media.',
    'https://github.com/Antony-Gh/Universal-Donwloader/releases/latest',
    'block',
    NOW()
)
ON CONFLICT (id) DO NOTHING;

-- Function to query active policy over Neon HTTP API
CREATE OR REPLACE FUNCTION get_version_policy()
RETURNS JSONB
LANGUAGE plpgsql
SECURITY DEFINER
AS $$
DECLARE
    v_rec RECORD;
BEGIN
    SELECT * INTO v_rec FROM app_version_policy WHERE id = 1;
    IF NOT FOUND THEN
        RETURN jsonb_build_object(
            'min_supported_version', '5.2.0',
            'latest_version', '6.11.0',
            'blocked_versions', '[]'::JSONB,
            'sunset_message', 'This version is deprecated. Please update.',
            'download_url', 'https://github.com/Antony-Gh/Universal-Donwloader/releases/latest',
            'enforcement_mode', 'block'
        );
    END IF;

    RETURN jsonb_build_object(
        'min_supported_version', v_rec.min_supported_version,
        'latest_version', v_rec.latest_version,
        'blocked_versions', to_jsonb(v_rec.blocked_versions),
        'sunset_message', v_rec.sunset_message,
        'download_url', v_rec.download_url,
        'enforcement_mode', v_rec.enforcement_mode,
        'updated_at', v_rec.updated_at
    );
END;
$$;


-- 4b. Daily Aggregated Version-Policy Traffic (Counts even --no-telemetry clients without storing IPs/IDs)
CREATE TABLE IF NOT EXISTS version_policy_checks (
    check_date DATE NOT NULL DEFAULT (NOW() AT TIME ZONE 'UTC')::DATE,
    client_version VARCHAR(32) NOT NULL DEFAULT 'Unknown',
    client_surface VARCHAR(32) NOT NULL DEFAULT 'Unknown',
    country_code VARCHAR(8) NOT NULL DEFAULT 'Unknown',
    check_count BIGINT NOT NULL DEFAULT 1,
    PRIMARY KEY (check_date, client_version, client_surface, country_code)
);

CREATE INDEX IF NOT EXISTS idx_policy_checks_date ON version_policy_checks (check_date DESC);

CREATE OR REPLACE FUNCTION record_policy_check(
    p_client_version VARCHAR DEFAULT 'Unknown',
    p_client_surface VARCHAR DEFAULT 'Unknown',
    p_country_code VARCHAR DEFAULT NULL,
    p_increment BIGINT DEFAULT 1
)
RETURNS JSONB
LANGUAGE plpgsql
SECURITY DEFINER
AS $$
DECLARE
    v_ver VARCHAR(32) := COALESCE(NULLIF(TRIM(p_client_version), ''), 'Unknown');
    v_surf VARCHAR(32) := COALESCE(NULLIF(TRIM(p_client_surface), ''), 'Unknown');
    v_cc VARCHAR(8) := COALESCE(NULLIF(UPPER(TRIM(p_country_code)), ''), 'Unknown');
    v_inc BIGINT := GREATEST(COALESCE(p_increment, 1), 1);
BEGIN
    INSERT INTO version_policy_checks (check_date, client_version, client_surface, country_code, check_count)
    VALUES ((NOW() AT TIME ZONE 'UTC')::DATE, v_ver, v_surf, v_cc, v_inc)
    ON CONFLICT (check_date, client_version, client_surface, country_code) DO UPDATE SET
        check_count = version_policy_checks.check_count + v_inc;

    RETURN jsonb_build_object('status', 'ok');
END;
$$;

CREATE OR REPLACE VIEW v_policy_traffic AS
SELECT
    check_date,
    client_version,
    client_surface,
    country_code,
    check_count
FROM version_policy_checks
ORDER BY check_date DESC, check_count DESC;


-- 5. Anonymous Crash Reports Table & Ingestion
CREATE TABLE IF NOT EXISTS app_crash_reports (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    install_id UUID DEFAULT NULL,
    app_version VARCHAR(32) NOT NULL DEFAULT '0.0.0',
    client_platform VARCHAR(32) NOT NULL DEFAULT 'Unknown', -- 'CLI', 'Desktop', 'Android'
    os_name VARCHAR(64) DEFAULT NULL,
    error_type VARCHAR(128) NOT NULL,
    error_message TEXT NOT NULL,
    stack_trace TEXT,
    occurred_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_crash_reports_occurred ON app_crash_reports (occurred_at DESC);
CREATE INDEX IF NOT EXISTS idx_crash_reports_app_version ON app_crash_reports (app_version);
CREATE INDEX IF NOT EXISTS idx_crash_reports_client_platform ON app_crash_reports (client_platform);

CREATE OR REPLACE VIEW v_crash_rate_by_version AS
WITH dev_agg AS (
    SELECT
        app_version,
        COUNT(*) AS device_count,
        COALESCE(SUM(heartbeat_count), 0) AS total_heartbeats
    FROM device_installs
    GROUP BY app_version
),
crash_agg AS (
    SELECT
        app_version,
        COUNT(*) AS crash_count
    FROM app_crash_reports
    GROUP BY app_version
)
SELECT
    COALESCE(d.app_version, c.app_version) AS app_version,
    COALESCE(d.device_count, 0) AS device_count,
    COALESCE(d.total_heartbeats, 0) AS total_heartbeats,
    COALESCE(c.crash_count, 0) AS crash_count,
    ROUND(
        COALESCE(c.crash_count, 0) * 1000.0 / NULLIF(COALESCE(d.total_heartbeats, 0), 0),
        2
    ) AS crashes_per_1000_runs
FROM dev_agg AS d
FULL OUTER JOIN crash_agg AS c ON d.app_version = c.app_version
ORDER BY app_version DESC;

CREATE OR REPLACE FUNCTION record_crash_report(
    p_install_id UUID,
    p_app_version VARCHAR,
    p_client_platform VARCHAR,
    p_os_name VARCHAR,
    p_error_type VARCHAR,
    p_error_message TEXT,
    p_stack_trace TEXT
)
RETURNS JSONB
LANGUAGE plpgsql
SECURITY DEFINER
AS $$
DECLARE
    v_id UUID;
BEGIN
    INSERT INTO app_crash_reports (
        install_id,
        app_version,
        client_platform,
        os_name,
        error_type,
        error_message,
        stack_trace,
        occurred_at
    ) VALUES (
        p_install_id,
        p_app_version,
        p_client_platform,
        p_os_name,
        p_error_type,
        p_error_message,
        p_stack_trace,
        NOW()
    )
    RETURNING id INTO v_id;

    RETURN jsonb_build_object('success', true, 'crash_id', v_id);
END;
$$;


-- 6. GDPR Data Erasure Function (Right to be Forgotten)
CREATE OR REPLACE FUNCTION delete_device_telemetry(p_install_id UUID)
RETURNS JSONB
LANGUAGE plpgsql
SECURITY DEFINER
AS $$
DECLARE
    v_deleted_installs INT;
    v_deleted_crashes INT;
BEGIN
    DELETE FROM device_installs WHERE install_id = p_install_id;
    GET DIAGNOSTICS v_deleted_installs = ROW_COUNT;

    DELETE FROM app_crash_reports WHERE install_id = p_install_id;
    GET DIAGNOSTICS v_deleted_crashes = ROW_COUNT;

    RETURN jsonb_build_object(
        'success', true,
        'deleted_installs', v_deleted_installs,
        'deleted_crashes', v_deleted_crashes
    );
END;
$$;
