package br.com.vyronbr.app;

import android.app.Activity;
import android.app.Notification;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.content.res.Configuration;
import android.graphics.Bitmap;
import android.graphics.PixelFormat;
import android.graphics.Rect;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.Image;
import android.media.ImageReader;
import android.media.projection.MediaProjection;
import android.media.projection.MediaProjectionManager;
import android.os.Build;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.IBinder;
import android.os.SystemClock;
import android.util.DisplayMetrics;
import android.view.WindowManager;

import androidx.core.app.NotificationCompat;
import androidx.core.app.ServiceCompat;
import androidx.core.content.IntentCompat;

import java.io.ByteArrayOutputStream;
import java.nio.ByteBuffer;

/**
 * VYRON v6.84 — transmite a tela do celular (MediaProjection) para a sala de voz / chamada.
 *
 * O Android pergunta toda vez ("Começar a transmitir?" — tela inteira ou um app só) e mostra o ícone de gravação na
 * barra. Este serviço em primeiro plano (tipo mediaProjection, exigido no Android 14+) captura num tamanho já reduzido
 * (até o que a qualidade pediu), comprime cada quadro em JPEG e manda pela FrameBridge. Para quando: você toca em
 * "Parar" (no aviso, na barra ou no VYRON), bloqueia a tela, ou a página encerra.
 */
public class ScreenCaptureService extends Service {
    static final String ACTION_START = "br.com.vyronbr.app.SCREEN_START";
    static final String ACTION_STOP = "br.com.vyronbr.app.SCREEN_STOP";
    static final String ACTION_CONFIG = "br.com.vyronbr.app.SCREEN_CONFIG";
    static final int NOTIF_ID = 4301;
    static volatile boolean running;

    private MediaProjection projection;
    private VirtualDisplay display;
    private ImageReader reader;
    private HandlerThread thread;
    private Handler handler;
    private int maxLong = 1280, maxShort = 720, fps = 15, quality = 65, w, h, dpi;
    private volatile long costMs = 0;   // v7.66: quanto cada quadro está custando (copiar + foto)
    private long lastFrame;
    private int contentW, contentH;
    private byte[] lastJpeg;
    private Bitmap raw;
    /**
     * v6.85: o Android só manda imagem quando algo muda na tela. Tela parada = nenhum quadro = a sala achava que a
     * transmissão "pausou" (imagem congelada para todos). A cada 0,5 s: se passou 1 s sem quadro, reenvia o último.
     */
    private final Runnable keepAlive = new Runnable() {
        @Override public void run() {
            if (ended || handler == null) return;
            byte[] j = lastJpeg;
            if (j != null && SystemClock.elapsedRealtime() - lastFrame > 1000 && FrameBridge.ready()) {
                lastFrame = SystemClock.elapsedRealtime();
                FrameBridge.sendFrame(j);
            }
            handler.postDelayed(this, 500);
        }
    };
    private final ByteArrayOutputStream jpeg = new ByteArrayOutputStream(256 * 1024);
    private boolean ended;

    @Override
    public IBinder onBind(Intent intent) { return null; }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent == null || ACTION_STOP.equals(intent.getAction())) { stopSelf(); return START_NOT_STICKY; }
        if (ACTION_CONFIG.equals(intent.getAction())) {   // v6.85: a sala baixou/subiu a qualidade → captura menor/maior (menos trabalho no celular)
            int a = intent.getIntExtra("maxWidth", 1280), b = intent.getIntExtra("maxHeight", 720), f = intent.getIntExtra("fps", 15);
            if (handler != null) handler.post(() -> {
                maxLong = clamp(Math.max(a, b), 320, 1280); maxShort = clamp(Math.min(a, b), 240, 720); fps = clamp(f, 1, 15);
                if (contentW > 0) resize(contentW, contentH);
            });
            return START_NOT_STICKY;
        }
        if (!ACTION_START.equals(intent.getAction()) || projection != null) return START_NOT_STICKY;
        int code = intent.getIntExtra("resultCode", Activity.RESULT_CANCELED);
        Intent data = IntentCompat.getParcelableExtra(intent, "data", Intent.class);
        int a = intent.getIntExtra("maxWidth", 1280), b = intent.getIntExtra("maxHeight", 720);
        maxLong = clamp(Math.max(a, b), 320, 1280);   // v6.85: celular até 720p (mais que isso pesa e a internet móvel não leva)
        maxShort = clamp(Math.min(a, b), 240, 720);
        fps = clamp(intent.getIntExtra("fps", 15), 1, 15);   // v7.66: no máximo 15 (cada quadro vira foto aqui e é refeito na página)
        quality = clamp(intent.getIntExtra("quality", 65), 40, 75);
        try {
            // Android 14+: o serviço do tipo mediaProjection tem de estar rodando ANTES de pegar a projeção
            ServiceCompat.startForeground(this, NOTIF_ID, notification(this), ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
            MediaProjectionManager mpm = (MediaProjectionManager) getSystemService(Context.MEDIA_PROJECTION_SERVICE);
            if (mpm == null || data == null || code != Activity.RESULT_OK) throw new IllegalStateException("sem permissão");
            projection = mpm.getMediaProjection(code, data);   // o "sim" do Android vale uma vez só
            if (projection == null) throw new IllegalStateException("o Android não liberou a captura");
            thread = new HandlerThread("vyron-tela");
            thread.start();
            handler = new Handler(thread.getLooper());
            projection.registerCallback(new MediaProjection.Callback() {   // obrigatório antes do createVirtualDisplay
                @Override public void onStop() { finish(); }
                @Override public void onCapturedContentResize(int width, int height) { handler.post(() -> resize(width, height)); }
            }, handler);
            int[] full = screenSize();
            fit(full[0], full[1]);
            reader = newReader();
            display = projection.createVirtualDisplay("VYRON-tela", w, h, dpi, DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR, reader.getSurface(), null, handler);
            running = true;
            handler.postDelayed(keepAlive, 500);
            FrameBridge.control("started:" + w + "x" + h);
        } catch (Exception e) {
            FrameBridge.control("error:" + e.getMessage());
            ended = true;
            stopSelf();
        }
        return START_NOT_STICKY;
    }

    private static int clamp(int v, int lo, int hi) { return Math.max(lo, Math.min(hi, v)); }

    @SuppressWarnings("deprecation")
    private int[] screenSize() {
        WindowManager wm = (WindowManager) getSystemService(Context.WINDOW_SERVICE);
        DisplayMetrics dm = getResources().getDisplayMetrics();
        dpi = dm.densityDpi;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            Rect r = wm.getMaximumWindowMetrics().getBounds();
            return new int[] { r.width(), r.height() };
        }
        DisplayMetrics real = new DisplayMetrics();
        wm.getDefaultDisplay().getRealMetrics(real);
        return new int[] { real.widthPixels, real.heightPixels };
    }

    /** Tamanho da captura: a tela (ou o app) reduzida para caber na qualidade pedida, sem distorcer, em números pares. */
    private void fit(int cw, int ch) {
        contentW = cw; contentH = ch;
        double s = Math.min(1.0, Math.min((double) maxLong / Math.max(cw, ch), (double) maxShort / Math.min(cw, ch)));
        w = Math.max(2, ((int) Math.round(cw * s)) & ~1);
        h = Math.max(2, ((int) Math.round(ch * s)) & ~1);
    }

    private ImageReader newReader() {
        ImageReader r = ImageReader.newInstance(w, h, PixelFormat.RGBA_8888, 2);
        r.setOnImageAvailableListener(this::onImage, handler);
        return r;
    }

    /** Girou o celular ou o app transmitido mudou de tamanho: mesma projeção, novo tamanho (não pode criar outra tela). */
    private void resize(int cw, int ch) {
        if (display == null || cw <= 0 || ch <= 0) return;
        int ow = w, oh = h;
        fit(cw, ch);
        if (w == ow && h == oh) return;   // mesmo tamanho (só mudou o ritmo de quadros): nada a refazer
        ImageReader old = reader;
        reader = newReader();
        display.resize(w, h, dpi);
        display.setSurface(reader.getSurface());
        if (old != null) old.close();
        raw = null;
    }

    @Override
    public void onConfigurationChanged(Configuration c) {
        super.onConfigurationChanged(c);
        // até o Android 13 não há onCapturedContentResize: na rotação, mede a tela de novo
        if (Build.VERSION.SDK_INT < 34 && handler != null) handler.post(() -> { int[] s = screenSize(); resize(s[0], s[1]); });
    }

    private void onImage(ImageReader r) {
        Image img = null;
        try {
            img = r.acquireLatestImage();
            if (img == null) return;
            long now = SystemClock.elapsedRealtime();
            // v7.66: o ritmo também respeita o tempo que a foto leva (celular mais lento manda menos quadros em vez de travar)
            if (now - lastFrame < Math.max(1000 / fps, costMs * 3) || !FrameBridge.ready()) return;   // fora do ritmo ou a página ainda desenhando
            lastFrame = now;
            long t0 = SystemClock.elapsedRealtime();
            Image.Plane p = img.getPlanes()[0];
            ByteBuffer buf = p.getBuffer();
            int iw = img.getWidth(), ih = img.getHeight();
            int rowPx = p.getRowStride() / p.getPixelStride();   // a linha pode ter sobra no fim
            if (raw == null || raw.getWidth() != rowPx || raw.getHeight() != ih) raw = Bitmap.createBitmap(rowPx, ih, Bitmap.Config.ARGB_8888);
            buf.rewind();
            raw.copyPixelsFromBuffer(buf);
            Bitmap out = rowPx == iw ? raw : Bitmap.createBitmap(raw, 0, 0, iw, ih);
            jpeg.reset();
            out.compress(Bitmap.CompressFormat.JPEG, quality, jpeg);
            if (out != raw) out.recycle();
            costMs = (costMs * 3 + (SystemClock.elapsedRealtime() - t0)) / 4;   // média do tempo de cada quadro
            byte[] j = jpeg.toByteArray();
            lastJpeg = j;
            FrameBridge.sendFrame(j);
        } catch (Exception ignored) {
        } finally {
            if (img != null) img.close();
        }
    }

    private void finish() {
        if (!ended) { ended = true; FrameBridge.control("ended"); }
        stopSelf();
    }

    @Override
    public void onTaskRemoved(Intent rootIntent) { finish(); super.onTaskRemoved(rootIntent); }

    @Override
    public void onDestroy() {
        running = false;
        if (!ended) { ended = true; FrameBridge.control("ended"); }
        try { if (display != null) display.release(); } catch (Exception ignored) { }
        try { if (reader != null) reader.close(); } catch (Exception ignored) { }
        try { if (projection != null) projection.stop(); } catch (Exception ignored) { }
        if (handler != null) handler.removeCallbacks(keepAlive);
        if (thread != null) thread.quitSafely();
        display = null; reader = null; projection = null; raw = null; lastJpeg = null;
        ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE);
        super.onDestroy();
    }

    private static Notification notification(Context ctx) {
        CallNotifier.ensureChannels(ctx);
        Intent open = new Intent(ctx, MainActivity.class).setFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_REORDER_TO_FRONT);
        PendingIntent openPi = PendingIntent.getActivity(ctx, 4301, open, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        PendingIntent stopPi = PendingIntent.getService(ctx, 4302, new Intent(ctx, ScreenCaptureService.class).setAction(ACTION_STOP),
            PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        return new NotificationCompat.Builder(ctx, CallNotifier.CHANNEL_ACTIVE)
            .setSmallIcon(R.drawable.ic_stat_vyron)
            .setColor(0xFFE0242F)
            .setContentTitle("Transmitindo a sua tela")
            .setContentText("Todos na sala veem o que aparece no celular. Cuidado com senhas e mensagens.")
            .setContentIntent(openPi)
            .addAction(0, "Parar", stopPi)
            .setOngoing(true)
            .setSilent(true)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .build();
    }

    /** v6.94: aviso da tela nativa (LiveScreen) — o mesmo texto; o "Parar" vai pelo CallActionReceiver. */
    static Notification liveNotification(Context ctx) {
        CallNotifier.ensureChannels(ctx);
        Intent open = new Intent(ctx, MainActivity.class).setFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_REORDER_TO_FRONT);
        PendingIntent openPi = PendingIntent.getActivity(ctx, 4203, open, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        PendingIntent stopPi = PendingIntent.getBroadcast(ctx, 4202, new Intent(ctx, CallActionReceiver.class).setAction(LiveScreen.ACTION_STOP),
            PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        return new NotificationCompat.Builder(ctx, CallNotifier.CHANNEL_ACTIVE)
            .setSmallIcon(R.drawable.ic_stat_vyron)
            .setColor(0xFFE0242F)
            .setContentTitle("Transmitindo a sua tela")
            .setContentText("Todos na sala veem o que aparece no celular. Cuidado com senhas e mensagens.")
            .setContentIntent(openPi)
            .addAction(0, "Parar", stopPi)
            .setOngoing(true)
            .setSilent(true)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .build();
    }
}
