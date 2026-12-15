package br.com.vyronbr.app;

import androidx.annotation.NonNull;

import com.capacitorjs.plugins.pushnotifications.PushNotificationsPlugin;
import com.getcapacitor.JSObject;
import com.google.firebase.messaging.FirebaseMessagingService;
import com.google.firebase.messaging.RemoteMessage;

import java.util.Map;

/**
 * VYRON v6.83 — recebe as mensagens do FCM no lugar do serviço do plugin de push (o patch tira o dele do manifesto).
 *  • kind=call     → aviso de chamada recebida (CallStyle, tela cheia) — se o app não estiver na tela (aí a própria página toca)
 *  • kind=call-end → quem ligou desistiu ou alguém atendeu: o toque para
 *  • o resto       → segue para o plugin de push como antes (mensagens, menções, salas)
 * Nada aqui é secreto: a mensagem só diz quem está ligando e em qual conversa; quem manda é o servidor.
 */
public class VyronMessagingService extends FirebaseMessagingService {
    @Override
    public void onMessageReceived(@NonNull RemoteMessage message) {
        Map<String, String> d = message.getData();
        String kind = d.get("kind");
        if ("call".equals(kind)) {
            if (!MainActivity.isVisible()) CallNotifier.showIncoming(this, d);
            return;
        }
        if ("call-end".equals(kind)) {
            long conv = CallNotifier.conv(d.get("conversationId"));
            CallNotifier.cancel(this, conv);
            try { VyronTelecom.ended(conv, true); } catch (Throwable ignored) { }   // v7.42
            JSObject j = new JSObject(); j.put("action", "ended"); j.put("conversationId", conv);
            VyronNativePlugin.emit("callAction", j, false);
            return;
        }
        PushNotificationsPlugin.sendRemoteMessage(message);
    }

    @Override
    public void onNewToken(@NonNull String token) {
        PushNotificationsPlugin.onNewToken(token);
    }
}
