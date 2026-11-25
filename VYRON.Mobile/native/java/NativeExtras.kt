package br.com.vyronbr.app

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import org.json.JSONArray
import org.json.JSONObject
import java.text.SimpleDateFormat
import java.util.Locale

/*
 * VYRON v7.65 — busca, mensagens fixadas, membros e tópicos nas telas nativas do Android (antes abriam a versão completa).
 * Tocar num resultado ou numa fixada vai até a mensagem na conversa (destacada); "↓ Ir para as mensagens recentes" volta.
 */
private val XBg: Color get() = NTheme.p.bg   // v7.67: tema
private val XPanel: Color get() = NTheme.p.panel   // v7.67: tema
private val XInput: Color get() = NTheme.p.input   // v7.67: tema
private val XAccent: Color get() = NTheme.p.accent   // v7.67: tema
private val XMuted = Color(0xFF8FA6C4)
private val XText = Color(0xFFC9D6E8)
private val XGreen = Color(0xFF3DFFA2)

/** Tela cheia por cima do chat, com a seta de voltar (o Voltar do Android também fecha). */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun FullPanel(title: String, close: () -> Unit, actions: @Composable RowScope.() -> Unit = {}, content: @Composable ColumnScope.() -> Unit) {
    Dialog(onDismissRequest = close, properties = DialogProperties(usePlatformDefaultWidth = false, decorFitsSystemWindows = false)) {
        BackHandler(onBack = close)
        Column(Modifier.fillMaxSize().background(XBg).statusBarsPadding().navigationBarsPadding().imePadding()) {
            TopAppBar(title = { Text(title, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                navigationIcon = { IconButton(onClick = close) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Voltar") } },
                actions = actions, colors = TopAppBarDefaults.topAppBarColors(containerColor = XBg))
            content()
        }
    }
}

@Composable
private fun SmallAvatar(uid: Int, name: String, url: String, size: Int = 36) {
    val ctx = LocalContext.current
    val ok = url.startsWith("/media/") || url.startsWith("/api/files/")
    val img by produceState(if (ok) VyImages.cached(url, size * 3) else null, url) { if (ok && value == null) value = VyImages.load(ctx, url, size * 3) }
    Box(Modifier.size(size.dp).clip(CircleShape).background(NText.color(uid)), contentAlignment = Alignment.Center) {
        val b = img
        if (b != null) androidx.compose.foundation.Image(b, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
        else Text(NText.initials(name), color = Color(0xFF04201E), fontWeight = FontWeight.Bold, fontSize = (size / 2.6).sp)
    }
}

private val DF = SimpleDateFormat("dd/MM/yy HH:mm", Locale("pt", "BR"))

/** Linha de resultado (busca e fixadas): autor, onde, quando e o começo da mensagem. */
@Composable
private fun ResultRow(m: NMsg, where: String, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().clickable(onClick = onClick).padding(horizontal = 14.dp, vertical = 10.dp)) {
        SmallAvatar(m.userId, m.author, m.avatar)
        Column(Modifier.weight(1f).padding(start = 10.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(m.author, fontWeight = FontWeight.SemiBold, color = NText.color(m.userId), maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
                if (where.isNotEmpty()) Text("  " + where, color = XMuted, fontSize = 12.sp, maxLines = 1)
                Text("  " + DF.format(java.util.Date(m.at)), color = XMuted, fontSize = 11.sp, maxLines = 1)
            }
            val body = when {
                m.sticker != null -> "🏷️ Figurinha"
                m.att != null && m.type.equals("Voice", true) -> "🎤 Mensagem de áudio"
                m.att != null -> "📎 " + m.att.name
                else -> m.content
            }
            Text(body.replace('\n', ' '), color = XText, fontSize = 14.sp, maxLines = 3, overflow = TextOverflow.Ellipsis)
        }
    }
    HorizontalDivider(color = Color(0xFF13294A))
}

private fun parseList(vm: NativeVm, a: JSONArray): List<NMsg> = (0 until a.length()).mapNotNull { i ->
    val o = a.optJSONObject(i) ?: return@mapNotNull null
    if (vm.view == "dm") NJson.dmMsg(o, vm.me, vm.dm) else NJson.msg(o, vm.me?.id ?: 0)
}

// ── busca ──
@Composable
fun SearchScreen(vm: NativeVm, close: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val inDm = vm.view == "dm"
    var q by rememberSaveable { mutableStateOf("") }
    var onlyHere by remember { mutableStateOf(false) }
    val results = remember { mutableStateListOf<NMsg>() }
    var total by remember { mutableIntStateOf(-1) }
    var busy by remember { mutableStateOf(false) }
    var err by remember { mutableStateOf("") }
    val focus = remember { FocusRequester() }
    LaunchedEffect(Unit) { delay(150); try { focus.requestFocus() } catch (e: Exception) { } }
    fun run(more: Boolean) {
        val text = q.trim(); if (text.isEmpty()) return
        val skip = if (more) results.size else 0
        val path = if (inDm) "/api/social/dms/${vm.dmId}/search" else "/api/servers/${vm.serverId}/search"
        val extra = if (!inDm && onlyHere && vm.channelId > 0) "&channelId=${vm.channelId}" else ""
        busy = true; err = ""
        scope.launch {
            try {
                val o = VyHttp.obj(ctx, path + "?q=" + java.net.URLEncoder.encode(text, "UTF-8") + "&skip=$skip&take=25" + extra)
                if (!more) results.clear()
                results.addAll(parseList(vm, o.optJSONArray("messages") ?: JSONArray()))
                total = o.optInt("total")
            } catch (e: Exception) { err = e.message ?: "Não deu para buscar." } finally { busy = false }
        }
    }
    FullPanel(if (inDm) "Buscar na conversa" else "Buscar em " + (vm.server?.name ?: "servidor"), close) {
        OutlinedTextField(q, { q = it }, Modifier.fillMaxWidth().padding(horizontal = 12.dp).focusRequester(focus), singleLine = true,
            placeholder = { Text("Palavras, de:nome, tem:imagem, tem:link…") },
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = { run(false) }),
            trailingIcon = { TextButton(onClick = { run(false) }, enabled = q.isNotBlank() && !busy) { Text("Buscar") } })
        Row(Modifier.padding(horizontal = 12.dp, vertical = 4.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            if (!inDm && vm.channelId > 0) {
                FilterChip(selected = !onlyHere, onClick = { onlyHere = false; run(false) }, label = { Text("Servidor todo") })
                FilterChip(selected = onlyHere, onClick = { onlyHere = true; run(false) }, label = { Text("#" + (vm.channel?.name ?: "canal")) })
            }
            for ((k, t) in listOf("tem:imagem" to "🖼️", "tem:arquivo" to "📎", "tem:link" to "🔗")) AssistChip(onClick = { if (!q.contains(k)) q = (q.trim() + " " + k).trim(); run(false) }, label = { Text(t) })
        }
        if (busy && results.isEmpty()) LinearProgressIndicator(Modifier.fillMaxWidth(), color = XAccent)
        if (err.isNotEmpty()) Text(err, color = Color(0xFFFF5A5F), modifier = Modifier.padding(14.dp))
        if (total >= 0) Text(if (total == 0) "Nada encontrado." else "$total resultado" + (if (total == 1) "" else "s"), color = XMuted, fontSize = 12.sp, modifier = Modifier.padding(horizontal = 14.dp, vertical = 4.dp))
        LazyColumn(Modifier.fillMaxSize()) {
            items(results, key = { it.id }) { m ->
                val where = if (inDm) "" else vm.channels.firstOrNull { it.id == m.channelId }?.let { "#" + it.name } ?: ""
                ResultRow(m, where) { close(); vm.jumpTo(if (inDm) 0 else m.channelId, if (inDm) vm.dmId else 0L, m.id) }
            }
            if (total > results.size) item {
                Box(Modifier.fillMaxWidth().padding(12.dp), contentAlignment = Alignment.Center) {
                    if (busy) CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.dp) else TextButton(onClick = { run(true) }) { Text("Mais resultados") }
                }
            }
        }
    }
}

// ── fixadas ──
@Composable
fun PinsScreen(vm: NativeVm, close: () -> Unit) {
    val ctx = LocalContext.current
    val inDm = vm.view == "dm"
    var list by remember { mutableStateOf<List<NMsg>?>(null) }
    var err by remember { mutableStateOf("") }
    LaunchedEffect(Unit) {
        try { list = parseList(vm, VyHttp.arr(ctx, if (inDm) "/api/social/dms/${vm.dmId}/pins" else "/api/channels/${vm.channelId}/pins")) }
        catch (e: Exception) { err = e.message ?: "Não deu para carregar." }
    }
    FullPanel("Mensagens fixadas", close) {
        val l = list
        when {
            err.isNotEmpty() -> Text(err, color = Color(0xFFFF5A5F), modifier = Modifier.padding(16.dp))
            l == null -> LinearProgressIndicator(Modifier.fillMaxWidth(), color = XAccent)
            l.isEmpty() -> Text("Nenhuma mensagem fixada aqui. Segure uma mensagem › 📌 Fixar.", color = XMuted, modifier = Modifier.padding(16.dp))
            else -> LazyColumn(Modifier.fillMaxSize()) {
                items(l, key = { it.id }) { m -> ResultRow(m, "") { close(); vm.jumpTo(if (inDm) 0 else vm.channelId, if (inDm) vm.dmId else 0L, m.id) } }
            }
        }
    }
}

// ── membros ──
private data class NMember(val uid: Int, val name: String, val username: String, val avatar: String, val role: String, val status: String)

@Composable
fun MembersScreen(vm: NativeVm, close: () -> Unit) {
    val ctx = LocalContext.current
    var list by remember { mutableStateOf<List<NMember>?>(null) }
    var err by remember { mutableStateOf("") }
    var q by remember { mutableStateOf("") }
    LaunchedEffect(vm.serverId) {
        try {
            val a = VyHttp.arr(ctx, "/api/servers/${vm.serverId}/members")
            list = (0 until a.length()).mapNotNull { i ->
                val o = a.optJSONObject(i) ?: return@mapNotNull null
                NMember(o.optInt("userId"), NJson.str(o, "displayName").ifEmpty { NJson.str(o, "username") }, NJson.str(o, "username"), NJson.str(o, "avatarUrl"), NJson.str(o, "role"), NJson.str(o, "status").ifEmpty { "Offline" })
            }
        } catch (e: Exception) { err = e.message ?: "Não deu para carregar." }
    }
    FullPanel("Membros" + (list?.let { " — ${it.size}" } ?: ""), close) {
        OutlinedTextField(q, { q = it }, Modifier.fillMaxWidth().padding(horizontal = 12.dp), singleLine = true, placeholder = { Text("Procurar pessoa") })
        val l = list
        when {
            err.isNotEmpty() -> Text(err, color = Color(0xFFFF5A5F), modifier = Modifier.padding(16.dp))
            l == null -> LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 8.dp), color = XAccent)
            else -> {
                val f = q.trim().lowercase()
                val shown = l.filter { f.isEmpty() || it.name.lowercase().contains(f) || it.username.lowercase().contains(f) }
                val rank = { r: String -> when (r) { "Owner" -> 0; "Admin" -> 1; "Moderator" -> 2; else -> 3 } }
                val on = shown.filter { it.status != "Offline" }.sortedWith(compareBy({ rank(it.role) }, { it.name.lowercase() }))
                val off = shown.filter { it.status == "Offline" }.sortedWith(compareBy({ rank(it.role) }, { it.name.lowercase() }))
                LazyColumn(Modifier.fillMaxSize()) {
                    if (on.isNotEmpty()) item { Text("ONLINE — ${on.size}", color = XMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 16.dp, top = 12.dp, bottom = 4.dp)) }
                    items(on, key = { "on" + it.uid }) { MemberRow(it) { vm.profileUid = it.uid } }
                    if (off.isNotEmpty()) item { Text("OFFLINE — ${off.size}", color = XMuted, fontSize = 12.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 16.dp, top = 12.dp, bottom = 4.dp)) }
                    items(off, key = { "off" + it.uid }) { MemberRow(it) { vm.profileUid = it.uid } }
                }
            }
        }
    }
}

@Composable
private fun MemberRow(m: NMember, onClick: () -> Unit) {
    val dot = when (m.status.lowercase()) { "online" -> XGreen; "idle", "ausente", "away" -> Color(0xFFFFC857); "dnd", "ocupado", "busy" -> Color(0xFFFF5A5F); else -> Color(0xFF6B7F99) }
    Row(Modifier.fillMaxWidth().clickable(onClick = onClick).padding(horizontal = 14.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Box {
            Box(Modifier.then(if (m.status == "Offline") Modifier.background(Color.Transparent) else Modifier)) { SmallAvatar(m.uid, m.name, m.avatar, 38) }
            Box(Modifier.align(Alignment.BottomEnd).size(12.dp).clip(CircleShape).background(XBg).padding(2.dp).clip(CircleShape).background(dot))
        }
        Column(Modifier.weight(1f).padding(start = 12.dp)) {
            Text(m.name, fontWeight = FontWeight.SemiBold, color = if (m.status == "Offline") XMuted else XText, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (m.username.isNotEmpty() && m.username != m.name) Text("@" + m.username, color = XMuted, fontSize = 12.sp, maxLines = 1)
        }
        val badge = when (m.role) { "Owner" -> "👑 Dono"; "Admin" -> "🛡️ Admin"; "Moderator" -> "🔧 Moderador"; else -> "" }
        if (badge.isNotEmpty()) Text(badge, color = XAccent, fontSize = 11.sp, modifier = Modifier.clip(RoundedCornerShape(8.dp)).background(XInput).padding(horizontal = 8.dp, vertical = 3.dp))
    }
}

// ── tópico ──
@Composable
fun ThreadScreen(vm: NativeVm, me: NMe, root: NMsg, openWeb: (String) -> Unit, onFile: (NAtt) -> Unit) {
    val ctx = LocalContext.current
    var text by remember(root.id) { mutableStateOf("") }
    var sending by remember { mutableStateOf(false) }
    var reactFor by remember { mutableStateOf<NMsg?>(null) }
    val list = rememberLazyListState()
    val n = vm.threadMsgs.size
    LaunchedEffect(n) { if (n > 0) list.animateScrollToItem(n) }
    FullPanel("Tópico", { vm.closeThread() }) {
        LazyColumn(Modifier.weight(1f).fillMaxWidth(), state = list) {
            item {
                MessageRow(vm, me, root, false, onLong = { reactFor = root }, onImage = { }, onFile = onFile, openWeb = openWeb, inThread = true, onReact = { reactFor = root })
                Text(if (n == 0 && !vm.threadLoading) "Ainda sem respostas — escreva a primeira." else "$n resposta" + (if (n == 1) "" else "s"), color = XMuted, fontSize = 12.sp,
                    modifier = Modifier.padding(start = 16.dp, top = 10.dp, bottom = 4.dp))
                HorizontalDivider(color = Color(0xFF13294A))
                if (vm.threadLoading) LinearProgressIndicator(Modifier.fillMaxWidth(), color = XAccent)
            }
            items(vm.threadMsgs, key = { it.id }) { m ->
                MessageRow(vm, me, m, false, onLong = { reactFor = m }, onImage = { }, onFile = onFile, openWeb = openWeb, inThread = true, onReact = { reactFor = m })
            }
        }
        Row(Modifier.fillMaxWidth().background(XPanel).padding(8.dp), verticalAlignment = Alignment.Bottom) {
            TextField(text, { text = it }, Modifier.weight(1f), maxLines = 5, shape = RoundedCornerShape(22.dp), placeholder = { Text("Responder no tópico") },
                colors = TextFieldDefaults.colors(focusedContainerColor = XInput, unfocusedContainerColor = XInput, focusedIndicatorColor = Color.Transparent, unfocusedIndicatorColor = Color.Transparent))
            IconButton(onClick = { val t = text; if (t.isNotBlank()) { sending = true; text = ""; vm.sendThread(t) { ok -> sending = false; if (!ok && text.isEmpty()) text = t } } }, enabled = text.isNotBlank() && !sending) {
                Icon(Icons.AutoMirrored.Filled.Send, "Enviar", tint = if (text.isNotBlank()) XAccent else XMuted)
            }
        }
    }
    reactFor?.let { m -> EmojiPicker(ctx, { reactFor = null }) { e -> reactFor = null; vm.react(m, e) } }
}
