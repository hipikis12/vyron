package br.com.vyronbr.app;

import android.Manifest;
import android.app.Notification;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.Build;

import androidx.core.app.NotificationCompat;
import androidx.core.app.NotificationManagerCompat;
import androidx.core.content.ContextCompat;

/**
 * VYRON v6.86 — avisos do próprio app (como os do Windows no PC): "fulano entrou na sala", mensagem direta e menção,
 * quando a página recebe pelo tempo real com o VYRON aberto em segundo plano. Funcionam mesmo sem o Firebase.
 * Tocar abre o VYRON no lugar certo (a página recebe "notifAction" com o que abrir).
 */
final class AppAlerts {
    static final String ACTION_OPEN = "br.com.vyronbr.app.OPEN_ALERT";
    private AppAlerts() { }

    static boolean show(Context ctx, String channel, String tag, String title, String body, String dataJson) {
        // v7.59/v7.60: menção no canal (ou mensagem da conversa direta) que já está aberto nas telas nativas — a pessoa já está vendo
        if (NatPrefs.getInNative() && tag != null && !NatPrefs.getVisibleKey().isEmpty() && tag.equals(NatPrefs.getVisibleKey())) return true;
        if (Build.VERSION.SDK_INT >= 33 && ContextCompat.checkSelfPermission(ctx, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) return false;
        CallNotifier.ensureChannels(ctx);
        Intent open = new Intent(ctx, MainActivity.class).setAction(ACTION_OPEN)
            .setFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP)
            .putExtra("data", dataJson);
        PendingIntent pi = PendingIntent.getActivity(ctx, tag.hashCode(), open, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        Notification n = new NotificationCompat.Builder(ctx, channel)
            .setSmallIcon(R.drawable.ic_stat_vyron)
            .setColor(0xFFE0242F)
            .setContentTitle(title)
            .setContentText(body)
            .setStyle(new NotificationCompat.BigTextStyle().bigText(body))
            .setContentIntent(pi)
            .setAutoCancel(true)
            .setVisibility(NotificationCompat.VISIBILITY_PRIVATE)
            .setCategory(CallNotifier.CHANNEL_ROOMS.equals(channel) ? NotificationCompat.CATEGORY_SOCIAL : NotificationCompat.CATEGORY_MESSAGE)
            .build();
        try { NotificationManagerCompat.from(ctx).notify(tag, 0, n); return true; } catch (SecurityException e) { return false; }
    }
}
