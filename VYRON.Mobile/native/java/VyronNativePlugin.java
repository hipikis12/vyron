package br.com.vyronbr.app;

import android.Manifest;
import android.app.Activity;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.media.MediaScannerConnection;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.media.projection.MediaProjectionManager;
import android.provider.MediaStore;
import android.util.Base64;
import android.view.HapticFeedbackConstants;
import android.webkit.WebView;

import androidx.activity.result.ActivityResult;
import androidx.annotation.RequiresApi;
import androidx.core.content.ContextCompat;

import com.getcapacitor.JSObject;
import com.getcapacitor.PermissionState;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.ActivityCallback;
import com.getcapacitor.annotation.CapacitorPlugin;
import com.getcapacitor.annotation.Permission;
import com.getcapacitor.annotation.PermissionCallback;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.ConcurrentHashMap;
import java.util.regex.Pattern;

/**
 * VYRON v6.81 — salvar arquivos no aparelho (Downloads/VYRON). v6.82: pushAvailable().
 * v6.83: sala/chamada em segundo plano (sessionStart/sessionStop → VoiceService), chamada recebida
 * (eventos "callAction", callDismiss, showOnLockScreen) e o "Sair" do aviso fixo (evento "sessionAction").
 * v6.90: bloqueio do app (lockStatus, lockSet — confirma com a digital/senha antes de mudar) e telas sensíveis (setSecure).
 * v6.88: haptic (vibração leve de toque do sistema).
 * v6.86: avisos locais do app (notify) quando a página recebe algo com o VYRON em segundo plano, e appState.
 * v6.84: transmitir a tela do celular (screenAvailable, screenStart → pergunta do Android → ScreenCaptureService, screenStop).
 * v6.94: tela nativa (liveScreenStart/Stop → LiveScreen: SDK do LiveKit, H.264 do chip) e saída do som (audioRoutes,
 *        audioRoute, voiceVolumeKeys — AudioRoute).
 * v7.24: janelinha (pip, pipEnter; evento "pipMode").
 * v6.96: voz nativa (nativeVoiceStart/Stop/Mic/Deaf/Volume/Camera/SwitchCamera → NativeVoice).
 *
 * A página já baixou o anexo com a sessão dela (cookie HttpOnly que só o WebView conhece) e manda os bytes para cá
 * em pedaços. Assim a sessão nunca sai do WebView, o download conta uma vez só no servidor (anexos que somem depois
 * de baixados continuam certos) e nenhuma URL com sessão vai para outro app.
 *
 *   saveStart({ name, mime, size }) → { id }
 *   saveChunk({ id, data })         data = pedaço em base64
 *   saveFinish({ id })              → { name, folder }
 *   saveAbort({ id })
 */
@CapacitorPlugin(
    name = "VyronNative",
    permissions = {
        // só Android 9 ou mais antigo: lá gravar em Downloads precisa desta permissão (no 10+ não precisa de nada)
        @Permission(alias = "storage", strings = { Manifest.permission.WRITE_EXTERNAL_STORAGE })
    }
)
public class VyronNativePlugin extends Plugin {
    private static final long MAX_BYTES = 600L * 1024 * 1024;     // o servidor aceita até ~520 MB por envio
    private static final int MAX_PENDING = 4;
    private static final String FOLDER = "";   // v7.58.2: direto na pasta Downloads (antes: Downloads/VYRON)
    private static String dlPath() { return FOLDER.isEmpty() ? Environment.DIRECTORY_DOWNLOADS : Environment.DIRECTORY_DOWNLOADS + "/" + FOLDER; }
    private static final Pattern MIME_OK = Pattern.compile("^[A-Za-z0-9.+-]+/[A-Za-z0-9.+-]+$");
    private static final Pattern NAME_BAD = Pattern.compile("[\\\\/:*?\"<>|\\p{Cntrl}]");

    private static final class Pending {
        final String name, mime; final File file; final OutputStream out; long written;
        Pending(String name, String mime, File file, OutputStream out) { this.name = name; this.mime = mime; this.file = file; this.out = out; }
    }
    private final Map<String, Pending> pending = new ConcurrentHashMap<>();

    private File tempDir() { return new File(getContext().getCacheDir(), "vydl"); }

    // ── v6.83: eventos vindos do Android (serviço de voz, aviso de chamada) para a página ──
    private static volatile VyronNativePlugin instance;
    private static final List<Object[]> waiting = new ArrayList<>();

    /** A página (com este plugin) está viva? */
    static boolean alive() { return instance != null; }

    /** Manda um evento para a página. keep = se ela ainda não abriu, guarda até abrir (ex.: Atender que abriu o app). */
    static void emit(String event, JSObject data, boolean keep) {
        VyronNativePlugin p = instance;
        if (p != null) { p.notifyListeners(event, data, true); return; }
        if (!keep) return;
        synchronized (waiting) { if (waiting.size() < 10) waiting.add(new Object[] { event, data }); }
    }

    @Override
    protected void handleOnDestroy() {
        if (instance == this) instance = null;
        super.handleOnDestroy();
    }

    @Override
    public void load() {
        instance = this;
        // v6.84: canal dos quadros da tela do celular — só para as páginas do servidor do VYRON. Aqui (e não no
        // MainActivity) porque o Capacitor carrega os plugins antes de abrir a página: o objeto já existe no 1º carregamento.
        // v7.44: só a origem do site (sem caminho)
        try { FrameBridge.attach(getBridge().getWebView(), CallServer.origin(getBridge().getConfig().getServerUrl())); } catch (Exception ignored) { }
        AudioRoute.watch(getContext());   // v6.94: fone/Bluetooth entrou ou saiu → evento "audioRoutes"
        try { NativeUpload.restore(getContext()); } catch (Exception ignored) { }   // v7.54: envios que o app fechou no meio continuam
        synchronized (waiting) {
            for (Object[] w : waiting) notifyListeners((String) w[0], (JSObject) w[1], true);
            waiting.clear();
        }
        // sobras de uma gravação interrompida (app fechado no meio)
        File[] old = tempDir().listFiles();
        if (old != null) for (File f : old) //noinspection ResultOfMethodCallIgnored
            f.delete();
    }

    private static boolean needsStoragePermission() { return Build.VERSION.SDK_INT < Build.VERSION_CODES.Q; }

    /**
     * v6.82: o app foi compilado com o google-services.json do Firebase? (sem ele, ligar o push derrubaria o app).
     * O arquivo só tem identificadores públicos do projeto; a chave que manda avisos fica só no servidor.
     */
    @PluginMethod
    public void pushAvailable(PluginCall call) {
        int id = getContext().getResources().getIdentifier("google_app_id", "string", getContext().getPackageName());
        JSObject r = new JSObject(); r.put("available", id != 0); call.resolve(r);
    }

    /** v6.83: entrou numa sala de voz ou chamada — aviso fixo e app vivo com a tela desligada. */
    @PluginMethod
    public void sessionStart(PluginCall call) {
        Intent i = new Intent(getContext(), VoiceService.class).setAction(VoiceService.ACTION_START)
            .putExtra("title", cut(call.getString("title", ""), 80))
            .putExtra("text", cut(call.getString("text", ""), 120));
        try {
            ContextCompat.startForegroundService(getContext(), i);
            call.resolve();
        } catch (Exception e) {
            call.reject("O Android não deixou manter a sala com a tela desligada: " + e.getMessage(), "FGS");
        }
    }

    @PluginMethod
    public void sessionStop(PluginCall call) {
        try { getContext().stopService(new Intent(getContext(), VoiceService.class)); } catch (Exception ignored) { }
        call.resolve();
    }

    /** v6.83: a página já mostra a chamada (ou ela acabou): para o toque do aviso do Android. */
    @PluginMethod
    public void callDismiss(PluginCall call) {
        Long conv = call.getLong("conversationId", 0L);
        CallNotifier.cancel(getContext(), conv == null ? 0 : conv);
        call.resolve();
    }

    // ── v7.42: chamadas com o app fechado e a tela bloqueada ──
    /** O que falta para as chamadas tocarem: avisos, tela cheia (Android 14+), economia de bateria, marca do celular. */
    @PluginMethod
    public void callSetup(PluginCall call) { call.resolve(CallSettings.status(getContext())); }

    /** Abre o ajuste certo do Android: tela cheia, bateria, início automático (por marca), avisos do app ou das chamadas. */
    @PluginMethod
    public void openCallSettings(PluginCall call) {
        JSObject r = new JSObject(); r.put("opened", CallSettings.open(getActivity(), call.getString("what", ""))); call.resolve(r);
    }

    /** A página atendeu/desligou a chamada: o sistema de chamadas do Android acompanha (Bluetooth, espera, prioridade). */
    @PluginMethod
    public void callState(PluginCall call) {
        Long conv = call.getLong("conversationId", 0L);
        String st = call.getString("state", "");
        long c = conv == null ? 0 : conv;
        try {
            if ("active".equals(st)) VyronTelecom.answered(c);
            else if ("rejected".equals(st)) VyronTelecom.rejected(c);
            else if ("ended".equals(st)) VyronTelecom.ended(c, false);
        } catch (Throwable ignored) { }
        call.resolve();
    }

    /** v6.83: só durante a chamada o VYRON aparece por cima da tela bloqueada. */
    @PluginMethod
    public void showOnLockScreen(PluginCall call) {
        boolean on = Boolean.TRUE.equals(call.getBoolean("on", false));
        if (getActivity() instanceof MainActivity) {
            MainActivity m = (MainActivity) getActivity();
            m.runOnUiThread(() -> m.showOnLockScreen(on));
        }
        call.resolve();
    }

    // ── v6.86: avisos do próprio app (sala de voz, DM, menção) com o VYRON aberto em segundo plano ──
    // O PC mostra "fulano entrou na sala" pelo Windows; no celular a página recebia o aviso mas só mostrava um balão
    // dentro dela (ninguém via com a tela bloqueada ou em outro app). Mesma etiqueta do aviso do Firebase ("voice-12",
    // "dm-5", "ch-3"): se os dois chegarem, um substitui o outro (sem aviso duplo).
    @PluginMethod
    public void isForeground(PluginCall call) {
        JSObject r = new JSObject(); r.put("foreground", MainActivity.isVisible()); call.resolve(r);
    }

    @PluginMethod
    public void showAlert(PluginCall call) {
        if (MainActivity.isVisible()) { JSObject r = new JSObject(); r.put("shown", false); call.resolve(r); return; }   // na tela: a página avisa
        String channel = call.getString("channel", CallNotifier.CHANNEL_MSGS);
        if (!CallNotifier.CHANNEL_MSGS.equals(channel) && !CallNotifier.CHANNEL_ROOMS.equals(channel)) channel = CallNotifier.CHANNEL_MSGS;
        String tag = cut(call.getString("tag", "vyron"), 60);
        JSObject data = call.getObject("data", new JSObject());
        boolean shown = AppAlerts.show(getContext(), channel, tag, cut(call.getString("title", "VYRON"), 100), cut(call.getString("body", ""), 240), data == null ? "{}" : data.toString());
        JSObject r = new JSObject(); r.put("shown", shown); call.resolve(r);
    }

    // ── v6.90: bloqueio do app e telas sensíveis ──
    @PluginMethod
    public void lockStatus(PluginCall call) {
        AppLock l = MainActivity.lock();
        JSObject r = new JSObject();
        int av = AppLock.availability(getContext());
        r.put("available", av == androidx.biometric.BiometricManager.BIOMETRIC_SUCCESS);
        r.put("reason", av == androidx.biometric.BiometricManager.BIOMETRIC_ERROR_NONE_ENROLLED ? "none"
            : av == androidx.biometric.BiometricManager.BIOMETRIC_SUCCESS ? "" : "unsupported");
        r.put("enabled", l != null && l.enabled());
        r.put("timeout", l != null ? l.timeoutSec() : 60);
        r.put("hideRecents", l != null && l.hideRecents());
        r.put("noScreenshots", l != null && l.noScreenshots());
        call.resolve(r);
    }

    /** Muda as opções. Ligar/desligar o bloqueio pede a digital/senha antes (quem pegou o celular desbloqueado não desliga). */
    @PluginMethod
    public void lockSet(PluginCall call) {
        AppLock l = MainActivity.lock();
        if (l == null) { call.reject("Abra o VYRON de novo e tente outra vez.", "NO_ACTIVITY"); return; }
        boolean enabled = Boolean.TRUE.equals(call.getBoolean("enabled", l.enabled()));
        int timeout = call.getInt("timeout", l.timeoutSec());
        boolean hide = Boolean.TRUE.equals(call.getBoolean("hideRecents", l.hideRecents()));
        boolean shots = Boolean.TRUE.equals(call.getBoolean("noScreenshots", l.noScreenshots()));
        Runnable save = () -> { l.save(enabled, timeout, hide, shots); call.resolve(); };
        if (enabled == l.enabled()) { getActivity().runOnUiThread(save); return; }
        getActivity().runOnUiThread(() -> l.authenticate(enabled ? "Ligar o bloqueio do VYRON" : "Desligar o bloqueio do VYRON",
            "Confirme com a digital ou a senha do celular", (ok, err) -> {
                if (ok) save.run();
                else call.reject(err == null || err.isEmpty() ? "Não confirmado." : err, "AUTH");
            }));
    }

    /** A página está numa tela sensível (login, senha, pagamento): sem prints nem miniatura nos recentes. */
    @PluginMethod
    public void setSecure(PluginCall call) {
        boolean on = Boolean.TRUE.equals(call.getBoolean("on", false));
        AppLock l = MainActivity.lock();
        if (l != null) getActivity().runOnUiThread(() -> l.setSecureByPage(on));
        call.resolve();
    }

    // ── v6.88: vibração leve ao tocar ──
    // A vibração de toque do próprio Android: não precisa de permissão e respeita a opção "vibração ao tocar" do celular.
    @PluginMethod
    public void haptic(PluginCall call) {
        String kind = call.getString("kind", "tap");
        int c;
        if ("confirm".equals(kind)) c = Build.VERSION.SDK_INT >= Build.VERSION_CODES.R ? HapticFeedbackConstants.CONFIRM : HapticFeedbackConstants.VIRTUAL_KEY;
        else if ("reject".equals(kind)) c = Build.VERSION.SDK_INT >= Build.VERSION_CODES.R ? HapticFeedbackConstants.REJECT : HapticFeedbackConstants.LONG_PRESS;
        else if ("long".equals(kind)) c = HapticFeedbackConstants.LONG_PRESS;
        else c = HapticFeedbackConstants.VIRTUAL_KEY;
        final int fc = c;
        WebView w = getBridge().getWebView();
        if (w != null) w.post(() -> w.performHapticFeedback(fc));
        call.resolve();
    }

    // ── v6.84: tela do celular ──
    /** Android 10+ (antes disso não há serviço do tipo mediaProjection). */
    @PluginMethod
    public void screenAvailable(PluginCall call) {
        JSObject r = new JSObject(); r.put("available", Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q); call.resolve(r);
    }

    /** Pergunta do Android ("Começar a transmitir?"); com o sim, o serviço começa a mandar os quadros. */
    @PluginMethod
    public void screenStart(PluginCall call) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) { call.reject("Transmitir a tela precisa do Android 10 ou mais novo.", "UNSUPPORTED"); return; }
        if (ScreenCaptureService.running) { call.reject("A tela já está sendo transmitida.", "BUSY"); return; }
        MediaProjectionManager mpm = (MediaProjectionManager) getContext().getSystemService(android.content.Context.MEDIA_PROJECTION_SERVICE);
        if (mpm == null) { call.reject("Este celular não transmite a tela.", "UNSUPPORTED"); return; }
        startActivityForResult(call, mpm.createScreenCaptureIntent(), "screenResult");
    }

    @ActivityCallback
    private void screenResult(PluginCall call, ActivityResult result) {
        if (call == null) return;
        if (result.getResultCode() != Activity.RESULT_OK || result.getData() == null) { call.reject("Você não liberou a transmissão.", "DENIED"); return; }
        Intent i = new Intent(getContext(), ScreenCaptureService.class).setAction(ScreenCaptureService.ACTION_START)
            .putExtra("resultCode", result.getResultCode())
            .putExtra("data", result.getData())
            .putExtra("maxWidth", call.getInt("maxWidth", 1280))
            .putExtra("maxHeight", call.getInt("maxHeight", 720))
            .putExtra("fps", call.getInt("fps", 15))
            .putExtra("quality", call.getInt("quality", 75));
        try {
            ContextCompat.startForegroundService(getContext(), i);
            call.resolve();
        } catch (Exception e) {
            call.reject("O Android não deixou começar a transmissão: " + e.getMessage(), "FGS");
        }
    }

    /** v6.85: a sala mudou a qualidade (escada automática) → a captura acompanha. */
    @PluginMethod
    public void screenConfig(PluginCall call) {
        if (!ScreenCaptureService.running) { call.resolve(); return; }
        Intent i = new Intent(getContext(), ScreenCaptureService.class).setAction(ScreenCaptureService.ACTION_CONFIG)
            .putExtra("maxWidth", call.getInt("maxWidth", 1280))
            .putExtra("maxHeight", call.getInt("maxHeight", 720))
            .putExtra("fps", call.getInt("fps", 15));
        try { getContext().startService(i); } catch (Exception ignored) { }   // o serviço já está em primeiro plano
        call.resolve();
    }

    @PluginMethod
    public void screenStop(PluginCall call) {
        try { getContext().stopService(new Intent(getContext(), ScreenCaptureService.class)); } catch (Exception ignored) { }
        call.resolve();
    }

    // ── v6.94: tela nativa (LiveKit no Android: H.264 do chip, direto para a sala) ──
    /** Este app transmite a tela pelo caminho nativo? (Android 10+) e com qual codec. */
    @PluginMethod
    public void liveScreenAvailable(PluginCall call) {
        JSObject r = new JSObject();
        r.put("available", Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q);
        r.put("codec", LiveScreen.codecName());
        r.put("running", LiveScreen.getRunning());
        call.resolve(r);
    }

    /**
     * { url, token, maxLong, fps, kbps } — url e token vêm do servidor (GET /api/voice/channels/{id}/native-screen):
     * passe só de tela, 1 h. Primeiro a pergunta do Android; com o sim, entra na sala e publica.
     */
    @PluginMethod
    public void liveScreenStart(PluginCall call) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) { call.reject("Transmitir a tela precisa do Android 10 ou mais novo.", "UNSUPPORTED"); return; }
        if (LiveScreen.getRunning() || ScreenCaptureService.running) { call.reject("A tela já está sendo transmitida.", "BUSY"); return; }
        String url = call.getString("url", ""), token = call.getString("token", "");
        // só sala segura (wss://) e um passe com cara de JWT — nada de endereço qualquer vindo de outro lugar
        if (url == null || !url.startsWith("wss://") || url.length() > 300) { call.reject("Endereço da sala inválido.", "BAD_URL"); return; }
        if (token == null || !token.matches("^[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+$") || token.length() > 4096) { call.reject("Passe da tela inválido.", "BAD_TOKEN"); return; }
        MediaProjectionManager mpm = (MediaProjectionManager) getContext().getSystemService(android.content.Context.MEDIA_PROJECTION_SERVICE);
        if (mpm == null) { call.reject("Este celular não transmite a tela.", "UNSUPPORTED"); return; }
        startActivityForResult(call, mpm.createScreenCaptureIntent(), "liveScreenResult");
    }

    @ActivityCallback
    private void liveScreenResult(PluginCall call, ActivityResult result) {
        if (call == null) return;
        if (result.getResultCode() != Activity.RESULT_OK || result.getData() == null) { call.reject("Você não liberou a transmissão.", "DENIED"); return; }
        try {
            LiveScreen.start(getContext(), result.getData(), call.getString("url"), call.getString("token"),
                call.getInt("maxLong", 1280), call.getInt("fps", 30), call.getInt("kbps", 2500), err -> {
                    if (err == null) { JSObject r = new JSObject(); r.put("codec", LiveScreen.codecName()); call.resolve(r); }
                    else call.reject("Não foi possível transmitir a tela: " + err, "FAILED");
                    return kotlin.Unit.INSTANCE;
                });
        } catch (Throwable e) {
            call.reject("Não foi possível transmitir a tela: " + e.getMessage(), "FAILED");
        }
    }

    @PluginMethod
    public void liveScreenStop(PluginCall call) {
        LiveScreen.stop();
        call.resolve();
    }

    // ── v6.96: voz nativa (teste) — o app entra na sala com o seu nome; a página assiste escondida ──
    private boolean granted(String perm) { return ContextCompat.checkSelfPermission(getContext(), perm) == android.content.pm.PackageManager.PERMISSION_GRANTED; }

    /** { url, token, ice: [...], mic } — url/token = o passe de sempre da sala (do servidor); ice = servidores TURN */
    @PluginMethod
    public void nativeVoiceStart(PluginCall call) {
        String url = call.getString("url", ""), token = call.getString("token", "");
        if (url == null || !url.startsWith("wss://") || url.length() > 300) { call.reject("Endereço da sala inválido.", "BAD_URL"); return; }
        if (token == null || !token.matches("^[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+$") || token.length() > 4096) { call.reject("Passe da sala inválido.", "BAD_TOKEN"); return; }
        boolean watch = Boolean.TRUE.equals(call.getBoolean("watch", false));   // v7.68: só assistir (câmeras e telas nas telas nativas; o som fica com a página)
        boolean mic = !watch && Boolean.TRUE.equals(call.getBoolean("mic", true));
        if (mic && !granted(Manifest.permission.RECORD_AUDIO)) { call.reject("O microfone não está liberado para o VYRON.", "PERMISSION"); return; }
        org.json.JSONArray ice = call.getArray("ice", null);
        try {
            NativeVoice.start(getContext(), url, token, ice, mic, watch, err -> {
                if (err == null) call.resolve(); else call.reject("A voz nativa não conectou: " + err, "FAILED");
                return kotlin.Unit.INSTANCE;
            });
        } catch (Throwable e) { call.reject("A voz nativa não conectou: " + e.getMessage(), "FAILED"); }
    }

    // ── v7.79: "Entrar com Google" — abre o login numa aba do Chrome (o navegador embutido do app é bloqueado pelo Google).
    //    A volta chega pelo evento "googleBack" (GoogleBackActivity). ──
    @PluginMethod
    public void openAuth(PluginCall call) {
        // v7.79: só o começo do login do PRÓPRIO servidor do VYRON (/api/auth/google/app?…), que leva ao Google
        String path = call.getString("path", "");
        if (path == null || path.length() > 4000 || !path.startsWith("/api/auth/google/app?") || path.contains("\n") || path.contains("://")) { call.reject("Endereço não permitido.", "BAD_URL"); return; }
        String origin;
        try { origin = CallServer.origin(com.getcapacitor.CapConfig.loadDefault(getContext()).getServerUrl()); } catch (Exception e) { origin = null; }
        if (origin == null || !origin.startsWith("https://")) { call.reject("Servidor do app desconhecido.", "NO_SERVER"); return; }
        Activity act = getActivity();
        if (act == null) { call.reject("Sem tela.", "NO_ACTIVITY"); return; }
        Uri u = Uri.parse(origin + path);
        try {
            androidx.browser.customtabs.CustomTabsIntent t = new androidx.browser.customtabs.CustomTabsIntent.Builder().setShowTitle(true).build();
            t.launchUrl(act, u);
        } catch (Throwable e) {
            try { act.startActivity(new Intent(Intent.ACTION_VIEW, u)); }
            catch (Exception x) { call.reject("Não achei um navegador para entrar com o Google.", "NO_BROWSER"); return; }
        }
        call.resolve();
    }

    // ── v7.74: TV pela página — { display } diz se há TV ligada como segunda tela; tvShow mostra a transmissão nela
    //    (a imagem vem do passe "só assistir" do app); sem segunda tela, abre a escolha de TV do Android (espelhar) ──
    @PluginMethod
    public void tvState(PluginCall call) {
        JSObject r = new JSObject(); r.put("display", TvCast.INSTANCE.presentationDisplay(getContext()) != null); call.resolve(r);
    }
    @PluginMethod
    public void tvShow(PluginCall call) {
        final String id = call.getString("identity", ""), name = call.getString("name", "");
        final boolean screen = Boolean.TRUE.equals(call.getBoolean("screen", true));
        if (id == null || id.length() > 120 || !id.matches("^[A-Za-z0-9_.@-]*$")) { call.reject("Pessoa inválida.", "BAD_ID"); return; }
        final android.app.Activity act = getActivity();
        if (act == null) { call.reject("Sem tela.", "NO_ACTIVITY"); return; }
        act.runOnUiThread(() -> {
            android.view.Display d = TvCast.INSTANCE.presentationDisplay(act);
            JSObject r = new JSObject();
            if (d == null || id.isEmpty()) { TvCast.INSTANCE.openSystemCast(act); r.put("mirror", true); call.resolve(r); return; }
            if (TvPage.show(act, d, id, screen, name == null ? "" : name.length() > 80 ? name.substring(0, 80) : name)) { r.put("mirror", false); call.resolve(r); }
            else call.reject("A TV não aceitou a imagem.", "FAILED");
        });
    }
    @PluginMethod
    public void tvStop(PluginCall call) {
        android.app.Activity act = getActivity();
        if (act != null) act.runOnUiThread(TvPage::stop); else TvPage.stop();
        call.resolve();
    }

    /** v7.68: este APK sabe "só assistir" (nativeVoiceStart com watch: true) — a página pergunta por este nome */
    @PluginMethod
    public void nativeVoiceWatch(PluginCall call) { call.resolve(); }

    @PluginMethod
    public void nativeVoiceStop(PluginCall call) { NativeVoice.stop(getContext()); call.resolve(); }

    @PluginMethod
    public void nativeVoiceMic(PluginCall call) {
        boolean on = Boolean.TRUE.equals(call.getBoolean("on", false));
        if (on && !granted(Manifest.permission.RECORD_AUDIO)) { call.reject("O microfone não está liberado para o VYRON.", "PERMISSION"); return; }
        NativeVoice.setMic(on); call.resolve();
    }

    @PluginMethod
    public void nativeVoiceDeaf(PluginCall call) { NativeVoice.setDeaf(Boolean.TRUE.equals(call.getBoolean("on", false))); call.resolve(); }

    @PluginMethod
    public void nativeVoiceVolume(PluginCall call) {
        String id = call.getString("identity", "");
        if (id == null || id.isEmpty() || id.length() > 120) { call.reject("Pessoa inválida."); return; }
        NativeVoice.setVolume(id, call.getInt("volume", 100)); call.resolve();
    }

    @PluginMethod
    public void nativeVoiceCamera(PluginCall call) {
        boolean on = Boolean.TRUE.equals(call.getBoolean("on", false));
        if (on && !granted(Manifest.permission.CAMERA)) { call.reject("A câmera não está liberada para o VYRON.", "PERMISSION"); return; }
        NativeVoice.camera(on, call.getString("facing", "user"), err -> {
            if (err == null) call.resolve(); else call.reject("A câmera não ligou: " + err, "FAILED");
            return kotlin.Unit.INSTANCE;
        });
    }

    @PluginMethod
    public void nativeVoiceSwitchCamera(PluginCall call) { NativeVoice.switchCamera(call.getString("facing", "user")); call.resolve(); }

    // ── v7.24: janelinha (picture-in-picture) ──
    /** { on, width, height } — liga/desliga a janelinha automática ao sair do app e a proporção do vídeo */
    @PluginMethod
    public void pip(PluginCall call) {
        MainActivity m = MainActivity.current();
        JSObject r = new JSObject(); r.put("supported", MainActivity.pipSupported(m));
        if (m == null) { call.resolve(r); return; }
        boolean on = Boolean.TRUE.equals(call.getBoolean("on", false));
        int w = call.getInt("width", 16), h = call.getInt("height", 9);
        m.runOnUiThread(() -> m.setPip(on, w, h));
        call.resolve(r);
    }

    /** entra na janelinha agora (botão da página) */
    @PluginMethod
    public void pipEnter(PluginCall call) {
        MainActivity m = MainActivity.current();
        if (m == null || !MainActivity.pipSupported(m)) { call.reject("Este celular não tem janelinha (picture-in-picture).", "UNSUPPORTED"); return; }
        m.runOnUiThread(() -> { if (m.enterPip()) call.resolve(); else call.reject("O Android não deixou abrir a janelinha agora.", "FAILED"); });
    }

    // ── v6.94: saída do som (alto-falante, fone, Bluetooth) — vale para a voz do WebView também ──
    @PluginMethod
    public void audioRoutes(PluginCall call) { call.resolve(AudioRoute.list(getContext())); }

    /** { id } = um dos ids de audioRoutes(), ou "auto" (o Android escolhe). */
    @PluginMethod
    public void audioRoute(PluginCall call) {
        String id = call.getString("id", "auto");
        if (!AudioRoute.select(getContext(), id)) { call.reject("Essa saída de som não está disponível agora.", "UNAVAILABLE"); return; }
        call.resolve(AudioRoute.list(getContext()));
    }

    /** { on } — na sala: botões de volume mexem no volume da conversa (e não no da campainha). */
    @PluginMethod
    public void voiceVolumeKeys(PluginCall call) {
        boolean on = Boolean.TRUE.equals(call.getBoolean("on", false));
        Activity a = getActivity();
        if (a != null) a.runOnUiThread(() -> a.setVolumeControlStream(on ? android.media.AudioManager.STREAM_VOICE_CALL : android.media.AudioManager.USE_DEFAULT_STREAM_TYPE));
        call.resolve();
    }

    private static String cut(String s, int max) {
        if (s == null) return "";
        s = s.replace('\n', ' ').trim();
        return s.length() > max ? s.substring(0, max) : s;
    }

    @PluginMethod
    public void saveStart(PluginCall call) {
        if (needsStoragePermission() && getPermissionState("storage") != PermissionState.GRANTED) {
            requestPermissionForAlias("storage", call, "storageResult");
            return;
        }
        start(call);
    }

    @PermissionCallback
    private void storageResult(PluginCall call) {
        if (getPermissionState("storage") == PermissionState.GRANTED) start(call);
        else call.reject("Sem permissão para salvar arquivos. Libere em Configurações › Apps › VYRON › Permissões.", "DENIED");
    }

    private void start(PluginCall call) {
        long size = call.getLong("size", 0L);
        if (size < 0 || size > MAX_BYTES) { call.reject("Arquivo grande demais para salvar no aparelho.", "TOO_BIG"); return; }
        if (pending.size() >= MAX_PENDING) { call.reject("Espere os outros arquivos terminarem de salvar.", "BUSY"); return; }
        String name = cleanName(call.getString("name"));
        String mime = call.getString("mime", "");
        if (mime == null || !MIME_OK.matcher(mime).matches()) mime = "application/octet-stream";
        try {
            File dir = tempDir();
            //noinspection ResultOfMethodCallIgnored
            dir.mkdirs();
            String id = UUID.randomUUID().toString();
            File f = new File(dir, id + ".part");
            pending.put(id, new Pending(name, mime, f, new FileOutputStream(f)));
            JSObject r = new JSObject(); r.put("id", id); call.resolve(r);
        } catch (Exception e) {
            call.reject("Não deu para preparar o arquivo: " + e.getMessage(), "IO");
        }
    }

    @PluginMethod
    public void saveChunk(PluginCall call) {
        Pending p = pending.get(String.valueOf(call.getString("id")));
        if (p == null) { call.reject("Gravação não encontrada.", "NOT_FOUND"); return; }
        String data = call.getString("data", "");
        try {
            byte[] bytes = Base64.decode(data, Base64.DEFAULT);
            p.written += bytes.length;
            if (p.written > MAX_BYTES) { abort(call.getString("id")); call.reject("Arquivo grande demais para salvar no aparelho.", "TOO_BIG"); return; }
            p.out.write(bytes);
            call.resolve();
        } catch (Exception e) {
            abort(call.getString("id"));
            call.reject("Falha ao gravar o arquivo: " + e.getMessage(), "IO");
        }
    }

    @PluginMethod
    public void saveFinish(PluginCall call) {
        String id = String.valueOf(call.getString("id"));
        Pending p = pending.remove(id);
        if (p == null) { call.reject("Gravação não encontrada.", "NOT_FOUND"); return; }
        try {
            p.out.close();
            String saved = Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q ? publishMediaStore(p) : publishLegacy(p);
            JSObject r = new JSObject(); r.put("name", saved); r.put("folder", dlPath());
            call.resolve(r);
        } catch (Exception e) {
            call.reject("Não deu para salvar em Downloads: " + e.getMessage(), "IO");
        } finally {
            //noinspection ResultOfMethodCallIgnored
            p.file.delete();
        }
    }

    @PluginMethod
    public void saveAbort(PluginCall call) { abort(call.getString("id")); call.resolve(); }

    // ── v7.54: envio de fotos e arquivos pelo Android (NativeUpload) — continua com o app em segundo plano ──
    //   upStart({ path, name, mime, size, fields, prepare }) → { id }; upChunk({ id, data }); upGo({ id })
    //   upRetry({ id }), upCancel({ id }), upList() → { items }; evento "upload" { id, state, pct, error, name, path }
    @PluginMethod
    public void upStart(PluginCall call) {
        try {
            JSObject f = call.getObject("fields", new JSObject());
            NativeUpload.Job j = NativeUpload.create(getContext(), call.getString("path"), call.getString("name"), call.getString("mime"),
                call.getLong("size", 0L), f, Boolean.TRUE.equals(call.getBoolean("prepare", true)));
            JSObject r = new JSObject(); r.put("id", j.id); call.resolve(r);
        } catch (Exception e) { call.reject(String.valueOf(e.getMessage()), "UPLOAD"); }
    }

    @PluginMethod
    public void upChunk(PluginCall call) {
        try { NativeUpload.chunk(String.valueOf(call.getString("id")), Base64.decode(call.getString("data", ""), Base64.DEFAULT)); call.resolve(); }
        catch (Exception e) { NativeUpload.cancel(getContext(), call.getString("id")); call.reject("Falha ao preparar o envio: " + e.getMessage(), "IO"); }
    }

    @PluginMethod
    public void upGo(PluginCall call) {
        try { NativeUpload.go(getContext(), String.valueOf(call.getString("id"))); call.resolve(); }
        catch (Exception e) { call.reject(String.valueOf(e.getMessage()), "UPLOAD"); }
    }

    @PluginMethod
    public void upRetry(PluginCall call) {
        try { NativeUpload.retry(getContext(), String.valueOf(call.getString("id"))); call.resolve(); }
        catch (Exception e) { call.reject(String.valueOf(e.getMessage()), "UPLOAD"); }
    }

    @PluginMethod
    public void upCancel(PluginCall call) { NativeUpload.cancel(getContext(), call.getString("id")); call.resolve(); }

    @PluginMethod
    public void upList(PluginCall call) {
        JSObject r = new JSObject(); r.put("items", NativeUpload.list(getContext())); call.resolve(r);
    }

    // ── v7.54: o que veio do "Compartilhar" de outro app (ShareActivity) ──
    //   shareTake() → { items:[{ key, name, mime, size }], text, subject, target } ou {} ; evento "share" quando chega algo
    //   shareSend({ key, path, fields, prepare }) → { id } (vira um envio do NativeUpload); shareDiscard()
    //   shareTargets({ items:[{ id:"d:12"|"c:SERVIDOR:CANAL", label }] }) → atalhos de conversa no "Compartilhar" (Direct Share)
    @PluginMethod
    public void shareTake(PluginCall call) {
        JSObject o = ShareActivity.peek(getContext());
        call.resolve(o == null ? new JSObject() : o);
    }

    @PluginMethod
    public void shareSend(PluginCall call) {
        File f = ShareActivity.fileOf(getContext(), call.getString("key"));
        if (f == null) { call.reject("Esse arquivo compartilhado não está mais guardado. Compartilhe de novo.", "NOT_FOUND"); return; }
        try {
            NativeUpload.Job j = NativeUpload.fromFile(getContext(), f, call.getString("path"), call.getString("name"), call.getString("mime"),
                call.getObject("fields", new JSObject()), Boolean.TRUE.equals(call.getBoolean("prepare", true)));
            NativeUpload.go(getContext(), j.id);
            JSObject r = new JSObject(); r.put("id", j.id); call.resolve(r);
        } catch (Exception e) { call.reject(String.valueOf(e.getMessage()), "UPLOAD"); }
    }

    // ── v7.67: preferências da página para as configurações nativas (sons, vibração, voz nativa, mensagens temporárias, tema, avisos) ──
    @PluginMethod
    public void pagePrefs(PluginCall call) {
        JSObject o = call.getObject("prefs", null);
        try { PagePrefs.set(getContext(), o == null ? null : new org.json.JSONObject(o.toString())); } catch (Exception ignored) { }
        call.resolve();
    }

    // ── v7.64: figurinha do WhatsApp que chegou pelo "Compartilhar" → minhas figurinhas (o Android envia o arquivo direto) ──
    //   shareSticker({ key }) → { key, animated, sound, soundMs } da figurinha criada
    @PluginMethod
    public void shareSticker(PluginCall call) {
        final String key = call.getString("key");
        final Context ctx = getContext().getApplicationContext();
        new Thread(() -> {
            try {
                org.json.JSONObject o = VyStickers.createBlocking(ctx, readShare(ctx, key), "figurinha.webp", null, null, 0);
                call.resolve(new JSObject(o.toString()));
            } catch (ApiError e) { call.reject(String.valueOf(e.getMessage()), "STICKER"); }
            catch (Exception e) { call.reject("Não deu para criar a figurinha.", "STICKER"); }
        }, "vyron-sticker").start();
    }

    private static byte[] readShare(Context c, String key) throws Exception {
        File f = ShareActivity.fileOf(c, key);
        if (f == null) throw new ApiError(404, "Esse arquivo compartilhado não está mais guardado. Compartilhe de novo.");
        if (f.length() > VyStickers.MAX_BYTES) throw new ApiError(400, "A figurinha pode ter no máximo 1 MB.");
        try (java.io.FileInputStream in = new java.io.FileInputStream(f)) {
            byte[] b = new byte[(int) f.length()]; int n = 0, r;
            while (n < b.length && (r = in.read(b, n, b.length - n)) > 0) n += r;
            return n == b.length ? b : java.util.Arrays.copyOf(b, n);
        }
    }

    // ── v7.59: telas nativas (HomeActivity) ──
    //   nativeUi() → { on, wanted, crashedOff }; nativeUiSet({ on }); openNative({ serverId, channelId }) — Voltar da página
    @PluginMethod
    public void nativeUi(PluginCall call) {
        JSObject r = new JSObject();
        r.put("on", NatPrefs.on(getContext())); r.put("wanted", NatPrefs.wanted(getContext())); r.put("crashedOff", NatPrefs.takeCrashOff(getContext()));
        call.resolve(r);
    }

    @PluginMethod
    public void nativeUiSet(PluginCall call) { NatPrefs.set(getContext(), Boolean.TRUE.equals(call.getBoolean("on", true))); call.resolve(); }

    // ── v7.62: baixar direto para a pasta Downloads (o Android baixa do servidor; nada passa pela página) ──
    //   downloadFile({ id | path, name, mime }) — volta na hora; andamento e "Baixado" no aviso do Android
    @PluginMethod
    public void downloadFile(PluginCall call) {
        if (needsStoragePermission() && getPermissionState("storage") != PermissionState.GRANTED) { requestPermissionForAlias("storage", call, "downloadPerm"); return; }
        startDownload(call);
    }

    @PermissionCallback
    private void downloadPerm(PluginCall call) {
        if (getPermissionState("storage") == PermissionState.GRANTED) startDownload(call);
        else call.reject("Sem permissão para salvar arquivos. Libere em Configurações › Apps › VYRON › Permissões.", "DENIED");
    }

    private void startDownload(PluginCall call) {
        String path = call.getString("path");
        if (path == null || path.isEmpty()) { String id = call.getString("id", ""); path = "/api/files/" + (id == null ? "" : id.replaceAll("[^0-9]", "")); }
        if (!VyDownloads.INSTANCE.pathOk(path)) { call.reject("Download não permitido.", "PATH"); return; }
        String mime = call.getString("mime", "");
        if (mime == null || !MIME_OK.matcher(mime).matches()) mime = "application/octet-stream";
        VyDownloads.start(getContext(), path, cleanName(call.getString("name")), mime);
        call.resolve();
    }

    // ── v7.61: sala de voz/chamada nas telas nativas ──
    //   mediaState({ state }) (state = null: não está em nenhuma) ; nativeToast({ text }) ; evento "mediaCmd" { action, ... }
    @PluginMethod
    public void mediaState(PluginCall call) {
        try { NativeMedia.set(call.getData().isNull("state") ? null : call.getObject("state")); } catch (Exception e) { NativeMedia.set(null); }
        call.resolve();
    }

    @PluginMethod
    public void nativeToast(PluginCall call) { NativeMedia.toast(String.valueOf(call.getString("text", ""))); call.resolve(); }

    @PluginMethod
    public void openNative(PluginCall call) {
        if (!NatPrefs.on(getContext())) { call.reject("Telas nativas desligadas.", "OFF"); return; }
        Activity a = getActivity();
        try {
            if (Boolean.TRUE.equals(call.getBoolean("media", false))) NativeVm.Companion.openRoomOnShow();   // v7.61: começou uma chamada/sala com a página na frente
            HomeActivity.Companion.open(a != null ? a : getContext(), call.getInt("serverId", 0), call.getInt("channelId", 0), call.getLong("dmId", 0L));
            call.resolve();
        }
        catch (Exception e) { call.reject(String.valueOf(e.getMessage()), "OPEN"); }
    }

    @PluginMethod
    public void shareDiscard(PluginCall call) { ShareActivity.clear(getContext()); call.resolve(); }

    @PluginMethod
    public void shareTargets(PluginCall call) {
        try { ShareTargets.publish(getContext(), call.getArray("items", new com.getcapacitor.JSArray())); call.resolve(); }
        catch (Exception e) { call.reject(String.valueOf(e.getMessage()), "SHORTCUTS"); }
    }

    private void abort(String id) {
        if (id == null) return;
        Pending p = pending.remove(id);
        if (p == null) return;
        try { p.out.close(); } catch (Exception ignored) { }
        //noinspection ResultOfMethodCallIgnored
        p.file.delete();
    }

    /** Android 10+: Downloads/VYRON pelo MediaStore (sem permissão nenhuma). */
    @RequiresApi(Build.VERSION_CODES.Q)
    private String publishMediaStore(Pending p) throws Exception {
        ContentResolver cr = getContext().getContentResolver();
        ContentValues v = new ContentValues();
        v.put(MediaStore.MediaColumns.DISPLAY_NAME, p.name);
        v.put(MediaStore.MediaColumns.MIME_TYPE, p.mime);
        v.put(MediaStore.MediaColumns.RELATIVE_PATH, dlPath());
        v.put(MediaStore.MediaColumns.IS_PENDING, 1);
        Uri uri = cr.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, v);
        if (uri == null) throw new IllegalStateException("o sistema recusou criar o arquivo");
        try (InputStream in = new FileInputStream(p.file); OutputStream out = cr.openOutputStream(uri)) {
            if (out == null) throw new IllegalStateException("o sistema não abriu o arquivo");
            copy(in, out);
        } catch (Exception e) {
            cr.delete(uri, null, null);
            throw e;
        }
        ContentValues done = new ContentValues();
        done.put(MediaStore.MediaColumns.IS_PENDING, 0);
        cr.update(uri, done, null, null);
        return p.name;   // se já existir um igual, o próprio Android acrescenta (1), (2)...
    }

    /** Android 7 a 9: pasta pública Downloads/VYRON (com a permissão de gravação pedida antes). */
    @SuppressWarnings("deprecation")
    private String publishLegacy(Pending p) throws Exception {
        File dir = FOLDER.isEmpty() ? Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS) : new File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), FOLDER);
        if (!dir.isDirectory() && !dir.mkdirs()) throw new IllegalStateException("não deu para criar a pasta");
        File target = unique(dir, p.name);
        try (InputStream in = new FileInputStream(p.file); OutputStream out = new FileOutputStream(target)) { copy(in, out); }
        MediaScannerConnection.scanFile(getContext(), new String[] { target.getAbsolutePath() }, new String[] { p.mime }, null);
        return target.getName();
    }

    private static File unique(File dir, String name) {
        File f = new File(dir, name);
        if (!f.exists()) return f;
        int dot = name.lastIndexOf('.');
        String base = dot > 0 ? name.substring(0, dot) : name, ext = dot > 0 ? name.substring(dot) : "";
        for (int i = 1; i < 1000; i++) { f = new File(dir, base + " (" + i + ")" + ext); if (!f.exists()) return f; }
        return new File(dir, base + " " + UUID.randomUUID() + ext);
    }

    private static void copy(InputStream in, OutputStream out) throws Exception {
        byte[] buf = new byte[256 * 1024];
        int n;
        while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
    }

    /** nome vindo da página: sem pastas, sem caracteres proibidos, sem começar com ponto, até 120 caracteres */
    static String cleanName(String raw) {
        String n = raw == null ? "" : NAME_BAD.matcher(raw).replaceAll("_").trim();
        while (n.startsWith(".")) n = n.substring(1);
        if (n.length() > 120) {
            int dot = n.lastIndexOf('.');
            String ext = dot > 0 && n.length() - dot <= 10 ? n.substring(dot) : "";
            n = n.substring(0, 120 - ext.length()) + ext;
        }
        return n.isEmpty() ? "arquivo" : n;
    }
}
