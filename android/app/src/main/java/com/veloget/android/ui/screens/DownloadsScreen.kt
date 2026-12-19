package com.veloget.android.ui.screens

import androidx.compose.foundation.BorderStroke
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
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.DeleteSweep
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.veloget.android.core.DownloadRepository
import com.veloget.android.core.DownloadTask
import com.veloget.android.core.TaskStatus
import com.veloget.android.i18n.AppStrings
import com.veloget.android.ui.components.TaskCard
import com.veloget.android.ui.theme.VeloColors

private enum class DownloadFilter { ALL, ACTIVE, VIDEO, AUDIO, DONE, FAILED }

@Composable
fun DownloadsScreen(
    strings: AppStrings,
    tasks: List<DownloadTask>,
    onOpenTask: (DownloadTask) -> Unit,
    onMoreTask: (DownloadTask) -> Unit
) {
    val context = LocalContext.current
    var query by remember { mutableStateOf("") }
    var filter by remember { mutableStateOf(DownloadFilter.ALL) }

    val activeCount = remember(tasks) {
        tasks.count { it.status == TaskStatus.QUEUED || it.status == TaskStatus.DOWNLOADING || it.status == TaskStatus.PROCESSING }
    }
    val finishedCount = remember(tasks) {
        tasks.count { it.status == TaskStatus.COMPLETED || it.status == TaskStatus.FAILED || it.status == TaskStatus.CANCELLED }
    }

    val filtered = remember(tasks, query, filter) {
        val q = query.trim().lowercase()
        tasks.filter { task ->
            val matchesFilter = when (filter) {
                DownloadFilter.ALL -> true
                DownloadFilter.ACTIVE -> task.status == TaskStatus.QUEUED || task.status == TaskStatus.DOWNLOADING || task.status == TaskStatus.PROCESSING
                DownloadFilter.VIDEO -> !task.option.isAudioOnly
                DownloadFilter.AUDIO -> task.option.isAudioOnly
                DownloadFilter.DONE -> task.status == TaskStatus.COMPLETED
                DownloadFilter.FAILED -> task.status == TaskStatus.FAILED || task.status == TaskStatus.CANCELLED
            }
            val matchesQuery = q.isEmpty() ||
                task.title.lowercase().contains(q) ||
                (task.savedName?.lowercase()?.contains(q) == true) ||
                task.platform.displayName.lowercase().contains(q)
            matchesFilter && matchesQuery
        }
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 16.dp)
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(top = 12.dp, bottom = 10.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                text = strings.navDownloads,
                color = VeloColors.TextPrimary,
                fontSize = 20.sp,
                fontWeight = FontWeight.Bold,
                modifier = Modifier.weight(1f)
            )
            if (activeCount > 0) {
                TextButton(onClick = { DownloadRepository.cancelAll() }) {
                    Text(strings.cancelAll, color = VeloColors.Danger, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
                }
            }
            if (finishedCount > 0) {
                TextButton(onClick = { DownloadRepository.clearFinished() }) {
                    Icon(Icons.Default.DeleteSweep, contentDescription = null, tint = VeloColors.TextMuted, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(3.dp))
                    Text(strings.clearFinished, color = VeloColors.TextMuted, fontSize = 12.sp)
                }
            }
        }

        OutlinedTextField(
            value = query,
            onValueChange = { query = it },
            placeholder = { Text(strings.searchHint, color = VeloColors.TextMuted, fontSize = 13.sp) },
            leadingIcon = { Icon(Icons.Default.Search, contentDescription = null, tint = VeloColors.TextMuted, modifier = Modifier.size(18.dp)) },
            trailingIcon = {
                if (query.isNotEmpty()) {
                    IconButton(onClick = { query = "" }) {
                        Icon(Icons.Default.Close, contentDescription = strings.close, tint = VeloColors.TextMuted, modifier = Modifier.size(18.dp))
                    }
                }
            },
            singleLine = true,
            colors = OutlinedTextFieldDefaults.colors(
                focusedBorderColor = VeloColors.Cyan,
                unfocusedBorderColor = VeloColors.Border,
                focusedTextColor = VeloColors.TextPrimary,
                unfocusedTextColor = VeloColors.TextPrimary,
                cursorColor = VeloColors.Cyan,
                focusedContainerColor = VeloColors.Surface,
                unfocusedContainerColor = VeloColors.Surface
            ),
            shape = RoundedCornerShape(12.dp),
            modifier = Modifier.fillMaxWidth()
        )

        Spacer(Modifier.height(8.dp))

        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(7.dp)
        ) {
            listOf(
                DownloadFilter.ALL to strings.filterAll,
                DownloadFilter.ACTIVE to strings.filterActive,
                DownloadFilter.VIDEO to strings.filterVideo,
                DownloadFilter.AUDIO to strings.filterAudio,
                DownloadFilter.DONE to strings.filterCompleted,
                DownloadFilter.FAILED to strings.filterFailed
            ).forEach { (item, label) ->
                FilterChip(
                    selected = filter == item,
                    onClick = { filter = item },
                    label = { Text(label, fontSize = 12.sp, fontWeight = FontWeight.SemiBold) },
                    colors = FilterChipDefaults.filterChipColors(
                        selectedContainerColor = VeloColors.Cyan.copy(alpha = 0.16f),
                        selectedLabelColor = VeloColors.Cyan,
                        containerColor = VeloColors.Surface,
                        labelColor = VeloColors.TextMuted
                    ),
                    border = FilterChipDefaults.filterChipBorder(
                        enabled = true,
                        selected = filter == item,
                        borderColor = VeloColors.Border,
                        selectedBorderColor = VeloColors.Cyan
                    )
                )
            }
        }

        Spacer(Modifier.height(8.dp))

        if (filtered.isEmpty()) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.Center
            ) {
                Text(strings.emptyTitle, color = VeloColors.TextPrimary, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(4.dp))
                Text(strings.emptyHint, color = VeloColors.TextMuted, fontSize = 12.5.sp)
            }
        } else {
            LazyColumn(
                modifier = Modifier.weight(1f),
                contentPadding = PaddingValues(bottom = 18.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                items(filtered, key = { it.id }) { task ->
                    TaskCard(
                        task = task,
                        strings = strings,
                        onCancel = { DownloadRepository.cancel(task.id) },
                        onRetry = { DownloadRepository.retry(context, task.id) },
                        onOpen = { onOpenTask(task) },
                        onMore = { onMoreTask(task) }
                    )
                }
            }
        }
    }
}
