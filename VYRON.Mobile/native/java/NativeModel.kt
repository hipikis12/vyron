package br.com.vyronbr.app

import android.app.Application
import android.net.Uri
import android.provider.OpenableColumns
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.getcapacitor.JSObject
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.launch
import org.json.JSONArray
import org.json.JSONObject
import java.util.function.Consumer

/*
 * VYRON v7.59 — estado das telas nativas (login, servidores, canais e chat). Fala com a mesma API e o mesmo tempo real da
 * página; o que ainda não é nativo (conversas diretas, salas de voz, configurações, loja...) abre a página no lugar certo.
 */

data class NSrv(val id: Int, val name: String, val icon: String)
data class NCat(val id: Int, val name: String, val pos: Int)
data class NChan(val id: Int, val serverId: Int, val name: String, val type: String, val pos: Int, val cat: Int?, val private: Boolean)
data class NAtt(val id: Long, val name: String, val type: String, val size: Long, val durMs: Int, val once: Boolean, val deleteMode: String, val gone: Boolean)
data class NReact(val emoji: String, val count: Int, val mine: Boolean)
data class NReply(val id: Long, val author: String, val content: String)
data class NMsg(
    val id: Long, val channelId: Int, val userId: Int, val type: String, val content: String, val at: Long,
    val author: String, val username: String, val avatar: String, val reply: NReply?, val edited: Boolean,
    val reactions: List<NReact>, val att: NAtt?, val threadCount: Int, val card: Boolean, val bot: Boolean, val pending: Boolean = false
)
data class NVoice(val channelId: Int, val userId: Int, val name: String, val avatar: String)
data class NUp(val id: String, val name: String, val state: String, val pct: Int, val error: String, val path: String)
data class NMe(val id: Int, val username: String, val name: String, val avatar: String)

sealed class NAuth {
    object Checking : NAuth()
    object LoggedOut : NAuth()
    data class Offline(val error: String) : NAuth()
    data class In(val me: NMe) : NAuth()
}

object NJson {
    // "2026-11-24T10:00:00.123Z" / "+00:00" / sem fuso (= UTC, o servidor grava em UTC). Sem java.time (Android 7 não tem).
    private val ISO = Regex("""^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})(?::(\d{2})(?:\.(\d{1,9}))?)?(Z|[+-]\d{2}:?\d{2})?$""")
    fun time(s: String?): Long {
        val m = ISO.find(s?.trim() ?: return 0) ?: return 0
        val g = m.groupValues
        val c = java.util.Calendar.getInstance(java.util.TimeZone.getTimeZone("UTC"))
        c.clear(); c.set(g[1].toInt(), g[2].toInt() - 1, g[3].toInt(), g[4].toInt(), g[5].toInt(), g[6].ifEmpty { "0" }.toInt())
        var ms = c.timeInMillis + (g[7].ifEmpty { "0" }.padEnd(3, '0').take(3).toLong())
        val z = g[8]
        if (z.isNotEmpty() && z != "Z") {
            val sign = if (z[0] == '-') -1 else 1; val d = z.substring(1).replace(":", "")
            ms -= sign * (d.substring(0, 2).toLong() * 3600_000 + d.substring(2, 4).toLong() * 60_000)
        }
        return ms
    }
    fun str(o: JSONObject, k: String) = if (o.isNull(k)) "" else o.optString(k, "")

    fun msg(o: JSONObject, me: Int, attOverride: JSONObject? = null): NMsg {
        val a = attOverride ?: o.optJSONObject("attachment")
        val r = o.optJSONObject("reply")
        val rs = o.optJSONArray("reactions") ?: JSONArray()
        val reacts = (0 until rs.length()).mapNotNull { i ->
            val x = rs.optJSONObject(i) ?: return@mapNotNull null
            val ids = x.optJSONArray("userIds") ?: JSONArray()
            NReact(x.optString("emoji"), x.optInt("count"), (0 until ids.length()).any { ids.optInt(it) == me })
        }
        return NMsg(
            id = o.optLong("id"), channelId = o.optInt("channelId"), userId = o.optInt("userId"), type = o.optString("type", "Text").ifEmpty { "Text" },
            content = str(o, "content"), at = time(str(o, "createdAt")),
            author = str(o, "displayName").ifEmpty { str(o, "username").ifEmpty { "Usuário " + o.optInt("userId") } },
            username = str(o, "username"), avatar = str(o, "avatarUrl"),
            reply = r?.let { NReply(it.optLong("id"), str(it, "authorName"), str(it, "content")) },
            edited = !o.isNull("editedAt") && str(o, "editedAt").isNotEmpty(), reactions = reacts,
            att = a?.let { NAtt(it.optLong("id"), str(it, "originalName"), str(it, "contentType"), it.optLong("size"), it.optInt("durationMs"), it.optBoolean("once"), str(it, "deleteMode"), it.optBoolean("gone")) },
            threadCount = o.optInt("threadCount"), card = !o.isNull("card") && o.opt("card") != null, bot = o.optBoolean("bot")
        )
    }
}

/**
 * Um só por processo: ir para uma tela da página e voltar não recarrega nada (a tela nativa aparece na hora, como estava).
 */
class NativeVm private constructor(private val ctx: Application) {
    companion object {
        @Volatile private var inst: NativeVm? = null
        fun get(app: Application): NativeVm = inst ?: synchronized(this) { inst ?: NativeVm(app).also { inst = it } }
    }
    private val viewModelScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    val rt = VyRealtime(ctx, viewModelScope)

    var auth by mutableStateOf<NAuth>(NAuth.Checking)
    var servers = mutableStateListOf<NSrv>()
    var serverId by mutableStateOf(0)
    var channels = mutableStateListOf<NChan>()
    var categories = mutableStateListOf<NCat>()
    var voice = mutableStateListOf<NVoice>()
    val unread = mutableStateMapOf<Int, Int>()          // canal → menções (0 = só não lida)
    var dmUnread by mutableStateOf(0)
    var channelId by mutableStateOf(0)
    val messages = mutableStateListOf<NMsg>()
    var hasMore by mutableStateOf(true)
    var loadingMsgs by mutableStateOf(false)
    var loadingOlder by mutableStateOf(false)
    var msgError by mutableStateOf("")
    val typing = mutableStateMapOf<Int, Pair<String, Long>>()
    var replyTo by mutableStateOf<NMsg?>(null)
    var editing by mutableStateOf<NMsg?>(null)
    val uploads = mutableStateListOf<NUp>()
    var rtState by mutableStateOf("disconnected")
    var busy by mutableStateOf(false)
    val toasts = MutableSharedFlow<String>(extraBufferCapacity = 8)
    /** pedido para abrir uma tela da página (rota #/…) */
    val openWeb = MutableSharedFlow<String>(extraBufferCapacity = 4)

    private val serverOf = HashMap<Int, Int>()   // canal → servidor (para o ponto de "não lida" na lista de servidores)
    private var joined = 0
    private var lastTypingSent = 0L
    private var started = false
    private var resumedAt = 0L
    @Volatile var foreground = false

    private val upListener = Consumer<JSObject> { ev -> viewModelScope.launch { onUpload(ev) } }

    init {
        NativeUpload.listeners.add(upListener)
        viewModelScope.launch { rt.events.collect { (name, args) -> try { onEvent(name, args) } catch (e: Exception) { } } }
        viewModelScope.launch { rt.state.collect { rtState = it } }
        rt.onReconnected = { viewModelScope.launch { refreshAfterGap() } }
        viewModelScope.launch {   // "digitando" some sozinho depois de 8 s sem novidade
            while (true) { delay(2000); val now = System.currentTimeMillis(); typing.keys.filter { (typing[it]?.second ?: 0) < now }.forEach { typing.remove(it) } }
        }
        try { val l = NativeUpload.list(ctx); for (i in 0 until l.length()) onUpload(JSObject(l.getJSONObject(i).toString())) } catch (e: Exception) { }
    }


    fun toast(t: String) { toasts.tryEmit(t) }
    val me: NMe? get() = (auth as? NAuth.In)?.me

    // ── sessão ──
    fun check() {
        if (!VyHttp.hasSession(ctx)) { auth = NAuth.LoggedOut; return }
        auth = NAuth.Checking
        viewModelScope.launch {
            try { loadMe(); afterLogin() }
            catch (e: ApiError) { auth = if (e.status == 401 || e.status == 403) NAuth.LoggedOut.also { VyHttp.clearSession(ctx) } else NAuth.Offline(e.message ?: "") }
        }
    }

    private suspend fun loadMe() {
        val acc = VyHttp.obj(ctx, "/api/auth/me")
        val prof = try { VyHttp.obj(ctx, "/api/social/me") } catch (e: Exception) { JSONObject() }
        auth = NAuth.In(NMe(acc.optInt("userId"), acc.optString("username"), NJson.str(prof, "displayName").ifEmpty { acc.optString("username") }, NJson.str(prof, "avatarUrl")))
    }

    fun login(user: String, pass: String, onError: (String) -> Unit) {
        if (busy) return
        busy = true
        viewModelScope.launch {
            try {
                VyHttp.post(ctx, "/api/auth/login", JSONObject().put("username", user.trim()).put("password", pass).put("remember", true))
                if (!VyHttp.hasSession(ctx)) throw ApiError(0, "O servidor não devolveu a sessão. Tente pela versão completa.")
                loadMe(); afterLogin()
                VyronNativePlugin.emit("nativeSession", JSObject().put("in", true), true)   // a página por baixo entra junto
            } catch (e: Exception) { onError(e.message ?: "Não deu para entrar.") }
            finally { busy = false }
        }
    }

    fun logout() {
        viewModelScope.launch {
            try { VyHttp.post(ctx, "/api/auth/logout") } catch (e: Exception) { }
            VyHttp.clearSession(ctx)
            rt.stop(); started = false
            servers.clear(); channels.clear(); messages.clear(); unread.clear(); serverId = 0; channelId = 0; joined = 0
            auth = NAuth.LoggedOut
            VyronNativePlugin.emit("nativeSession", JSObject().put("in", false), true)
        }
    }

    private suspend fun afterLogin() {
        start()
        loadServers()
        loadUnread()
        val want = NatPrefs.lastServer(ctx).takeIf { s -> servers.any { it.id == s } } ?: servers.firstOrNull()?.id ?: 0
        if (serverId == 0 && want > 0) openServer(want)
    }

    fun start() { if (auth is NAuth.In) { rt.start(); started = true } }
    fun stop() { rt.stop() }

    /** Voltou para a frente: reconecta e atualiza o que pode ter mudado. */
    fun resume() {
        foreground = true
        resumedAt = System.currentTimeMillis()
        when (auth) {
            is NAuth.In -> { start(); viewModelScope.launch { refreshAfterGap() } }
            NAuth.LoggedOut -> if (VyHttp.hasSession(ctx)) check()   // entrou pela página
            is NAuth.Offline -> check()
            else -> {}
        }
    }
    fun pause() { foreground = false }

    private suspend fun refreshAfterGap() {
        if (auth !is NAuth.In) return
        try { loadUnread() } catch (e: Exception) { }
        if (joined > 0) try { rt.invoke("JoinChannel", joined) } catch (e: Exception) { }
        if (channelId > 0) loadLatest(merge = true)
        if (serverId > 0) try { loadVoice(serverId) } catch (e: Exception) { }
    }

    // ── servidores e canais ──
    suspend fun loadServers() {
        val a = VyHttp.arr(ctx, "/api/servers")
        servers.clear()
        for (i in 0 until a.length()) { val o = a.getJSONObject(i); servers.add(NSrv(o.optInt("id"), o.optString("name"), NJson.str(o, "iconUrl"))) }
    }

    suspend fun loadUnread() {
        val a = VyHttp.arr(ctx, "/api/unread")
        unread.clear()
        for (i in 0 until a.length()) { val o = a.getJSONObject(i); val cid = o.optInt("channelId"); serverOf[cid] = o.optInt("serverId"); if (cid != channelId || !foreground) unread[cid] = o.optInt("mentions") }
        try {
            val d = VyHttp.arr(ctx, "/api/social/dms")
            dmUnread = (0 until d.length()).sumOf { d.getJSONObject(it).optInt("unread") }
            pushShareTargets(d)
        } catch (e: Exception) { }
    }

    /** As 4 conversas mais recentes no "Compartilhar" do Android (igual à página faz). */
    private fun pushShareTargets(d: JSONArray) {
        try {
            val list = (0 until d.length()).map { d.getJSONObject(it) }.sortedByDescending { NJson.time(NJson.str(it, "lastAt")) }.take(4)
            val arr = com.getcapacitor.JSArray()
            for (o in list) arr.put(JSONObject().put("id", "d:" + o.optLong("id")).put("label", NJson.str(o, "displayName").ifEmpty { NJson.str(o, "username").ifEmpty { "Conversa" } }))
            ShareTargets.publish(ctx, arr)
        } catch (e: Exception) { }
    }

    /** servidor tem algo não lido? (e quantas menções) */
    fun serverUnread(sid: Int): Pair<Boolean, Int> {
        var any = false; var men = 0
        for ((cid, m) in unread) if (serverOf[cid] == sid) { any = true; men += m }
        return any to men
    }

    fun openServer(sid: Int, wantChannel: Int = 0) {
        serverId = sid
        viewModelScope.launch {
            try {
                val chs = async { VyHttp.arr(ctx, "/api/servers/$sid/channels") }
                val cats = async { try { VyHttp.arr(ctx, "/api/servers/$sid/categories") } catch (e: Exception) { JSONArray() } }
                val a = chs.await(); val c = cats.await()
                if (serverId != sid) return@launch
                channels.clear(); categories.clear()
                for (i in 0 until a.length()) { val o = a.getJSONObject(i); channels.add(NChan(o.optInt("id"), sid, o.optString("name"), o.optString("type", "Text"), o.optInt("position"), if (o.isNull("categoryId")) null else o.optInt("categoryId"), o.optBoolean("isPrivate"))); serverOf[o.optInt("id")] = sid }
                for (i in 0 until c.length()) { val o = c.getJSONObject(i); categories.add(NCat(o.optInt("id"), o.optString("name"), o.optInt("position"))) }
                try { loadVoice(sid) } catch (e: Exception) { }
                val text = channels.filter { it.type == "Text" }.sortedWith(compareBy({ it.cat?.let { c2 -> categories.firstOrNull { it.id == c2 }?.pos } ?: -1 }, { it.pos }))
                val target = listOf(wantChannel, NatPrefs.lastChannel(ctx, sid)).firstOrNull { w -> w > 0 && text.any { it.id == w } } ?: text.firstOrNull()?.id ?: 0
                if (target > 0 && (wantChannel > 0 || channelId == 0 || channels.none { it.id == channelId })) openChannel(target)
                else if (target == 0) { channelId = 0; messages.clear() }
            } catch (e: Exception) { toast(e.message ?: "Não deu para abrir o servidor.") }
        }
    }

    suspend fun loadVoice(sid: Int) {
        val a = VyHttp.arr(ctx, "/api/servers/$sid/voice")
        if (serverId != sid) return
        voice.clear()
        for (i in 0 until a.length()) { val o = a.getJSONObject(i); voice.add(NVoice(o.optInt("channelId"), o.optInt("userId"), NJson.str(o, "name"), NJson.str(o, "avatarUrl"))) }
    }

    val channel: NChan? get() = channels.firstOrNull { it.id == channelId }
    val server: NSrv? get() = servers.firstOrNull { it.id == serverId }

    fun openChannel(cid: Int) {
        val ch = channels.firstOrNull { it.id == cid } ?: return
        if (ch.type != "Text") { openWeb.tryEmit("#/s/${ch.serverId}/${ch.id}"); return }   // sala de voz: a página entra (voz nativa por baixo)
        if (channelId == cid && messages.isNotEmpty()) return
        val prev = joined
        channelId = cid; NatPrefs.setLast(ctx, ch.serverId, cid); NatPrefs.visibleChannel = cid
        messages.clear(); hasMore = true; msgError = ""; replyTo = null; editing = null; typing.clear()
        unread.remove(cid)
        viewModelScope.launch {
            if (prev > 0 && prev != cid) try { rt.invoke("LeaveChannel", prev) } catch (e: Exception) { }
            try { rt.invoke("JoinChannel", cid); joined = cid } catch (e: Exception) { joined = cid }
        }
        viewModelScope.launch { loadLatest(merge = false) }
    }

    private suspend fun loadLatest(merge: Boolean) {
        val cid = channelId; val me = me?.id ?: 0
        if (!merge) loadingMsgs = true
        try {
            val a = VyHttp.arr(ctx, "/api/channels/$cid/messages?take=50")
            if (cid != channelId) return
            val list = (0 until a.length()).map { NJson.msg(a.getJSONObject(it), me) }
            if (!merge || messages.isEmpty()) { messages.clear(); messages.addAll(list); hasMore = list.size >= 50 }
            else {
                val ids = list.map { it.id }.toSet()
                val oldest = list.firstOrNull()?.id ?: 0
                // troca o trecho recente pelo que veio do servidor (editadas, apagadas, novas durante a queda)
                val keep = messages.filter { it.id < oldest && !it.pending }
                messages.clear(); messages.addAll(keep); messages.addAll(list)
                if (ids.isEmpty()) hasMore = false
            }
            msgError = ""
            markRead()
        } catch (e: Exception) { if (cid == channelId) msgError = e.message ?: "Não deu para carregar as mensagens." }
        finally { if (cid == channelId) loadingMsgs = false }
    }

    fun loadOlder() {
        if (loadingOlder || !hasMore || messages.isEmpty()) return
        val cid = channelId; val before = messages.first().id; val me = me?.id ?: 0
        loadingOlder = true
        viewModelScope.launch {
            try {
                val a = VyHttp.arr(ctx, "/api/channels/$cid/messages?take=50&before=$before")
                if (cid != channelId) return@launch
                val list = (0 until a.length()).map { NJson.msg(a.getJSONObject(it), me) }.filter { m -> messages.none { it.id == m.id } }
                messages.addAll(0, list); hasMore = a.length() >= 50
            } catch (e: Exception) { toast(e.message ?: "Não deu para carregar mais.") }
            finally { loadingOlder = false }
        }
    }

    fun retryMessages() { viewModelScope.launch { loadLatest(merge = false) } }

    private var readJob: Job? = null
    fun markRead() {
        val cid = channelId; val last = messages.lastOrNull { !it.pending }?.id ?: return
        if (!foreground) return
        readJob?.cancel()
        readJob = viewModelScope.launch {
            delay(500)
            try { VyHttp.post(ctx, "/api/channels/$cid/read", JSONObject().put("messageId", last)) } catch (e: Exception) { }
        }
    }

    // ── enviar ──
    fun send(text: String, onDone: (Boolean) -> Unit) {
        val t = text.trim(); val cid = channelId
        if (t.isEmpty() || cid == 0) { onDone(false); return }
        val ed = editing
        viewModelScope.launch {
            try {
                if (ed != null) {
                    VyHttp.call(ctx, "PATCH", "/api/messages/${ed.id}", JSONObject().put("content", t))
                    val i = messages.indexOfFirst { it.id == ed.id }; if (i >= 0) messages[i] = messages[i].copy(content = t, edited = true)
                    editing = null
                } else {
                    val body = JSONObject().put("content", t).put("type", "Text")
                    replyTo?.let { body.put("replyToId", it.id) }
                    val r = VyHttp.post(ctx, "/api/channels/$cid/messages", body)
                    replyTo = null
                    (r as? JSONObject)?.let { o -> if (o.has("id") && cid == channelId) addMsg(NJson.msg(o, me?.id ?: 0)) }
                }
                lastTypingSent = 0
                onDone(true)
            } catch (e: Exception) { toast(e.message ?: "Mensagem não enviada."); onDone(false) }
        }
    }

    fun typingNow() {
        val now = System.currentTimeMillis()
        if (channelId == 0 || now - lastTypingSent < 4000) return
        lastTypingSent = now
        rt.send("TypingChannel", channelId, true)
    }

    fun react(m: NMsg, emoji: String) {
        viewModelScope.launch { try { VyHttp.post(ctx, "/api/messages/${m.id}/reactions", JSONObject().put("emoji", emoji)) } catch (e: Exception) { toast(e.message ?: "Não deu para reagir.") } }
    }

    fun delete(m: NMsg) {
        viewModelScope.launch {
            try { VyHttp.call(ctx, "DELETE", "/api/messages/${m.id}"); messages.removeAll { it.id == m.id } }
            catch (e: Exception) { toast(e.message ?: "Não deu para excluir.") }
        }
    }

    /** Fotos/arquivos escolhidos no seletor do Android: o próprio Android envia (segundo plano, nova tentativa, foto sem GPS). */
    fun attach(uris: List<Uri>) {
        val cid = channelId; if (cid == 0 || uris.isEmpty()) return
        val path = "/api/channels/$cid/files"
        viewModelScope.launch(kotlinx.coroutines.Dispatchers.IO) {
            for (u in uris.take(10)) {
                var name = "arquivo"; var size = -1L
                try {
                    ctx.contentResolver.query(u, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { q ->
                        if (q.moveToFirst()) {
                            val ni = q.getColumnIndex(OpenableColumns.DISPLAY_NAME); val si = q.getColumnIndex(OpenableColumns.SIZE)
                            if (ni >= 0 && !q.isNull(ni)) name = q.getString(ni)
                            if (si >= 0 && !q.isNull(si)) size = q.getLong(si)
                        }
                    }
                    if (size > NativeUpload.MAX_BYTES) { toast("$name: maior que ${NativeUpload.MAX_BYTES / 1048576} MB — envie pela versão completa (manda em partes)."); continue }
                    val mime = ctx.contentResolver.getType(u) ?: "application/octet-stream"
                    NativeUpload.fromUri(ctx, u, path, name, mime, size, JSONObject().put("expiresInMinutes", ""), NativeUpload.isPhoto(mime))
                } catch (e: Exception) { toast("$name: ${e.message ?: "não deu para enviar"}") }
            }
        }
    }

    private fun onUpload(ev: JSObject) {
        val id = ev.optString("id"); if (id.isEmpty()) return
        val st = ev.optString("state")
        val i = uploads.indexOfFirst { it.id == id }
        if (st == "done" || st == "canceled") { if (i >= 0) uploads.removeAt(i); return }
        val u = NUp(id, ev.optString("name"), st, ev.optInt("pct"), ev.optString("error"), ev.optString("path"))
        if (i >= 0) uploads[i] = u else uploads.add(u)
    }
    fun retryUpload(u: NUp) { try { NativeUpload.retry(ctx, u.id) } catch (e: Exception) { toast(e.message ?: "Não deu."); uploads.removeAll { it.id == u.id } } }
    fun cancelUpload(u: NUp) { NativeUpload.cancel(ctx, u.id); uploads.removeAll { it.id == u.id } }

    // ── tempo real ──
    private fun addMsg(m: NMsg) {
        if (m.channelId != channelId) return
        val i = messages.indexOfFirst { it.id == m.id }
        if (i >= 0) { messages[i] = m.copy(att = m.att ?: messages[i].att); return }
        messages.add(m)
        typing.remove(m.userId)
        markRead()
    }

    private fun onEvent(name: String, a: JSONArray) {
        val myId = me?.id ?: 0
        when (name) {
            "messagecreated" -> { val o = a.optJSONObject(0) ?: return; if (o.isNull("threadId") || o.optLong("threadId") == 0L) addMsg(NJson.msg(o, myId)) }
            "filecreated" -> { val x = a.optJSONObject(0) ?: return; val m = x.optJSONObject("message") ?: return; addMsg(NJson.msg(m, myId, x.optJSONObject("attachment"))) }
            "messageupdated" -> {
                val o = a.optJSONObject(0) ?: return
                if (o.optInt("channelId") != channelId) return
                val i = messages.indexOfFirst { it.id == o.optLong("id") }; if (i < 0) return
                val n = NJson.msg(o, myId); messages[i] = n.copy(att = messages[i].att ?: n.att)
            }
            "messagedeleted" -> if (a.optInt(0) == channelId) messages.removeAll { it.id == a.optLong(1) }
            "reactionschanged" -> {
                if (a.optInt(0) != channelId) return
                val i = messages.indexOfFirst { it.id == a.optLong(1) }; if (i < 0) return
                val rs = a.optJSONArray(2) ?: JSONArray()
                messages[i] = messages[i].copy(reactions = (0 until rs.length()).mapNotNull { k ->
                    val x = rs.optJSONObject(k) ?: return@mapNotNull null; val ids = x.optJSONArray("userIds") ?: JSONArray()
                    NReact(x.optString("emoji"), x.optInt("count"), (0 until ids.length()).any { ids.optInt(it) == myId })
                })
            }
            "threadupdated" -> {
                if (a.optInt(0) != channelId) return
                val i = messages.indexOfFirst { it.id == a.optLong(1) }; if (i >= 0) messages[i] = messages[i].copy(threadCount = a.optInt(2))
            }
            "channeltyping" -> {
                if (a.optInt(0) != channelId || a.optInt(1) == myId) return
                if (a.optBoolean(3)) typing[a.optInt(1)] = a.optString(2) to (System.currentTimeMillis() + 8000) else typing.remove(a.optInt(1))
            }
            "channelactivity" -> {
                val sid = a.optInt(0); val cid = a.optInt(1)
                serverOf[cid] = sid
                if (cid == channelId && foreground) { markRead(); return }
                val ment = a.optJSONArray(3); val mentioned = ment != null && (0 until ment.length()).any { ment.optInt(it) == myId }
                unread[cid] = (unread[cid] ?: 0) + if (mentioned) 1 else 0
            }
            "channelschanged" -> if (a.optInt(0) == serverId) openServer(serverId)
            "serverupdated", "serverdeleted" -> viewModelScope.launch {
                try { loadServers() } catch (e: Exception) { }
                if (servers.none { it.id == serverId }) { serverId = 0; channelId = 0; messages.clear(); servers.firstOrNull()?.let { openServer(it.id) } }
            }
            "voicestatechanged" -> {
                val o = a.optJSONObject(0) ?: return
                if (o.optInt("serverId") != serverId) return
                voice.removeAll { it.userId == o.optInt("userId") }
                if (a.optBoolean(1)) voice.add(NVoice(o.optInt("channelId"), o.optInt("userId"), NJson.str(o, "name"), NJson.str(o, "avatarUrl")))
            }
            "directnotification", "directmessagecreated" -> viewModelScope.launch { try { val d = VyHttp.arr(ctx, "/api/social/dms"); dmUnread = (0 until d.length()).sumOf { d.getJSONObject(it).optInt("unread") } } catch (e: Exception) { } }
            "sessionrevoked" -> { VyHttp.clearSession(ctx); rt.stop(); auth = NAuth.LoggedOut }
        }
    }
}
