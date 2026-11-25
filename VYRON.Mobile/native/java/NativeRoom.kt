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
                  val native: Boolean, val me: String, val group: Boolean, val people: List<RPerson>)

object NativeMedia {
    val state = MutableStateFlow<RState?>(null)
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
                } })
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
private val RTile = Color(0xFF10264A)
private val RAccent = Color(0xFF22E4D6)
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
fun RoomScreen(st: RState?, pending: String, close: () -> Unit, openWeb: (String) -> Unit) {
    val view = LocalView.current
    DisposableEffect(Unit) { view.keepScreenOn = true; onDispose { view.keepScreenOn = false } }
    var outputs by remember { mutableStateOf(false) }
    // com o vídeo aparecendo aqui, a página para de baixar as câmeras
    val nativeVideo = st?.native == true
    DisposableEffect(nativeVideo) {
        if (nativeVideo) NativeMedia.cmd("pageVideoOff")
        onDispose { if (nativeVideo) NativeMedia.cmd("pageVideoOn") }
    }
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
            if (st != null) TextButton(onClick = { NativeMedia.cmd("web"); openWeb(if (st.kind == "voice") "#/s/${st.serverId}/${st.channelId}" else if (st.conv > 0) "#/dm/${st.conv}" else "#/inicio") }) {
                Text("Versão completa", fontSize = 12.sp)
            }
        }
        Box(Modifier.weight(1f).fillMaxWidth()) {
            if (st == null) CircularProgressIndicator(Modifier.align(Alignment.Center), color = RAccent)
            else {
                val people = st.people.sortedWith(compareBy({ !(it.screen) }, { !it.cam }, { it.me }))
                val cols = if (people.size <= 1) 1 else 2
                LazyVerticalGrid(GridCells.Fixed(cols), Modifier.fillMaxSize().padding(8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(people, key = { it.id + if (it.screen) ":s" else "" }) { p -> PersonTile(st, p, cols) }
                }
                if (!st.native && st.people.any { (it.cam || it.screen) && !it.me })
                    Row(Modifier.align(Alignment.BottomCenter).padding(12.dp).clip(RoundedCornerShape(12.dp)).background(Color(0xE6183459))
                        .clickable { NativeMedia.cmd("web"); openWeb(if (st.kind == "voice") "#/s/${st.serverId}/${st.channelId}" else if (st.conv > 0) "#/dm/${st.conv}" else "#/inicio") }
                        .padding(horizontal = 14.dp, vertical = 10.dp)) {
                        Text("📺 Tem câmera ou tela ligada — tocar para ver", fontSize = 13.sp)
                    }
            }
        }
        if (st != null) Row(Modifier.fillMaxWidth().padding(vertical = 14.dp), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.Top) {
            CtlBtn(if (st.muted) "🔇" else "🎙️", st.muted, label = if (st.muted) "Mudo" else "Microfone") { NativeMedia.cmd("mute") }
            if (st.kind == "voice") CtlBtn(if (st.deaf) "🙉" else "🎧", st.deaf, label = if (st.deaf) "Surdo" else "Som") { NativeMedia.cmd("deaf") }
            if (st.camOk) CtlBtn(if (st.cam) "📷" else "📷", st.cam, label = if (st.cam) "Desligar" else "Câmera") { NativeMedia.cmd("cam") }
            if (st.cam && st.canFlip) CtlBtn("🔄", false, label = "Virar") { NativeMedia.cmd("flip") }
            CtlBtn("🔈", false, label = "Saída") { outputs = true }
            CtlBtn("📞", true, red = true, label = if (st.kind == "voice") "Sair" else "Desligar") { NativeMedia.cmd("leave") }
        }
    }
    if (outputs) OutputDialog { outputs = false }
}

@Composable
private fun PersonTile(st: RState, p: RPerson, cols: Int) {
    val video = st.native && (p.cam || p.screen)
    Box(Modifier.fillMaxWidth().aspectRatio(if (cols == 1) 0.75f else 0.85f).clip(RoundedCornerShape(16.dp)).background(RTile)
        .border(if (p.speaking) 3.dp else 0.dp, if (p.speaking) Color(0xFF3DFFA2) else Color.Transparent, RoundedCornerShape(16.dp))) {
        if (video) NativeVideoView(p.id, p.screen, mirror = p.me && !p.screen, Modifier.fillMaxSize())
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
private fun NativeVideoView(identity: String, screen: Boolean, mirror: Boolean, modifier: Modifier) {
    var track by remember(identity, screen) { mutableStateOf<io.livekit.android.room.track.VideoTrack?>(null) }
    LaunchedEffect(identity, screen) {
        while (true) { val t = NativeVoice.videoFor(identity, screen); if (t !== track) track = t; delay(if (t == null) 500 else 2000) }
    }
    DisposableEffect(identity, screen) { onDispose { NativeVoice.releaseVideo(identity, screen) } }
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
