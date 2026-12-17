package com.arkanoid.copybuffalo

import android.os.Bundle
import android.widget.Button
import android.widget.EditText
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlin.concurrent.thread

/** Pairing screen: scan the PC's QR code or type host, port and code; Test pings the PC. */
class MainActivity : AppCompatActivity() {
    private lateinit var host: EditText
    private lateinit var port: EditText
    private lateinit var token: EditText
    private lateinit var status: TextView

    private val scanner = registerForActivityResult(ScanContract()) { result ->
        val pairing = result.contents?.let(Pc::parseQr)
        if (pairing == null) { status.text = getString(R.string.qr_not_ours); return@registerForActivityResult }
        show(pairing)
        Pc.save(this, pairing)
        test(pairing)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        host = findViewById(R.id.host); port = findViewById(R.id.port); token = findViewById(R.id.token); status = findViewById(R.id.status)
        show(Pc.load(this))
        findViewById<Button>(R.id.scan).setOnClickListener {
            scanner.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setBeepEnabled(false).setOrientationLocked(false)
                .setPrompt(getString(R.string.scan_prompt)))
        }
        findViewById<Button>(R.id.save).setOnClickListener { typed()?.let { Pc.save(this, it); status.text = getString(R.string.saved) } }
        findViewById<Button>(R.id.test).setOnClickListener { typed()?.let { Pc.save(this, it); test(it) } }
    }

    private fun show(p: Pc.Pairing) { host.setText(p.host); port.setText(p.port.toString()); token.setText(p.token) }

    /** Fields as a pairing, or null with the reason in the status line. Keeps bad input out of the saved settings. */
    private fun typed(): Pc.Pairing? {
        val p = Pc.Pairing(host.text.toString().trim(), port.text.toString().trim().toIntOrNull() ?: 0, token.text.toString().trim())
        if (!p.complete) { status.text = getString(R.string.incomplete); return null }
        return p
    }

    private fun test(p: Pc.Pairing) {
        status.text = getString(R.string.testing)
        thread {
            val error = Pc.ping(p)
            runOnUiThread { status.text = error ?: getString(R.string.pc_ok, p.host) }
        }
    }
}
