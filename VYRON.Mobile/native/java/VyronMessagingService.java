package br.com.vyronbr.app;

import android.app.NotificationManager;
import android.content.Context;
import android.os.Build;
import android.service.notification.StatusBarNotification;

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
 *  • kind=clear    → v7.87: você leu esta conversa/canal em outro aparelho (PC, web) — o aviso some da barra na hora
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
        if ("clear".equals(kind)) { cancelTag(this, d.get("tag")); return; }   // v7.87
        PushNotificationsPlugin.sendRemoteMessage(message);
    }

    /** v7.87: tira da barra todos os avisos com esta etiqueta ("ch-5", "dm-12"), venham do FCM ou do próprio app. */
    static void cancelTag(Context c, String tag) {
        if (tag == null || tag.isEmpty() || tag.length() > 60 || Build.VERSION.SDK_INT < 23) return;
        try {
            NotificationManager nm = (NotificationManager) c.getSystemService(Context.NOTIFICATION_SERVICE);
            if (nm == null) return;
            for (StatusBarNotification s : nm.getActiveNotifications())
                if (tag.equals(s.getTag())) nm.cancel(s.getTag(), s.getId());
        } catch (Throwable ignored) { }
    }

    @Override
    public void onNewToken(@NonNull String token) {
        PushNotificationsPlugin.onNewToken(token);
    }
}
