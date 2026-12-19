package com.veloget.android.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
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
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Bolt
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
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
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import com.veloget.android.R
import com.veloget.android.VeloGetApp
import com.veloget.android.core.DownloadRepository
import com.veloget.android.core.InspectedMedia
import com.veloget.android.core.MediaInspector
import com.veloget.android.core.MediaOption
import com.veloget.android.core.UrlExtractor
import com.veloget.android.core.formatBytes
import com.veloget.android.core.formatDuration
import com.veloget.android.i18n.AppStrings
import com.veloget.android.ui.theme.VeloColors

@Composable
fun QualitySheetContent(
    url: String,
    strings: AppStrings,
    preferredQuality: String,
    onSelect: (title: String?, option: MediaOption, thumbnailUrl: String?, durationSeconds: Long?) -> Unit,
    onClose: () -> Unit,
    modifier: Modifier = Modifier
) {
    val context = LocalContext.current
    val app = context.applicationContext as VeloGetApp
    val platform = remember(url) { UrlExtractor.detectPlatform(url) }

    var media by remember(url) { mutableStateOf<InspectedMedia?>(MediaInspector.getCached(url)) }
    var error by remember(url) { mutableStateOf<String?>(null) }
    var loading by remember(url) { mutableStateOf(media == null) }
    var preparingEngine by remember(url) { mutableStateOf(false) }

    var audioTab by remember(url) { mutableStateOf(preferredQuality == "mp3" || preferredQuality == "m4a") }
    var videoContainer by remember(url) { mutableStateOf(if (preferredQuality.startsWith("mkv")) "mkv" else "mp4") }
    var selectedId by remember(url) { mutableStateOf("") }

    LaunchedEffect(url) {
        if (media != null) {
            loading = false
            return@LaunchedEffect
        }
        loading = true
        error = null
        if (!app.engineReady.isCompleted) {
            preparingEngine = true
        }
        val ready = app.engineReady.await()
        preparingEngine = false
        if (ready.isFailure) {
            loading = false
            error = ready.exceptionOrNull()?.message ?: "Media engine failed to initialize."
            return@LaunchedEffect
        }
        runCatching { MediaInspector.inspect(context, url) }
            .onSuccess {
                media = it
                loading = false
            }
            .onFailure {
                error = it.message ?: "Inspection failed."
                loading = false
            }
    }

    val currentMedia = media
    val videoOptions = remember(currentMedia) {
        currentMedia?.options?.filter { !it.isAudioOnly }.orEmpty()
    }
    val audioOptions = remember(currentMedia) {
        currentMedia?.options?.filter { it.isAudioOnly }.orEmpty()
    }

    val effectiveAudioTab = when {
        audioTab && audioOptions.isNotEmpty() -> true
        !audioTab && videoOptions.isNotEmpty() -> false
        audioOptions.isNotEmpty() -> true
        else -> false
    }

    val hasMp4 = videoOptions.any { it.container == "mp4" }
    val hasMkv = videoOptions.any { it.container == "mkv" }
    val effectiveContainer = when {
        videoContainer == "mkv" && hasMkv -> "mkv"
        videoContainer == "mp4" && hasMp4 -> "mp4"
        hasMp4 -> "mp4"
        else -> "mkv"
    }

    val visibleOptions = remember(currentMedia, effectiveAudioTab, effectiveContainer) {
        if (effectiveAudioTab) audioOptions
        else videoOptions.filter { it.container == effectiveContainer }
    }

    LaunchedEffect(visibleOptions, preferredQuality) {
        if (visibleOptions.isEmpty()) {
            selectedId = ""
            return@LaunchedEffect
        }
        if (visibleOptions.any { it.id == selectedId }) return@LaunchedEffect
        val exact = visibleOptions.firstOrNull { it.id == preferredQuality }
        if (exact != null) {
            selectedId = exact.id
            return@LaunchedEffect
        }
        val prefHeight = Regex("""-(\d{2,5})$""").find(preferredQuality)?.groupValues?.get(1)?.toIntOrNull()
        val bestMatch = if (!effectiveAudioTab && prefHeight != null) {
            visibleOptions.filter { (it.displayHeight ?: 0) in 1..prefHeight }.maxByOrNull { it.displayHeight ?: 0 }
        } else {
            null
        }
        selectedId = bestMatch?.id ?: visibleOptions.first().id
    }

    Surface(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp),
        color = VeloColors.Surface,
        border = BorderStroke(1.dp, VeloColors.Border)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 14.dp)
        ) {
            // Drag handle
            Box(
                modifier = Modifier
                    .align(Alignment.CenterHorizontally)
                    .width(42.dp)
                    .height(4.dp)
                    .clip(RoundedCornerShape(50))
                    .background(VeloColors.Border)
            )
            Spacer(Modifier.height(12.dp))

            // Header with Thumbnail
            Row(
                verticalAlignment = Alignment.CenterVertically,
                modifier = Modifier.fillMaxWidth()
            ) {
                val thumbUrl = currentMedia?.thumbnailUrl
                val durationSec = currentMedia?.durationSeconds
                if (!thumbUrl.isNullOrBlank()) {
                    Box(
                        modifier = Modifier
                            .width(96.dp)
                            .height(58.dp)
                            .clip(RoundedCornerShape(10.dp))
                            .background(VeloColors.Card)
                    ) {
                        AsyncImage(
                            model = thumbUrl,
                            contentDescription = null,
                            contentScale = ContentScale.Crop,
                            modifier = Modifier.fillMaxSize()
                        )
                        val dur = formatDuration(durationSec)
                        if (dur.isNotEmpty()) {
                            CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                Text(
                                    text = dur,
                                    color = Color.White,
                                    fontSize = 10.sp,
                                    fontWeight = FontWeight.Bold,
                                    modifier = Modifier
                                        .align(Alignment.BottomEnd)
                                        .padding(4.dp)
                                        .clip(RoundedCornerShape(4.dp))
                                        .background(Color.Black.copy(alpha = 0.72f))
                                        .padding(horizontal = 4.dp, vertical = 1.dp)
                                )
                            }
                        }
                    }
                } else {
                    Image(
                        painter = painterResource(R.drawable.veloget_logo),
                        contentDescription = null,
                        modifier = Modifier
                            .size(40.dp)
                            .clip(RoundedCornerShape(10.dp))
                    )
                }
                Spacer(Modifier.width(10.dp))
                Column(modifier = Modifier.weight(1f)) {
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        Surface(
                            color = VeloColors.Cyan.copy(alpha = 0.14f),
                            shape = RoundedCornerShape(6.dp),
                            border = BorderStroke(1.dp, VeloColors.Cyan.copy(alpha = 0.35f))
                        ) {
                            Text(
                                text = platform.displayName,
                                color = VeloColors.Cyan,
                                fontSize = 10.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier.padding(horizontal = 6.dp, vertical = 2.dp)
                            )
                        }
                        if (currentMedia?.fromCache == true) {
                            Text(
                                text = "⚡ ${strings.readyInstantly}",
                                color = VeloColors.Emerald,
                                fontSize = 10.5.sp,
                                fontWeight = FontWeight.SemiBold
                            )
                        }
                    }
                    Spacer(Modifier.height(3.dp))
                    if (currentMedia != null) {
                        Text(
                            text = currentMedia.title,
                            color = VeloColors.TextPrimary,
                            fontSize = 13.5.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 2,
                            overflow = TextOverflow.Ellipsis
                        )
                        if (!currentMedia.uploader.isNullOrBlank()) {
                            Text(
                                text = currentMedia.uploader,
                                color = VeloColors.TextMuted,
                                fontSize = 11.sp,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                    } else {
                        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                            Text(
                                text = url,
                                color = VeloColors.TextPrimary,
                                fontSize = 12.5.sp,
                                fontWeight = FontWeight.SemiBold,
                                maxLines = 2,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                    }
                }
                IconButton(onClick = onClose) {
                    Icon(Icons.Default.Close, contentDescription = strings.close, tint = VeloColors.TextMuted)
                }
            }

            Spacer(Modifier.height(12.dp))

            // Instant 1-tap buttons
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                Button(
                    onClick = {
                        onSelect(
                            currentMedia?.title,
                            MediaInspector.quickBestOption(),
                            currentMedia?.thumbnailUrl,
                            currentMedia?.durationSeconds
                        )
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
                    Text(strings.quickBest, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis, fontSize = 12.sp)
                }
                OutlinedButton(
                    onClick = {
                        onSelect(
                            currentMedia?.title,
                            MediaInspector.quickAudioMp3Option(),
                            currentMedia?.thumbnailUrl,
                            currentMedia?.durationSeconds
                        )
                    },
                    border = BorderStroke(1.dp, VeloColors.Border),
                    shape = RoundedCornerShape(12.dp)
                ) {
                    Icon(Icons.Default.MusicNote, contentDescription = null, tint = VeloColors.Cyan, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text("MP3", color = VeloColors.TextPrimary, fontWeight = FontWeight.SemiBold, fontSize = 12.sp)
                }
            }

            Spacer(Modifier.height(14.dp))

            when {
                loading -> {
                    Surface(
                        color = VeloColors.Card,
                        shape = RoundedCornerShape(12.dp),
                        border = BorderStroke(1.dp, VeloColors.Border),
                        modifier = Modifier.fillMaxWidth()
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            modifier = Modifier.padding(14.dp)
                        ) {
                            CircularProgressIndicator(
                                color = VeloColors.Cyan,
                                strokeWidth = 2.5.dp,
                                modifier = Modifier.size(20.dp)
                            )
                            Spacer(Modifier.width(12.dp))
                            Text(
                                text = if (preparingEngine) strings.preparingEngine else strings.inspecting,
                                color = VeloColors.TextMuted,
                                fontSize = 13.sp
                            )
                        }
                    }
                }
                error != null -> {
                    Surface(
                        color = VeloColors.Danger.copy(alpha = 0.12f),
                        shape = RoundedCornerShape(12.dp),
                        border = BorderStroke(1.dp, VeloColors.Danger.copy(alpha = 0.4f)),
                        modifier = Modifier.fillMaxWidth()
                    ) {
                        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                            Text(
                                text = error!!,
                                color = Color(0xFFFFE4E6),
                                fontSize = 12.sp,
                                modifier = Modifier.padding(12.dp)
                            )
                        }
                    }
                }
                currentMedia != null -> {
                    if (videoOptions.isNotEmpty() && audioOptions.isNotEmpty()) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(10.dp))
                                .background(VeloColors.Background)
                                .padding(3.dp),
                            horizontalArrangement = Arrangement.spacedBy(4.dp)
                        ) {
                            TabButton(
                                text = strings.videoTab,
                                selected = !effectiveAudioTab,
                                onClick = { audioTab = false; selectedId = "" },
                                modifier = Modifier.weight(1f)
                            )
                            TabButton(
                                text = strings.audioTab,
                                selected = effectiveAudioTab,
                                onClick = { audioTab = true; selectedId = "" },
                                modifier = Modifier.weight(1f)
                            )
                        }
                        Spacer(Modifier.height(10.dp))
                    }

                    if (!effectiveAudioTab && hasMp4 && hasMkv) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Text(strings.formatLabel, color = VeloColors.TextMuted, fontSize = 12.sp)
                            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                ContainerPill("MP4", effectiveContainer == "mp4") { videoContainer = "mp4"; selectedId = "" }
                                ContainerPill("MKV", effectiveContainer == "mkv") { videoContainer = "mkv"; selectedId = "" }
                            }
                        }
                        Spacer(Modifier.height(8.dp))
                    }

                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(max = 240.dp)
                            .verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(6.dp)
                    ) {
                        visibleOptions.forEach { option ->
                            val selected = option.id == selectedId
                            val badgeColor = when (option.badge) {
                                "4K", "2K" -> VeloColors.Amber
                                "MP3", "M4A" -> Color(0xFFC4B5FD)
                                else -> VeloColors.Cyan
                            }
                            Surface(
                                color = if (selected) VeloColors.Emerald.copy(alpha = 0.14f) else VeloColors.Card,
                                shape = RoundedCornerShape(12.dp),
                                border = BorderStroke(1.dp, if (selected) VeloColors.Emerald else VeloColors.Border),
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .clickable { selectedId = option.id }
                            ) {
                                Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp)
                                ) {
                                    Surface(
                                        color = VeloColors.Background,
                                        shape = RoundedCornerShape(6.dp),
                                        border = BorderStroke(1.dp, badgeColor.copy(alpha = 0.4f))
                                    ) {
                                        Text(
                                            text = option.badge,
                                            color = badgeColor,
                                            fontSize = 11.sp,
                                            fontWeight = FontWeight.Bold,
                                            modifier = Modifier.padding(horizontal = 7.dp, vertical = 2.dp)
                                        )
                                    }
                                    Spacer(Modifier.width(10.dp))
                                    val label = when {
                                        option.isAudioOnly -> "${strings.audioTab} · ${option.container.uppercase()}"
                                        option.displayHeight != null -> "${option.displayHeight}p ${option.container.uppercase()}"
                                        else -> "${strings.originalQuality} · ${option.container.uppercase()}"
                                    }
                                    Text(
                                        text = label,
                                        color = VeloColors.TextPrimary,
                                        fontSize = 13.5.sp,
                                        fontWeight = FontWeight.SemiBold,
                                        modifier = Modifier.weight(1f)
                                    )
                                    val sizeText = formatBytes(option.approximateSize)
                                    if (sizeText.isNotEmpty()) {
                                        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                                            Text("≈ $sizeText", color = VeloColors.TextMuted, fontSize = 12.sp)
                                        }
                                    }
                                }
                            }
                        }
                    }

                    Spacer(Modifier.height(12.dp))

                    val chosen = visibleOptions.firstOrNull { it.id == selectedId }
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(46.dp)
                            .clip(RoundedCornerShape(12.dp))
                            .background(Brush.horizontalGradient(listOf(VeloColors.Cyan, VeloColors.Emerald)))
                            .clickable(enabled = chosen != null) {
                                if (chosen != null) {
                                    DownloadRepository.setPreferredQuality(chosen.id)
                                    onSelect(
                                        currentMedia.title,
                                        chosen,
                                        currentMedia.thumbnailUrl,
                                        currentMedia.durationSeconds
                                    )
                                }
                            },
                        contentAlignment = Alignment.Center
                    ) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Icon(Icons.Default.Download, contentDescription = null, tint = VeloColors.OnAccent, modifier = Modifier.size(18.dp))
                            Spacer(Modifier.width(6.dp))
                            Text(strings.download, color = VeloColors.OnAccent, fontWeight = FontWeight.Bold, fontSize = 14.sp)
                        }
                    }
                }
            }
            Spacer(Modifier.height(8.dp))
        }
    }
}

@Composable
private fun TabButton(text: String, selected: Boolean, onClick: () -> Unit, modifier: Modifier = Modifier) {
    Surface(
        color = if (selected) VeloColors.Card else Color.Transparent,
        shape = RoundedCornerShape(8.dp),
        border = if (selected) BorderStroke(1.dp, VeloColors.Cyan.copy(alpha = 0.35f)) else null,
        modifier = modifier.clickable(onClick = onClick)
    ) {
        Box(contentAlignment = Alignment.Center, modifier = Modifier.padding(vertical = 7.dp)) {
            Text(
                text = text,
                color = if (selected) VeloColors.TextPrimary else VeloColors.TextMuted,
                fontSize = 13.sp,
                fontWeight = FontWeight.SemiBold
            )
        }
    }
}

@Composable
private fun ContainerPill(text: String, selected: Boolean, onClick: () -> Unit) {
    Surface(
        color = if (selected) VeloColors.Cyan.copy(alpha = 0.16f) else VeloColors.Card,
        shape = RoundedCornerShape(50),
        border = BorderStroke(1.dp, if (selected) VeloColors.Cyan else VeloColors.Border),
        modifier = Modifier.clickable(onClick = onClick)
    ) {
        Text(
            text = text,
            color = if (selected) VeloColors.Cyan else VeloColors.TextMuted,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp)
        )
    }
}
