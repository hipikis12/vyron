package br.com.vyronbr.app;

import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.util.Base64;
import android.webkit.WebView;

import androidx.webkit.JavaScriptReplyProxy;
import androidx.webkit.WebViewCompat;
import androidx.webkit.WebViewFeature;

import java.util.Collections;

/**
 * VYRON v6.84 — canal dos quadros da tela do celular até a página.
 *
 * O WebView do Android não tem getDisplayMedia. O ScreenCaptureService captura a tela (MediaProjection) e manda cada
 * quadro em JPEG por aqui; a página desenha num canvas e transmite com canvas.captureStream() (LiveKit ou Tencent, igual
 * ao PC). O objeto "VyronScreen" só existe nas páginas do servidor do VYRON (mesma origem do server.url) e no quadro
 * principal — outro site ou um iframe não recebe nada. Um quadro por vez: o próximo só sai quando a página responde "ack"
 * (sem fila de atraso quando o celular ou a página não dão conta).
 */
final class FrameBridge {
    private static volatile JavaScriptReplyProxy proxy;
    private static volatile long waitingSince;   // 0 = pode mandar
    private static final Handler MAIN = new Handler(Looper.getMainLooper());
    private FrameBridge() { }

    static void attach(WebView web, String origin) {
        if (origin == null || !origin.startsWith("https://")) return;
        if (!WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_LISTENER)) return;
        try {
            WebViewCompat.addWebMessageListener(web, "VyronScreen", Collections.singleton(origin), (view, message, sourceOrigin, isMainFrame, replyProxy) -> {
                if (!isMainFrame) return;
                String d = message.getData();
                if ("hello".equals(d)) { proxy = replyProxy; waitingSince = 0; }
                else if ("ack".equals(d)) waitingSince = 0;
            });
        } catch (Exception ignored) { }
    }

    /** Pode mandar o próximo quadro? (a página respondeu, ou ficou 1 s sem responder — página recarregou) */
    static boolean ready() {
        long w = waitingSince;
        return proxy != null && (w == 0 || SystemClock.elapsedRealtime() - w > 1000);
    }

    static void sendFrame(byte[] jpeg) {
        waitingSince = SystemClock.elapsedRealtime();
        MAIN.post(() -> {
            JavaScriptReplyProxy p = proxy;
            if (p == null) { waitingSince = 0; return; }
            try {
                if (WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_ARRAY_BUFFER)) p.postMessage(jpeg);
                else p.postMessage("f:" + Base64.encodeToString(jpeg, Base64.NO_WRAP));   // WebView antigo: texto
            } catch (Exception e) { waitingSince = 0; }
        });
    }

    /** Avisos para a página: "started:LxA", "ended", "error:..." */
    static void control(String msg) {
        MAIN.post(() -> {
            JavaScriptReplyProxy p = proxy;
            if (p != null) try { p.postMessage("c:" + msg); } catch (Exception ignored) { }
        });
    }
}
