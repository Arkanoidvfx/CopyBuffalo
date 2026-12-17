package com.arkanoid.copybuffalo

import android.app.Activity
import android.content.ClipboardManager
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import java.io.ByteArrayOutputStream
import kotlin.concurrent.thread

/**
 * Transparent activity: share sheet target (ACTION_SEND with text or an image) and Quick Settings tile target (ACTION_SEND_CLIPBOARD, text only).
 * Clipboard reads need window focus on Android 10+, so the tile path waits for onWindowFocusChanged.
 */
class ClipboardActivity : SendActivity()

open class SendActivity : Activity() {
    companion object {
        const val ACTION_SEND_CLIPBOARD = "com.arkanoid.copybuffalo.SEND_CLIPBOARD"
        private const val MAX_IMAGE_BYTES = 32 * 1024 * 1024 // the PC refuses anything larger anyway
        private const val MAX_REENCODE_PIXELS = 16_000_000L
    }

    private var pending = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (savedInstanceState != null) { finish(); return }
        if (!Pc.load(this).complete) {
            toast(getString(R.string.unpaired_body))
            startActivity(Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP))
            finish()
            return
        }
        when {
            intent.action == Intent.ACTION_SEND && intent.type?.startsWith("image/") == true -> sendImage(streamUri())
            intent.action == Intent.ACTION_SEND -> send(intent.getCharSequenceExtra(Intent.EXTRA_TEXT)?.toString())
            this is ClipboardActivity && intent.action == ACTION_SEND_CLIPBOARD -> pending = true
            else -> finish()
        }
    }

    private fun streamUri(): Uri? =
        if (Build.VERSION.SDK_INT >= 33) intent.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
        else @Suppress("DEPRECATION") intent.getParcelableExtra(Intent.EXTRA_STREAM)

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (!hasFocus || !pending) return
        pending = false
        val clip = (getSystemService(CLIPBOARD_SERVICE) as ClipboardManager).primaryClip
        send(clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.text?.toString())
    }

    private fun send(text: String?) {
        if (text.isNullOrBlank()) { toast(getString(R.string.nothing_to_send)); finish(); return }
        thread {
            val error = Pc.send(this, text)?.let { Pc.message(this, it) }
            runOnUiThread { toast(error ?: getString(R.string.sent_to_pc)); finish() }
        }
    }

    /** PNG and JPEG go through untouched; anything else (WebP, HEIC, …) is decoded and re-encoded as JPEG. */
    private fun sendImage(uri: Uri?) {
        if (uri == null || uri.scheme != "content") { toast(getString(R.string.image_unreadable)); finish(); return }
        thread {
            val error = try {
                val mime = contentResolver.getType(uri)
                val bytes = contentResolver.openInputStream(uri)?.use { input ->
                    val out = ByteArrayOutputStream()
                    val buffer = ByteArray(65536)
                    while (true) {
                        val count = input.read(buffer)
                        if (count < 0) break
                        if (out.size() + count > MAX_IMAGE_BYTES) {
                            runOnUiThread { toast(getString(R.string.image_too_large)); finish() }
                            return@thread
                        }
                        out.write(buffer, 0, count)
                    }
                    out.toByteArray()
                }
                when {
                    bytes == null || bytes.isEmpty() -> getString(R.string.image_unreadable)
                    mime == "image/png" || mime == "image/jpeg" -> Pc.sendImage(this, bytes, mime)?.let { Pc.message(this, it) }
                    else -> {
                        val jpeg = reencode(bytes)
                        if (jpeg == null) getString(R.string.image_unreadable)
                        else Pc.sendImage(this, jpeg, "image/jpeg")?.let { Pc.message(this, it) }
                    }
                }
            } catch (e: Exception) { getString(R.string.image_unreadable) }
            runOnUiThread { toast(error ?: getString(R.string.sent_to_pc)); finish() }
        }
    }

    private fun reencode(bytes: ByteArray): ByteArray? {
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null
        val options = BitmapFactory.Options()
        while ((bounds.outWidth.toLong() * bounds.outHeight) / (options.inSampleSize.toLong() * options.inSampleSize) > MAX_REENCODE_PIXELS) options.inSampleSize *= 2
        val bitmap = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options) ?: return null
        return ByteArrayOutputStream().also { bitmap.compress(Bitmap.CompressFormat.JPEG, 92, it); bitmap.recycle() }.toByteArray()
    }

    private fun toast(message: String) = Toast.makeText(applicationContext, message, Toast.LENGTH_SHORT).show()
}
