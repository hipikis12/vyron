package br.com.vyronbr.app;

import android.content.Intent;
import android.os.Build;
import android.os.Bundle;
import android.view.View;
import android.view.WindowManager;
import android.webkit.WebSettings;
import android.webkit.WebView;

import androidx.core.graphics.Insets;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowInsetsCompat;

import com.getcapacitor.BridgeActivity;
import com.getcapacitor.JSObject;

/**
 * VYRON v6.81 — app Android. É a casca do Capacitor abrindo a versão web do servidor (server.url no
 * capacitor.config.json). Nenhuma chave nem segredo fica aqui: tudo que é secreto continua só no servidor.
 * Copiado para android/app/src/main/java/br/com/vyronbr/app/ pelo scripts/patch-android.mjs.
 * v6.82: canais de aviso. v6.83: chamada recebida — abre por cima da tela bloqueada e repassa Atender para a página.
 */
public class MainActivity extends BridgeActivity {
    private static volatile boolean visible;
    private static volatile MainActivity current;
    private AppLock lock;

    /** v6.90: bloqueio do app (o plugin liga/desliga e consulta) */
    static AppLock lock() { MainActivity m = current; return m == null ? null : m.lock; }

    /** A tela do VYRON está na frente? (aí a própria página toca a chamada e não precisa do aviso do Android) */
    static boolean isVisible() { return visible; }

    @Override
    public void onCreate(Bundle savedInstanceState) {
        registerPlugin(VyronNativePlugin.class);   // anexos, avisos, sala em segundo plano (antes do super.onCreate)
        super.onCreate(savedInstanceState);
        CallNotifier.ensureChannels(this);

        WebView web = getBridge().getWebView();
        WebSettings s = web.getSettings();
        // toque de chamada recebida e a voz da sala tocam sem precisar tocar na tela antes
        s.setMediaPlaybackRequiresUserGesture(false);
        // a página vem só do servidor (https): nada de abrir arquivos do aparelho por file:// nem localização
        s.setAllowFileAccess(false);
        s.setGeolocationEnabled(false);
        // v6.85: com o VYRON em segundo plano (transmitindo outro app, tela desligada na sala) o WebView continua com
        // prioridade alta — sem isso o Android rebaixava a página e a transmissão/voz engasgava
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) web.setRendererPriorityPolicy(WebView.RENDERER_PRIORITY_IMPORTANT, false);

        // Teclado: com a tela de ponta a ponta (Android 15+) a janela não encolhe sozinha quando o teclado abre.
        // A área do app sobe só o que o teclado cobre além da barra de navegação (as barras do sistema ficam com o
        // Capacitor/SystemBars). Os recuos seguem adiante sem consumir, para o Capacitor também receber.
        View content = findViewById(android.R.id.content);
        ViewCompat.setOnApplyWindowInsetsListener(content, (v, insets) -> {
            Insets ime = insets.getInsets(WindowInsetsCompat.Type.ime());
            Insets nav = insets.getInsets(WindowInsetsCompat.Type.navigationBars());
            int bottom = Math.max(0, ime.bottom - nav.bottom);
            if (v.getPaddingBottom() != bottom) v.setPadding(v.getPaddingLeft(), v.getPaddingTop(), v.getPaddingRight(), bottom);
            return insets;
        });

        // v6.90: bloqueio com digital/senha do celular (se ligado, cobre tudo antes do primeiro quadro)
        current = this;
        lock = new AppLock(this);
        lock.onCreate();

        handleCallIntent(getIntent());
    }

    @Override
    public void onStop() { if (lock != null) lock.onStop(); super.onStop(); }

    @Override
    public void onDestroy() { if (current == this) current = null; super.onDestroy(); }

    @Override
    public void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        handleCallIntent(intent);
    }

    @Override
    public void onResume() { super.onResume(); visible = true; appState(true); if (lock != null) lock.onResume(); }

    @Override
    public void onPause() { visible = false; appState(false); super.onPause(); }

    private static void appState(boolean fg) { JSObject d = new JSObject(); d.put("foreground", fg); VyronNativePlugin.emit("appState", d, false); }

    /** Tocou no aviso de chamada (tela cheia ou o aviso) ou em Atender. */
    private void handleCallIntent(Intent i) {
        if (i == null) return;
        String a = i.getAction();
        if (AppAlerts.ACTION_OPEN.equals(a)) {   // v6.86: tocou num aviso do próprio app → a página abre o lugar certo
            try {
                JSObject d = new JSObject(i.getStringExtra("data") == null ? "{}" : i.getStringExtra("data"));
                lock.runWhenUnlocked(() -> VyronNativePlugin.emit("notifAction", d, true));   // v6.90: só depois do desbloqueio
            } catch (Exception ignored) { }
            setIntent(new Intent(this, MainActivity.class));
            return;
        }
        boolean ring = CallNotifier.ACTION_RING.equals(a), answer = CallNotifier.ACTION_ANSWER.equals(a);
        if (!ring && !answer) return;
        long conv = i.getLongExtra("conversationId", 0);
        showOnLockScreen(true);
        if (answer) CallNotifier.cancel(this, conv);   // no "ring" o toque continua até a página mostrar a chamada
        JSObject d = new JSObject();
        d.put("action", answer ? "answer" : "ring");
        d.put("conversationId", conv);
        d.put("fromUserId", i.getStringExtra("fromUserId"));
        d.put("fromName", i.getStringExtra("fromName"));
        // guarda até a página terminar de abrir; v6.90: com o app bloqueado, só depois do desbloqueio (ninguém atende sem você)
        lock.runWhenUnlocked(() -> VyronNativePlugin.emit("callAction", d, true));
        setIntent(new Intent(this, MainActivity.class));   // girar a tela não repete a chamada
    }

    /** Aparecer por cima da tela bloqueada só durante a chamada (a página desliga no fim). */
    @SuppressWarnings("deprecation")
    void showOnLockScreen(boolean on) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1) {
            setShowWhenLocked(on);
            setTurnScreenOn(on);
        } else {
            int f = WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED | WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON;
            if (on) getWindow().addFlags(f); else getWindow().clearFlags(f);
        }
    }
}
