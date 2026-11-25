package br.com.vyronbr.app;

import android.Manifest;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.ImageDecoder;
import android.graphics.Matrix;
import android.media.ExifInterface;
import android.os.Build;
import android.webkit.CookieManager;

import androidx.core.app.NotificationCompat;
import androidx.core.app.NotificationManagerCompat;
import androidx.core.content.ContextCompat;

import com.getcapacitor.CapConfig;
import com.getcapacitor.JSObject;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.Iterator;
import java.util.Locale;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.regex.Pattern;

/**
 * VYRON v7.54 — envio de fotos e arquivos pelo próprio Android (não pela página).
 *
 * Antes a página mandava a foto: se a tela apagasse ou a pessoa trocasse de app no meio, o WebView parava o envio (a
 * barrinha ficava na metade). Agora a página só passa os bytes para cá (em pedaços, como no salvar) e o Android envia:
 *  • continua com o app em segundo plano, com aviso "Enviando foto… 45%" (some quando termina);
 *  • a internet piscou: tenta de novo sozinho (até 5 vezes, esperando cada vez mais); não deu: fica "Não enviada" e a
 *    página mostra "tocar para tentar de novo" — o arquivo fica guardado no app até enviar ou cancelar (no máximo 2 dias);
 *  • fotos (inclusive HEIC do iPhone/Samsung, que o WebView não mostra) viram JPEG de até 2560 px, já de pé (orientação
 *    da câmera aplicada) e SEM os dados escondidos da foto (localização GPS, modelo do celular) — a não ser que a pessoa
 *    escolha "enviar original".
 *
 * Segurança: usa a mesma sessão do WebView (cookie HttpOnly do site, lido do CookieManager) e só envia para o próprio
 * servidor do app, nos dois endereços de envio de arquivo (canal e conversa). Nenhuma chave fica no app.
 */
final class NativeUpload {
    private NativeUpload() { }

    static final String CHANNEL = "envios";
    private static final Pattern PATH_OK = Pattern.compile("^/api/(channels/\\d{1,10}|social/dms/\\d{1,19})/files$");
    private static final Pattern FIELD_OK = Pattern.compile("^(expiresInMinutes|deleteAfter|comment|voiceMs|waveform|once)$");   // v7.63: mensagem de áudio gravada nas telas nativas
    private static final Pattern MIME_OK = Pattern.compile("^[A-Za-z0-9.+-]+/[A-Za-z0-9.+-]+$");
    static final long MAX_BYTES = 95L * 1024 * 1024;   // um pedido só (a Cloudflare recusa acima de 100 MB); maiores vão pela página em partes
    private static final int MAX_SIDE = 2560, TRIES = 5;
    private static final long KEEP_MS = 48L * 3600 * 1000;

    static final class Job {
        String id, path, name, mime, state = "staging", error = "";
        boolean prepare;
        JSONObject fields = new JSONObject();
        int pct, tries;
        long created = System.currentTimeMillis(), size;
        transient OutputStream out;

        JSONObject json() {
            JSONObject o = new JSONObject();
            try {
                o.put("id", id); o.put("path", path); o.put("name", name); o.put("mime", mime); o.put("state", state);
                o.put("error", error); o.put("prepare", prepare); o.put("fields", fields); o.put("created", created); o.put("size", size);
            } catch (Exception ignored) { }
            return o;
        }
        static Job of(JSONObject o) {
            Job j = new Job();
            j.id = o.optString("id"); j.path = o.optString("path"); j.name = o.optString("name"); j.mime = o.optString("mime");
            j.state = o.optString("state", "failed"); j.error = o.optString("error"); j.prepare = o.optBoolean("prepare");
            JSONObject f = o.optJSONObject("fields"); if (f != null) j.fields = f;
            j.created = o.optLong("created", System.currentTimeMillis()); j.size = o.optLong("size");
            return j;
        }
        JSObject event() {
            JSObject d = new JSObject();
            d.put("id", id); d.put("state", state); d.put("pct", pct); d.put("name", name); d.put("path", path);
            if (error != null && !error.isEmpty()) d.put("error", error);
            return d;
        }
    }

    private static final Map<String, Job> jobs = new ConcurrentHashMap<>();
    private static final ExecutorService worker = Executors.newSingleThreadExecutor(r -> new Thread(r, "vyron-envio"));
    private static volatile boolean restored;

    private static File root(Context c) { return new File(c.getApplicationContext().getFilesDir(), "vyup"); }
    private static File dataOf(Context c, String id) { return new File(root(c), id + ".bin"); }
    private static File metaOf(Context c, String id) { return new File(root(c), id + ".json"); }

    static boolean pathOk(String p) { return p != null && PATH_OK.matcher(p).matches(); }

    /** Começa a receber os bytes de um envio. fields = só os campos conhecidos do envio. */
    static Job create(Context c, String path, String name, String mime, long size, JSONObject fields, boolean prepare) throws Exception {
        if (!pathOk(path)) throw new IllegalArgumentException("Destino do envio inválido.");
        if (size < 0 || size > MAX_BYTES) throw new IllegalArgumentException("Arquivo grande demais para este envio.");
        Job j = new Job();
        j.id = UUID.randomUUID().toString();
        j.path = path; j.name = VyronNativePlugin.cleanName(name); j.size = size; j.prepare = prepare;
        j.mime = mime != null && MIME_OK.matcher(mime).matches() ? mime.toLowerCase(Locale.ROOT) : "application/octet-stream";
        if (fields != null) for (Iterator<String> it = fields.keys(); it.hasNext(); ) {
            String k = it.next(); String v = fields.optString(k, "");
            if (FIELD_OK.matcher(k).matches() && v.length() <= 400) j.fields.put(k, v);
        }
        //noinspection ResultOfMethodCallIgnored
        root(c).mkdirs();
        j.out = new FileOutputStream(dataOf(c, j.id));
        jobs.put(j.id, j);
        return j;
    }

    /** Envio a partir de um arquivo que já está no aparelho (ex.: veio do "Compartilhar" de outro app). */
    static Job fromFile(Context c, File src, String path, String name, String mime, JSONObject fields, boolean prepare) throws Exception {
        Job j = create(c, path, name, mime, src.length(), fields, prepare);
        try (InputStream in = new FileInputStream(src)) { copy(in, j.out); }
        return j;
    }

    /** v7.59: envio escolhido nas telas nativas (seletor de fotos/arquivos do Android): copia do outro app e já entra na fila. */
    static Job fromUri(Context c, android.net.Uri uri, String path, String name, String mime, long size, JSONObject fields, boolean prepare) throws Exception {
        Job j = create(c, path, name, mime, Math.max(0, size), fields, prepare);
        long n = 0;
        try (InputStream in = c.getContentResolver().openInputStream(uri)) {
            if (in == null) throw new IllegalStateException("O arquivo não abriu.");
            byte[] buf = new byte[256 * 1024]; int r;
            while ((r = in.read(buf)) > 0) { n += r; if (n > MAX_BYTES) throw new IllegalArgumentException("Arquivo grande demais para este envio."); j.out.write(buf, 0, r); }
        } catch (Exception e) { cancel(c, j.id); throw e; }
        j.size = n;
        go(c, j.id);
        return j;
    }

    /** v7.59: as telas nativas também acompanham os envios (a página recebe pelo plugin). */
    static final java.util.concurrent.CopyOnWriteArrayList<java.util.function.Consumer<JSObject>> listeners = new java.util.concurrent.CopyOnWriteArrayList<>();

    static void chunk(String id, byte[] bytes) throws Exception {
        Job j = jobs.get(id);
        if (j == null || j.out == null) throw new IllegalStateException("Envio não encontrado.");
        j.out.write(bytes);
    }

    static void go(Context c, String id) throws Exception {
        Job j = jobs.get(id);
        if (j == null) throw new IllegalStateException("Envio não encontrado.");
        if (j.out != null) { j.out.close(); j.out = null; }
        j.state = "queued"; j.error = ""; j.tries = 0; j.pct = 0;
        save(c, j);
        queue(c, j);
    }

    static void retry(Context c, String id) throws Exception {
        restore(c);
        Job j = jobs.get(id);
        if (j == null || !dataOf(c, id).exists()) throw new IllegalStateException("Esse envio não está mais guardado. Escolha o arquivo de novo.");
        if ("sending".equals(j.state) || "queued".equals(j.state) || "preparing".equals(j.state)) return;
        j.state = "queued"; j.error = ""; j.tries = 0; j.pct = 0;
        save(c, j);
        queue(c, j);
    }

    static void cancel(Context c, String id) {
        Job j = jobs.remove(id);
        if (j != null && j.out != null) try { j.out.close(); } catch (Exception ignored) { }
        if (j != null) j.state = "canceled";
        drop(c, id);
        notifyDone(c, id);
    }

    static JSONArray list(Context c) {
        restore(c);
        JSONArray a = new JSONArray();
        for (Job j : jobs.values()) if (!"staging".equals(j.state)) a.put(j.event());
        return a;
    }

    /** Abertura do app: envios que estavam na fila quando o app fechou continuam; os que falharam ficam para a pessoa tentar de novo. */
    static void restore(Context c) {
        if (restored) return;
        restored = true;
        File[] fs = root(c).listFiles();
        if (fs == null) return;
        long now = System.currentTimeMillis();
        for (File f : fs) {
            if (!f.getName().endsWith(".json")) continue;
            try {
                Job j = Job.of(new JSONObject(read(f)));
                if (j.id.isEmpty() || !dataOf(c, j.id).exists() || now - j.created > KEEP_MS || !pathOk(j.path)) { drop(c, j.id); continue; }
                if (jobs.containsKey(j.id)) continue;
                jobs.put(j.id, j);
                if (!"failed".equals(j.state)) { j.state = "queued"; queue(c, j); }
            } catch (Exception e) { //noinspection ResultOfMethodCallIgnored
                f.delete(); }
        }
        // sobras sem descrição (app fechou enquanto a página passava os bytes)
        fs = root(c).listFiles();
        if (fs != null) for (File f : fs) {
            String n = f.getName();
            if (n.endsWith(".bin") && !metaOf(c, n.substring(0, n.length() - 4)).exists() && !jobs.containsKey(n.substring(0, n.length() - 4)))
                //noinspection ResultOfMethodCallIgnored
                f.delete();
        }
    }

    private static void queue(Context ctx, Job j) {
        final Context c = ctx.getApplicationContext();
        emit(j);
        worker.execute(() -> run(c, j));
    }

    private static void run(Context c, Job j) {
        if (jobs.get(j.id) != j || "canceled".equals(j.state)) return;
        File data = dataOf(c, j.id);
        try {
            if (j.prepare && isPhoto(j.mime)) {
                j.state = "preparing"; emit(j);
                try { preparePhoto(c, j, data); } catch (Throwable e) { /* não deu para reduzir: vai o original */ }
                j.prepare = false; save(c, j);
            }
            while (true) {
                if (jobs.get(j.id) != j) return;
                j.state = "sending"; j.tries++; emit(j); progress(c, j);
                int code;
                String body;
                try {
                    String[] r = post(c, j, data);
                    code = Integer.parseInt(r[0]); body = r[1];
                } catch (Exception e) {
                    code = 0; body = "Sem conexão com o servidor.";
                }
                if (jobs.get(j.id) != j) return;
                if (code >= 200 && code < 300) {
                    j.state = "done"; j.pct = 100; emit(j);
                    jobs.remove(j.id); drop(c, j.id); notifyDone(c, j.id);
                    return;
                }
                boolean temporary = code == 0 || code >= 500 || code == 408 || code == 429;
                if (!temporary || j.tries >= TRIES) {
                    j.state = "failed"; j.error = message(code, body); save(c, j); emit(j); notifyFailed(c, j);
                    return;
                }
                j.state = "waiting"; j.error = "A conexão caiu. Tentando de novo…"; emit(j);
                Thread.sleep(Math.min(30000L, 2000L << (j.tries - 1)));
            }
        } catch (InterruptedException ie) {
            Thread.currentThread().interrupt();
        } catch (Throwable e) {
            j.state = "failed"; j.error = "Falha no envio: " + e.getMessage(); save(c, j); emit(j); notifyFailed(c, j);
        }
    }

    private static String message(int code, String body) {
        if (code == 0) return "Sem conexão com o servidor.";
        if (code == 401) return "Sua sessão terminou. Entre de novo e tente outra vez.";
        String t = body == null ? "" : body.trim();
        try { JSONObject o = new JSONObject(t); t = o.optString("error", o.optString("message", o.optString("title", ""))); } catch (Exception ignored) { }
        if (t.startsWith("\"") && t.endsWith("\"") && t.length() > 1) t = t.substring(1, t.length() - 1);
        if (t.isEmpty() || t.length() > 300 || t.startsWith("<")) t = "O servidor recusou o envio (" + code + ").";
        return t;
    }

    // ── envio (multipart, um pedido só, com progresso) ──
    private static String[] post(Context c, Job j, File data) throws Exception {
        String base = CallServer.origin(CapConfig.loadDefault(c).getServerUrl());
        if (base == null) throw new IllegalStateException("servidor");
        String cookie = CookieManager.getInstance().getCookie(base);
        if (cookie == null || cookie.isEmpty()) return new String[] { "401", "" };
        String b = "----vyron" + UUID.randomUUID().toString().replace("-", "");
        ByteArrayOutputStream head = new ByteArrayOutputStream();
        for (Iterator<String> it = j.fields.keys(); it.hasNext(); ) {
            String k = it.next(); String v = j.fields.optString(k, "");
            if (v.isEmpty()) continue;
            head.write(("--" + b + "\r\nContent-Disposition: form-data; name=\"" + k + "\"\r\n\r\n" + v + "\r\n").getBytes(StandardCharsets.UTF_8));
        }
        String fname = j.name.replace("\"", "_").replace("\r", "_").replace("\n", "_");
        head.write(("--" + b + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"" + fname + "\"\r\nContent-Type: " + j.mime + "\r\n\r\n").getBytes(StandardCharsets.UTF_8));
        byte[] h = head.toByteArray(), tail = ("\r\n--" + b + "--\r\n").getBytes(StandardCharsets.UTF_8);
        long total = h.length + data.length() + tail.length;
        HttpURLConnection con = (HttpURLConnection) new URL(base + j.path).openConnection();
        try {
            con.setRequestMethod("POST");
            con.setConnectTimeout(15000); con.setReadTimeout(120000);
            con.setDoOutput(true);
            con.setFixedLengthStreamingMode(total);
            con.setRequestProperty("Cookie", cookie);
            con.setRequestProperty("Origin", base);
            con.setRequestProperty("X-Vyron-Version", "android-app");
            con.setRequestProperty("Content-Type", "multipart/form-data; boundary=" + b);
            try (OutputStream o = con.getOutputStream(); InputStream in = new FileInputStream(data)) {
                o.write(h);
                byte[] buf = new byte[128 * 1024];
                long sent = 0, len = Math.max(1, data.length()); int n, last = -1; long lastAt = 0;
                while ((n = in.read(buf)) > 0) {
                    if (jobs.get(j.id) != j) throw new InterruptedException("cancelado");
                    o.write(buf, 0, n); sent += n;
                    int p = (int) Math.min(99, sent * 100 / len);
                    long now = System.currentTimeMillis();
                    if (p != last && now - lastAt > 250) { last = p; lastAt = now; j.pct = p; emit(j); progress(c, j); }
                }
                o.write(tail);
            }
            int code = con.getResponseCode();
            String body = "";
            try (InputStream in = code >= 400 ? con.getErrorStream() : con.getInputStream()) { if (in != null) body = readLimited(in, 8192); } catch (Exception ignored) { }
            return new String[] { String.valueOf(code), body };
        } finally { con.disconnect(); }
    }

    // ── foto: HEIC → JPEG, até 2560 px, de pé, sem dados escondidos (GPS) ──
    static boolean isPhoto(String mime) {
        return mime != null && (mime.equals("image/jpeg") || mime.equals("image/jpg") || mime.equals("image/png") || mime.equals("image/webp")
            || mime.equals("image/heic") || mime.equals("image/heif") || mime.equals("image/heic-sequence") || mime.equals("image/heif-sequence"));
    }

    private static void preparePhoto(Context c, Job j, File data) throws Exception {
        Bitmap bmp = decode(data);
        if (bmp == null) return;
        try {
            boolean png = j.mime.equals("image/png") && bmp.hasAlpha();   // PNG com transparência continua PNG (JPEG deixaria o fundo preto)
            File out = new File(root(c), j.id + ".tmp");
            try (OutputStream o = new FileOutputStream(out)) {
                if (!bmp.compress(png ? Bitmap.CompressFormat.PNG : Bitmap.CompressFormat.JPEG, 85, o)) throw new IllegalStateException("compress");
            }
            boolean heic = j.mime.startsWith("image/hei");
            // a foto já pequena e sem nada a esconder? (PNG sem GPS) — fica a menor das duas, mas a HEIC sempre vira JPEG
            if (!heic && png && out.length() >= data.length()) { //noinspection ResultOfMethodCallIgnored
                out.delete(); return; }
            if (!out.renameTo(data)) { copyFile(out, data); //noinspection ResultOfMethodCallIgnored
                out.delete(); }
            String base = j.name; int dot = base.lastIndexOf('.'); if (dot > 0) base = base.substring(0, dot);
            j.name = base + (png ? ".png" : ".jpg");
            j.mime = png ? "image/png" : "image/jpeg";
            j.size = data.length();
        } finally { bmp.recycle(); }
    }

    private static Bitmap decode(File f) throws Exception {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            // ImageDecoder lê HEIC/HEIF e já aplica a orientação da câmera
            return ImageDecoder.decodeBitmap(ImageDecoder.createSource(f), (dec, info, src) -> {
                int w = info.getSize().getWidth(), h = info.getSize().getHeight();
                float k = Math.min(1f, (float) MAX_SIDE / Math.max(1, Math.max(w, h)));
                if (k < 1f) dec.setTargetSize(Math.max(1, Math.round(w * k)), Math.max(1, Math.round(h * k)));
                dec.setAllocator(ImageDecoder.ALLOCATOR_SOFTWARE);
            });
        }
        BitmapFactory.Options o = new BitmapFactory.Options();
        o.inJustDecodeBounds = true;
        BitmapFactory.decodeFile(f.getPath(), o);
        if (o.outWidth <= 0 || o.outHeight <= 0) return null;
        int sample = 1;
        while (Math.max(o.outWidth, o.outHeight) / (sample * 2) >= MAX_SIDE) sample *= 2;
        o = new BitmapFactory.Options(); o.inSampleSize = sample;
        Bitmap b = BitmapFactory.decodeFile(f.getPath(), o);
        if (b == null) return null;
        Matrix m = new Matrix();
        float k = Math.min(1f, (float) MAX_SIDE / Math.max(b.getWidth(), b.getHeight()));
        if (k < 1f) m.postScale(k, k);
        try {
            switch (new ExifInterface(f.getPath()).getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL)) {
                case ExifInterface.ORIENTATION_ROTATE_90: m.postRotate(90); break;
                case ExifInterface.ORIENTATION_ROTATE_180: m.postRotate(180); break;
                case ExifInterface.ORIENTATION_ROTATE_270: m.postRotate(270); break;
                case ExifInterface.ORIENTATION_FLIP_HORIZONTAL: m.postScale(-1, 1); break;
                default: break;
            }
        } catch (Exception ignored) { }
        if (m.isIdentity()) return b;
        Bitmap r = Bitmap.createBitmap(b, 0, 0, b.getWidth(), b.getHeight(), m, true);
        if (r != b) b.recycle();
        return r;
    }

    // ── aviso "Enviando foto… 45%" ──
    private static boolean canNotify(Context c) {
        return Build.VERSION.SDK_INT < 33 || ContextCompat.checkSelfPermission(c, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED;
    }

    private static void channel(Context c) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return;
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        if (nm == null || nm.getNotificationChannel(CHANNEL) != null) return;
        NotificationChannel ch = new NotificationChannel(CHANNEL, "Envio de fotos e arquivos", NotificationManager.IMPORTANCE_LOW);
        ch.setDescription("Andamento das fotos e arquivos que você está enviando");
        ch.setShowBadge(false);
        nm.createNotificationChannel(ch);
    }

    private static PendingIntent openApp(Context c, String id) {
        Intent open = new Intent(c, MainActivity.class).setFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        return PendingIntent.getActivity(c, ("up" + id).hashCode(), open, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
    }

    private static String label(Job j) { return j.mime.startsWith("image/") ? "foto" : j.mime.startsWith("video/") ? "vídeo" : "arquivo"; }

    private static void progress(Context c, Job j) {
        if (MainActivity.isVisible() || !canNotify(c)) return;   // com o app aberto, a própria conversa mostra o andamento
        channel(c);
        Notification n = new NotificationCompat.Builder(c, CHANNEL)
            .setSmallIcon(R.drawable.ic_stat_vyron).setColor(0xFFE0242F)
            .setContentTitle("Enviando " + label(j) + "…")
            .setContentText(j.name)
            .setProgress(100, j.pct, j.pct <= 0)
            .setOngoing(true).setOnlyAlertOnce(true).setSilent(true)
            .setContentIntent(openApp(c, j.id))
            .setVisibility(NotificationCompat.VISIBILITY_PRIVATE)
            .setCategory(NotificationCompat.CATEGORY_PROGRESS)
            .build();
        try { NotificationManagerCompat.from(c).notify("vyup:" + j.id, 0, n); } catch (SecurityException ignored) { }
    }

    private static void notifyFailed(Context c, Job j) {
        if (!canNotify(c)) return;
        channel(c);
        Notification n = new NotificationCompat.Builder(c, CHANNEL)
            .setSmallIcon(R.drawable.ic_stat_vyron).setColor(0xFFE0242F)
            .setContentTitle("Não enviada: " + j.name)
            .setContentText("Toque para abrir o VYRON e tentar de novo.")
            .setStyle(new NotificationCompat.BigTextStyle().bigText(j.error + "\nToque para abrir o VYRON e tentar de novo."))
            .setAutoCancel(true).setContentIntent(openApp(c, j.id))
            .setVisibility(NotificationCompat.VISIBILITY_PRIVATE)
            .setCategory(NotificationCompat.CATEGORY_ERROR)
            .build();
        try { NotificationManagerCompat.from(c).notify("vyup:" + j.id, 0, n); } catch (SecurityException ignored) { }
    }

    private static void notifyDone(Context c, String id) {
        try { NotificationManagerCompat.from(c).cancel("vyup:" + id, 0); } catch (Exception ignored) { }
    }

    // ── utilidades ──
    private static void emit(Job j) {
        JSObject ev = j.event();
        VyronNativePlugin.emit("upload", ev, false);
        for (java.util.function.Consumer<JSObject> l : listeners) { try { l.accept(ev); } catch (Exception ignored) { } }
    }

    private static void save(Context c, Job j) {
        try (OutputStream o = new FileOutputStream(metaOf(c, j.id))) { o.write(j.json().toString().getBytes(StandardCharsets.UTF_8)); } catch (Exception ignored) { }
    }

    private static void drop(Context c, String id) {
        if (id == null || id.isEmpty()) return;
        //noinspection ResultOfMethodCallIgnored
        dataOf(c, id).delete();
        //noinspection ResultOfMethodCallIgnored
        metaOf(c, id).delete();
        //noinspection ResultOfMethodCallIgnored
        new File(root(c), id + ".tmp").delete();
    }

    private static String read(File f) throws Exception {
        try (InputStream in = new FileInputStream(f)) { return readLimited(in, 64 * 1024); }
    }

    private static String readLimited(InputStream in, int max) throws Exception {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        byte[] buf = new byte[4096]; int n;
        while ((n = in.read(buf)) > 0 && out.size() < max) out.write(buf, 0, Math.min(n, max - out.size()));
        return out.toString("UTF-8");
    }

    static void copy(InputStream in, OutputStream out) throws Exception {
        byte[] buf = new byte[256 * 1024]; int n;
        while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
    }

    private static void copyFile(File a, File b) throws Exception {
        try (InputStream in = new FileInputStream(a); OutputStream out = new FileOutputStream(b)) { copy(in, out); }
    }
}
