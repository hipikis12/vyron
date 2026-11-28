package br.com.vyronbr.app

import android.app.Activity
import android.app.Presentation
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.graphics.Color as AColor
import android.hardware.display.DisplayManager
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.view.Display
import android.view.Gravity
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.TextView
import androidx.compose.runtime.*
import androidx.compose.ui.platform.LocalContext

/*
 * VYRON v7.68 — ver a sala na TV.
 * • TV que vira "segunda tela" do celular (Miracast/"Transmitir tela" de muitas TVs, adaptador HDMI, alguns Chromecasts):
 *   a TV mostra SÓ a transmissão (ou a câmera de quem está na tela) em tela cheia, e o celular continua com os controles.
 * • Outras TVs: "Ver na TV" abre a escolha de TV do próprio Android (espelhar a tela); a tela cheia da transmissão fica deitada.
 * Nada passa pelo servidor do VYRON: é o próprio celular mandando a imagem para a TV.
 */
object TvCast {
    /** abre a escolha de TV do Android (Transmitir / Espelhar tela). Cada marca tem a sua tela; tenta da mais certa à mais geral. */
    fun openSystemCast(c: Context) {
        val tries = listOf(Intent("android.settings.CAST_SETTINGS"), Intent("android.settings.WIFI_DISPLAY_SETTINGS"), Intent(Settings.ACTION_DISPLAY_SETTINGS), Intent(Settings.ACTION_WIRELESS_SETTINGS))
        for (i in tries) {
            try { c.startActivity(i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)); return } catch (e: Exception) { }
        }
        NativeMedia.toast("Abra a central rápida do Android e toque em \"Transmitir tela\" / \"Smart View\".")
    }

    fun presentationDisplay(c: Context): Display? {
        val dm = c.getSystemService(Context.DISPLAY_SERVICE) as? DisplayManager ?: return null
        return dm.getDisplays(DisplayManager.DISPLAY_CATEGORY_PRESENTATION).firstOrNull { it.isValid }
    }
}

/** a TV ligada como segunda tela agora (ou null); acompanha quando liga/desliga */
@Composable
fun rememberTvDisplay(): Display? {
    val ctx = LocalContext.current
    var d by remember { mutableStateOf(TvCast.presentationDisplay(ctx)) }
    DisposableEffect(Unit) {
        val dm = ctx.getSystemService(Context.DISPLAY_SERVICE) as? DisplayManager
        val l = object : DisplayManager.DisplayListener {
            override fun onDisplayAdded(id: Int) { d = TvCast.presentationDisplay(ctx) }
            override fun onDisplayRemoved(id: Int) { d = TvCast.presentationDisplay(ctx) }
            override fun onDisplayChanged(id: Int) { d = TvCast.presentationDisplay(ctx) }
        }
        dm?.registerDisplayListener(l, Handler(Looper.getMainLooper()))
        onDispose { dm?.unregisterDisplayListener(l) }
    }
    return d
}

private fun Context.activityOrNull(): Activity? { var c: Context? = this; while (c is ContextWrapper) { if (c is Activity) return c; c = c.baseContext }; return null }

/** mostra a transmissão/câmera da pessoa na TV enquanto estiver na tela da sala */
@Composable
fun TvOut(display: Display, p: RPerson) {
    val ctx = LocalContext.current
    DisposableEffect(display.displayId, p.id, p.screen) {
        val act = ctx.activityOrNull()
        val pres = act?.let { TvPresentation(it, display, p.id, p.screen, p.name) }
        try { pres?.show() } catch (e: Exception) { NativeMedia.toast("A TV não aceitou a imagem. Use \"Ver na TV\" para espelhar a tela.") }
        onDispose { try { pres?.dismiss() } catch (e: Exception) { } }
    }
}

/** v7.74: TV pedida pela PÁGINA (a sala de voz voltou a ser da página): mostra a transmissão escolhida na segunda tela */
object TvPage {
    private var pres: Presentation? = null
    @JvmStatic fun show(act: Activity, display: Display, identity: String, screen: Boolean, name: String): Boolean {
        stop()
        return try { val p = TvPresentation(act, display, identity, screen, name); p.show(); pres = p; true } catch (e: Exception) { false }
    }
    @JvmStatic fun stop() { try { pres?.dismiss() } catch (e: Exception) { }; pres = null }
    @JvmStatic val on: Boolean get() = pres != null
}

private class TvPresentation(ctx: Context, display: Display, val identity: String, val screen: Boolean, val name: String) : Presentation(ctx, display) {
    private val main = Handler(Looper.getMainLooper())
    private var renderer: io.livekit.android.renderer.TextureViewRenderer? = null
    private var track: io.livekit.android.room.track.VideoTrack? = null
    private var label: TextView? = null
    private val poll = object : Runnable {
        override fun run() {
            val r = renderer ?: return
            val t = NativeVoice.videoFor(identity, screen)
            if (t !== track) {
                try { track?.removeRenderer(r) } catch (_: Throwable) { }
                track = t
                try { t?.addRenderer(r) } catch (_: Throwable) { }
                label?.visibility = if (t == null) android.view.View.VISIBLE else android.view.View.GONE
            }
            main.postDelayed(this, if (t == null) 500 else 2000)
        }
    }

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        window?.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        val box = FrameLayout(context).apply { setBackgroundColor(AColor.BLACK) }
        val r = io.livekit.android.renderer.TextureViewRenderer(context)
        NativeVoice.initRenderer(r)
        r.setScalingType(if (screen) livekit.org.webrtc.RendererCommon.ScalingType.SCALE_ASPECT_FIT else livekit.org.webrtc.RendererCommon.ScalingType.SCALE_ASPECT_FIT)
        box.addView(r, FrameLayout.LayoutParams(FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT, Gravity.CENTER))
        val l = TextView(context).apply { text = "VYRON • carregando " + (if (screen) "a tela de " else "a câmera de ") + name + "…"; setTextColor(AColor.WHITE); textSize = 22f }
        box.addView(l, FrameLayout.LayoutParams(FrameLayout.LayoutParams.WRAP_CONTENT, FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.CENTER))
        renderer = r; label = l
        setContentView(box)
        NativeVoice.holdVideo(identity, screen)
        // a TV mostra a camada melhor (a tela grande pede a imagem mais nítida)
        NativeVoice.quality(identity, screen, 2)
        main.post(poll)
    }

    override fun onStop() {
        main.removeCallbacks(poll)
        val r = renderer
        try { if (r != null) track?.removeRenderer(r) } catch (_: Throwable) { }
        try { r?.release() } catch (_: Throwable) { }
        renderer = null; track = null
        NativeVoice.releaseVideo(identity, screen)
        super.onStop()
    }
}
