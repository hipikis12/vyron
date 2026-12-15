package br.com.vyronbr.app;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

import com.getcapacitor.JSObject;

/**
 * VYRON v6.83 — "Recusar" no aviso de chamada (v6.94: e o "Parar" da tela nativa). Para o toque na hora. Com o VYRON aberto em segundo plano, a página
 * avisa quem ligou; com o app fechado, quem ligou vê "não atendeu" depois de 35 s (nada de abrir o app só para recusar).
 */
public class CallActionReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context ctx, Intent intent) {
        if (intent == null) return;
        if (LiveScreen.ACTION_STOP.equals(intent.getAction())) {   // v6.94: "Parar" do aviso da tela nativa
            LiveScreen.stop();
            JSObject d = new JSObject(); d.put("state", "stopped"); d.put("reason", "user");
            VyronNativePlugin.emit("liveScreen", d, false);
            return;
        }
        if (!CallNotifier.ACTION_DECLINE.equals(intent.getAction())) return;
        long conv = intent.getLongExtra("conversationId", 0);
        CallNotifier.cancel(ctx, conv);
        // v7.42: a recusa vai direto para o servidor (com o app fechado ela se perdia) e sai do sistema de chamadas
        CallServer.decline(ctx, intent.getStringExtra("callId"));
        try { VyronTelecom.rejected(conv); } catch (Throwable ignored) { }
        JSObject d = new JSObject(); d.put("action", "decline"); d.put("conversationId", conv);
        VyronNativePlugin.emit("callAction", d, false);   // só se a página estiver viva (recusa antiga não vale depois)
    }
}
