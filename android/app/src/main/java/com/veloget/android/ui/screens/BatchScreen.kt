package com.veloget.android.ui.screens

import android.widget.Toast
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.PlaylistAddCheck
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CheckboxDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.veloget.android.VeloGetApp
import com.veloget.android.core.DownloadRepository
import com.veloget.android.core.MediaInspector
import com.veloget.android.core.PlaylistItem
import com.veloget.android.core.UrlExtractor
import com.veloget.android.core.formatDuration
import com.veloget.android.i18n.AppStrings
import com.veloget.android.ui.theme.VeloColors
import kotlinx.coroutines.launch

@Composable
fun BatchScreen(
    strings: AppStrings,
    defaultQuickQuality: String,
    onQueuedNavigateDownloads: () -> Unit
) {
    val context = LocalContext.current
    val app = context.applicationContext as VeloGetApp
    val scope = rememberCoroutineScope()

    var inputText by remember { mutableStateOf("") }
    var preset by remember { mutableStateOf(defaultQuickQuality) }
    var loading by remember { mutableStateOf(false) }
    var playlistTitle by remember { mutableStateOf<String?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    val items = remember { mutableStateListOf<Pair<PlaylistItem, Boolean>>() }

    val selectedCount = items.count { it.second }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 16.dp)
    ) {
        Text(
            text = strings.navBatch,
            color = VeloColors.TextPrimary,
            fontSize = 20.sp,
            fontWeight = FontWeight.Bold,
            modifier = Modifier.padding(top = 12.dp, bottom = 10.dp)
        )

        Surface(
            color = VeloColors.Surface,
            shape = RoundedCornerShape(16.dp),
            border = BorderStroke(1.dp, VeloColors.Border),
            modifier = Modifier.fillMaxWidth()
        ) {
            Column(modifier = Modifier.padding(12.dp)) {
                val appDir = LocalLayoutDirection.current
                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                    OutlinedTextField(
                        value = inputText,
                        onValueChange = { inputText = it },
                        placeholder = {
                            CompositionLocalProvider(LocalLayoutDirection provides appDir) {
                                Text(strings.batchHint, color = VeloColors.TextMuted, fontSize = 12.5.sp)
                            }
                        },
                        minLines = 3,
                        maxLines = 5,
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
                        modifier = Modifier.fillMaxWidth()
                    )
                }

                Spacer(Modifier.height(10.dp))

                // Preset Chips
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp)
                ) {
                    listOf(
                        "best-mp4" to "Best MP4",
                        "max-mp4-1080" to "1080p MP4",
                        "max-mp4-720" to "720p MP4",
                        "mp3" to "MP3",
                        "m4a" to "M4A"
                    ).forEach { (id, label) ->
                        FilterChip(
                            selected = preset == id,
                            onClick = { preset = id },
                            label = {
                                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                    Text(label, fontSize = 11.5.sp, fontWeight = FontWeight.SemiBold)
                                }
                            },
                            colors = FilterChipDefaults.filterChipColors(
                                selectedContainerColor = VeloColors.Cyan.copy(alpha = 0.16f),
                                selectedLabelColor = VeloColors.Cyan,
                                containerColor = VeloColors.Card,
                                labelColor = VeloColors.TextMuted
                            ),
                            border = FilterChipDefaults.filterChipBorder(
                                enabled = true,
                                selected = preset == id,
                                borderColor = VeloColors.Border,
                                selectedBorderColor = VeloColors.Cyan
                            )
                        )
                    }
                }

                Spacer(Modifier.height(10.dp))

                Button(
                    enabled = !loading,
                    onClick = {
                        error = null
                        val lines = inputText
                            .lines()
                            .mapNotNull { UrlExtractor.extractUrl(it) }
                            .distinct()
                        if (lines.isEmpty()) {
                            error = strings.noLinksFound
                            return@Button
                        }
                        val first = lines.first()
                        val looksLikePlaylist = lines.size == 1 && (first.contains("list=") || first.contains("/playlist"))
                        if (!looksLikePlaylist) {
                            playlistTitle = null
                            items.clear()
                            lines.forEach { url ->
                                val platform = UrlExtractor.detectPlatform(url)
                                items.add(PlaylistItem(url = url, title = "${platform.displayName} Video") to true)
                            }
                            return@Button
                        }

                        loading = true
                        items.clear()
                        scope.launch {
                            val ready = app.engineReady.await()
                            if (ready.isFailure) {
                                error = ready.exceptionOrNull()?.message
                                loading = false
                                return@launch
                            }
                            runCatching { MediaInspector.inspectPlaylist(context, first) }
                                .onSuccess { info ->
                                    playlistTitle = info.title
                                    info.items.forEach { items.add(it to true) }
                                }
                                .onFailure { error = it.message }
                            loading = false
                        }
                    },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = VeloColors.Cyan,
                        contentColor = VeloColors.OnAccent
                    ),
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    if (loading) {
                        CircularProgressIndicator(color = VeloColors.OnAccent, strokeWidth = 2.dp, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(8.dp))
                    } else {
                        Icon(Icons.AutoMirrored.Filled.PlaylistAddCheck, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                    }
                    Text(strings.inspectPlaylist, fontWeight = FontWeight.Bold)
                }
            }
        }

        if (error != null) {
            Spacer(Modifier.height(8.dp))
            CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                Text(error!!, color = VeloColors.Danger, fontSize = 12.sp)
            }
        }

        if (items.isNotEmpty()) {
            Spacer(Modifier.height(10.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "${playlistTitle ?: ""} (${items.size} ${strings.videosFound})".trim(),
                    color = VeloColors.TextPrimary,
                    fontSize = 12.5.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f)
                )
                TextButton(onClick = {
                    val selectAll = selectedCount < items.size
                    for (i in items.indices) items[i] = items[i].copy(second = selectAll)
                }) {
                    Text(
                        if (selectedCount < items.size) strings.selectAll else strings.deselectAll,
                        color = VeloColors.Cyan,
                        fontSize = 12.sp
                    )
                }
            }

            LazyColumn(
                modifier = Modifier.weight(1f),
                contentPadding = PaddingValues(bottom = 10.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                itemsIndexed(items) { index, (entry, checked) ->
                    Surface(
                        color = VeloColors.Surface,
                        shape = RoundedCornerShape(12.dp),
                        border = BorderStroke(1.dp, if (checked) VeloColors.Emerald.copy(alpha = 0.5f) else VeloColors.Border),
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { items[index] = entry to !checked }
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            modifier = Modifier.padding(horizontal = 6.dp, vertical = 4.dp)
                        ) {
                            Checkbox(
                                checked = checked,
                                onCheckedChange = { items[index] = entry to it },
                                colors = CheckboxDefaults.colors(
                                    checkedColor = VeloColors.Emerald,
                                    checkmarkColor = VeloColors.OnAccent,
                                    uncheckedColor = VeloColors.TextMuted
                                )
                            )
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = entry.title,
                                    color = VeloColors.TextPrimary,
                                    fontSize = 12.5.sp,
                                    fontWeight = FontWeight.Medium,
                                    maxLines = 2,
                                    overflow = TextOverflow.Ellipsis
                                )
                                val dur = formatDuration(entry.durationSeconds)
                                if (dur.isNotEmpty()) {
                                    CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                        Text(dur, color = VeloColors.TextMuted, fontSize = 10.5.sp)
                                    }
                                }
                            }
                        }
                    }
                }
            }

            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(bottom = 12.dp)
                    .height(46.dp)
                    .clip(RoundedCornerShape(12.dp))
                    .background(Brush.horizontalGradient(listOf(VeloColors.Cyan, VeloColors.Emerald)))
                    .clickable(enabled = selectedCount > 0) {
                        val chosen = items.filter { it.second }.map { it.first }
                        val count = DownloadRepository.enqueueBatch(context, chosen, MediaInspector.optionForPreset(preset))
                        Toast.makeText(context, "${strings.batchQueuedToast}: $count", Toast.LENGTH_SHORT).show()
                        items.clear()
                        inputText = ""
                        onQueuedNavigateDownloads()
                    },
                contentAlignment = Alignment.Center
            ) {
                Text(
                    text = "${strings.queueSelected} ($selectedCount)",
                    color = VeloColors.OnAccent,
                    fontWeight = FontWeight.Bold,
                    fontSize = 14.sp
                )
            }
        }
    }
}
