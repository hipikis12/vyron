package br.com.vyronbr.app;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

import com.getcapacitor.JSObject;

/**
 * VYRON v6.83 — "Recusar" no aviso de chamada. Para o toque na hora. Com o VYRON aberto em segundo plano, a página
 * avisa quem ligou; com o app fechado, quem ligou vê "não atendeu" depois de 35 s (nada de abrir o app só para recusar).
 */
public class CallActionReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context ctx, Intent intent) {
        if (intent == null || !CallNotifier.ACTION_DECLINE.equals(intent.getAction())) return;
        long conv = intent.getLongExtra("conversationId", 0);
        CallNotifier.cancel(ctx, conv);
        JSObject d = new JSObject(); d.put("action", "decline"); d.put("conversationId", conv);
        VyronNativePlugin.emit("callAction", d, false);   // só se a página estiver viva (recusa antiga não vale depois)
    }
}
