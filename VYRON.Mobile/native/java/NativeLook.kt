package br.com.vyronbr.app

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.Color
import com.getcapacitor.JSObject
import kotlinx.coroutines.flow.MutableStateFlow
import org.json.JSONObject

/*
 * VYRON v7.67 — aparência das telas nativas (tema, tamanho do texto, mensagens compactas), as preferências que ficam na
 * página (sons, vibração, voz nativa, mensagens temporárias, avisos) e o processamento da voz nativa (ruído, eco, volume).
 */

/** Tema das telas nativas: os mesmos temas escuros da versão web (o "Superfície", claro, por enquanto só na versão web). */
object NTheme {
    data class P(val rail: Color, val bg: Color, val panel: Color, val input: Color, val accent: Color, val onAccent: Color, val accent2: Color)
    val bases = linkedMapOf(
        "abismo" to P(Color(0xFF040A17), Color(0xFF0B1C33), Color(0xFF08162A), Color(0xFF10264A), Color(0xFF22E4D6), Color(0xFF04201E), Color(0xFF7C5CF6)),
        "recife" to P(Color(0xFF0B1230), Color(0xFF18225A), Color(0xFF131B45), Color(0xFF222E70), Color(0xFFFF7A59), Color(0xFF2A0D05), Color(0xFF14B8A6)),
        "classico" to P(Color(0xFF0A0B0E), Color(0xFF15161B), Color(0xFF111216), Color(0xFF1F2027), Color(0xFFE5222E), Color(0xFFFFFFFF), Color(0xFFE5222E)),
    )
    val names = mapOf("abismo" to "Abismo", "recife" to "Recife", "classico" to "Clássico")
    var base by mutableStateOf("abismo")
    var fontScale by mutableFloatStateOf(1f)
    var compact by mutableStateOf(false)
    val p: P get() = bases[base] ?: bases.getValue("abismo")
    private var loaded = false

    private fun prefs(c: Context) = c.applicationContext.getSharedPreferences("vyron_nativo", Context.MODE_PRIVATE)
    fun load(c: Context) {
        if (loaded) return; loaded = true
        val sp = prefs(c)
        base = sp.getString("base", "abismo").takeIf { bases.containsKey(it) } ?: "abismo"
        fontScale = sp.getFloat("fontScale", 1f).coerceIn(0.85f, 1.3f)
        compact = sp.getBoolean("compact", false)
    }
    /** fromPage = o tema veio da versão web (não manda de volta) */
    fun setBase(c: Context, b: String, fromPage: Boolean = false) {
        if (!bases.containsKey(b)) return
        base = b; prefs(c).edit().putString("base", b).apply()
        if (!fromPage) PagePrefs.cmd("set", "base", b)
    }
    fun setFont(c: Context, f: Float) { fontScale = f; prefs(c).edit().putFloat("fontScale", f).apply() }
    fun setCompact(c: Context, on: Boolean) { compact = on; prefs(c).edit().putBoolean("compact", on).apply() }
}

/** O que a página guarda (ela publica pelo plugin "pagePrefs") e os pedidos de mudança para ela. */
object PagePrefs {
    val state = MutableStateFlow<JSONObject?>(null)
    @Volatile private var appCtx: Context? = null

    /** chamado pelo plugin: a página contou as preferências dela */
    @JvmStatic fun set(c: Context, o: JSONObject?) {
        appCtx = c.applicationContext
        state.value = o
        if (o != null) {
            c.applicationContext.getSharedPreferences("vyron_nativo", Context.MODE_PRIVATE).edit().putString("pagePrefs", o.toString()).apply()
            val b = o.optString("base")
            if (NTheme.bases.containsKey(b) && b != NTheme.base) NTheme.setBase(c, b, fromPage = true)
        }
    }
    /** o último que a página contou (guardado no celular: funciona antes de a página responder) */
    fun current(c: Context): JSONObject? = state.value ?: try {
        c.getSharedPreferences("vyron_nativo", Context.MODE_PRIVATE).getString("pagePrefs", null)?.let { JSONObject(it) }?.also { state.value = it }
    } catch (e: Exception) { null }

    /** pede à página: "get" (contar de novo), "set" (key/value), "pushOn" (ask), "pushOff" */
    fun cmd(action: String, key: String? = null, value: Any? = null, ask: Boolean = false) {
        val d = JSObject(); d.put("action", action)
        if (key != null) d.put("key", key)
        if (value != null) d.put("value", value)
        if (ask) d.put("ask", true)
        VyronNativePlugin.emit("pageCmd", d, true)
    }

    /** mensagens temporárias escolhidas (minutos; 0 = não some) — as mensagens mandadas pelas telas nativas seguem a mesma escolha */
    fun expire(c: Context, dm: Boolean): Int = current(c)?.optInt(if (dm) "expireDm" else "expireChannel", 0)?.takeIf { it in listOf(0, 60, 1440, 10080) } ?: 0
}

/** Processamento do microfone na voz nativa (vale a partir da próxima sala/chamada). */
object VoicePrefs {
    private fun sp(c: Context) = c.applicationContext.getSharedPreferences("vyron_voz", Context.MODE_PRIVATE)
    fun noise(c: Context) = sp(c).getBoolean("noise", true)
    fun echo(c: Context) = sp(c).getBoolean("echo", true)
    fun agc(c: Context) = sp(c).getBoolean("agc", true)
    fun highPass(c: Context) = sp(c).getBoolean("highPass", true)
    fun set(c: Context, key: String, on: Boolean) { sp(c).edit().putBoolean(key, on).apply() }
}
