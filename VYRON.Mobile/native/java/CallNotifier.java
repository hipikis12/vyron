package br.com.vyronbr.app;

import android.Manifest;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.media.AudioAttributes;
import android.media.RingtoneManager;
import android.os.Build;

import androidx.core.app.NotificationCompat;
import androidx.core.app.NotificationManagerCompat;
import androidx.core.app.Person;
import androidx.core.content.ContextCompat;

import java.util.Map;

/**
 * VYRON v6.83 — canais de aviso do app e o aviso de CHAMADA RECEBIDA.
 *
 * A chamada chega do servidor como mensagem só de dados (FCM). Aqui vira um aviso de chamada do Android (CallStyle):
 * nome de quem liga, Atender/Recusar, toque repetindo até 35 s e, com a tela bloqueada, a tela do VYRON abre por cima
 * (tela cheia). Se o Android não deixar a tela cheia (Android 14+ sem a permissão), vira o aviso flutuante com os botões.
 */
final class CallNotifier {
    static final String CHANNEL_MSGS = "mensagens", CHANNEL_CALLS = "chamadas", CHANNEL_ROOMS = "salas", CHANNEL_ACTIVE = "voz_ativa";
    static final String ACTION_RING = "br.com.vyronbr.app.CALL_RING";
    static final String ACTION_ANSWER = "br.com.vyronbr.app.CALL_ANSWER";
    static final String ACTION_DECLINE = "br.com.vyronbr.app.CALL_DECLINE";
    static final int NOTIF_ID = 4201;
    private CallNotifier() { }

    /** Os ids batem com o "channel_id" que o servidor manda. Criar de novo não muda o que a pessoa ajustou. */
    static void ensureChannels(Context ctx) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return;
        NotificationManager nm = ctx.getSystemService(NotificationManager.class);
        if (nm == null) return;

        NotificationChannel msgs = new NotificationChannel(CHANNEL_MSGS, "Mensagens e menções", NotificationManager.IMPORTANCE_HIGH);
        msgs.setDescription("Mensagens diretas e quando alguém te menciona");
        msgs.setLockscreenVisibility(Notification.VISIBILITY_PRIVATE);
        msgs.enableVibration(true);

        NotificationChannel calls = new NotificationChannel(CHANNEL_CALLS, "Chamadas", NotificationManager.IMPORTANCE_HIGH);
        calls.setDescription("Alguém está te ligando pelo VYRON");
        calls.setLockscreenVisibility(Notification.VISIBILITY_PUBLIC);
        calls.enableVibration(true);
        calls.setVibrationPattern(new long[] { 0, 600, 400, 600, 400, 600 });
        calls.setSound(RingtoneManager.getDefaultUri(RingtoneManager.TYPE_RINGTONE), new AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_NOTIFICATION_RINGTONE).setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build());

        NotificationChannel rooms = new NotificationChannel(CHANNEL_ROOMS, "Salas de voz", NotificationManager.IMPORTANCE_DEFAULT);
        rooms.setDescription("Quando alguém entra numa sala de voz dos seus servidores");
        rooms.setLockscreenVisibility(Notification.VISIBILITY_PRIVATE);

        NotificationChannel active = new NotificationChannel(CHANNEL_ACTIVE, "Sala de voz ou chamada em andamento", NotificationManager.IMPORTANCE_LOW);
        active.setDescription("Aviso fixo enquanto você está numa sala de voz ou chamada (mantém o som com a tela desligada)");
        active.setShowBadge(false);

        nm.createNotificationChannel(msgs);
        nm.createNotificationChannel(calls);
        nm.createNotificationChannel(rooms);
        nm.createNotificationChannel(active);
    }

    static long conv(String s) { try { return Long.parseLong(s); } catch (Exception e) { return 0; } }

    private static String clean(String s, int max) {
        if (s == null) return "";
        s = s.replace('\n', ' ').replace('\r', ' ').trim();
        return s.length() > max ? s.substring(0, max) : s;
    }

    private static Intent activity(Context ctx, String action, long conv, Map<String, String> d) {
        return new Intent(ctx, MainActivity.class).setAction(action)
            .setFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP)
            .putExtra("conversationId", conv)
            .putExtra("fromUserId", clean(d.get("fromUserId"), 12))
            .putExtra("fromName", clean(d.get("fromName"), 80))
            .putExtra("callId", clean(d.get("callId"), 40));   // v7.42
    }

    /** Mostra a chamada recebida (vinda do FCM). */
    static void showIncoming(Context ctx, Map<String, String> d) {
        long conv = conv(d.get("conversationId"));
        String name = clean(d.get("fromName"), 80);
        if (conv <= 0 || name.isEmpty()) return;
        if (Build.VERSION.SDK_INT >= 33 && ContextCompat.checkSelfPermission(ctx, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) return;
        ensureChannels(ctx);
        int rc = (int) (conv % 100000) * 10;
        int fl = PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT;
        // v7.44: tocar no aviso / tela cheia → a tela de chamada NATIVA (abre na hora, sem carregar a página)
        PendingIntent ring = PendingIntent.getActivity(ctx, rc + 1, IncomingCallActivity.intent(ctx, conv, clean(d.get("callId"), 40), name,
            clean(d.get("fromUserId"), 12), clean(d.get("fromAvatar"), 300), "1".equals(d.get("video"))), fl);
        PendingIntent answer = PendingIntent.getActivity(ctx, rc + 2, activity(ctx, ACTION_ANSWER, conv, d), fl);
        PendingIntent decline = PendingIntent.getBroadcast(ctx, rc + 3,
            new Intent(ctx, CallActionReceiver.class).setAction(ACTION_DECLINE).putExtra("conversationId", conv).putExtra("callId", clean(d.get("callId"), 40)), fl);
        Person caller = new Person.Builder().setName(name).setImportant(true).build();
        Notification n = new NotificationCompat.Builder(ctx, CHANNEL_CALLS)
            .setSmallIcon(R.drawable.ic_stat_vyron)
            .setColor(0xFFE0242F)
            .setContentTitle(name)
            .setContentText("Chamada pelo VYRON")
            .setCategory(NotificationCompat.CATEGORY_CALL)
            .setPriority(NotificationCompat.PRIORITY_MAX)
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
            .setOngoing(true)
            .setAutoCancel(false)
            .setTimeoutAfter(40_000)   // v7.42: igual ao tempo da central de chamadas do servidor (40 s)
            .setContentIntent(ring)
            .setFullScreenIntent(ring, true)
            .setStyle(NotificationCompat.CallStyle.forIncomingCall(caller, decline, answer))
            .build();
        n.flags |= Notification.FLAG_INSISTENT;   // toque repete até atender, recusar ou acabar
        try { NotificationManagerCompat.from(ctx).notify("call-" + conv, NOTIF_ID, n); } catch (SecurityException ignored) { return; }
        // v7.42: quem liga vê "tocando no celular" mesmo com o app fechado; e a chamada entra no sistema de chamadas do Android
        String callId = clean(d.get("callId"), 40);
        CallServer.ringing(ctx, callId);
        try { VyronTelecom.incoming(ctx, conv, callId, name, "1".equals(d.get("video"))); } catch (Throwable ignored) { }
    }

    /** v7.42: atendeu pelo fone Bluetooth/relógio/carro (sistema de chamadas): abre o VYRON já atendendo. */
    static void answerFromSystem(Context ctx, long conv) {
        cancel(ctx, conv);
        try {
            ctx.startActivity(new Intent(ctx, MainActivity.class).setAction(ACTION_ANSWER)
                .setFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP)
                .putExtra("conversationId", conv));
        } catch (Exception ignored) { }
    }

    /** v7.42: o que falta para as chamadas tocarem com o app fechado/tela bloqueada. */
    static boolean canFullScreen(Context ctx) {
        if (Build.VERSION.SDK_INT < 34) return true;
        NotificationManager nm = ctx.getSystemService(NotificationManager.class);
        try { return nm == null || nm.canUseFullScreenIntent(); } catch (Exception e) { return true; }
    }

    static void cancel(Context ctx, long conv) {
        IncomingCallActivity.close(conv);   // v7.44: a tela nativa de chamada fecha junto
        if (conv > 0) NotificationManagerCompat.from(ctx).cancel("call-" + conv, NOTIF_ID);
    }
}
