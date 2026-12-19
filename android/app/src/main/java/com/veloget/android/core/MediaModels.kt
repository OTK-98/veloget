package com.veloget.android.core

import kotlin.math.min

enum class TaskStatus {
    QUEUED,
    DOWNLOADING,
    PROCESSING,
    COMPLETED,
    FAILED,
    CANCELLED
}

data class MediaOption(
    val id: String,
    val container: String,
    val height: Int? = null,
    val width: Int? = null,
    val approximateSize: Long? = null,
    val isAudioOnly: Boolean = false
) {
    val displayHeight: Int?
        get() = displayResolution(width, height)

    val badge: String
        get() = qualityBadge(displayHeight, isAudioOnly, container)
}

data class InspectedMedia(
    val url: String,
    val title: String,
    val uploader: String? = null,
    val durationSeconds: Long? = null,
    val thumbnailUrl: String? = null,
    val options: List<MediaOption>,
    val fromCache: Boolean = false
)

data class PlaylistItem(
    val url: String,
    val title: String,
    val durationSeconds: Long? = null
)

data class InspectedPlaylist(
    val title: String,
    val items: List<PlaylistItem>
)

data class ParsedProgress(
    val totalSize: String? = null,
    val speed: String? = null
)

data class DownloadTask(
    val id: String,
    val url: String,
    val title: String,
    val platform: Platform,
    val option: MediaOption,
    val status: TaskStatus = TaskStatus.QUEUED,
    val progress: Float = 0f,
    val etaSeconds: Long = 0L,
    val speedText: String? = null,
    val totalSizeText: String? = null,
    val fileSizeBytes: Long? = null,
    val thumbnailUrl: String? = null,
    val durationSeconds: Long? = null,
    val statusLine: String? = null,
    val savedUri: String? = null,
    val savedName: String? = null,
    val mimeType: String? = null,
    val error: String? = null,
    val createdAt: Long = System.currentTimeMillis()
)

private val SPEED_REGEX = Regex("""\bat\s+([0-9]+(?:\.[0-9]+)?\s*[KMGTP]?i?B/s)""", RegexOption.IGNORE_CASE)
private val TOTAL_SIZE_REGEX = Regex("""\bof\s+~?\s*([0-9]+(?:\.[0-9]+)?\s*[KMGTP]?i?B)""", RegexOption.IGNORE_CASE)

fun parseYtDlpProgressLine(line: String): ParsedProgress? {
    if (!line.contains("[download]")) return null
    val speed = SPEED_REGEX.find(line)?.groupValues?.get(1)?.replace(Regex("""\s+"""), "")
    val size = TOTAL_SIZE_REGEX.find(line)?.groupValues?.get(1)?.replace(Regex("""\s+"""), "")
    if (speed == null && size == null) return null
    return ParsedProgress(totalSize = size, speed = speed)
}

fun displayResolution(width: Int?, height: Int?): Int? {
    return if (width != null && width > 0 && height != null && height > 0) {
        min(width, height)
    } else {
        height?.takeIf { it > 0 }
    }
}

fun qualityBadge(displayHeight: Int?, isAudio: Boolean, container: String = "mp4"): String {
    if (isAudio) return container.uppercase()
    if (displayHeight == null || displayHeight <= 0) return "BEST"
    return when {
        displayHeight >= 2160 -> "4K"
        displayHeight >= 1440 -> "2K"
        displayHeight >= 1080 -> "FHD"
        displayHeight >= 720 -> "HD"
        else -> "SD"
    }
}

fun formatBytes(bytes: Long?): String {
    if (bytes == null || bytes <= 0L) return ""
    val mib = bytes / (1024.0 * 1024.0)
    return when {
        mib >= 1024.0 -> String.format("%.1f GiB", mib / 1024.0)
        mib >= 10.0 -> String.format("%.0f MiB", mib)
        mib >= 1.0 -> String.format("%.1f MiB", mib)
        else -> String.format("%.0f KiB", bytes / 1024.0)
    }
}

fun formatEta(seconds: Long): String {
    if (seconds <= 0L) return ""
    val h = seconds / 3600
    val m = (seconds % 3600) / 60
    val s = seconds % 60
    return if (h > 0) {
        String.format("%d:%02d:%02d", h, m, s)
    } else {
        String.format("%02d:%02d", m, s)
    }
}

fun formatDuration(seconds: Long?): String {
    if (seconds == null || seconds <= 0L) return ""
    return formatEta(seconds)
}
