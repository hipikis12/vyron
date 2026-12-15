package br.com.vyronbr.app;

import android.app.Activity;
import android.content.ContentResolver;
import android.content.Context;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.widget.Toast;

import com.getcapacitor.JSObject;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.UUID;

/**
 * VYRON v7.54 — o VYRON aparece no "Compartilhar" do Android (fotos, vídeos, arquivos, links e texto de outros apps).
 *
 * Esta tela não mostra nada: copia o que veio para dentro do app (a permissão de leitura que o outro app deu vale só
 * agora), abre o VYRON e a página mostra "Enviar para…" (conversas, amigos, canais). Nada é enviado antes de a pessoa
 * escolher o destino e tocar em Enviar. Se nada for escolhido, os arquivos copiados são apagados (no máximo em 1 dia).
 *
 * Segurança: só aceita endereços content:// de OUTROS apps — file:// e content:// do próprio VYRON são recusados (um app
 * malicioso não consegue fazer o VYRON enviar arquivos internos dele).
 */
public class ShareActivity extends Activity {
    static final String ACTION_SHARE = "br.com.vyronbr.app.SHARE";
    static final String EXTRA_SHORTCUT = "android.intent.extra.shortcut.ID";   // Intent.EXTRA_SHORTCUT_ID (Android 10+)
    private static final int MAX_FILES = 10;
    private static final long MAX_BYTES = 520L * 1024 * 1024;
    private static final long KEEP_MS = 24L * 3600 * 1000;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        final Intent in = getIntent();
        final Context app = getApplicationContext();
        final List<Uri> uris = uris(in);
        if (!uris.isEmpty()) Toast.makeText(this, "Preparando para enviar pelo VYRON…", Toast.LENGTH_SHORT).show();
        new Thread(() -> {
            String err = null;
            try { err = take(app, in, uris); } catch (Throwable e) { err = "Não deu para receber o que foi compartilhado."; }
            final String msg = err;
            runOnUiThread(() -> {
                if (msg != null) Toast.makeText(app, msg, Toast.LENGTH_LONG).show();
                try {
                    startActivity(new Intent(app, MainActivity.class).setAction(ACTION_SHARE)
                        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP));
                } catch (Exception ignored) { }
                finish();
            });
        }, "vyron-share").start();
    }

    @SuppressWarnings("deprecation")
    private static List<Uri> uris(Intent in) {
        List<Uri> out = new ArrayList<>();
        if (in == null) return out;
        try {
            if (Intent.ACTION_SEND.equals(in.getAction())) {
                Uri u = in.getParcelableExtra(Intent.EXTRA_STREAM);
                if (u != null) out.add(u);
            } else if (Intent.ACTION_SEND_MULTIPLE.equals(in.getAction())) {
                ArrayList<Uri> list = in.getParcelableArrayListExtra(Intent.EXTRA_STREAM);
                if (list != null) for (Uri u : list) if (u != null) out.add(u);
            }
        } catch (Exception ignored) { }
        return out;
    }

    /** Copia tudo para a caixa de entrada do compartilhar. Devolve um aviso (algo ficou de fora) ou null. */
    private static String take(Context c, Intent in, List<Uri> uris) throws Exception {
        File dir = dir(c);
        //noinspection ResultOfMethodCallIgnored
        dir.mkdirs();
        clear(c);
        ContentResolver cr = c.getContentResolver();
        JSONArray items = new JSONArray();
        int skipped = 0;
        for (Uri u : uris) {
            if (items.length() >= MAX_FILES) { skipped++; continue; }
            if (!safe(c, u)) { skipped++; continue; }
            String name = "arquivo", mime = cr.getType(u);
            long size = -1;
            try (Cursor q = cr.query(u, new String[] { OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE }, null, null, null)) {
                if (q != null && q.moveToFirst()) {
                    int ni = q.getColumnIndex(OpenableColumns.DISPLAY_NAME), si = q.getColumnIndex(OpenableColumns.SIZE);
                    if (ni >= 0 && !q.isNull(ni)) name = q.getString(ni);
                    if (si >= 0 && !q.isNull(si)) size = q.getLong(si);
                }
            } catch (Exception ignored) { }
            if (size > MAX_BYTES) { skipped++; continue; }
            if (mime == null || mime.isEmpty()) mime = guess(name);
            String key = UUID.randomUUID().toString();
            File f = new File(dir, key + ".bin");
            long n = 0;
            try (InputStream s = cr.openInputStream(u); OutputStream o = new FileOutputStream(f)) {
                if (s == null) throw new IllegalStateException("vazio");
                byte[] buf = new byte[256 * 1024]; int r;
                while ((r = s.read(buf)) > 0) { n += r; if (n > MAX_BYTES) throw new IllegalStateException("grande"); o.write(buf, 0, r); }
            } catch (Exception e) {
                //noinspection ResultOfMethodCallIgnored
                f.delete(); skipped++; continue;
            }
            JSONObject it = new JSONObject();
            it.put("key", key); it.put("name", VyronNativePlugin.cleanName(name)); it.put("mime", mime.toLowerCase(Locale.ROOT)); it.put("size", n);
            items.put(it);
        }
        JSONObject inbox = new JSONObject();
        inbox.put("items", items);
        String text = in == null ? null : in.getStringExtra(Intent.EXTRA_TEXT);
        String subject = in == null ? null : in.getStringExtra(Intent.EXTRA_SUBJECT);
        if (text != null) inbox.put("text", text.length() > 4000 ? text.substring(0, 4000) : text);
        if (subject != null && subject.length() <= 300) inbox.put("subject", subject);
        String target = in == null ? null : in.getStringExtra(EXTRA_SHORTCUT);
        if (target != null && target.matches("^(d:\\d{1,19}|c:\\d{1,10}:\\d{1,10})$")) inbox.put("target", target);
        inbox.put("at", System.currentTimeMillis());
        if (items.length() == 0 && text == null) return skipped > 0 ? "Esse conteúdo não pode ser enviado pelo VYRON." : null;
        try (OutputStream o = new FileOutputStream(new File(dir, "inbox.json"))) { o.write(inbox.toString().getBytes(StandardCharsets.UTF_8)); }
        return skipped > 0 ? skipped + " item(ns) ficaram de fora (limite de " + MAX_FILES + " por vez ou arquivo grande demais)." : null;
    }

    private static boolean safe(Context c, Uri u) {
        if (u == null || !ContentResolver.SCHEME_CONTENT.equals(u.getScheme())) return false;   // nada de file://
        String auth = u.getAuthority();
        return auth != null && !auth.startsWith(c.getPackageName());   // nada que aponte para dentro do próprio VYRON
    }

    private static String guess(String name) {
        String n = name == null ? "" : name.toLowerCase(Locale.ROOT);
        if (n.endsWith(".jpg") || n.endsWith(".jpeg")) return "image/jpeg";
        if (n.endsWith(".png")) return "image/png";
        if (n.endsWith(".heic")) return "image/heic";
        if (n.endsWith(".mp4")) return "video/mp4";
        if (n.endsWith(".pdf")) return "application/pdf";
        return "application/octet-stream";
    }

    static File dir(Context c) { return new File(c.getApplicationContext().getFilesDir(), "vyshare"); }

    /** O que chegou e ainda não foi enviado nem descartado (ou null). Mais de 1 dia: descarta. */
    static JSObject peek(Context c) {
        File f = new File(dir(c), "inbox.json");
        if (!f.exists()) return null;
        try (InputStream in = new FileInputStream(f)) {
            byte[] b = new byte[(int) Math.min(f.length(), 256 * 1024)];
            int n = 0, r; while (n < b.length && (r = in.read(b, n, b.length - n)) > 0) n += r;
            JSObject o = new JSObject(new String(b, 0, n, StandardCharsets.UTF_8));
            if (System.currentTimeMillis() - o.optLong("at", 0) > KEEP_MS) { clear(c); return null; }
            return o;
        } catch (Exception e) { clear(c); return null; }
    }

    static File fileOf(Context c, String key) {
        if (key == null || !key.matches("^[a-f0-9-]{36}$")) return null;
        File f = new File(dir(c), key + ".bin");
        return f.exists() ? f : null;
    }

    static void clear(Context c) {
        File[] fs = dir(c).listFiles();
        if (fs != null) for (File f : fs) //noinspection ResultOfMethodCallIgnored
            f.delete();
    }

    static boolean isShare(Intent i) { return i != null && ACTION_SHARE.equals(i.getAction()); }
}
