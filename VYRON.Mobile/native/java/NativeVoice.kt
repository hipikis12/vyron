package br.com.vyronbr.app

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.os.Build
import com.getcapacitor.JSObject
import io.livekit.android.AudioOptions
import io.livekit.android.ConnectOptions
import io.livekit.android.LiveKit
import io.livekit.android.LiveKitOverrides
import io.livekit.android.RoomOptions
import io.livekit.android.audio.NoAudioHandler
import io.livekit.android.events.RoomEvent
import io.livekit.android.events.collect
import io.livekit.android.room.Room
import io.livekit.android.room.participant.AudioTrackPublishDefaults
import io.livekit.android.room.participant.Participant
import io.livekit.android.room.participant.RemoteParticipant
import io.livekit.android.room.participant.VideoTrackPublishDefaults
import io.livekit.android.room.track.CameraPosition
import io.livekit.android.room.track.LocalAudioTrackOptions
import io.livekit.android.room.track.LocalVideoTrack
import io.livekit.android.room.track.LocalVideoTrackOptions
import io.livekit.android.room.track.RemoteAudioTrack
import io.livekit.android.room.track.RemoteTrackPublication
import io.livekit.android.room.track.Track
import io.livekit.android.room.track.VideoCaptureParameter
import io.livekit.android.room.track.VideoEncoding
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import livekit.org.webrtc.PeerConnection
import org.json.JSONArray

/**
 * VYRON v6.96 — voz nativa no Android (teste, ligada em Configurações › Notificações e som).
 *
 * O app entra na sala de voz com o SEU nome ("u12_ana") pelo SDK do LiveKit: microfone, som de quem fala e câmera ficam
 * aqui (WebRTC nativo, cancelamento de eco do Android, sem passar pelo WebView). A página continua sendo a tela da sala:
 * ela entra escondida como "u12_ana.app" (só assiste vídeo — ninguém a vê) e manda aqui os comandos (mudo, surdo,
 * volume de cada pessoa, câmera). Para quem está na sala, nada muda: é você, como sempre.
 *
 * Segurança: a página pega no servidor (com o cookie da sessão) o passe de sempre da sala e entrega aqui só o endereço,
 * esse passe e os servidores TURN; o segredo do LiveKit nunca sai do servidor.
 */
object NativeVoice {
    @Volatile private var room: Room? = null
    private var scope: CoroutineScope? = null
    @Volatile private var stopping = false
    private var deaf = false
    private val volumes = HashMap<String, Double>()   // identidade → 0.0..1.0
    private var focus: AudioFocusRequest? = null
    private var savedMode: Int? = null

    @JvmStatic val running: Boolean get() = room != null

    private fun isScreen(id: String) = id.endsWith(".tela")

    /** v7.54: perfil da câmera pelo aparelho — núcleos do processador e memória (a câmera abre no tamanho mais perto que tiver). */
    data class CamProfile(val w: Int, val h: Int, val bps: Int)
    @JvmStatic
    fun camProfile(ctx: Context): CamProfile {
        val cores = Runtime.getRuntime().availableProcessors()
        val mem = try {
            val am = ctx.getSystemService(Context.ACTIVITY_SERVICE) as android.app.ActivityManager
            val mi = android.app.ActivityManager.MemoryInfo(); am.getMemoryInfo(mi); mi.totalMem / (1024L * 1024L)   // MB (um celular de "6 GB" mostra ~5,6 GB)
        } catch (e: Throwable) { 3_000L }
        val lowRam = try { (ctx.getSystemService(Context.ACTIVITY_SERVICE) as android.app.ActivityManager).isLowRamDevice } catch (e: Throwable) { false }
        return when {
            !lowRam && cores >= 8 && mem >= 5_200 -> CamProfile(1920, 1080, 4_000_000)
            !lowRam && cores >= 6 && mem >= 2_700 -> CamProfile(1280, 720, 2_500_000)
            else -> CamProfile(960, 540, 1_300_000)
        }
    }

    /**
     * { url, token, ice: [{ urls, username, credential }], mic } → entra e liga (ou não) o microfone.
     * Eventos para a página: "nativeVoice" { state: connected | reconnecting | disconnected, reason }.
     */
    /** v7.68: entrou só para assistir (voz pela página): não toca o microfone das pessoas nem mexe no som do Android */
    @Volatile var watchOnly = false
        private set

    @JvmStatic
    fun start(ctx: Context, url: String, token: String, ice: JSONArray?, mic: Boolean, watch: Boolean, onResult: (String?) -> Unit) {
        if (room != null) stop(ctx)
        val app = ctx.applicationContext
        val r = LiveKit.create(
            app,
            RoomOptions(
                adaptiveStream = false,
                dynacast = true,
                // v7.67: ruído, eco, volume automático e filtro de graves escolhidos em Configurações › Voz e áudio
                audioTrackCaptureDefaults = LocalAudioTrackOptions(noiseSuppression = VoicePrefs.noise(app), echoCancellation = VoicePrefs.echo(app),
                    autoGainControl = VoicePrefs.agc(app), highPassFilter = VoicePrefs.highPass(app)),
                audioTrackPublishDefaults = AudioTrackPublishDefaults(audioBitrate = 40_000, dtx = true, red = true),
                // v7.54: câmera no máximo que ESTE celular aguenta (1080p nos fortes, 720p nos médios, 540p nos simples)
                videoTrackCaptureDefaults = LocalVideoTrackOptions(position = CameraPosition.FRONT, captureParams = camProfile(app).let { VideoCaptureParameter(it.w, it.h, 30) }),
                videoTrackPublishDefaults = VideoTrackPublishDefaults(videoEncoding = VideoEncoding(camProfile(app).bps, 30), simulcast = true),
            ),
            // o som "de conversa" (modo, foco, saída) fica com o VYRON (AudioRoute), igual à voz do WebView
            LiveKitOverrides(audioOptions = AudioOptions(audioHandler = NoAudioHandler())),
        )
        room = r; stopping = false; deaf = false; watchOnly = watch
        val sc = CoroutineScope(SupervisorJob() + Dispatchers.Main)
        scope = sc
        sc.launch {
            r.events.collect { ev ->
                when (ev) {
                    is RoomEvent.TrackPublished -> {
                        val p = ev.participant
                        if (p is RemoteParticipant) want(ev.publication as? RemoteTrackPublication, p)
                    }
                    is RoomEvent.TrackSubscribed -> {
                        val t = ev.track
                        if (t is RemoteAudioTrack) t.setVolume(if (deaf) 0.0 else volOf(ev.participant))
                    }
                    is RoomEvent.Reconnecting -> emit("reconnecting", null)
                    is RoomEvent.Reconnected -> emit("connected", null)
                    is RoomEvent.Disconnected -> if (!stopping) { emit("disconnected", ev.reason.name); stop(app) }
                    else -> {}
                }
            }
        }
        sc.launch {
            try {
                if (!watch) audioOn(app)
                val servers = ArrayList<PeerConnection.IceServer>()
                if (ice != null) for (i in 0 until ice.length()) {
                    val o = ice.optJSONObject(i) ?: continue
                    val u = o.opt("urls")
                    val urls = ArrayList<String>()
                    if (u is JSONArray) for (k in 0 until u.length()) urls.add(u.optString(k)) else if (u is String) urls.add(u)
                    val ok = urls.filter { it.startsWith("turn:") || it.startsWith("turns:") || it.startsWith("stun:") }
                    if (ok.isEmpty()) continue
                    val b = PeerConnection.IceServer.builder(ok)
                    o.optString("username").takeIf { it.isNotEmpty() }?.let { b.setUsername(it) }
                    o.optString("credential").takeIf { it.isNotEmpty() }?.let { b.setPassword(it) }
                    servers.add(b.createIceServer())
                }
                r.connect(url, token, ConnectOptions(autoSubscribe = false, iceServers = servers.ifEmpty { null }))
                for (p in r.remoteParticipants.values) for (pub in p.trackPublications.values) want(pub as? RemoteTrackPublication, p)
                if (mic) r.localParticipant.setMicrophoneEnabled(true)
                emit("connected", null)
                onResult(null)
            } catch (e: Throwable) {
                stop(app)
                onResult(e.message ?: e.javaClass.simpleName)
            }
        }
    }

    /** só o som do microfone das pessoas (vídeo e som das telas ficam com a página); a sua tela nativa nunca */
    private fun want(pub: RemoteTrackPublication?, p: Participant) {
        if (pub == null) return
        val id = p.identity?.value ?: return
        if (pub.source == Track.Source.SCREEN_SHARE_AUDIO) {   // v7.66: som da tela que está aparecendo na tela nativa
            if (holds.containsKey(id.removeSuffix(".tela") + "|true")) try { pub.setSubscribed(!deaf) } catch (_: Throwable) { }
            return
        }
        if (isScreen(id) || watchOnly) return   // v7.68: assistindo, a voz das pessoas toca pela página
        if (pub.source == Track.Source.MICROPHONE || (pub.kind == Track.Kind.AUDIO && pub.source == Track.Source.UNKNOWN)) {
            try { pub.setSubscribed(!deaf) } catch (_: Throwable) { }
        }
    }

    private fun volOf(p: Participant): Double = volumes[p.identity?.value ?: ""] ?: 1.0

    @JvmStatic
    fun setMic(on: Boolean) {
        val r = room ?: return
        scope?.launch { try { r.localParticipant.setMicrophoneEnabled(on) } catch (_: Throwable) { } }
    }

    /** surdo: para de receber o som de todos (e a página desliga o microfone, como sempre) */
    @JvmStatic
    fun setDeaf(on: Boolean) {
        val r = room ?: return
        deaf = on
        for (p in r.remoteParticipants.values) for (pub in p.trackPublications.values) {
            val rp = pub as? RemoteTrackPublication ?: continue
            want(rp, p)
            (rp.track as? RemoteAudioTrack)?.setVolume(if (on) 0.0 else volOf(p))
        }
    }

    /** volume de uma pessoa: 0..100 (como o controle da página) */
    @JvmStatic
    fun setVolume(identity: String, v: Int) {
        volumes[identity] = (v.coerceIn(0, 100)) / 100.0
        val r = room ?: return
        for (p in r.remoteParticipants.values) {
            if (p.identity?.value != identity) continue
            for (pub in p.trackPublications.values) ((pub as? RemoteTrackPublication)?.track as? RemoteAudioTrack)?.setVolume(if (deaf) 0.0 else volOf(p))
        }
    }

    /** câmera: liga/desliga; facing = "user" | "environment" */
    @JvmStatic
    fun camera(on: Boolean, facing: String?, onResult: (String?) -> Unit) {
        val r = room ?: run { onResult("Não está na sala."); return }
        scope?.launch {
            try {
                if (on) {
                    r.localParticipant.setCameraEnabled(true)
                    if (facing == "environment") switchTo(r, CameraPosition.BACK)
                } else r.localParticipant.setCameraEnabled(false)
                onResult(null)
            } catch (e: Throwable) { onResult(e.message ?: e.javaClass.simpleName) }
        } ?: onResult("Não está na sala.")
    }

    @JvmStatic
    fun switchCamera(facing: String?) {
        val r = room ?: return
        switchTo(r, if (facing == "environment") CameraPosition.BACK else CameraPosition.FRONT)
    }

    private fun switchTo(r: Room, pos: CameraPosition) {
        try { (r.localParticipant.getTrackPublication(Track.Source.CAMERA)?.track as? LocalVideoTrack)?.switchCamera(position = pos) } catch (_: Throwable) { }
    }

    // ── v7.61: vídeo nas telas nativas (câmeras e telas da sala/chamada desenhadas pelo próprio app) ──

    /** câmera (ou tela) de alguém; assina o vídeo na hora se ainda não assinou. null = ainda não chegou. */
    fun videoFor(identity: String, screen: Boolean): io.livekit.android.room.track.VideoTrack? {
        val r = room ?: return null
        val src = if (screen) Track.Source.SCREEN_SHARE else Track.Source.CAMERA
        if (identity == r.localParticipant.identity?.value) return r.localParticipant.getTrackPublication(src)?.track as? io.livekit.android.room.track.VideoTrack
        val ids = if (screen) listOf("$identity.tela", identity) else listOf(identity)
        for (id in ids) {
            val p = r.remoteParticipants.values.firstOrNull { it.identity?.value == id } ?: continue
            val pub = p.getTrackPublication(src) as? RemoteTrackPublication ?: continue
            val t = pub.track as? io.livekit.android.room.track.VideoTrack
            if (t != null) return t
            try { pub.setSubscribed(true) } catch (_: Throwable) { }
        }
        return null
    }

    /** a tela nativa não mostra mais esse vídeo: para de baixar (economiza internet) */
    /** v7.64: a mesma câmera/tela pode estar em dois lugares (quadro e tela cheia) — só para de baixar quando ninguém mais mostra */
    private val holds = java.util.concurrent.ConcurrentHashMap<String, Int>()
    fun holdVideo(identity: String, screen: Boolean) { holds.merge("$identity|$screen", 1) { a, b -> a + b }; if (screen) screenAudio(identity, true) }

    /** v7.66: qualidade que o app baixa de cada câmera/tela (quadro pequeno = camada leve; tela cheia = a melhor) — menos internet e menos processador */
    fun quality(identity: String, screen: Boolean, level: Int) {
        val r = room ?: return
        if (identity == r.localParticipant.identity?.value) return
        val q = when (level) { 2 -> io.livekit.android.room.track.VideoQuality.HIGH; 1 -> io.livekit.android.room.track.VideoQuality.MEDIUM; else -> io.livekit.android.room.track.VideoQuality.LOW }
        val src = if (screen) Track.Source.SCREEN_SHARE else Track.Source.CAMERA
        for (id in if (screen) listOf("$identity.tela", identity) else listOf(identity)) {
            val p = r.remoteParticipants.values.firstOrNull { it.identity?.value == id } ?: continue
            try { (p.getTrackPublication(src) as? RemoteTrackPublication)?.setVideoQuality(q) } catch (_: Throwable) { }
        }
    }

    /** v7.66: o som da tela transmitida toca pelo app enquanto a transmissão aparece na tela nativa (antes ficava com a página) */
    private fun screenAudio(identity: String, on: Boolean) {
        val r = room ?: return
        if (identity == r.localParticipant.identity?.value) return
        for (id in listOf("$identity.tela", identity)) {
            val p = r.remoteParticipants.values.firstOrNull { it.identity?.value == id } ?: continue
            try { (p.getTrackPublication(Track.Source.SCREEN_SHARE_AUDIO) as? RemoteTrackPublication)?.setSubscribed(on && !deaf) } catch (_: Throwable) { }
        }
    }

    fun releaseVideo(identity: String, screen: Boolean) {
        if (holds.computeIfPresent("$identity|$screen") { _, v -> if (v <= 1) null else v - 1 } != null) return
        if (screen) screenAudio(identity, false)
        val r = room ?: return
        if (identity == r.localParticipant.identity?.value) return
        val src = if (screen) Track.Source.SCREEN_SHARE else Track.Source.CAMERA
        for (id in listOf("$identity.tela", identity)) {
            val p = r.remoteParticipants.values.firstOrNull { it.identity?.value == id } ?: continue
            try { (p.getTrackPublication(src) as? RemoteTrackPublication)?.setSubscribed(false) } catch (_: Throwable) { }
        }
    }

    fun initRenderer(v: io.livekit.android.renderer.TextureViewRenderer): Boolean {
        val r = room ?: return false
        return try { r.initVideoRenderer(v); true } catch (_: Throwable) { false }
    }

    @JvmStatic
    fun stop(ctx: Context) {
        val r = room ?: return
        stopping = true
        room = null
        val sc = scope; scope = null
        try { r.disconnect() } catch (_: Throwable) { }
        try { r.release() } catch (_: Throwable) { }
        try { sc?.cancel() } catch (_: Throwable) { }
        volumes.clear()
        if (!watchOnly) audioOff(ctx.applicationContext)
        watchOnly = false
    }

    // ── som "de conversa": modo do Android, foco de áudio e a saída padrão (alto-falante numa sala em grupo) ──
    private fun audioOn(ctx: Context) {
        val am = ctx.getSystemService(Context.AUDIO_SERVICE) as? AudioManager ?: return
        if (savedMode == null) savedMode = am.mode
        try { am.mode = AudioManager.MODE_IN_COMMUNICATION } catch (_: Throwable) { }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val req = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
                .setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_VOICE_COMMUNICATION).setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build())
                .setAcceptsDelayedFocusGain(false)
                .setOnAudioFocusChangeListener { }
                .build()
            focus = req
            try { am.requestAudioFocus(req) } catch (_: Throwable) { }
        }
        AudioRoute.applyDefault(ctx)
    }

    private fun audioOff(ctx: Context) {
        val am = ctx.getSystemService(Context.AUDIO_SERVICE) as? AudioManager ?: return
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) focus?.let { try { am.abandonAudioFocusRequest(it) } catch (_: Throwable) { } }
        focus = null
        AudioRoute.release(ctx)
        savedMode?.let { try { am.mode = it } catch (_: Throwable) { } }
        savedMode = null
    }

    private fun emit(state: String, reason: String?) {
        val d = JSObject(); d.put("state", state); if (reason != null) d.put("reason", reason)
        VyronNativePlugin.emit("nativeVoice", d, false)
    }
}
