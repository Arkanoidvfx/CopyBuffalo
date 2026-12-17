package com.arkanoid.copybuffalo

import android.app.PendingIntent
import android.content.Intent
import android.os.Build
import android.service.quicksettings.TileService

/** "Send clipboard to PC" tile: opens the transparent SendActivity, which reads the clipboard once it has focus. */
class SendTileService : TileService() {
    override fun onClick() {
        val intent = Intent(this, ClipboardActivity::class.java)
            .setAction(SendActivity.ACTION_SEND_CLIPBOARD)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (Build.VERSION.SDK_INT >= 34) {
            startActivityAndCollapse(PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
        } else {
            @Suppress("DEPRECATION")
            startActivityAndCollapse(intent)
        }
    }
}
