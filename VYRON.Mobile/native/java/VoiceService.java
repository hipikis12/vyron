package br.com.vyronbr.app;

import android.Manifest;
import android.app.Notification;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.IBinder;
import android.os.PowerManager;

import androidx.core.app.NotificationCompat;
import androidx.core.app.ServiceCompat;
import androidx.core.content.ContextCompat;

import com.getcapacitor.JSObject;

/**
 * VYRON v6.83 — mantém a sala de voz / chamada viva com a tela desligada ou o app em segundo plano.
 *
 * O Capacitor não pausa o WebView, mas o Android congela o app que fica sem nada visível (Android 14+: ~10 s). Este
 * serviço em primeiro plano (aviso fixo "Na sala de voz") deixa o app ativo enquanto a pessoa está na sala ou na
 * chamada, segura a CPU e o Wi‑Fi acordados e tem o botão "Sair". Tipo "microphone" quando o microfone está liberado
 * (Android 14+ exige começar com o app na tela — a página chama ao entrar); sem microfone, "mediaPlayback" (só ouvir).
 */
public class VoiceService extends Service {
    static final String ACTION_START = "br.com.vyronbr.app.VOICE_START";
    static final String ACTION_LEAVE = "br.com.vyronbr.app.VOICE_LEAVE";
    static final int NOTIF_ID = 4101;

    private PowerManager.WakeLock wake;
    private WifiManager.WifiLock wifi;

    @Override
    public IBinder onBind(Intent intent) { return null; }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        String action = intent != null ? intent.getAction() : null;
        if (ACTION_LEAVE.equals(action)) {   // botão "Sair" do aviso: a página sai da sala/desliga (e para este serviço)
            JSObject d = new JSObject(); d.put("action", "leave");
            VyronNativePlugin.emit("sessionAction", d, false);
            if (!VyronNativePlugin.alive()) stopSelf();   // sem página para sair: só some
            return START_NOT_STICKY;
        }
        String title = intent != null ? intent.getStringExtra("title") : null;
        String text = intent != null ? intent.getStringExtra("text") : null;
        Notification n = build(this, title == null || title.isEmpty() ? "Na sala de voz" : title, text == null ? "" : text);
        boolean mic = ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED;
        // o tipo "microphone" só existe no Android 11+; antes, o de mídia segura o app do mesmo jeito
        int type = mic && Build.VERSION.SDK_INT >= Build.VERSION_CODES.R ? ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE : ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK;
        try {
            ServiceCompat.startForeground(this, NOTIF_ID, n, type);
        } catch (Exception e) {   // Android não deixou (app já estava em segundo plano): a página fica sabendo
            JSObject d = new JSObject(); d.put("error", String.valueOf(e.getMessage()));
            VyronNativePlugin.emit("sessionError", d, false);
            stopSelf();
            return START_NOT_STICKY;
        }
        holdLocks();
        return START_NOT_STICKY;   // se o Android matar o app, a página morreu junto: não faz sentido reabrir o serviço
    }

    @SuppressWarnings("deprecation")
    private void holdLocks() {
        if (wake == null) {
            PowerManager pm = (PowerManager) getSystemService(Context.POWER_SERVICE);
            if (pm != null) {
                wake = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "VYRON:voz");
                wake.setReferenceCounted(false);
                wake.acquire(6 * 60 * 60 * 1000L);   // no máximo 6 h (sala esquecida não acaba a bateria)
            }
        }
        if (wifi == null) {
            WifiManager wm = (WifiManager) getApplicationContext().getSystemService(Context.WIFI_SERVICE);
            if (wm != null) {
                int mode = Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q ? WifiManager.WIFI_MODE_FULL_LOW_LATENCY : WifiManager.WIFI_MODE_FULL_HIGH_PERF;
                wifi = wm.createWifiLock(mode, "VYRON:voz");
                wifi.setReferenceCounted(false);
                wifi.acquire();
            }
        }
    }

    private void releaseLocks() {
        try { if (wake != null && wake.isHeld()) wake.release(); } catch (Exception ignored) { }
        try { if (wifi != null && wifi.isHeld()) wifi.release(); } catch (Exception ignored) { }
        wake = null; wifi = null;
    }

    @Override
    public void onTaskRemoved(Intent rootIntent) {   // tirou o VYRON da lista de apps recentes: a sala acabou junto
        stopSelf();
        super.onTaskRemoved(rootIntent);
    }

    @Override
    public void onDestroy() {
        releaseLocks();
        ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE);
        super.onDestroy();
    }

    static Notification build(Context ctx, String title, String text) {
        CallNotifier.ensureChannels(ctx);
        Intent open = new Intent(ctx, MainActivity.class).setFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_REORDER_TO_FRONT);
        PendingIntent openPi = PendingIntent.getActivity(ctx, 4101, open, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        PendingIntent leavePi = PendingIntent.getService(ctx, 4102, new Intent(ctx, VoiceService.class).setAction(ACTION_LEAVE),
            PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        return new NotificationCompat.Builder(ctx, CallNotifier.CHANNEL_ACTIVE)
            .setSmallIcon(R.drawable.ic_stat_vyron)
            .setColor(0xFFE0242F)
            .setContentTitle(title)
            .setContentText(text.isEmpty() ? "Toque para voltar ao VYRON" : text)
            .setContentIntent(openPi)
            .addAction(0, "Sair", leavePi)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setSilent(true)
            .setCategory(NotificationCompat.CATEGORY_CALL)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .build();
    }
}
