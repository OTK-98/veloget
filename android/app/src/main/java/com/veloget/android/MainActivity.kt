package com.veloget.android

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.DeleteForever
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.automirrored.filled.PlaylistAdd
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Share
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import com.veloget.android.core.DownloadRepository
import com.veloget.android.core.DownloadTask
import com.veloget.android.core.TaskStatus
import com.veloget.android.core.formatBytes
import com.veloget.android.i18n.AppStrings
import com.veloget.android.i18n.stringsFor
import com.veloget.android.ui.components.QualitySheetContent
import com.veloget.android.ui.screens.BatchScreen
import com.veloget.android.ui.screens.DownloadsScreen
import com.veloget.android.ui.screens.HomeScreen
import com.veloget.android.ui.screens.SettingsScreen
import com.veloget.android.ui.theme.VeloColors
import com.veloget.android.ui.theme.VeloGetTheme

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            val lang by DownloadRepository.language.collectAsState()
            VeloGetTheme(lang) {
                VeloGetRootScaffold(lang)
            }
        }
    }
}

private enum class AppTab { HOME, DOWNLOADS, BATCH, SETTINGS }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun VeloGetRootScaffold(languageCode: String) {
    val context = LocalContext.current
    val strings = remember(languageCode) { stringsFor(languageCode) }

    val tasks by DownloadRepository.tasks.collectAsState()
    val preferredQuality by DownloadRepository.preferredQuality.collectAsState()
    val defaultQuickQuality by DownloadRepository.defaultQuickQuality.collectAsState()
    val clipboardDetect by DownloadRepository.clipboardDetect.collectAsState()
    val availableUpdate by DownloadRepository.availableUpdate.collectAsState()

    var currentTab by remember { mutableStateOf(AppTab.HOME) }
    var inspectUrl by remember { mutableStateOf<String?>(null) }
    var actionTask by remember { mutableStateOf<DownloadTask?>(null) }
    var detailsTask by remember { mutableStateOf<DownloadTask?>(null) }
    var deleteConfirmTask by remember { mutableStateOf<DownloadTask?>(null) }

    val activeCount = remember(tasks) {
        tasks.count { it.status == TaskStatus.QUEUED || it.status == TaskStatus.DOWNLOADING || it.status == TaskStatus.PROCESSING }
    }

    val permissionLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { }

    LaunchedEffect(Unit) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            val granted = ContextCompat.checkSelfPermission(
                context,
                Manifest.permission.POST_NOTIFICATIONS
            ) == PackageManager.PERMISSION_GRANTED
            if (!granted) {
                permissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
            }
        }
    }

    Scaffold(
        containerColor = VeloColors.Background,
        bottomBar = {
            Column(modifier = Modifier.background(VeloColors.Surface)) {
                HorizontalDivider(color = VeloColors.Border, thickness = 1.dp)
                NavigationBar(
                    containerColor = VeloColors.Surface,
                    tonalElevation = 0.dp,
                    modifier = Modifier.navigationBarsPadding()
                ) {
                    val navColors = NavigationBarItemDefaults.colors(
                        selectedIconColor = VeloColors.Emerald,
                        selectedTextColor = VeloColors.Emerald,
                        unselectedIconColor = VeloColors.TextMuted,
                        unselectedTextColor = VeloColors.TextMuted,
                        indicatorColor = VeloColors.Emerald.copy(alpha = 0.14f)
                    )
                    NavigationBarItem(
                        selected = currentTab == AppTab.HOME,
                        onClick = { currentTab = AppTab.HOME },
                        icon = { Icon(Icons.Default.Home, contentDescription = strings.navHome) },
                        label = { Text(strings.navHome, maxLines = 1, overflow = TextOverflow.Ellipsis, fontSize = 11.sp) },
                        colors = navColors
                    )
                    NavigationBarItem(
                        selected = currentTab == AppTab.DOWNLOADS,
                        onClick = { currentTab = AppTab.DOWNLOADS },
                        icon = {
                            BadgedBox(
                                badge = {
                                    if (activeCount > 0) {
                                        Badge(containerColor = VeloColors.Emerald, contentColor = VeloColors.OnAccent) {
                                            Text(activeCount.toString(), fontSize = 10.sp, fontWeight = FontWeight.Bold)
                                        }
                                    }
                                }
                            ) {
                                Icon(Icons.Default.Download, contentDescription = strings.navDownloads)
                            }
                        },
                        label = { Text(strings.navDownloads, maxLines = 1, overflow = TextOverflow.Ellipsis, fontSize = 11.sp) },
                        colors = navColors
                    )
                    NavigationBarItem(
                        selected = currentTab == AppTab.BATCH,
                        onClick = { currentTab = AppTab.BATCH },
                        icon = { Icon(Icons.AutoMirrored.Filled.PlaylistAdd, contentDescription = strings.navBatch) },
                        label = { Text(strings.navBatch, maxLines = 1, overflow = TextOverflow.Ellipsis, fontSize = 11.sp) },
                        colors = navColors
                    )
                    NavigationBarItem(
                        selected = currentTab == AppTab.SETTINGS,
                        onClick = { currentTab = AppTab.SETTINGS },
                        icon = {
                            BadgedBox(
                                badge = {
                                    if (availableUpdate != null) {
                                        Box(
                                            modifier = Modifier
                                                .size(8.dp)
                                                .clip(CircleShape)
                                                .background(VeloColors.Emerald)
                                        )
                                    }
                                }
                            ) {
                                Icon(Icons.Default.Settings, contentDescription = strings.navSettings)
                            }
                        },
                        label = { Text(strings.navSettings, maxLines = 1, overflow = TextOverflow.Ellipsis, fontSize = 11.sp) },
                        colors = navColors
                    )
                }
            }
        }
    ) { innerPadding ->
        Box(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding)
        ) {
            when (currentTab) {
                AppTab.HOME -> HomeScreen(
                    languageCode = languageCode,
                    strings = strings,
                    tasks = tasks,
                    defaultQuickQuality = defaultQuickQuality,
                    clipboardDetect = clipboardDetect,
                    availableUpdate = availableUpdate,
                    onInspectUrl = { inspectUrl = it },
                    onOpenTask = { openMedia(context, it) },
                    onMoreTask = { actionTask = it },
                    onViewAllDownloads = { currentTab = AppTab.DOWNLOADS },
                    onOpenSettingsForUpdate = { currentTab = AppTab.SETTINGS }
                )
                AppTab.DOWNLOADS -> DownloadsScreen(
                    strings = strings,
                    tasks = tasks,
                    onOpenTask = { openMedia(context, it) },
                    onMoreTask = { actionTask = it }
                )
                AppTab.BATCH -> BatchScreen(
                    strings = strings,
                    defaultQuickQuality = defaultQuickQuality,
                    onQueuedNavigateDownloads = { currentTab = AppTab.DOWNLOADS }
                )
                AppTab.SETTINGS -> SettingsScreen(
                    languageCode = languageCode,
                    strings = strings
                )
            }
        }
    }

    // Quality Sheet
    if (inspectUrl != null) {
        val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
        ModalBottomSheet(
            onDismissRequest = { inspectUrl = null },
            sheetState = sheetState,
            containerColor = Color.Transparent,
            dragHandle = null
        ) {
            QualitySheetContent(
                url = inspectUrl!!,
                strings = strings,
                preferredQuality = preferredQuality,
                onSelect = { title, option, thumb, dur ->
                    DownloadRepository.enqueue(context, inspectUrl!!, title, option, thumb, dur)
                    inspectUrl = null
                    Toast.makeText(context, strings.startedToast, Toast.LENGTH_SHORT).show()
                },
                onClose = { inspectUrl = null }
            )
        }
    }

    // Task Action Bottom Sheet
    val targetAction = actionTask
    if (targetAction != null) {
        ModalBottomSheet(
            onDismissRequest = { actionTask = null },
            containerColor = VeloColors.Surface,
            dragHandle = null
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .navigationBarsPadding()
                    .padding(horizontal = 16.dp, vertical = 14.dp)
            ) {
                Box(
                    modifier = Modifier
                        .align(Alignment.CenterHorizontally)
                        .width(40.dp)
                        .height(4.dp)
                        .clip(RoundedCornerShape(50))
                        .background(VeloColors.Border)
                )
                Spacer(Modifier.height(12.dp))
                Text(
                    text = targetAction.savedName ?: targetAction.title,
                    color = VeloColors.TextPrimary,
                    fontSize = 14.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis
                )
                Spacer(Modifier.height(10.dp))

                if (targetAction.status == TaskStatus.COMPLETED && targetAction.savedUri != null) {
                    SheetActionRow(Icons.Default.PlayArrow, strings.open, VeloColors.Emerald) {
                        actionTask = null
                        openMedia(context, targetAction)
                    }
                    SheetActionRow(Icons.Default.Share, strings.share, VeloColors.Cyan) {
                        actionTask = null
                        shareMedia(context, targetAction)
                    }
                }
                SheetActionRow(Icons.Default.ContentCopy, strings.copyUrl, VeloColors.TextPrimary) {
                    val cm = context.getSystemService(ClipboardManager::class.java)
                    cm?.setPrimaryClip(ClipData.newPlainText("VeloGet URL", targetAction.url))
                    Toast.makeText(context, strings.copiedToast, Toast.LENGTH_SHORT).show()
                    actionTask = null
                }
                SheetActionRow(Icons.Default.Refresh, strings.redownload, VeloColors.TextPrimary) {
                    actionTask = null
                    DownloadRepository.retry(context, targetAction.id)
                }
                SheetActionRow(Icons.Default.Info, strings.details, VeloColors.TextPrimary) {
                    detailsTask = targetAction
                    actionTask = null
                }
                HorizontalDivider(color = VeloColors.Border, modifier = Modifier.padding(vertical = 6.dp))
                SheetActionRow(Icons.Default.DeleteOutline, strings.remove, VeloColors.TextMuted) {
                    DownloadRepository.remove(targetAction.id)
                    actionTask = null
                }
                if (targetAction.savedUri != null) {
                    SheetActionRow(Icons.Default.DeleteForever, strings.deleteFromDevice, VeloColors.Danger) {
                        deleteConfirmTask = targetAction
                        actionTask = null
                    }
                }
            }
        }
    }

    // Details Dialog
    val targetDetails = detailsTask
    if (targetDetails != null) {
        AlertDialog(
            onDismissRequest = { detailsTask = null },
            containerColor = VeloColors.Surface,
            titleContentColor = VeloColors.TextPrimary,
            textContentColor = VeloColors.TextMuted,
            title = { Text(strings.details, fontWeight = FontWeight.Bold) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    DetailLine(strings.fileLabel, targetDetails.savedName ?: targetDetails.title, ltr = false)
                    DetailLine(strings.statusLabel, "${targetDetails.platform.displayName} · ${targetDetails.status.name} · ${targetDetails.option.badge}", ltr = true)
                    val sz = formatBytes(targetDetails.fileSizeBytes ?: targetDetails.option.approximateSize)
                    if (sz.isNotEmpty()) DetailLine(strings.sizeLabel, sz, ltr = true)
                    DetailLine(strings.sourceUrlLabel, targetDetails.url, ltr = true)
                    if (!targetDetails.error.isNullOrBlank()) {
                        DetailLine("Error", targetDetails.error, ltr = true, valueColor = VeloColors.Danger)
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { detailsTask = null }) {
                    Text(strings.close, color = VeloColors.Emerald)
                }
            }
        )
    }

    // Delete Confirmation Dialog
    val targetDelete = deleteConfirmTask
    if (targetDelete != null) {
        AlertDialog(
            onDismissRequest = { deleteConfirmTask = null },
            containerColor = VeloColors.Surface,
            titleContentColor = VeloColors.TextPrimary,
            textContentColor = VeloColors.TextMuted,
            title = { Text(strings.deleteConfirmTitle, fontWeight = FontWeight.Bold) },
            text = { Text(strings.deleteConfirmMsg) },
            confirmButton = {
                TextButton(
                    onClick = {
                        DownloadRepository.deleteWithFile(context, targetDelete.id)
                        deleteConfirmTask = null
                    },
                    colors = ButtonDefaults.textButtonColors(contentColor = VeloColors.Danger)
                ) {
                    Text(strings.deleteFromDevice, fontWeight = FontWeight.Bold)
                }
            },
            dismissButton = {
                TextButton(onClick = { deleteConfirmTask = null }) {
                    Text(strings.cancel, color = VeloColors.TextMuted)
                }
            }
        )
    }
}

@Composable
private fun SheetActionRow(icon: ImageVector, label: String, tint: Color, onClick: () -> Unit) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(10.dp))
            .clickable(onClick = onClick)
            .padding(horizontal = 8.dp, vertical = 12.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(20.dp))
        Spacer(Modifier.width(12.dp))
        Text(label, color = tint, fontSize = 14.sp, fontWeight = FontWeight.Medium)
    }
}

@Composable
private fun DetailLine(label: String, value: String, ltr: Boolean, valueColor: Color = VeloColors.TextPrimary) {
    Surface(
        color = VeloColors.Card,
        shape = RoundedCornerShape(10.dp),
        border = BorderStroke(1.dp, VeloColors.Border),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(10.dp)) {
            Text(label, color = VeloColors.Cyan, fontSize = 10.5.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(2.dp))
            if (ltr) {
                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                    Text(value, color = valueColor, fontSize = 12.sp, maxLines = 4, overflow = TextOverflow.Ellipsis)
                }
            } else {
                Text(value, color = valueColor, fontSize = 12.sp, maxLines = 3, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

private fun openMedia(context: Context, task: DownloadTask) {
    val uriStr = task.savedUri ?: return
    val intent = Intent(Intent.ACTION_VIEW).apply {
        setDataAndType(Uri.parse(uriStr), task.mimeType ?: "*/*")
        addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    }
    runCatching { context.startActivity(intent) }
}

private fun shareMedia(context: Context, task: DownloadTask) {
    val uriStr = task.savedUri ?: return
    val intent = Intent(Intent.ACTION_SEND).apply {
        type = task.mimeType ?: "*/*"
        putExtra(Intent.EXTRA_STREAM, Uri.parse(uriStr))
        addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    }
    runCatching { context.startActivity(Intent.createChooser(intent, task.savedName ?: task.title)) }
}
