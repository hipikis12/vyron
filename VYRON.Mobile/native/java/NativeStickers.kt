package br.com.vyronbr.app

import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.content.pm.ActivityInfo
import android.content.pm.PackageManager
import android.graphics.BitmapFactory
import android.graphics.ImageDecoder
import android.graphics.drawable.Animatable
import android.graphics.drawable.AnimatedImageDrawable
import android.graphics.drawable.BitmapDrawable
import android.graphics.drawable.Drawable
import android.media.MediaMetadataRetriever
import android.media.MediaPlayer
import android.net.Uri
import android.os.Build
import android.util.LruCache
import android.webkit.CookieManager
import android.widget.ImageView
import android.widget.MediaController
import android.widget.VideoView
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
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
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONObject
import java.io.File
import java.nio.ByteBuffer

/*
 * VYRON v7.64 — figurinhas (animadas, como as do WhatsApp, com som opcional que toca ao tocar nelas) e vídeo com o menu ⌄
 * nas telas nativas. A imagem da figurinha vem do próprio servidor (com a sessão); o vídeo toca enquanto baixa — do servidor
 * com o cookie, ou do armazenamento (R2) pelo link assinado SEM o cookie (a sessão nunca vai para fora).
 */
data class NSticker(val key: String, val animated: Boolean, val sound: Boolean, val soundMs: Int)

private val SAccent: Color get() = NTheme.p.accent   // v7.67: tema
private val SPanel: Color get() = NTheme.p.panel   // v7.67: tema
private val SInput: Color get() = NTheme.p.input   // v7.67: tema
private val SMuted = Color(0xFF8FA6C4)
private val SText = Color(0xFFC9D6E8)
private val KEY_RX = Regex("^[a-f0-9]{32}$")

object VyStickers {
    @JvmField val MAX_BYTES = 1024L * 1024
    val mine = mutableStateListOf<NSticker>()
    var loaded by mutableStateOf(false)
    var playing by mutableStateOf<String?>(null)
    private var player: MediaPlayer? = null
    private val bytes = object : LruCache<String, ByteArray>(8 * 1024 * 1024) { override fun sizeOf(key: String, value: ByteArray) = value.size }

    fun parse(o: JSONObject?): NSticker? {
        val k = o?.optString("key") ?: return null
        if (!KEY_RX.matches(k)) return null
        return NSticker(k, o.optBoolean("animated"), o.optBoolean("sound"), o.optInt("soundMs"))
    }
    fun has(key: String) = mine.any { it.key == key }

    suspend fun load(c: Context, force: Boolean = false) {
        if (loaded && !force) return
        val a = VyHttp.arr(c, "/api/stickers")
        val l = (0 until a.length()).mapNotNull { parse(a.optJSONObject(it)) }
        withContext(Dispatchers.Main) { mine.clear(); mine.addAll(l); loaded = true }
    }

    suspend fun save(c: Context, key: String) {
        val s = parse(VyHttp.post(c, "/api/stickers/$key/save") as? JSONObject) ?: return
        withContext(Dispatchers.Main) { if (!has(s.key)) mine.add(0, s) }
    }

    suspend fun remove(c: Context, key: String) {
        VyHttp.call(c, "DELETE", "/api/stickers/$key")
        withContext(Dispatchers.Main) { mine.removeAll { it.key == key } }
    }

    suspend fun create(c: Context, image: ByteArray, name: String, sound: File?, soundMime: String?, soundMs: Int): NSticker {
        val o = withContext(Dispatchers.IO) { createBlocking(c, image, name, sound, soundMime, soundMs) }
        val s = parse(o) ?: throw ApiError(0, "Não deu para criar a figurinha.")
        withContext(Dispatchers.Main) { if (!has(s.key)) mine.add(0, s) }
        return s
    }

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

    suspend fun imageBytes(c: Context, key: String): ByteArray? {
        bytes.get(key)?.let { return it }
        return withContext(Dispatchers.IO) {
            try {
                // v7.71: figurinha é pública e se repete muito: fica guardada no celular SEM cifra (abre na hora da próxima vez)
                val safe = key.filter { it.isLetterOrDigit() }.take(64)
                val f = File(File(c.applicationContext.cacheDir, "vystk"), "$safe.img")
                if (f.exists() && f.length() in 1..(MAX_BYTES * 2L)) return@withContext f.readBytes().also { bytes.put(key, it) }
                VyHttp.open(c, "/api/stickers/$safe/img").use { r -> if (r.isSuccessful) r.body?.bytes() else null }?.takeIf { it.isNotEmpty() && it.size <= MAX_BYTES * 2 }?.also { b ->
                    bytes.put(key, b)
                    try { f.parentFile?.mkdirs(); val t = File(f.path + ".tmp"); t.writeBytes(b); if (!t.renameTo(f)) t.delete() } catch (e: Exception) { }
                    VyStickerDisk.trim(f.parentFile)
                }
            } catch (e: Exception) { null }
        }
    }

    /** Desenho da figurinha: animado (Android 9+) ou a primeira imagem. Um por lugar na tela (a animação é de cada um). */
    suspend fun drawable(c: Context, data: ByteArray, maxPx: Int): Drawable? = withContext(Dispatchers.Default) {
        try {
            if (Build.VERSION.SDK_INT >= 28) {
                ImageDecoder.decodeDrawable(ImageDecoder.createSource(ByteBuffer.wrap(data))) { d, info, _ ->
                    val big = maxOf(info.size.width, info.size.height)
                    if (big > maxPx) { val s = maxPx.toFloat() / big; d.setTargetSize(maxOf(1, (info.size.width * s).toInt()), maxOf(1, (info.size.height * s).toInt())) }
                }.also { if (it is AnimatedImageDrawable) it.repeatCount = AnimatedImageDrawable.REPEAT_INFINITE }
            } else {
                val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
                BitmapFactory.decodeByteArray(data, 0, data.size, o)
                var s = 1; while (maxOf(o.outWidth, o.outHeight) / (s * 2) >= maxPx) s *= 2
                BitmapFactory.decodeByteArray(data, 0, data.size, BitmapFactory.Options().apply { inSampleSize = s })?.let { BitmapDrawable(c.resources, it) }
            }
        } catch (e: Exception) { null }
    }

    /** toca (ou para) o som da figurinha */
    suspend fun play(c: Context, key: String) {
        val was = playing
        stop()
        if (was == key) return
        playing = key
        try {
            val b = VyDownloads.stickerSound(c, key)   // v7.71: sem cifra
            if (playing != key) return
            val mp = MediaPlayer()
            mp.setDataSource(b); mp.prepare()
            mp.setOnCompletionListener { if (player === it) { it.release(); player = null; playing = null } }
            player = mp; mp.start()
            android.os.Handler(android.os.Looper.getMainLooper()).postDelayed({ if (player === mp) stop() }, 15500)   // v7.66: no máximo 15 s
        } catch (e: Exception) { if (playing == key) playing = null; throw e }
    }
    fun stop() { try { player?.release() } catch (e: Exception) { }; player = null; playing = null }
}

/** a imagem da figurinha (anima sozinha) */
@Composable
fun StickerImage(key: String, size: Dp, modifier: Modifier = Modifier) {
    val ctx = LocalContext.current
    val px = with(androidx.compose.ui.platform.LocalDensity.current) { size.roundToPx() }
    val d by produceState<Drawable?>(null, key) {
        val b = VyStickers.imageBytes(ctx, key)
        value = if (b != null) VyStickers.drawable(ctx, b, px.coerceAtMost(512)) else null
    }
    Box(modifier.size(size), contentAlignment = Alignment.Center) {
        val dr = d
        if (dr == null) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp, color = SMuted)
        else AndroidView(factory = { ImageView(it).apply { scaleType = ImageView.ScaleType.FIT_CENTER } }, modifier = Modifier.fillMaxSize(),
            update = { iv -> if (iv.drawable !== dr) { iv.setImageDrawable(dr); (dr as? Animatable)?.start() } },
            onRelease = { iv -> ((iv.drawable) as? Animatable)?.stop(); iv.setImageDrawable(null) })
    }
}

/** figurinha dentro da mensagem: tocar toca o som; ＋ salva nas minhas figurinhas */
@Composable
fun StickerMsg(s: NSticker, toast: (String) -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    LaunchedEffect(Unit) { try { VyStickers.load(ctx) } catch (e: Exception) { } }
    val playing = VyStickers.playing == s.key
    Box(Modifier.padding(top = 4.dp)) {
        val pulse = if (playing) 1.05f else 1f
        StickerImage(s.key, 150.dp, Modifier.clip(RoundedCornerShape(10.dp))
            .then(if (s.sound) Modifier.clickable { scope.launch { try { VyStickers.play(ctx, s.key) } catch (e: Exception) { toast(e.message ?: "Não deu para tocar o som.") } } } else Modifier)
            .graphicsLayer(scaleX = pulse, scaleY = pulse))
        if (s.sound) Text(if (playing) "🔊" else "🔈", fontSize = 13.sp, modifier = Modifier.align(Alignment.BottomStart).padding(4.dp)
            .clip(RoundedCornerShape(10.dp)).background(if (playing) SAccent else Color(0x8C000000)).padding(horizontal = 5.dp, vertical = 2.dp))
        if (VyStickers.loaded && !VyStickers.has(s.key)) Box(Modifier.align(Alignment.TopEnd).padding(2.dp).size(28.dp).clip(CircleShape).background(Color(0x99000000))
            .clickable { scope.launch { try { VyStickers.save(ctx, s.key); toast("Figurinha salva nas suas figurinhas.") } catch (e: Exception) { toast(e.message ?: "Não deu para salvar.") } } },
            contentAlignment = Alignment.Center) { Text("＋", color = Color.White, fontSize = 16.sp, fontWeight = FontWeight.Bold) }
    }
}


/** "Minhas figurinhas" (botão 🏷️ do campo de mensagem): tocar manda; segurar tira da coleção; ＋ cria uma nova. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun StickerPicker(close: () -> Unit, send: (String) -> Unit, toast: (String) -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var err by remember { mutableStateOf("") }
    var making by remember { mutableStateOf(false) }
    var removing by remember { mutableStateOf<String?>(null) }
    LaunchedEffect(Unit) { try { VyStickers.load(ctx, force = true) } catch (e: Exception) { err = e.message ?: "Não deu para carregar." } }
    if (making) { NewStickerDialog({ making = false }, { k -> making = false; close(); send(k) }, toast); return }
    Dialog(onDismissRequest = close) {
        Surface(shape = RoundedCornerShape(18.dp), color = SPanel) {
            Column(Modifier.padding(12.dp).heightIn(max = 460.dp)) {
                Text("Figurinhas", fontWeight = FontWeight.Bold, modifier = Modifier.padding(6.dp))
                if (err.isNotEmpty()) Text(err, color = Color(0xFFFF5A5F), fontSize = 13.sp, modifier = Modifier.padding(6.dp))
                LazyVerticalGrid(GridCells.Adaptive(84.dp)) {
                    item {
                        Box(Modifier.padding(4.dp).aspectRatio(1f).clip(RoundedCornerShape(12.dp)).background(SInput).clickable { making = true }, contentAlignment = Alignment.Center) {
                            Column(horizontalAlignment = Alignment.CenterHorizontally) { Text("＋", fontSize = 26.sp, color = SAccent); Text("Nova", fontSize = 11.sp, color = SMuted) }
                        }
                    }
                    items(VyStickers.mine, key = { it.key }) { s ->
                        Box(Modifier.padding(4.dp).aspectRatio(1f).clip(RoundedCornerShape(12.dp)).combinedClickable(onClick = { close(); send(s.key) }, onLongClick = { removing = s.key })) {
                            StickerImage(s.key, 76.dp, Modifier.align(Alignment.Center))
                            if (s.sound) Text("🔊", fontSize = 11.sp, modifier = Modifier.align(Alignment.BottomStart).padding(2.dp))
                        }
                    }
                }
                if (VyStickers.loaded && VyStickers.mine.isEmpty()) Text("Nenhuma ainda. Crie uma no ＋, salve as que receber (＋ na figurinha) ou, no WhatsApp, toque na figurinha › Compartilhar › VYRON.",
                    color = SMuted, fontSize = 12.sp, modifier = Modifier.padding(6.dp))
            }
        }
    }
    removing?.let { k ->
        AlertDialog(onDismissRequest = { removing = null }, title = { Text("Tirar figurinha?") }, text = { Text("Ela sai das suas figurinhas. As mensagens já enviadas continuam com ela.") },
            confirmButton = { TextButton(onClick = { removing = null; scope.launch { try { VyStickers.remove(ctx, k) } catch (e: Exception) { toast(e.message ?: "Não deu para tirar.") } } }) { Text("Tirar") } },
            dismissButton = { TextButton(onClick = { removing = null }) { Text("Cancelar") } })
    }
}

/** Nova figurinha: imagem (WEBP do WhatsApp, PNG, GIF, JPG — até 1 MB) e, se quiser, um som (gravado ou de um arquivo, até 15 s). */
@Composable
fun NewStickerDialog(close: () -> Unit, sendAfter: ((String) -> Unit)?, toast: (String) -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var image by remember { mutableStateOf<ByteArray?>(null) }
    var imageName by remember { mutableStateOf("figurinha.webp") }
    var preview by remember { mutableStateOf<Drawable?>(null) }
    var sound by remember { mutableStateOf<File?>(null) }
    var soundMime by remember { mutableStateOf("audio/mp4") }
    var soundMs by remember { mutableIntStateOf(0) }
    var err by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    val recorder = remember { VoiceRecorder(ctx.applicationContext) }
    var recording by remember { mutableStateOf(false) }
    var recMs by remember { mutableLongStateOf(0L) }
    DisposableEffect(Unit) { onDispose { recorder.stop(discard = true) } }
    val stopRec = {
        val r = recorder.stop(); recording = false
        if (r == null) err = "Gravação curta demais (pelo menos 1 segundo)."
        else { sound?.delete(); sound = r.first; soundMime = "audio/mp4"; soundMs = minOf(15000, r.second); err = "" }
    }
    LaunchedEffect(recording) {
        while (recording) { kotlinx.coroutines.delay(100); recorder.sample(); recMs = recorder.elapsedMs; if (recMs >= 15000) { stopRec(); break } }
    }
    val pickImage = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { u: Uri? ->
        if (u == null) return@rememberLauncherForActivityResult
        scope.launch {
            try {
                val b = withContext(Dispatchers.IO) { ctx.contentResolver.openInputStream(u)?.use { s -> s.readBytes() } } ?: throw ApiError(0, "Não deu para abrir a imagem.")
                if (b.size > VyStickers.MAX_BYTES) { err = "A figurinha pode ter no máximo 1 MB."; return@launch }
                image = b; imageName = "figurinha." + (ctx.contentResolver.getType(u)?.substringAfter('/')?.take(5) ?: "webp"); err = ""
                preview = VyStickers.drawable(ctx, b, 360)
            } catch (e: Exception) { err = e.message ?: "Não deu para abrir a imagem." }
        }
    }
    val pickSound = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { u: Uri? ->
        if (u == null) return@rememberLauncherForActivityResult
        scope.launch {
            try {
                val f = File(ctx.cacheDir, "vystk-snd-" + System.currentTimeMillis())
                withContext(Dispatchers.IO) { ctx.contentResolver.openInputStream(u)?.use { s -> f.outputStream().use { o -> s.copyTo(o) } } }
                if (f.length() <= 0 || f.length() > VyStickers.MAX_BYTES) { f.delete(); err = "O som pode ter no máximo 1 MB."; return@launch }
                val ms = withContext(Dispatchers.IO) {
                    try { MediaMetadataRetriever().run { setDataSource(f.absolutePath); val d = extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toIntOrNull() ?: 0; release(); d } } catch (e: Exception) { 0 }
                }
                if (ms != 0 && (ms < 300 || ms > 15000)) { f.delete(); err = "O som precisa ter de 0,3 a 15 segundos."; return@launch }
                sound?.delete(); sound = f; soundMime = ctx.contentResolver.getType(u) ?: "audio/mp4"; soundMs = if (ms > 0) ms else 3000; err = ""
            } catch (e: Exception) { err = e.message ?: "Não deu para abrir o som." }
        }
    }
    val mic = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        if (ok) { if (recorder.start()) recording = true else err = "Não deu para usar o microfone agora." } else err = "Sem acesso ao microfone."
    }
    fun upload(andSend: Boolean) {
        val img = image ?: run { err = "Escolha a imagem da figurinha."; return }
        if (recording) { err = "Pare a gravação antes de salvar."; return }
        busy = true
        scope.launch {
            try {
                val s = VyStickers.create(ctx, img, imageName, sound, soundMime, soundMs)
                if (andSend && sendAfter != null) sendAfter(s.key) else { toast("Figurinha salva. Ela fica no botão 🏷️."); close() }
            } catch (e: Exception) { err = e.message ?: "Não deu para salvar." } finally { busy = false }
        }
    }
    Dialog(onDismissRequest = { if (!busy) close() }) {
        Surface(shape = RoundedCornerShape(18.dp), color = SPanel) {
            Column(Modifier.padding(16.dp)) {
                Text("Nova figurinha", fontWeight = FontWeight.Bold, fontSize = 17.sp)
                Spacer(Modifier.height(10.dp))
                Box(Modifier.size(170.dp).clip(RoundedCornerShape(14.dp)).background(SInput).clickable { pickImage.launch("image/*") }.align(Alignment.CenterHorizontally), contentAlignment = Alignment.Center) {
                    val p = preview
                    if (p == null) Text("Tocar para escolher a imagem\n(WEBP do WhatsApp, PNG, GIF ou JPG — até 1 MB)", color = SMuted, fontSize = 12.sp, modifier = Modifier.padding(10.dp))
                    else AndroidView(factory = { ImageView(it).apply { scaleType = ImageView.ScaleType.FIT_CENTER } }, modifier = Modifier.fillMaxSize().padding(6.dp),
                        update = { iv -> if (iv.drawable !== p) { iv.setImageDrawable(p); (p as? Animatable)?.start() } })
                }
                Spacer(Modifier.height(12.dp))
                Text("Som ao tocar (opcional, até 15 s)", color = SMuted, fontSize = 13.sp)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    OutlinedButton(onClick = {
                        if (recording) stopRec()
                        else if (androidx.core.content.ContextCompat.checkSelfPermission(ctx, android.Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) { if (recorder.start()) recording = true else err = "Não deu para usar o microfone agora." }
                        else mic.launch(android.Manifest.permission.RECORD_AUDIO)
                    }) { Text(if (recording) "⏹ Parar (${recMs / 1000} s)" else "🎙 Gravar") }
                    Spacer(Modifier.width(8.dp))
                    OutlinedButton(onClick = { pickSound.launch("audio/*") }, enabled = !recording) { Text("🎵 Arquivo") }
                }
                val snd = sound
                if (snd != null && !recording) Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("🔊 %.1f s".format(soundMs / 1000f).replace('.', ','), color = SText, modifier = Modifier.weight(1f))
                    TextButton(onClick = { try { MediaPlayer().apply { setDataSource(snd.absolutePath); prepare(); setOnCompletionListener { it.release() }; start() } } catch (e: Exception) { } }) { Text("Ouvir") }
                    TextButton(onClick = { snd.delete(); sound = null; soundMs = 0 }) { Text("Tirar") }
                }
                if (err.isNotEmpty()) Text(err, color = Color(0xFFFF5A5F), fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
                Row(Modifier.fillMaxWidth().padding(top = 10.dp), horizontalArrangement = Arrangement.End, verticalAlignment = Alignment.CenterVertically) {
                    if (busy) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
                    TextButton(onClick = close, enabled = !busy) { Text("Cancelar") }
                    TextButton(onClick = { upload(false) }, enabled = !busy && image != null) { Text("Salvar") }
                    if (sendAfter != null) Button(onClick = { upload(true) }, enabled = !busy && image != null) { Text("Salvar e enviar") }
                }
            }
        }
    }
}

// ── vídeo: toca enquanto baixa, com o menu ⌄ (assistir, baixar, velocidade, repetir, sem som, girar) ──
object VyVideo {
    /** Endereço para tocar: do servidor (com o cookie, só para o próprio servidor) ou o link assinado do R2 (sem cookie). */
    suspend fun source(c: Context, attId: Long): Pair<Uri, Map<String, String>> = withContext(Dispatchers.IO) {
        val path = "/api/files/$attId"
        val req = Request.Builder().url(VyHttp.url(c, "$path?link=1")).header("Range", "bytes=0-0")
            .cacheControl(okhttp3.CacheControl.Builder().noStore().build()).build()
        val resp = try { VyHttp.client.newCall(req).execute() } catch (e: java.io.IOException) { throw ApiError(0, "Sem conexão com o servidor.") }
        resp.use { r ->
            if (!r.isSuccessful) throw ApiError(r.code, VyHttp.message(r.code, r.body?.string() ?: ""))
            if ((r.header("Content-Type") ?: "").contains("json")) {
                val u = try { JSONObject(r.body?.string() ?: "").optString("url") } catch (e: Exception) { "" }
                if (u.startsWith("https://")) return@withContext Uri.parse(u) to emptyMap()
                throw ApiError(0, "Vídeo indisponível.")
            }
        }
        val o = VyHttp.origin(c) ?: throw ApiError(0, "Servidor não configurado.")
        val cookie = try { CookieManager.getInstance().getCookie(o) } catch (e: Exception) { null } ?: ""
        Uri.parse(o + path) to mapOf("Cookie" to cookie, "User-Agent" to VyHttp.AGENT)
    }
}

private fun Context.activity(): Activity? { var c: Context? = this; while (c is ContextWrapper) { if (c is Activity) return c; c = c.baseContext }; return null }

@Composable
fun VideoCard(a: NAtt, onDownload: () -> Unit) {
    var open by remember { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    Box(Modifier.padding(top = 4.dp).widthIn(max = 320.dp).fillMaxWidth().aspectRatio(16f / 9f).clip(RoundedCornerShape(10.dp)).background(Color.Black).clickable { open = true }) {
        Box(Modifier.align(Alignment.Center).size(54.dp).clip(CircleShape).background(Color(0x99000000)), contentAlignment = Alignment.Center) { Text("▶", color = Color.White, fontSize = 24.sp) }
        Text(a.name + " · " + NText.size(a.size), color = Color.White, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.align(Alignment.BottomStart).padding(8.dp))
        Box(Modifier.align(Alignment.TopEnd)) {
            Box(Modifier.padding(6.dp).size(34.dp).clip(CircleShape).background(Color(0x99000000)).clickable { menu = true }, contentAlignment = Alignment.Center) { Text("⌄", color = Color.White, fontSize = 20.sp, fontWeight = FontWeight.Bold) }
            DropdownMenu(menu, { menu = false }) {
                DropdownMenuItem(text = { Text("▶  Assistir") }, onClick = { menu = false; open = true })
                if (!a.temp) DropdownMenuItem(text = { Text("⬇️  Baixar") }, onClick = { menu = false; onDownload() })   // v7.70
            }
        }
    }
    if (open) VideoPlayer(a, { open = false }, onDownload)
}

@Composable
fun VideoPlayer(a: NAtt, close: () -> Unit, onDownload: () -> Unit) {
    val ctx = LocalContext.current
    var src by remember { mutableStateOf<Pair<Uri, Map<String, String>>?>(null) }
    var err by remember { mutableStateOf("") }
    var mp by remember { mutableStateOf<MediaPlayer?>(null) }
    var speed by remember { mutableFloatStateOf(1f) }
    var loop by remember { mutableStateOf(false) }
    var muted by remember { mutableStateOf(false) }
    var land by remember { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    var ready by remember { mutableStateOf(false) }
    LaunchedEffect(a.id) { try { src = VyVideo.source(ctx, a.id) } catch (e: Exception) { err = e.message ?: "Vídeo indisponível." } }
    val act = remember { ctx.activity() }
    val before = remember { act?.requestedOrientation ?: ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED }
    DisposableEffect(Unit) { onDispose { act?.requestedOrientation = before } }
    fun tune(p: MediaPlayer?) {
        p ?: return
        try { p.isLooping = loop; p.setVolume(if (muted) 0f else 1f, if (muted) 0f else 1f) } catch (e: Exception) { }
        try { if (Build.VERSION.SDK_INT >= 23 && p.isPlaying) p.playbackParams = p.playbackParams.setSpeed(speed) } catch (e: Exception) { }
    }
    Dialog(onDismissRequest = close, properties = DialogProperties(usePlatformDefaultWidth = false, securePolicy = if (a.temp) androidx.compose.ui.window.SecureFlagPolicy.SecureOn else androidx.compose.ui.window.SecureFlagPolicy.Inherit)) {   // v7.70
        Box(Modifier.fillMaxSize().background(Color.Black)) {
            val s = src
            if (s != null) AndroidView(factory = { c ->
                VideoView(c).apply {
                    val mc = MediaController(c); mc.setAnchorView(this); setMediaController(mc)
                    setOnPreparedListener { p -> mp = p; ready = true; tune(p); start(); tune(p) }
                    setOnErrorListener { _, _, _ -> err = "Não deu para tocar este vídeo aqui — baixe pelo ⌄."; true }
                    setVideoURI(s.first, s.second)
                }
            }, modifier = Modifier.align(Alignment.Center).fillMaxWidth(), onRelease = { v -> v.stopPlayback(); mp = null })
            if (s == null && err.isEmpty() || (s != null && !ready && err.isEmpty())) CircularProgressIndicator(Modifier.align(Alignment.Center), color = SAccent)
            if (err.isNotEmpty()) Text(err, color = Color.White, modifier = Modifier.align(Alignment.Center).padding(24.dp))
            Row(Modifier.align(Alignment.TopStart).fillMaxWidth().background(Color(0x66000000)).statusBarsPadding().padding(4.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(a.name, color = Color.White, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f).padding(start = 12.dp))
                Box {
                    TextButton(onClick = { menu = true }) { Text("⌄", color = Color.White, fontSize = 22.sp, fontWeight = FontWeight.Bold) }
                    DropdownMenu(menu, { menu = false }) {
                        if (!a.temp) DropdownMenuItem(text = { Text("⬇️  Baixar") }, onClick = { menu = false; onDownload() })
                        for (x in listOf(0.5f, 1f, 1.25f, 1.5f, 2f)) DropdownMenuItem(text = { Text((if (speed == x) "✓ " else "    ") + "Velocidade " + (if (x == x.toInt().toFloat()) x.toInt().toString() else x.toString().replace('.', ',')) + "×") },
                            onClick = { menu = false; speed = x; tune(mp) })
                        DropdownMenuItem(text = { Text((if (loop) "✓ " else "🔁 ") + "Repetir") }, onClick = { menu = false; loop = !loop; tune(mp) })
                        DropdownMenuItem(text = { Text(if (muted) "🔊  Ligar o som" else "🔇  Sem som") }, onClick = { menu = false; muted = !muted; tune(mp) })
                        DropdownMenuItem(text = { Text(if (land) "📱  Em pé" else "🔄  Deitar a tela") }, onClick = {
                            menu = false; land = !land
                            act?.requestedOrientation = if (land) ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE else before
                        })
                    }
                }
                TextButton(onClick = close) { Text("✕", color = Color.White, fontSize = 18.sp) }
            }
        }
    }
}

/** v7.71: a pasta das figurinhas guardadas não passa de ~40 MB (sai a mais antiga) */
object VyStickerDisk {
    @Volatile private var last = 0L
    fun trim(d: File?) {
        if (d == null || System.currentTimeMillis() - last < 60_000) return
        last = System.currentTimeMillis()
        try {
            val fs = d.listFiles()?.sortedBy { it.lastModified() } ?: return
            var total = fs.sumOf { it.length() }
            for (f in fs) { if (total <= 40L * 1024 * 1024) break; total -= f.length(); f.delete() }
        } catch (e: Exception) { }
    }
}
