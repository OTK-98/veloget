package com.veloget.android.core

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.core.content.FileProvider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL

data class ReleaseUpdate(
    val tagName: String,
    val versionName: String,
    val releaseNotes: String,
    val htmlUrl: String,
    val apkUrl: String,
    val apkSizeBytes: Long
)

object AppUpdater {
    const val REPO_API_LATEST = "https://api.github.com/repos/OTK-98/veloget/releases/latest"
    const val REPO_URL = "https://github.com/OTK-98/veloget"
    const val PRIVACY_URL = "https://github.com/OTK-98/veloget/blob/main/PRIVACY.md"

    fun isNewerVersion(remote: String, current: String): Boolean {
        val rParts = parseVersionParts(remote) ?: return false
        val cParts = parseVersionParts(current) ?: return false
        val maxLen = maxOf(rParts.size, cParts.size)
        for (i in 0 until maxLen) {
            val rv = rParts.getOrElse(i) { 0 }
            val cv = cParts.getOrElse(i) { 0 }
            if (rv != cv) return rv > cv
        }
        return false
    }

    private fun parseVersionParts(raw: String): List<Int>? {
        val clean = raw.trim()
            .removePrefix("v")
            .removePrefix("V")
            .substringBefore('-')
            .substringBefore('+')
            .trim()
        if (clean.isEmpty()) return null
        val segments = clean.split('.')
        val parsed = mutableListOf<Int>()
        for (seg in segments) {
            val n = seg.toIntOrNull() ?: return null
            parsed.add(n)
        }
        return parsed
    }

    suspend fun checkLatestRelease(currentVersion: String): Result<ReleaseUpdate?> = withContext(Dispatchers.IO) {
        runCatching {
            val conn = openFollowRedirects(
                url = REPO_API_LATEST,
                accept = "application/vnd.github+json",
                userAgent = "VeloGet-Android/$currentVersion",
                timeoutMs = 12_000
            )
            try {
                if (conn.responseCode != HttpURLConnection.HTTP_OK) {
                    throw IllegalStateException("GitHub API returned HTTP ${conn.responseCode}")
                }
                val body = conn.inputStream.bufferedReader().use { it.readText() }
                val json = JSONObject(body)
                val tag = json.optString("tag_name")
                if (tag.isBlank() || !isNewerVersion(tag, currentVersion)) return@runCatching null

                val assets = json.optJSONArray("assets") ?: return@runCatching null
                var preferredUrl: String? = null
                var preferredSize = 0L
                var fallbackUrl: String? = null
                var fallbackSize = 0L
                for (i in 0 until assets.length()) {
                    val asset = assets.optJSONObject(i) ?: continue
                    val name = asset.optString("name")
                    val dlUrl = asset.optString("browser_download_url")
                    val size = asset.optLong("size", 0L)
                    if (name.equals("veloget-android.apk", ignoreCase = true) && dlUrl.startsWith("https://")) {
                        preferredUrl = dlUrl
                        preferredSize = size
                        break
                    } else if (name.endsWith(".apk", ignoreCase = true) && dlUrl.startsWith("https://") && fallbackUrl == null) {
                        fallbackUrl = dlUrl
                        fallbackSize = size
                    }
                }
                val apkUrl = preferredUrl ?: fallbackUrl ?: return@runCatching null
                val apkSize = if (preferredUrl != null) preferredSize else fallbackSize
                ReleaseUpdate(
                    tagName = tag,
                    versionName = tag.removePrefix("v").removePrefix("V"),
                    releaseNotes = json.optString("body").trim(),
                    htmlUrl = json.optString("html_url").ifBlank { "$REPO_URL/releases/latest" },
                    apkUrl = apkUrl,
                    apkSizeBytes = apkSize
                )
            } finally {
                conn.disconnect()
            }
        }
    }

    suspend fun downloadApk(
        context: Context,
        update: ReleaseUpdate,
        currentVersion: String,
        onProgress: (downloaded: Long, total: Long) -> Unit
    ): File = withContext(Dispatchers.IO) {
        val dir = File(context.cacheDir, "updates").apply { mkdirs() }
        val target = File(dir, "veloget-${update.versionName}.apk")
        val temp = File(dir, "veloget-${update.versionName}.apk.tmp")
        temp.delete()

        val conn = openFollowRedirects(
            url = update.apkUrl,
            accept = "application/vnd.android.package-archive,*/*",
            userAgent = "VeloGet-Android/$currentVersion",
            timeoutMs = 25_000
        )
        try {
            if (conn.responseCode != HttpURLConnection.HTTP_OK) {
                throw IllegalStateException("Download failed with HTTP ${conn.responseCode}")
            }
            val total = conn.contentLengthLong.takeIf { it > 0L } ?: update.apkSizeBytes
            var downloaded = 0L
            var lastEmit = 0L
            conn.inputStream.use { input ->
                temp.outputStream().use { out ->
                    val buffer = ByteArray(64 * 1024)
                    while (true) {
                        val read = input.read(buffer)
                        if (read < 0) break
                        out.write(buffer, 0, read)
                        downloaded += read
                        val now = System.currentTimeMillis()
                        if (now - lastEmit >= 120L || (total > 0L && downloaded >= total)) {
                            lastEmit = now
                            onProgress(downloaded, total)
                        }
                    }
                }
            }
            if (target.exists()) target.delete()
            if (!temp.renameTo(target)) {
                temp.copyTo(target, overwrite = true)
                temp.delete()
            }
            target
        } catch (e: Exception) {
            temp.delete()
            throw e
        } finally {
            conn.disconnect()
        }
    }

    fun installApk(context: Context, apkFile: File): Boolean {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !context.packageManager.canRequestPackageInstalls()) {
            val settingsIntent = Intent(
                Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                Uri.parse("package:${context.packageName}")
            ).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            context.startActivity(settingsIntent)
            return false
        }
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", apkFile)
        val installIntent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, "application/vnd.android.package-archive")
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        }
        context.startActivity(installIntent)
        return true
    }

    private fun openFollowRedirects(url: String, accept: String, userAgent: String, timeoutMs: Int): HttpURLConnection {
        var current = url
        repeat(6) {
            val conn = (URL(current).openConnection() as HttpURLConnection).apply {
                instanceFollowRedirects = false
                connectTimeout = timeoutMs
                readTimeout = timeoutMs
                setRequestProperty("Accept", accept)
                setRequestProperty("User-Agent", userAgent)
            }
            val code = conn.responseCode
            if (code in setOf(301, 302, 303, 307, 308)) {
                val location = conn.getHeaderField("Location")
                conn.disconnect()
                if (location.isNullOrBlank()) throw IllegalStateException("Redirect missing Location header.")
                current = URL(URL(current), location).toString()
            } else {
                return conn
            }
        }
        throw IllegalStateException("Too many redirects.")
    }
}
