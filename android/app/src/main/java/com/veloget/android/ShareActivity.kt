package com.veloget.android

import android.content.Intent
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import com.veloget.android.core.DownloadRepository
import com.veloget.android.core.UrlExtractor
import com.veloget.android.i18n.stringsFor
import com.veloget.android.ui.components.QualitySheetContent
import com.veloget.android.ui.theme.VeloGetTheme

class ShareActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()

        val rawText = when (intent?.action) {
            Intent.ACTION_SEND -> intent.getStringExtra(Intent.EXTRA_TEXT)
            else -> null
        }
        val url = UrlExtractor.extractUrl(rawText)
        val langCode = DownloadRepository.language.value
        val strings = stringsFor(langCode)

        if (url == null) {
            Toast.makeText(this, strings.invalidUrl, Toast.LENGTH_SHORT).show()
            finish()
            return
        }

        setContent {
            val lang by DownloadRepository.language.collectAsState()
            val preferredQuality by DownloadRepository.preferredQuality.collectAsState()
            val activeStrings = remember(lang) { stringsFor(lang) }

            VeloGetTheme(lang) {
                Box(
                    modifier = Modifier
                        .fillMaxSize()
                        .background(Color.Transparent)
                        .clickable(
                            interactionSource = remember { MutableInteractionSource() },
                            indication = null,
                            onClick = { finish() }
                        ),
                    contentAlignment = Alignment.BottomCenter
                ) {
                    Box(
                        modifier = Modifier
                            .navigationBarsPadding()
                            .clickable(
                                interactionSource = remember { MutableInteractionSource() },
                                indication = null,
                                onClick = { }
                            )
                    ) {
                        QualitySheetContent(
                            url = url,
                            strings = activeStrings,
                            preferredQuality = preferredQuality,
                            onSelect = { title, option, thumb, dur ->
                                DownloadRepository.enqueue(this@ShareActivity, url, title, option, thumb, dur)
                                Toast.makeText(this@ShareActivity, activeStrings.startedToast, Toast.LENGTH_SHORT).show()
                                finish()
                            },
                            onClose = { finish() }
                        )
                    }
                }
            }
        }
    }
}
