package br.com.vyronbr.app

import android.graphics.BitmapFactory
import android.media.MediaPlayer
import android.view.SurfaceHolder
import android.view.SurfaceView
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.ui.window.SecureFlagPolicy
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.File

/*
 * VYRON v7.73 — foto/vídeo de VISUALIZAÇÃO ÚNICA.
 * • Na conversa não há prévia (o servidor nem gera a miniatura para ninguém): só o cartão "📷 Foto de visualização única".
 * • Abrir: o servidor entrega UMA vez por pessoa (POST /listen) e marca como aberta; na DM o arquivo some do servidor.
 * • No celular: foto só na memória; vídeo cifrado em pedaços num arquivo de passagem, apagado (zerado) ao fechar.
 *   A tela fica protegida (sem print nem gravação de tela) e não tem botão de salvar, encaminhar ou compartilhar.
 * • Quem enviou não abre de novo (igual ao WhatsApp).
 */

private val Accent: Color get() = NTheme.p.accent
private val InputBg: Color get() = NTheme.p.input
private val Muted = Color(0xFF8FA6C4)
private val TextNormal = Color(0xFFC9D6E8)

sealed class OnceMedia {
    class Photo(val img: ImageBitmap) : OnceMedia()
    class Video(val file: File) : OnceMedia()
}

object VyOnce {
    private const val MAX = 100L * 1024 * 1024

    suspend fun open(ctx: android.content.Context, a: NAtt): OnceMedia = withContext(Dispatchers.IO) {
        val c = ctx.applicationContext; VyCrypt.init(c)
        val req = Request.Builder().url(VyHttp.url(c, "/api/files/${a.id}/listen")).post("{}".toRequestBody("application/json".toMediaType())).build()
        VyHttp.client.newCall(req).execute().use { r ->
            if (!r.isSuccessful) {
                val t = try { r.body?.string()?.take(300) ?: "" } catch (e: Exception) { "" }
                throw ApiError(r.code, VyHttp.message(r.code, t).ifEmpty { "Não deu para abrir." })
            }
            val body = r.body ?: throw ApiError(0, "Não deu para abrir.")
            if (body.contentLength() > MAX) throw ApiError(0, "Grande demais para abrir aqui.")
            if (a.type.startsWith("video/")) {
                val d = File(c.cacheDir, "vyonce"); d.mkdirs()
                d.listFiles()?.forEach { VyCrypt.wipe(it) }   // sobra de uma vez anterior (app fechado no meio)
                val f = File(d, "v-" + a.id + ".v1")
                if (!body.byteStream().use { VyCrypt.sealStream(it, f, MAX) }) throw ApiError(0, "Não deu para preparar o vídeo.")
                OnceMedia.Video(f)
            } else {
                val b = body.bytes()
                val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
                BitmapFactory.decodeByteArray(b, 0, b.size, o)
                var s = 1; while (maxOf(o.outWidth, o.outHeight) / (s * 2) >= 2560) s *= 2
                val bmp = BitmapFactory.decodeByteArray(b, 0, b.size, BitmapFactory.Options().apply { inSampleSize = s }) ?: throw ApiError(0, "Imagem inválida.")
                java.util.Arrays.fill(b, 0)
                OnceMedia.Photo(bmp.asImageBitmap())
            }
        }
    }
    fun clean(ctx: android.content.Context) { try { File(ctx.applicationContext.cacheDir, "vyonce").listFiles()?.forEach { VyCrypt.wipe(it) } } catch (e: Exception) { } }
}

/** o cartão na conversa (no lugar da prévia) */
@Composable
fun OnceCard(vm: NativeVm, me: NMe, m: NMsg, a: NAtt) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val video = a.type.startsWith("video/")
    val mine = m.userId == me.id
    val seen = a.gone || me.id in a.heardBy || a.id in vm.onceSeen
    var loading by remember { mutableStateOf(false) }
    var media by remember { mutableStateOf<OnceMedia?>(null) }
    val label = when {
        mine -> if (a.heardBy.isNotEmpty() || a.gone) "Aberta" else "Enviada • ainda não aberta"
        seen -> "Aberta"
        else -> "Toque para abrir • uma vez só"
    }
    Row(Modifier.padding(top = 4.dp).clip(RoundedCornerShape(12.dp)).background(InputBg)
        .clickable(enabled = !loading) {
            when {
                mine -> vm.toast("A visualização única é para quem recebe: quem enviou não abre de novo.")
                seen -> vm.toast("Você já abriu. Visualização única não abre de novo.")
                else -> { loading = true; scope.launch {
                    try { media = VyOnce.open(ctx, a); vm.onceSeen.add(a.id) }
                    catch (e: Exception) { vm.toast(e.message ?: "Não deu para abrir."); if (e is ApiError && e.status == 410) vm.onceSeen.add(a.id) }
                    finally { loading = false }
                } }
            }
        }.padding(horizontal = 14.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(34.dp).clip(RoundedCornerShape(17.dp)).background(if (seen || mine) Color(0xFF1B3358) else Accent), contentAlignment = Alignment.Center) {
            if (loading) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp, color = Color.White)
            else Text("1", color = if (seen || mine) Muted else Color(0xFF04201E), fontWeight = FontWeight.Bold, fontSize = 15.sp)
        }
        Column(Modifier.padding(start = 10.dp)) {
            Text(if (video) "🎬 Vídeo" else "📷 Foto", color = TextNormal, fontWeight = FontWeight.SemiBold, fontSize = 15.sp)
            Text(label, color = Muted, fontSize = 12.sp)
        }
    }
    media?.let { OnceViewer(it) { media = null; VyOnce.clean(ctx) } }
}

@Composable
private fun OnceViewer(media: OnceMedia, close: () -> Unit) {
    // tela protegida: sem print nem gravação (a mesma proteção das temporárias)
    Dialog(onDismissRequest = close, properties = DialogProperties(usePlatformDefaultWidth = false, securePolicy = SecureFlagPolicy.SecureOn)) {
        Box(Modifier.fillMaxSize().background(Color.Black)) {
            when (media) {
                is OnceMedia.Photo -> Image(media.img, "Foto de visualização única", Modifier.fillMaxSize(), contentScale = ContentScale.Fit)
                is OnceMedia.Video -> OnceVideo(media.file, close)
            }
            Row(Modifier.align(Alignment.TopStart).fillMaxWidth().padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                Text("1 • visualização única", color = Color.White, fontSize = 13.sp, modifier = Modifier.weight(1f))
                TextButton(onClick = close) { Text("Fechar ✕", color = Color.White) }
            }
        }
    }
}

@Composable
private fun OnceVideo(f: File, done: () -> Unit) {
    val player = remember { arrayOfNulls<MediaPlayer>(1) }
    DisposableEffect(f) { onDispose { try { player[0]?.release() } catch (e: Exception) { }; player[0] = null } }
    AndroidView(factory = { c ->
        SurfaceView(c).apply {
            holder.addCallback(object : SurfaceHolder.Callback {
                override fun surfaceCreated(h: SurfaceHolder) {
                    try {
                        val mp = MediaPlayer()
                        mp.setDataSource(VyCrypt.ChunkSource(f)); mp.setDisplay(h)
                        mp.setOnPreparedListener { it.start() }
                        mp.setOnCompletionListener { done() }   // terminou: fecha (não repete)
                        mp.setOnErrorListener { _, _, _ -> NativeMedia.toast("Não deu para tocar o vídeo."); done(); true }
                        mp.prepareAsync(); player[0] = mp
                    } catch (e: Exception) { NativeMedia.toast("Não deu para tocar o vídeo."); done() }
                }
                override fun surfaceChanged(h: SurfaceHolder, fm: Int, w: Int, hh: Int) { }
                override fun surfaceDestroyed(h: SurfaceHolder) { try { player[0]?.release() } catch (e: Exception) { }; player[0] = null }
            })
        }
    }, modifier = Modifier.fillMaxSize())
}
