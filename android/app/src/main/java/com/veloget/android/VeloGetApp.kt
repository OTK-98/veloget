package com.veloget.android

import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import android.os.Build
import com.veloget.android.core.DownloadRepository
import com.yausername.ffmpeg.FFmpeg
import com.yausername.youtubedl_android.YoutubeDL
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch

class VeloGetApp : Application() {

    val engineReady = CompletableDeferred<Result<Unit>>()
    private val appScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    override fun onCreate() {
        super.onCreate()
        DownloadRepository.init(this)
        createNotificationChannels()
        appScope.launch {
            val result = runCatching {
                YoutubeDL.getInstance().init(this@VeloGetApp)
                FFmpeg.getInstance().init(this@VeloGetApp)
            }
            engineReady.complete(result)
            if (result.isSuccess && DownloadRepository.autoUpdateYtDlp.value) {
                runCatching { DownloadRepository.ensureYtDlpUpToDate(this@VeloGetApp) }
                    .onFailure { android.util.Log.w("VeloGet", "Background yt-dlp update failed: ${it.message}") }
            }
            runCatching { DownloadRepository.checkAppUpdate(force = false) }
                .onFailure { android.util.Log.w("VeloGet", "Background app update check failed: ${it.message}") }
        }
    }

    private fun createNotificationChannels() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return
        val manager = getSystemService(NotificationManager::class.java) ?: return
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_DOWNLOADS,
                "Downloads",
                NotificationManager.IMPORTANCE_LOW
            ).apply {
                description = "Active download progress"
                setShowBadge(false)
            }
        )
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_COMPLETED,
                "Completed Downloads",
                NotificationManager.IMPORTANCE_DEFAULT
            ).apply {
                description = "Notifications when downloads finish or fail"
            }
        )
    }

    companion object {
        const val CHANNEL_DOWNLOADS = "veloget_downloads"
        const val CHANNEL_COMPLETED = "veloget_completed"
    }
}
