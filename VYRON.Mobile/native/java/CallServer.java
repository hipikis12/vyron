package br.com.vyronbr.app;

import android.content.Context;
import android.webkit.CookieManager;

import com.getcapacitor.CapConfig;

import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;

/**
 * VYRON v7.42 — fala com a central de chamadas do servidor SEM abrir o app (app fechado, tela bloqueada):
 *  • "tocando no celular" assim que o aviso de chamada aparece (quem liga vê que tocou);
 *  • Recusar no aviso vale na hora (antes, com o app fechado, a recusa se perdia e o outro lado ficava chamando).
 * Usa a mesma sessão do WebView (cookie HttpOnly do próprio site) — nenhuma chave nem senha fica no app.
 */
final class CallServer {
    private CallServer() { }

    static void ringing(Context ctx, String callId) { post(ctx, callId, "ringing"); }
    static void decline(Context ctx, String callId) { post(ctx, callId, "decline"); }

    private static void post(Context ctx, String callId, String action) {
        if (callId == null || !callId.matches("[a-f0-9]{8,32}")) return;   // chamada de teste ("test-…") ou vazia
        final Context app = ctx.getApplicationContext();
        new Thread(() -> {
            HttpURLConnection c = null;
            try {
                String base = CapConfig.loadDefault(app).getServerUrl();
                if (base == null || !base.startsWith("https://")) return;
                while (base.endsWith("/")) base = base.substring(0, base.length() - 1);
                String cookie = CookieManager.getInstance().getCookie(base);
                if (cookie == null || cookie.isEmpty()) return;   // nunca entrou neste aparelho
                c = (HttpURLConnection) new URL(base + "/api/calls/" + callId + "/" + action).openConnection();
                c.setRequestMethod("POST");
                c.setConnectTimeout(8000); c.setReadTimeout(8000);
                c.setDoOutput(true);
                c.setRequestProperty("Cookie", cookie);
                c.setRequestProperty("Origin", base);   // o servidor só aceita a sessão de uma página do próprio site
                c.setRequestProperty("X-Vyron-Version", "android-" + BuildConfig.VERSION_NAME);
                c.setRequestProperty("Content-Type", "application/json");
                byte[] body = "{\"device\":\"android\"}".getBytes(StandardCharsets.UTF_8);
                try (OutputStream o = c.getOutputStream()) { o.write(body); }
                c.getResponseCode();
            } catch (Exception ignored) {
            } finally { if (c != null) c.disconnect(); }
        }, "vyron-call").start();
    }
}
