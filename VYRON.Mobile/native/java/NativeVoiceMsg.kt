package br.com.vyronbr.app

import android.content.Context
import android.media.MediaRecorder
import android.os.Build
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import kotlinx.coroutines.delay
import org.json.JSONObject
import java.io.File

/*
 * VYRON v7.63 — mensagem de áudio e emojis no chat nativo (os botões 🎙 e 😊 que a página tinha).
 * O áudio é gravado pelo próprio Android (AAC em .m4a, mono, 48 kbps — leve e toca na web, no PC e no celular) com as
 * "ondas" do volume, e vai pelo envio do Android (segundo plano, nova tentativa).
 */
class VoiceRecorder(private val ctx: Context) {
    private var rec: MediaRecorder? = null
    private var file: File? = null
    private var startedAt = 0L
    val levels = ArrayList<Int>()   // 0..31, a cada 100 ms

    fun start(): Boolean {
        stop(discard = true)
        val f = File(ctx.cacheDir, "vyrec-${System.currentTimeMillis()}.m4a")
        val r = if (Build.VERSION.SDK_INT >= 31) MediaRecorder(ctx) else @Suppress("DEPRECATION") MediaRecorder()
        return try {
            r.setAudioSource(MediaRecorder.AudioSource.MIC)
            r.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
            r.setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
            r.setAudioChannels(1); r.setAudioSamplingRate(44100); r.setAudioEncodingBitRate(48_000)
            r.setOutputFile(f.path)
            r.prepare(); r.start()
            rec = r; file = f; startedAt = System.currentTimeMillis(); levels.clear()
            true
        } catch (e: Exception) { try { r.release() } catch (x: Exception) { }; f.delete(); false }
    }

    val elapsedMs: Long get() = if (rec == null) 0 else System.currentTimeMillis() - startedAt

    /** chamado a cada 100 ms pela tela (o MediaRecorder só diz o pico desde a última leitura) */
    fun sample(): Int {
        val r = rec ?: return 0
        val a = try { r.maxAmplitude } catch (e: Exception) { 0 }
        val lvl = (Math.sqrt(a / 32767.0) * 31).toInt().coerceIn(0, 31)
        levels.add(lvl)
        return lvl
    }

    /** para; devolve (arquivo, duração em ms, ondas) ou null (curto demais / descartado) */
    fun stop(discard: Boolean = false): Triple<File, Int, String>? {
        val r = rec ?: return null
        val f = file; val ms = elapsedMs.toInt()
        rec = null; file = null
        try { r.stop() } catch (e: Exception) { f?.delete(); try { r.release() } catch (x: Exception) { }; return null }
        try { r.release() } catch (e: Exception) { }
        if (discard || f == null || ms < 1000) { f?.delete(); return null }
        return Triple(f, ms, wave(levels))
    }

    private fun wave(l: List<Int>): String {
        val digits = "0123456789abcdefghijklmnopqrstuv"
        if (l.isEmpty()) return ""
        val n = 64
        return (0 until minOf(n, l.size)).joinToString("") { i ->
            val a = i * l.size / minOf(n, l.size); val b = maxOf(a + 1, (i + 1) * l.size / minOf(n, l.size))
            digits[(l.subList(a, b).maxOrNull() ?: 0).coerceIn(0, 31)].toString()
        }
    }
}

/** Barra de gravação: tempo, volume ao vivo, "ouvir uma vez", descartar e enviar. */
@Composable
fun RecordingBar(rec: VoiceRecorder, once: Boolean, onOnce: (Boolean) -> Unit, cancel: () -> Unit, send: () -> Unit) {
    var ms by remember { mutableLongStateOf(0L) }
    var lvl by remember { mutableIntStateOf(0) }
    LaunchedEffect(rec) { while (true) { delay(100); lvl = rec.sample(); ms = rec.elapsedMs; if (ms >= 15 * 60_000L) { send(); break } } }
    Row(Modifier.fillMaxWidth().padding(8.dp).clip(RoundedCornerShape(22.dp)).background(Color(0xFF10264A)).padding(horizontal = 8.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        IconButton(onClick = cancel) { Text("🗑️", fontSize = 18.sp) }
        Box(Modifier.size(10.dp).clip(CircleShape).background(Color(0xFFFF5A5F)))
        Text("  %d:%02d".format(ms / 60000, (ms / 1000) % 60), fontWeight = FontWeight.Bold)
        Box(Modifier.padding(horizontal = 10.dp).height(18.dp).weight(1f), contentAlignment = Alignment.CenterStart) {
            Box(Modifier.fillMaxHeight().fillMaxWidth((0.08f + lvl / 31f * 0.92f).coerceIn(0.05f, 1f)).clip(RoundedCornerShape(9.dp)).background(Color(0xFF22E4D6)))
        }
        FilterChip(selected = once, onClick = { onOnce(!once) }, label = { Text("1×", fontSize = 12.sp) })
        IconButton(onClick = send) { Text("➤", color = Color(0xFF22E4D6), fontSize = 22.sp, fontWeight = FontWeight.Bold) }
    }
}

private val EMOJIS = ("😀 😃 😄 😁 😆 😅 🤣 😂 🙂 😉 😊 😇 🥰 😍 🤩 😘 😋 😛 😜 🤪 😝 🤗 🤭 🤫 🤔 🤐 😐 😑 😶 😏 😒 🙄 😬 😌 😔 😪 😴 😷 🤒 🤕 🤢 🤮 🥵 🥶 😵 🤯 🤠 🥳 😎 🤓 🧐 😕 😟 🙁 😮 😯 😲 😳 🥺 😦 😧 😨 😰 😥 😢 😭 😱 😖 😣 😞 😓 😩 😫 🥱 😤 😡 😠 🤬 😈 💀 💩 🤡 👻 👽 🤖 " +
    "👍 👎 👌 ✌️ 🤞 🤟 🤘 🤙 👈 👉 👆 👇 ☝️ ✋ 🤚 🖐️ 🖖 👋 🤝 🙏 👏 🙌 💪 🫶 ❤️ 🧡 💛 💚 💙 💜 🖤 🤍 💔 ❣️ 💕 💯 🔥 ✨ ⭐ 🌟 💥 💫 🎉 🎊 🎁 🏆 🥇 ⚽ 🏀 🎮 🎧 🎵 🎶 📸 💻 📱 ⏰ ✅ ❌ ❓ ❗ ⚠️ 🚀 🌊 🌙 ☀️ 🌈 🍕 🍔 🍟 🍺 ☕ 🐶 🐱 🦁 🐵 🦄 🇧🇷").split(" ").filter { it.isNotBlank() }

/** Emojis (os mais usados por você aparecem primeiro). */
@Composable
fun EmojiPicker(ctx: Context, close: () -> Unit, pick: (String) -> Unit) {
    val prefs = remember { ctx.getSharedPreferences("vyron_nativo", Context.MODE_PRIVATE) }
    val recent = remember { (prefs.getString("emojis", "") ?: "").split(" ").filter { it.isNotBlank() } }
    Dialog(onDismissRequest = close) {
        Surface(shape = RoundedCornerShape(18.dp), color = Color(0xFF08162A)) {
            Column(Modifier.padding(12.dp).heightIn(max = 420.dp)) {
                Text("Emojis", fontWeight = FontWeight.Bold, modifier = Modifier.padding(6.dp))
                LazyVerticalGrid(GridCells.Adaptive(44.dp)) {
                    items((recent + EMOJIS).distinct()) { e ->
                        Box(Modifier.size(44.dp).clip(RoundedCornerShape(10.dp)).clickable {
                            val r = (listOf(e) + recent.filter { it != e }).take(16).joinToString(" ")
                            prefs.edit().putString("emojis", r).apply()
                            pick(e)
                        }, contentAlignment = Alignment.Center) { Text(e, fontSize = 24.sp) }
                    }
                }
            }
        }
    }
}

/** envia o áudio gravado pela fila de envios do Android */
fun sendVoice(ctx: Context, path: String, f: File, ms: Int, wave: String, once: Boolean): Boolean {
    if (path.isEmpty()) { f.delete(); return false }
    return try {
        val fields = JSONObject().put("voiceMs", ms.toString()).put("waveform", wave).put("once", if (once) "true" else "false").put("expiresInMinutes", PagePrefs.expire(ctx, path.contains("/dms/")).let { if (it > 0) it.toString() else "" })   // v7.67
        val j = NativeUpload.fromFile(ctx, f, path, "audio.m4a", "audio/mp4", fields, false)
        NativeUpload.go(ctx, j.id)
        f.delete()
        true
    } catch (e: Exception) { f.delete(); false }
}
