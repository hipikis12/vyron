package br.com.vyronbr.app;

import android.content.Context;
import android.content.Intent;

import androidx.core.content.pm.ShortcutInfoCompat;
import androidx.core.content.pm.ShortcutManagerCompat;
import androidx.core.graphics.drawable.IconCompat;

import com.getcapacitor.JSArray;

import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/**
 * VYRON v7.54 — conversas recentes aparecem direto no "Compartilhar" do Android (Direct Share), como no WhatsApp.
 * A página manda as conversas/canais mais usados (só id e nome); tocar num deles abre o "Enviar para…" já com esse
 * destino marcado (ShareActivity recebe o id do atalho). Segurar o ícone do VYRON também mostra esses atalhos.
 * res/xml/vyron_share_targets.xml declara a categoria; o patch-android liga o XML no MainActivity.
 */
final class ShareTargets {
    private ShareTargets() { }
    static final String CATEGORY = "br.com.vyronbr.app.SHARE_TARGET";
    private static final int MAX = 4;

    static void publish(Context ctx, JSArray items) throws Exception {
        Context c = ctx.getApplicationContext();
        List<ShortcutInfoCompat> list = new ArrayList<>();
        int max = Math.min(MAX, ShortcutManagerCompat.getMaxShortcutCountPerActivity(c));
        for (int i = 0; i < items.length() && list.size() < max; i++) {
            JSONObject o = items.optJSONObject(i);
            if (o == null) continue;
            String id = o.optString("id"), label = o.optString("label").trim();
            if (!id.matches("^(d:\\d{1,19}|c:\\d{1,10}:\\d{1,10})$") || label.isEmpty()) continue;
            if (label.length() > 40) label = label.substring(0, 40);
            // tocar no atalho fora do "Compartilhar" (segurando o ícone) abre a conversa/canal
            JSONObject data = new JSONObject();
            if (id.startsWith("d:")) { data.put("kind", "dm"); data.put("conversationId", id.substring(2)); }
            else { String[] p = id.split(":"); data.put("kind", "mention"); data.put("serverId", p[1]); data.put("channelId", p[2]); }
            Intent open = new Intent(c, MainActivity.class).setAction(AppAlerts.ACTION_OPEN).putExtra("data", data.toString());
            list.add(new ShortcutInfoCompat.Builder(c, id)
                .setShortLabel(label)
                .setLongLived(true)
                .setRank(list.size())
                .setIcon(IconCompat.createWithResource(c, R.mipmap.ic_launcher))
                .setIntent(open)
                .setCategories(Collections.singleton(CATEGORY))
                .build());
        }
        ShortcutManagerCompat.removeAllDynamicShortcuts(c);
        if (!list.isEmpty()) ShortcutManagerCompat.addDynamicShortcuts(c, list);
    }
}
