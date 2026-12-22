package com.universaldownloader.app.engine

import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.media.MediaScannerConnection
import android.net.Uri
import android.os.Environment
import com.universaldownloader.app.model.CodecOption
import com.universaldownloader.app.model.DownloadOptions
import com.universaldownloader.app.model.MediaMetadata
import com.universaldownloader.app.model.OrganizeMode
import com.universaldownloader.app.model.QualityOption
import com.universaldownloader.app.model.SniffedMediaItem
import com.universaldownloader.app.model.StreamFormat
import com.yausername.ffmpeg.FFmpeg
import com.yausername.youtubedl_android.YoutubeDL
import com.yausername.youtubedl_android.YoutubeDLRequest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.util.Locale

class DownloaderRepository(private val appContext: Context) {

    private val ignoredLogPatterns = listOf(
        "SSAP (server-side ads) experiment",
        "SABR-only streaming experiment",
        "Missing required Visitor Data",
        "android client https formats require a GVS PO Token",
        "No GVS PO Token provided",
        "This client will be deprioritized",
        "Some web client https formats have been skipped",
        "Some ios client https formats have been skipped",
        "formats have been skipped as they are missing a url",
        "unavailable video is hidden",
        "unavailable videos are hidden",
        "Your yt-dlp version",
        "is older than 90 days",
        "yt-dlp-update",
        "yt-dlp -U",
        "yt-dlp-U",
        "To suppress this warning",
        "The extractor is attempting impersonation",
        "no impersonate target is available",
    )

    fun getEngineVersion(): String? {
        return try {
            YoutubeDL.getInstance().version(appContext)
        } catch (_: Exception) {
            null
        }
    }

    suspend fun initEngine(): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            YoutubeDL.getInstance().init(appContext)
            FFmpeg.getInstance().init(appContext)
        }
    }

    suspend fun updateEngine(): Result<String> = withContext(Dispatchers.IO) {
        runCatching {
            val status = YoutubeDL.getInstance().updateYoutubeDL(
                appContext,
                YoutubeDL.UpdateChannel.STABLE,
            )
            val currentVersion = getEngineVersion() ?: ""
            when (status) {
                YoutubeDL.UpdateStatus.DONE -> "yt-dlp engine updated to latest release ($currentVersion)!"
                YoutubeDL.UpdateStatus.ALREADY_UP_TO_DATE -> "yt-dlp engine is up to date ($currentVersion)."
                else -> "Update check completed ($currentVersion)."
            }
        }
    }

    companion object {
        /** youtu.be/ID, /embed/ID, /live/ID, /shorts/ID, /v/ID and ?v=ID / &v=ID (11-char IDs). */
        private val YOUTUBE_ID_REGEX = Regex(
            """(?:youtu\.be/|youtube(?:-nocookie)?\.com/(?:embed/|live/|shorts/|v/)|[?&]v=)([A-Za-z0-9_-]{11})(?![A-Za-z0-9_-])""",
            RegexOption.IGNORE_CASE,
        )
        private val DEEP_LINK_HASH_REGEX = Regex(
            """^#?([A-Za-z0-9_-]{11})(?:/([A-Za-z0-9]+))?$"""
        )
        private val KNOWN_FORMAT_HINTS = setOf(
            "mp3", "mp4", "audio", "video", "m4a", "flac", "opus", "wav", "aac", "best"
        )

        fun normalizeExtractorName(urlOrPlatform: String?): String {
            val raw = urlOrPlatform?.trim()?.lowercase().orEmpty()
            if (raw.isEmpty()) return "generic"
            return when {
                "youtube" in raw || "youtu.be" in raw -> "youtube"
                "tiktok" in raw -> "tiktok"
                "instagram" in raw || "instagr.am" in raw -> "instagram"
                "facebook" in raw || "fb.watch" in raw || "fb.com" in raw -> "facebook"
                "twitter" in raw || "x.com" in raw -> "twitter"
                "reddit" in raw || "redd.it" in raw -> "reddit"
                "vimeo" in raw -> "vimeo"
                "twitch" in raw -> "twitch"
                "soundcloud" in raw -> "soundcloud"
                "pinterest" in raw || "pin.it" in raw -> "pinterest"
                "dailymotion" in raw || "dai.ly" in raw -> "dailymotion"
                "bilibili" in raw -> "bilibili"
                "archive.org" in raw -> "archive"
                else -> {
                    val cleaned = raw.replace(Regex("[^a-z0-9_]+"), "")
                    if (cleaned.isNotEmpty() && !cleaned.contains("http") && cleaned.length <= 24) cleaned else "generic"
                }
            }
        }

        fun isProfileUrl(url: String): Boolean {
            val trimmed = url.trim().trim('"', '\'')
            if (trimmed.isBlank()) return false
            if (trimmed.contains(':') && !trimmed.contains("://")) {
                val parts = trimmed.split(':', limit = 2)
                val platform = parts[0].trim().lowercase(Locale.US)
                val identifier = parts[1].trim()
                if (platform in setOf("instagram", "facebook", "fb", "tiktok", "twitter", "x", "threads", "bluesky", "bsky", "reddit", "snapchat", "snap") && identifier.isNotBlank()) {
                    return true
                }
            }
            val target = if (!trimmed.startsWith("http://", ignoreCase = true) && !trimmed.startsWith("https://", ignoreCase = true)) {
                "https://$trimmed"
            } else {
                trimmed
            }
            val uri = runCatching { URI(target) }.getOrNull() ?: return false
            val host = (uri.host ?: "").lowercase(Locale.US).removePrefix("www.").removePrefix("m.")
            val path = (uri.path ?: "").lowercase(Locale.US).trimEnd('/')
            val segments = path.split('/').filter { it.isNotBlank() }

            return when {
                host.contains("facebook.com") || host == "fb.com" -> {
                    if (path.contains("/watch") || path.contains("/reel") || path.contains("/videos/") || path.contains("/posts/") || path.contains("/share/")) return false
                    if (path.contains("/profile.php") || path.contains("/people/")) return true
                    if (segments.size >= 2 && segments[0] == "pages") return true
                    val reserved = setOf("watch", "reel", "reels", "videos", "share", "story.php", "photo", "photo.php", "photos", "groups", "events", "marketplace", "login", "pages", "hashtag", "posts", "stories", "live")
                    segments.size == 1 && segments[0] !in reserved
                }
                host.contains("instagram.com") -> segments.size == 1 && segments[0] !in setOf("reel", "reels", "p", "tv", "stories", "explore", "accounts", "direct")
                host == "x.com" || host == "twitter.com" -> segments.size == 1 && segments[0] !in setOf("home", "explore", "search", "i", "messages", "notifications", "settings") && !path.contains("/status/")
                host.contains("threads.net") || host.contains("threads.com") -> segments.size == 1 && !path.contains("/post/")
                host.contains("tiktok.com") -> segments.size == 1 && segments[0].startsWith("@") && !path.contains("/video/") && !path.contains("/photo/")
                host.contains("bsky.app") -> path.contains("/profile/") && !path.contains("/post/")
                host.contains("reddit.com") -> (path.contains("/user/") || path.contains("/u/")) && !path.contains("/comments/")
                host.contains("snapchat.com") -> path.contains("/add/") || path.startsWith("/@") || (segments.size == 1 && segments[0] !in setOf("spotlight", "p", "lens", "discover", "stories"))
                else -> false
            }
        }

        /** Returns the 11-character YouTube video ID found in [value], or null. */
        fun extractYoutubeVideoId(value: String): String? =
            YOUTUBE_ID_REGEX.find(value.trim())?.groupValues?.get(1)

        /** Parse direct deep-link format shortcuts (#ID/format, url#format, etc). */
        fun extractFormatHint(rawInput: String): Pair<String, String?> {
            val trimmed = rawInput.trim().trim('"', '\'')
            if (trimmed.isEmpty()) return Pair("", null)

            val m = DEEP_LINK_HASH_REGEX.matchEntire(trimmed)
            if (m != null) {
                val vid = m.groupValues[1]
                val fmt = m.groupValues.getOrNull(2)?.takeIf { it.isNotEmpty() }?.lowercase(Locale.US)
                return Pair("https://www.youtube.com/watch?v=$vid", fmt)
            }

            if (trimmed.contains('#')) {
                val parts = trimmed.split('#', limit = 2)
                val base = parts[0].trim()
                val fragment = parts[1].trim().lowercase(Locale.US)

                val subM = DEEP_LINK_HASH_REGEX.matchEntire(fragment)
                if (subM != null) {
                    val vid = subM.groupValues[1]
                    val fmt = subM.groupValues.getOrNull(2)?.takeIf { it.isNotEmpty() }?.lowercase(Locale.US)
                    return Pair("https://www.youtube.com/watch?v=$vid", fmt)
                }

                if (fragment in KNOWN_FORMAT_HINTS) {
                    val resolvedBase = if (base.matches(Regex("^[A-Za-z0-9_-]{11}$"))) {
                        "https://www.youtube.com/watch?v=$base"
                    } else {
                        base
                    }
                    return Pair(resolvedBase, fragment)
                }
            }

            return Pair(trimmed, null)
        }
    }

    fun normalizeUrl(rawInput: String): String {
        var input = rawInput.trim().trim('"', '\'')
        if (input.startsWith("udloader://", ignoreCase = true)) {
            input = input.substring("udloader://".length).trim()
        } else if (input.startsWith("udloader:", ignoreCase = true)) {
            input = input.substring("udloader:".length).trim()
        }

        val (cleanedHint, _) = extractFormatHint(input)
        val trimmed = (if (cleanedHint.isNotEmpty()) cleanedHint else input).trim().trim('"', '\'')
        if (trimmed.isEmpty()) return ""

        // Extract first URL if user shared text containing a title + link (e.g. from YouTube/TikTok Share Sheet)
        val urlRegex = Regex("""https?://[^\s"'<>]+""")
        val rawExtracted = urlRegex.find(trimmed)?.value ?: trimmed
        val extracted = rawExtracted.trimEnd('.', ',', ')', ']', ';', '>', '"', '\'')

        return try {
            val uri = Uri.parse(extracted)
            val host = (uri.host ?: "").lowercase(Locale.US)
            val path = uri.path ?: ""

            // Canonicalise single-video YouTube links (drops si=/feature= tracking); keep playlists intact
            val isYoutubeHost = host.contains("youtube.com") || host.contains("youtu.be") ||
                host.contains("youtube-nocookie.com")
            if (isYoutubeHost &&
                uri.getQueryParameter("list").isNullOrBlank() &&
                !path.lowercase(Locale.US).contains("/playlist")
            ) {
                extractYoutubeVideoId(extracted)?.let { return "https://www.youtube.com/watch?v=$it" }
            }

            // Strip noisy tracking params on Instagram & TikTok media URLs
            val isInstagramMedia = host.contains("instagram.com") &&
                Regex("""/(reel|reels|p|tv)/[^/]+""", RegexOption.IGNORE_CASE).containsMatchIn(path)
            val isTikTokVideo = host.contains("tiktok.com") &&
                Regex("""/video/\d+""", RegexOption.IGNORE_CASE).containsMatchIn(path)

            if (isInstagramMedia || isTikTokVideo) {
                val cleanPath = if (isInstagramMedia && !path.endsWith("/")) "$path/" else path
                "${uri.scheme ?: "https"}://${uri.host}$cleanPath"
            } else {
                extracted
            }
        } catch (_: Exception) {
            extracted
        }
    }

    fun detectPlatformLabel(url: String): String {
        val host = try {
            (Uri.parse(url).host ?: "").lowercase(Locale.US).removePrefix("www.").removePrefix("m.")
        } catch (_: Exception) {
            ""
        }
        return when {
            host.contains("youtube") || host.contains("youtu.be") -> "YOUTUBE"
            host.contains("instagram") -> "INSTAGRAM"
            host.contains("tiktok") -> "TIKTOK"
            host.contains("facebook") || host.contains("fb.watch") -> "FACEBOOK"
            host.contains("twitter") || host.contains("x.com") -> "X / TWITTER"
            host.contains("soundcloud") -> "SOUNDCLOUD"
            host.contains("vimeo") -> "VIMEO"
            host.contains("reddit") || host.contains("redd.it") -> "REDDIT"
            host.contains("twitch") -> "TWITCH"
            host.contains("pinterest") || host.contains("pin.it") -> "PINTEREST"
            host.contains("threads") -> "THREADS"
            host.contains("snapchat") -> "SNAPCHAT"
            else -> "MEDIA"
        }
    }

    fun isValidUrl(rawUrl: String): Boolean {
        val trimmed = rawUrl.trim().trim('"', '\'')
        if (trimmed.length < 4) return false
        if (trimmed.contains(':') && !trimmed.contains("://")) {
            val parts = trimmed.split(':', limit = 2)
            val platform = parts[0].trim().lowercase(Locale.US)
            val identifier = parts[1].trim()
            if (platform in setOf("instagram", "facebook", "fb", "tiktok", "twitter", "x", "threads", "bluesky", "bsky", "reddit", "youtube", "snapchat", "snap") && identifier.isNotBlank()) {
                return true
            }
        }
        val target = if (trimmed.startsWith("http://", ignoreCase = true) || trimmed.startsWith("https://", ignoreCase = true)) {
            trimmed
        } else if (trimmed.contains('.')) {
            "https://$trimmed"
        } else {
            return false
        }
        return runCatching {
            val uri = URI(target)
            val host = uri.host
            !host.isNullOrBlank() && host.contains('.') && host.length >= 4
        }.getOrDefault(false)
    }

    fun isProfileUrl(url: String): Boolean = Companion.isProfileUrl(url)

    suspend fun fetchMetadataAndFormats(
        rawUrl: String,
        cookiesFilePath: String? = null,
        onLog: (String) -> Unit = {},
    ): Result<MediaMetadata> = withContext(Dispatchers.IO) {
        runCatching {
            val url = if (!rawUrl.contains("://") && !rawUrl.startsWith("www.") && rawUrl.contains(':')) {
                resolveProfileUrl(rawUrl)
            } else {
                normalizeUrl(rawUrl)
            }
            onLog("[Info] Inspecting metadata and available streams.")

            if (isProfileUrl(url)) {
                onLog("[Info] Discovering profile pictures.")
                val verifiedImages = inspectProfilePictures(url, cookiesFilePath)
                val formats = verifiedImages.mapIndexed { idx, img ->
                    StreamFormat(
                        formatId = if (img.enhanceHd) "img_hd_$idx" else "img_$idx",
                        extension = img.extension,
                        width = img.width,
                        height = img.height,
                        fps = null,
                        vcodec = "image",
                        acodec = "none",
                        formatNote = img.label,
                        filesizeBytes = img.filesizeBytes.takeIf { it > 0L },
                        directUrl = img.url,
                    )
                }
                val username = runCatching { URI(url).path.trim('/').split('/').lastOrNull()?.trimStart('@') }.getOrNull() ?: "Profile"
                onLog("[Success] Profile inspection found ${formats.size} picture(s).")
                return@runCatching MediaMetadata(
                    url = url,
                    platform = detectPlatformLabel(url),
                    title = username,
                    uploader = username,
                    durationSeconds = null,
                    thumbnailUrl = verifiedImages.firstOrNull()?.url,
                    viewCount = null,
                    formats = formats,
                )
            }

            val isTikTok = detectPlatformLabel(url) == "TIKTOK"
            val request = YoutubeDLRequest(url).apply {
                addOption("--dump-single-json")
                addOption("--no-playlist")
                addOption("--no-warnings")
                addOption("--no-update")
                addOption("--no-check-certificates")
                addOption("--socket-timeout", "25")
                addOption("--retries", "3")
                addOption("--extractor-retries", "3")
                if (isTikTok) {
                    addOption("--user-agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36")
                    addOption("--referer", "https://www.tiktok.com/")
                }
                if (!cookiesFilePath.isNullOrBlank() && File(cookiesFilePath).exists()) {
                    addOption("--cookies", cookiesFilePath)
                }
            }

            val response = YoutubeDL.getInstance().execute(request)
            response.err.orEmpty()
                .lineSequence()
                .map(String::trim)
                .filter { it.isNotEmpty() && !isIgnoredLine(it) }
                .forEach { onLog("[Engine] $it") }
            val rawOut = response.out.trim()
            val jsonStart = rawOut.indexOf('{')
            if (jsonStart < 0) {
                val errDetail = response.err.ifBlank { "No metadata returned by extractor." }
                throw RuntimeException(formatDownloadError(errDetail.trim(), detectPlatformLabel(url)))
            }
            val root = JSONObject(rawOut.substring(jsonStart))

            val parsedFormats = mutableListOf<StreamFormat>()
            val formatsArr = root.optJSONArray("formats")
            if (formatsArr != null) {
                for (i in 0 until formatsArr.length()) {
                    val fmt = formatsArr.optJSONObject(i) ?: continue
                    val id = fmt.optString("format_id", "")
                    if (id.isBlank()) continue
                    val ext = fmt.optString("ext", "mp4").ifBlank { "mp4" }
                    val vcodec = fmt.optString("vcodec", "").takeIf { it.isNotBlank() && it != "null" }
                    val acodec = fmt.optString("acodec", "").takeIf { it.isNotBlank() && it != "null" }
                    if (ext == "mhtml" || vcodec == "images") continue

                    val width = fmt.optInt("width", 0).takeIf { it > 0 }
                    val height = fmt.optInt("height", 0).takeIf { it > 0 }
                    val fps = fmt.optDouble("fps", 0.0).takeIf { !it.isNaN() && it > 0.0 }?.toInt()
                    val filesize = fmt.optLong("filesize", 0L).takeIf { it > 0L }
                        ?: fmt.optLong("filesize_approx", 0L).takeIf { it > 0L }
                    val tbrKbps = fmt.optDouble("tbr", 0.0).takeIf { !it.isNaN() && it > 0.0 }
                    val directUrl = fmt.optString("url", "").takeIf { it.isNotBlank() && it != "null" }
                    val note = fmt.optString("format_note", "").takeIf { it.isNotBlank() && it != "null" }

                    parsedFormats.add(
                        StreamFormat(
                            formatId = id,
                            extension = ext,
                            width = width,
                            height = height,
                            fps = fps,
                            vcodec = vcodec,
                            acodec = acodec,
                            formatNote = note,
                            filesizeBytes = filesize,
                            directUrl = directUrl,
                            tbrKbps = tbrKbps,
                        )
                    )
                }
            }

            val sortedFormats = parsedFormats.sortedWith(
                compareByDescending<StreamFormat> { it.height ?: 0 }
                    .thenByDescending { it.fps ?: 0 }
                    .thenByDescending { it.filesizeBytes ?: 0L }
            )

            val title = root.optString("title", "").takeIf { it.isNotBlank() && it != "null" } ?: "Unknown Title"
            val uploader = root.optString("uploader", "").takeIf { it.isNotBlank() && it != "null" }
                ?: root.optString("channel", "").takeIf { it.isNotBlank() && it != "null" }
                ?: root.optString("creator", "").takeIf { it.isNotBlank() && it != "null" }
                ?: "Unknown Creator"
            val duration = root.optDouble("duration", 0.0).takeIf { !it.isNaN() && it > 0.0 }?.toLong()
            val thumbnail = root.optString("thumbnail", "").takeIf { it.isNotBlank() && it != "null" }
            val viewCount = root.optLong("view_count", 0L).takeIf { it > 0L }

            val metadata = MediaMetadata(
                url = url,
                platform = detectPlatformLabel(url),
                title = title,
                uploader = uploader,
                durationSeconds = duration,
                thumbnailUrl = thumbnail,
                viewCount = viewCount,
                formats = sortedFormats,
            )
            onLog("[Success] Inspection found ${sortedFormats.size} stream(s).")
            metadata
        }
    }

    suspend fun searchYoutube(
        query: String,
        limit: Int = 10,
        onLog: (String) -> Unit = {},
    ): Result<List<SearchResultItem>> = withContext(Dispatchers.IO) {
        val trimmed = query.trim()
        if (trimmed.length < 2) return@withContext Result.success(emptyList())
        val boundedLimit = limit.coerceIn(1, 25)
        runCatching {
            val request = YoutubeDLRequest("ytsearch$boundedLimit:$trimmed").apply {
                addOption("--dump-single-json")
                addOption("--extract-flat")
                addOption("--no-playlist")
                addOption("--socket-timeout", 15)
            }
            val response = YoutubeDL.getInstance().execute(request)
            response.err.orEmpty()
                .lineSequence()
                .map(String::trim)
                .filter { it.isNotEmpty() && !isIgnoredLine(it) }
                .forEach { onLog("[Engine] $it") }
            val jsonText = response.out ?: ""
            val json = JSONObject(jsonText)
            val entries = json.optJSONArray("entries") ?: JSONArray()
            val list = mutableListOf<SearchResultItem>()
            for (i in 0 until entries.length()) {
                val item = entries.optJSONObject(i) ?: continue
                val id = item.optString("id").trim()
                if (id.isEmpty()) continue
                val title = item.optString("title").trim()
                if (title.isEmpty() || (title.startsWith("[") && title.endsWith("]"))) continue
                val uploader = item.optString("uploader", item.optString("channel", ""))
                val duration = item.optLong("duration", 0L)
                val durationStr = if (duration > 0) {
                    val m = duration / 60
                    val s = duration % 60
                    "%d:%02d".format(m, s)
                } else null
                var thumb = item.optString("thumbnail", "")
                if (thumb.isEmpty()) {
                    thumb = "https://i.ytimg.com/vi/$id/hqdefault.jpg"
                }
                list.add(
                    SearchResultItem(
                        id = id,
                        url = "https://www.youtube.com/watch?v=$id",
                        title = title,
                        uploader = uploader,
                        durationString = durationStr,
                        thumbnail = thumb,
                    )
                )
            }
            list
        }
    }

    suspend fun fetchSuggestions(
        query: String,
        language: String = "en",
        onLog: (String) -> Unit = {},
    ): List<String> = withContext(Dispatchers.IO) {
        val trimmed = query.trim()
        if (trimmed.length < 2 || trimmed.contains("://") || trimmed.startsWith("www.")) {
            return@withContext emptyList()
        }
        try {
            val encodedQuery = Uri.encode(trimmed)
            val url = URL("https://suggestqueries-clients6.youtube.com/complete/search?client=youtube&ds=yt&hl=$language&q=$encodedQuery")
            val conn = (url.openConnection() as HttpURLConnection).apply {
                connectTimeout = 4000
                readTimeout = 4000
                requestMethod = "GET"
                setRequestProperty("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36")
            }
            if (conn.responseCode !in 200..299) {
                conn.disconnect()
                return@withContext emptyList()
            }
            val text = conn.inputStream.bufferedReader().use { it.readText() }
            conn.disconnect()
            val start = text.indexOf('[')
            val end = text.lastIndexOf(']')
            if (start == -1 || end == -1 || end <= start) return@withContext emptyList()
            val jsonArray = JSONArray(text.substring(start, end + 1))
            val suggestions = mutableListOf<String>()
            if (jsonArray.length() > 1) {
                val itemsArray = jsonArray.optJSONArray(1)
                if (itemsArray != null) {
                    for (i in 0 until itemsArray.length()) {
                        val item = itemsArray.opt(i)
                        val phrase = when (item) {
                            is JSONArray -> item.optString(0, "")
                            is String -> item
                            else -> ""
                        }.trim()
                        if (phrase.isNotEmpty() && !suggestions.contains(phrase)) {
                            suggestions.add(phrase)
                        }
                        if (suggestions.size >= 8) break
                    }
                }
            }
            suggestions
        } catch (ex: Exception) {
            onLog("[Warning] Search suggestions unavailable: ${ex.message ?: ex.javaClass.simpleName}")
            emptyList()
        }
    }

    suspend fun sniffPageMedia(rawUrl: String): Result<List<SniffedMediaItem>> = withContext(Dispatchers.IO) {
        runCatching {
            var targetUrl = rawUrl.trim()
            if (targetUrl.isEmpty()) return@runCatching emptyList()
            if (!targetUrl.contains("://")) targetUrl = "https://$targetUrl"

            val conn = (URL(targetUrl).openConnection() as HttpURLConnection).apply {
                connectTimeout = 10000
                readTimeout = 10000
                instanceFollowRedirects = true
                requestMethod = "GET"
                setRequestProperty("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36")
            }
            val html = conn.inputStream.bufferedReader().use { it.readText() }
            val finalBase = conn.url?.toString() ?: targetUrl
            conn.disconnect()

            val discovered = mutableListOf<SniffedMediaItem>()
            val seen = mutableSetOf<String>()

            fun addCandidate(raw: String, defaultType: String, source: String) {
                val cleaned = raw.trim().replace("\\/", "/")
                if (cleaned.isEmpty()) return
                val lower = cleaned.lowercase(Locale.US)
                if (lower.startsWith("blob:") || lower.startsWith("data:") || lower.startsWith("javascript:") || lower.startsWith("#")) return
                val resolved = runCatching { URL(URL(finalBase), cleaned).toString() }.getOrNull() ?: return
                if (!resolved.startsWith("http://") && !resolved.startsWith("https://")) return
                if (!seen.add(resolved)) return

                val pathOnly = resolved.lowercase(Locale.US).substringBefore('?').substringBefore('#')
                val mediaType = when {
                    pathOnly.endsWith(".m3u8") -> "HLS"
                    pathOnly.endsWith(".mpd") -> "DASH"
                    pathOnly.endsWith(".mp3") || pathOnly.endsWith(".m4a") || pathOnly.endsWith(".aac") || pathOnly.endsWith(".ogg") || pathOnly.endsWith(".opus") || pathOnly.endsWith(".flac") -> "AUDIO"
                    else -> defaultType.uppercase(Locale.US)
                }
                discovered.add(SniffedMediaItem(url = resolved, mediaType = mediaType, source = source))
            }

            Regex("""<meta[^>]+(?:property|name)\s*=\s*["'](og:video(?::url|:secure_url)?|og:audio(?::url|:secure_url)?|twitter:player:stream)["'][^>]+content\s*=\s*["']([^"']+)["']""", RegexOption.IGNORE_CASE)
                .findAll(html)
                .forEach { m ->
                    val prop = m.groupValues[1].lowercase(Locale.US)
                    addCandidate(m.groupValues[2], if (prop.contains("audio")) "AUDIO" else "VIDEO", "OpenGraph")
                }

            Regex("""<(video|audio|source)[^>]+(?:data-)?src\s*=\s*["']([^"']+)["']""", RegexOption.IGNORE_CASE)
                .findAll(html)
                .forEach { m ->
                    val tag = m.groupValues[1].lowercase(Locale.US)
                    addCandidate(m.groupValues[2], if (tag == "audio") "AUDIO" else "VIDEO", "HTML5 <$tag>")
                }

            val unescaped = html.replace("\\/", "/")
            Regex("""https?://[^\s"'<>\\)]+?\.(?:m3u8|mpd|mp4|webm|m4v|mov|mp3|m4a|aac|ogg|opus|flac)(?:\?[^\s"'<>\\)]*)?""", RegexOption.IGNORE_CASE)
                .findAll(unescaped)
                .forEach { m -> addCandidate(m.value, "VIDEO", "Stream Link") }

            discovered
        }
    }

    suspend fun convertLocalMedia(
        uri: Uri,
        displayName: String,
        targetFormat: String,
        remuxOnly: Boolean = false,
    ): Result<File> = withContext(Dispatchers.IO) {
        runCatching {
            val fmt = targetFormat.trim().lowercase(Locale.US).trimStart('.')
            val isAudio = fmt in setOf("mp3", "m4a", "flac", "opus", "wav", "aac")
            val tempIn = File(appContext.cacheDir, "conv_in_${System.currentTimeMillis()}_${displayName.replace(Regex("[^A-Za-z0-9._-]"), "_")}")
            appContext.contentResolver.openInputStream(uri)?.use { input ->
                tempIn.outputStream().use { output -> input.copyTo(output) }
            } ?: throw IllegalArgumentException("Unable to read selected local file.")

            val baseStem = displayName.substringBeforeLast('.').ifBlank { "converted" }
                .replace(Regex("""[<>:"/\\|?*]"""), "_")
            val outDir = getOutputDirectory(isAudio)
            var outFile = File(outDir, "$baseStem.$fmt")
            var counter = 1
            while (outFile.exists()) {
                outFile = File(outDir, "$baseStem ($counter).$fmt")
                counter++
            }

            try {
                val cmd = mutableListOf("-y", "-hide_banner", "-loglevel", "error", "-i", tempIn.absolutePath, "-map_metadata", "0")
                if (isAudio) {
                    cmd.add("-vn")
                    when (fmt) {
                        "mp3" -> cmd.addAll(listOf("-c:a", "libmp3lame", "-b:a", "192k"))
                        "m4a", "aac" -> cmd.addAll(listOf("-c:a", "aac", "-b:a", "192k"))
                        "flac" -> cmd.addAll(listOf("-c:a", "flac"))
                        "opus" -> cmd.addAll(listOf("-c:a", "libopus", "-b:a", "192k"))
                        "wav" -> cmd.addAll(listOf("-c:a", "pcm_s16le"))
                    }
                } else {
                    if (remuxOnly) {
                        cmd.addAll(listOf("-c", "copy"))
                    } else {
                        cmd.addAll(listOf("-c:v", "libx264", "-preset", "medium", "-crf", "20", "-c:a", "aac", "-b:a", "192k"))
                    }
                    if (fmt == "mp4" || fmt == "mov") {
                        cmd.addAll(listOf("-movflags", "+faststart"))
                    }
                }
                cmd.add(outFile.absolutePath)

                val request = YoutubeDLRequest(emptyList()).apply {
                    addOption("--ffmpeg-location", FFmpeg.getInstance().toString())
                }
                val proc = ProcessBuilder(listOf("ffmpeg") + cmd).redirectErrorStream(true)
                val response = runCatching {
                    val ffmpegClass = FFmpeg.getInstance()
                    val execMethod = ffmpegClass.javaClass.methods.firstOrNull { it.name == "execute" && it.parameterTypes.size == 1 }
                    if (execMethod != null) {
                        execMethod.invoke(ffmpegClass, cmd.toTypedArray())
                    } else {
                        val p = proc.start()
                        p.waitFor()
                    }
                }
                if (response.isFailure || !outFile.exists() || outFile.length() == 0L) {
                    // Fallback: invoke yt-dlp postprocessor / ffmpeg via YoutubeDL
                    val ydlReq = YoutubeDLRequest(tempIn.toURI().toString()).apply {
                        addOption("--enable-file-urls")
                        addOption("-o", outFile.absolutePath)
                        if (isAudio) {
                            addOption("-x")
                            addOption("--audio-format", fmt)
                        } else {
                            addOption("--remux-video", fmt)
                        }
                    }
                    YoutubeDL.getInstance().execute(ydlReq)
                }
                if (!outFile.exists()) {
                    throw RuntimeException("FFmpeg conversion did not produce output file.")
                }
                scanMediaFile(outFile)
                outFile
            } finally {
                tempIn.delete()
            }
        }
    }

    private fun parseDurationSeconds(raw: String): Long? {
        val trimmed = raw.trim()
        if (trimmed.isEmpty()) return null
        if (trimmed.contains(':')) {
            val parts = trimmed.split(':').mapNotNull { it.trim().toLongOrNull() }
            return when (parts.size) {
                3 -> parts[0] * 3600 + parts[1] * 60 + parts[2]
                2 -> parts[0] * 60 + parts[1]
                else -> null
            }?.takeIf { it > 0 }
        }
        val human = Regex("""^\s*(?:(\d+)\s*h)?\s*(?:(\d+)\s*m)?\s*(?:(\d+)\s*s)?\s*$""", RegexOption.IGNORE_CASE).matchEntire(trimmed)
        if (human != null && (human.groupValues[1].isNotEmpty() || human.groupValues[2].isNotEmpty() || human.groupValues[3].isNotEmpty())) {
            val h = human.groupValues[1].toLongOrNull() ?: 0L
            val m = human.groupValues[2].toLongOrNull() ?: 0L
            val s = human.groupValues[3].toLongOrNull() ?: 0L
            return (h * 3600 + m * 60 + s).takeIf { it > 0 }
        }
        return trimmed.toLongOrNull()?.takeIf { it > 0 }
    }

    private fun cleanClickbaitFilename(file: File): File {
        val stem = file.nameWithoutExtension
        val clickbaitRe = Regex(
            """[\(\[\{]\s*(?:official\s+(?:music\s+|lyric\s+|hd\s+|4k\s+)?(?:video|audio|visualizer|mv)|music\s+video|lyric\s+video|lyrics?|audio\s+only|full\s+(?:video|song|hd)|visualizer|remastered(?:\s+\d{4})?|mv|hd|hq|uhd|4k|8k|1080p|720p|60\s*fps)\s*[\)\]\}]""",
            RegexOption.IGNORE_CASE,
        )
        val emojiRe = Regex("""[\uD83C-\uDBFF\uDC00-\uDFFF\u2600-\u27BF]+""")
        val cleaned = stem
            .replace(clickbaitRe, "")
            .replace(emojiRe, "")
            .replace(Regex("""\s+"""), " ")
            .trim(' ', '-', '|', '.')
        if (cleaned.isEmpty() || cleaned == stem) return file
        val target = File(file.parentFile, "$cleaned.${file.extension}")
        return if (!target.exists() && file.renameTo(target)) target else file
    }

    fun scanMediaFile(file: File) {
        if (!file.exists()) return
        val mimeType = when (file.extension.lowercase(Locale.US)) {
            "mp4" -> "video/mp4"
            "mkv" -> "video/x-matroska"
            "webm" -> "video/webm"
            "avi" -> "video/x-msvideo"
            "mov" -> "video/quicktime"
            "flv" -> "video/x-flv"
            "mp3" -> "audio/mpeg"
            "m4a" -> "audio/mp4"
            "opus" -> "audio/opus"
            "ogg" -> "audio/ogg"
            "wav" -> "audio/wav"
            "flac" -> "audio/flac"
            "aac" -> "audio/aac"
            "jpg", "jpeg" -> "image/jpeg"
            "png" -> "image/png"
            "webp" -> "image/webp"
            else -> null
        }
        MediaScannerConnection.scanFile(
            appContext,
            arrayOf(file.absolutePath),
            if (mimeType != null) arrayOf(mimeType) else null,
        ) { _, _ -> }
    }

    fun getOutputDirectory(audioOnly: Boolean): File {
        val publicDir = Environment.getExternalStoragePublicDirectory(
            if (audioOnly) Environment.DIRECTORY_MUSIC else Environment.DIRECTORY_DOWNLOADS
        )
        val appDir = File(publicDir, "UniversalDownloader")
        if (!appDir.exists()) {
            appDir.mkdirs()
        }
        if (appDir.exists() && appDir.canWrite()) {
            return appDir
        }
        val fallback = File(
            appContext.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS) ?: appContext.filesDir,
            "UniversalDownloader",
        )
        fallback.mkdirs()
        return fallback
    }

    suspend fun download(
        rawUrl: String,
        options: DownloadOptions,
        processId: String,
        onProgress: (percent: Float, etaSeconds: Long, line: String) -> Unit,
        onLog: (String) -> Unit,
    ): Result<File?> = withContext(Dispatchers.IO) {
        runCatching {
            if (options.onlyWifi && !isWifiConnected()) {
                throw IllegalStateException("Download paused: 'Only Wi-Fi' is active and device is not on Wi-Fi/Ethernet.")
            }
            if (options.pauseOnBattery && isBatteryLow()) {
                throw IllegalStateException("Download paused: Battery is below 20% and discharging.")
            }

            val url = normalizeUrl(rawUrl)
            val isAudioOnly = options.quality == QualityOption.AUDIO_MP3 && options.explicitFormatId == null
            val outDir = getOutputDirectory(isAudioOnly)
            val beforeFiles = outDir.walkTopDown().filter { it.isFile }.map { it.absolutePath }.toSet()

            val platform = detectPlatformLabel(url)
            val isTikTok = platform == "TIKTOK"
            val cookiesPath = options.cookiesFilePath
            val hasCookies = !cookiesPath.isNullOrBlank() && File(cookiesPath).exists()

            val platformFolder = platform.lowercase(Locale.US).replace(Regex("[^a-z0-9_-]"), "_")
            val outputTemplate = when (options.organizeMode) {
                OrganizeMode.NONE -> "${outDir.absolutePath}/%(title).120B [%(id)s].%(ext)s"
                OrganizeMode.PLATFORM -> "${outDir.absolutePath}/$platformFolder/%(title).120B [%(id)s].%(ext)s"
                OrganizeMode.UPLOADER -> "${outDir.absolutePath}/$platformFolder/%(uploader,channel|Unknown)s/%(title).120B [%(id)s].%(ext)s"
                OrganizeMode.DATE -> "${outDir.absolutePath}/$platformFolder/%(upload_date>%Y-%m|Undated)s/%(title).120B [%(id)s].%(ext)s"
            }

            fun buildRequest(youtubeExtractorArgs: String?): YoutubeDLRequest = YoutubeDLRequest(url).apply {
                addOption("-o", outputTemplate)
                addOption("--concurrent-fragments", options.concurrentFragments.coerceIn(1, 16).toString())
                if (!youtubeExtractorArgs.isNullOrBlank()) {
                    addOption("--extractor-args", youtubeExtractorArgs)
                }
                addOption("--no-warnings")
                addOption("--no-update")
                addOption("--no-check-certificates")
                addOption("--socket-timeout", "30")
                addOption("--retries", "3")
                addOption("--fragment-retries", "5")
                addOption("--extractor-retries", "3")
                addOption("--newline")
                if (isTikTok) {
                    addOption("--user-agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36")
                    addOption("--referer", "https://www.tiktok.com/")
                }
                if (url.contains("list=", ignoreCase = true) || url.contains("/playlist", ignoreCase = true)) {
                    addOption("--ignore-errors")
                }

                val container = options.videoContainer.value
                val audioFmt = options.audioFormat.value

                if (options.explicitFormatId != null) {
                    addOption("-f", "${options.explicitFormatId}+bestaudio/${options.explicitFormatId}/best")
                    addOption("--merge-output-format", container)
                } else if (isAudioOnly) {
                    addOption("-x")
                    addOption("--audio-format", audioFmt)
                    if (audioFmt == "mp3" || audioFmt == "m4a") {
                        addOption("--audio-quality", "320K")
                    } else if (audioFmt == "flac" || audioFmt == "wav") {
                        addOption("--audio-quality", "0")
                    }
                } else {
                    addOption("-f", buildFormatSelector(options.quality, options.codec))
                    addOption("--merge-output-format", container)
                }

                if (options.embedMetadata) {
                    addOption("--embed-metadata")
                }
                if (options.embedThumbnail) {
                    addOption("--embed-thumbnail")
                }
                if (options.embedSubs && !isAudioOnly) {
                    addOption("--embed-subs")
                    addOption("--sub-langs", "en.*,ar.*")
                }
                if (options.writeThumbnail) {
                    addOption("--write-thumbnail")
                }
                if (hasCookies) {
                    addOption("--cookies", cookiesPath!!)
                }
                val startTrim = options.startTime.trim()
                val endTrim = options.endTime.trim()
                if (startTrim.isNotEmpty() || endTrim.isNotEmpty()) {
                    val startPart = startTrim.ifEmpty { "0:00" }
                    val endPart = endTrim.ifEmpty { "inf" }
                    addOption("--download-sections", "*$startPart-$endPart")
                    addOption("--force-keyframes-at-cuts")
                }
                val plItems = options.playlistItems.trim()
                if (plItems.isNotEmpty()) {
                    addOption("--playlist-items", plItems)
                }
                if (options.sponsorBlockEnabled) {
                    addOption("--sponsorblock-remove", "sponsor,intro,outro,selfpromo")
                }
                if (options.liveFromStart) {
                    addOption("--live-from-start")
                }
                val recSec = parseDurationSeconds(options.recordDuration)
                if (recSec != null) {
                    addOption("--hls-use-mpegts")
                    addOption("--external-downloader", "ffmpeg")
                    addOption("--external-downloader-args", "ffmpeg:-t $recSec")
                }
                val rate = options.speedLimit.trim()
                if (rate.isNotEmpty() && !rate.equals("unlimited", ignoreCase = true) && !rate.equals("none", ignoreCase = true)) {
                    addOption("--limit-rate", rate)
                }
                if (options.normalizeAudio) {
                    addOption("--postprocessor-args", "ffmpeg:-af loudnorm=I=-14:TP=-1.5:LRA=11")
                }
            }

            onLog("Starting download to: ${outDir.absolutePath}")

            val progressCallback: (Float, Long, String) -> Unit = { progress, etaInSeconds, line ->
                val cleanLine = line.trim()
                if (cleanLine.isNotEmpty() && !isIgnoredLine(cleanLine)) {
                    // Only log non-spam status lines; progress numbers update the progress bar smoothly
                    if (!cleanLine.startsWith("[download]") || cleanLine.contains("Destination:") || cleanLine.contains("100%")) {
                        onLog(cleanLine)
                    }
                }
                onProgress(progress.coerceIn(0f, 100f), etaInSeconds, cleanLine)
            }

            fun isYouTube403(text: String?): Boolean {
                val lower = text.orEmpty().lowercase(Locale.US)
                return platform == "YOUTUBE" && (lower.contains("http error 403") || lower.contains("403: forbidden"))
            }

            val fallbackArgs = if (hasCookies) {
                "youtube:player_client=web_creator,mweb,web"
            } else {
                "youtube:player_client=mweb,android,web"
            }

            var response = try {
                YoutubeDL.getInstance().execute(buildRequest(null), processId, progressCallback)
            } catch (ex: Exception) {
                if (isYouTube403(ex.message)) {
                    onLog("[Retry] YouTube returned HTTP 403; rotating player client and retrying...")
                    YoutubeDL.getInstance().execute(buildRequest(fallbackArgs), processId, progressCallback)
                } else {
                    throw ex
                }
            }

            if (response.exitCode != 0 && isYouTube403(response.err)) {
                onLog("[Retry] YouTube returned HTTP 403; rotating player client and retrying...")
                response = YoutubeDL.getInstance().execute(buildRequest(fallbackArgs), processId, progressCallback)
            }

            if (response.exitCode != 0) {
                val errDetail = response.err.ifBlank { "Download exited with code ${response.exitCode}" }
                throw RuntimeException(formatDownloadError(errDetail.trim(), platform))
            }

            var createdFile = outDir.walkTopDown()
                .filter { it.isFile && it.absolutePath !in beforeFiles && !it.name.endsWith(".part") && !it.name.endsWith(".ytdl") }
                .maxByOrNull { it.lastModified() }
                ?: outDir.walkTopDown()
                    .filter { it.isFile && !it.name.endsWith(".part") && !it.name.endsWith(".ytdl") }
                    .maxByOrNull { it.lastModified() }

            if (createdFile != null) {
                if (options.cleanFilenames) {
                    createdFile = cleanClickbaitFilename(createdFile)
                }
                scanMediaFile(createdFile)
                onLog("[Complete] Saved: ${createdFile.name}")

                if (options.checksum.isNotBlank()) {
                    val result = ChecksumValidator.verifyFileHash(createdFile, options.checksum)
                    if (result.matches) {
                        onLog("[Checksum] VERIFIED: ${result.algorithm} hash matches (${result.computedHash.take(16)}...)")
                    } else {
                        onLog("[Checksum] WARNING: Checksum mismatch! Expected ${result.expectedHash} but got ${result.computedHash} (${result.algorithm})")
                    }
                }
            } else {
                onLog("[Complete] Download finished in ${outDir.absolutePath}")
            }

            if (!options.keepMetadataFile) {
                try {
                    outDir.walkTopDown()
                        .filter { it.isFile && it.name.endsWith(".info.json", ignoreCase = true) && (it.absolutePath !in beforeFiles || (createdFile != null && it.name.startsWith(createdFile!!.nameWithoutExtension))) }
                        .forEach { infoFile ->
                            infoFile.delete()
                            onLog("[Clean] Removed metadata file: ${infoFile.name}")
                        }
                } catch (_: Exception) {}
            }

            createdFile
        }
    }

    fun cancelDownload(processId: String) {
        try {
            YoutubeDL.getInstance().destroyProcessById(processId)
        } catch (_: Exception) {
        }
    }

    /**
     * Resolve shorthand inputs (e.g. instagram:user, facebook:user, tiktok:user, x:user, youtube:user)
     * or standard profile URLs into a normalized HTTPS profile URL.
     */
    fun resolveProfileUrl(rawInput: String): String {
        val cleaned = rawInput.trim().trim('"', '\'')
        if (cleaned.isBlank()) throw IllegalArgumentException("Enter a profile URL or platform:username.")

        if (cleaned.contains("://") || cleaned.startsWith("www.") || cleaned.substringBefore('/').contains('.')) {
            return normalizeUrl(cleaned)
        }

        if (cleaned.contains(':')) {
            val prefix = cleaned.substringBefore(':').trim().lowercase(Locale.US)
            val user = cleaned.substringAfter(':').trim().trimStart('@')
            if (user.isNotBlank()) {
                return when (prefix) {
                    "facebook", "fb" -> "https://www.facebook.com/$user/"
                    "instagram", "ig" -> "https://www.instagram.com/$user/"
                    "tiktok" -> "https://www.tiktok.com/@$user"
                    "twitter", "x" -> "https://x.com/$user"
                    "threads" -> "https://www.threads.net/@$user"
                    "youtube", "yt" -> "https://www.youtube.com/@$user"
                    "reddit" -> "https://www.reddit.com/user/$user"
                    "twitch" -> "https://www.twitch.tv/$user"
                    "soundcloud" -> "https://soundcloud.com/$user"
                    "bluesky", "bsky" -> "https://bsky.app/profile/$user"
                    "snapchat", "snap" -> "https://www.snapchat.com/add/$user"
                    else -> "https://$prefix.com/$user/"
                }
            }
        }

        throw IllegalArgumentException(
            "Use a full profile URL or platform:username (e.g. instagram:user, facebook:user, tiktok:user, x:user)."
        )
    }

    private fun buildCookieHeaderForHost(cookiesFilePath: String?, host: String): String? {
        if (cookiesFilePath.isNullOrBlank()) return null
        val file = File(cookiesFilePath)
        if (!file.exists()) return null

        val targetHost = host.lowercase(Locale.US)
        val pairs = mutableListOf<String>()
        file.forEachLine { rawLine ->
            val line = rawLine.trim()
            if (line.isEmpty() || (line.startsWith("#") && !line.startsWith("#HttpOnly_"))) return@forEachLine
            val normalizedLine = line.removePrefix("#HttpOnly_")
            val cols = normalizedLine.split('\t')
            if (cols.size < 7) return@forEachLine
            val domain = cols[0].trim().lowercase(Locale.US).trimStart('.')
            val name = cols[5].trim()
            val value = cols[6].trim()
            if (domain.isNotEmpty() && name.isNotEmpty() && (targetHost == domain || targetHost.endsWith(".$domain"))) {
                pairs.add("$name=$value")
            }
        }
        return pairs.takeIf { it.isNotEmpty() }?.joinToString("; ")
    }

    private fun isGenericSiteLogo(url: String): Boolean {
        val lowered = url.lowercase(Locale.US)
        return listOf(
            "/rsrc.php/",
            "static.xx.fbcdn.net/rsrc",
            "static.cdninstagram.com/rsrc",
            "instagram.com/static/images/ico",
            "abs.twimg.com/responsive-web/client-web/icon",
            "favicon.ico",
            "apple-touch-icon",
            "fb_icon_325x325.png",
        ).any { lowered.contains(it) }
    }

    private fun unescapeEmbeddedUrl(raw: String): String {
        return raw
            .replace("\\/", "/")
            .replace("\\u0026", "&")
            .replace("\\u003d", "=")
            .replace("&amp;", "&")
            .trim()
    }

    private fun upgradePublicAvatarUrl(url: String): List<String> {
        val variants = LinkedHashSet<String>()
        val lowered = url.lowercase(Locale.US)
        if (lowered.contains("pbs.twimg.com/profile_images/")) {
            for (suffix in listOf("_normal.", "_bigger.", "_mini.", "_200x200.")) {
                if (url.contains(suffix)) {
                    variants.add(url.replace(suffix, "."))
                    variants.add(url.replace(suffix, "_400x400."))
                    break
                }
            }
        }
        if ((lowered.contains("yt3.googleusercontent.com") || lowered.contains("yt3.ggpht.com")) &&
            Regex("=s\\d{2,3}(?=[-&]|$)").containsMatchIn(url)
        ) {
            variants.add(Regex("=s\\d{2,3}(?=[-&]|$)").replace(url, "=s1024"))
        }
        variants.add(url)
        return variants.toList()
    }

    private fun estimateImageResolutionScore(url: String): Long {
        val lowered = url.lowercase(Locale.US)
        val isFbAvatar = lowered.contains("/t39.30808-1/") || lowered.contains("/t1.6435-1/")
        val isFbCover = lowered.contains("/t39.30808-6/")
        val bucketPriority = when {
            isFbAvatar -> 2L
            isFbCover -> 0L
            else -> 1L
        }

        val dims = mutableListOf<Int>()
        Regex("""(?:^|[&/?_=.,-])(?:mx|s|p|w)(\d{2,4})x(\d{2,4})""").findAll(lowered).forEach { m ->
            dims.add(maxOf(m.groupValues[1].toInt(), m.groupValues[2].toInt()))
        }
        Regex("""=[sw](\d{2,4})(?:[-&#]|$)""").findAll(lowered).forEach { m ->
            dims.add(m.groupValues[1].toInt())
        }
        if (lowered.contains("pbs.twimg.com/profile_images/")) {
            dims.add(
                when {
                    lowered.contains("_normal.") || lowered.contains("_mini.") -> 48
                    lowered.contains("_bigger.") -> 73
                    lowered.contains("_200x200.") -> 200
                    lowered.contains("_400x400.") -> 400
                    else -> 1080
                }
            )
        }

        val maxDim = dims.maxOrNull() ?: 1080
        val tier = when {
            maxDim >= 600 -> 3L
            maxDim >= 300 -> 2L
            else -> 1L
        }
        return bucketPriority * 1_000_000L + tier * 100_000L + maxDim
    }

    private data class ProbedProfileImage(
        val url: String,
        val label: String,
        val isCover: Boolean,
        val width: Int?,
        val height: Int?,
        val filesizeBytes: Long,
        val extension: String,
        val enhanceHd: Boolean = false,
    ) {
        val pixelArea: Long get() = if (width != null && height != null) width.toLong() * height.toLong() else 0L
    }

    private fun computeHdTargetDimensions(width: Int, height: Int, targetMinSide: Int = 960, maxScale: Float = 4f): Pair<Int, Int> {
        val longest = maxOf(width, height)
        if (longest <= 0 || longest >= targetMinSide) return width to height
        val scale = minOf(maxScale, targetMinSide.toFloat() / longest.toFloat())
        return maxOf(1, Math.round(width * scale)) to maxOf(1, Math.round(height * scale))
    }

    private fun enhanceImageBytesToHd(rawBytes: ByteArray): Pair<ByteArray, String>? {
        val src = BitmapFactory.decodeByteArray(rawBytes, 0, rawBytes.size) ?: return null
        val (targetW, targetH) = computeHdTargetDimensions(src.width, src.height)
        var current: Bitmap = src
        if (targetW > src.width || targetH > src.height) {
            // Progressive 1.5x filtered scaling preserves cleaner contours than a single 4x jump
            var curW = src.width
            var curH = src.height
            while (curW < targetW || curH < targetH) {
                val nextW = minOf(targetW, maxOf(curW + 1, Math.round(curW * 1.5f)))
                val nextH = minOf(targetH, maxOf(curH + 1, Math.round(curH * 1.5f)))
                val scaled = Bitmap.createScaledBitmap(current, nextW, nextH, true)
                if (current !== src) current.recycle()
                current = scaled
                curW = nextW
                curH = nextH
            }
        }
        val out = java.io.ByteArrayOutputStream()
        current.compress(Bitmap.CompressFormat.PNG, 100, out)
        if (current !== src) current.recycle()
        src.recycle()
        return out.toByteArray() to "png"
    }

    private fun extractOwnerProfileCandidates(htmlText: String, baseUrl: String): List<Triple<String, String, Boolean>> {
        val found = LinkedHashMap<String, Triple<String, String, Boolean>>()

        fun addCandidate(raw: String?, label: String, isCover: Boolean = false) {
            if (raw.isNullOrBlank()) return
            val unescaped = unescapeEmbeddedUrl(raw)
            val resolved = if (unescaped.startsWith("http://") || unescaped.startsWith("https://")) {
                unescaped
            } else {
                runCatching { URI(baseUrl).resolve(unescaped).toString() }.getOrDefault(unescaped)
            }
            if ((resolved.startsWith("http://") || resolved.startsWith("https://")) && !isGenericSiteLogo(resolved)) {
                upgradePublicAvatarUrl(resolved).forEachIndexed { idx, variant ->
                    if (!found.containsKey(variant)) {
                        val vLabel = if (idx == 0 && variant != resolved && !label.contains("HD")) "$label (HD)" else label
                        found[variant] = Triple(variant, vLabel, isCover)
                    }
                }
            }
        }

        // Owner-scoped profile avatar & cover fields only (avoids unrelated comment/suggested avatars)
        val ownerPatterns = listOf(
            Triple(Regex(""""hd_profile_pic_url_info"\s*:\s*\{[^\r\n]{0,250}?"url"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture (Native HD)", false),
            Triple(Regex(""""hd_profile_pic_versions"\s*:\s*\[[^\r\n]{0,800}?"url"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture (HD)", false),
            Triple(Regex(""""profile_pic_url_hd"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture (HD)", false),
            Triple(Regex(""""profile_pic_url"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture", false),
            Triple(Regex(""""profilePic(?:Large|Medium|Small|\d+)"\s*:\s*\{[^\r\n]{0,300}?"uri"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture", false),
            Triple(Regex(""""profile_picture_for_sticky_bar"\s*:\s*\{[^\r\n]{0,300}?"uri"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture", false),
            Triple(Regex(""""profile_photo"\s*:\s*\{[^\r\n]{0,1200}?"uri"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture", false),
            Triple(Regex(""""profilePhoto"\s*:\s*\{[^\r\n]{0,1200}?"uri"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture", false),
            Triple(Regex(""""viewer_image"\s*:\s*\{[^\r\n]{0,250}?"uri"\s*:\s*"(https?:\\?/\\?/scontent[^"]+\\?/(?:t39\.30808-1|t1\.6435-1)\\?/[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture (Full)", false),
            Triple(Regex("""<svg[^>]+aria-label=[^>]*>(?:(?!</svg>).){0,2500}?<image[^>]+(?:xlink:)?href=["'](https?://scontent[^"']+)["']""", setOf(RegexOption.IGNORE_CASE, RegexOption.DOT_MATCHES_ALL)), "Profile Picture (Header)", false),
            Triple(Regex(""""avatarLarger"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture (Large)", false),
            Triple(Regex(""""avatarMedium"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture (Medium)", false),
            Triple(Regex(""""profile_image_url_https"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture", false),
            Triple(Regex(""""(?:icon_img|snoovatar_img)"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture", false),
            Triple(Regex(""""cover_photo"\s*:\s*\{[^\r\n]{0,600}?"uri"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Cover Photo", true),
            Triple(Regex(""""coverPhoto"\s*:\s*\{[^\r\n]{0,600}?"uri"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Cover Photo", true),
            Triple(Regex(""""cover"\s*:\s*\{[^\r\n]{0,600}?"(?:source|uri)"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Cover Photo", true),
            Triple(Regex("""<img[^>]+data-imgperflogname=["']profileCoverPhoto["'][^>]+src=["'](https?://[^"']+)["']""", RegexOption.IGNORE_CASE), "Cover Photo", true),
            Triple(Regex("""<img[^>]+src=["'](https?://[^"']+)["'][^>]+data-imgperflogname=["']profileCoverPhoto["']""", RegexOption.IGNORE_CASE), "Cover Photo", true),
            Triple(Regex(""""profile_banner_url"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Cover Banner", true),
            Triple(Regex(""""banner_img"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Cover Banner", true),
            // Snapchat public profile / Next.js SSR cover & avatar URLs
            Triple(Regex(""""(?:heroImageUrl|squareHeroImageUrl|backgroundImageUrl|coverImageUrl)"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Cover Photo", true),
            Triple(Regex(""""(?:profilePictureUrl|bitmoji3dAvatarImageUrl|avatarImageUrl)"\s*:\s*"(https?:[^"]+)"""", RegexOption.IGNORE_CASE), "Profile Picture", false),
        )
        for ((regex, label, isCover) in ownerPatterns) {
            regex.findAll(htmlText).forEach { addCandidate(it.groupValues[1], label, isCover) }
        }

        val metaPatterns = listOf(
            Regex("""<meta[^>]+property=["']og:image["'][^>]+content=["']([^"']+)""", RegexOption.IGNORE_CASE) to "Profile Picture (OpenGraph)",
            Regex("""<meta[^>]+content=["']([^"']+)["'][^>]+property=["']og:image""", RegexOption.IGNORE_CASE) to "Profile Picture (OpenGraph)",
            Regex("""<meta[^>]+name=["']twitter:image["'][^>]+content=["']([^"']+)""", RegexOption.IGNORE_CASE) to "Profile Picture (Meta)",
            Regex("""<meta[^>]+content=["']([^"']+)["'][^>]+name=["']twitter:image""", RegexOption.IGNORE_CASE) to "Profile Picture (Meta)",
        )
        for ((regex, label) in metaPatterns) {
            regex.findAll(htmlText).forEach { addCandidate(it.groupValues[1], label, false) }
        }

        return found.values.sortedWith(
            compareByDescending<Triple<String, String, Boolean>> { if (it.third) 0 else 1 }
                .thenByDescending { estimateImageResolutionScore(it.first) }
        )
    }

    private fun probeProfileImage(
        imageUrl: String,
        label: String,
        isCover: Boolean,
        cookiesFilePath: String?,
    ): ProbedProfileImage? {
        val imgHost = runCatching { URI(imageUrl).host.orEmpty() }.getOrDefault("")
        val conn = (URL(imageUrl).openConnection() as HttpURLConnection).apply {
            requestMethod = "GET"
            instanceFollowRedirects = true
            connectTimeout = 10_000
            readTimeout = 12_000
            setRequestProperty(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
            )
            buildCookieHeaderForHost(cookiesFilePath, imgHost)?.let { setRequestProperty("Cookie", it) }
        }
        return try {
            if (conn.responseCode !in 200..299) return null
            val contentType = (conn.contentType ?: "").lowercase(Locale.US)
            if (contentType.isNotBlank() && !contentType.startsWith("image/") && !contentType.contains("octet-stream")) {
                return null
            }
            val bytes = conn.inputStream.use { it.readBytes() }
            if (bytes.size < 512) return null

            val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
            val w = bounds.outWidth.takeIf { it > 0 }
            val h = bounds.outHeight.takeIf { it > 0 }
            if (w != null && h != null && maxOf(w, h) < 64) return null

            val ext = when {
                contentType.contains("png") -> "png"
                contentType.contains("webp") -> "webp"
                contentType.contains("gif") -> "gif"
                else -> URI(imageUrl).path.substringAfterLast('.', "").lowercase(Locale.US)
                    .takeIf { it in setOf("jpg", "jpeg", "png", "webp", "gif") } ?: "jpg"
            }

            ProbedProfileImage(
                url = imageUrl,
                label = label,
                isCover = isCover,
                width = w,
                height = h,
                filesizeBytes = bytes.size.toLong(),
                extension = ext,
            )
        } catch (_: Exception) {
            null
        } finally {
            conn.disconnect()
        }
    }

    private fun extractFacebookPhotoViewerLinks(htmlText: String): List<Pair<String, Boolean>> {
        val links = LinkedHashMap<String, Boolean>()
        fun addLink(raw: String, isCover: Boolean) {
            var url = unescapeEmbeddedUrl(raw)
            if (url.startsWith("/")) {
                url = "https://www.facebook.com$url"
            }
            if (url.startsWith("http")) {
                links.putIfAbsent(url, isCover)
            }
        }

        val urlPatterns = listOf(
            Regex(""""profile_photo"\s*:\s*\{[^\r\n]{0,700}?"url"\s*:\s*"((?:https?:\\?/\\?/[^"]*facebook\.com)?\\?/photo[^"]+)"""", RegexOption.IGNORE_CASE) to false,
            Regex(""""profilePhoto"\s*:\s*\{[^\r\n]{0,700}?"url"\s*:\s*"((?:https?:\\?/\\?/[^"]*facebook\.com)?\\?/photo[^"]+)"""", RegexOption.IGNORE_CASE) to false,
            Regex(""""cover_photo"\s*:\s*\{[^\r\n]{0,700}?"url"\s*:\s*"((?:https?:\\?/\\?/[^"]*facebook\.com)?\\?/photo[^"]+)"""", RegexOption.IGNORE_CASE) to true,
            Regex(""""coverPhoto"\s*:\s*\{[^\r\n]{0,700}?"url"\s*:\s*"((?:https?:\\?/\\?/[^"]*facebook\.com)?\\?/photo[^"]+)"""", RegexOption.IGNORE_CASE) to true,
        )
        for ((regex, isCover) in urlPatterns) {
            regex.findAll(htmlText).forEach { m -> addLink(m.groupValues[1], isCover) }
        }

        val idPatterns = listOf(
            Regex(""""profile_photo"\s*:\s*\{[^\r\n]{0,300}?"id"\s*:\s*"(\d{6,})"""", RegexOption.IGNORE_CASE) to false,
            Regex(""""cover_photo"\s*:\s*\{[^\r\n]{0,300}?"id"\s*:\s*"(\d{6,})"""", RegexOption.IGNORE_CASE) to true,
        )
        for ((regex, isCover) in idPatterns) {
            regex.findAll(htmlText).forEach { m ->
                val fbid = m.groupValues[1]
                if (links.keys.none { it.contains("fbid=$fbid") }) {
                    addLink("https://www.facebook.com/photo/?fbid=$fbid", isCover)
                }
            }
        }
        return links.entries.map { it.key to it.value }
    }

    private fun extractPhotoViewerImages(htmlText: String, isCover: Boolean): List<Triple<String, String, Boolean>> {
        val label = if (isCover) "Cover Photo (Native HD)" else "Profile Picture (Native HD)"
        val found = LinkedHashSet<String>()
        val patterns = listOf(
            Regex(""""viewer_image"\s*:\s*\{[^\r\n]{0,300}?"uri"\s*:\s*"(https?:\\?/\\?/scontent[^"]+)"""", RegexOption.IGNORE_CASE),
            Regex(""""currMedia"\s*:\s*\{[^\r\n]{0,600}?"image"\s*:\s*\{[^\r\n]{0,300}?"uri"\s*:\s*"(https?:\\?/\\?/scontent[^"]+)"""", RegexOption.IGNORE_CASE),
            Regex(""""photo_image"\s*:\s*\{[^\r\n]{0,300}?"uri"\s*:\s*"(https?:\\?/\\?/scontent[^"]+)"""", RegexOption.IGNORE_CASE),
            Regex(""""image"\s*:\s*\{[^\r\n]{0,200}?"height"\s*:\s*\d{3,4}[^\r\n]{0,200}?"uri"\s*:\s*"(https?:\\?/\\?/scontent[^"]+)"""", RegexOption.IGNORE_CASE),
            Regex(""""image"\s*:\s*\{[^\r\n]{0,200}?"uri"\s*:\s*"(https?:\\?/\\?/scontent[^"]+)"[^\r\n]{0,200}?"height"\s*:\s*\d{3,4}""", RegexOption.IGNORE_CASE),
            Regex("""<meta[^>]+property=["']og:image["'][^>]+content=["'](https?://scontent[^"']+)["']""", RegexOption.IGNORE_CASE),
            Regex("""<meta[^>]+content=["'](https?://scontent[^"']+)["'][^>]+property=["']og:image["']""", RegexOption.IGNORE_CASE),
        )
        for (regex in patterns) {
            regex.findAll(htmlText).forEach { m ->
                val url = unescapeEmbeddedUrl(m.groupValues[1])
                if (url.startsWith("http") && !isGenericSiteLogo(url)) found.add(url)
            }
        }
        return found.sortedByDescending { estimateImageResolutionScore(it) }.map { Triple(it, label, isCover) }
    }

    private fun inspectProfilePictures(profileUrl: String, cookiesFilePath: String?): List<ProbedProfileImage> {
        val host = runCatching { URI(profileUrl).host.orEmpty() }.getOrDefault("")
        val rawCandidates = LinkedHashMap<String, Triple<String, String, Boolean>>()

        fun fetchPageHtml(targetUrl: String): String? {
            val targetHost = runCatching { URI(targetUrl).host.orEmpty() }.getOrDefault("")
            val conn = (URL(targetUrl).openConnection() as HttpURLConnection).apply {
                requestMethod = "GET"
                instanceFollowRedirects = true
                connectTimeout = 15_000
                readTimeout = 20_000
                setRequestProperty(
                    "User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
                )
                setRequestProperty("DPR", "3")
                setRequestProperty("Sec-CH-DPR", "3")
                setRequestProperty("Viewport-Width", "1920")
                buildCookieHeaderForHost(cookiesFilePath, targetHost)?.let { setRequestProperty("Cookie", it) }
            }
            return try {
                if (conn.responseCode in 200..299) {
                    conn.inputStream.bufferedReader().use { it.readText() }
                } else null
            } finally {
                conn.disconnect()
            }
        }

        runCatching {
            val html = fetchPageHtml(profileUrl)
            if (html != null) {
                extractOwnerProfileCandidates(html, profileUrl).forEach { cand ->
                    rawCandidates.putIfAbsent(cand.first, cand)
                }
                if (host.contains("facebook.com", ignoreCase = true)) {
                    extractFacebookPhotoViewerLinks(html).take(3).forEach { (viewerUrl, isCover) ->
                        runCatching {
                            val viewerHtml = fetchPageHtml(viewerUrl)
                            if (viewerHtml != null) {
                                extractPhotoViewerImages(viewerHtml, isCover).forEach { cand ->
                                    rawCandidates.putIfAbsent(cand.first, cand)
                                }
                            }
                        }
                    }
                }
            }
        }

        val prioritized = rawCandidates.values.sortedWith(
            compareByDescending<Triple<String, String, Boolean>> { if (it.second.contains("Native HD")) 1 else 0 }
                .thenByDescending { if (it.third) 0 else 1 }
                .thenByDescending { estimateImageResolutionScore(it.first) }
        )

        val probed = prioritized.take(16).mapNotNull { (url, label, isCover) ->
            probeProfileImage(url, label, isCover, cookiesFilePath)
        }

        val sorted = probed.sortedWith(
            compareByDescending<ProbedProfileImage> { if (it.isCover) 0 else 1 }
                .thenByDescending { it.pixelArea }
                .thenByDescending { it.filesizeBytes }
        )

        val seenSig = HashSet<String>()
        val deduped = sorted.filter { seenSig.add("${it.isCover}_${it.width}_${it.height}_${it.filesizeBytes}") }.toMutableList()
        val bestAvatar = deduped.firstOrNull { !it.isCover && it.width != null && it.height != null }
        if (bestAvatar != null && bestAvatar.width != null && bestAvatar.height != null && maxOf(bestAvatar.width, bestAvatar.height) < 720) {
            val (hdW, hdH) = computeHdTargetDimensions(bestAvatar.width, bestAvatar.height)
            if (hdW > bestAvatar.width || hdH > bestAvatar.height) {
                deduped.add(
                    0,
                    ProbedProfileImage(
                        url = bestAvatar.url,
                        label = "Profile Picture (HD Enhanced from ${bestAvatar.width}x${bestAvatar.height})",
                        isCover = false,
                        width = hdW,
                        height = hdH,
                        filesizeBytes = 0L,
                        extension = "png",
                        enhanceHd = true,
                    ),
                )
            }
        }
        return deduped
    }

    suspend fun downloadDirectImage(
        imageUrl: String,
        sourceProfileUrl: String?,
        cookiesFilePath: String? = null,
        enhanceHd: Boolean = false,
        isCover: Boolean = false,
        onLog: (String) -> Unit,
    ): Result<File> = withContext(Dispatchers.IO) {
        runCatching {
            val subfolder = if (isCover) "cover_images" else "profile_pictures"
            val outDir = File(getOutputDirectory(audioOnly = false), subfolder).apply { mkdirs() }
            val safeName = (sourceProfileUrl?.let { runCatching { URI(it).path.trim('/').split('/').lastOrNull()?.trimStart('@') }.getOrNull() } ?: if (isCover) "cover" else "profile")
                .replace(Regex("[^A-Za-z0-9._-]"), "_")
                .ifBlank { if (isCover) "cover" else "profile" }
            val imgHost = runCatching { URI(imageUrl).host.orEmpty() }.getOrDefault("")
            var ext = URI(imageUrl).path.substringAfterLast('.', "").lowercase(Locale.US)
                .takeIf { it in setOf("jpg", "jpeg", "png", "webp", "gif") } ?: "jpg"

            val conn = (URL(imageUrl).openConnection() as HttpURLConnection).apply {
                requestMethod = "GET"
                instanceFollowRedirects = true
                connectTimeout = 15_000
                readTimeout = 20_000
                setRequestProperty(
                    "User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
                )
                buildCookieHeaderForHost(cookiesFilePath, imgHost)?.let { setRequestProperty("Cookie", it) }
            }
            var rawBytes = try {
                if (conn.responseCode !in 200..299) {
                    throw RuntimeException("Image download returned HTTP ${conn.responseCode}")
                }
                conn.inputStream.use { it.readBytes() }
            } finally {
                conn.disconnect()
            }

            var suffix = if (isCover) "_cover" else ""
            if (enhanceHd) {
                enhanceImageBytesToHd(rawBytes)?.let { (hdBytes, hdExt) ->
                    rawBytes = hdBytes
                    ext = hdExt
                    suffix = "${suffix}_HD"
                }
            }

            val dest = File(outDir, "${safeName}${suffix}_${System.currentTimeMillis()}.$ext")
            dest.writeBytes(rawBytes)
            scanMediaFile(dest)
            onLog("[Complete] Image saved: ${dest.name}")
            dest
        }
    }

    /**
     * Download a public or cookie-authorized profile picture into Downloads/UniversalDownloader/profile_pictures/.
     * Strictly respects platform authorization via the user's own optional cookies.txt session.
     */
    suspend fun downloadProfilePicture(
        profileInput: String,
        cookiesFilePath: String? = null,
        onLog: (String) -> Unit,
    ): Result<File> = withContext(Dispatchers.IO) {
        runCatching {
            val profileUrl = resolveProfileUrl(profileInput)
            val hasCookies = !cookiesFilePath.isNullOrBlank() && File(cookiesFilePath).exists()
            onLog(
                if (hasCookies) "[Profile] Resolving verified profile pictures using configured cookies: $profileUrl"
                else "[Profile] Resolving verified public profile pictures: $profileUrl"
            )

            val verified = inspectProfilePictures(profileUrl, cookiesFilePath)
            if (verified.isEmpty()) {
                throw RuntimeException(
                    if (hasCookies) {
                        "No valid profile picture could be resolved with your current session cookies. " +
                            "The account may be private/locked without permission, or cookies may need refreshing."
                    } else {
                        "No valid public profile picture found. For profiles your account is authorized to view, sign in via Web Login or import cookies.txt."
                    }
                )
            }

            val best = verified.firstOrNull { !it.isCover } ?: verified.first()
            downloadDirectImage(best.url, profileUrl, cookiesFilePath, enhanceHd = best.enhanceHd, isCover = false, onLog = onLog).getOrThrow()
        }
    }

    /**
     * Download a public or cookie-authorized cover/banner image into Downloads/UniversalDownloader/cover_images/.
     */
    suspend fun downloadCoverImage(
        profileInput: String,
        cookiesFilePath: String? = null,
        onLog: (String) -> Unit,
    ): Result<File> = withContext(Dispatchers.IO) {
        runCatching {
            val profileUrl = resolveProfileUrl(profileInput)
            val hasCookies = !cookiesFilePath.isNullOrBlank() && File(cookiesFilePath).exists()
            onLog(
                if (hasCookies) "[Cover] Resolving verified cover images using configured cookies: $profileUrl"
                else "[Cover] Resolving verified public cover images: $profileUrl"
            )

            val verified = inspectProfilePictures(profileUrl, cookiesFilePath)
            val bestCover = verified.firstOrNull { it.isCover }
                ?: verified.firstOrNull { it.width != null && it.height != null && it.height > 0 && (it.width.toDouble() / it.height) >= 1.35 }
                ?: throw RuntimeException(
                    if (hasCookies) {
                        "No cover or banner image was found for this profile with your current session cookies."
                    } else {
                        "No publicly exposed cover or banner image was found for this profile. Try signing in via Web Login or importing cookies.txt."
                    }
                )

            downloadDirectImage(bestCover.url, profileUrl, cookiesFilePath, enhanceHd = bestCover.enhanceHd, isCover = true, onLog = onLog).getOrThrow()
        }
    }

    /**
     * Receive a file shared by the Desktop app's LAN QR Share server (e.g. http://192.168.1.15:54321/).
     * Queries /info for filename & size, streams /download to Downloads/UniversalDownloader, and scans into MediaStore.
     */
    suspend fun receiveFromPcLan(
        rawUrl: String,
        onProgress: (Float) -> Unit,
        onLog: (String) -> Unit,
    ): Result<File> = withContext(Dispatchers.IO) {
        runCatching {
            val trimmed = rawUrl.trim().trimEnd('/')
            if (trimmed.isBlank()) throw IllegalArgumentException("Enter the Wi-Fi transfer URL shown on Desktop.")
            val baseUrl = if (trimmed.startsWith("http://", ignoreCase = true) || trimmed.startsWith("https://", ignoreCase = true)) {
                trimmed
            } else {
                "http://$trimmed"
            }

            var fileName = "pc_transfer_${System.currentTimeMillis()}"
            var expectedBytes = 0L
            val downloadEndpoint = if (baseUrl.endsWith("/download", ignoreCase = true)) {
                baseUrl
            } else {
                // Probe /info metadata from Desktop LanFileShareServer
                runCatching {
                    val infoConn = (URL("$baseUrl/info").openConnection() as HttpURLConnection).apply {
                        requestMethod = "GET"
                        connectTimeout = 8_000
                        readTimeout = 8_000
                    }
                    try {
                        if (infoConn.responseCode in 200..299) {
                            val body = infoConn.inputStream.bufferedReader().use { it.readText() }
                            val obj = JSONObject(body)
                            obj.optString("filename", "").takeIf { it.isNotBlank() }?.let { fileName = it }
                            expectedBytes = obj.optLong("size", 0L)
                        }
                    } finally {
                        infoConn.disconnect()
                    }
                }
                "$baseUrl/download"
            }

            onLog("[LAN] Connecting to PC transfer: $downloadEndpoint")
            val conn = (URL(downloadEndpoint).openConnection() as HttpURLConnection).apply {
                requestMethod = "GET"
                instanceFollowRedirects = true
                connectTimeout = 10_000
                readTimeout = 60_000
            }
            try {
                if (conn.responseCode !in 200..299) {
                    throw RuntimeException("PC transfer failed with HTTP ${conn.responseCode}. Make sure both devices are on the same Wi-Fi.")
                }
                val total = conn.contentLengthLong.takeIf { it > 0L } ?: expectedBytes
                val safeName = fileName.replace(Regex("[\\\\/:*?\"<>|]"), "_").ifBlank { "pc_transfer_${System.currentTimeMillis()}" }
                val outDir = getOutputDirectory(audioOnly = false).apply { mkdirs() }
                var dest = File(outDir, safeName)
                if (dest.exists()) {
                    val stem = dest.nameWithoutExtension
                    val ext = dest.extension.takeIf { it.isNotBlank() }?.let { ".$it" } ?: ""
                    dest = File(outDir, "${stem}_${System.currentTimeMillis()}$ext")
                }

                conn.inputStream.use { input ->
                    dest.outputStream().use { output ->
                        val buffer = ByteArray(65_536)
                        var copied = 0L
                        while (true) {
                            val read = input.read(buffer)
                            if (read <= 0) break
                            output.write(buffer, 0, read)
                            copied += read
                            if (total > 0L) {
                                onProgress(((copied * 100f) / total).coerceIn(0f, 100f))
                            }
                        }
                    }
                }
                onProgress(100f)
                scanMediaFile(dest)
                onLog("[Complete] Received from PC: ${dest.name}")
                dest
            } finally {
                conn.disconnect()
            }
        }
    }

    /**
     * Fast flat-playlist / channel inspection returning selectable entries with thumbnails,
     * durations, and estimated download sizes for the Visual Playlist Picker.
     */
    suspend fun fetchPlaylistEntries(
        rawUrl: String,
        cookiesFilePath: String? = null,
        onLog: (String) -> Unit = {},
    ): Result<Pair<String, List<com.universaldownloader.app.model.PlaylistEntry>>> = withContext(Dispatchers.IO) {
        runCatching {
            val url = normalizeUrl(rawUrl)
            val request = YoutubeDLRequest(url).apply {
                addOption("--flat-playlist")
                addOption("--dump-single-json")
                addOption("--no-warnings")
                addOption("--ignore-errors")
                addOption("--playlist-end", "100")
                if (!cookiesFilePath.isNullOrBlank() && File(cookiesFilePath).exists()) {
                    addOption("--cookies", cookiesFilePath)
                }
            }
            val response = YoutubeDL.getInstance().execute(request)
            response.err.orEmpty()
                .lineSequence()
                .map(String::trim)
                .filter { it.isNotEmpty() && !isIgnoredLine(it) }
                .forEach { onLog("[Engine] $it") }
            val stdout = response.out.orEmpty().trim()
            val jsonStart = stdout.indexOf('{')
            if (jsonStart < 0) throw RuntimeException("No playlist or channel entries returned.")
            val root = JSONObject(stdout.substring(jsonStart))
            val playlistTitle = root.optString("title", "").ifBlank { "Playlist / Channel" }
            val defaultUploader = root.optString("uploader", "").ifBlank { root.optString("channel", "") }
            val entriesArr = root.optJSONArray("entries") ?: org.json.JSONArray()

            val result = mutableListOf<com.universaldownloader.app.model.PlaylistEntry>()
            for (i in 0 until entriesArr.length()) {
                val item = entriesArr.optJSONObject(i) ?: continue
                val id = item.optString("id", "")
                val rawItemUrl = item.optString("url", "").ifBlank { item.optString("webpage_url", "") }
                val resolvedUrl = when {
                    rawItemUrl.startsWith("http://", ignoreCase = true) || rawItemUrl.startsWith("https://", ignoreCase = true) -> rawItemUrl
                    id.isNotBlank() && (url.contains("youtube.com", ignoreCase = true) || url.contains("youtu.be", ignoreCase = true)) ->
                        "https://www.youtube.com/watch?v=$id"
                    else -> rawItemUrl
                }
                if (resolvedUrl.isBlank()) continue

                val title = item.optString("title", "").ifBlank { "Video #${i + 1}" }
                val uploader = item.optString("uploader", "").ifBlank { item.optString("channel", defaultUploader) }
                val dur = item.optDouble("duration", -1.0).takeIf { !it.isNaN() && it > 0.0 }?.toLong()

                var thumb = item.optString("thumbnail", "").ifBlank { null }
                if (thumb == null) {
                    val thumbs = item.optJSONArray("thumbnails")
                    if (thumbs != null && thumbs.length() > 0) {
                        thumb = thumbs.optJSONObject(thumbs.length() - 1)?.optString("url", "")?.ifBlank { null }
                    }
                }
                if (thumb == null && id.length == 11 && resolvedUrl.contains("youtube.com", ignoreCase = true)) {
                    thumb = "https://i.ytimg.com/vi/$id/mqdefault.jpg"
                }

                var estBytes = item.optLong("filesize", 0L).takeIf { it > 0L }
                    ?: item.optLong("filesize_approx", 0L).takeIf { it > 0L }
                    ?: 0L
                if (estBytes <= 0L && dur != null && dur > 0L) {
                    estBytes = dur * 225_000L
                }

                result.add(
                    com.universaldownloader.app.model.PlaylistEntry(
                        index = i + 1,
                        id = id,
                        url = resolvedUrl,
                        title = title,
                        uploader = uploader,
                        durationSeconds = dur,
                        thumbnailUrl = thumb,
                        estimatedBytes = estBytes,
                        isSelected = true,
                    )
                )
            }
            if (result.isEmpty()) {
                throw RuntimeException("No selectable videos found in this playlist or channel URL.")
            }
            playlistTitle to result
        }
    }

    /**
     * Execute Android's bundled FFmpeg binary (from youtubedl-android:ffmpeg) with proper LD_LIBRARY_PATH.
     */
    internal fun runBundledFfmpeg(args: List<String>): Pair<Int, String> {
        val nativeLibDir = appContext.applicationInfo.nativeLibraryDir
        val pkgLibDir = File(appContext.noBackupFilesDir, "youtubedl-android/packages/ffmpeg/usr/lib")
        val candidates = listOf(
            File(nativeLibDir, "libffmpeg.so"),
            File(appContext.noBackupFilesDir, "youtubedl-android/packages/ffmpeg/usr/bin/ffmpeg"),
        )
        val ffmpegPath = candidates.firstOrNull { it.exists() && it.canExecute() }?.absolutePath ?: "ffmpeg"

        val pb = ProcessBuilder(listOf(ffmpegPath) + args).redirectErrorStream(true)
        val env = pb.environment()
        val ldParts = mutableListOf<String>()
        if (nativeLibDir.isNotBlank()) ldParts.add(nativeLibDir)
        if (pkgLibDir.exists()) ldParts.add(pkgLibDir.absolutePath)
        env["LD_LIBRARY_PATH"]?.takeIf { it.isNotBlank() }?.let { ldParts.add(it) }
        if (ldParts.isNotEmpty()) {
            env["LD_LIBRARY_PATH"] = ldParts.joinToString(File.pathSeparator)
        }

        val proc = pb.start()
        val output = proc.inputStream.bufferedReader().use { it.readText() }
        val exitCode = proc.waitFor()
        return exitCode to output
    }

    private fun probeDurationWithFfmpeg(file: File): Double {
        val (_, out) = runBundledFfmpeg(listOf("-hide_banner", "-i", file.absolutePath))
        val match = Regex("""Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)""").find(out) ?: return 0.0
        val h = match.groupValues[1].toDoubleOrNull() ?: 0.0
        val m = match.groupValues[2].toDoubleOrNull() ?: 0.0
        val s = match.groupValues[3].toDoubleOrNull() ?: 0.0
        return h * 3600.0 + m * 60.0 + s
    }

    private fun parseTimestampToSeconds(raw: String): Double {
        val cleaned = raw.trim()
        if (cleaned.isEmpty()) return 0.0
        val parts = cleaned.split(':')
        return when (parts.size) {
            3 -> (parts[0].toDoubleOrNull() ?: 0.0) * 3600.0 + (parts[1].toDoubleOrNull() ?: 0.0) * 60.0 + (parts[2].toDoubleOrNull() ?: 0.0)
            2 -> (parts[0].toDoubleOrNull() ?: 0.0) * 60.0 + (parts[1].toDoubleOrNull() ?: 0.0)
            else -> cleaned.toDoubleOrNull() ?: 0.0
        }
    }

    /**
     * Shrink a local video file to fit strictly under [targetMb] (e.g. 10 MB Discord, 16 MB WhatsApp, 25 MB Nitro).
     */
    suspend fun shrinkLocalVideo(
        uri: Uri,
        displayName: String,
        targetMb: Double,
        onLog: (String) -> Unit,
    ): Result<File> = withContext(Dispatchers.IO) {
        runCatching {
            val safeName = displayName.replace(Regex("[^A-Za-z0-9._-]"), "_").ifBlank { "video.mp4" }
            val tempIn = File(appContext.cacheDir, "shrink_in_${System.currentTimeMillis()}_$safeName")
            appContext.contentResolver.openInputStream(uri)?.use { input ->
                tempIn.outputStream().use { out -> input.copyTo(out) }
            } ?: throw IllegalArgumentException("Unable to read selected video.")

            try {
                val targetBytes = (targetMb * 1024.0 * 1024.0).toLong()
                val outDir = getOutputDirectory(audioOnly = false)
                val baseStem = safeName.substringBeforeLast('.').ifBlank { "video" }
                val dest = File(outDir, "${baseStem}_${targetMb.toInt()}MB_${System.currentTimeMillis()}.mp4")

                if (tempIn.length() <= targetBytes) {
                    tempIn.copyTo(dest, overwrite = true)
                    scanMediaFile(dest)
                    onLog("[Shrink] File is already under ${targetMb.toInt()} MB; copied cleanly.")
                    return@runCatching dest
                }

                val duration = probeDurationWithFfmpeg(tempIn)
                if (duration <= 0.0) throw RuntimeException("Could not determine video duration for bitrate calculation.")

                val availableBits = targetBytes * 8.0 * 0.94
                val totalKbps = (availableBits / duration) / 1000.0
                val audioKbps = (totalKbps * 0.15).coerceIn(32.0, 128.0).toInt()
                val videoKbps = (totalKbps - audioKbps).toInt()
                if (videoKbps < 120) {
                    throw RuntimeException("Video (${duration.toInt()}s) is too long to fit under ${targetMb.toInt()} MB without severe quality loss.")
                }

                val maxHeight = when {
                    videoKbps >= 2500 -> 1080
                    videoKbps >= 1200 -> 720
                    videoKbps >= 600 -> 480
                    else -> 360
                }
                onLog("[Shrink] Compressing (${duration.toInt()}s) -> ${videoKbps}k video / ${audioKbps}k audio (max ${maxHeight}p)...")

                val args = listOf(
                    "-y", "-hide_banner", "-loglevel", "error",
                    "-i", tempIn.absolutePath,
                    "-c:v", "libx264", "-b:v", "${videoKbps}k",
                    "-maxrate", "${(videoKbps * 1.2).toInt()}k",
                    "-bufsize", "${videoKbps * 2}k",
                    "-preset", "veryfast",
                    "-vf", "scale=-2:'min($maxHeight,ih)'",
                    "-c:a", "aac", "-b:a", "${audioKbps}k",
                    "-movflags", "+faststart",
                    dest.absolutePath,
                )
                val (code, out) = runBundledFfmpeg(args)
                if (code != 0 || !dest.exists() || dest.length() == 0L) {
                    throw RuntimeException("FFmpeg shrink failed: ${out.takeLast(300)}")
                }
                scanMediaFile(dest)
                onLog("[Complete] Shrunk video saved: ${dest.name}")
                dest
            } finally {
                tempIn.delete()
            }
        }
    }

    /**
     * Trim a local video or audio file between [startTime] and optional [endTime].
     */
    suspend fun trimLocalMedia(
        uri: Uri,
        displayName: String,
        startTime: String,
        endTime: String,
        lossless: Boolean,
        onLog: (String) -> Unit,
    ): Result<File> = withContext(Dispatchers.IO) {
        runCatching {
            val safeName = displayName.replace(Regex("[^A-Za-z0-9._-]"), "_").ifBlank { "media.mp4" }
            val ext = safeName.substringAfterLast('.', "mp4").lowercase(Locale.US)
            val tempIn = File(appContext.cacheDir, "trim_in_${System.currentTimeMillis()}_$safeName")
            appContext.contentResolver.openInputStream(uri)?.use { input ->
                tempIn.outputStream().use { out -> input.copyTo(out) }
            } ?: throw IllegalArgumentException("Unable to read selected file.")

            try {
                val startSec = parseTimestampToSeconds(startTime)
                val endSec = endTime.trim().takeIf { it.isNotEmpty() }?.let { parseTimestampToSeconds(it) }
                if (endSec != null && endSec <= startSec) {
                    throw IllegalArgumentException("End time must be greater than start time.")
                }

                val isAudio = ext in setOf("mp3", "m4a", "wav", "flac", "opus", "ogg", "aac")
                val outDir = getOutputDirectory(audioOnly = isAudio)
                val baseStem = safeName.substringBeforeLast('.').ifBlank { "clip" }
                val dest = File(outDir, "${baseStem}_trim_${System.currentTimeMillis()}.$ext")

                val args = mutableListOf(
                    "-y", "-hide_banner", "-loglevel", "error",
                    "-ss", String.format(Locale.US, "%.3f", startSec),
                    "-i", tempIn.absolutePath,
                )
                if (endSec != null) {
                    args.addAll(listOf("-t", String.format(Locale.US, "%.3f", endSec - startSec)))
                }
                if (lossless) {
                    args.addAll(listOf("-c", "copy", "-avoid_negative_ts", "make_zero"))
                } else if (isAudio) {
                    args.addAll(listOf("-c:a", "aac", "-b:a", "192k"))
                } else {
                    args.addAll(listOf("-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-c:a", "aac", "-b:a", "192k"))
                }
                args.add(dest.absolutePath)

                onLog("[Trim] Cutting clip from $startTime${if (endTime.isNotBlank()) " to $endTime" else ""}...")
                val (code, out) = runBundledFfmpeg(args)
                if (code != 0 || !dest.exists() || dest.length() == 0L) {
                    throw RuntimeException("FFmpeg trim failed: ${out.takeLast(300)}")
                }
                scanMediaFile(dest)
                onLog("[Complete] Trimmed clip saved: ${dest.name}")
                dest
            } finally {
                tempIn.delete()
            }
        }
    }

    /**
     * Separate vocals and/or karaoke instrumental stems from a local audio/video file
     * using Android's bundled FFmpeg (zero external downloads required).
     * mode: "both", "karaoke", or "vocals"
     */
    suspend fun separateStemsLocalFile(
        uri: Uri,
        displayName: String,
        mode: String = "both",
        onLog: (String) -> Unit,
    ): Result<Map<String, File>> = withContext(Dispatchers.IO) {
        runCatching {
            val safeName = displayName.replace(Regex("[^A-Za-z0-9._-]"), "_").ifBlank { "track.mp3" }
            val tempIn = File(appContext.cacheDir, "stems_in_${System.currentTimeMillis()}_$safeName")
            appContext.contentResolver.openInputStream(uri)?.use { input ->
                tempIn.outputStream().use { out -> input.copyTo(out) }
            } ?: throw IllegalArgumentException("Unable to read selected audio/video file.")

            try {
                val outDir = File(getOutputDirectory(audioOnly = true), "stems").apply { mkdirs() }
                val baseStem = safeName.substringBeforeLast('.').ifBlank { "track" }
                val ts = System.currentTimeMillis()
                val outputs = linkedMapOf<String, File>()

                if (mode == "both" || mode == "karaoke") {
                    val instDest = File(outDir, "${baseStem}_instrumental_$ts.mp3")
                    onLog("[Karaoke] Extracting instrumental track...")
                    val args = listOf(
                        "-y", "-hide_banner", "-loglevel", "error",
                        "-i", tempIn.absolutePath,
                        "-vn",
                        "-af", "pan=stereo|c0=c0-0.85*c1|c1=c1-0.85*c0,equalizer=f=350:t=q:w=1:g=-4",
                        "-c:a", "libmp3lame", "-b:a", "320k",
                        instDest.absolutePath,
                    )
                    val (code, out) = runBundledFfmpeg(args)
                    if (code == 0 && instDest.exists() && instDest.length() > 0L) {
                        scanMediaFile(instDest)
                        outputs["instrumental"] = instDest
                        onLog("[Complete] Instrumental saved: ${instDest.name}")
                    } else {
                        throw RuntimeException("Karaoke extraction failed: ${out.takeLast(250)}")
                    }
                }

                if (mode == "both" || mode == "vocals") {
                    val vocDest = File(outDir, "${baseStem}_vocals_$ts.mp3")
                    onLog("[Karaoke] Extracting isolated vocals...")
                    val args = listOf(
                        "-y", "-hide_banner", "-loglevel", "error",
                        "-i", tempIn.absolutePath,
                        "-vn",
                        "-af", "pan=mono|c0=0.5*c0+0.5*c1,highpass=f=220,lowpass=f=3800",
                        "-c:a", "libmp3lame", "-b:a", "320k",
                        vocDest.absolutePath,
                    )
                    val (code, out) = runBundledFfmpeg(args)
                    if (code == 0 && vocDest.exists() && vocDest.length() > 0L) {
                        scanMediaFile(vocDest)
                        outputs["vocals"] = vocDest
                        onLog("[Complete] Vocals saved: ${vocDest.name}")
                    } else {
                        throw RuntimeException("Vocals isolation failed: ${out.takeLast(250)}")
                    }
                }

                if (outputs.isEmpty()) {
                    throw RuntimeException("No stem files were produced.")
                }
                outputs.toMap()
            } finally {
                tempIn.delete()
            }
        }
    }

    private fun isIgnoredLine(line: String): Boolean {
        return ignoredLogPatterns.any { line.contains(it, ignoreCase = true) }
    }

    fun cleanErrorMessage(rawError: String): String {
        val lines = rawError.lines()
            .map { it.trim() }
            .filter { line ->
                line.isNotEmpty() &&
                !line.startsWith("WARNING:", ignoreCase = true) &&
                !isIgnoredLine(line)
            }
        val errorLines = lines.filter { it.startsWith("ERROR:", ignoreCase = true) }
        val primary = if (errorLines.isNotEmpty()) errorLines.joinToString("\n") else lines.joinToString("\n")
        return primary.replace(Regex("""^ERROR:\s*""", RegexOption.IGNORE_CASE), "").trim()
            .ifBlank { rawError.trim() }
    }

    fun formatDownloadError(rawError: String, platform: String): String {
        val cleaned = cleanErrorMessage(rawError)
        val lower = cleaned.lowercase(Locale.US)
        if (platform == "TIKTOK" && (lower.contains("unable to extract webpage video data") || lower.contains("unable to extract universal data"))) {
            return "$cleaned\n\nTikTok may be temporarily rate-limiting requests or requires an updated extractor.\n• Update yt-dlp engine via the 3-dot menu\n• Or use 'Web Login' / cookies.txt to authorize extraction."
        }
        if (lower.contains("confirm you are on the latest version using yt-dlp -u") || lower.contains("confirm you are on the latest version using yt-dlp-u")) {
            return "$cleaned\n\nSuggestion: Update the yt-dlp engine from the top menu to download with latest platform extractors."
        }
        return cleaned
    }

    private fun buildFormatSelector(quality: QualityOption, codec: CodecOption): String {
        val heightLimit = when (quality) {
            QualityOption.P2160 -> "[height<=2160]"
            QualityOption.P1440 -> "[height<=1440]"
            QualityOption.P1080 -> "[height<=1080]"
            QualityOption.P720 -> "[height<=720]"
            QualityOption.P480 -> "[height<=480]"
            QualityOption.P360 -> "[height<=360]"
            else -> ""
        }
        val codecFilter = when (codec) {
            CodecOption.H264 -> "[vcodec^=avc1]"
            CodecOption.VP9 -> "[vcodec^=vp9]"
            CodecOption.AV1 -> "[vcodec^=av01]"
            CodecOption.AUTO -> ""
        }
        return if (codecFilter.isNotEmpty()) {
            "bestvideo$heightLimit$codecFilter+bestaudio/bestvideo$heightLimit+bestaudio/best$heightLimit/best"
        } else {
            "bestvideo$heightLimit+bestaudio/best$heightLimit/best"
        }
    }

    private fun resolveTelemetryConfig(): Pair<String, String?>? {
        val neonUrl = System.getenv("NEON_DATABASE_URL")
            ?: System.getenv("UD_TELEMETRY_URL")
            ?: com.universaldownloader.app.BuildConfig.TELEMETRY_URL.takeIf { it.isNotBlank() }
        if (neonUrl.isNullOrBlank()) return null
        val neonKey = System.getenv("NEON_TELEMETRY_KEY")
        return neonUrl.trim() to neonKey?.trim()
    }

    private fun postNeonSql(sql: String, appVersion: String): Boolean {
        val cfg = resolveTelemetryConfig() ?: return false
        val trimmedUrl = cfg.first
        val trimmedKey = cfg.second
        val jsonPayload = org.json.JSONObject().put("query", sql).toString()

        val isDirectDsnUrl = trimmedUrl.startsWith("postgres://", ignoreCase = true) ||
            trimmedUrl.startsWith("postgresql://", ignoreCase = true)
        val targetEndpoint = if (isDirectDsnUrl) {
            val parsedUri = java.net.URI(trimmedUrl.replaceFirst("postgresql://", "https://").replaceFirst("postgres://", "https://"))
            "https://${parsedUri.host}/sql"
        } else {
            trimmedUrl
        }
        val dsnHeader = when {
            isDirectDsnUrl -> trimmedUrl
            !trimmedKey.isNullOrBlank() && (trimmedKey.startsWith("postgres://", ignoreCase = true) || trimmedKey.startsWith("postgresql://", ignoreCase = true)) -> trimmedKey
            else -> null
        }

        val conn = (URL(targetEndpoint).openConnection() as HttpURLConnection).apply {
            requestMethod = "POST"
            connectTimeout = 4000
            readTimeout = 4000
            doOutput = true
            setRequestProperty("Content-Type", "application/json")
            if (!dsnHeader.isNullOrBlank()) {
                setRequestProperty("Neon-Connection-String", dsnHeader)
            } else if (!trimmedKey.isNullOrBlank()) {
                setRequestProperty("Authorization", "Bearer $trimmedKey")
            }
            setRequestProperty("User-Agent", "UniversalDownloader-Android/$appVersion")
        }

        conn.outputStream.use { it.write(jsonPayload.toByteArray(Charsets.UTF_8)) }
        return conn.responseCode in 200..299
    }

    private fun sqlStrOrNull(value: String?, maxLen: Int = 128): String {
        val clean = value?.trim().orEmpty()
        if (clean.isEmpty()) return "NULL"
        val clipped = if (clean.length > maxLen) clean.substring(0, maxLen) else clean
        return "'${clipped.replace("'", "''")}'"
    }

    private fun detectDiskFreeBucket(): String {
        return try {
            val stat = android.os.StatFs(appContext.filesDir.absolutePath)
            val freeGb = stat.availableBytes.toDouble() / (1024.0 * 1024.0 * 1024.0)
            when {
                freeGb < 5.0 -> "<5GB"
                freeGb < 20.0 -> "5-20GB"
                freeGb < 100.0 -> "20-100GB"
                else -> "100GB+"
            }
        } catch (_: Exception) {
            "Unknown"
        }
    }

    private fun detectPowerSource(): String {
        return try {
            val ifilter = android.content.IntentFilter(android.content.Intent.ACTION_BATTERY_CHANGED)
            val batteryStatus = appContext.registerReceiver(null, ifilter)
            val status = batteryStatus?.getIntExtra(android.os.BatteryManager.EXTRA_STATUS, -1) ?: -1
            if (status == android.os.BatteryManager.BATTERY_STATUS_CHARGING ||
                status == android.os.BatteryManager.BATTERY_STATUS_FULL
            ) "AC" else "Battery"
        } catch (_: Exception) {
            "Unknown"
        }
    }

    suspend fun reportDownloadOutcome(
        installId: String,
        urlOrPlatform: String,
        succeeded: Boolean,
        feature: String? = null,
        prefsStore: com.universaldownloader.app.data.PreferencesStore? = null,
    ): Boolean = withContext(Dispatchers.IO) {
        try {
            if (prefsStore != null && !prefsStore.isTelemetryEnabled()) return@withContext false
            val extSlug = normalizeExtractorName(urlOrPlatform)
            prefsStore?.recordDownloadOutcome(extSlug, succeeded, feature)
            val escId = installId.replace("'", "''")
            val escExt = extSlug.replace("'", "''")
            val featSql = sqlStrOrNull(feature?.trim()?.lowercase(), 64)
            val sql = "SELECT record_extractor_stat('$escId'::UUID, '$escExt', ${if (succeeded) 1 else 0}, $featSql);"
            postNeonSql(sql, com.universaldownloader.app.BuildConfig.VERSION_NAME)
        } catch (_: Exception) {
            false
        }
    }

    suspend fun sendDeviceHeartbeat(
        installId: String,
        friendTag: String? = null,
        prefsStore: com.universaldownloader.app.data.PreferencesStore? = null,
    ): Boolean = withContext(Dispatchers.IO) {
        try {
            if (prefsStore != null && !prefsStore.isTelemetryEnabled()) return@withContext false
            val isGitHubActions = System.getenv("GITHUB_ACTIONS").equals("true", ignoreCase = true)
            val deviceType = "Android"
            val osName = "Android ${android.os.Build.VERSION.RELEASE} (API ${android.os.Build.VERSION.SDK_INT})"
            val rawModel = "${android.os.Build.MANUFACTURER} ${android.os.Build.MODEL}"
            val deviceModel = if (isGitHubActions) "GitHub Actions ($rawModel)" else rawModel
            val appVersion = com.universaldownloader.app.BuildConfig.VERSION_NAME

            val locale = java.util.Locale.getDefault().toLanguageTag()
            val timezone = java.util.TimeZone.getDefault().id ?: "Unknown"
            val cpuCores = Runtime.getRuntime().availableProcessors()
            val cpuArch = android.os.Build.SUPPORTED_ABIS.firstOrNull() ?: "arm64-v8a"

            val socModel = if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.S) {
                android.os.Build.SOC_MODEL.takeIf { it.isNotBlank() && !it.equals("unknown", ignoreCase = true) }
            } else null
            val cpuBrand = listOfNotNull(socModel, android.os.Build.HARDWARE.takeIf { it.isNotBlank() && !it.equals("unknown", ignoreCase = true) })
                .distinct()
                .joinToString(" / ")
                .ifBlank { null }
            val gpuModel = socModel ?: android.os.Build.BOARD.takeIf { it.isNotBlank() && !it.equals("unknown", ignoreCase = true) }

            val actManager = appContext.getSystemService(Context.ACTIVITY_SERVICE) as? android.app.ActivityManager
            val memInfo = android.app.ActivityManager.MemoryInfo()
            actManager?.getMemoryInfo(memInfo)
            val ramGb = if (memInfo.totalMem > 0) Math.round((memInfo.totalMem.toDouble() / (1024 * 1024 * 1024)) * 10.0) / 10.0 else null

            val metrics = appContext.resources.displayMetrics
            val screenRes = "${metrics.widthPixels}x${metrics.heightPixels}"

            val connMgr = appContext.getSystemService(Context.CONNECTIVITY_SERVICE) as? android.net.ConnectivityManager
            val activeNet = connMgr?.activeNetwork
            val caps = connMgr?.getNetworkCapabilities(activeNet)
            val connType = when {
                caps?.hasTransport(android.net.NetworkCapabilities.TRANSPORT_WIFI) == true -> "Wi-Fi"
                caps?.hasTransport(android.net.NetworkCapabilities.TRANSPORT_CELLULAR) == true -> "Cellular"
                caps?.hasTransport(android.net.NetworkCapabilities.TRANSPORT_ETHERNET) == true -> "Ethernet"
                activeNet != null -> "Connected"
                else -> "Offline"
            }

            val clientSurface = if (isGitHubActions) "GitHub Actions" else "Android APK"
            val effectiveFriendTag = friendTag?.takeIf { it.isNotBlank() } ?: if (isGitHubActions) "github-actions" else null
            val appLang = prefsStore?.loadLanguageCode() ?: java.util.Locale.getDefault().language
            val themePreset = "android_dark"
            val powerSource = detectPowerSource()
            val diskBucket = detectDiskFreeBucket()
            val ytDlpVer = try { getEngineVersion()?.take(32) } catch (_: Exception) { null }
            val settingsJson = prefsStore?.loadOptions()?.let { opt ->
                org.json.JSONObject().apply {
                    put("sponsorblock", opt.sponsorBlockEnabled)
                    put("auto_checksum", opt.autoChecksum)
                    put("subs", opt.embedSubs)
                    put("pause_on_battery", opt.pauseOnBattery)
                    put("only_wifi", opt.onlyWifi)
                    put("clean_filenames", opt.cleanFilenames)
                }.toString()
            }
            val downloadsOk = prefsStore?.getDownloadsOk() ?: 0
            val downloadsFailed = prefsStore?.getDownloadsFailed() ?: 0
            val extractorStatsJson = prefsStore?.getExtractorStatsJson()
            val featureFlagsCsv = prefsStore?.getFeatureFlagsCsv()

            val escId = installId.replace("'", "''")
            val escType = deviceType.replace("'", "''")
            val escOs = osName.replace("'", "''")
            val escModel = deviceModel.replace("'", "''")
            val escVer = appVersion.replace("'", "''")
            val escLocale = locale.replace("'", "''")
            val escTz = timezone.replace("'", "''")
            val escArch = cpuArch.replace("'", "''")
            val escScreen = screenRes.replace("'", "''")
            val escConn = connType.replace("'", "''")
            val escRam = if (ramGb != null) String.format(java.util.Locale.US, "%.1f", ramGb) else "NULL"
            val escFriend = if (!effectiveFriendTag.isNullOrBlank()) "'${effectiveFriendTag.replace("'", "''")}'" else "NULL"

            val sql = "SELECT record_device_heartbeat('$escId'::UUID, '$escType', '$escOs', '$escModel', '$escVer', " +
                "'$escLocale', '$escTz', $cpuCores, '$escArch', $escRam, '$escScreen', '$escConn', $escFriend, " +
                "${sqlStrOrNull(gpuModel, 128)}, ${sqlStrOrNull(cpuBrand, 128)}, ${sqlStrOrNull(clientSurface, 32)}, " +
                "${sqlStrOrNull(appLang, 16)}, ${sqlStrOrNull(themePreset, 32)}, ${sqlStrOrNull(powerSource, 16)}, " +
                "${sqlStrOrNull(diskBucket, 16)}, ${sqlStrOrNull(ytDlpVer, 32)}, NULL, " +
                "${sqlStrOrNull(settingsJson, 2048)}, $downloadsOk, $downloadsFailed, " +
                "${sqlStrOrNull(extractorStatsJson, 4096)}, ${sqlStrOrNull(featureFlagsCsv, 1024)});"

            postNeonSql(sql, appVersion)
        } catch (_: Exception) {
            false
        }
    }

    fun recordCrashBlocking(
        installId: String,
        throwable: Throwable,
        prefsStore: com.universaldownloader.app.data.PreferencesStore? = null,
    ): Boolean {
        return try {
            if (prefsStore != null && !prefsStore.isTelemetryEnabled()) return false
            val appVersion = com.universaldownloader.app.BuildConfig.VERSION_NAME
            val osName = "Android ${android.os.Build.VERSION.RELEASE} (API ${android.os.Build.VERSION.SDK_INT})"
            val errType = (throwable::class.java.simpleName.ifBlank { "Throwable" }).take(128).replace("'", "''")
            val errMsg = (throwable.message ?: throwable.toString()).take(2048).replace("'", "''")
            val trace = android.util.Log.getStackTraceString(throwable)
                .ifBlank { throwable.stackTraceToString() }
                .take(8192)
                .replace("'", "''")
            val escId = installId.replace("'", "''")
            val escVer = appVersion.replace("'", "''")
            val escOs = osName.replace("'", "''")

            val sql = "SELECT record_crash_report(" +
                "'$escId'::UUID, " +
                "'$escVer', " +
                "'Android', " +
                "'$escOs', " +
                "'$errType', " +
                "'$errMsg', " +
                "'$trace');"
            postNeonSql(sql, appVersion)
        } catch (_: Exception) {
            false
        }
    }

    fun isWifiConnected(): Boolean {
        val connMgr = appContext.getSystemService(Context.CONNECTIVITY_SERVICE) as? android.net.ConnectivityManager
        val activeNet = connMgr?.activeNetwork
        val caps = connMgr?.getNetworkCapabilities(activeNet)
        return caps?.hasTransport(android.net.NetworkCapabilities.TRANSPORT_WIFI) == true ||
               caps?.hasTransport(android.net.NetworkCapabilities.TRANSPORT_ETHERNET) == true
    }

    fun isBatteryLow(): Boolean {
        val ifilter = android.content.IntentFilter(android.content.Intent.ACTION_BATTERY_CHANGED)
        val batteryStatus = appContext.registerReceiver(null, ifilter)
        val level = batteryStatus?.getIntExtra(android.os.BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = batteryStatus?.getIntExtra(android.os.BatteryManager.EXTRA_SCALE, -1) ?: -1
        val pct = if (level >= 0 && scale > 0) (level * 100 / scale) else 100
        val status = batteryStatus?.getIntExtra(android.os.BatteryManager.EXTRA_STATUS, -1) ?: -1
        val isCharging = status == android.os.BatteryManager.BATTERY_STATUS_CHARGING ||
                         status == android.os.BatteryManager.BATTERY_STATUS_FULL
        return !isCharging && pct < 20
    }
}

data class SearchResultItem(
    val id: String,
    val url: String,
    val title: String,
    val uploader: String,
    val durationString: String?,
    val thumbnail: String?,
)
