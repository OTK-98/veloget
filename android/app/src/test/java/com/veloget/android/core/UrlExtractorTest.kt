package com.veloget.android.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class UrlExtractorTest {

    @Test
    fun extractsUrlsFromMessyShareCaptions() {
        assertEquals(
            "https://www.instagram.com/reel/DhGdxputy-S/?igsh=abc123",
            UrlExtractor.extractUrl("Check this reel! https://www.instagram.com/reel/DhGdxputy-S/?igsh=abc123!")
        )
        assertEquals(
            "https://vm.tiktok.com/ZM123456/",
            UrlExtractor.extractUrl("شاهد هذا الفيديو https://vm.tiktok.com/ZM123456/ رائع جداً")
        )
        assertEquals(
            "https://youtube.com/shorts/abcDEF12345?si=xyz",
            UrlExtractor.extractUrl("(https://youtube.com/shorts/abcDEF12345?si=xyz)")
        )
        assertNull(UrlExtractor.extractUrl("no url here"))
        assertNull(UrlExtractor.extractUrl("ftp://example.com/file.mp4"))
        assertNull(UrlExtractor.extractUrl("https://user:pass@example.com/video.mp4"))
    }

    @Test
    fun normalizesYouTubeAndTikTokUrls() {
        assertEquals(
            "https://www.youtube.com/watch?v=_8dzq4GbkYg",
            UrlExtractor.normalizeUrl("https://www.youtube.com/watch?v=_8dzq4GbkYg&list=RD_8dzq4GbkYg&start_radio=1")
        )
        assertEquals(
            "https://www.youtube.com/watch?v=abcDEF12345",
            UrlExtractor.normalizeUrl("https://youtube.com/shorts/abcDEF12345?feature=share")
        )
        assertEquals(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            UrlExtractor.normalizeUrl("https://youtu.be/dQw4w9WgXcQ?t=42")
        )
        assertEquals(
            "https://www.tiktok.com/@creator/video/7456789012345678901",
            UrlExtractor.normalizeUrl("https://www.tiktok.com/@creator/video/7456789012345678901/?is_from_webapp=1")
        )
    }

    @Test
    fun detectsPlatformsCorrectly() {
        assertEquals(Platform.YOUTUBE, UrlExtractor.detectPlatform("https://youtu.be/dQw4w9WgXcQ"))
        assertEquals(Platform.INSTAGRAM, UrlExtractor.detectPlatform("https://www.instagram.com/reel/abc/"))
        assertEquals(Platform.TIKTOK, UrlExtractor.detectPlatform("https://vm.tiktok.com/ZM123/"))
        assertEquals(Platform.X, UrlExtractor.detectPlatform("https://x.com/user/status/123"))
        assertEquals(Platform.FACEBOOK, UrlExtractor.detectPlatform("https://www.facebook.com/reel/123"))
        assertEquals(Platform.WEB, UrlExtractor.detectPlatform("https://example.com/movie.mp4"))
    }

    @Test
    fun verticalResolutionUsesSmallerDimension() {
        assertEquals(1080, displayResolution(width = 1080, height = 1920))
        assertEquals("FHD", qualityBadge(displayResolution(1080, 1920), isAudio = false))
        assertEquals(720, displayResolution(width = 720, height = 1280))
        assertEquals("HD", qualityBadge(displayResolution(720, 1280), isAudio = false))
        assertEquals(2160, displayResolution(width = 3840, height = 2160))
        assertEquals("4K", qualityBadge(displayResolution(3840, 2160), isAudio = false))
        assertEquals("MP3", qualityBadge(null, isAudio = true, container = "mp3"))
    }
}
