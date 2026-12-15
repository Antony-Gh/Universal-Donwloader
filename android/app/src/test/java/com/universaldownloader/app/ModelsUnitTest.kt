package com.universaldownloader.app

import com.universaldownloader.app.model.LogEntry
import com.universaldownloader.app.model.LogSeverity
import com.universaldownloader.app.model.MediaMetadata
import com.universaldownloader.app.model.StreamFormat
import com.universaldownloader.app.ui.components.NetscapeCookieFormatter
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ModelsUnitTest {

    @Test
    fun mediaMetadata_formatsDurationAndViews() {
        val meta = MediaMetadata(
            url = "https://youtu.be/abc",
            platform = "YOUTUBE",
            title = "Sample",
            uploader = "Creator",
            durationSeconds = 3725L,
            thumbnailUrl = null,
            viewCount = 2_500_000L,
        )
        assertEquals("1:02:05", meta.durationFormatted)
        assertEquals("2.5M views", meta.viewCountFormatted)
    }

    @Test
    fun streamFormat_formatsResolutionAndAudioOnly() {
        val video = StreamFormat(
            formatId = "137",
            extension = "mp4",
            width = 1920,
            height = 1080,
            fps = 60,
            vcodec = "avc1.640028",
            acodec = "none",
            formatNote = "1080p60",
            filesizeBytes = 104_857_600L,
        )
        assertEquals("1920x1080 @ 60fps", video.resolutionFormatted)
        assertEquals("100.0 MB", video.filesizeFormatted)

        val audio = StreamFormat(
            formatId = "140",
            extension = "m4a",
            width = null,
            height = null,
            fps = null,
            vcodec = "none",
            acodec = "mp4a.40.2",
            formatNote = "medium",
            filesizeBytes = 3_145_728L,
        )
        assertEquals("Audio Only", audio.resolutionFormatted)
        assertEquals("3.0 MB", audio.filesizeFormatted)
    }

    @Test
    fun logEntry_classifiesSeveritiesAccurately() {
        assertEquals(LogSeverity.ERROR, LogEntry.classify("[Error] Download failed"))
        assertEquals(LogSeverity.WARNING, LogEntry.classify("[Warning] Retrying..."))
        assertEquals(LogSeverity.SUCCESS, LogEntry.classify("[Complete] Saved file"))
        assertEquals(LogSeverity.INFO, LogEntry.classify("Starting download..."))
    }

    @Test
    fun netscapeCookieFormatter_formatsValidNetscapeLines() {
        val lines = NetscapeCookieFormatter.buildNetscapeLines(
            mapOf("https://www.instagram.com" to "sessionid=abc123; csrftoken=xyz789")
        )
        assertEquals(2, lines.size)
        assertTrue(lines[0].startsWith(".instagram.com\tTRUE\t/\tTRUE\t"))
        assertTrue(lines[0].endsWith("\tsessionid\tabc123"))
        assertTrue(lines[1].endsWith("\tcsrftoken\txyz789"))
    }

    @Test
    fun appStrings_englishAndArabicArePopulated() {
        val en = com.universaldownloader.app.ui.i18n.EnglishStrings
        val ar = com.universaldownloader.app.ui.i18n.ArabicStrings

        assertTrue(en.appTitle.isNotBlank())
        assertTrue(ar.appTitle.isNotBlank())
        assertEquals("Universal Downloader", en.appTitle)
        assertEquals("المحمل الشامل", ar.appTitle)
        assertTrue(en.aboutCredits.isNotBlank())
        assertTrue(ar.aboutCredits.isNotBlank())
        assertTrue(en.subscriptionsTitle.isNotBlank())
        assertTrue(ar.subscriptionsTitle.isNotBlank())
    }

    @Test
    fun telemetryHelpers_normalizeExtractorsAndDeriveProxyPolicyUrl() {
        assertEquals(
            "youtube",
            com.universaldownloader.app.engine.DownloaderRepository.normalizeExtractorName("https://youtu.be/SECRET123")
        )
        assertEquals(
            "tiktok",
            com.universaldownloader.app.engine.DownloaderRepository.normalizeExtractorName("https://www.tiktok.com/@u/video/1")
        )
        assertEquals(
            "generic",
            com.universaldownloader.app.engine.DownloaderRepository.normalizeExtractorName("https://example.com/private/file.mp4")
        )
        assertEquals(
            "https://telemetry.anthony-gaius.me:8443/version-policy?ver=5.2.1&surface=Android+APK",
            com.universaldownloader.app.engine.AppUpdateChecker.deriveProxyPolicyUrl(
                "https://telemetry.anthony-gaius.me:8443/sql",
                "v5.2.1",
            )
        )
    }

    @Test
    fun isProfileUrl_onlyMatchesSocialProfilesAndPages() {
        val repo = com.universaldownloader.app.engine.DownloaderRepository
        assertTrue(repo.isProfileUrl("https://www.facebook.com/zuck"))
        assertTrue(repo.isProfileUrl("https://www.facebook.com/profile.php?id=1000123"))
        assertTrue(repo.isProfileUrl("https://www.facebook.com/pages/NASA/123456"))
        assertTrue(repo.isProfileUrl("https://www.instagram.com/natgeo"))
        assertTrue(repo.isProfileUrl("facebook:zuck"))

        assertFalse(repo.isProfileUrl(""))
        assertFalse(repo.isProfileUrl("https://www.youtube.com/watch?v=dQw4w9WgXcQ"))
        assertFalse(repo.isProfileUrl("https://www.facebook.com/reel/123456"))
        assertFalse(repo.isProfileUrl("https://www.facebook.com/watch/?v=123"))
        assertFalse(repo.isProfileUrl("https://www.instagram.com/p/ABC123/"))
        assertFalse(repo.isProfileUrl("https://example.com/profile/file.mp4"))
    }

    @Test
    fun estimateSize_bestQualityUsesHighestVideoPlusAudioAndTbrFallback() {
        val formats = listOf(
            StreamFormat("251", "webm", null, null, null, "none", "opus", "audio", 8_000_000L),
            StreamFormat("18", "mp4", 640, 360, 30, "avc1", "mp4a", "360p", 12_000_000L),
            StreamFormat("313", "webm", 3840, 2160, 60, "vp9", "none", "2160p60", 100_000_000L),
        )
        val meta = MediaMetadata(
            url = "https://youtu.be/abc",
            platform = "YOUTUBE",
            title = "4K Sample",
            uploader = "Creator",
            durationSeconds = 120L,
            thumbnailUrl = null,
            viewCount = null,
            formats = formats,
        )
        val bestEst = meta.estimateSize(com.universaldownloader.app.model.QualityOption.BEST)
        // 100,000,000 + 8,000,000 = 108,000,000 bytes = 103.0 MB
        assertEquals("~ 103.0 MB", bestEst)

        // When highest 2160p video lacks filesizeBytes & tbrKbps, fallback uses 2160p bitrate (not audio size)
        val hlsMeta = meta.copy(
            durationSeconds = 10L,
            formats = listOf(
                StreamFormat("251", "webm", null, null, null, "none", "opus", "audio", 1_000_000L),
                StreamFormat("hls-4k", "mp4", 3840, 2160, 60, "avc1", "none", "4K", null),
            ),
        )
        // 10s * 2,500,000 B/s = 25,000,000 B = 23.8 MB
        assertEquals("~ 23.8 MB", hlsMeta.estimateSize(com.universaldownloader.app.model.QualityOption.BEST))
    }

    @Test
    fun clipClockHelpers_formatAndParseTimestampsCleanly() {
        val vm = com.universaldownloader.app.viewmodel.MainViewModel
        assertEquals("01:25", vm.formatClipClock(85L))
        assertEquals("01:02:03", vm.formatClipClock(3723L))
        assertEquals(85L, vm.parseClipClockSeconds("01:25"))
        assertEquals(3723L, vm.parseClipClockSeconds("01:02:03"))
        assertEquals(45L, vm.parseClipClockSeconds("45"))
        assertEquals(null, vm.parseClipClockSeconds("invalid"))
    }

    @Test
    fun clipPreviewQualityHelpers_filterStoryboardsAndSelectMatchingStreams() {
        val vm = com.universaldownloader.app.viewmodel.MainViewModel
        val formats = listOf(
            StreamFormat("sb0", "mhtml", 320, 180, null, "images", "none", "storyboard", null, directUrl = "https://i.ytimg.com/sb.mhtml"),
            StreamFormat("18", "mp4", 640, 360, 30, "avc1", "mp4a", "360p", null, directUrl = "https://rr.googlevideo.com/360.mp4"),
            StreamFormat("136", "mp4", 1280, 720, 30, "avc1", "none", "720p", null, directUrl = "https://rr.googlevideo.com/720-dash.mp4"),
            StreamFormat("311", "mp4", 1280, 720, 60, "avc1", "none", "720p60", null, directUrl = "https://manifest.googlevideo.com/api/manifest/hls_playlist/720.m3u8"),
            StreamFormat("299", "mp4", 1920, 1080, 60, "avc1", "none", "1080p60", null, directUrl = "https://rr.googlevideo.com/1080-dash.mp4"),
        )
        assertEquals(listOf("Auto", "1080p", "720p", "360p"), vm.availableClipPreviewQualities(formats))
        assertEquals("https://rr.googlevideo.com/360.mp4", vm.selectBestClipPreviewStreamUrl(formats, "Auto"))
        assertEquals(
            "https://manifest.googlevideo.com/api/manifest/hls_playlist/720.m3u8",
            vm.selectBestClipPreviewStreamUrl(formats, "720p"),
        )
        // VideoView needs audio-capable muxed/HLS streams first, so 1080p picks closest audio-capable stream (720.m3u8) over silent 1080-dash.mp4
        assertEquals(
            "https://manifest.googlevideo.com/api/manifest/hls_playlist/720.m3u8",
            vm.selectBestClipPreviewStreamUrl(formats, "1080p"),
        )
        // When only video-only streams exist, 1080p falls back to the exact matching height
        val dashOnly = formats.filter { it.acodec == "none" && !it.directUrl.orEmpty().contains(".m3u8") }
        assertEquals("https://rr.googlevideo.com/1080-dash.mp4", vm.selectBestClipPreviewStreamUrl(dashOnly, "1080p"))
        assertEquals(
            listOf("Auto", "1080p", "720p", "480p", "360p"),
            vm.availableClipPreviewQualities(emptyList()),
        )

        // ExoPlayer MergingMediaSource paired A/V selection for video-only DASH + Opus/AAC audio
        val pairedFormats = formats + listOf(
            StreamFormat("251", "webm", null, null, null, "none", "opus", "audio", null, tbrKbps = 128.0, directUrl = "https://rr.googlevideo.com/251.webm"),
            StreamFormat("140", "m4a", null, null, null, "none", "mp4a", "audio", null, tbrKbps = 128.0, directUrl = "https://rr.googlevideo.com/140.m4a"),
        )
        val autoStreams = vm.selectClipPreviewStreams(pairedFormats, "Auto")
        assertEquals("https://rr.googlevideo.com/360.mp4", autoStreams.videoUrl)
        assertEquals(null, autoStreams.audioUrl)

        val hlsStreams = vm.selectClipPreviewStreams(pairedFormats, "720p")
        assertEquals("https://manifest.googlevideo.com/api/manifest/hls_playlist/720.m3u8", hlsStreams.videoUrl)
        assertEquals(null, hlsStreams.audioUrl)

        val fhdPaired = vm.selectClipPreviewStreams(pairedFormats, "1080p")
        assertEquals("https://rr.googlevideo.com/1080-dash.mp4", fhdPaired.videoUrl)
        assertEquals("https://rr.googlevideo.com/251.webm", fhdPaired.audioUrl)

        // Empty list returns empty pair without crashing
        val emptyStreams = vm.selectClipPreviewStreams(emptyList(), "720p")
        assertEquals(null, emptyStreams.videoUrl)
        assertEquals(null, emptyStreams.audioUrl)
    }

    @Test
    fun mediaMetadata_supportedQualitiesCodecsProfileModeAndAudioFallback() {
        val portraitFormats = listOf(
            StreamFormat("v1", "mp4", 1080, 1920, 30, "avc1.640028", "none", "1080p", 10_000_000L),
            StreamFormat("v2", "webm", 720, 1280, 30, "vp09.00", "none", "720p", 5_000_000L),
            StreamFormat("v3", "mp4", 480, 854, 30, "av01.0", "none", "480p", 2_500_000L),
            StreamFormat("a1", "m4a", null, null, null, "none", "mp4a.40.2", "audio", 1_000_000L),
        )
        val meta = MediaMetadata(
            url = "https://www.tiktok.com/@u/video/1",
            platform = "TIKTOK",
            title = "Portrait Reel",
            uploader = "Creator",
            durationSeconds = 30L,
            thumbnailUrl = null,
            viewCount = 1_500L,
            formats = portraitFormats,
        )
        assertFalse(meta.isProfileMode)
        assertTrue(meta.hasVideoStreams)
        assertTrue(meta.hasAudioStreams)
        assertEquals("1.5K views", meta.viewCountFormatted)
        assertEquals("0:30", meta.durationFormatted)

        val qualities = meta.getSupportedQualities()
        assertEquals(
            listOf(
                com.universaldownloader.app.model.QualityOption.BEST,
                com.universaldownloader.app.model.QualityOption.P1080,
                com.universaldownloader.app.model.QualityOption.P720,
                com.universaldownloader.app.model.QualityOption.P480,
                com.universaldownloader.app.model.QualityOption.P360,
                com.universaldownloader.app.model.QualityOption.AUDIO_MP3,
            ),
            qualities,
        )
        val codecs = meta.getSupportedCodecs()
        assertEquals(
            listOf(
                com.universaldownloader.app.model.CodecOption.AUTO,
                com.universaldownloader.app.model.CodecOption.H264,
                com.universaldownloader.app.model.CodecOption.VP9,
                com.universaldownloader.app.model.CodecOption.AV1,
            ),
            codecs,
        )
        // Portrait 720x1280 matches 720p stream cleanly via effectiveHeight (5 MB + 1 MB = 6 MB = ~ 5.7 MB)
        assertEquals("~ 5.7 MB", meta.estimateSize(com.universaldownloader.app.model.QualityOption.P720))
        // Portrait 1080x1920 without file size uses 1080p bitrate (30s * 562_500 = 16,875,000 B = ~ 16.1 MB), not inflated 2K bitrate
        val portraitBitrateMeta = meta.copy(
            formats = listOf(StreamFormat("p1080", "mp4", 1080, 1920, 30, "avc1", "mp4a", "1080p", null)),
        )
        assertEquals("~ 16.1 MB", portraitBitrateMeta.estimateSize(com.universaldownloader.app.model.QualityOption.BEST))
        // Landscape 1280x720 also matches exact stream (5 MB) + audio (1 MB) = 6 MB (~ 5.7 MB)
        val landscapeMeta = meta.copy(
            formats = listOf(
                StreamFormat("l2", "mp4", 1280, 720, 30, "avc1", "none", "720p", 5_000_000L),
                StreamFormat("a1", "m4a", null, null, null, "none", "mp4a.40.2", "audio", 1_000_000L),
            ),
        )
        assertEquals("~ 5.7 MB", landscapeMeta.estimateSize(com.universaldownloader.app.model.QualityOption.P720))
        // Deep-link format hint extraction (#mp3 / #mp4)
        val hintAudio = com.universaldownloader.app.engine.DownloaderRepository.extractFormatHint("https://youtu.be/dQw4w9WgXcQ#mp3")
        assertEquals("https://youtu.be/dQw4w9WgXcQ", hintAudio.first)
        assertEquals("mp3", hintAudio.second)
        // Audio estimation picks audio-only size (1,000,000 B = 976.6 KB)
        assertEquals("976.6 KB", meta.estimateSize(com.universaldownloader.app.model.QualityOption.AUDIO_MP3))

        // Image-only metadata triggers profile mode (vcodec == "image")
        val imgFmt = StreamFormat("img", "jpg", 1080, 1080, null, "image", "none", "avatar", null)
        assertEquals("1080x1080", imgFmt.resolutionFormatted)
        assertEquals("Image • avatar", imgFmt.codecSummary)
        val profileMeta = meta.copy(formats = listOf(imgFmt))
        assertTrue(profileMeta.isProfileMode)
        assertEquals(emptyList<com.universaldownloader.app.model.QualityOption>(), profileMeta.getSupportedQualities())
        assertEquals(null, profileMeta.estimateSize(com.universaldownloader.app.model.QualityOption.BEST))
    }

    @Test
    fun playlistSubscriptionAndQueueModels_formatFieldsProperly() {
        val item = com.universaldownloader.app.model.PlaylistEntry(
            index = 1,
            id = "v1",
            url = "https://youtu.be/v1",
            title = "Track 1",
            uploader = "Ch",
            durationSeconds = 95L,
            thumbnailUrl = null,
            estimatedBytes = 2L * 1024 * 1024 * 1024,
        )
        assertEquals("1:35", item.durationFormatted)
        assertEquals("~2.00 GB", item.estimatedSizeFormatted)

        val neverSub = com.universaldownloader.app.model.SubscriptionEntry(
            url = "https://youtube.com/@demo",
            label = "",
            audioOnly = true,
            maxDownloads = 10,
        )
        assertEquals("https://youtube.com/@demo", neverSub.displayTitle)
        assertEquals("Audio (MP3) • Max 10 videos", neverSub.preferenceSummary)
        assertEquals("Never synced", neverSub.lastSyncedSummary)

        val syncedSub = neverSub.copy(label = "Demo Channel", lastSyncedAt = 1_700_000_000_000L)
        assertEquals("Demo Channel", syncedSub.displayTitle)
        assertTrue(syncedSub.lastSyncedSummary.startsWith("Synced: "))

        val qItem = com.universaldownloader.app.model.QueueItem(
            id = "q1",
            url = "https://example.com/v",
            title = "Video",
            options = com.universaldownloader.app.model.DownloadOptions(),
        )
        assertEquals(com.universaldownloader.app.model.QueueItemStatus.QUEUED, qItem.status)
    }

    @Test
    fun appStrings_everyStringFieldNonBlankInEnglishAndArabic() {
        val en = com.universaldownloader.app.ui.i18n.EnglishStrings
        val ar = com.universaldownloader.app.ui.i18n.ArabicStrings
        val stringFields = com.universaldownloader.app.ui.i18n.AppStrings::class.java.declaredFields
            .filter { it.type == String::class.java }
        assertTrue(stringFields.size >= 50)
        for (field in stringFields) {
            field.isAccessible = true
            val enVal = field.get(en) as? String
            val arVal = field.get(ar) as? String
            assertTrue("English field '${field.name}' must be non-blank", !enVal.isNullOrBlank())
            assertTrue("Arabic field '${field.name}' must be non-blank", !arVal.isNullOrBlank())
        }
    }
}
