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
}
