package br.com.vyronbr.app

import android.content.Context
import android.content.Intent
import android.media.MediaCodecList
import android.os.Build
import android.util.DisplayMetrics
import android.view.WindowManager
import com.getcapacitor.JSObject
import io.livekit.android.AudioOptions
import io.livekit.android.LiveKit
import io.livekit.android.LiveKitOverrides
import io.livekit.android.RoomOptions
import io.livekit.android.audio.NoAudioHandler
import io.livekit.android.events.RoomEvent
import io.livekit.android.events.collect
import io.livekit.android.room.Room
import io.livekit.android.room.participant.VideoTrackPublishDefaults
import io.livekit.android.room.track.LocalVideoTrackOptions
import io.livekit.android.room.track.VideoCaptureParameter
import io.livekit.android.room.track.VideoEncoding
import io.livekit.android.room.track.screencapture.ScreenCaptureParams
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import livekit.org.webrtc.RtpParameters
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/**
 * VYRON v6.94 — tela nativa no Android: a tela do celular vai direto para a sala pelo SDK do LiveKit, codificada pelo
 * chip de vídeo do celular (H.264), sem passar quadro por quadro pelo WebView (antes: JPEG → página → codificador do
 * WebView, que esquentava e travava com internet fraca).
 *
 * É o mesmo caminho da tela nativa do app do Windows (v6.44/v6.55): a página pede ao servidor um passe só para a tela
 * (GET /api/voice/channels/{id}/native-screen — com o cookie da sessão, que só o WebView conhece) e entrega aqui só o
 * endereço da sala e esse passe. O passe só deixa publicar a tela (canPublishSources = screen_share), não recebe nada
 * e vale 1 h; o segredo do LiveKit nunca sai do servidor. Quem assiste vê "u12_ana.tela" como a tela da Ana.
 *
 * A voz continua no WebView: aqui não há microfone nem alto-falante (NoAudioHandler — não mexe no áudio da sala).
 */
object LiveScreen {
    const val NOTIF_ID = 4201
    const val ACTION_STOP = "br.com.vyronbr.app.LIVE_SCREEN_STOP"

    @Volatile private var room: Room? = null
    private var scope: CoroutineScope? = null
    private var events: Job? = null
    @Volatile private var stopping = false

    @JvmStatic val running: Boolean get() = room != null

    /** O celular tem codificador de H.264 no chip (não no processador)? Sem ele, VP8. */
    @JvmStatic
    fun hardwareH264(): Boolean = try {
        MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.any { ci ->
            ci.isEncoder && ci.supportedTypes.any { it.equals("video/avc", true) } &&
                (if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) ci.isHardwareAccelerated
                 else !ci.name.lowercase().let { it.startsWith("omx.google.") || it.startsWith("c2.android.") })
        }
    } catch (e: Exception) { false }

    /** Tamanho de envio sem esticar a imagem: lado maior até maxLong, mesma proporção da tela, sempre par. */
    private fun captureSize(ctx: Context, maxLong: Int): Pair<Int, Int> {
        val dm = DisplayMetrics()
        @Suppress("DEPRECATION")
        (ctx.getSystemService(Context.WINDOW_SERVICE) as WindowManager).defaultDisplay.getRealMetrics(dm)
        val long = max(dm.widthPixels, dm.heightPixels).coerceAtLeast(2)
        val short = min(dm.widthPixels, dm.heightPixels).coerceAtLeast(2)
        val l = min(long, maxLong.coerceIn(320, 1920))
        val s = (l.toDouble() * short / long).roundToInt()
        return (l and 1.inv()) to (s and 1.inv()).coerceAtLeast(2)   // o SDK usa (maior, menor) e vira junto com a tela
    }

    /**
     * Entra na sala como "….tela" e começa a mandar a tela. [data] = resposta da pergunta do Android ("Começar a
     * transmitir?"). Os avisos vão para a página pelo evento "liveScreen" { state: live | reconnecting | stopped, reason }.
     */
    @JvmStatic
    fun start(ctx: Context, data: Intent, url: String, token: String, maxLong: Int, fps: Int, kbps: Int, onResult: (String?) -> Unit) {
        if (room != null) { onResult("A tela já está sendo transmitida."); return }
        val app = ctx.applicationContext
        val (w, h) = captureSize(app, maxLong)
        val f = fps.coerceIn(5, 30)
        val codec = if (hardwareH264()) "h264" else "vp8"
        val r = LiveKit.create(
            app,
            RoomOptions(
                adaptiveStream = false,
                dynacast = false,
                screenShareTrackCaptureDefaults = LocalVideoTrackOptions(isScreencast = true, captureParams = VideoCaptureParameter(w, h, f)),
                screenShareTrackPublishDefaults = VideoTrackPublishDefaults(
                    videoEncoding = VideoEncoding(kbps.coerceIn(300, 8000) * 1000, f),
                    simulcast = false,
                    videoCodec = codec,
                    // v7.84: segura a RESOLUÇÃO (diminui os quadros por segundo quando o celular/internet apertam). Antes (equilibrado)
                    // a resolução mudava no meio da transmissão e quem assistia via um tranco a cada troca.
                    degradationPreference = RtpParameters.DegradationPreference.MAINTAIN_RESOLUTION,
                ),
            ),
            LiveKitOverrides(audioOptions = AudioOptions(audioHandler = NoAudioHandler())),
        )
        room = r; stopping = false
        val sc = CoroutineScope(SupervisorJob() + Dispatchers.Main)
        scope = sc
        events = sc.launch {
            r.events.collect { ev ->
                when (ev) {
                    is RoomEvent.Reconnecting -> emit("reconnecting", null)
                    is RoomEvent.Reconnected -> emit("live", null)
                    is RoomEvent.Disconnected -> if (!stopping) { emit("stopped", ev.reason.name); stop() }
                    else -> {}
                }
            }
        }
        sc.launch {
            try {
                r.connect(url, token)
                val ok = r.localParticipant.setScreenShareEnabled(
                    true,
                    ScreenCaptureParams(data, NOTIF_ID, notification(app), onStop = {
                        // o Android parou a captura (o "Parar" da barra do sistema, outra transmissão, tela travada)
                        if (!stopping) { emit("stopped", "projection"); stop() }
                    }),
                )
                if (!ok) throw IllegalStateException("o Android não deixou começar a transmissão")
                emit("live", null)
                onResult(null)
            } catch (e: Throwable) {
                stop()
                onResult(e.message ?: e.javaClass.simpleName)
            }
        }
    }

    /** Para a transmissão e sai da sala (pode chamar quantas vezes quiser). */
    @JvmStatic
    fun stop() {
        val r = room ?: return
        stopping = true
        room = null
        val sc = scope; scope = null; events = null
        try { r.disconnect() } catch (_: Throwable) { }
        try { r.release() } catch (_: Throwable) { }
        try { sc?.cancel() } catch (_: Throwable) { }
    }

    private fun emit(state: String, reason: String?) {
        val d = JSObject(); d.put("state", state); if (reason != null) d.put("reason", reason)
        VyronNativePlugin.emit("liveScreen", d, false)
    }

    private fun notification(ctx: Context) = ScreenCaptureService.liveNotification(ctx)

    /** Transmissão em H.264 do chip? (para a página mostrar no "o que está saindo") */
    @JvmStatic fun codecName(): String = if (hardwareH264()) "h264" else "vp8"
}
