package br.com.vyronbr.app;

import android.content.Context;
import android.content.pm.PackageInfo;
import android.os.Build;

import com.getcapacitor.CapConfig;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.io.FileOutputStream;
import java.io.OutputStream;
import java.io.PrintWriter;
import java.io.StringWriter;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;

/**
 * VYRON v7.52 — erro que FECHA o app (Java/Kotlin) vai para o painel do VYRON (/admin › ⚠️ Erros, origem "app", área
 * "android") na próxima abertura: o detalhe técnico, a versão do app, o aparelho e o Android. Nada de mensagens nem dados
 * pessoais. Antes só dava para ver pelo aviso do próprio celular (print do "fechado forçadamente").
 */
final class CrashLog {
    private CrashLog() { }
    private static final String FILE = "vyron-crash.txt";
    private static volatile boolean installed;

    static void install(Context ctx) {
        if (installed) return;
        installed = true;
        final Context app = ctx.getApplicationContext();
        final Thread.UncaughtExceptionHandler prev = Thread.getDefaultUncaughtExceptionHandler();
        Thread.setDefaultUncaughtExceptionHandler((t, e) -> {
            try { if (NatPrefs.getInNative()) NatPrefs.crashed(app); } catch (Throwable ignored) { }   // v7.59: 2 fechamentos nas telas nativas → volta para a página
            try {
                StringWriter sw = new StringWriter();
                e.printStackTrace(new PrintWriter(sw));
                String stack = sw.toString();
                if (stack.length() > 12000) stack = stack.substring(0, 12000);
                String first = String.valueOf(e);
                Throwable root = e; while (root.getCause() != null && root.getCause() != root) root = root.getCause();
                if (root != e) first = String.valueOf(root);
                if (first.length() > 400) first = first.substring(0, 400);
                JSONObject r = new JSONObject();
                r.put("source", "app"); r.put("kind", "crash"); r.put("area", "android: " + t.getName() + (NatPrefs.getInNative() ? " (telas nativas)" : ""));
                r.put("message", "O app Android fechou: " + first); r.put("stack", stack);
                r.put("version", "android " + version(app));
                r.put("os", "Android " + Build.VERSION.RELEASE + " (API " + Build.VERSION.SDK_INT + ") • " + Build.MANUFACTURER + " " + Build.MODEL);
                r.put("context", "processo " + android.os.Process.myPid());
                try (OutputStream o = new FileOutputStream(new File(app.getFilesDir(), FILE))) { o.write(r.toString().getBytes(StandardCharsets.UTF_8)); }
            } catch (Throwable ignored) { }
            if (prev != null) prev.uncaughtException(t, e);
        });
    }

    static String version(Context c) {
        try { PackageInfo i = c.getPackageManager().getPackageInfo(c.getPackageName(), 0); return i.versionName; } catch (Exception e) { return "?"; }
    }

    /** Manda o erro guardado da última vez (e apaga). Sem internet: tenta de novo na próxima abertura. */
    static void sendPending(Context ctx) {
        final Context app = ctx.getApplicationContext();
        final File f = new File(app.getFilesDir(), FILE);
        if (!f.exists()) return;
        new Thread(() -> {
            HttpURLConnection c = null;
            try {
                String body;
                try (java.io.FileInputStream in = new java.io.FileInputStream(f); java.io.ByteArrayOutputStream out = new java.io.ByteArrayOutputStream()) {
                    byte[] buf = new byte[8192]; int n;
                    while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
                    body = out.toString("UTF-8");
                }
                JSONObject batch = new JSONObject();
                batch.put("reports", new JSONArray().put(new JSONObject(body)));
                String origin = CallServer.origin(CapConfig.loadDefault(app).getServerUrl());
                if (origin == null) return;
                c = (HttpURLConnection) new URL(origin + "/api/diagnostics/errors").openConnection();
                c.setRequestMethod("POST");
                c.setConnectTimeout(8000); c.setReadTimeout(8000);
                c.setDoOutput(true);
                c.setRequestProperty("Content-Type", "application/json");
                c.setRequestProperty("X-Vyron-Version", "android-app");
                byte[] b = batch.toString().getBytes(StandardCharsets.UTF_8);
                try (OutputStream o = c.getOutputStream()) { o.write(b); }
                int code = c.getResponseCode();
                if (code >= 200 && code < 300 || code == 400 || code == 413) f.delete();   // entregue (ou recusado de vez)
            } catch (Exception ignored) {
            } finally { if (c != null) c.disconnect(); }
        }, "vyron-crash").start();
    }
}
