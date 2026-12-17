package com.arkanoid.copybuffalo

import android.content.Context
import android.os.Build
import org.json.JSONObject
import java.io.IOException
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager
import java.net.URL

/** Pairing data and the requests the PC understands: POST /clip (JSON text), POST /image (raw PNG/JPEG), GET /ping. Blocking; call off the main thread. */
object Pc {
    private const val PREFS = "pc"
    const val DEFAULT_PORT = 48612

    data class Pairing(val host: String, val port: Int, val token: String) {
        val complete get() = host.matches(Regex("[a-zA-Z0-9.-]+")) && port in 1..65535 && token.matches(Regex("[0-9a-fA-F]{96}"))
    }

    fun load(ctx: Context): Pairing {
        val p = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        return Pairing(p.getString("host", "") ?: "", p.getInt("port", DEFAULT_PORT), p.getString("token", "") ?: "")
    }

    fun save(ctx: Context, pairing: Pairing) =
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
            .putString("host", pairing.host.trim()).putInt("port", pairing.port).putString("token", pairing.token.trim()).apply()

    /** QR payload from the PC: {"host":"192.168.0.14","port":48612,"tlsCode":"<32 hex bearer + 64 hex certificate SHA-256>"}; null when it is not ours. */
    fun parseQr(text: String): Pairing? = try {
        val o = JSONObject(text)
        val pairing = Pairing(o.getString("host"), o.optInt("port", DEFAULT_PORT), o.getString("tlsCode"))
        if (pairing.complete) pairing else null
    } catch (_: Exception) { null }

    /** Sends [text]; returns null on success or a short error message. */
    fun send(ctx: Context, text: String): String? {
        val body = JSONObject().put("text", text).put("device", Build.MODEL).toString()
        return request(load(ctx), "POST", "/clip", body.toByteArray(Charsets.UTF_8), "application/json; charset=utf-8")
    }

    /** Sends a PNG or JPEG as is; [mime] is image/png or image/jpeg. */
    fun sendImage(ctx: Context, bytes: ByteArray, mime: String): String? =
        request(load(ctx), "POST", "/image", bytes, mime)

    fun ping(pairing: Pairing): String? = request(pairing, "GET", "/ping", null, null)

    private fun request(pairing: Pairing, method: String, path: String, body: ByteArray?, contentType: String?): String? {
        if (!pairing.complete) return "Not paired: open CopyBuffalo Phone and scan the PC's QR code"
        return try {
            val pin = pairing.token.drop(32).chunked(2).map { it.toInt(16).toByte() }.toByteArray()
            fun matches(cert: X509Certificate) =
                MessageDigest.isEqual(pin, MessageDigest.getInstance("SHA-256").digest(cert.encoded))
            val trust = object : X509TrustManager {
                override fun getAcceptedIssuers() = emptyArray<X509Certificate>()
                override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) =
                    throw CertificateException("No client certificates")
                override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                    if (chain.isEmpty() || !matches(chain[0])) throw CertificateException("PC certificate changed")
                    chain[0].checkValidity()
                }
            }
            val tls = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), null) }
            val c = URL("https", pairing.host, pairing.port, path).openConnection() as HttpsURLConnection
            c.sslSocketFactory = tls.socketFactory
            // The paired certificate, not a changing DHCP address, identifies the PC.
            c.setHostnameVerifier { _, session -> matches(session.peerCertificates[0] as X509Certificate) }
            c.instanceFollowRedirects = false
            c.connectTimeout = 3000
            c.readTimeout = 20000 // the PC decodes and encrypts a photo before answering
            c.requestMethod = method
            c.setRequestProperty("Authorization", "Bearer ${pairing.token.take(32).lowercase()}")
            if (body != null) {
                c.doOutput = true
                c.setFixedLengthStreamingMode(body.size)
                c.setRequestProperty("Content-Type", contentType)
                c.outputStream.use { it.write(body) }
            }
            val code = c.responseCode
            c.disconnect()
            when (code) {
                204 -> null
                401 -> "PC rejected the pairing code: scan the QR code again"
                413 -> "Too large for the PC's limits"
                400 -> "PC could not read that"
                else -> "PC answered HTTP $code"
            }
        } catch (e: IOException) {
            "PC not reachable at ${pairing.host}:${pairing.port} (${e.javaClass.simpleName})"
        }
    }
}
