package com.veloget.android.core

import java.net.URI

enum class Platform(val displayName: String) {
    YOUTUBE("YouTube"),
    INSTAGRAM("Instagram"),
    TIKTOK("TikTok"),
    X("X"),
    FACEBOOK("Facebook"),
    WEB("Web")
}

object UrlExtractor {
    private val URL_REGEX = Regex("""https?://[^\s<>"'`]+""", RegexOption.IGNORE_CASE)
    private val YT_ID_REGEX = Regex("""^[A-Za-z0-9_-]{6,20}$""")
    private val TIKTOK_VIDEO_PATH_REGEX = Regex("""^/@[^/]+/video/\d{6,}$""", RegexOption.IGNORE_CASE)
    private val TRAILING_PUNCTUATION = charArrayOf('.', ',', ';', ':', ')', ']', '}', '>', '!', '?')

    fun extractUrl(rawText: String?): String? {
        if (rawText.isNullOrBlank()) return null
        val match = URL_REGEX.find(rawText) ?: return null
        val cleaned = match.value.trimEnd(*TRAILING_PUNCTUATION)
        return runCatching {
            val uri = URI(cleaned)
            val scheme = uri.scheme?.lowercase()
            if ((scheme == "http" || scheme == "https") && !uri.host.isNullOrBlank() && uri.userInfo == null) {
                cleaned
            } else {
                null
            }
        }.getOrNull()
    }

    fun normalizeUrl(rawUrl: String): String {
        val cleaned = rawUrl.trim()
        val uri = runCatching { URI(cleaned) }.getOrNull() ?: return cleaned
        val host = uri.host?.lowercase()?.removePrefix("www.")?.removePrefix("m.") ?: return cleaned
        val path = uri.rawPath.orEmpty()

        if (host == "youtu.be") {
            val id = path.trim('/').substringBefore('/')
            if (YT_ID_REGEX.matches(id)) return "https://www.youtube.com/watch?v=$id"
        }

        if (host == "youtube.com" || host == "music.youtube.com" || host == "youtube-nocookie.com") {
            if (path.equals("/watch", ignoreCase = true)) {
                val id = readQueryParam(uri.rawQuery, "v")
                if (id != null && YT_ID_REGEX.matches(id)) {
                    return "https://www.youtube.com/watch?v=$id"
                }
            }
            if (path.startsWith("/shorts/", ignoreCase = true)) {
                val id = path.substring("/shorts/".length).trim('/').substringBefore('/')
                if (YT_ID_REGEX.matches(id)) {
                    return "https://www.youtube.com/watch?v=$id"
                }
            }
        }

        if (host == "tiktok.com") {
            val trimmedPath = path.trimEnd('/')
            if (TIKTOK_VIDEO_PATH_REGEX.matches(trimmedPath)) {
                return "https://www.tiktok.com$trimmedPath"
            }
        }

        return cleaned.substringBefore('#')
    }

    fun detectPlatform(rawUrl: String): Platform {
        val host = runCatching { URI(rawUrl.trim()).host?.lowercase() }.getOrNull().orEmpty()
        return when {
            host == "youtu.be" || host.endsWith("youtube.com") || host.endsWith("youtube-nocookie.com") -> Platform.YOUTUBE
            host.endsWith("instagram.com") -> Platform.INSTAGRAM
            host.endsWith("tiktok.com") -> Platform.TIKTOK
            host == "x.com" || host.endsWith(".x.com") || host.endsWith("twitter.com") -> Platform.X
            host.endsWith("facebook.com") || host == "fb.watch" -> Platform.FACEBOOK
            else -> Platform.WEB
        }
    }

    private fun readQueryParam(rawQuery: String?, name: String): String? {
        if (rawQuery.isNullOrBlank()) return null
        for (pair in rawQuery.split('&')) {
            val eq = pair.indexOf('=')
            if (eq > 0 && pair.substring(0, eq).equals(name, ignoreCase = true)) {
                return java.net.URLDecoder.decode(pair.substring(eq + 1), "UTF-8")
            }
        }
        return null
    }
}
