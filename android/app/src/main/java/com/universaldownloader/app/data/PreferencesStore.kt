package com.universaldownloader.app.data

import android.content.Context
import com.universaldownloader.app.model.CodecOption
import com.universaldownloader.app.model.DownloadOptions
import com.universaldownloader.app.model.QualityOption

class PreferencesStore(context: Context) {

    private val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)

    fun loadOptions(): DownloadOptions {
        val qualityName = prefs.getString(KEY_QUALITY, QualityOption.BEST.name) ?: QualityOption.BEST.name
        val codecName = prefs.getString(KEY_CODEC, CodecOption.AUTO.name) ?: CodecOption.AUTO.name
        val audioFormatName = prefs.getString(KEY_AUDIO_FORMAT, com.universaldownloader.app.model.AudioFormatOption.MP3.name) ?: com.universaldownloader.app.model.AudioFormatOption.MP3.name
        val videoContainerName = prefs.getString(KEY_VIDEO_CONTAINER, com.universaldownloader.app.model.VideoContainerOption.MP4.name) ?: com.universaldownloader.app.model.VideoContainerOption.MP4.name

        val quality = QualityOption.entries.firstOrNull { it.name == qualityName } ?: QualityOption.BEST
        val codec = CodecOption.entries.firstOrNull { it.name == codecName } ?: CodecOption.AUTO
        val audioFormat = com.universaldownloader.app.model.AudioFormatOption.entries.firstOrNull { it.name == audioFormatName } ?: com.universaldownloader.app.model.AudioFormatOption.MP3
        val videoContainer = com.universaldownloader.app.model.VideoContainerOption.entries.firstOrNull { it.name == videoContainerName } ?: com.universaldownloader.app.model.VideoContainerOption.MP4

        return DownloadOptions(
            quality = quality,
            codec = codec,
            audioFormat = audioFormat,
            videoContainer = videoContainer,
            concurrentFragments = prefs.getInt(KEY_FRAGMENTS, 4).coerceIn(1, 16),
            embedMetadata = prefs.getBoolean(KEY_EMBED_METADATA, true),
            keepMetadataFile = prefs.getBoolean(KEY_KEEP_METADATA_FILE, false),
            embedThumbnail = prefs.getBoolean(KEY_EMBED_THUMBNAIL, true),
            embedSubs = prefs.getBoolean(KEY_EMBED_SUBS, false),
            writeThumbnail = prefs.getBoolean(KEY_WRITE_THUMBNAIL, false),
            cookiesFilePath = prefs.getString(KEY_COOKIES_PATH, null)?.takeIf { it.isNotBlank() },
            sponsorBlockEnabled = prefs.getBoolean(KEY_SPONSORBLOCK, false),
            speedLimit = prefs.getString(KEY_SPEED_LIMIT, "") ?: "",
            normalizeAudio = prefs.getBoolean(KEY_NORMALIZE_AUDIO, false),
            checksum = prefs.getString(KEY_CHECKSUM, "") ?: "",
            autoChecksum = prefs.getBoolean(KEY_AUTO_CHECKSUM, true),
            cleanFilenames = prefs.getBoolean(KEY_CLEAN_FILENAMES, false),
            liveFromStart = prefs.getBoolean(KEY_LIVE_FROM_START, false),
            pauseOnBattery = prefs.getBoolean(KEY_PAUSE_ON_BATTERY, false),
            onlyWifi = prefs.getBoolean(KEY_ONLY_WIFI, false),
        )
    }

    fun saveOptions(options: DownloadOptions) {
        prefs.edit()
            .putString(KEY_QUALITY, options.quality.name)
            .putString(KEY_CODEC, options.codec.name)
            .putString(KEY_AUDIO_FORMAT, options.audioFormat.name)
            .putString(KEY_VIDEO_CONTAINER, options.videoContainer.name)
            .putInt(KEY_FRAGMENTS, options.concurrentFragments.coerceIn(1, 16))
            .putBoolean(KEY_EMBED_METADATA, options.embedMetadata)
            .putBoolean(KEY_KEEP_METADATA_FILE, options.keepMetadataFile)
            .putBoolean(KEY_EMBED_THUMBNAIL, options.embedThumbnail)
            .putBoolean(KEY_EMBED_SUBS, options.embedSubs)
            .putBoolean(KEY_WRITE_THUMBNAIL, options.writeThumbnail)
            .putString(KEY_COOKIES_PATH, options.cookiesFilePath ?: "")
            .putBoolean(KEY_SPONSORBLOCK, options.sponsorBlockEnabled)
            .putString(KEY_SPEED_LIMIT, options.speedLimit)
            .putBoolean(KEY_NORMALIZE_AUDIO, options.normalizeAudio)
            .putString(KEY_CHECKSUM, options.checksum)
            .putBoolean(KEY_AUTO_CHECKSUM, options.autoChecksum)
            .putBoolean(KEY_CLEAN_FILENAMES, options.cleanFilenames)
            .putBoolean(KEY_LIVE_FROM_START, options.liveFromStart)
            .putBoolean(KEY_PAUSE_ON_BATTERY, options.pauseOnBattery)
            .putBoolean(KEY_ONLY_WIFI, options.onlyWifi)
            .apply()
    }

    fun loadLanguageCode(): String = prefs.getString(KEY_LANGUAGE, "en") ?: "en"

    fun saveLanguageCode(code: String) {
        prefs.edit().putString(KEY_LANGUAGE, code).apply()
    }

    fun getOrCreateInstallId(): String {
        var id = prefs.getString(KEY_INSTALL_ID, null)
        if (id.isNullOrBlank()) {
            id = java.util.UUID.randomUUID().toString()
            prefs.edit().putString(KEY_INSTALL_ID, id).apply()
        }
        return id
    }

    fun isTelemetryEnabled(): Boolean = prefs.getBoolean(KEY_TELEMETRY_ENABLED, true)

    fun setTelemetryEnabled(enabled: Boolean) {
        prefs.edit().putBoolean(KEY_TELEMETRY_ENABLED, enabled).apply()
    }

    fun getFriendTag(): String? = prefs.getString(KEY_FRIEND_TAG, null)

    fun setFriendTag(tag: String?) {
        prefs.edit().putString(KEY_FRIEND_TAG, tag?.trim()?.lowercase()).apply()
    }

    fun getLastSeenVersion(): String = prefs.getString(KEY_LAST_SEEN_VERSION, "") ?: ""

    fun setLastSeenVersion(version: String) {
        prefs.edit().putString(KEY_LAST_SEEN_VERSION, version).apply()
    }

    @Synchronized
    fun recordFeatureUsed(feature: String) {
        val clean = feature.trim().lowercase()
        if (clean.isEmpty()) return
        val current = (prefs.getString(KEY_FEATURE_FLAGS, "") ?: "")
            .split(',')
            .map { it.trim().lowercase() }
            .filter { it.isNotEmpty() }
            .toMutableSet()
        if (current.add(clean)) {
            prefs.edit().putString(KEY_FEATURE_FLAGS, current.sorted().joinToString(",")).apply()
        }
    }

    @Synchronized
    fun recordDownloadOutcome(extractor: String, succeeded: Boolean, feature: String? = null) {
        val extKey = extractor.trim().lowercase().ifEmpty { "generic" }
        val okTotal = prefs.getInt(KEY_DOWNLOADS_OK, 0) + if (succeeded) 1 else 0
        val failTotal = prefs.getInt(KEY_DOWNLOADS_FAILED, 0) + if (succeeded) 0 else 1

        val statsObj = try {
            org.json.JSONObject(prefs.getString(KEY_EXTRACTOR_STATS, "{}") ?: "{}")
        } catch (_: Exception) {
            org.json.JSONObject()
        }
        val entry = statsObj.optJSONObject(extKey) ?: org.json.JSONObject()
        val extOk = entry.optInt("ok", 0) + if (succeeded) 1 else 0
        val extFail = entry.optInt("fail", 0) + if (succeeded) 0 else 1
        entry.put("ok", extOk)
        entry.put("fail", extFail)
        statsObj.put(extKey, entry)

        prefs.edit()
            .putInt(KEY_DOWNLOADS_OK, okTotal)
            .putInt(KEY_DOWNLOADS_FAILED, failTotal)
            .putString(KEY_EXTRACTOR_STATS, statsObj.toString())
            .apply()

        if (!feature.isNullOrBlank()) {
            recordFeatureUsed(feature)
        }
    }

    fun getDownloadsOk(): Int = prefs.getInt(KEY_DOWNLOADS_OK, 0)

    fun getDownloadsFailed(): Int = prefs.getInt(KEY_DOWNLOADS_FAILED, 0)

    fun getExtractorStatsJson(): String? =
        prefs.getString(KEY_EXTRACTOR_STATS, null)?.takeIf { it.isNotBlank() && it != "{}" }

    fun getFeatureFlagsCsv(): String? =
        prefs.getString(KEY_FEATURE_FLAGS, null)?.takeIf { it.isNotBlank() }

    companion object {
        private const val PREFS_NAME = "universal_downloader_prefs"
        private const val KEY_QUALITY = "quality"
        private const val KEY_CODEC = "codec"
        private const val KEY_AUDIO_FORMAT = "audio_format"
        private const val KEY_VIDEO_CONTAINER = "video_container"
        private const val KEY_FRAGMENTS = "fragments"
        private const val KEY_EMBED_METADATA = "embed_metadata"
        private const val KEY_KEEP_METADATA_FILE = "keep_metadata_file"
        private const val KEY_EMBED_THUMBNAIL = "embed_thumbnail"
        private const val KEY_EMBED_SUBS = "embed_subs"
        private const val KEY_WRITE_THUMBNAIL = "write_thumbnail"
        private const val KEY_COOKIES_PATH = "cookies_path"
        private const val KEY_SPONSORBLOCK = "sponsorblock"
        private const val KEY_SPEED_LIMIT = "speed_limit"
        private const val KEY_NORMALIZE_AUDIO = "normalize_audio"
        private const val KEY_CHECKSUM = "checksum"
        private const val KEY_AUTO_CHECKSUM = "auto_checksum"
        private const val KEY_LANGUAGE = "language"
        private const val KEY_INSTALL_ID = "install_id"
        private const val KEY_TELEMETRY_ENABLED = "telemetry_enabled"
        private const val KEY_FRIEND_TAG = "friend_tag"
        private const val KEY_LAST_SEEN_VERSION = "last_seen_version"
        private const val KEY_CLEAN_FILENAMES = "clean_filenames"
        private const val KEY_LIVE_FROM_START = "live_from_start"
        private const val KEY_PAUSE_ON_BATTERY = "pause_on_battery"
        private const val KEY_ONLY_WIFI = "only_wifi"
        private const val KEY_DOWNLOADS_OK = "downloads_ok"
        private const val KEY_DOWNLOADS_FAILED = "downloads_failed"
        private const val KEY_EXTRACTOR_STATS = "extractor_stats"
        private const val KEY_FEATURE_FLAGS = "feature_flags"
    }
}
