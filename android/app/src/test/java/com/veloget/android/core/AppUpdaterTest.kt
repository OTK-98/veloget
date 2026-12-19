package com.veloget.android.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class AppUpdaterTest {

    @Test
    fun comparesSemVerVersionsAccurately() {
        assertTrue(AppUpdater.isNewerVersion("v1.2.1", "1.2.0"))
        assertTrue(AppUpdater.isNewerVersion("v2.0.0", "1.9.9"))
        assertTrue(AppUpdater.isNewerVersion("1.10.0", "1.2.0"))
        assertTrue(AppUpdater.isNewerVersion("v1.2.0.1", "1.2.0"))
        assertFalse(AppUpdater.isNewerVersion("v1.2.0", "1.2.0"))
        assertFalse(AppUpdater.isNewerVersion("v1.1.1", "1.2.0"))
        assertFalse(AppUpdater.isNewerVersion("invalid", "1.2.0"))
        assertFalse(AppUpdater.isNewerVersion("v1.2.0-beta1", "1.2.0"))
    }

    @Test
    fun parsesYtDlpProgressSpeedAndSize() {
        val line1 = "[download]  45.2% of   28.45MiB at    4.12MiB/s ETA 00:03"
        val p1 = parseYtDlpProgressLine(line1)
        assertEquals("28.45MiB", p1?.totalSize)
        assertEquals("4.12MiB/s", p1?.speed)

        val line2 = "[download]  12.0% of ~ 12.3MiB at  850.00KiB/s ETA 00:10"
        val p2 = parseYtDlpProgressLine(line2)
        assertEquals("12.3MiB", p2?.totalSize)
        assertEquals("850.00KiB/s", p2?.speed)

        assertNull(parseYtDlpProgressLine("[Merger] Merging formats into media.mp4"))
    }

    @Test
    fun formatsDurationsCleanly() {
        assertEquals("03:49", formatDuration(229))
        assertEquals("1:02:05", formatDuration(3725))
        assertEquals("", formatDuration(null))
        assertEquals("", formatDuration(0))
    }
}
