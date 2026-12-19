package com.veloget.android.core

import android.content.ContentValues
import android.content.Context
import android.media.MediaScannerConnection
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import androidx.core.content.FileProvider
import java.io.File

data class SavedMedia(val uri: Uri, val displayName: String, val mimeType: String)

object GallerySaver {
    private val ILLEGAL_CHARS = Regex("""[\\/:*?"<>|\x00-\x1F]+""")

    fun sanitizeFileName(rawTitle: String, ext: String): String {
        val cleaned = rawTitle
            .replace(ILLEGAL_CHARS, " ")
            .replace(Regex("""\s+"""), " ")
            .trim()
            .trimEnd('.')
            .take(100)
            .ifBlank { "veloget_media" }
        val safeExt = ext.lowercase().trimStart('.').ifBlank { "mp4" }
        return "$cleaned.$safeExt"
    }

    fun mimeTypeFor(ext: String): String = when (ext.lowercase().trimStart('.')) {
        "mp4", "m4v" -> "video/mp4"
        "mkv" -> "video/x-matroska"
        "webm" -> "video/webm"
        "mov" -> "video/quicktime"
        "mp3" -> "audio/mpeg"
        "m4a" -> "audio/mp4"
        "aac" -> "audio/aac"
        "ogg", "opus" -> "audio/ogg"
        "wav" -> "audio/wav"
        "flac" -> "audio/flac"
        else -> "application/octet-stream"
    }

    fun saveToPublicStorage(context: Context, source: File, title: String, extension: String): SavedMedia {
        val ext = extension.lowercase().trimStart('.').ifBlank { source.extension.ifBlank { "mp4" } }
        val fileName = sanitizeFileName(title, ext)
        val mime = mimeTypeFor(ext)
        val isVideo = mime.startsWith("video/")
        val isAudio = mime.startsWith("audio/")

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            val resolver = context.contentResolver
            val (collection, relativeDir) = when {
                isVideo -> MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY) to
                    "${Environment.DIRECTORY_MOVIES}/VeloGet"
                isAudio -> MediaStore.Audio.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY) to
                    "${Environment.DIRECTORY_MUSIC}/VeloGet"
                else -> MediaStore.Downloads.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY) to
                    "${Environment.DIRECTORY_DOWNLOADS}/VeloGet"
            }

            val values = ContentValues().apply {
                put(MediaStore.MediaColumns.DISPLAY_NAME, fileName)
                put(MediaStore.MediaColumns.MIME_TYPE, mime)
                put(MediaStore.MediaColumns.RELATIVE_PATH, relativeDir)
                put(MediaStore.MediaColumns.IS_PENDING, 1)
            }

            val itemUri = resolver.insert(collection, values)
                ?: throw IllegalStateException("Could not create MediaStore entry for $fileName")

            try {
                resolver.openOutputStream(itemUri)?.use { out ->
                    source.inputStream().use { input ->
                        input.copyTo(out, bufferSize = 64 * 1024)
                    }
                } ?: throw IllegalStateException("Could not open output stream.")

                val ready = ContentValues().apply {
                    put(MediaStore.MediaColumns.IS_PENDING, 0)
                }
                resolver.update(itemUri, ready, null, null)
                return SavedMedia(itemUri, fileName, mime)
            } catch (e: Exception) {
                resolver.delete(itemUri, null, null)
                throw e
            }
        } else {
            @Suppress("DEPRECATION")
            val baseDir = when {
                isVideo -> Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_MOVIES)
                isAudio -> Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_MUSIC)
                else -> Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS)
            }
            val dir = File(baseDir, "VeloGet").apply { mkdirs() }
            val dest = uniqueFile(dir, fileName)
            source.copyTo(dest, overwrite = false, bufferSize = 64 * 1024)
            MediaScannerConnection.scanFile(context, arrayOf(dest.absolutePath), arrayOf(mime), null)
            val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", dest)
            return SavedMedia(uri, dest.name, mime)
        }
    }

    private fun uniqueFile(dir: File, name: String): File {
        var candidate = File(dir, name)
        if (!candidate.exists()) return candidate
        val dot = name.lastIndexOf('.')
        val stem = if (dot > 0) name.substring(0, dot) else name
        val ext = if (dot > 0) name.substring(dot) else ""
        var index = 1
        while (candidate.exists()) {
            candidate = File(dir, "$stem ($index)$ext")
            index++
        }
        return candidate
    }
}
