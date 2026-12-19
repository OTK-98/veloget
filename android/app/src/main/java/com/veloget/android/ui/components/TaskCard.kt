package com.veloget.android.ui.components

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
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import com.veloget.android.core.DownloadTask
import com.veloget.android.core.TaskStatus
import com.veloget.android.core.formatBytes
import com.veloget.android.core.formatDuration
import com.veloget.android.core.formatEta
import com.veloget.android.i18n.AppStrings
import com.veloget.android.ui.theme.VeloColors

@Composable
fun TaskCard(
    task: DownloadTask,
    strings: AppStrings,
    onCancel: () -> Unit,
    onRetry: () -> Unit,
    onOpen: () -> Unit,
    onMore: () -> Unit
) {
    val statusText = when (task.status) {
        TaskStatus.QUEUED -> strings.queued
        TaskStatus.DOWNLOADING -> strings.downloading
        TaskStatus.PROCESSING -> strings.processing
        TaskStatus.COMPLETED -> strings.completed
        TaskStatus.FAILED -> strings.failed
        TaskStatus.CANCELLED -> strings.cancelled
    }
    val statusColor = when (task.status) {
        TaskStatus.COMPLETED -> VeloColors.Emerald
        TaskStatus.FAILED -> VeloColors.Danger
        TaskStatus.CANCELLED -> VeloColors.Amber
        else -> VeloColors.Cyan
    }

    Surface(
        color = VeloColors.Surface,
        shape = RoundedCornerShape(16.dp),
        border = BorderStroke(1.dp, VeloColors.Border),
        modifier = Modifier
            .fillMaxWidth()
            .clickable(enabled = task.status == TaskStatus.COMPLETED, onClick = onOpen)
    ) {
        Column(modifier = Modifier.padding(11.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                // Thumbnail / placeholder
                Box(
                    modifier = Modifier
                        .width(68.dp)
                        .height(48.dp)
                        .clip(RoundedCornerShape(10.dp))
                        .background(
                            Brush.linearGradient(
                                listOf(VeloColors.Card, VeloColors.Background)
                            )
                        ),
                    contentAlignment = Alignment.Center
                ) {
                    if (!task.thumbnailUrl.isNullOrBlank()) {
                        AsyncImage(
                            model = task.thumbnailUrl,
                            contentDescription = null,
                            contentScale = ContentScale.Crop,
                            modifier = Modifier.fillMaxSize()
                        )
                    } else {
                        Icon(
                            imageVector = if (task.option.isAudioOnly) Icons.Default.MusicNote else Icons.Default.PlayArrow,
                            contentDescription = null,
                            tint = statusColor.copy(alpha = 0.85f),
                            modifier = Modifier.size(22.dp)
                        )
                    }
                    val dur = formatDuration(task.durationSeconds)
                    if (dur.isNotEmpty() && !task.thumbnailUrl.isNullOrBlank()) {
                        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                            Text(
                                text = dur,
                                color = Color.White,
                                fontSize = 8.5.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier
                                    .align(Alignment.BottomEnd)
                                    .padding(2.dp)
                                    .clip(RoundedCornerShape(3.dp))
                                    .background(Color.Black.copy(alpha = 0.72f))
                                    .padding(horizontal = 3.dp)
                            )
                        }
                    }
                }

                Spacer(Modifier.width(10.dp))

                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = task.savedName ?: task.title,
                        color = VeloColors.TextPrimary,
                        fontSize = 13.sp,
                        fontWeight = FontWeight.SemiBold,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                        lineHeight = 16.sp
                    )
                    Spacer(Modifier.height(4.dp))
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(5.dp)
                    ) {
                        Surface(
                            color = VeloColors.Background,
                            shape = RoundedCornerShape(5.dp),
                            border = BorderStroke(1.dp, statusColor.copy(alpha = 0.35f))
                        ) {
                            Text(
                                text = task.option.badge,
                                color = statusColor,
                                fontSize = 9.5.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier.padding(horizontal = 5.dp, vertical = 1.dp)
                            )
                        }
                        Text(
                            text = "${task.platform.displayName} · $statusText",
                            color = VeloColors.TextMuted,
                            fontSize = 11.sp,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                }

                when (task.status) {
                    TaskStatus.QUEUED, TaskStatus.DOWNLOADING, TaskStatus.PROCESSING -> {
                        IconButton(onClick = onCancel, modifier = Modifier.size(34.dp)) {
                            Icon(Icons.Default.Close, contentDescription = strings.cancel, tint = VeloColors.Danger, modifier = Modifier.size(18.dp))
                        }
                    }
                    TaskStatus.FAILED, TaskStatus.CANCELLED -> {
                        IconButton(onClick = onRetry, modifier = Modifier.size(34.dp)) {
                            Icon(Icons.Default.Refresh, contentDescription = strings.retry, tint = VeloColors.Emerald, modifier = Modifier.size(18.dp))
                        }
                    }
                    TaskStatus.COMPLETED -> {
                        IconButton(onClick = onOpen, modifier = Modifier.size(34.dp)) {
                            Icon(Icons.Default.PlayArrow, contentDescription = strings.open, tint = VeloColors.Emerald, modifier = Modifier.size(20.dp))
                        }
                    }
                }
                IconButton(onClick = onMore, modifier = Modifier.size(32.dp)) {
                    Icon(Icons.Default.MoreVert, contentDescription = strings.details, tint = VeloColors.TextMuted, modifier = Modifier.size(18.dp))
                }
            }

            if (task.status == TaskStatus.DOWNLOADING || task.status == TaskStatus.PROCESSING || task.status == TaskStatus.QUEUED) {
                Spacer(Modifier.height(8.dp))
                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                    if (task.status == TaskStatus.PROCESSING || task.progress <= 0f) {
                        LinearProgressIndicator(
                            color = VeloColors.Cyan,
                            trackColor = VeloColors.Card,
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(5.dp)
                                .clip(RoundedCornerShape(50))
                        )
                    } else {
                        LinearProgressIndicator(
                            progress = { (task.progress / 100f).coerceIn(0f, 1f) },
                            color = VeloColors.Emerald,
                            trackColor = VeloColors.Card,
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(5.dp)
                                .clip(RoundedCornerShape(50))
                        )
                    }
                    Spacer(Modifier.height(4.dp))
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        val left = buildString {
                            if (task.progress > 0f) append("${task.progress.toInt()}%")
                            if (!task.totalSizeText.isNullOrBlank()) {
                                if (isNotEmpty()) append(" · ")
                                append(task.totalSizeText)
                            }
                        }
                        val right = buildString {
                            if (!task.speedText.isNullOrBlank()) append(task.speedText)
                            val eta = formatEta(task.etaSeconds)
                            if (eta.isNotEmpty()) {
                                if (isNotEmpty()) append(" · ")
                                append(eta)
                            }
                        }
                        Text(left, color = VeloColors.Cyan, fontSize = 10.5.sp, fontWeight = FontWeight.SemiBold)
                        Text(right, color = VeloColors.TextMuted, fontSize = 10.5.sp)
                    }
                }
            } else if (task.status == TaskStatus.COMPLETED && task.fileSizeBytes != null && task.fileSizeBytes > 0L) {
                Spacer(Modifier.height(4.dp))
                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                    Text(
                        text = formatBytes(task.fileSizeBytes),
                        color = VeloColors.Emerald.copy(alpha = 0.85f),
                        fontSize = 10.5.sp,
                        fontWeight = FontWeight.Medium
                    )
                }
            } else if (!task.error.isNullOrBlank() && task.status == TaskStatus.FAILED) {
                Spacer(Modifier.height(6.dp))
                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                    Text(
                        text = task.error,
                        color = VeloColors.Danger,
                        fontSize = 11.sp,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis
                    )
                }
            }
        }
    }
}
