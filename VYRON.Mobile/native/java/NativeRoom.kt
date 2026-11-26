package br.com.vyronbr.app

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import com.getcapacitor.JSObject
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import org.json.JSONObject

/*
 * VYRON v7.61 — sala de voz e chamada nas telas nativas.
 *
 * A conexão continua na página (servidor, LiveKit, Tencent, chamada direta): ela manda aqui o estado (quem está, quem fala,
 * mudo, câmera — a cada ~0,6 s, só quando muda) e recebe os comandos da tela nativa (mudo, surdo, câmera, trocar câmera,
 * sair). Com a voz nativa ligada (SDK do LiveKit no app), as câmeras e telas aparecem aqui pelo próprio app — e a página
 * para de baixar as mesmas câmeras, para não gastar internet em dobro.
 */

data class RPerson(val id: String, val uid: Int, val name: String, val avatar: String, val muted: Boolean, val speaking: Boolean,
                   val cam: Boolean, val screen: Boolean, val me: Boolean, val ringing: Boolean)
data class RState(val kind: String, val serverId: Int, val channelId: Int, val conv: Long, val title: String, val sub: String, val status: String,
                  val connecting: Boolean, val muted: Boolean, val deaf: Boolean, val cam: Boolean, val camOk: Boolean, val canFlip: Boolean,
                  val native: Boolean, val me: String, val group: Boolean, val people: List<RPerson>,
                  val screenOk: Boolean = false, val sharing: Boolean = false, val screenStarting: Boolean = false)   // v7.64: transmitir a tela daqui

object NativeMedia {
    val state = MutableStateFlow<RState?>(null)
    /** v7.71: o que você está assistindo agora (identidade, é tela?) — vai para a janelinha flutuante ao sair do app */
    var watching by mutableStateOf<Pair<String, Boolean>?>(null)
    var inPip by mutableStateOf(false)
    val toasts = MutableSharedFlow<String>(extraBufferCapacity = 8)

    @JvmStatic fun set(o: JSONObject?) {
        state.value = o?.let { s ->
            val ps = s.optJSONArray("people")
            RState(s.optString("kind"), s.optInt("serverId"), s.optInt("channelId"), s.optLong("conv"), s.optString("title"), s.optString("sub"), s.optString("status"),
                s.optBoolean("connecting"), s.optBoolean("muted"), s.optBoolean("deaf"), s.optBoolean("cam"), s.optBoolean("camOk"), s.optBoolean("canFlip"),
                s.optBoolean("native"), s.optString("me"), s.optBoolean("group"),
                (0 until (ps?.length() ?: 0)).mapNotNull { i -> ps!!.optJSONObject(i)?.let { p ->
                    RPerson(p.optString("id"), p.optInt("uid"), p.optString("name"), if (p.isNull("avatar")) "" else p.optString("avatar"), p.optBoolean("muted"),
                        p.optBoolean("speaking"), p.optBoolean("cam"), p.optBoolean("screen"), p.optBoolean("me"), p.optBoolean("ringing"))
                } }, s.optBoolean("screenOk"), s.optBoolean("sharing"), s.optBoolean("screenStarting"))
        }
    }

    @JvmStatic fun toast(t: String) { toasts.tryEmit(t) }

    /** comando para a página (mute, deaf, cam, flip, leave, web, join, call, pageVideoOn/Off) */
    fun cmd(action: String, extra: Map<String, Any> = emptyMap()) {
        val d = JSObject(); d.put("action", action)
        for ((k, v) in extra) d.put(k, v)
        VyronNativePlugin.emit("mediaCmd", d, true)
    }
}

private val RBg = Color(0xFF061226)
private val RTile: Color get() = NTheme.p.input   // v7.67: tema
private val RAccent: Color get() = NTheme.p.accent   // v7.67: tema
private val RRed = Color(0xFFFF5A5F)
private val RMuted = Color(0xFF8FA6C4)

/** Faixa "na sala/chamada" em cima do chat: tocar abre a tela da sala. */
@Composable
fun RoomBar(st: RState, open: () -> Unit) {
    Row(Modifier.fillMaxWidth().background(Color(0xFF0F3B3A)).clickable(onClick = open).padding(horizontal = 12.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(if (st.kind == "voice") "🔊" else "📞", fontSize = 18.sp)
        Column(Modifier.weight(1f).padding(horizontal = 10.dp)) {
            Text(st.title, fontWeight = FontWeight.Bold, fontSize = 14.sp, color = Color(0xFF3DFFA2), maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(st.status.ifEmpty { if (st.connecting) "Conectando…" else if (st.kind == "voice") "${st.people.size} na sala • tocar para abrir" else "Em chamada • tocar para abrir" },
                fontSize = 11.sp, color = RMuted, maxLines = 1)
        }
        CtlBtn(if (st.muted) "🔇" else "🎙️", st.muted, small = true) { NativeMedia.cmd("mute") }
        Spacer(Modifier.width(6.dp))
        CtlBtn("📞", true, red = true, small = true) { NativeMedia.cmd("leave") }
    }
}

@Composable
private fun CtlBtn(icon: String, active: Boolean, red: Boolean = false, small: Boolean = false, label: String? = null, onClick: () -> Unit) {
    val size = if (small) 38.dp else 56.dp
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        Box(Modifier.size(size).clip(CircleShape).background(when { red -> RRed; active -> Color(0xFF3A1E2A); else -> RTile }).clickable(onClick = onClick), contentAlignment = Alignment.Center) {
            Text(icon, fontSize = if (small) 16.sp else 22.sp)
        }
        if (label != null) Text(label, fontSize = 11.sp, color = RMuted, modifier = Modifier.padding(top = 4.dp))
    }
}

/**
 * Tela da sala/chamada. pending = esperando a página entrar (mostra "Conectando…"); close = minimizar (continua na sala).
 */
@Composable
fun RoomScreen(st: RState?, pending: String, close: () -> Unit, openWeb: (String) -> Unit, watchUid: Int = 0, watched: () -> Unit = {}) {
    val view = LocalView.current
    DisposableEffect(Unit) { view.keepScreenOn = true; onDispose { view.keepScreenOn = false } }
    var outputs by remember { mutableStateOf(false) }
    var shareAsk by remember { mutableStateOf(false) }   // v7.64
    var full by remember { mutableStateOf<RPerson?>(null) }   // v7.64: transmissão em tela cheia (zoom com dois dedos)
    // com o vídeo aparecendo aqui, a página para de baixar as câmeras
    val nativeVideo = st?.native == true
    DisposableEffect(nativeVideo) {
        if (nativeVideo) NativeMedia.cmd("pageVideoOff")
        onDispose { if (nativeVideo) NativeMedia.cmd("pageVideoOn") }
    }
    var more by remember { mutableStateOf(false) }   // v7.68: menu ⋯ (som, saída, virar, TV, versão completa)
    val ctxR = LocalContext.current
    val tv = rememberTvDisplay()   // v7.68: TV ligada como segunda tela (Miracast, HDMI, "Transmitir tela")
    val fullWeb = { st0: RState -> NativeMedia.cmd("web"); openWeb(if (st0.kind == "voice") "#/s/${st0.serverId}/${st0.channelId}" else if (st0.conv > 0) "#/dm/${st0.conv}" else "#/inicio") }
    // v7.68: o texto daqui ficava preto no fundo escuro (o título e os nomes quase sumiam)
    CompositionLocalProvider(LocalContentColor provides Color.White) {
    Column(Modifier.fillMaxSize().background(RBg).statusBarsPadding().navigationBarsPadding()) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = close) { Icon(Icons.Default.KeyboardArrowDown, "Minimizar (continua na sala)", tint = Color.White) }
            Column(Modifier.weight(1f)) {
                Text(st?.title ?: pending.ifEmpty { "Conectando…" }, fontWeight = FontWeight.Bold, fontSize = 18.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                val sub = when {
                    st == null -> "Conectando…"
                    st.status.isNotEmpty() -> st.status
                    st.connecting -> "Conectando…"
                    st.kind == "voice" -> listOf(st.sub, "${st.people.size} na sala").filter { it.isNotEmpty() }.joinToString(" • ")
                    else -> st.sub.ifEmpty { "Em chamada" }
                }
                Text(sub, fontSize = 12.sp, color = RMuted, maxLines = 1)
            }
            if (tv != null && st != null) Text("📺 na TV", color = RAccent, fontSize = 12.sp, modifier = Modifier.padding(end = 12.dp))
        }
        Box(Modifier.weight(1f).fillMaxWidth()) {
            if (st == null) CircularProgressIndicator(Modifier.align(Alignment.Center), color = RAccent)
            else {
                val people = st.people.sortedWith(compareBy({ !(it.screen) }, { !it.cam }, { it.me }))
                // v7.64: alguém transmitindo a tela → a transmissão fica grande em cima (tocar = tela cheia) e as pessoas numa fileira embaixo
                val stage = if (st.native) people.firstOrNull { it.screen && !it.me } else null
                if (stage != null) Column(Modifier.fillMaxSize().padding(8.dp)) {
                    Box(Modifier.weight(1f).fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(Color.Black).clickable { full = stage }) {
                        NativeVideoView(stage.id, true, mirror = false, Modifier.fillMaxSize())
                        Row(Modifier.align(Alignment.TopStart).padding(8.dp).clip(RoundedCornerShape(8.dp)).background(Color(0x99000000)).padding(horizontal = 8.dp, vertical = 3.dp)) {
                            Text("🖥️ " + stage.name + " • tocar para tela cheia", fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                    }
                    Spacer(Modifier.height(8.dp))
                    val rest = people.filter { it !== stage }
                    if (rest.isNotEmpty()) androidx.compose.foundation.lazy.LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        items(rest.size) { i -> Box(Modifier.width(110.dp)) { PersonTile(st, rest[i], 3) } }
                    }
                } else {
                    val cols = if (people.size <= 1) 1 else 2
                    LazyVerticalGrid(GridCells.Fixed(cols), Modifier.fillMaxSize().padding(8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        items(people, key = { it.id + if (it.screen) ":s" else "" }) { p -> PersonTile(st, p, if (people.size > 4) 3 else cols) }   // v7.66: muitas pessoas → câmeras na camada leve
                    }
                }
                if (!st.native && st.people.any { (it.cam || it.screen) && !it.me })
                    Row(Modifier.align(Alignment.BottomCenter).padding(12.dp).clip(RoundedCornerShape(12.dp)).background(Color(0xE6183459))
                        .clickable { NativeMedia.cmd("web"); openWeb(if (st.kind == "voice") "#/s/${st.serverId}/${st.channelId}" else if (st.conv > 0) "#/dm/${st.conv}" else "#/inicio") }
                        .padding(horizontal = 14.dp, vertical = 10.dp)) {
                        Text("📺 Tem câmera ou tela ligada — tocar para ver", fontSize = 13.sp)
                    }
            }
        }
        // v7.68: só o essencial embaixo (microfone, câmera, tela, mais, sair); o resto no ⋯
        if (st != null) Row(Modifier.fillMaxWidth().padding(vertical = 12.dp), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.Top) {
            CtlBtn(if (st.muted) "🔇" else "🎙️", st.muted, label = if (st.deaf) "Surdo" else if (st.muted) "Mudo" else "Microfone") { NativeMedia.cmd("mute") }
            if (st.camOk) CtlBtn("📷", st.cam, label = if (st.cam) "Câmera ✓" else "Câmera") { NativeMedia.cmd("cam") }
            if (st.kind == "voice" && (st.screenOk || st.sharing)) CtlBtn("🖥️", st.sharing, label = when { st.screenStarting -> "Iniciando…"; st.sharing -> "Parar tela"; else -> "Tela" }) {   // v7.64
                if (st.sharing) NativeMedia.cmd("screen") else shareAsk = true
            }
            CtlBtn("⋯", more, label = "Mais") { more = true }
            CtlBtn("📞", true, red = true, label = if (st.kind == "voice") "Sair" else "Desligar") { NativeMedia.cmd("leave") }
        }
    }
    }
    if (more && st != null) MoreSheet(st, tv != null, { more = false }, onOutput = { more = false; outputs = true }, onTv = { more = false; TvCast.openSystemCast(ctxR) }, onWeb = { more = false; fullWeb(st) })
    // v7.68: TV como segunda tela: mostra a transmissão (ou a câmera de quem está sozinho na tela) em tela cheia na TV
    val tvTarget = st?.takeIf { it.native }?.people?.let { ps -> ps.firstOrNull { it.screen && !it.me } ?: full ?: ps.firstOrNull { it.cam && !it.me } }
    // v7.71: alguém transmitindo quando você entra (ou tocou no "AO VIVO" da lista) → a transmissão já abre em tela cheia
    val live = st?.takeIf { it.native }?.people?.let { ps -> (if (watchUid > 0) ps.firstOrNull { it.screen && it.uid == watchUid } else null) ?: ps.firstOrNull { it.screen && !it.me } }
    var autoDone by remember(st?.channelId, st?.conv) { mutableStateOf(false) }
    LaunchedEffect(live?.id, st?.native) {
        if (live != null && !autoDone && full == null) { autoDone = true; full = live; watched() }
    }
    // v7.71: o que vai para a janelinha flutuante se você sair do app (tela cheia aberta, transmissão em destaque ou a câmera de quem está sozinho)
    val pipTarget = full ?: tvTarget
    DisposableEffect(pipTarget?.id, pipTarget?.screen) {
        NativeMedia.watching = pipTarget?.let { it.id to it.screen }
        onDispose { NativeMedia.watching = null }
    }
    if (tv != null && tvTarget != null) TvOut(tv, tvTarget)
    if (outputs) OutputDialog { outputs = false }
    if (shareAsk) ShareScreenDialog({ shareAsk = false }) { mode -> shareAsk = false; NativeMedia.cmd("screen", mapOf("mode" to mode)) }
    full?.let { p ->
        val still = st?.people?.any { it.id == p.id && it.screen } == true
        if (!still) full = null else ScreenFull(p) { full = null }
    }
}

/** v7.68: o que saiu da barra de baixo (para ela ficar só com o essencial) */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun MoreSheet(st: RState, tvOn: Boolean, close: () -> Unit, onOutput: () -> Unit, onTv: () -> Unit, onWeb: () -> Unit) {
    ModalBottomSheet(onDismissRequest = close, containerColor = Color(0xFF0B1C33)) {
        CompositionLocalProvider(LocalContentColor provides Color.White) {
            Column(Modifier.fillMaxWidth().padding(bottom = 24.dp).navigationBarsPadding()) {
                @Composable fun Item(icon: String, text: String, sub: String? = null, act: () -> Unit) {
                    Row(Modifier.fillMaxWidth().clickable(onClick = act).padding(horizontal = 20.dp, vertical = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                        Text(icon, fontSize = 20.sp, modifier = Modifier.width(36.dp))
                        Column { Text(text, fontSize = 16.sp); if (sub != null) Text(sub, color = RMuted, fontSize = 12.sp) }
                    }
                }
                if (st.kind == "voice") Item(if (st.deaf) "🙉" else "🎧", if (st.deaf) "Voltar a ouvir" else "Não ouvir ninguém (surdo)") { close(); NativeMedia.cmd("deaf") }
                Item("🔈", "Saída do som", "Alto-falante, fone ou Bluetooth", onOutput)
                if (st.cam && st.canFlip) Item("🔄", "Virar a câmera") { close(); NativeMedia.cmd("flip") }
                Item("📺", if (tvOn) "Passando na TV" else "Ver na TV", if (tvOn) "A transmissão aparece na TV; o celular fica com os controles" else "Escolha a TV (Chromecast, Miracast ou \"Transmitir tela\" da TV)", onTv)
                Item("🌐", "Versão completa", "Sensibilidade, volume de cada pessoa e mais", onWeb)
            }
        }
    }
}

/** v7.64: antes de transmitir a tela do celular — o tipo (nitidez ou fluidez) e o aviso de que todos veem tudo */
@Composable
private fun ShareScreenDialog(close: () -> Unit, start: (String) -> Unit) {
    var mode by remember { mutableStateOf("text") }
    AlertDialog(onDismissRequest = close, title = { Text("Transmitir a tela do celular") },
        text = {
            Column {
                Text("O Android pergunta em seguida. Todos na sala veem o que aparecer no celular — inclusive avisos e mensagens. A qualidade se ajusta sozinha ao aparelho e à internet.", fontSize = 13.sp, color = RMuted)
                Spacer(Modifier.height(10.dp))
                for ((k, t, d) in listOf(Triple("text", "Texto e apps", "imagem sempre nítida"), Triple("game", "Jogo e vídeo", "movimento mais fluido")))
                    Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).clickable { mode = k }.padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                        RadioButton(selected = mode == k, onClick = { mode = k })
                        Column { Text(t, fontWeight = FontWeight.SemiBold); Text(d, fontSize = 12.sp, color = RMuted) }
                    }
            }
        },
        confirmButton = { Button(onClick = { start(mode) }) { Text("Transmitir") } },
        dismissButton = { TextButton(onClick = close) { Text("Cancelar") } })
}

/** v7.64: transmissão em tela cheia — dois dedos aproximam/afastam, arrastar move, dois toques voltam; dá para deitar a tela */
@Composable
private fun ScreenFull(p: RPerson, close: () -> Unit) {
    val ctx = LocalContext.current
    val act = remember { var c: android.content.Context? = ctx; while (c is android.content.ContextWrapper && c !is android.app.Activity) c = c.baseContext; c as? android.app.Activity }
    val before = remember { act?.requestedOrientation ?: android.content.pm.ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED }
    var land by remember { mutableStateOf(false) }
    DisposableEffect(Unit) { onDispose { act?.requestedOrientation = before } }
    var scale by remember { mutableFloatStateOf(1f) }
    var off by remember { mutableStateOf(androidx.compose.ui.geometry.Offset.Zero) }
    androidx.compose.ui.window.Dialog(onDismissRequest = close, properties = androidx.compose.ui.window.DialogProperties(usePlatformDefaultWidth = false)) {
        Box(Modifier.fillMaxSize().background(Color.Black)
            .pointerInput(Unit) { detectTapGestures(onDoubleTap = { scale = 1f; off = androidx.compose.ui.geometry.Offset.Zero }) }
            .pointerInput(Unit) { detectTransformGestures { _, pan, zoom, _ -> scale = (scale * zoom).coerceIn(1f, 5f); off = if (scale == 1f) androidx.compose.ui.geometry.Offset.Zero else off + pan } }) {
            NativeVideoView(p.id, true, mirror = false, Modifier.fillMaxSize().graphicsLayer(scaleX = scale, scaleY = scale, translationX = off.x, translationY = off.y))
            Row(Modifier.align(Alignment.TopStart).fillMaxWidth().background(Color(0x66000000)).statusBarsPadding().padding(4.dp), verticalAlignment = Alignment.CenterVertically) {
                Text("🖥️ " + p.name, color = Color.White, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f).padding(start = 12.dp))
                TextButton(onClick = { land = true; act?.requestedOrientation = android.content.pm.ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE; TvCast.openSystemCast(ctx) }) { Text("📺 TV", color = Color.White) }   // v7.68
                TextButton(onClick = { land = !land; act?.requestedOrientation = if (land) android.content.pm.ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE else before }) {
                    Text(if (land) "📱 Em pé" else "🔄 Deitar", color = Color.White)
                }
                TextButton(onClick = close) { Text("✕", color = Color.White, fontSize = 18.sp) }
            }
        }
    }
}

@Composable
private fun PersonTile(st: RState, p: RPerson, cols: Int) {
    val video = st.native && (p.cam || p.screen)
    Box(Modifier.fillMaxWidth().aspectRatio(if (cols == 1) 0.75f else 0.85f).clip(RoundedCornerShape(16.dp)).background(RTile)
        .border(if (p.speaking) 3.dp else 0.dp, if (p.speaking) Color(0xFF3DFFA2) else Color.Transparent, RoundedCornerShape(16.dp))) {
        if (video && p.me && p.screen) Column(Modifier.align(Alignment.Center).padding(8.dp), horizontalAlignment = Alignment.CenterHorizontally) {   // v7.64: a própria tela não aparece aqui (espelho infinito)
            Text("🖥️", fontSize = if (cols >= 3) 22.sp else 34.sp)
            Text("Você está transmitindo", color = RMuted, fontSize = 12.sp, textAlign = TextAlign.Center)
        }
        else if (video) NativeVideoView(p.id, p.screen, mirror = p.me && !p.screen, Modifier.fillMaxSize(), level = when { cols == 1 -> 2; cols == 2 -> 1; else -> 0 })
        else Column(Modifier.align(Alignment.Center), horizontalAlignment = Alignment.CenterHorizontally) {
            RoomAvatar(p, if (cols == 1) 120 else 76)
            if (p.ringing) Text("chamando…", color = RMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 8.dp))
            else if (!st.native && (p.cam || p.screen)) Text(if (p.screen) "🖥️ transmitindo a tela" else "📷 câmera ligada", color = RMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 8.dp))
        }
        Row(Modifier.align(Alignment.BottomStart).padding(8.dp).clip(RoundedCornerShape(8.dp)).background(Color(0x99000000)).padding(horizontal = 8.dp, vertical = 3.dp),
            verticalAlignment = Alignment.CenterVertically) {
            Text((if (p.me) "Você" else p.name) + (if (p.screen) " • tela" else ""), fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (p.muted) Text(" 🔇", fontSize = 11.sp)
        }
    }
}

@Composable
private fun RoomAvatar(p: RPerson, size: Int) {
    val ctx = LocalContext.current
    val ok = p.avatar.startsWith("/media/") || p.avatar.startsWith("/api/files/")
    val img by produceState(if (ok) VyImages.cached(p.avatar, size * 3) else null, p.avatar) { if (ok && value == null) value = VyImages.load(ctx, p.avatar, size * 3) }
    Box(Modifier.size(size.dp).clip(CircleShape).background(NText.color(p.uid)), contentAlignment = Alignment.Center) {
        val b = img
        if (b != null) androidx.compose.foundation.Image(b, null, Modifier.fillMaxSize(), contentScale = androidx.compose.ui.layout.ContentScale.Crop)
        else Text(NText.initials(p.name), color = Color(0xFF04201E), fontWeight = FontWeight.Bold, fontSize = (size / 2.6).sp)
    }
}

/** Câmera/tela desenhada pelo SDK do LiveKit do app (voz nativa ligada). */
@Composable
private fun NativeVideoView(identity: String, screen: Boolean, mirror: Boolean, modifier: Modifier, level: Int = 2) {
    var track by remember(identity, screen) { mutableStateOf<io.livekit.android.room.track.VideoTrack?>(null) }
    LaunchedEffect(identity, screen) {
        while (true) { val t = NativeVoice.videoFor(identity, screen); if (t !== track) track = t; delay(if (t == null) 500 else 2000) }
    }
    DisposableEffect(identity, screen) { NativeVoice.holdVideo(identity, screen); onDispose { NativeVoice.releaseVideo(identity, screen) } }
    LaunchedEffect(identity, screen, level, track) { if (track != null) NativeVoice.quality(identity, screen, level) }   // v7.66
    val t = track
    if (t == null) { Box(modifier, contentAlignment = Alignment.Center) { CircularProgressIndicator(Modifier.size(28.dp), color = RAccent, strokeWidth = 2.dp) }; return }
    key(t) {
        AndroidView(
            factory = { c ->
                io.livekit.android.renderer.TextureViewRenderer(c).apply {
                    NativeVoice.initRenderer(this)
                    setMirror(mirror)
                    setScalingType(if (screen) livekit.org.webrtc.RendererCommon.ScalingType.SCALE_ASPECT_FIT else livekit.org.webrtc.RendererCommon.ScalingType.SCALE_ASPECT_FILL)
                    try { t.addRenderer(this) } catch (_: Throwable) { }
                }
            },
            onRelease = { v -> try { t.removeRenderer(v) } catch (_: Throwable) { }; try { v.release() } catch (_: Throwable) { } },
            modifier = modifier
        )
    }
}

/** v7.71: só o vídeo, para a janelinha flutuante */
@Composable
fun PipVideo(identity: String, screen: Boolean) { NativeVideoView(identity, screen, mirror = false, Modifier.fillMaxSize(), level = if (screen) 2 else 1) }

/** Por onde sai o som: alto-falante, fone, Bluetooth (o mesmo AudioRoute da página). */
@Composable
private fun OutputDialog(close: () -> Unit) {
    val ctx = LocalContext.current
    var list by remember { mutableStateOf(AudioRoute.list(ctx)) }
    AlertDialog(onDismissRequest = close, title = { Text("Saída do som") }, confirmButton = { TextButton(onClick = close) { Text("Fechar") } }, text = {
        Column {
            val routes = list.optJSONArray("routes")
            val chosen = list.optString("chosen", "auto")
            Row(Modifier.fillMaxWidth().clickable { AudioRoute.select(ctx, "auto"); list = AudioRoute.list(ctx) }.padding(vertical = 10.dp)) {
                Text((if (chosen == "auto") "● " else "○ ") + "Automático (o Android escolhe)")
            }
            for (i in 0 until (routes?.length() ?: 0)) {
                val r = routes!!.optJSONObject(i) ?: continue
                val id = r.optString("id")
                Row(Modifier.fillMaxWidth().clickable { AudioRoute.select(ctx, id); list = AudioRoute.list(ctx) }.padding(vertical = 10.dp)) {
                    Text((if (chosen == id || (chosen != "auto" && r.optBoolean("active"))) "● " else "○ ") + r.optString("name"), textAlign = TextAlign.Start)
                }
            }
        }
    })
}
