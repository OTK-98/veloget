package com.veloget.android.core

import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.net.Uri
import android.util.Log
import androidx.core.content.ContextCompat
import com.veloget.android.BuildConfig
import com.yausername.youtubedl_android.YoutubeDL
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.UUID

object DownloadRepository {
    private const val PREFS_NAME = "veloget_prefs"
    private const val KEY_LANGUAGE = "language"
    private const val KEY_PREFERRED_QUALITY = "preferred_quality"
    private const val KEY_SPEED_LIMIT = "speed_limit_kib"
    private const val KEY_FRAGMENTS = "concurrent_fragments"
    private const val KEY_DEFAULT_QUICK = "default_quick_quality"
    private const val KEY_CLIPBOARD_DETECT = "clipboard_detect"
    private const val KEY_AUTO_UPDATE_ENGINE = "auto_update_ytdlp"
    private const val KEY_LAST_YTDLP_UPDATE = "last_ytdlp_update_ms"
    private const val KEY_LAST_APP_CHECK = "last_app_update_check_ms"
    private const val UPDATE_INTERVAL_MS = 24L * 60L * 60L * 1000L
    private const val APP_CHECK_INTERVAL_MS = 6L * 60L * 60L * 1000L
    private const val TASKS_FILE = "tasks.json"

    private val updateMutex = Mutex()
    private val appCheckMutex = Mutex()
    @Volatile
    private var updatedThisSession = false

    private lateinit var appContext: Context
    private lateinit var prefs: SharedPreferences

    private val _tasks = MutableStateFlow<List<DownloadTask>>(emptyList())
    val tasks: StateFlow<List<DownloadTask>> = _tasks.asStateFlow()

    private val _language = MutableStateFlow("en")
    val language: StateFlow<String> = _language.asStateFlow()

    private val _preferredQuality = MutableStateFlow("mp4-1080")
    val preferredQuality: StateFlow<String> = _preferredQuality.asStateFlow()

    private val _speedLimitKiB = MutableStateFlow(0)
    val speedLimitKiB: StateFlow<Int> = _speedLimitKiB.asStateFlow()

    private val _concurrentFragments = MutableStateFlow(4)
    val concurrentFragments: StateFlow<Int> = _concurrentFragments.asStateFlow()

    private val _defaultQuickQuality = MutableStateFlow("best-mp4")
    val defaultQuickQuality: StateFlow<String> = _defaultQuickQuality.asStateFlow()

    private val _clipboardDetect = MutableStateFlow(true)
    val clipboardDetect: StateFlow<Boolean> = _clipboardDetect.asStateFlow()

    private val _autoUpdateYtDlp = MutableStateFlow(true)
    val autoUpdateYtDlp: StateFlow<Boolean> = _autoUpdateYtDlp.asStateFlow()

    private val _availableUpdate = MutableStateFlow<ReleaseUpdate?>(null)
    val availableUpdate: StateFlow<ReleaseUpdate?> = _availableUpdate.asStateFlow()

    fun init(context: Context) {
        if (::appContext.isInitialized) return
        appContext = context.applicationContext
        prefs = appContext.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
        _language.value = prefs.getString(KEY_LANGUAGE, "en") ?: "en"
        _preferredQuality.value = prefs.getString(KEY_PREFERRED_QUALITY, "mp4-1080") ?: "mp4-1080"
        _speedLimitKiB.value = prefs.getInt(KEY_SPEED_LIMIT, 0).coerceAtLeast(0)
        _concurrentFragments.value = prefs.getInt(KEY_FRAGMENTS, 4).coerceIn(1, 8)
        _defaultQuickQuality.value = prefs.getString(KEY_DEFAULT_QUICK, "best-mp4") ?: "best-mp4"
        _clipboardDetect.value = prefs.getBoolean(KEY_CLIPBOARD_DETECT, true)
        _autoUpdateYtDlp.value = prefs.getBoolean(KEY_AUTO_UPDATE_ENGINE, true)
        _tasks.value = loadTasks()
    }

    fun setLanguage(code: String) {
        _language.value = code
        prefs.edit().putString(KEY_LANGUAGE, code).apply()
    }

    fun setPreferredQuality(qualityId: String) {
        _preferredQuality.value = qualityId
        prefs.edit().putString(KEY_PREFERRED_QUALITY, qualityId).apply()
    }

    fun setSpeedLimitKiB(limit: Int) {
        val clamped = limit.coerceAtLeast(0)
        _speedLimitKiB.value = clamped
        prefs.edit().putInt(KEY_SPEED_LIMIT, clamped).apply()
    }

    fun setConcurrentFragments(count: Int) {
        val clamped = count.coerceIn(1, 8)
        _concurrentFragments.value = clamped
        prefs.edit().putInt(KEY_FRAGMENTS, clamped).apply()
    }

    fun setDefaultQuickQuality(preset: String) {
        _defaultQuickQuality.value = preset
        prefs.edit().putString(KEY_DEFAULT_QUICK, preset).apply()
    }

    fun setClipboardDetect(enabled: Boolean) {
        _clipboardDetect.value = enabled
        prefs.edit().putBoolean(KEY_CLIPBOARD_DETECT, enabled).apply()
    }

    fun setAutoUpdateYtDlp(enabled: Boolean) {
        _autoUpdateYtDlp.value = enabled
        prefs.edit().putBoolean(KEY_AUTO_UPDATE_ENGINE, enabled).apply()
    }

    fun enqueue(
        context: Context,
        url: String,
        title: String?,
        option: MediaOption,
        thumbnailUrl: String? = null,
        durationSeconds: Long? = null
    ): DownloadTask {
        val normalized = UrlExtractor.normalizeUrl(url)
        val platform = UrlExtractor.detectPlatform(normalized)
        val task = DownloadTask(
            id = UUID.randomUUID().toString(),
            url = normalized,
            title = title?.takeIf { it.isNotBlank() } ?: "${platform.displayName} Video",
            platform = platform,
            option = option,
            status = TaskStatus.QUEUED,
            thumbnailUrl = thumbnailUrl,
            durationSeconds = durationSeconds
        )
        synchronized(this) {
            _tasks.value = listOf(task) + _tasks.value
            saveTasks(_tasks.value)
        }
        startService(context)
        return task
    }

    fun enqueueBatch(context: Context, items: List<PlaylistItem>, option: MediaOption): Int {
        if (items.isEmpty()) return 0
        val created = items.map { item ->
            val normalized = UrlExtractor.normalizeUrl(item.url)
            val platform = UrlExtractor.detectPlatform(normalized)
            DownloadTask(
                id = UUID.randomUUID().toString(),
                url = normalized,
                title = item.title.takeIf { it.isNotBlank() } ?: "${platform.displayName} Video",
                platform = platform,
                option = option,
                status = TaskStatus.QUEUED,
                durationSeconds = item.durationSeconds
            )
        }
        synchronized(this) {
            _tasks.value = created.reversed() + _tasks.value
            saveTasks(_tasks.value)
        }
        startService(context)
        return created.size
    }

    fun updateTask(id: String, transform: (DownloadTask) -> DownloadTask) {
        synchronized(this) {
            var changed = false
            val next = _tasks.value.map { task ->
                if (task.id == id) {
                    changed = true
                    transform(task)
                } else {
                    task
                }
            }
            if (changed) {
                _tasks.value = next
                saveTasks(next)
            }
        }
    }

    fun nextQueued(): DownloadTask? {
        synchronized(this) {
            return _tasks.value.lastOrNull { it.status == TaskStatus.QUEUED }
        }
    }

    fun cancel(id: String) {
        updateTask(id) {
            if (it.status == TaskStatus.QUEUED || it.status == TaskStatus.DOWNLOADING || it.status == TaskStatus.PROCESSING) {
                it.copy(status = TaskStatus.CANCELLED, etaSeconds = 0L, speedText = null)
            } else {
                it
            }
        }
        runCatching { YoutubeDL.getInstance().destroyProcessById(id) }
    }

    fun cancelAll() {
        val activeIds = synchronized(this) {
            val ids = _tasks.value
                .filter { it.status == TaskStatus.QUEUED || it.status == TaskStatus.DOWNLOADING || it.status == TaskStatus.PROCESSING }
                .map { it.id }
            _tasks.value = _tasks.value.map {
                if (it.id in ids) it.copy(status = TaskStatus.CANCELLED, etaSeconds = 0L, speedText = null) else it
            }
            saveTasks(_tasks.value)
            ids
        }
        activeIds.forEach { runCatching { YoutubeDL.getInstance().destroyProcessById(it) } }
    }

    fun retry(context: Context, id: String) {
        updateTask(id) {
            it.copy(status = TaskStatus.QUEUED, progress = 0f, etaSeconds = 0L, speedText = null, error = null)
        }
        startService(context)
    }

    fun remove(id: String) {
        synchronized(this) {
            val target = _tasks.value.firstOrNull { it.id == id }
            if (target != null && (target.status == TaskStatus.DOWNLOADING || target.status == TaskStatus.PROCESSING)) {
                runCatching { YoutubeDL.getInstance().destroyProcessById(id) }
            }
            val next = _tasks.value.filterNot { it.id == id }
            _tasks.value = next
            saveTasks(next)
        }
    }

    fun deleteWithFile(context: Context, id: String) {
        val target = synchronized(this) { _tasks.value.firstOrNull { it.id == id } }
        target?.savedUri?.let { uriStr ->
            runCatching {
                context.contentResolver.delete(Uri.parse(uriStr), null, null)
            }.onFailure {
                Log.w("VeloGet", "Could not delete file $uriStr: ${it.message}")
            }
        }
        remove(id)
    }

    fun clearFinished() {
        synchronized(this) {
            val next = _tasks.value.filter {
                it.status == TaskStatus.QUEUED || it.status == TaskStatus.DOWNLOADING || it.status == TaskStatus.PROCESSING
            }
            _tasks.value = next
            saveTasks(next)
        }
    }

    fun clearCache(context: Context) {
        runCatching {
            context.cacheDir.listFiles()?.forEach { child ->
                if (child.name.startsWith("dl_") || child.name == "updates") {
                    child.deleteRecursively()
                }
            }
        }
    }

    fun ytDlpVersion(context: Context): String? =
        runCatching { YoutubeDL.getInstance().version(context) }.getOrNull()

    suspend fun ensureYtDlpUpToDate(context: Context, force: Boolean = false): String = withContext(Dispatchers.IO) {
        updateMutex.withLock {
            val now = System.currentTimeMillis()
            val last = prefs.getLong(KEY_LAST_YTDLP_UPDATE, 0L)
            if (!force && last > 0L && now - last < UPDATE_INTERVAL_MS) {
                return@withLock "SKIPPED"
            }
            if (force && updatedThisSession) {
                return@withLock "ALREADY_UP_TO_DATE"
            }
            val status = YoutubeDL.getInstance().updateYoutubeDL(context, YoutubeDL.UpdateChannel._NIGHTLY)
            if (status == YoutubeDL.UpdateStatus.DONE || status == YoutubeDL.UpdateStatus.ALREADY_UP_TO_DATE) {
                updatedThisSession = true
                prefs.edit().putLong(KEY_LAST_YTDLP_UPDATE, System.currentTimeMillis()).apply()
            }
            Log.i("VeloGet", "yt-dlp auto-update status=$status version=${ytDlpVersion(context)}")
            when (status) {
                YoutubeDL.UpdateStatus.DONE -> "DONE"
                YoutubeDL.UpdateStatus.ALREADY_UP_TO_DATE -> "ALREADY_UP_TO_DATE"
                else -> status?.name ?: "UNKNOWN"
            }
        }
    }

    suspend fun updateYtDlp(context: Context): String = withContext(Dispatchers.IO) {
        updateMutex.withLock {
            val status = YoutubeDL.getInstance().updateYoutubeDL(context, YoutubeDL.UpdateChannel._NIGHTLY)
            if (status == YoutubeDL.UpdateStatus.DONE || status == YoutubeDL.UpdateStatus.ALREADY_UP_TO_DATE) {
                updatedThisSession = true
                prefs.edit().putLong(KEY_LAST_YTDLP_UPDATE, System.currentTimeMillis()).apply()
            }
            Log.i("VeloGet", "yt-dlp manual update status=$status version=${ytDlpVersion(context)}")
            when (status) {
                YoutubeDL.UpdateStatus.DONE -> "DONE"
                YoutubeDL.UpdateStatus.ALREADY_UP_TO_DATE -> "ALREADY_UP_TO_DATE"
                else -> status?.name ?: "UNKNOWN"
            }
        }
    }

    suspend fun checkAppUpdate(force: Boolean = false): Result<ReleaseUpdate?> = withContext(Dispatchers.IO) {
        appCheckMutex.withLock {
            val now = System.currentTimeMillis()
            val last = prefs.getLong(KEY_LAST_APP_CHECK, 0L)
            if (!force && last > 0L && now - last < APP_CHECK_INTERVAL_MS) {
                return@withLock Result.success(_availableUpdate.value)
            }
            val res = AppUpdater.checkLatestRelease(BuildConfig.VERSION_NAME)
            res.onSuccess { update ->
                prefs.edit().putLong(KEY_LAST_APP_CHECK, System.currentTimeMillis()).apply()
                _availableUpdate.value = update
                Log.i("VeloGet", "App update check complete: latest=${update?.tagName ?: "up-to-date"}")
            }
            res
        }
    }

    private fun startService(context: Context) {
        val intent = Intent(context, DownloadService::class.java)
        ContextCompat.startForegroundService(context, intent)
    }

    private fun tasksFile(): File = File(appContext.filesDir, TASKS_FILE)

    private fun saveTasks(list: List<DownloadTask>) {
        runCatching {
            val array = JSONArray()
            for (t in list.take(150)) {
                val obj = JSONObject().apply {
                    put("id", t.id)
                    put("url", t.url)
                    put("title", t.title)
                    put("platform", t.platform.name)
                    put("status", if (t.status == TaskStatus.DOWNLOADING || t.status == TaskStatus.PROCESSING) TaskStatus.CANCELLED.name else t.status.name)
                    put("progress", t.progress.toDouble())
                    put("fileSizeBytes", t.fileSizeBytes ?: JSONObject.NULL)
                    put("thumbnailUrl", t.thumbnailUrl ?: JSONObject.NULL)
                    put("durationSeconds", t.durationSeconds ?: JSONObject.NULL)
                    put("savedUri", t.savedUri ?: JSONObject.NULL)
                    put("savedName", t.savedName ?: JSONObject.NULL)
                    put("mimeType", t.mimeType ?: JSONObject.NULL)
                    put("error", t.error ?: JSONObject.NULL)
                    put("createdAt", t.createdAt)
                    put("option", JSONObject().apply {
                        put("id", t.option.id)
                        put("container", t.option.container)
                        put("height", t.option.height ?: JSONObject.NULL)
                        put("width", t.option.width ?: JSONObject.NULL)
                        put("approximateSize", t.option.approximateSize ?: JSONObject.NULL)
                        put("isAudioOnly", t.option.isAudioOnly)
                    })
                }
                array.put(obj)
            }
            tasksFile().writeText(array.toString())
        }
    }

    private fun loadTasks(): List<DownloadTask> {
        return runCatching {
            val file = tasksFile()
            if (!file.exists()) return emptyList()
            val array = JSONArray(file.readText())
            buildList {
                for (i in 0 until array.length()) {
                    val obj = array.optJSONObject(i) ?: continue
                    val opt = obj.optJSONObject("option") ?: continue
                    val option = MediaOption(
                        id = opt.getString("id"),
                        container = opt.getString("container"),
                        height = if (opt.isNull("height")) null else opt.optInt("height"),
                        width = if (opt.isNull("width")) null else opt.optInt("width"),
                        approximateSize = if (opt.isNull("approximateSize")) null else opt.optLong("approximateSize"),
                        isAudioOnly = opt.optBoolean("isAudioOnly", false)
                    )
                    add(
                        DownloadTask(
                            id = obj.getString("id"),
                            url = obj.getString("url"),
                            title = obj.optString("title", "media"),
                            platform = runCatching { Platform.valueOf(obj.optString("platform", "WEB")) }.getOrDefault(Platform.WEB),
                            option = option,
                            status = runCatching { TaskStatus.valueOf(obj.optString("status", "FAILED")) }.getOrDefault(TaskStatus.FAILED),
                            progress = obj.optDouble("progress", 0.0).toFloat(),
                            fileSizeBytes = if (obj.isNull("fileSizeBytes")) null else obj.optLong("fileSizeBytes"),
                            thumbnailUrl = if (obj.isNull("thumbnailUrl")) null else obj.optString("thumbnailUrl"),
                            durationSeconds = if (obj.isNull("durationSeconds")) null else obj.optLong("durationSeconds"),
                            savedUri = if (obj.isNull("savedUri")) null else obj.optString("savedUri"),
                            savedName = if (obj.isNull("savedName")) null else obj.optString("savedName"),
                            mimeType = if (obj.isNull("mimeType")) null else obj.optString("mimeType"),
                            error = if (obj.isNull("error")) null else obj.optString("error"),
                            createdAt = obj.optLong("createdAt", System.currentTimeMillis())
                        )
                    )
                }
            }
        }.getOrDefault(emptyList())
    }
}
