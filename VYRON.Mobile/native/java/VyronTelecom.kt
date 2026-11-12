package br.com.vyronbr.app

import android.content.Context
import android.net.Uri
import android.os.Build
import android.telecom.DisconnectCause
import androidx.core.telecom.CallAttributesCompat
import androidx.core.telecom.CallsManager
import com.getcapacitor.JSObject
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.util.concurrent.ConcurrentHashMap

/**
 * VYRON v7.42 — a chamada do VYRON registrada no sistema de chamadas do Android (Jetpack Core-Telecom, chamada
 * "self-managed"): o Android passa a tratar como ligação de verdade — atender/recusar pelo fone Bluetooth, relógio ou
 * carro, mais prioridade com a tela bloqueada e na economia de bateria, e o sistema sabe que tem uma chamada em
 * andamento (uma ligação do chip coloca a do VYRON em espera, e vice-versa).
 * A tela e o toque continuam os do VYRON (aviso CallStyle do CallNotifier); o áudio continua o da página/voz nativa.
 * Tudo aqui é "melhor esforço": se o Android não deixar (Android 7, aparelho sem Telecom), a chamada segue como antes.
 */
object VyronTelecom {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private class Live(val callId: String) { val actions = Channel<String>(Channel.UNLIMITED); @Volatile var answered = false }
    private val calls = ConcurrentHashMap<Long, Live>()
    @Volatile private var manager: CallsManager? = null

    @JvmStatic fun supported(): Boolean = Build.VERSION.SDK_INT >= Build.VERSION_CODES.O

    private fun managerOf(ctx: Context): CallsManager? {
        if (!supported()) return null
        manager?.let { return it }
        return try {
            val m = CallsManager(ctx.applicationContext)
            m.registerAppWithTelecom(CallsManager.CAPABILITY_BASELINE or CallsManager.CAPABILITY_SUPPORTS_VIDEO_CALLING)
            manager = m; m
        } catch (e: Throwable) { null }
    }

    /** Chamada recebida (aviso do Firebase com o app fechado/em segundo plano). */
    @JvmStatic fun incoming(ctx: Context, conv: Long, callId: String, name: String, video: Boolean) {
        if (!supported() || conv <= 0 || calls.containsKey(conv)) return
        val app = ctx.applicationContext
        val live = Live(callId)
        calls[conv] = live
        scope.launch {
            try {
                val m = managerOf(app) ?: return@launch
                val attrs = CallAttributesCompat(name, Uri.parse("vyron:$conv"), CallAttributesCompat.DIRECTION_INCOMING,
                    if (video) CallAttributesCompat.CALL_TYPE_VIDEO_CALL else CallAttributesCompat.CALL_TYPE_AUDIO_CALL)
                m.addCall(attrs,
                    { _ ->   // atendeu pelo fone Bluetooth, relógio, carro…
                        live.answered = true
                        CallNotifier.answerFromSystem(app, conv)
                    },
                    { cause ->   // recusou/desligou por fora do app
                        if (!live.answered && cause.code == DisconnectCause.REJECTED) {
                            CallServer.decline(app, live.callId)
                            CallNotifier.cancel(app, conv)
                        }
                        if (live.answered) emit("ended", conv)
                        calls.remove(conv, live)
                    },
                    { },
                    { emit("hold", conv) }   // uma ligação do chip foi atendida: a página silencia o microfone
                ) {
                    launch {
                        for (a in live.actions) {
                            when (a) {
                                "answer" -> { if (!live.answered) { live.answered = true; answer(if (video) CallAttributesCompat.CALL_TYPE_VIDEO_CALL else CallAttributesCompat.CALL_TYPE_AUDIO_CALL) } }
                                "reject" -> { disconnect(DisconnectCause(DisconnectCause.REJECTED)); break }
                                "missed" -> { disconnect(DisconnectCause(DisconnectCause.MISSED)); break }
                                "remote" -> { disconnect(DisconnectCause(DisconnectCause.REMOTE)); break }
                                else -> { disconnect(DisconnectCause(DisconnectCause.LOCAL)); break }
                            }
                        }
                        calls.remove(conv, live)
                    }
                    launch {   // ninguém atendeu: o toque acaba junto com o do servidor (40 s)
                        delay(45_000)
                        if (!live.answered) live.actions.trySend("missed")
                    }
                }
            } catch (e: Throwable) {
            } finally { calls.remove(conv, live) }
        }
    }

    private fun send(conv: Long, what: String) { calls[conv]?.actions?.trySend(what) }

    /** Atendeu no VYRON (aviso, tela cheia ou a página). */
    @JvmStatic fun answered(conv: Long) = send(conv, "answer")
    /** Recusou no VYRON. */
    @JvmStatic fun rejected(conv: Long) = send(conv, "reject")
    /** A chamada acabou (desligou, o outro lado desligou, atendida em outro aparelho, perdida). */
    @JvmStatic fun ended(conv: Long, remote: Boolean) {
        val l = calls[conv] ?: return
        l.actions.trySend(if (remote) (if (l.answered) "remote" else "missed") else "end")
    }

    private fun emit(action: String, conv: Long) {
        val d = JSObject(); d.put("action", action); d.put("conversationId", conv)
        VyronNativePlugin.emit("callAction", d, false)
    }
}
