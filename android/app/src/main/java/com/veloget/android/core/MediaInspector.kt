package com.veloget.android.core

import android.content.Context
import android.util.Log
import com.yausername.youtubedl_android.YoutubeDL
import com.yausername.youtubedl_android.YoutubeDLRequest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.util.concurrent.ConcurrentHashMap

object MediaInspector {
    private const val CACHE_TTL_MS = 10 * 60 * 1000L

    private data class CacheEntry(val media: InspectedMedia, val createdAt: Long)
    private val cache = ConcurrentHashMap<String, CacheEntry>()

    fun quickBestOption(): MediaOption = MediaOption(
        id = "best-mp4",
        container = "mp4",
        isAudioOnly = false
    )

    fun quick1080Option(): MediaOption = MediaOption(
        id = "max-mp4-1080",
        container = "mp4",
        height = 1080,
        isAudioOnly = false
    )

    fun quick720Option(): MediaOption = MediaOption(
        id = "max-mp4-720",
        container = "mp4",
        height = 720,
        isAudioOnly = false
    )

    fun quickAudioMp3Option(): MediaOption = MediaOption(
        id = "mp3",
        container = "mp3",
        isAudioOnly = true
    )

    fun quickAudioM4aOption(): MediaOption = MediaOption(
        id = "m4a",
        container = "m4a",
        isAudioOnly = true
    )

    fun optionForPreset(presetId: String): MediaOption = when (presetId) {
        "max-mp4-1080" -> quick1080Option()
        "max-mp4-720" -> quick720Option()
        "mp3" -> quickAudioMp3Option()
        "m4a" -> quickAudioM4aOption()
        else -> quickBestOption()
    }

    fun getCached(url: String): InspectedMedia? {
        val key = UrlExtractor.normalizeUrl(url)
        val entry = cache[key] ?: return null
        return if (System.currentTimeMillis() - entry.createdAt <= CACHE_TTL_MS) {
            entry.media.copy(fromCache = true)
        } else {
            cache.remove(key)
            null
        }
    }

    fun evict(url: String) {
        cache.remove(UrlExtractor.normalizeUrl(url))
    }

    private fun shouldRetryWithUpdate(message: String?): Boolean {
        val m = message?.lowercase() ?: return false
        return m.contains("confirm you are on the latest version") ||
            m.contains("unable to extract") ||
            m.contains("403") ||
            m.contains("forbidden") ||
            m.contains("sign in")
    }

    private fun buildInspectRequest(normalized: String, youtubeFallback: Boolean = false): YoutubeDLRequest =
        YoutubeDLRequest(normalized).apply {
            addOption("--dump-single-json")
            addOption("--skip-download")
            addOption("--no-playlist")
            addOption("--no-warnings")
            addOption("--no-check-formats")
            addOption("--socket-timeout", "15")
            if (UrlExtractor.detectPlatform(normalized) == Platform.YOUTUBE) {
                if (youtubeFallback) {
                    addOption("--extractor-args", "youtube:player_client=tv,mweb,android_vr;skip=translated_subs")
                    addOption("--force-ipv4")
                } else {
                    addOption("--extractor-args", "youtube:skip=translated_subs")
                }
            }
        }

    suspend fun inspect(context: Context, url: String): InspectedMedia = withContext(Dispatchers.IO) {
        val normalized = UrlExtractor.normalizeUrl(url)
        getCached(normalized)?.let { return@withContext it }

        val response = try {
            YoutubeDL.getInstance().execute(buildInspectRequest(normalized))
        } catch (firstError: Exception) {
            Log.w("VeloGet", "First inspect failed for $normalized: ${firstError.message}")
            if (!shouldRetryWithUpdate(firstError.message)) throw firstError
            runCatching { DownloadRepository.ensureYtDlpUpToDate(context, force = true) }
            YoutubeDL.getInstance().execute(buildInspectRequest(normalized, youtubeFallback = true))
        }
        val jsonText = response.out.trim()
        if (jsonText.isBlank()) {
            throw IllegalStateException("No media information returned.")
        }

        val info = JSONObject(jsonText)
        if (info.has("entries")) {
            throw IllegalStateException("Open a single video instead of a playlist.")
        }

        val title = info.optString("title").takeIf { it.isNotBlank() } ?: "media"
        val uploader = info.optString("uploader").takeIf { it.isNotBlank() }
        val duration = info.optLong("duration", -1L).takeIf { it > 0L }
        val thumbnail = info.optString("thumbnail").takeIf { it.startsWith("http://") || it.startsWith("https://") }

        val formatsArray = info.optJSONArray("formats")
        data class RawFormat(val height: Int?, val width: Int?, val hasVideo: Boolean, val hasAudio: Boolean, val size: Long?)

        val rawFormats = buildList {
            if (formatsArray != null) {
                for (i in 0 until formatsArray.length()) {
                    val f = formatsArray.optJSONObject(i) ?: continue
                    if (f.optBoolean("has_drm", false)) continue
                    val vcodec = f.optString("vcodec").takeIf { it.isNotBlank() }
                    val acodec = f.optString("acodec").takeIf { it.isNotBlank() }
                    val ext = f.optString("ext").lowercase()
                    val h = f.optInt("height", 0).takeIf { it in 1..32768 }
                    val w = f.optInt("width", 0).takeIf { it in 1..32768 }
                    val hasVideo = (vcodec != null && vcodec != "none") || h != null ||
                        (vcodec == null && ext in setOf("mp4", "webm", "mkv", "mov", "m4v", "ts"))
                    val hasAudio = (acodec != null && acodec != "none") ||
                        (acodec == null && (hasVideo || ext in setOf("mp3", "m4a", "ogg", "opus", "wav", "flac")))
                    if (!hasVideo && !hasAudio) continue
                    val size = f.optLong("filesize", -1L).takeIf { it > 0L }
                        ?: f.optLong("filesize_approx", -1L).takeIf { it > 0L }
                    add(RawFormat(h, w, hasVideo, hasAudio, size))
                }
            } else {
                add(RawFormat(info.optInt("height", 0).takeIf { it > 0 }, info.optInt("width", 0).takeIf { it > 0 }, true, true, null))
            }
        }

        val audioRef = rawFormats.lastOrNull { it.hasAudio && !it.hasVideo }
            ?: rawFormats.lastOrNull { it.hasAudio }

        val options = mutableListOf<MediaOption>()
        rawFormats
            .filter { it.hasVideo && it.height != null }
            .groupBy { it.height!! }
            .entries
            .sortedByDescending { entry ->
                val sample = entry.value.last()
                displayResolution(sample.width, sample.height) ?: entry.key
            }
            .forEach { (height, items) ->
                val chosen = items.last()
                val est = if (chosen.hasAudio) {
                    chosen.size
                } else if (chosen.size != null && audioRef?.size != null) {
                    chosen.size + audioRef.size
                } else {
                    chosen.size
                }
                options.add(MediaOption("mp4-$height", "mp4", height, chosen.width, est, false))
                options.add(MediaOption("mkv-$height", "mkv", height, chosen.width, est, false))
            }

        if (options.isEmpty() && rawFormats.any { it.hasVideo }) {
            options.add(MediaOption("best-mp4", "mp4", isAudioOnly = false))
            options.add(MediaOption("best-mkv", "mkv", isAudioOnly = false))
        }
        if (audioRef != null || options.isNotEmpty()) {
            options.add(MediaOption("mp3", "mp3", isAudioOnly = true))
            options.add(MediaOption("m4a", "m4a", isAudioOnly = true))
        }
        if (options.isEmpty()) {
            throw IllegalStateException("No downloadable video or audio formats were found.")
        }

        val media = InspectedMedia(
            url = normalized,
            title = title,
            uploader = uploader,
            durationSeconds = duration,
            thumbnailUrl = thumbnail,
            options = options,
            fromCache = false
        )
        cache[normalized] = CacheEntry(media, System.currentTimeMillis())
        media
    }

    suspend fun inspectPlaylist(context: Context, url: String): InspectedPlaylist = withContext(Dispatchers.IO) {
        val request = YoutubeDLRequest(url.trim()).apply {
            addOption("--flat-playlist")
            addOption("--dump-single-json")
            addOption("--skip-download")
            addOption("--no-warnings")
            addOption("--socket-timeout", "20")
        }
        val response = try {
            YoutubeDL.getInstance().execute(request)
        } catch (firstError: Exception) {
            if (!shouldRetryWithUpdate(firstError.message)) throw firstError
            runCatching { DownloadRepository.ensureYtDlpUpToDate(context, force = true) }
            YoutubeDL.getInstance().execute(request)
        }

        val info = JSONObject(response.out.trim())
        val playlistTitle = info.optString("title").takeIf { it.isNotBlank() } ?: "Playlist"
        val entries = info.optJSONArray("entries")
        val items = mutableListOf<PlaylistItem>()
        if (entries != null) {
            for (i in 0 until entries.length()) {
                if (items.size >= 200) break
                val entry = entries.optJSONObject(i) ?: continue
                val title = entry.optString("title").takeIf { it.isNotBlank() } ?: "media"
                val duration = entry.optLong("duration", -1L).takeIf { it > 0L }
                var rawUrl = entry.optString("webpage_url").takeIf { it.isNotBlank() }
                    ?: entry.optString("url").takeIf { it.isNotBlank() }
                val id = entry.optString("id").takeIf { it.isNotBlank() }
                val ieKey = entry.optString("ie_key").lowercase()
                if (rawUrl == null && id != null && (ieKey.isEmpty() || ieKey.contains("youtube"))) {
                    rawUrl = "https://www.youtube.com/watch?v=$id"
                } else if (rawUrl != null && !rawUrl.startsWith("http://") && !rawUrl.startsWith("https://")) {
                    if (ieKey.isEmpty() || ieKey.contains("youtube")) {
                        rawUrl = "https://www.youtube.com/watch?v=$rawUrl"
                    }
                }
                if (rawUrl != null && (rawUrl.startsWith("http://") || rawUrl.startsWith("https://"))) {
                    items.add(PlaylistItem(url = rawUrl, title = title, durationSeconds = duration))
                }
            }
        }
        if (items.isEmpty()) {
            items.add(PlaylistItem(url = url.trim(), title = playlistTitle))
        }
        InspectedPlaylist(playlistTitle, items)
    }
}
