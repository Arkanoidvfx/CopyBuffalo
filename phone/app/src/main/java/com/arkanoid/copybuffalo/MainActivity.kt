package com.arkanoid.copybuffalo

import android.Manifest
import android.app.StatusBarManager
import android.content.ActivityNotFoundException
import android.content.ComponentName
import android.content.Intent
import android.graphics.drawable.Icon
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.view.View
import android.view.WindowManager
import android.widget.EditText
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.isVisible
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.journeyapps.barcodescanner.CaptureActivity
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlin.concurrent.thread

class PairScanner : CaptureActivity() {
    override fun onCreate(state: Bundle?) {
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        super.onCreate(state)
        ViewCompat.setOnApplyWindowInsetsListener(findViewById(android.R.id.content)) { content, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            content.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            insets
        }
    }
}

class MainActivity : AppCompatActivity() {
    private var busy = false
    private var connected = false
    private var switching = false
    private fun view(id: Int) = findViewById<View>(id)
    private fun label(id: Int) = findViewById<TextView>(id)
    private fun dialog() = MaterialAlertDialogBuilder(this).setNegativeButton(R.string.cancel, null)

    private val scanner = registerForActivityResult(ScanContract()) { result ->
        val data = result.contents ?: return@registerForActivityResult
        val pairing = Pc.parseQr(data)
        if (pairing == null) status(getString(R.string.qr_not_ours)) else checkPc(pairing)
    }

    private val camera = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) {
            scanner.launch(ScanOptions().setCaptureActivity(PairScanner::class.java)
                .setDesiredBarcodeFormats(ScanOptions.QR_CODE).setBeepEnabled(false)
                .setOrientationLocked(false).setPrompt(getString(R.string.scan_prompt)))
        } else {
            dialog().setMessage(R.string.camera_help).setPositiveButton(R.string.manual) { _, _ -> manual() }
                .setNeutralButton(R.string.permission) { _, _ ->
                    startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:$packageName")))
                }.show()
        }
    }

    private val photo = registerForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        if (uri != null) startActivity(Intent(this, SendActivity::class.java)
            .setAction(Intent.ACTION_SEND).setType("image/*").putExtra(Intent.EXTRA_STREAM, uri))
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        ViewCompat.setOnApplyWindowInsetsListener(view(R.id.page)) { page, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
            page.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            insets
        }
        val dp = resources.displayMetrics.density
        view(R.id.body).addOnLayoutChangeListener { body, _, _, _, _, _, _, _, _ ->
            val side = maxOf(24 * dp, (body.width - 450 * dp) / 2).toInt()
            if (side != body.paddingLeft) body.setPadding(side, body.paddingTop, side, body.paddingBottom)
        }
        view(R.id.help).setOnClickListener {
            MaterialAlertDialogBuilder(this).setTitle(R.string.help_title).setMessage(R.string.help_text)
                .setPositiveButton(R.string.done, null).show()
        }
        view(R.id.scan).setOnClickListener { camera.launch(Manifest.permission.CAMERA) }
        view(R.id.manual).setOnClickListener { manual() }
        view(R.id.clipboard).setOnClickListener {
            status(null)
            startActivity(Intent(this, ClipboardActivity::class.java).setAction(SendActivity.ACTION_SEND_CLIPBOARD))
        }
        view(R.id.photo).setOnClickListener {
            status(null)
            try { photo.launch("image/*") }
            catch (_: ActivityNotFoundException) { status(getString(R.string.photo_unavailable)) }
        }
        view(R.id.tile).setOnClickListener { addTile() }
        view(R.id.test).setOnClickListener { checkPc(Pc.load(this), sendTest = true) }
        view(R.id.retry).setOnClickListener { switching = false; checkPc(Pc.load(this)) }
        view(R.id.change).setOnClickListener {
            if (connected) {
                switching = true
                render(false)
                view(R.id.page).scrollTo(0, 0)
            }
            else dialog().setMessage(R.string.forget_question).setPositiveButton(R.string.forget) { _, _ ->
                switching = false
                Pc.forget(this)
                render(false)
            }.show()
        }
        val saved = Pc.load(this)
        render(false)
        if (saved.complete) checkPc(saved)
    }

    override fun onRestart() {
        super.onRestart()
        if (connected && !busy) checkPc(Pc.load(this))
    }

    private fun render(online: Boolean, message: String? = null) {
        val pc = Pc.load(this)
        connected = online
        if (online) switching = false
        label(R.id.title).setText(when {
            online -> R.string.connected
            switching -> R.string.switch_pc
            pc.complete -> R.string.offline
            else -> R.string.headline
        })
        label(R.id.subtitle).text = when {
            online -> getString(R.string.connected_note, pc.host)
            switching -> getString(R.string.change_note)
            pc.complete -> getString(R.string.offline_note, pc.host)
            else -> getString(R.string.intro)
        }
        findViewById<LinkArt>(R.id.art).display(online)
        view(R.id.paired).isVisible = online
        view(R.id.setup).isVisible = !online
        view(R.id.scan).isVisible = !online
        view(R.id.manual).isVisible = !online
        view(R.id.change).isVisible = pc.complete
        label(R.id.change).setText(if (online) R.string.switch_pc else R.string.forget)
        label(R.id.retry).setText(if (switching) R.string.cancel_change else R.string.retry)
        view(R.id.retry).isVisible = !online && pc.complete
        label(R.id.privacy).setText(if (online) R.string.private_note else R.string.connect_prompt)
        status(message)
    }

    private fun status(text: String?, success: Boolean = false) {
        label(R.id.status).apply {
            isVisible = text != null
            setTextColor(getColor(if (success) R.color.success else R.color.accent))
            this.text = text
        }
    }

    private fun checkPc(pc: Pc.Pairing, sendTest: Boolean = false) {
        if (busy) return
        fun working(value: Boolean) {
            busy = value
            view(R.id.progress).isVisible = value
            for (id in listOf(R.id.scan, R.id.manual, R.id.test, R.id.retry, R.id.change, R.id.clipboard, R.id.photo))
                view(id).isEnabled = !value
        }
        working(true)
        status(getString(if (sendTest) R.string.sending else R.string.testing))
        if (!connected) label(R.id.title).setText(R.string.checking_pc)
        thread {
            val error = if (sendTest) Pc.send(this, getString(R.string.test_text)) else Pc.ping(pc)
            runOnUiThread {
                if (isFinishing || isDestroyed) return@runOnUiThread
                working(false)
                when {
                    error != null -> render(false, Pc.message(this, error))
                    sendTest -> status(getString(R.string.sent_test), success = true)
                    else -> {
                        if (connected) status(null)
                        else {
                            Pc.save(this, pc)
                            render(true)
                            view(R.id.page).scrollTo(0, 0)
                        }
                    }
                }
            }
        }
    }

    private fun manual() {
        val form = layoutInflater.inflate(R.layout.manual, null)
        val host = form.findViewById<EditText>(R.id.host)
        val port = form.findViewById<EditText>(R.id.port)
        val token = form.findViewById<EditText>(R.id.token)
        val saved = Pc.load(this)
        host.setText(saved.host)
        port.setText(saved.port.toString())
        val prompt = dialog().setTitle(R.string.manual).setView(form).setPositiveButton(R.string.connect, null).create()
        prompt.window?.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        prompt.show()
        prompt.getButton(android.app.AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val code = token.text.toString().trim()
            val pc = Pc.parseQr(code) ?: Pc.Pairing(host.text.toString().trim(), port.text.toString().toIntOrNull() ?: 0, code)
            if (!pc.complete) token.error = getString(R.string.incomplete)
            else { prompt.dismiss(); checkPc(pc) }
        }
    }

    private fun addTile() {
        fun instructions() {
            MaterialAlertDialogBuilder(this).setMessage(R.string.shortcut_help).setPositiveButton(R.string.done, null).show()
        }
        if (Build.VERSION.SDK_INT < 33) return instructions()
        getSystemService(StatusBarManager::class.java).requestAddTileService(
            ComponentName(this, SendTileService::class.java), getString(R.string.tile_label),
            Icon.createWithResource(this, R.drawable.ic_tile), mainExecutor
        ) { result ->
            if (isDestroyed || isFinishing) return@requestAddTileService
            when (result) {
                StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ADDED,
                StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED -> status(getString(R.string.shortcut_done), true)
                StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_NOT_ADDED -> Unit
                else -> instructions()
            }
        }
    }
}
