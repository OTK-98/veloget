package com.veloget.android.ui.screens

import android.content.ClipboardManager
import android.widget.Toast
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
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
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Bolt
import androidx.compose.material.icons.filled.ContentPaste
import androidx.compose.material.icons.filled.Language
import androidx.compose.material.icons.filled.Link
import androidx.compose.material.icons.filled.SystemUpdate
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.veloget.android.R
import com.veloget.android.core.DownloadRepository
import com.veloget.android.core.DownloadTask
import com.veloget.android.core.MediaInspector
import com.veloget.android.core.ReleaseUpdate
import com.veloget.android.core.TaskStatus
import com.veloget.android.core.UrlExtractor
import com.veloget.android.core.formatBytes
import com.veloget.android.i18n.AppStrings
import com.veloget.android.i18n.SUPPORTED_LANGUAGES
import com.veloget.android.ui.components.TaskCard
import com.veloget.android.ui.theme.VeloColors

@Composable
fun HomeScreen(
    languageCode: String,
    strings: AppStrings,
    tasks: List<DownloadTask>,
    defaultQuickQuality: String,
    clipboardDetect: Boolean,
    availableUpdate: ReleaseUpdate?,
    onInspectUrl: (String) -> Unit,
    onOpenTask: (DownloadTask) -> Unit,
    onMoreTask: (DownloadTask) -> Unit,
    onViewAllDownloads: () -> Unit,
    onOpenSettingsForUpdate: () -> Unit
) {
    val context = LocalContext.current
    val clipboardManager = remember { context.getSystemService(ClipboardManager::class.java) }

    var urlText by remember { mutableStateOf("") }
    var detectedClipUrl by remember { mutableStateOf<String?>(null) }
    var showLangMenu by remember { mutableStateOf(false) }

    LaunchedEffect(clipboardDetect) {
        if (!clipboardDetect) {
            detectedClipUrl = null
            return@LaunchedEffect
        }
        val clip = runCatching {
            clipboardManager?.primaryClip?.getItemAt(0)?.coerceToText(context)?.toString()
        }.getOrNull()
        val found = UrlExtractor.extractUrl(clip)
        detectedClipUrl = if (found != null && found != urlText) found else null
    }

    val activeCount = remember(tasks) {
        tasks.count { it.status == TaskStatus.QUEUED || it.status == TaskStatus.DOWNLOADING || it.status == TaskStatus.PROCESSING }
    }
    val completedCount = remember(tasks) { tasks.count { it.status == TaskStatus.COMPLETED } }
    val savedBytes = remember(tasks) {
        tasks.filter { it.status == TaskStatus.COMPLETED }.sumOf { it.fileSizeBytes ?: 0L }
    }
    val detectedPlatform = remember(urlText) {
        UrlExtractor.extractUrl(urlText)?.let { UrlExtractor.detectPlatform(it) }
    }

    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 16.dp),
        contentPadding = PaddingValues(top = 10.dp, bottom = 18.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        // Brand Header
        item {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Image(
                    painter = painterResource(R.drawable.veloget_logo),
                    contentDescription = null,
                    modifier = Modifier
                        .size(36.dp)
                        .clip(RoundedCornerShape(10.dp))
                )
                Spacer(Modifier.width(10.dp))
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = strings.appTitle,
                        color = VeloColors.TextPrimary,
                        fontSize = 20.sp,
                        fontWeight = FontWeight.Bold
                    )
                }
                Box {
                    IconButton(onClick = { showLangMenu = true }) {
                        Icon(Icons.Default.Language, contentDescription = strings.language, tint = VeloColors.TextMuted)
                    }
                    DropdownMenu(
                        expanded = showLangMenu,
                        onDismissRequest = { showLangMenu = false },
                        modifier = Modifier.background(VeloColors.Card)
                    ) {
                        SUPPORTED_LANGUAGES.forEach { opt ->
                            DropdownMenuItem(
                                text = {
                                    Text(
                                        opt.displayName,
                                        color = if (opt.code == languageCode) VeloColors.Emerald else VeloColors.TextPrimary,
                                        fontWeight = if (opt.code == languageCode) FontWeight.Bold else FontWeight.Normal
                                    )
                                },
                                onClick = {
                                    DownloadRepository.setLanguage(opt.code)
                                    showLangMenu = false
                                }
                            )
                        }
                    }
                }
            }
        }

        // Update Available Banner
        if (availableUpdate != null) {
            item {
                Surface(
                    shape = RoundedCornerShape(14.dp),
                    color = Color.Transparent,
                    border = BorderStroke(1.dp, VeloColors.Emerald.copy(alpha = 0.5f)),
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(14.dp))
                        .background(
                            Brush.horizontalGradient(
                                listOf(
                                    VeloColors.Cyan.copy(alpha = 0.16f),
                                    VeloColors.Emerald.copy(alpha = 0.16f)
                                )
                            )
                        )
                        .clickable(onClick = onOpenSettingsForUpdate)
                ) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp)
                    ) {
                        Icon(Icons.Default.SystemUpdate, contentDescription = null, tint = VeloColors.Emerald, modifier = Modifier.size(22.dp))
                        Spacer(Modifier.width(10.dp))
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = "${strings.updateAvailableTitle} (${availableUpdate.tagName})",
                                color = VeloColors.TextPrimary,
                                fontSize = 13.sp,
                                fontWeight = FontWeight.Bold
                            )
                            Text(
                                text = formatBytes(availableUpdate.apkSizeBytes).ifEmpty { availableUpdate.versionName },
                                color = VeloColors.Emerald,
                                fontSize = 11.sp
                            )
                        }
                        Surface(
                            color = VeloColors.Emerald,
                            shape = RoundedCornerShape(8.dp)
                        ) {
                            Text(
                                text = strings.updateNow,
                                color = VeloColors.OnAccent,
                                fontSize = 12.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp)
                            )
                        }
                    }
                }
            }
        }

        // Clipboard Detection Pill
        if (detectedClipUrl != null) {
            item {
                Surface(
                    color = VeloColors.Cyan.copy(alpha = 0.12f),
                    shape = RoundedCornerShape(12.dp),
                    border = BorderStroke(1.dp, VeloColors.Cyan.copy(alpha = 0.35f)),
                    modifier = Modifier
                        .fillMaxWidth()
                        .clickable {
                            val u = detectedClipUrl ?: return@clickable
                            urlText = u
                            detectedClipUrl = null
                            onInspectUrl(u)
                        }
                ) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        modifier = Modifier.padding(horizontal = 12.dp, vertical = 9.dp)
                    ) {
                        Icon(Icons.Default.Link, contentDescription = null, tint = VeloColors.Cyan, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(8.dp))
                        Column(modifier = Modifier.weight(1f)) {
                            Text(strings.clipboardDetected, color = VeloColors.Cyan, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                            CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                Text(
                                    text = detectedClipUrl!!,
                                    color = VeloColors.TextPrimary,
                                    fontSize = 11.5.sp,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis
                                )
                            }
                        }
                    }
                }
            }
        }

        // Hero URL Input Card
        item {
            Surface(
                color = VeloColors.Surface,
                shape = RoundedCornerShape(18.dp),
                border = BorderStroke(1.dp, VeloColors.Border),
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(modifier = Modifier.padding(14.dp)) {
                    if (detectedPlatform != null) {
                        Surface(
                            color = VeloColors.Cyan.copy(alpha = 0.14f),
                            shape = RoundedCornerShape(6.dp),
                            border = BorderStroke(1.dp, VeloColors.Cyan.copy(alpha = 0.35f)),
                            modifier = Modifier.padding(bottom = 8.dp)
                        ) {
                            Text(
                                text = detectedPlatform.displayName,
                                color = VeloColors.Cyan,
                                fontSize = 10.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier.padding(horizontal = 7.dp, vertical = 2.dp)
                            )
                        }
                    }
                    val appDir = LocalLayoutDirection.current
                    CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                        OutlinedTextField(
                            value = urlText,
                            onValueChange = { urlText = it },
                            placeholder = {
                                CompositionLocalProvider(LocalLayoutDirection provides appDir) {
                                    Text(
                                        strings.urlHint,
                                        color = VeloColors.TextMuted,
                                        fontSize = 13.sp,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis
                                    )
                                }
                            },
                            singleLine = true,
                            colors = OutlinedTextFieldDefaults.colors(
                                focusedBorderColor = VeloColors.Cyan,
                                unfocusedBorderColor = VeloColors.Border,
                                focusedTextColor = VeloColors.TextPrimary,
                                unfocusedTextColor = VeloColors.TextPrimary,
                                cursorColor = VeloColors.Cyan,
                                focusedContainerColor = VeloColors.Background,
                                unfocusedContainerColor = VeloColors.Background
                            ),
                            shape = RoundedCornerShape(12.dp),
                            trailingIcon = {
                                IconButton(onClick = {
                                    val pasted = runCatching {
                                        clipboardManager?.primaryClip?.getItemAt(0)?.coerceToText(context)?.toString()
                                    }.getOrNull().orEmpty()
                                    urlText = UrlExtractor.extractUrl(pasted) ?: pasted
                                    detectedClipUrl = null
                                }) {
                                    Icon(Icons.Default.ContentPaste, contentDescription = strings.paste, tint = VeloColors.Cyan, modifier = Modifier.size(18.dp))
                                }
                            },
                            modifier = Modifier.fillMaxWidth()
                        )
                    }
                    Spacer(Modifier.height(10.dp))
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        OutlinedButton(
                            onClick = {
                                val extracted = UrlExtractor.extractUrl(urlText)
                                if (extracted == null) {
                                    Toast.makeText(context, strings.invalidUrl, Toast.LENGTH_SHORT).show()
                                } else {
                                    onInspectUrl(extracted)
                                }
                            },
                            border = BorderStroke(1.dp, VeloColors.Border),
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.weight(1f)
                        ) {
                            Icon(Icons.Default.Tune, contentDescription = null, tint = VeloColors.Cyan, modifier = Modifier.size(17.dp))
                            Spacer(Modifier.width(5.dp))
                            Text(strings.qualities, color = VeloColors.TextPrimary, fontWeight = FontWeight.SemiBold)
                        }
                        Button(
                            onClick = {
                                val extracted = UrlExtractor.extractUrl(urlText)
                                if (extracted == null) {
                                    Toast.makeText(context, strings.invalidUrl, Toast.LENGTH_SHORT).show()
                                } else {
                                    val option = MediaInspector.optionForPreset(defaultQuickQuality)
                                    DownloadRepository.enqueue(context, extracted, null, option)
                                    urlText = ""
                                    Toast.makeText(context, strings.startedToast, Toast.LENGTH_SHORT).show()
                                }
                            },
                            colors = ButtonDefaults.buttonColors(
                                containerColor = VeloColors.Emerald,
                                contentColor = VeloColors.OnAccent
                            ),
                            shape = RoundedCornerShape(12.dp),
                            modifier = Modifier.weight(1f)
                        ) {
                            Icon(Icons.Default.Bolt, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(Modifier.width(4.dp))
                            Text(strings.download, fontWeight = FontWeight.Bold)
                        }
                    }
                }
            }
        }

        // Compact Stats Row
        item {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                StatChip(strings.filterActive, activeCount.toString(), VeloColors.Cyan, Modifier.weight(1f))
                StatChip(strings.filterCompleted, completedCount.toString(), VeloColors.Emerald, Modifier.weight(1f))
                StatChip(
                    strings.statsSaved,
                    if (savedBytes > 0L) formatBytes(savedBytes) else "0 MiB",
                    VeloColors.TextPrimary,
                    Modifier.weight(1f)
                )
            }
        }

        // Recent Downloads Header
        if (tasks.isNotEmpty()) {
            item {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Text(
                        text = strings.recentDownloads,
                        color = VeloColors.TextPrimary,
                        fontSize = 14.5.sp,
                        fontWeight = FontWeight.Bold
                    )
                    TextButton(onClick = onViewAllDownloads) {
                        Text(strings.viewAll, color = VeloColors.Cyan, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
                    }
                }
            }
            items(tasks.take(5), key = { it.id }) { task ->
                TaskCard(
                    task = task,
                    strings = strings,
                    onCancel = { DownloadRepository.cancel(task.id) },
                    onRetry = { DownloadRepository.retry(context, task.id) },
                    onOpen = { onOpenTask(task) },
                    onMore = { onMoreTask(task) }
                )
            }
        } else {
            item {
                Surface(
                    color = VeloColors.Card,
                    shape = RoundedCornerShape(14.dp),
                    border = BorderStroke(1.dp, VeloColors.Border),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Column(modifier = Modifier.padding(16.dp)) {
                        Text(strings.emptyTitle, color = VeloColors.TextPrimary, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                        Spacer(Modifier.height(4.dp))
                        Text(strings.emptyHint, color = VeloColors.TextMuted, fontSize = 12.5.sp)
                        Spacer(Modifier.height(10.dp))
                        Text(strings.shareTip, color = VeloColors.Cyan, fontSize = 12.sp)
                    }
                }
            }
        }
    }
}

@Composable
private fun StatChip(label: String, value: String, accent: Color, modifier: Modifier = Modifier) {
    Surface(
        color = VeloColors.Surface,
        shape = RoundedCornerShape(14.dp),
        border = BorderStroke(1.dp, VeloColors.Border),
        modifier = modifier
    ) {
        Column(
            horizontalAlignment = Alignment.CenterHorizontally,
            modifier = Modifier.padding(vertical = 10.dp, horizontal = 6.dp)
        ) {
            CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                Text(value, color = accent, fontSize = 15.sp, fontWeight = FontWeight.Bold, maxLines = 1)
            }
            Spacer(Modifier.height(2.dp))
            Text(label, color = VeloColors.TextMuted, fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}
