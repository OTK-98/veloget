package com.veloget.android.core

import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.Uri
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import com.veloget.android.MainActivity
import com.veloget.android.R
import com.veloget.android.VeloGetApp
import com.yausername.youtubedl_android.YoutubeDL
import com.yausername.youtubedl_android.YoutubeDLRequest
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import java.io.File
import java.util.concurrent.atomic.AtomicBoolean

class DownloadService : Service() {
    private val serviceScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val isProcessing = AtomicBoolean(false)

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        promoteToForeground("VeloGet", "Preparing download...", 0, indeterminate = true)
        if (isProcessing.compareAndSet(false, true)) {
            serviceScope.launch {
                try {
                    val app = application as VeloGetApp
                    val initResult = app.engineReady.await()
                    if (initResult.isFailure) {
                        val msg = initResult.exceptionOrNull()?.message ?: "Media engine failed to initialize."
                        while (true) {
                            val next = DownloadRepository.nextQueued() ?: break
                            DownloadRepository.updateTask(next.id) {
                                it.copy(status = TaskStatus.FAILED, error = msg)
                            }
                        }
                        return@launch
                    }

                    while (true) {
                        val task = DownloadRepository.nextQueued() ?: break
                        processTask(task)
                    }
                } finally {
                    isProcessing.set(false)
                    stopForeground(STOP_FOREGROUND_REMOVE)
                    stopSelf()
                }
            }
        }
        return START_NOT_STICKY
    }

    private suspend fun processTask(task: DownloadTask) {
        val workDir = File(cacheDir, "dl_${task.id}").apply {
            deleteRecursively()
            mkdirs()
        }
        try {
            DownloadRepository.updateTask(task.id) {
                it.copy(status = TaskStatus.DOWNLOADING, progress = 0f, error = null)
            }
            promoteToForeground(task.title, "Starting...", 0, indeterminate = true)

            try {
                executeDownload(task, workDir, useFallback = false)
            } catch (firstError: Exception) {
                val midState = DownloadRepository.tasks.value.firstOrNull { it.id == task.id }
                if (midState?.status == TaskStatus.CANCELLED) return
                val msg = firstError.message?.lowercase().orEmpty()
                val retryable = msg.contains("403") ||
                    msg.contains("forbidden") ||
                    msg.contains("unable to extract") ||
                    msg.contains("confirm you are on the latest version")
                if (!retryable) throw firstError

                android.util.Log.w("VeloGet", "Retrying ${task.url} after error: ${firstError.message}")
                MediaInspector.evict(task.url)
                DownloadRepository.updateTask(task.id) {
                    it.copy(status = TaskStatus.DOWNLOADING, progress = 0f, etaSeconds = 0L, statusLine = "Updating yt-dlp & retrying...")
                }
                promoteToForeground(task.title, "Updating engine & retrying...", 0, indeterminate = true)
                runCatching { DownloadRepository.ensureYtDlpUpToDate(this, force = true) }
                workDir.deleteRecursively()
                workDir.mkdirs()
                executeDownload(task, workDir, useFallback = true)
            }

            val afterExec = DownloadRepository.tasks.value.firstOrNull { it.id == task.id }
            if (afterExec?.status == TaskStatus.CANCELLED) return

            val produced = workDir.listFiles()
                ?.filter { it.isFile && !it.name.endsWith(".part") && !it.name.endsWith(".ytdl") && !it.name.endsWith(".temp") }
                ?.maxByOrNull { it.length() }
                ?: throw IllegalStateException("No output file produced.")

            DownloadRepository.updateTask(task.id) {
                it.copy(status = TaskStatus.PROCESSING, progress = 99f, etaSeconds = 0L)
            }

            val targetExt = if (task.option.isAudioOnly) task.option.container else produced.extension.ifBlank { task.option.container }
            val saved = GallerySaver.saveToPublicStorage(this, produced, task.title, targetExt)

            DownloadRepository.updateTask(task.id) {
                it.copy(
                    status = TaskStatus.COMPLETED,
                    progress = 100f,
                    etaSeconds = 0L,
                    speedText = null,
                    fileSizeBytes = produced.length(),
                    savedUri = saved.uri.toString(),
                    savedName = saved.displayName,
                    mimeType = saved.mimeType,
                    error = null
                )
            }
            notifyCompleted(task.id.hashCode(), saved.displayName, saved.uri, saved.mimeType)
        } catch (e: Exception) {
            val afterError = DownloadRepository.tasks.value.firstOrNull { it.id == task.id }
            if (afterError?.status == TaskStatus.CANCELLED) return
            val msg = (e.message ?: "Download failed.").take(260)
            android.util.Log.e("VeloGet", "Download failed for ${task.url}: $msg")
            DownloadRepository.updateTask(task.id) {
                it.copy(status = TaskStatus.FAILED, etaSeconds = 0L, error = msg)
            }
            notifyFailed(task.id.hashCode(), task.title, msg)
        } finally {
            workDir.deleteRecursively()
        }
    }

    private fun executeDownload(task: DownloadTask, workDir: File, useFallback: Boolean) {
        val request = buildRequest(task, workDir, useFallback)
        var lastNotifTime = 0L

        YoutubeDL.getInstance().execute(request, task.id) { progress, etaInSeconds, line ->
            val current = DownloadRepository.tasks.value.firstOrNull { it.id == task.id }
            if (current?.status == TaskStatus.CANCELLED) return@execute

            val isMerging = line.contains("[Merger]") ||
                line.contains("[ExtractAudio]") ||
                line.contains("[VideoRemuxer]") ||
                line.contains("[Fixup")
            val safeProgress = if (progress >= 0f) progress.coerceIn(0f, 100f) else current?.progress ?: 0f
            val safeEta = etaInSeconds.coerceAtLeast(0L)
            val parsed = parseYtDlpProgressLine(line)

            DownloadRepository.updateTask(task.id) {
                it.copy(
                    status = if (isMerging) TaskStatus.PROCESSING else TaskStatus.DOWNLOADING,
                    progress = safeProgress,
                    etaSeconds = if (isMerging) 0L else safeEta,
                    speedText = if (isMerging) null else parsed?.speed ?: it.speedText,
                    totalSizeText = parsed?.totalSize ?: it.totalSizeText,
                    statusLine = line.take(120)
                )
            }

            val now = System.currentTimeMillis()
            if (now - lastNotifTime >= 500L || isMerging) {
                lastNotifTime = now
                val pct = safeProgress.toInt()
                val speed = parsed?.speed ?: current?.speedText
                val subtitle = when {
                    isMerging -> "Processing..."
                    pct > 0 -> buildString {
                        append("$pct%")
                        if (!speed.isNullOrBlank()) append(" · $speed")
                        if (safeEta > 0L) append(" · ${formatEta(safeEta)}")
                    }
                    else -> "Downloading..."
                }
                promoteToForeground(task.title, subtitle, pct, indeterminate = pct <= 0 || isMerging)
            }
        }
    }

    private fun buildRequest(task: DownloadTask, workDir: File, useFallback: Boolean): YoutubeDLRequest {
        val option = task.option
        val selector = when {
            option.isAudioOnly -> "ba/b"
            option.id.startsWith("max-") && option.height != null ->
                "bv[height<=${option.height}]+ba/b[height<=${option.height}]/bv+ba/b"
            option.height != null ->
                "bv[height=${option.height}]+ba/b[height=${option.height}]/bv[height<=${option.height}]+ba/b"
            else -> "bv[ext=mp4]+ba[ext=m4a]/bv+ba/b"
        }

        val fragments = DownloadRepository.concurrentFragments.value
        val limitKiB = DownloadRepository.speedLimitKiB.value
        return YoutubeDLRequest(task.url).apply {
            addOption("--no-playlist")
            addOption("--no-mtime")
            addOption("--no-warnings")
            addOption("--concurrent-fragments", fragments.toString())
            addOption("--retries", "4")
            addOption("--fragment-retries", "4")
            if (limitKiB > 0) {
                addOption("--limit-rate", "${limitKiB}K")
            }
            if (useFallback && task.platform == Platform.YOUTUBE) {
                addOption("--extractor-args", "youtube:player_client=tv,mweb,android_vr")
                addOption("--force-ipv4")
            }
            addOption("-f", selector)
            if (option.isAudioOnly) {
                addOption("-x")
                addOption("--audio-format", option.container)
                addOption("--audio-quality", "0")
            } else {
                addOption("--merge-output-format", option.container)
            }
            addOption("-o", File(workDir, "media.%(ext)s").absolutePath)
        }
    }

    private fun promoteToForeground(title: String, text: String, progress: Int, indeterminate: Boolean) {
        val openIntent = PendingIntent.getActivity(
            this,
            0,
            Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val notification = NotificationCompat.Builder(this, VeloGetApp.CHANNEL_DOWNLOADS)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(title)
            .setContentText(text)
            .setContentIntent(openIntent)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setProgress(100, progress, indeterminate)
            .build()

        val fgsType = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC
        } else {
            0
        }
        ServiceCompat.startForeground(this, NOTIF_PROGRESS_ID, notification, fgsType)
    }

    private fun notifyCompleted(notifId: Int, fileName: String, uri: Uri, mimeType: String) {
        val viewIntent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, mimeType)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        }
        val pending = PendingIntent.getActivity(
            this,
            notifId,
            viewIntent,
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val notification = NotificationCompat.Builder(this, VeloGetApp.CHANNEL_COMPLETED)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(fileName)
            .setContentText("Saved to gallery")
            .setContentIntent(pending)
            .setAutoCancel(true)
            .build()
        getSystemService(NotificationManager::class.java)?.notify(notifId, notification)
    }

    private fun notifyFailed(notifId: Int, title: String, error: String) {
        val openIntent = PendingIntent.getActivity(
            this,
            notifId,
            Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val notification = NotificationCompat.Builder(this, VeloGetApp.CHANNEL_COMPLETED)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(title)
            .setContentText(error)
            .setContentIntent(openIntent)
            .setAutoCancel(true)
            .build()
        getSystemService(NotificationManager::class.java)?.notify(notifId, notification)
    }

    override fun onDestroy() {
        serviceScope.cancel()
        super.onDestroy()
    }

    companion object {
        private const val NOTIF_PROGRESS_ID = 47831
    }
}
