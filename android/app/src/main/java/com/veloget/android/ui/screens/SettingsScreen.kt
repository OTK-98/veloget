package com.veloget.android.ui.screens

import android.content.Intent
import android.net.Uri
import android.widget.Toast
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CleaningServices
import androidx.compose.material.icons.filled.DeleteSweep
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.automirrored.filled.OpenInNew
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.SystemUpdate
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.veloget.android.BuildConfig
import com.veloget.android.core.AppUpdater
import com.veloget.android.core.DownloadRepository
import com.veloget.android.core.formatBytes
import com.veloget.android.i18n.AppStrings
import com.veloget.android.i18n.SUPPORTED_LANGUAGES
import com.veloget.android.ui.theme.VeloColors
import kotlinx.coroutines.launch
import java.io.File

@Composable
fun SettingsScreen(
    languageCode: String,
    strings: AppStrings
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()

    val availableUpdate by DownloadRepository.availableUpdate.collectAsState()
    val speedLimit by DownloadRepository.speedLimitKiB.collectAsState()
    val fragments by DownloadRepository.concurrentFragments.collectAsState()
    val defaultQuick by DownloadRepository.defaultQuickQuality.collectAsState()
    val clipboardDetect by DownloadRepository.clipboardDetect.collectAsState()
    val autoUpdateYtDlp by DownloadRepository.autoUpdateYtDlp.collectAsState()

    var checkingApp by remember { mutableStateOf(false) }
    var appStatusMsg by remember { mutableStateOf<String?>(null) }
    var downloadingApk by remember { mutableStateOf(false) }
    var apkProgress by remember { mutableFloatStateOf(0f) }
    var downloadedApk by remember { mutableStateOf<File?>(null) }

    var updatingEngine by remember { mutableStateOf(false) }
    var engineMsg by remember { mutableStateOf<String?>(null) }
    var engineVer by remember { mutableStateOf(DownloadRepository.ytDlpVersion(context) ?: "—") }

    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 16.dp),
        contentPadding = PaddingValues(top = 12.dp, bottom = 24.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        item {
            Text(
                text = strings.navSettings,
                color = VeloColors.TextPrimary,
                fontSize = 20.sp,
                fontWeight = FontWeight.Bold
            )
        }

        // 1. App Updates (GitHub Releases)
        item {
            SettingsCard(title = strings.appUpdatesSection) {
                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                    Text(
                        text = "${strings.appTitle} v${BuildConfig.VERSION_NAME}",
                        color = VeloColors.TextPrimary,
                        fontSize = 13.5.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                }
                Spacer(Modifier.height(8.dp))

                val update = availableUpdate
                if (update != null) {
                    Surface(
                        color = VeloColors.Emerald.copy(alpha = 0.1f),
                        shape = RoundedCornerShape(10.dp),
                        border = BorderStroke(1.dp, VeloColors.Emerald.copy(alpha = 0.35f)),
                        modifier = Modifier.fillMaxWidth()
                    ) {
                        Column(modifier = Modifier.padding(10.dp)) {
                            Text(
                                text = "${strings.updateAvailableTitle}: ${update.tagName}",
                                color = VeloColors.Emerald,
                                fontSize = 13.sp,
                                fontWeight = FontWeight.Bold
                            )
                            if (update.apkSizeBytes > 0L) {
                                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                    Text(
                                        text = formatBytes(update.apkSizeBytes),
                                        color = VeloColors.TextMuted,
                                        fontSize = 11.sp
                                    )
                                }
                            }
                            if (update.releaseNotes.isNotBlank()) {
                                Spacer(Modifier.height(6.dp))
                                Text(
                                    text = "${strings.releaseNotes}:",
                                    color = VeloColors.TextMuted,
                                    fontSize = 11.sp,
                                    fontWeight = FontWeight.SemiBold
                                )
                                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                    Text(
                                        text = update.releaseNotes.take(400),
                                        color = VeloColors.TextPrimary,
                                        fontSize = 11.5.sp
                                    )
                                }
                            }
                        }
                    }
                    Spacer(Modifier.height(8.dp))

                    if (downloadingApk) {
                        LinearProgressIndicator(
                            progress = { apkProgress.coerceIn(0f, 1f) },
                            color = VeloColors.Emerald,
                            trackColor = VeloColors.Card,
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(6.dp)
                                .clip(RoundedCornerShape(50))
                        )
                        Spacer(Modifier.height(4.dp))
                        Text(
                            text = "${strings.downloadingUpdate} ${(apkProgress * 100).toInt()}%",
                            color = VeloColors.Cyan,
                            fontSize = 12.sp
                        )
                    } else {
                        Button(
                            onClick = {
                                val readyFile = downloadedApk
                                if (readyFile != null && readyFile.exists()) {
                                    val started = AppUpdater.installApk(context, readyFile)
                                    if (!started) {
                                        Toast.makeText(context, strings.allowInstallPrompt, Toast.LENGTH_LONG).show()
                                    }
                                } else {
                                    downloadingApk = true
                                    apkProgress = 0f
                                    appStatusMsg = null
                                    scope.launch {
                                        runCatching {
                                            AppUpdater.downloadApk(
                                                context = context,
                                                update = update,
                                                currentVersion = BuildConfig.VERSION_NAME
                                            ) { done, total ->
                                                apkProgress = if (total > 0L) done.toFloat() / total else 0f
                                            }
                                        }.onSuccess { file ->
                                            downloadedApk = file
                                            val started = AppUpdater.installApk(context, file)
                                            if (!started) {
                                                appStatusMsg = strings.allowInstallPrompt
                                            }
                                        }.onFailure {
                                            appStatusMsg = "${strings.updateFailed} (${it.message})"
                                        }
                                        downloadingApk = false
                                    }
                                }
                            },
                            colors = ButtonDefaults.buttonColors(
                                containerColor = VeloColors.Emerald,
                                contentColor = VeloColors.OnAccent
                            ),
                            shape = RoundedCornerShape(10.dp),
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Icon(
                                if (downloadedApk != null) Icons.Default.SystemUpdate else Icons.Default.Download,
                                contentDescription = null,
                                modifier = Modifier.size(18.dp)
                            )
                            Spacer(Modifier.width(6.dp))
                            Text(
                                if (downloadedApk != null) strings.installUpdate else strings.updateNow,
                                fontWeight = FontWeight.Bold
                            )
                        }
                    }
                    Spacer(Modifier.height(6.dp))
                }

                OutlinedButton(
                    enabled = !checkingApp && !downloadingApk,
                    onClick = {
                        checkingApp = true
                        appStatusMsg = null
                        scope.launch {
                            val res = DownloadRepository.checkAppUpdate(force = true)
                            res.onSuccess { latest ->
                                appStatusMsg = if (latest == null) strings.appUpToDate else "${strings.updateAvailableTitle}: ${latest.tagName}"
                            }.onFailure {
                                appStatusMsg = "${strings.updateFailed} (${it.message})"
                            }
                            checkingApp = false
                        }
                    },
                    border = BorderStroke(1.dp, VeloColors.Border),
                    shape = RoundedCornerShape(10.dp),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    if (checkingApp) {
                        CircularProgressIndicator(color = VeloColors.Cyan, strokeWidth = 2.dp, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(8.dp))
                    } else {
                        Icon(Icons.Default.Refresh, contentDescription = null, tint = VeloColors.Cyan, modifier = Modifier.size(17.dp))
                        Spacer(Modifier.width(6.dp))
                    }
                    Text(
                        if (checkingApp) strings.checkingUpdate else strings.checkAppUpdate,
                        color = VeloColors.TextPrimary,
                        fontWeight = FontWeight.SemiBold
                    )
                }

                if (appStatusMsg != null) {
                    Spacer(Modifier.height(6.dp))
                    Text(appStatusMsg!!, color = VeloColors.Cyan, fontSize = 12.sp)
                }
            }
        }

        // 2. Media Engine (yt-dlp + FFmpeg)
        item {
            SettingsCard(title = strings.engineSection) {
                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                    Text(
                        text = "yt-dlp $engineVer · FFmpeg bundled",
                        color = VeloColors.TextPrimary,
                        fontSize = 13.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                }
                Spacer(Modifier.height(6.dp))
                ToggleRow(
                    label = strings.autoUpdateEngineLabel,
                    checked = autoUpdateYtDlp,
                    onCheckedChange = { DownloadRepository.setAutoUpdateYtDlp(it) }
                )
                Spacer(Modifier.height(8.dp))
                Button(
                    enabled = !updatingEngine,
                    onClick = {
                        updatingEngine = true
                        engineMsg = null
                        scope.launch {
                            runCatching { DownloadRepository.updateYtDlp(context) }
                                .onSuccess {
                                    engineVer = DownloadRepository.ytDlpVersion(context) ?: engineVer
                                    engineMsg = when (it) {
                                        "DONE" -> strings.engineUpdated
                                        "ALREADY_UP_TO_DATE" -> strings.engineUpToDate
                                        else -> it
                                    }
                                }
                                .onFailure {
                                    engineMsg = "${strings.engineUpdateFailed} (${it.message})"
                                }
                            updatingEngine = false
                        }
                    },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = VeloColors.Cyan,
                        contentColor = VeloColors.OnAccent
                    ),
                    shape = RoundedCornerShape(10.dp),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Icon(Icons.Default.Refresh, contentDescription = null, modifier = Modifier.size(17.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(if (updatingEngine) strings.updatingEngine else strings.updateEngine, fontWeight = FontWeight.Bold)
                }
                if (engineMsg != null) {
                    Spacer(Modifier.height(6.dp))
                    Text(engineMsg!!, color = VeloColors.Emerald, fontSize = 12.sp)
                }
            }
        }

        // 3. Download Preferences
        item {
            SettingsCard(title = strings.downloadPrefsSection) {
                Text(strings.speedLimitLabel, color = VeloColors.TextMuted, fontSize = 12.sp)
                Spacer(Modifier.height(4.dp))
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp)
                ) {
                    listOf(
                        0 to strings.unlimited,
                        500 to "500 KB/s",
                        1024 to "1 MB/s",
                        2048 to "2 MB/s",
                        5120 to "5 MB/s",
                        10240 to "10 MB/s"
                    ).forEach { (value, label) ->
                        FilterChip(
                            selected = speedLimit == value,
                            onClick = { DownloadRepository.setSpeedLimitKiB(value) },
                            label = {
                                if (value > 0) {
                                    CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                        Text(label, fontSize = 11.5.sp)
                                    }
                                } else {
                                    Text(label, fontSize = 11.5.sp)
                                }
                            },
                            colors = chipColors(),
                            border = chipBorder(speedLimit == value)
                        )
                    }
                }

                Spacer(Modifier.height(8.dp))
                Text(strings.fragmentsLabel, color = VeloColors.TextMuted, fontSize = 12.sp)
                Spacer(Modifier.height(4.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf(1, 4, 8).forEach { count ->
                        FilterChip(
                            selected = fragments == count,
                            onClick = { DownloadRepository.setConcurrentFragments(count) },
                            label = {
                                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                    Text("$count×", fontSize = 12.sp, fontWeight = FontWeight.Bold)
                                }
                            },
                            colors = chipColors(),
                            border = chipBorder(fragments == count)
                        )
                    }
                }

                Spacer(Modifier.height(8.dp))
                Text(strings.defaultQualityLabel, color = VeloColors.TextMuted, fontSize = 12.sp)
                Spacer(Modifier.height(4.dp))
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp)
                ) {
                    listOf(
                        "best-mp4" to "Best MP4",
                        "max-mp4-1080" to "1080p",
                        "max-mp4-720" to "720p",
                        "mp3" to "MP3"
                    ).forEach { (id, label) ->
                        FilterChip(
                            selected = defaultQuick == id,
                            onClick = { DownloadRepository.setDefaultQuickQuality(id) },
                            label = {
                                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                    Text(label, fontSize = 11.5.sp)
                                }
                            },
                            colors = chipColors(),
                            border = chipBorder(defaultQuick == id)
                        )
                    }
                }

                Spacer(Modifier.height(8.dp))
                ToggleRow(
                    label = strings.clipboardDetectLabel,
                    checked = clipboardDetect,
                    onCheckedChange = { DownloadRepository.setClipboardDetect(it) }
                )
            }
        }

        // 4. Language
        item {
            SettingsCard(title = strings.language) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp)
                ) {
                    SUPPORTED_LANGUAGES.forEach { lang ->
                        FilterChip(
                            selected = lang.code == languageCode,
                            onClick = { DownloadRepository.setLanguage(lang.code) },
                            label = { Text(lang.displayName, fontSize = 12.sp) },
                            colors = chipColors(),
                            border = chipBorder(lang.code == languageCode)
                        )
                    }
                }
            }
        }

        // 5. Storage & About
        item {
            SettingsCard(title = strings.storageAboutSection) {
                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                    Text(strings.storageLocation, color = VeloColors.TextMuted, fontSize = 12.sp)
                }
                Spacer(Modifier.height(8.dp))
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    OutlinedButton(
                        onClick = {
                            DownloadRepository.clearCache(context)
                            Toast.makeText(context, strings.cacheCleared, Toast.LENGTH_SHORT).show()
                        },
                        border = BorderStroke(1.dp, VeloColors.Border),
                        shape = RoundedCornerShape(10.dp),
                        modifier = Modifier.weight(1f)
                    ) {
                        Icon(Icons.Default.CleaningServices, contentDescription = null, tint = VeloColors.Cyan, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(5.dp))
                        Text(strings.clearCache, color = VeloColors.TextPrimary, fontSize = 12.sp)
                    }
                    OutlinedButton(
                        onClick = { DownloadRepository.clearFinished() },
                        border = BorderStroke(1.dp, VeloColors.Border),
                        shape = RoundedCornerShape(10.dp),
                        modifier = Modifier.weight(1f)
                    ) {
                        Icon(Icons.Default.DeleteSweep, contentDescription = null, tint = VeloColors.TextMuted, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(5.dp))
                        Text(strings.clearFinished, color = VeloColors.TextPrimary, fontSize = 12.sp)
                    }
                }
                Spacer(Modifier.height(8.dp))
                LinkRow(strings.openGithub) {
                    runCatching { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(AppUpdater.REPO_URL))) }
                }
                LinkRow(strings.privacyPolicy) {
                    runCatching { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(AppUpdater.PRIVACY_URL))) }
                }
            }
        }
    }
}

@Composable
private fun SettingsCard(title: String, content: @Composable () -> Unit) {
    Surface(
        color = VeloColors.Surface,
        shape = RoundedCornerShape(16.dp),
        border = BorderStroke(1.dp, VeloColors.Border),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(14.dp)) {
            Text(
                text = title,
                color = VeloColors.Cyan,
                fontSize = 12.sp,
                fontWeight = FontWeight.Bold,
                modifier = Modifier.padding(bottom = 8.dp)
            )
            content()
        }
    }
}

@Composable
private fun ToggleRow(label: String, checked: Boolean, onCheckedChange: (Boolean) -> Unit) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(
            text = label,
            color = VeloColors.TextPrimary,
            fontSize = 13.sp,
            modifier = Modifier.weight(1f)
        )
        Switch(
            checked = checked,
            onCheckedChange = onCheckedChange,
            colors = SwitchDefaults.colors(
                checkedThumbColor = VeloColors.OnAccent,
                checkedTrackColor = VeloColors.Emerald,
                uncheckedTrackColor = VeloColors.Card,
                uncheckedBorderColor = VeloColors.Border
            )
        )
    }
}

@Composable
private fun LinkRow(label: String, onClick: () -> Unit) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
            .padding(vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(label, color = VeloColors.TextPrimary, fontSize = 13.sp, modifier = Modifier.weight(1f))
        Icon(Icons.AutoMirrored.Filled.OpenInNew, contentDescription = null, tint = VeloColors.TextMuted, modifier = Modifier.size(16.dp))
    }
}

@Composable
private fun chipColors() = FilterChipDefaults.filterChipColors(
    selectedContainerColor = VeloColors.Emerald.copy(alpha = 0.16f),
    selectedLabelColor = VeloColors.Emerald,
    containerColor = VeloColors.Card,
    labelColor = VeloColors.TextMuted
)

@Composable
private fun chipBorder(selected: Boolean) = FilterChipDefaults.filterChipBorder(
    enabled = true,
    selected = selected,
    borderColor = VeloColors.Border,
    selectedBorderColor = VeloColors.Emerald
)
