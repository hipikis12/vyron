package br.com.vyronbr.app

import android.content.Context
import android.os.Handler
import android.os.Looper
import android.widget.Toast
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONObject
import java.io.File

/*
 * VYRON v7.85 — o que sobrou das telas nativas (aposentadas na 7.79) e a página ainda usa. As telas em Compose saíram do app
 * (≈ 6,5 mil linhas + a biblioteca Compose): o instalador fica menor e mais rápido de instalar e atualizar.
 */

/** avisos curtos do Android (downloads, TV) — antes iam para as telas nativas e, com elas desligadas, ninguém via */
object NativeMedia {
    @Volatile private var app: Context? = null
    private val main = Handler(Looper.getMainLooper())
    @JvmStatic fun init(c: Context) { app = c.applicationContext }
    @JvmStatic fun toast(t: String) {
        val c = app ?: return
        if (t.isBlank()) return
        main.post { try { Toast.makeText(c, t.take(300), Toast.LENGTH_LONG).show() } catch (e: Exception) { } }
    }
    /** a página ainda pode mandar o estado da sala (apps antigos): sem telas nativas, não há o que fazer com ele */
    @JvmStatic fun set(o: JSONObject?) { }
}

/** opções do som do microfone da voz nativa (as mesmas chaves de antes: quem já mudou continua com a escolha) */
object VoicePrefs {
    private fun sp(c: Context) = c.applicationContext.getSharedPreferences("vyron_voz", Context.MODE_PRIVATE)
    fun noise(c: Context) = sp(c).getBoolean("noise", true)
    fun echo(c: Context) = sp(c).getBoolean("echo", true)
    fun agc(c: Context) = sp(c).getBoolean("agc", true)
    fun highPass(c: Context) = sp(c).getBoolean("highPass", true)
    fun set(c: Context, key: String, on: Boolean) { sp(c).edit().putBoolean(key, on).apply() }
}

/** criar figurinha pelo "Compartilhar" do Android (figurinha do WhatsApp → VYRON) */
object VyStickers {
    @JvmField val MAX_BYTES = 1024L * 1024

    /** POST /api/stickers (imagem + som opcional). Roda fora da tela (Java chama pelo "Compartilhar"). */
    @JvmStatic fun createBlocking(c: Context, image: ByteArray, name: String, sound: File?, soundMime: String?, soundMs: Int): JSONObject {
        if (image.isEmpty() || image.size > MAX_BYTES) throw ApiError(400, "A figurinha pode ter no máximo 1 MB.")
        val mb = MultipartBody.Builder().setType(MultipartBody.FORM)
            .addFormDataPart("image", name.ifEmpty { "figurinha.webp" }, image.toRequestBody("application/octet-stream".toMediaType()))
        if (sound != null && sound.length() > 0) {
            if (sound.length() > MAX_BYTES) throw ApiError(400, "O som pode ter no máximo 1 MB.")
            mb.addFormDataPart("sound", "som." + when { soundMime?.contains("mpeg") == true -> "mp3"; soundMime?.contains("ogg") == true -> "ogg"; else -> "m4a" },
                sound.readBytes().toRequestBody("application/octet-stream".toMediaType()))
            mb.addFormDataPart("soundMs", soundMs.coerceIn(300, 15000).toString())
        }
        val req = Request.Builder().url(VyHttp.url(c, "/api/stickers")).post(mb.build()).build()
        val resp = try { VyHttp.client.newCall(req).execute() } catch (e: java.io.IOException) { throw ApiError(0, "Sem conexão com o servidor.") }
        resp.use { r ->
            val t = r.body?.string() ?: ""
            if (!r.isSuccessful) throw ApiError(r.code, VyHttp.message(r.code, t))
            return JSONObject(t)
        }
    }
}
