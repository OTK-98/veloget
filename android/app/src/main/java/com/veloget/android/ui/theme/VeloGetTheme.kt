package com.veloget.android.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.LayoutDirection
import com.veloget.android.i18n.SUPPORTED_LANGUAGES

object VeloColors {
    val Background = Color(0xFF0B1220)
    val Surface = Color(0xFF111B2E)
    val Card = Color(0xFF18253C)
    val Border = Color(0xFF26354D)
    val Cyan = Color(0xFF22D3EE)
    val Emerald = Color(0xFF34D399)
    val TextPrimary = Color(0xFFF1F5F9)
    val TextMuted = Color(0xFF94A3B8)
    val Danger = Color(0xFFFB7185)
    val Amber = Color(0xFFFBBF24)
    val OnAccent = Color(0xFF042F2E)
}

private val VeloDarkColorScheme = darkColorScheme(
    primary = VeloColors.Emerald,
    onPrimary = VeloColors.OnAccent,
    secondary = VeloColors.Cyan,
    onSecondary = VeloColors.OnAccent,
    background = VeloColors.Background,
    onBackground = VeloColors.TextPrimary,
    surface = VeloColors.Surface,
    onSurface = VeloColors.TextPrimary,
    surfaceVariant = VeloColors.Card,
    onSurfaceVariant = VeloColors.TextMuted,
    outline = VeloColors.Border,
    error = VeloColors.Danger
)

@Composable
fun VeloGetTheme(languageCode: String = "en", content: @Composable () -> Unit) {
    val isRtl = SUPPORTED_LANGUAGES.firstOrNull { it.code == languageCode }?.isRtl == true
    val direction = if (isRtl) LayoutDirection.Rtl else LayoutDirection.Ltr
    CompositionLocalProvider(LocalLayoutDirection provides direction) {
        MaterialTheme(
            colorScheme = VeloDarkColorScheme,
            content = content
        )
    }
}
