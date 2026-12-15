package br.com.vyronbr.app;

import android.content.Context;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.os.Build;
import android.os.SystemClock;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import androidx.annotation.NonNull;
import androidx.biometric.BiometricManager;
import androidx.biometric.BiometricPrompt;
import androidx.core.content.ContextCompat;
import androidx.fragment.app.FragmentActivity;

import java.util.ArrayList;
import java.util.List;

/**
 * VYRON v6.90 — bloqueio do app (opcional): digital/rosto ou a senha/PIN/padrão do próprio celular.
 *
 *  • Ligado em Configurações › 🔒 Segurança. A escolha fica no aparelho (SharedPreferences, fora do backup).
 *  • Ao abrir o VYRON, e ao voltar depois do tempo escolhido em segundo plano, uma tela por cima cobre TUDO antes de
 *    aparecer qualquer conversa; só sai com o desbloqueio. A sala de voz/chamada continua tocando por baixo.
 *  • Chamada recebida com o app bloqueado: o "Atender" só chega à página depois do desbloqueio.
 *  • Sem digital cadastrada, vale a senha do celular (ninguém fica trancado para fora). Se o celular não tiver nenhuma
 *    trava de tela, não dá para ligar.
 *  • Também: esconder o conteúdo na lista de apps recentes e bloquear prints (FLAG_SECURE) — sempre ou só nas telas
 *    sensíveis que a página pede (login, senha, pagamento).
 */
public final class AppLock {
    static final int AUTH = BiometricManager.Authenticators.BIOMETRIC_WEAK | BiometricManager.Authenticators.DEVICE_CREDENTIAL;
    private static final String PREFS = "vyron_lock";

    private final FragmentActivity act;
    private final SharedPreferences prefs;
    private View cover;
    // v7.59: o bloqueio vale para o app inteiro (a página e as telas nativas): desbloquear numa libera a outra, e o tempo
    // só conta quando NENHUMA tela do VYRON está aberta (trocar entre a página e as telas nativas não é "sair do app").
    private static boolean locked, authenticating, unlockedOnce;
    private static long hiddenAt = 0;   // quando o app foi para segundo plano (0 = acabou de abrir)
    private static int started = 0;     // telas do VYRON visíveis agora
    private boolean secureByPage;       // a página pediu (tela sensível)
    private final List<Runnable> afterUnlock = new ArrayList<>();

    AppLock(FragmentActivity act) {
        this.act = act;
        this.prefs = act.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    boolean enabled() { return prefs.getBoolean("enabled", false); }
    int timeoutSec() { return prefs.getInt("timeout", 60); }
    boolean hideRecents() { return prefs.getBoolean("hideRecents", false) || enabled(); }   // com bloqueio, sempre esconde
    boolean noScreenshots() { return prefs.getBoolean("noShots", false); }
    boolean isLocked() { return locked; }

    /** O celular tem como confirmar (digital/rosto ou trava de tela)? */
    static int availability(Context ctx) { return BiometricManager.from(ctx).canAuthenticate(AUTH); }
    static boolean available(Context ctx) { return availability(ctx) == BiometricManager.BIOMETRIC_SUCCESS; }

    void save(boolean enabled, int timeout, boolean hideRecents, boolean noShots) {
        prefs.edit().putBoolean("enabled", enabled).putInt("timeout", Math.max(0, Math.min(3600, timeout)))
            .putBoolean("hideRecents", hideRecents).putBoolean("noShots", noShots).apply();
        applyWindowFlags();
    }

    /** onCreate: cobre antes do primeiro quadro (nada da conversa aparece) */
    void onCreate() {
        applyWindowFlags();
        if (enabled() && (!unlockedOnce || locked)) { locked = true; showCover(); }
    }

    /** v7.59: uma tela do VYRON apareceu (página ou nativa) */
    void onStart() { started++; }

    /** onStart/onResume: voltou do segundo plano depois do tempo → bloqueia; bloqueado → pede o desbloqueio */
    void onResume() {
        if (!enabled()) { unlockedNow(); return; }
        if (!locked) hideCover();   // desbloqueado pela outra tela
        if (!locked && hiddenAt > 0 && SystemClock.elapsedRealtime() - hiddenAt >= timeoutSec() * 1000L) { locked = true; showCover(); }
        hiddenAt = 0;
        if (locked && !authenticating) act.getWindow().getDecorView().post(() -> { if (locked && !authenticating) prompt(); });   // depois do resume (janela do sistema)
    }

    /** onStop: foi para segundo plano (a própria janela do desbloqueio não conta) */
    void onStop() {
        if (started > 0) started--;
        if (authenticating || started > 0) return;   // foi para outra tela do VYRON, não para fora
        hiddenAt = SystemClock.elapsedRealtime();
        if (enabled() && timeoutSec() == 0) { locked = true; showCover(); }   // "imediatamente": cobre já (antes da miniatura)
    }

    /** roda agora se estiver desbloqueado; senão, logo depois do desbloqueio */
    void runWhenUnlocked(Runnable r) { if (!locked) r.run(); else afterUnlock.add(r); }

    /** a página pediu proteção de tela (login, senha, pagamento) */
    void setSecureByPage(boolean on) { secureByPage = on; applyWindowFlags(); }

    void applyWindowFlags() {
        boolean secure = noScreenshots() || secureByPage;
        if (secure) act.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        else act.getWindow().clearFlags(WindowManager.LayoutParams.FLAG_SECURE);
        if (Build.VERSION.SDK_INT >= 33) act.setRecentsScreenshotEnabled(!hideRecents() && !secure);
    }

    /** Pede a digital/senha. onDone(true) = confirmou. Usado para desbloquear e para ligar/desligar o bloqueio. */
    void authenticate(String title, String subtitle, AuthResult onDone) {
        if (!available(act)) { onDone.done(false, "Este celular não tem digital nem trava de tela configurada."); return; }
        authenticating = true;
        BiometricPrompt bp = new BiometricPrompt(act, ContextCompat.getMainExecutor(act), new BiometricPrompt.AuthenticationCallback() {
            @Override public void onAuthenticationSucceeded(@NonNull BiometricPrompt.AuthenticationResult r) { authenticating = false; onDone.done(true, null); }
            @Override public void onAuthenticationError(int code, @NonNull CharSequence msg) { authenticating = false; onDone.done(false, msg.toString()); }
            // onAuthenticationFailed: digital não reconhecida — a própria janela deixa tentar de novo
        });
        BiometricPrompt.PromptInfo info = new BiometricPrompt.PromptInfo.Builder()
            .setTitle(title).setSubtitle(subtitle)
            .setAllowedAuthenticators(AUTH)   // com a senha do celular como alternativa (não leva botão "Cancelar" próprio)
            .setConfirmationRequired(false)
            .build();
        try { bp.authenticate(info); }
        catch (Exception e) { authenticating = false; onDone.done(false, e.getMessage()); }
    }

    public interface AuthResult { void done(boolean ok, String error); }

    private void prompt() {
        authenticate("Desbloquear o VYRON", "Use a digital ou a senha do celular", (ok, err) -> { if (ok) unlockedNow(); });
    }

    private void unlockedNow() {
        locked = false; unlockedOnce = true;
        hideCover();
        List<Runnable> run = new ArrayList<>(afterUnlock); afterUnlock.clear();
        for (Runnable r : run) r.run();
    }

    private int dp(int v) { return (int) TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v, act.getResources().getDisplayMetrics()); }

    private void showCover() {
        if (cover != null) { cover.setVisibility(View.VISIBLE); return; }
        FrameLayout root = act.findViewById(android.R.id.content);
        if (root == null) return;
        LinearLayout box = new LinearLayout(act);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setGravity(Gravity.CENTER);
        box.setBackgroundColor(Color.rgb(10, 11, 14));
        box.setClickable(true);   // nenhum toque chega na página por baixo
        box.setFocusable(true);
        ImageView logo = new ImageView(act);
        logo.setImageResource(R.mipmap.ic_launcher_foreground);
        box.addView(logo, new LinearLayout.LayoutParams(dp(160), dp(160)));
        TextView t = new TextView(act);
        t.setText("VYRON bloqueado");
        t.setTextColor(Color.WHITE);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, 20);
        t.setGravity(Gravity.CENTER);
        box.addView(t);
        Button b = new Button(act);
        b.setText("Desbloquear");
        b.setAllCaps(false);
        b.setOnClickListener(v -> { if (!authenticating) prompt(); });
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(24);
        box.addView(b, lp);
        root.addView(box, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        cover = box;
    }

    private void hideCover() { if (cover != null) cover.setVisibility(View.GONE); }
}
