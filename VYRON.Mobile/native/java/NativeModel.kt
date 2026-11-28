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
import kotlinx.coroutines.withContext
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
data class NAtt(val id: Long, val name: String, val type: String, val size: Long, val durMs: Int, val once: Boolean, val deleteMode: String, val gone: Boolean,
                val temp: Boolean = false,   // v7.70: de mensagem que some sozinha — não pode ser salvo no celular
                val heardBy: List<Int> = emptyList())   // v7.73: quem já ouviu/abriu (uma vez só)
data class NReact(val emoji: String, val count: Int, val mine: Boolean)
data class NReply(val id: Long, val author: String, val content: String)
data class NMsg(
    val id: Long, val channelId: Int, val userId: Int, val type: String, val content: String, val at: Long,
    val author: String, val username: String, val avatar: String, val reply: NReply?, val edited: Boolean,
    val reactions: List<NReact>, val att: NAtt?, val threadCount: Int, val card: Boolean, val bot: Boolean, val pending: Boolean = false,
    val sticker: NSticker? = null,   // v7.64: figurinha
    val pinned: Boolean = false, val threadId: Long = 0,   // v7.65
    val expiresAt: Long = 0,   // v7.70: mensagem que some sozinha (0 = não some)
    val cardJson: String = ""   // v7.73: cartão da loja (produto, ticket, avaliação) para desenhar aqui
)
data class NVoice(val channelId: Int, val userId: Int, val name: String, val avatar: String, val streaming: Boolean = false)   // v7.71: transmitindo a tela
data class NUp(val id: String, val name: String, val state: String, val pct: Int, val error: String, val path: String)
data class NDm(val id: Long, val otherUserId: Int, val username: String, val name: String, val avatar: String, val status: String, val last: String, val lastAt: Long, val unread: Int)
data class NFriend(val id: Int, val username: String, val name: String, val avatar: String, val status: String)
data class NPending(val id: Long, val userId: Int, val username: String, val name: String, val incoming: Boolean)
data class NFound(val id: Int, val username: String, val name: String, val avatar: String, val relationship: String, val status: String)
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

    /** mensagem direta: o servidor não manda o nome (é sempre você ou a outra pessoa da conversa) */
    fun dmMsg(o: JSONObject, me: NMe?, peer: NDm?, attOverride: JSONObject? = null): NMsg {
        val sender = o.optInt("senderUserId"); val mine = me != null && sender == me.id
        val base = msg(o.put("userId", sender).put("channelId", 0), me?.id ?: 0, attOverride)
        return base.copy(author = if (mine) me!!.name else peer?.name ?: "Usuário", username = if (mine) me!!.username else peer?.username ?: "",
            avatar = if (mine) me!!.avatar else peer?.avatar ?: "", threadCount = 0)
    }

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
            att = a?.let { NAtt(it.optLong("id"), str(it, "originalName"), str(it, "contentType"), it.optLong("size"), it.optInt("durationMs"), it.optBoolean("once"), str(it, "deleteMode"), it.optBoolean("gone"),
                temp = !o.isNull("expiresAt") && str(o, "expiresAt").isNotEmpty(),
                heardBy = it.optJSONArray("heardBy")?.let { h -> (0 until h.length()).map { i -> h.optInt(i) } } ?: emptyList()) },
            threadCount = o.optInt("threadCount"), card = !o.isNull("card") && o.opt("card") != null, cardJson = o.optJSONObject("card")?.toString() ?: "", bot = o.optBoolean("bot"),
            sticker = if (o.isNull("sticker")) null else VyStickers.parse(o.optJSONObject("sticker")),
            pinned = !o.isNull("pinnedAt") && str(o, "pinnedAt").isNotEmpty(), threadId = if (o.isNull("threadId")) 0 else o.optLong("threadId"),
            expiresAt = if (o.isNull("expiresAt")) 0 else time(str(o, "expiresAt"))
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
        @Volatile private var roomOnShow = false
        /** v7.61: a próxima vez que as telas nativas aparecerem, abrem na tela da sala/chamada */
        @JvmStatic fun openRoomOnShow() {
            roomOnShow = true
            android.os.Handler(android.os.Looper.getMainLooper()).post { inst?.let { if (NativeMedia.state.value?.kind != "voice") it.roomOpen = true; roomOnShow = false } }
        }
        fun takeRoomOnShow(): Boolean { val v = roomOnShow; roomOnShow = false; return v }
    }

    // ── v7.61: sala de voz / chamada (a página conecta; aqui é a tela) ──
    var roomOpen by mutableStateOf(false)
    /** esperando a página entrar ("Sala 1", "Ligando para Ana") — some quando chega o estado ou depois de 25 s */
    var roomPending by mutableStateOf("")
    private var pendingJob: Job? = null

    /**
     * v7.63: entrar na sala / ligar com a página NA FRENTE (é ela que conecta: microfone, som, permissões do WebView).
     * Escondida atrás das telas nativas ela não conectava (v7.61/v7.62). Conectou → volta sozinha para a tela nativa da sala.
     */
    /** v7.71: tocou no "AO VIVO" de alguém na lista — entra na sala e a transmissão dessa pessoa já abre */
    var watchUid by mutableStateOf(0)
    fun watchStream(ch: NChan, uid: Int) { watchUid = uid; joinVoice(ch) }

    /** v7.74: a sala de voz é a da página (como era antes): entrar ou voltar para ela abre a página, que fica na frente */
    fun joinVoice(ch: NChan) {
        roomOpen = false; roomPending = ""
        openWeb.tryEmit(HomeActivity.ROOM + "#/s/${ch.serverId}/${ch.id}")
    }
    /** volta para a sala em que já está (barra "Na sala" das telas nativas) */
    fun backToRoom(st: RState) {
        if (st.kind == "voice") { roomOpen = false; openWeb.tryEmit(HomeActivity.ROOM + "#/s/${st.serverId}/${st.channelId}"); return }
        roomOpen = true
    }
    fun call(conv: Long, video: Boolean) {
        val st = NativeMedia.state.value
        if (st != null && st.kind == "call") { roomOpen = true; return }
        waitRoom("Ligando para " + (dms.firstOrNull { it.id == conv }?.name ?: "…"))
        openWeb.tryEmit(HomeActivity.ROOM + "#/dm/$conv/" + if (video) "video" else "ligar")
    }
    private fun waitRoom(label: String) {
        roomPending = label; roomOpen = true
        pendingJob?.cancel()
        pendingJob = viewModelScope.launch {
            delay(70_000)
            if (roomPending.isNotEmpty() && NativeMedia.state.value == null) { roomPending = ""; roomOpen = false; toast("Não deu para conectar agora. Tente de novo.") }
        }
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
    val unreadN = mutableStateMapOf<Int, Int>()         // v7.74: canal → quantas mensagens não lidas (o número no ícone do servidor)
    val dmUnread: Int get() = dms.sumOf { it.unread }
    var channelId by mutableStateOf(0)
    var dmId by mutableStateOf(0L)
    /** o que aparece no meio: "channel" (canal), "dm" (conversa direta) ou "friends" (amigos) */
    var view by mutableStateOf("channel")
    /** a gaveta mostra as conversas (Início) em vez dos canais de um servidor */
    var railHome by mutableStateOf(false)
    val dms = mutableStateListOf<NDm>()
    val friends = mutableStateListOf<NFriend>()
    val pending = mutableStateListOf<NPending>()
    val found = mutableStateListOf<NFound>()
    var finding by mutableStateOf(false)
    val messages = mutableStateListOf<NMsg>()
    var hasMore by mutableStateOf(true)
    var loadingMsgs by mutableStateOf(false)
    var loadingOlder by mutableStateOf(false)
    var msgError by mutableStateOf("")
    val typing = mutableStateMapOf<Int, Pair<String, Long>>()
    var replyTo by mutableStateOf<NMsg?>(null)
    var editing by mutableStateOf<NMsg?>(null)
    // v7.65: ir até uma mensagem (busca, fixadas) — a lista fica "solta" do fim até voltar às recentes
    var jumpTarget by mutableStateOf<Long?>(null)
    var detached by mutableStateOf(false)
    private var pendingJump: Long? = null
    // v7.65: tópico aberto nas telas nativas
    var threadRoot by mutableStateOf<NMsg?>(null)
    val threadMsgs = mutableStateListOf<NMsg>()
    var threadLoading by mutableStateOf(false)
    val uploads = mutableStateListOf<NUp>()
    var rtState by mutableStateOf("disconnected")
    var busy by mutableStateOf(false)
    val toasts = MutableSharedFlow<String>(extraBufferCapacity = 8)
    /** pedido para abrir uma tela da página (rota #/…) */
    val openWeb = MutableSharedFlow<String>(extraBufferCapacity = 4)

    private val serverOf = HashMap<Int, Int>()   // canal → servidor (para o ponto de "não lida" na lista de servidores)
    private var joined = 0
    private var joinedDm = 0L
    private var lastTypingSent = 0L
    private var started = false
    private var resumedAt = 0L
    @Volatile var foreground = false

    private val upListener = Consumer<JSObject> { ev -> viewModelScope.launch { onUpload(ev) } }

    // ── v7.70: mensagens que somem sozinhas saem da tela na hora certa, e o que era delas (áudio guardado) sai do celular ──
    private fun withoutTemporary(a: JSONArray): JSONArray {
        val out = JSONArray()
        for (i in 0 until a.length()) { val o = a.optJSONObject(i) ?: continue; if (o.isNull("expiresAt") || NJson.str(o, "expiresAt").isEmpty()) out.put(o) }
        return out
    }
    private fun dropMessages(pred: (NMsg) -> Boolean) {
        val gone = messages.filter(pred)
        if (gone.isEmpty()) return
        for (m in gone) m.att?.let { VyDownloads.forgetAudio(ctx, "/api/files/${it.id}"); VyImages.forget(ctx, "/api/files/${it.id}/thumb") }   // v7.71: a miniatura guardada também
        messages.removeAll(pred)
        threadMsgs.removeAll(pred)
    }
    private fun expireTick() {
        val now = System.currentTimeMillis()
        dropMessages { it.expiresAt in 1..now }
    }

    init {
        viewModelScope.launch { while (true) { delay(10_000); try { expireTick() } catch (e: Exception) { } } }   // v7.70
        NativeUpload.listeners.add(upListener)
        viewModelScope.launch { rt.events.collect { (name, args) -> try { onEvent(name, args) } catch (e: Exception) { } } }
        viewModelScope.launch { rt.state.collect { rtState = it } }
        viewModelScope.launch {
            var had = false
            NativeMedia.state.collect { st ->
                if (st != null) { roomPending = ""; pendingJob?.cancel() }
                if (st == null && had && roomPending.isEmpty()) roomOpen = false   // saiu da sala / desligou
                had = st != null
            }
        }
        viewModelScope.launch { NativeMedia.toasts.collect { toast(it) } }
        if (takeRoomOnShow() && NativeMedia.state.value?.kind != "voice") roomOpen = true   // v7.74: sala de voz fica na página
        rt.onReconnected = { viewModelScope.launch { refreshAfterGap() } }
        rt.onConnected = {   // v7.63: entra de novo no canal/conversa aberto (a 1ª conexão chega depois de abrir pelo que estava guardado)
            viewModelScope.launch {
                if (joined > 0) try { rt.invoke("JoinChannel", joined) } catch (e: Exception) { }
                if (joinedDm > 0) try { rt.invoke("JoinDirect", joinedDm) } catch (e: Exception) { }
            }
        }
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
        // v7.63: abre na hora com o que ficou guardado da última vez (servidores, canais, conversas, mensagens) e atualiza por trás
        val cachedMe = NatCache.json(ctx, "me")
        if (cachedMe != null && auth !is NAuth.In) {
            auth = NAuth.In(NMe(cachedMe.optInt("id"), cachedMe.optString("username"), cachedMe.optString("name"), cachedMe.optString("avatar")))
            restoreFromCache()
        } else if (auth !is NAuth.In) auth = NAuth.Checking
        viewModelScope.launch {
            try { loadMe(); afterLogin() }
            catch (e: ApiError) {
                if (e.status == 401 || e.status == 403) { VyHttp.clearSession(ctx); NatCache.clear(ctx); auth = NAuth.LoggedOut }
                else if (cachedMe == null) auth = NAuth.Offline(e.message ?: "")
                else toast("Sem conexão com o servidor. Mostrando o que já estava no celular.")
            }
        }
    }

    /** mostra o último estado guardado no celular (antes de a internet responder) */
    private fun restoreFromCache() {
        try {
            NatCache.arr(ctx, "servers")?.let { applyServers(it) }
            NatCache.arr(ctx, "dms")?.let { applyDms(it) }
            val sid = NatPrefs.lastServer(ctx)
            if (sid > 0 && servers.any { it.id == sid }) {
                serverId = sid
                NatCache.arr(ctx, "ch-$sid")?.let { a -> applyChannels(sid, a, NatCache.arr(ctx, "cat-$sid") ?: JSONArray()) }
            }
            val lastDm = NatPrefs.lastDm(ctx)
            if (NatPrefs.home(ctx) && lastDm > 0 && dms.any { it.id == lastDm }) openDm(lastDm)
            else { val cid = NatPrefs.lastChannel(ctx, sid); if (cid > 0 && channels.any { it.id == cid && it.type == "Text" }) openChannel(cid) }
        } catch (e: Exception) { }
    }

    private suspend fun loadMe() = kotlinx.coroutines.coroutineScope {
        val accA = async { VyHttp.obj(ctx, "/api/auth/me") }
        val profA = async { try { VyHttp.obj(ctx, "/api/social/me") } catch (e: Exception) { JSONObject() } }
        val acc = accA.await(); val prof = profA.await()
        val me = NMe(acc.optInt("userId"), acc.optString("username"), NJson.str(prof, "displayName").ifEmpty { acc.optString("username") }, NJson.str(prof, "avatarUrl"))
        if ((auth as? NAuth.In)?.me != me) auth = NAuth.In(me)
        NatCache.put(ctx, "me", JSONObject().put("id", me.id).put("username", me.username).put("name", me.name).put("avatar", me.avatar).toString())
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

    /**
     * v7.73: criar conta nas telas nativas — o mesmo cadastro da página: desafio anti-robô (SHA-256 com N bits zero,
     * resolvido aqui no celular), idade mínima e termos conferidos pelo servidor.
     */
    fun register(email: String, username: String, birth: String, pass: String, terms: Boolean, onError: (String) -> Unit) {
        if (busy) return
        busy = true
        viewModelScope.launch {
            try {
                val c = VyHttp.obj(ctx, "/api/auth/challenge")
                val bits = c.optInt("bits"); val ch = NJson.str(c, "challenge")
                val pow: String? = if (bits <= 0 || ch.isEmpty()) null else withContext(Dispatchers.Default) {
                    val md = java.security.MessageDigest.getInstance("SHA-256")
                    var n = 0L; var found: String? = null
                    while (n < (1L shl 28)) {
                        val h = md.digest((ch + ":" + n).toByteArray(Charsets.UTF_8))
                        var z = 0
                        for (b in h) { val v = b.toInt() and 0xff; if (v == 0) { z += 8; continue }; z += Integer.numberOfLeadingZeros(v) - 24; break }
                        if (z >= bits) { found = ch + ":" + n; break }
                        n++
                    }
                    found ?: throw ApiError(0, "Não foi possível confirmar o cadastro. Tente de novo.")
                }
                VyHttp.post(ctx, "/api/auth/register", JSONObject().put("username", username.trim()).put("password", pass).put("remember", true).put("email", email.trim())
                    .put("acceptTerms", terms).put("birthDate", birth).put("pow", pow ?: JSONObject.NULL).put("website", ""))
                if (!VyHttp.hasSession(ctx)) throw ApiError(0, "Conta criada. Entre com o seu usuário e senha.")
                loadMe(); afterLogin()
                VyronNativePlugin.emit("nativeSession", JSObject().put("in", true), true)
            } catch (e: Exception) { onError(e.message ?: "Não deu para criar a conta.") }
            finally { busy = false }
        }
    }

    /** v7.73: criar servidor ou entrar com convite (antes abria a versão completa) */
    fun addServer(name: String, invite: String, done: (String?) -> Unit) {
        viewModelScope.launch {
            try {
                val code = invite.trim().replace(Regex("^.*(?:convite|/entrar)/", RegexOption.IGNORE_CASE), "").replace(Regex("[^a-zA-Z0-9]"), "").lowercase()
                if (code.isNotEmpty()) {
                    val r = VyHttp.post(ctx, "/api/invites/join", JSONObject().put("code", code)) as? JSONObject ?: JSONObject()
                    try { loadServers() } catch (e: Exception) { }; railHome = false
                    openServer(r.optInt("serverId"), if (NJson.str(r, "channelType").equals("text", true)) r.optInt("channelId") else 0)
                    toast("Você entrou no servidor!"); done(null); return@launch
                }
                if (name.isBlank()) { done("Escreva um nome para criar, ou um código de convite para entrar."); return@launch }
                val s = VyHttp.post(ctx, "/api/servers", JSONObject().put("name", name.trim().take(100))) as? JSONObject ?: JSONObject()
                try { loadServers() } catch (e: Exception) { }; railHome = false
                openServer(s.optInt("id")); toast("Servidor criado! Agora chame a sua turma 🎉"); done(null)
            } catch (e: Exception) { done(e.message ?: "Não deu.") }
        }
    }

    fun logout() {
        viewModelScope.launch {
            try { VyHttp.post(ctx, "/api/auth/logout") } catch (e: Exception) { }
            VyHttp.clearSession(ctx); NatCache.clear(ctx)
            rt.stop(); started = false
            servers.clear(); channels.clear(); messages.clear(); unread.clear(); dms.clear(); friends.clear(); pending.clear()
            serverId = 0; channelId = 0; dmId = 0; joined = 0; joinedDm = 0; view = "channel"; railHome = false
            auth = NAuth.LoggedOut
            VyronNativePlugin.emit("nativeSession", JSObject().put("in", false), true)
        }
    }

    private suspend fun afterLogin() = kotlinx.coroutines.coroutineScope {
        start()
        // v7.63: tudo junto (antes era um depois do outro: ~8 idas ao servidor em fila)
        val a1 = async { loadServers() }
        val a2 = async { try { loadUnread() } catch (e: Exception) { } }
        val a3 = async { try { loadPending() } catch (e: Exception) { } }
        a1.await(); a2.await(); a3.await()
        if (channelId > 0 || dmId > 0) { if (serverId > 0) loadServerOnly(serverId); return@coroutineScope }   // já aberto pelo que estava guardado: atualizado pelo resume/loadLatest
        val lastDm = NatPrefs.lastDm(ctx)
        if (NatPrefs.home(ctx) && lastDm > 0 && dms.any { it.id == lastDm } && channelId == 0 && dmId == 0L) {   // estava numa conversa direta
            val w = NatPrefs.lastServer(ctx)
            if (servers.any { it.id == w }) { serverId = w; loadServerOnly(w) }   // os canais já ficam prontos na gaveta
            openDm(lastDm)
            return@coroutineScope
        }
        val want = NatPrefs.lastServer(ctx).takeIf { s -> servers.any { it.id == s } } ?: servers.firstOrNull()?.id ?: 0
        if (serverId == 0 && want > 0) openServer(want)
        else if (want == 0) railHome = true
    }

    // ── v7.62: configurações e perfil ──
    var settingsOpen by mutableStateOf(false)
    /** cartão de perfil aberto (0 = nenhum) */
    var profileUid by mutableStateOf(0)
    var manageOpen by mutableStateOf(false)   // v7.70: gerenciar servidor (nativo)
    var addServerOpen by mutableStateOf(false)   // v7.73: criar/entrar em servidor (nativo)
    var extra by mutableStateOf("")   // v7.73: arsenal | inventario | compras | jogos | steam | ajuda (telas nativas)
    /** v7.70: recarrega a lista de canais depois de criar/renomear/excluir */
    /** v7.70: recarrega os servidores (renomeou, saiu); se o aberto sumiu, vai para outro */
    fun reloadServers() {
        viewModelScope.launch {
            try { loadServers() } catch (e: Exception) { }
            if (serverId > 0 && servers.none { it.id == serverId }) { serverId = 0; if (channelId > 0) { channelId = 0; messages.clear() }; servers.firstOrNull()?.let { openServer(it.id) } ?: showHome() }
        }
    }
    fun reloadChannels() { val sid = serverId; if (sid > 0) loadServerOnly(sid, open = false) }
    fun refreshMe() { viewModelScope.launch { try { loadMe() } catch (e: Exception) { } } }
    fun setPresence(status: String) { rt.send("SetPresence", status) }
    fun logoutAll() {
        viewModelScope.launch {
            try { VyHttp.post(ctx, "/api/auth/logout-all") } catch (e: Exception) { }
            logout()
        }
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
        if (joinedDm > 0) try { rt.invoke("JoinDirect", joinedDm) } catch (e: Exception) { }
        if (channelId > 0 || dmId > 0) loadLatest(merge = true)
        if (view == "friends") try { loadFriends() } catch (e: Exception) { }
        if (serverId > 0) try { loadVoice(serverId) } catch (e: Exception) { }
    }

    // ── servidores e canais ──
    suspend fun loadServers() {
        val a = VyHttp.arr(ctx, "/api/servers")
        applyServers(a); NatCache.put(ctx, "servers", a.toString())
    }
    private fun applyServers(a: JSONArray) {
        val list = (0 until a.length()).map { val o = a.getJSONObject(it); NSrv(o.optInt("id"), o.optString("name"), NJson.str(o, "iconUrl")) }
        if (list != servers.toList()) { servers.clear(); servers.addAll(list) }
    }

    suspend fun loadUnread() {
        val a = VyHttp.arr(ctx, "/api/unread")
        unread.clear(); unreadN.clear()
        for (i in 0 until a.length()) { val o = a.getJSONObject(i); val cid = o.optInt("channelId"); serverOf[cid] = o.optInt("serverId"); if (cid != channelId || !foreground) { unread[cid] = o.optInt("mentions"); unreadN[cid] = o.optInt("count", 1) } }
        try { loadDms() } catch (e: Exception) { }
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
    /** v7.74: mensagens não lidas no servidor (soma dos canais) */
    fun serverUnreadCount(sid: Int): Int { var n = 0; for ((cid, c) in unreadN) if (serverOf[cid] == sid && unread.containsKey(cid)) n += c; return n }

    fun openServer(sid: Int, wantChannel: Int = 0) {
        serverId = sid; railHome = false
        loadServerOnly(sid, wantChannel, open = true)
    }

    /** canais e salas do servidor; open = abre o último canal (ou o pedido) */
    private fun applyChannels(sid: Int, a: JSONArray, c: JSONArray) {
        val chs = (0 until a.length()).map { val o = a.getJSONObject(it); serverOf[o.optInt("id")] = sid
            NChan(o.optInt("id"), sid, o.optString("name"), o.optString("type", "Text"), o.optInt("position"), if (o.isNull("categoryId")) null else o.optInt("categoryId"), o.optBoolean("isPrivate")) }
        val cats = (0 until c.length()).map { val o = c.getJSONObject(it); NCat(o.optInt("id"), o.optString("name"), o.optInt("position")) }
        if (chs != channels.toList()) { channels.clear(); channels.addAll(chs) }
        if (cats != categories.toList()) { categories.clear(); categories.addAll(cats) }
    }

    private fun loadServerOnly(sid: Int, wantChannel: Int = 0, open: Boolean = false) {
        // v7.63: o que estava guardado aparece na hora (a lista de canais não fica vazia enquanto carrega)
        if (channels.none { it.serverId == sid }) NatCache.arr(ctx, "ch-$sid")?.let { a -> applyChannels(sid, a, NatCache.arr(ctx, "cat-$sid") ?: JSONArray()) }
        viewModelScope.launch {
            try {
                val chs = async { VyHttp.arr(ctx, "/api/servers/$sid/channels") }
                val cats = async { try { VyHttp.arr(ctx, "/api/servers/$sid/categories") } catch (e: Exception) { JSONArray() } }
                val a = chs.await(); val c = cats.await()
                if (serverId != sid) return@launch
                applyChannels(sid, a, c)
                NatCache.put(ctx, "ch-$sid", a.toString()); NatCache.put(ctx, "cat-$sid", c.toString())
                launch { try { loadVoice(sid) } catch (e: Exception) { } }
                val text = channels.filter { it.type == "Text" }.sortedWith(compareBy({ it.cat?.let { c2 -> categories.firstOrNull { it.id == c2 }?.pos } ?: -1 }, { it.pos }))
                val target = listOf(wantChannel, NatPrefs.lastChannel(ctx, sid)).firstOrNull { w -> w > 0 && text.any { it.id == w } } ?: text.firstOrNull()?.id ?: 0
                if (!open) return@launch
                if (target > 0 && (wantChannel > 0 || channelId == 0 || channels.none { it.id == channelId })) openChannel(target)
                else if (target == 0 && view == "channel") { channelId = 0; messages.clear() }
            } catch (e: Exception) { toast(e.message ?: "Não deu para abrir o servidor.") }
        }
    }

    suspend fun loadVoice(sid: Int) {
        val a = VyHttp.arr(ctx, "/api/servers/$sid/voice")
        if (serverId != sid) return
        voice.clear()
        for (i in 0 until a.length()) { val o = a.getJSONObject(i); voice.add(NVoice(o.optInt("channelId"), o.optInt("userId"), NJson.str(o, "name"), NJson.str(o, "avatarUrl"), o.optBoolean("streaming"))) }
    }

    val channel: NChan? get() = channels.firstOrNull { it.id == channelId }
    val server: NSrv? get() = servers.firstOrNull { it.id == serverId }
    val dm: NDm? get() = dms.firstOrNull { it.id == dmId }

    /** caminho da conversa aberta (canal ou conversa direta) */
    private fun chatBase(): String? = when { channelId > 0 -> "/api/channels/$channelId"; dmId > 0 -> "/api/social/dms/$dmId"; else -> null }
    private fun msgPath(id: Long) = if (dmId > 0) "/api/social/dms/messages/$id" else "/api/messages/$id"
    private fun parse(o: JSONObject, att: JSONObject? = null): NMsg {
        val me = me
        return if (dmId > 0) NJson.dmMsg(o, me, dm, att) else NJson.msg(o, me?.id ?: 0, att)
    }
    /** a conversa aberta mudou no meio do caminho? (resposta velha é descartada) */
    private fun same(key: String) = key == chatKey()
    private fun chatKey() = if (dmId > 0) "dm-$dmId" else "ch-$channelId"

    private suspend fun leaveCurrent() {
        if (joined > 0) try { rt.invoke("LeaveChannel", joined) } catch (e: Exception) { }
        if (joinedDm > 0) try { rt.invoke("LeaveDirect", joinedDm) } catch (e: Exception) { }
        joined = 0; joinedDm = 0
    }

    private fun resetChat() {
        messages.clear(); hasMore = true; msgError = ""; replyTo = null; editing = null; typing.clear(); detached = false; jumpTarget = null; threadRoot = null; threadMsgs.clear()
    }

    fun openChannel(cid: Int) {
        val ch = channels.firstOrNull { it.id == cid } ?: return
        if (ch.type == "Voice") { joinVoice(ch); return }   // v7.61: sala de voz na tela nativa (a página conecta por baixo)
        if (ch.type != "Text") { openWeb.tryEmit("#/s/${ch.serverId}/${ch.id}"); return }
        railHome = false
        if (view == "channel" && channelId == cid && messages.isNotEmpty()) return
        view = "channel"; dmId = 0
        channelId = cid; NatPrefs.setLast(ctx, ch.serverId, cid); NatPrefs.setHome(ctx, false); NatPrefs.visibleKey = "ch-$cid"
        resetChat(); unread.remove(cid); unreadN.remove(cid)
        viewModelScope.launch {
            leaveCurrent()
            try { rt.invoke("JoinChannel", cid) } catch (e: Exception) { }
            joined = cid
        }
        viewModelScope.launch { loadLatest(merge = false) }
    }

    /** Conversa direta aberta nas telas nativas. */
    fun openDm(convId: Long) {
        railHome = true
        if (view == "dm" && dmId == convId && messages.isNotEmpty()) return
        view = "dm"; channelId = 0
        dmId = convId; NatPrefs.setLastDm(ctx, convId); NatPrefs.setHome(ctx, true); NatPrefs.visibleKey = "dm-$convId"
        resetChat()
        val i = dms.indexOfFirst { it.id == convId }; if (i >= 0 && dms[i].unread > 0) dms[i] = dms[i].copy(unread = 0)
        viewModelScope.launch {
            if (dms.none { it.id == convId }) try { loadDms() } catch (e: Exception) { }
            leaveCurrent()
            try { rt.invoke("JoinDirect", convId) } catch (e: Exception) { }
            joinedDm = convId
        }
        viewModelScope.launch { loadLatest(merge = false) }
    }

    /** Abre (ou cria) a conversa com alguém. */
    fun dmWith(uid: Int) {
        viewModelScope.launch {
            try { val c = VyHttp.post(ctx, "/api/social/dms/with/$uid") as? JSONObject ?: return@launch; loadDms(); openDm(c.optLong("id")) }
            catch (e: Exception) { toast(e.message ?: "Não deu para abrir a conversa.") }
        }
    }

    /** a mesma tela na página (o que ainda não é nativo: busca, fixadas, membros, tópicos, loja...) */
    fun webRoute(): String = when (view) {
        "dm" -> if (dmId > 0) "#/dm/$dmId" else "#/inicio"
        "channel" -> channel?.let { "#/s/${it.serverId}/${it.id}" } ?: "#/inicio"
        else -> "#/friends"
    }

    fun showFriends() { railHome = true; view = "friends"; NatPrefs.visibleKey = ""; viewModelScope.launch { try { loadFriends() } catch (e: Exception) { toast(e.message ?: "") } } }
    fun showHome() { railHome = true }

    private suspend fun loadLatest(merge: Boolean) {
        val key = chatKey(); val base = chatBase() ?: return
        pendingJump?.let { j -> pendingJump = null; loadAround(j); return }   // v7.65: abriu a conversa para ir até uma mensagem
        if (!merge && messages.isEmpty()) {   // v7.63: as últimas mensagens guardadas aparecem na hora
            NatCache.arr(ctx, "msgs-$key")?.let { a -> try { messages.addAll((0 until a.length()).map { parse(a.getJSONObject(it)) }) } catch (e: Exception) { messages.clear() } }
        }
        if (!merge && messages.isEmpty()) loadingMsgs = true
        try {
            val a = VyHttp.arr(ctx, "$base/messages?take=50")
            if (!same(key)) return
            NatCache.put(ctx, "msgs-$key", withoutTemporary(a).toString())   // v7.70: mensagem que some sozinha não fica guardada no celular
            val list = (0 until a.length()).map { parse(a.getJSONObject(it)) }
            if (!merge || messages.isEmpty()) { messages.clear(); messages.addAll(list); hasMore = list.size >= 50 }
            else {
                val oldest = list.firstOrNull()?.id ?: 0
                // troca o trecho recente pelo que veio do servidor (editadas, apagadas, novas durante a queda)
                val keep = messages.filter { it.id < oldest && !it.pending }
                messages.clear(); messages.addAll(keep); messages.addAll(list)
                if (list.isEmpty()) hasMore = false
            }
            msgError = ""
            fixDmNames()   // v7.66
            markRead()
        } catch (e: Exception) { if (same(key)) msgError = e.message ?: "Não deu para carregar as mensagens." }
        finally { if (same(key)) loadingMsgs = false }
    }

    fun loadOlder() {
        if (loadingOlder || !hasMore || messages.isEmpty()) return
        val key = chatKey(); val base = chatBase() ?: return; val before = messages.first().id
        loadingOlder = true
        viewModelScope.launch {
            try {
                val a = VyHttp.arr(ctx, "$base/messages?take=50&before=$before")
                if (!same(key)) return@launch
                val list = (0 until a.length()).map { parse(a.getJSONObject(it)) }.filter { m -> messages.none { it.id == m.id } }
                messages.addAll(0, list); hasMore = a.length() >= 50
            } catch (e: Exception) { toast(e.message ?: "Não deu para carregar mais.") }
            finally { loadingOlder = false }
        }
    }

    /** v7.65: vai até a mensagem (abre o canal/conversa se precisar) e a destaca */
    fun jumpTo(cid: Int, conv: Long, msgId: Long) {
        val other = if (cid > 0) !(view == "channel" && channelId == cid) else !(view == "dm" && dmId == conv)
        if (other) {
            pendingJump = msgId
            if (cid > 0) { if (channels.none { it.id == cid }) { pendingJump = null; toast("Esse canal não está aberto aqui."); return }; openChannel(cid) } else openDm(conv)
            return
        }
        if (messages.any { it.id == msgId }) { jumpTarget = msgId; return }
        viewModelScope.launch { loadAround(msgId) }
    }

    private suspend fun loadAround(msgId: Long) {
        val key = chatKey(); val base = chatBase() ?: return
        loadingMsgs = true
        try {
            val a = VyHttp.arr(ctx, "$base/messages?around=$msgId&take=50")
            if (!same(key)) return
            val list = (0 until a.length()).map { parse(a.getJSONObject(it)) }
            messages.clear(); messages.addAll(list); hasMore = true; msgError = ""
            detached = true; jumpTarget = msgId
        } catch (e: Exception) { if (same(key)) toast(e.message ?: "Não deu para abrir a mensagem.") }
        finally { if (same(key)) loadingMsgs = false }
    }

    /** volta para as mensagens mais recentes depois de ir até uma antiga */
    fun backToLatest() { detached = false; jumpTarget = null; messages.clear(); hasMore = true; viewModelScope.launch { loadLatest(merge = false) } }

    fun setPinned(m: NMsg, on: Boolean) {
        val p = msgPath(m.id) + "/pin"
        viewModelScope.launch {
            try {
                VyHttp.post(ctx, p, JSONObject().put("pinned", on))
                val i = messages.indexOfFirst { it.id == m.id }; if (i >= 0) messages[i] = messages[i].copy(pinned = on)
                toast(if (on) "Mensagem fixada." else "Mensagem desafixada.")
            } catch (e: Exception) { toast(e.message ?: "Não deu para fixar.") }
        }
    }

    // ── v7.65: tópicos (respostas de uma mensagem do canal) ──
    fun openThread(root: NMsg) {
        if (channelId == 0) return
        threadRoot = root; threadMsgs.clear(); threadLoading = true
        viewModelScope.launch {
            try {
                val o = VyHttp.obj(ctx, "/api/messages/${root.id}/thread?take=100")
                if (threadRoot?.id != root.id) return@launch
                o.optJSONObject("root")?.let { threadRoot = parse(it) }
                val a = o.optJSONArray("messages") ?: JSONArray()
                threadMsgs.clear(); threadMsgs.addAll((0 until a.length()).map { parse(a.getJSONObject(it)) })
            } catch (e: Exception) { toast(e.message ?: "Não deu para abrir o tópico."); threadRoot = null }
            finally { threadLoading = false }
        }
    }
    fun closeThread() { threadRoot = null; threadMsgs.clear() }
    fun sendThread(text: String, onDone: (Boolean) -> Unit) {
        val root = threadRoot ?: return onDone(false); val t = text.trim(); if (t.isEmpty()) return onDone(false)
        viewModelScope.launch {
            try {
                val r = VyHttp.post(ctx, "/api/messages/${root.id}/thread", JSONObject().put("content", t).put("type", "Text")) as? JSONObject
                if (r != null && r.has("id") && threadRoot?.id == root.id && threadMsgs.none { it.id == r.optLong("id") }) threadMsgs.add(parse(r))
                onDone(true)
            } catch (e: Exception) { toast(e.message ?: "Resposta não enviada."); onDone(false) }
        }
    }

    fun retryMessages() { viewModelScope.launch { loadLatest(merge = false) } }

    private var readJob: Job? = null
    fun markRead() {
        val base = chatBase() ?: return; val last = messages.lastOrNull { !it.pending }?.id ?: return
        if (!foreground) return
        val dmNow = dmId
        readJob?.cancel()
        readJob = viewModelScope.launch {
            delay(500)
            try {
                if (dmNow > 0) { VyHttp.post(ctx, "$base/read"); val i = dms.indexOfFirst { it.id == dmNow }; if (i >= 0 && dms[i].unread > 0) dms[i] = dms[i].copy(unread = 0) }
                else VyHttp.post(ctx, "$base/read", JSONObject().put("messageId", last))
            } catch (e: Exception) { }
        }
    }

    // ── enviar ──
    fun send(text: String, onDone: (Boolean) -> Unit) {
        val t = text.trim(); val base = chatBase(); val key = chatKey()
        if (t.isEmpty() || base == null) { onDone(false); return }
        val ed = editing
        viewModelScope.launch {
            try {
                if (ed != null) {
                    VyHttp.call(ctx, "PATCH", msgPath(ed.id), JSONObject().put("content", t))
                    val i = messages.indexOfFirst { it.id == ed.id }; if (i >= 0) messages[i] = messages[i].copy(content = t, edited = true)
                    editing = null
                } else {
                    val body = JSONObject().put("content", t).put("type", "Text").put("expiresInMinutes", PagePrefs.expire(ctx, dmId > 0))   // v7.67: mensagens temporárias
                    replyTo?.let { body.put("replyToId", it.id) }
                    val r = VyHttp.post(ctx, "$base/messages", body)
                    replyTo = null
                    (r as? JSONObject)?.let { o -> if (o.has("id") && same(key)) addMsg(parse(o)) }
                }
                lastTypingSent = 0
                onDone(true)
            } catch (e: Exception) { toast(e.message ?: "Mensagem não enviada."); onDone(false) }
        }
    }

    /** v7.64: manda uma figurinha da coleção na conversa aberta */
    fun sendSticker(stickerKey: String) {
        val base = chatBase() ?: return; val key = chatKey()
        viewModelScope.launch {
            try {
                val body = JSONObject().put("content", "").put("sticker", stickerKey).put("expiresInMinutes", PagePrefs.expire(ctx, dmId > 0))
                replyTo?.let { body.put("replyToId", it.id) }
                val r = VyHttp.post(ctx, "$base/messages", body)
                replyTo = null
                (r as? JSONObject)?.let { o -> if (o.has("id") && same(key)) addMsg(parse(o)) }
            } catch (e: Exception) { toast(e.message ?: "Figurinha não enviada.") }
        }
    }

    fun typingNow() {
        val now = System.currentTimeMillis()
        if (now - lastTypingSent < 4000) return
        when { channelId > 0 -> rt.send("TypingChannel", channelId, true); dmId > 0 -> rt.send("TypingDirect", dmId, true); else -> return }
        lastTypingSent = now
    }

    fun react(m: NMsg, emoji: String) {
        val p = msgPath(m.id) + "/reactions"
        viewModelScope.launch { try { VyHttp.post(ctx, p, JSONObject().put("emoji", emoji)) } catch (e: Exception) { toast(e.message ?: "Não deu para reagir.") } }
    }

    fun delete(m: NMsg) {
        val p = msgPath(m.id)
        viewModelScope.launch {
            try { VyHttp.call(ctx, "DELETE", p); dropMessages { it.id == m.id } }
            catch (e: Exception) { toast(e.message ?: "Não deu para excluir.") }
        }
    }

    /** caminho de envio de arquivos da conversa aberta (a bandeja mostra só os desta conversa) */
    val filesPath: String get() = chatBase()?.let { "$it/files" } ?: ""

    /** Fotos/arquivos escolhidos no seletor do Android: o próprio Android envia (segundo plano, nova tentativa, foto sem GPS). */
    /** v7.73: fotos/vídeos de visualização única que você já abriu (nesta sessão; o servidor guarda de vez) */
    val onceSeen = mutableStateListOf<Long>()

    fun attach(uris: List<Uri>, once: Boolean = false) {
        val path = filesPath; if (path.isEmpty() || uris.isEmpty()) return
        viewModelScope.launch(Dispatchers.IO) {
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
                    val exp = PagePrefs.expire(ctx, dmId > 0)   // v7.67
                    if (once && !(mime.startsWith("image/") || mime.startsWith("video/"))) { toast("$name: visualização única é só para foto ou vídeo."); continue }
                    val fields = JSONObject().put("expiresInMinutes", if (exp > 0) exp.toString() else "")
                    if (once) fields.put("once", "true")   // v7.73: visualização única
                    NativeUpload.fromUri(ctx, u, path, name, mime, size, fields, NativeUpload.isPhoto(mime))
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

    // ── conversas diretas e amigos ──
    suspend fun loadDms() {
        val d = VyHttp.arr(ctx, "/api/social/dms")
        applyDms(d); NatCache.put(ctx, "dms", d.toString())
        pushShareTargets(d)
    }
    private fun applyDms(d: JSONArray) {
        val list = (0 until d.length()).map { val o = d.getJSONObject(it)
            NDm(o.optLong("id"), o.optInt("otherUserId"), NJson.str(o, "username"), NJson.str(o, "displayName").ifEmpty { NJson.str(o, "username") }, NJson.str(o, "avatarUrl"),
                NJson.str(o, "status").ifEmpty { "Offline" }, NJson.str(o, "lastMessage"), NJson.time(NJson.str(o, "lastAt")),
                if (o.optLong("id") == dmId && foreground && view == "dm") 0 else o.optInt("unread")) }
        if (list != dms.toList()) { dms.clear(); dms.addAll(list) }
        fixDmNames()
    }
    /** v7.66: mensagens da conversa aberta lidas antes da lista de conversas chegar ficavam como "Usuário" (o nome trocado):
     *  agora pegam o nome e a foto certos assim que a lista chega */
    private fun fixDmNames() {
        if (view != "dm" || dmId == 0L) return
        val peer = dm ?: return; val mine = me ?: return
        for (i in messages.indices) {
            val m = messages[i]
            val (n, u, av) = if (m.userId == mine.id) Triple(mine.name, mine.username, mine.avatar) else Triple(peer.name, peer.username, peer.avatar)
            if (m.author != n || m.avatar != av) messages[i] = m.copy(author = n, username = u, avatar = av)
        }
    }
    private var dmsJob: Job? = null
    private fun loadDmsSoon() { dmsJob?.cancel(); dmsJob = viewModelScope.launch { delay(400); try { loadDms() } catch (e: Exception) { } } }

    suspend fun loadFriends() {
        val f = VyHttp.arr(ctx, "/api/social/friends")
        friends.clear()
        for (i in 0 until f.length()) { val o = f.getJSONObject(i); friends.add(NFriend(o.optInt("id"), NJson.str(o, "username"), NJson.str(o, "displayName").ifEmpty { NJson.str(o, "username") }, NJson.str(o, "avatarUrl"), NJson.str(o, "status").ifEmpty { "Offline" })) }
        friends.sortWith(compareBy({ if (it.status == "Offline") 1 else 0 }, { it.name.lowercase() }))
        loadPending()
    }
    suspend fun loadPending() {
        val p = VyHttp.arr(ctx, "/api/social/friends/pending")
        pending.clear()
        for (i in 0 until p.length()) { val o = p.getJSONObject(i); pending.add(NPending(o.optLong("id"), o.optInt("userId"), NJson.str(o, "username"), NJson.str(o, "displayName").ifEmpty { NJson.str(o, "username") }, o.optBoolean("incoming"))) }
    }
    val pendingIn: Int get() = pending.count { it.incoming }

    private var findSeq = 0
    fun search(q0: String) {
        val q = q0.trim().trimStart('@').trim(); val my = ++findSeq
        viewModelScope.launch {
            if (q.length == 1) { found.clear(); return@launch }
            delay(if (q.isEmpty()) 0 else 350)
            if (my != findSeq) return@launch
            finding = true
            try {
                val a = VyHttp.arr(ctx, if (q.isEmpty()) "/api/social/users/suggestions" else "/api/social/users/search?q=" + java.net.URLEncoder.encode(q, "UTF-8"))
                if (my != findSeq) return@launch
                found.clear()
                for (i in 0 until a.length()) { val o = a.getJSONObject(i); found.add(NFound(o.optInt("id"), NJson.str(o, "username"), NJson.str(o, "displayName").ifEmpty { NJson.str(o, "username") }, NJson.str(o, "avatarUrl"), NJson.str(o, "relationship").ifEmpty { "None" }, NJson.str(o, "status"))) }
            } catch (e: Exception) { if (my == findSeq) toast(e.message ?: "Não deu para procurar.") }
            finally { if (my == findSeq) finding = false }
        }
    }

    fun friendRequest(uid: Int) {
        viewModelScope.launch {
            try {
                val r = VyHttp.post(ctx, "/api/social/friends/request", JSONObject().put("userId", uid)) as? JSONObject
                toast(if (r?.optString("status") == "Accepted") "Agora vocês são amigos!" else "Pedido de amizade enviado.")
                val i = found.indexOfFirst { it.id == uid }; if (i >= 0) found[i] = found[i].copy(relationship = if (r?.optString("status") == "Accepted") "Friend" else "Outgoing")
                loadFriends()
            } catch (e: Exception) { toast(e.message ?: "Não deu para enviar o pedido.") }
        }
    }
    fun answerRequest(p: NPending, accept: Boolean) {
        viewModelScope.launch {
            try { VyHttp.post(ctx, "/api/social/friends/${p.id}/action", JSONObject().put("action", if (accept) "accept" else "reject")); if (accept) toast("Agora vocês são amigos!"); loadFriends() }
            catch (e: Exception) { toast(e.message ?: "Não deu.") }
        }
    }
    /** desfaz a amizade ou cancela o pedido enviado */
    fun removeFriend(uid: Int) {
        viewModelScope.launch {
            try { VyHttp.call(ctx, "DELETE", "/api/social/friends/$uid"); loadFriends() }
            catch (e: Exception) { toast(e.message ?: "Não deu.") }
        }
    }

    // ── tempo real ──
    private fun addMsg(m: NMsg) {
        if (detached && messages.none { it.id == m.id }) { if (m.userId == me?.id) backToLatest(); return }   // v7.65: olhando mensagens antigas — a nova aparece ao voltar
        val i = messages.indexOfFirst { it.id == m.id }
        if (i >= 0) { messages[i] = m.copy(att = m.att ?: messages[i].att); return }
        messages.add(m)
        typing.remove(m.userId)
        markRead()
    }

    private fun reacts(rs: JSONArray, myId: Int) = (0 until rs.length()).mapNotNull { k ->
        val x = rs.optJSONObject(k) ?: return@mapNotNull null; val ids = x.optJSONArray("userIds") ?: JSONArray()
        NReact(x.optString("emoji"), x.optInt("count"), (0 until ids.length()).any { ids.optInt(it) == myId })
    }

    private fun onEvent(name: String, a: JSONArray) {
        val myId = me?.id ?: 0
        when (name) {
            "messagecreated" -> { val o = a.optJSONObject(0) ?: return; if (channelId > 0 && o.optInt("channelId") == channelId && (o.isNull("threadId") || o.optLong("threadId") == 0L)) addMsg(parse(o)) }
            "filecreated" -> { val x = a.optJSONObject(0) ?: return; val m = x.optJSONObject("message") ?: return; if (channelId > 0 && m.optInt("channelId") == channelId) addMsg(parse(m, x.optJSONObject("attachment"))) }
            "messageupdated", "directmessageupdated" -> {
                val o = a.optJSONObject(0) ?: return
                val mine = if (name == "messageupdated") channelId > 0 && o.optInt("channelId") == channelId else dmId > 0 && o.optLong("conversationId") == dmId
                if (!mine) return
                val i = messages.indexOfFirst { it.id == o.optLong("id") }; if (i < 0) return
                val n = parse(o); messages[i] = n.copy(att = messages[i].att ?: n.att)
            }
            "messagedeleted" -> if (channelId > 0 && a.optInt(0) == channelId) dropMessages { it.id == a.optLong(1) }
            "directmessagedeleted" -> if (dmId > 0 && a.optLong(0) == dmId) dropMessages { it.id == a.optLong(1) }
            "reactionschanged", "directreactionschanged" -> {
                val mine = if (name == "reactionschanged") channelId > 0 && a.optInt(0) == channelId else dmId > 0 && a.optLong(0) == dmId
                if (!mine) return
                val rx = reacts(a.optJSONArray(2) ?: JSONArray(), myId); val mid = a.optLong(1)
                threadRoot?.let { r -> if (r.id == mid) threadRoot = r.copy(reactions = rx) }   // v7.65: tópico aberto
                val t = threadMsgs.indexOfFirst { it.id == mid }; if (t >= 0) threadMsgs[t] = threadMsgs[t].copy(reactions = rx)
                val i = messages.indexOfFirst { it.id == mid }; if (i < 0) return
                messages[i] = messages[i].copy(reactions = rx)
            }
            "threadmessagecreated" -> {   // v7.65: resposta nova no tópico aberto
                val x = a.optJSONObject(0) ?: return; val o = x.optJSONObject("message") ?: return
                val root = threadRoot ?: return
                if (o.optLong("threadId") == root.id && threadMsgs.none { it.id == o.optLong("id") }) threadMsgs.add(parse(o, x.optJSONObject("attachment")))
            }
            "threadupdated" -> {
                if (channelId == 0 || a.optInt(0) != channelId) return
                val i = messages.indexOfFirst { it.id == a.optLong(1) }; if (i >= 0) messages[i] = messages[i].copy(threadCount = a.optInt(2))
            }
            "channeltyping" -> {
                if (channelId == 0 || a.optInt(0) != channelId || a.optInt(1) == myId) return
                if (a.optBoolean(3)) typing[a.optInt(1)] = a.optString(2) to (System.currentTimeMillis() + 8000) else typing.remove(a.optInt(1))
            }
            "directtyping" -> {
                if (dmId == 0L || a.optLong(0) != dmId || a.optInt(1) == myId) return
                if (a.optBoolean(2)) typing[a.optInt(1)] = (dm?.name ?: "Alguém") to (System.currentTimeMillis() + 8000) else typing.remove(a.optInt(1))
            }
            "directmessagecreated" -> {
                val o = a.optJSONObject(0) ?: return
                val conv = o.optLong("conversationId")
                if (dmId > 0 && conv == dmId) addMsg(parse(o))
                loadDmsSoon()
            }
            "directnotification" -> loadDmsSoon()
            "channelactivity" -> {
                val sid = a.optInt(0); val cid = a.optInt(1)
                serverOf[cid] = sid
                if (cid == channelId && foreground && view == "channel") { markRead(); return }
                val ment = a.optJSONArray(3); val mentioned = ment != null && (0 until ment.length()).any { ment.optInt(it) == myId }
                unread[cid] = (unread[cid] ?: 0) + if (mentioned) 1 else 0
                unreadN[cid] = minOf(999, (unreadN[cid] ?: 0) + 1)   // v7.74
            }
            "channelschanged" -> if (a.optInt(0) == serverId) openServer(serverId)
            "serverupdated", "serverdeleted" -> viewModelScope.launch {
                try { loadServers() } catch (e: Exception) { }
                if (serverId > 0 && servers.none { it.id == serverId }) { serverId = 0; if (channelId > 0) { channelId = 0; messages.clear() }; servers.firstOrNull()?.let { openServer(it.id) } }
            }
            "voicestatechanged" -> {
                val o = a.optJSONObject(0) ?: return
                if (o.optInt("serverId") != serverId) return
                voice.removeAll { it.userId == o.optInt("userId") }
                if (a.optBoolean(1)) voice.add(NVoice(o.optInt("channelId"), o.optInt("userId"), NJson.str(o, "name"), NJson.str(o, "avatarUrl"), o.optBoolean("streaming")))
            }
            "presencechanged" -> {
                val uid = a.optInt(0); val st = a.optString(1, "Offline")
                val i = friends.indexOfFirst { it.id == uid }; if (i >= 0) friends[i] = friends[i].copy(status = st)
                val k = dms.indexOfFirst { it.otherUserId == uid }; if (k >= 0) dms[k] = dms[k].copy(status = st)
            }
            "friendrequestreceived" -> { toast("Você recebeu um pedido de amizade."); viewModelScope.launch { try { loadPending() } catch (e: Exception) { } } }
            "friendshipchanged" -> viewModelScope.launch { try { loadFriends() } catch (e: Exception) { } }
            "sessionrevoked" -> { VyHttp.clearSession(ctx); NatCache.clear(ctx); rt.stop(); auth = NAuth.LoggedOut }
        }
    }
}
