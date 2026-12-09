package br.com.vyronbr.app;

import android.app.PictureInPictureParams;
import android.content.Intent;
import android.content.res.Configuration;
import android.os.Build;
import android.util.Rational;
import android.os.Bundle;
import android.view.View;
import android.view.WindowManager;
import android.webkit.WebSettings;
import android.webkit.WebView;

import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;

import androidx.activity.EdgeToEdge;
import androidx.activity.SystemBarStyle;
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
 * v7.24: ponta a ponta em todas as versões (EdgeToEdge.enable) e janelinha (picture-in-picture) quando a página pede.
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
        CrashLog.install(this);   // v7.52: erro que fechar o app vai para o painel (/admin › Erros) na próxima abertura
        registerPlugin(VyronNativePlugin.class);   // anexos, avisos, sala em segundo plano (antes do super.onCreate)
        super.onCreate(savedInstanceState);
        // v7.28: de ponta a ponta SÓ DEPOIS do super.onCreate. O BridgeActivity troca o tema de abertura pelo
        // AppTheme.NoActionBar dentro do super.onCreate; mexer na janela antes (EdgeToEdge.enable/getWindow() montam a
        // DecorView) prendia a janela no tema de abertura — e aparecia uma barra de título nativa "VYRON" com a imagem
        // da abertura de fundo (a faixa com os dois "V" embaixo do relógio, v7.24–v7.27).
        // Barras do sistema transparentes com ícones claros; a faixa embaixo delas fica com a cor do app.
        EdgeToEdge.enable(this, SystemBarStyle.dark(Color.TRANSPARENT), SystemBarStyle.dark(Color.TRANSPARENT));
        getWindow().setBackgroundDrawable(new ColorDrawable(0xFF0A0B0E));
        CallNotifier.ensureChannels(this);

        WebView web = getBridge().getWebView();
        // v7.84: o WebView do Android mostra um quadro CINZA (com um ícone de "play") enquanto um vídeo ainda não tem imagem —
        // era o "tranco cinza" quando a transmissão trocava de resolução. Agora fica transparente (o fundo do bloco é preto).
        // Continua sendo o cliente do Capacitor (permissões de câmera/microfone, escolher arquivo…), só com esse quadro trocado.
        try {
            com.getcapacitor.BridgeWebChromeClient chrome = new com.getcapacitor.BridgeWebChromeClient(getBridge()) {
                @Override public android.graphics.Bitmap getDefaultVideoPoster() {
                    return android.graphics.Bitmap.createBitmap(1, 1, android.graphics.Bitmap.Config.ARGB_8888);
                }
            };
            try { getBridge().getClass().getMethod("setWebChromeClient", com.getcapacitor.BridgeWebChromeClient.class).invoke(getBridge(), chrome); }
            catch (NoSuchMethodException e) { web.setWebChromeClient(chrome); }
        } catch (Throwable ignored) { }
        WebSettings s = web.getSettings();
        // toque de chamada recebida e a voz da sala tocam sem precisar tocar na tela antes
        s.setMediaPlaybackRequiresUserGesture(false);
        // a página vem só do servidor (https): nada de abrir arquivos do aparelho por file:// nem localização
        s.setAllowFileAccess(false);
        s.setGeolocationEnabled(false);
        // v6.85: com o VYRON em segundo plano (transmitindo outro app, tela desligada na sala) o WebView continua com
        // prioridade alta — sem isso o Android rebaixava a página e a transmissão/voz engasgava
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) web.setRendererPriorityPolicy(WebView.RENDERER_PRIORITY_IMPORTANT, false);

        // v7.26: os recuos das barras do sistema ficam TODOS aqui (um lugar só). Antes o Capacitor (SystemBars) e a página
        // (env(safe-area-inset-top)) somavam o recuo de cima duas vezes em alguns celulares — a faixa grande no topo.
        // Agora: a área do app começa logo abaixo da barra de status e termina acima da barra de navegação (ou do teclado),
        // e a página recebe recuo 0 (não soma de novo). capacitor.config.json: SystemBars.insetsHandling = "disable".
        View content = findViewById(android.R.id.content);
        content.setBackgroundColor(0xFF0A0B0E);
        ViewCompat.setOnApplyWindowInsetsListener(content, (v, insets) -> {
            Insets bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() | WindowInsetsCompat.Type.displayCutout());
            Insets ime = insets.getInsets(WindowInsetsCompat.Type.ime());
            int bottom = Math.max(bars.bottom, ime.bottom);   // teclado aberto: a área sobe só até o teclado
            if (v.getPaddingLeft() != bars.left || v.getPaddingTop() != bars.top || v.getPaddingRight() != bars.right || v.getPaddingBottom() != bottom)
                v.setPadding(bars.left, bars.top, bars.right, bottom);
            return new WindowInsetsCompat.Builder(insets)
                .setInsets(WindowInsetsCompat.Type.systemBars() | WindowInsetsCompat.Type.displayCutout(), Insets.NONE)
                .setInsets(WindowInsetsCompat.Type.ime(), Insets.NONE)
                .build();
        });

        // v6.90: bloqueio com digital/senha do celular (se ligado, cobre tudo antes do primeiro quadro)
        current = this;
        lock = new AppLock(this);
        lock.onCreate();

        // v7.44: autorizações do Android (1ª abertura e depois de cada atualização, só se faltar algo) — não na hora de atender
        Intent first = getIntent();
        boolean callIntent = first != null && (CallNotifier.ACTION_ANSWER.equals(first.getAction()) || CallNotifier.ACTION_RING.equals(first.getAction()));
        // v7.59: telas nativas (login, servidores, canais e chat) por cima da página, que continua viva por baixo.
        // Chamada, "Compartilhar", aviso de conversa e pedido da própria tela nativa abrem a página (não as telas nativas).
        String fa = first == null ? null : first.getAction();
        boolean opensWeb = callIntent || ShareActivity.isShare(first) || ACTION_NAVIGATE.equals(fa) || (AppAlerts.ACTION_OPEN.equals(fa) && nativeTarget(first) == null)
            || pushKind(first, "voice", "call");   // v7.60: tocou no aviso (Firebase) de sala de voz/chamada → a página
        if (!opensWeb && savedInstanceState == null && NatPrefs.on(this) && !AppAlerts.ACTION_OPEN.equals(fa) && nativeTarget(first) == null) {
            try { HomeActivity.Companion.open(this, 0, 0); } catch (Exception ignored) { }
        }
        handleCallIntent(getIntent());
        CrashLog.sendPending(this);   // v7.52
        if (!callIntent && savedInstanceState == null && PermissionsActivity.needed(this)) {
            try { startActivity(new Intent(this, PermissionsActivity.class)); } catch (Exception ignored) { }
        }
    }

    @Override
    public void onStart() { super.onStart(); if (lock != null) lock.onStart(); }

    @Override
    public void onStop() { if (lock != null) lock.onStop(); super.onStop(); }

    @Override
    public void onDestroy() { if (current == this) current = null; super.onDestroy(); }

    @Override
    public void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        // v7.52: o Capacitor chama onNewIntent(getIntent()) DENTRO do super.onCreate (BridgeActivity.load), antes do
        // bloqueio do app existir — com o app fechado, "Atender" na tela bloqueada fechava o app (NullPointerException em
        // lock). Ainda abrindo: o fim do onCreate trata esse mesmo pedido, uma vez só.
        if (lock == null) return;
        handleCallIntent(intent);
    }

    @Override
    public void onResume() { super.onResume(); visible = true; appState(true); if (lock != null) lock.onResume(); }

    @Override
    public void onPause() { visible = false; appState(false); super.onPause(); }

    // ── v7.24: janelinha (picture-in-picture) ──
    // A página liga quando há vídeo para assistir (tela de alguém na sala, chamada de vídeo) e desliga quando não há.
    // Ligada: ao sair do app (Início, outro app) o vídeo vira uma janelinha; no Android 12+ o sistema faz isso sozinho.
    private volatile boolean pipWanted;
    private volatile Rational pipAspect = new Rational(16, 9);

    static MainActivity current() { return current; }

    static boolean pipSupported(MainActivity m) {
        return Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && m != null
            && m.getPackageManager().hasSystemFeature(android.content.pm.PackageManager.FEATURE_PICTURE_IN_PICTURE);
    }

    /** w × h = proporção do vídeo (o Android aceita de 1:2,39 a 2,39:1) */
    void setPip(boolean on, int w, int h) {
        pipWanted = on;
        if (w > 0 && h > 0) {
            float r = (float) w / h;
            if (r > 2.39f) { w = 239; h = 100; } else if (r < 1 / 2.39f) { w = 100; h = 239; }
            pipAspect = new Rational(w, h);
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && pipSupported(this)) {
            try { setPictureInPictureParams(pipParams()); } catch (Exception ignored) { }
        }
    }

    boolean enterPip() {
        if (!pipSupported(this)) return false;
        try { return enterPictureInPictureMode(pipParams()); } catch (Exception e) { return false; }
    }

    @androidx.annotation.RequiresApi(Build.VERSION_CODES.O)
    private PictureInPictureParams pipParams() {
        PictureInPictureParams.Builder b = new PictureInPictureParams.Builder().setAspectRatio(pipAspect);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) b.setAutoEnterEnabled(pipWanted).setSeamlessResizeEnabled(true);
        return b.build();
    }

    /** Android 8 a 11: entrar na janelinha ao apertar Início (do 12 em diante o sistema entra sozinho) */
    @Override
    public void onUserLeaveHint() {
        super.onUserLeaveHint();
        if (pipWanted && Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && Build.VERSION.SDK_INT < Build.VERSION_CODES.S) enterPip();
    }

    @Override
    public void onPictureInPictureModeChanged(boolean inPip, Configuration cfg) {
        super.onPictureInPictureModeChanged(inPip, cfg);
        JSObject d = new JSObject(); d.put("on", inPip);
        VyronNativePlugin.emit("pipMode", d, false);   // a página mostra só o vídeo enquanto estiver na janelinha
    }

    private static void appState(boolean fg) { JSObject d = new JSObject(); d.put("foreground", fg); VyronNativePlugin.emit("appState", d, false); }

    /** Tocou no aviso de chamada (tela cheia ou o aviso) ou em Atender. */
    /** v7.52: nunca depende do bloqueio já existir (sem ele, segue na hora). */
    private void whenUnlocked(Runnable r) { if (lock != null) lock.runWhenUnlocked(r); else r.run(); }

    private void handleCallIntent(Intent i) {
        if (i == null) return;
        String a = i.getAction();
        if (ShareActivity.isShare(i)) {   // v7.54: chegou algo do "Compartilhar" → a página abre o "Enviar para…"
            whenUnlocked(() -> VyronNativePlugin.emit("share", new JSObject(), true));
            setIntent(new Intent(this, MainActivity.class));
            return;
        }
        if (ACTION_NAVIGATE.equals(a)) {   // v7.59: a tela nativa pediu uma tela da página (conversas, sala de voz, configurações...)
            JSObject d = new JSObject(); d.put("hash", String.valueOf(i.getStringExtra("hash"))); d.put("room", i.getBooleanExtra("room", false));   // v7.63: entrar na sala/ligar (volta para a tela nativa depois de conectar)
            whenUnlocked(() -> VyronNativePlugin.emit("navigate", d, true));
            setIntent(new Intent(this, MainActivity.class));
            return;
        }
        long[] nt = nativeTarget(i);
        if (nt != null && NatPrefs.on(this)) {   // v7.59/v7.60: menção num canal ou mensagem direta → abre nas telas nativas
            try { HomeActivity.Companion.open(this, (int) nt[0], (int) nt[1], nt[2]); } catch (Exception ignored) { }
            if (AppAlerts.ACTION_OPEN.equals(a)) { setIntent(new Intent(this, MainActivity.class)); return; }
        }
        if (AppAlerts.ACTION_OPEN.equals(a)) {   // v6.86: tocou num aviso do próprio app → a página abre o lugar certo
            try {
                JSObject d = new JSObject(i.getStringExtra("data") == null ? "{}" : i.getStringExtra("data"));
                whenUnlocked(() -> VyronNativePlugin.emit("notifAction", d, true));   // v6.90: só depois do desbloqueio
            } catch (Exception ignored) { }
            setIntent(new Intent(this, MainActivity.class));
            return;
        }
        boolean ring = CallNotifier.ACTION_RING.equals(a), answer = CallNotifier.ACTION_ANSWER.equals(a);
        if (!ring && !answer) return;
        long conv = i.getLongExtra("conversationId", 0);
        showOnLockScreen(true);
        if (answer) { CallNotifier.cancel(this, conv); try { VyronTelecom.answered(conv); } catch (Throwable ignored) { } }   // no "ring" o toque continua até a página mostrar a chamada
        JSObject d = new JSObject();
        d.put("action", answer ? "answer" : "ring");
        d.put("conversationId", conv);
        d.put("fromUserId", i.getStringExtra("fromUserId"));
        d.put("fromName", i.getStringExtra("fromName"));
        if (i.getStringExtra("callId") != null) d.put("callId", i.getStringExtra("callId"));   // v7.42
        // guarda até a página terminar de abrir; v6.90: com o app bloqueado, só depois do desbloqueio (ninguém atende sem você)
        whenUnlocked(() -> VyronNativePlugin.emit("callAction", d, true));
        setIntent(new Intent(this, MainActivity.class));   // girar a tela não repete a chamada
    }

    static final String ACTION_NAVIGATE = "br.com.vyronbr.app.NAVIGATE";

    /**
     * v7.59/v7.60: o aviso abre nas telas nativas? Menção num canal → { servidor, canal, 0 }; conversa direta → { 0, 0, conversa }.
     * Vale para o aviso do próprio app (OPEN_ALERT, com "data") e para o aviso do Firebase (os dados vêm soltos no Intent).
     * Sala de voz, chamada e o resto → null (abrem na página).
     */
    private static long[] nativeTarget(Intent i) {
        if (i == null) return null;
        try {
            JSObject d;
            if (AppAlerts.ACTION_OPEN.equals(i.getAction())) d = new JSObject(i.getStringExtra("data") == null ? "{}" : i.getStringExtra("data"));
            else if (i.getExtras() != null && i.getStringExtra("kind") != null) {
                d = new JSObject();
                for (String k : new String[] { "kind", "serverId", "channelId", "conversationId" }) if (i.getStringExtra(k) != null) d.put(k, i.getStringExtra(k));
            } else return null;
            String kind = d.optString("kind");
            long sid = Long.parseLong(d.optString("serverId", "0").isEmpty() ? "0" : d.optString("serverId", "0"));
            long cid = Long.parseLong(d.optString("channelId", "0").isEmpty() ? "0" : d.optString("channelId", "0"));
            long conv = Long.parseLong(d.optString("conversationId", "0").isEmpty() ? "0" : d.optString("conversationId", "0"));
            if ("mention".equals(kind) && sid > 0 && cid > 0) return new long[] { sid, cid, 0 };
            if ("dm".equals(kind) && conv > 0) return new long[] { 0, 0, conv };
        } catch (Exception ignored) { }
        return null;
    }

    /** v7.60: o Intent veio de um aviso do Firebase deste tipo? */
    private static boolean pushKind(Intent i, String... kinds) {
        String k = i == null ? null : i.getStringExtra("kind");
        if (k == null || AppAlerts.ACTION_OPEN.equals(i.getAction())) return false;
        for (String x : kinds) if (x.equals(k)) return true;
        return false;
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
