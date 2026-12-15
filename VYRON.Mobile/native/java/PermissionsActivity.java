package br.com.vyronbr.app;

import android.Manifest;
import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageInfo;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Bundle;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.List;

/**
 * VYRON v7.44 — autorizações do Android numa tela nativa, na PRIMEIRA abertura depois de instalar e depois de cada
 * atualização (o Android não deixa nenhum app pedir na instalação desde o Android 6). Só aparece se faltar algo, e só
 * com o que falta: avisos, microfone, câmera, fone Bluetooth, chamada em tela cheia na tela bloqueada, sem limite de
 * bateria e o início automático da marca. Assim a chamada nunca para no meio para pedir o microfone.
 */
public class PermissionsActivity extends Activity {
    private static final String PREFS = "vyron.perms", KEY = "shownForVersion";
    private static final int REQ = 7442;
    private LinearLayout list;
    private boolean autostartDone;

    /** Falta alguma coisa e ainda não mostramos nesta versão do app? */
    static boolean needed(Context c) {
        SharedPreferences p = c.getSharedPreferences(PREFS, MODE_PRIVATE);
        if (p.getLong(KEY, -1) == versionCode(c)) return false;
        return !missing(c).isEmpty();
    }

    static long versionCode(Context c) {
        try {
            PackageInfo i = c.getPackageManager().getPackageInfo(c.getPackageName(), 0);
            return Build.VERSION.SDK_INT >= 28 ? i.getLongVersionCode() : i.versionCode;
        } catch (Exception e) { return 0; }
    }

    private static final class Item {
        final String id, title, why; final boolean ok; final String[] perms; final String setting;
        Item(String id, String title, String why, boolean ok, String[] perms, String setting) { this.id = id; this.title = title; this.why = why; this.ok = ok; this.perms = perms; this.setting = setting; }
    }

    private static List<Item> all(Context c) {
        List<Item> L = new ArrayList<>();
        L.add(new Item("notifications", "Avisos", "Para tocar nas chamadas e avisar de mensagens com o app fechado.", CallSettings.notifications(c),
            Build.VERSION.SDK_INT >= 33 ? new String[] { Manifest.permission.POST_NOTIFICATIONS } : null, "notifications"));
        L.add(new Item("mic", "Microfone", "Para falar nas chamadas e nas salas de voz.", CallSettings.mic(c), new String[] { Manifest.permission.RECORD_AUDIO }, null));
        L.add(new Item("camera", "Câmera", "Para as chamadas de vídeo e a câmera nas salas.", CallSettings.camera(c), new String[] { Manifest.permission.CAMERA }, null));
        if (Build.VERSION.SDK_INT >= 31)
            L.add(new Item("bluetooth", "Fone Bluetooth", "Para usar o fone ou o carro nas chamadas e atender por ele.", CallSettings.bluetooth(c), new String[] { Manifest.permission.BLUETOOTH_CONNECT }, null));
        if (Build.VERSION.SDK_INT >= 34)
            L.add(new Item("fullscreen", "Chamada na tela bloqueada", "Para a chamada aparecer em tela cheia com o celular bloqueado.", CallSettings.fullScreen(c), null, "fullscreen"));
        L.add(new Item("battery", "Sem limite de bateria", "Para o Android não atrasar as chamadas. Em \"Otimização de bateria\", escolha VYRON › Não otimizar.", CallSettings.battery(c), null, "battery"));
        return L;
    }
    private static List<Item> missing(Context c) {
        List<Item> m = new ArrayList<>();
        for (Item i : all(c)) if (!i.ok) m.add(i);
        return m;
    }

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().setStatusBarColor(0xFF0A0B0E);
        getWindow().setNavigationBarColor(0xFF0A0B0E);
        ScrollView sc = new ScrollView(this);
        sc.setBackgroundColor(0xFF0A0B0E);
        sc.setFillViewport(true);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(dp(22), dp(48), dp(22), dp(28));
        sc.addView(root);
        root.addView(text("Antes de começar", 26, Color.WHITE, true));
        TextView lead = text("Para as chamadas tocarem e a voz funcionar, o VYRON precisa destas autorizações do Android. Você pode mudar depois em Configurações › Notificações e som.", 15, 0xFFB5BAC1, false);
        lead.setPadding(0, dp(8), 0, dp(18));
        root.addView(lead);
        list = new LinearLayout(this);
        list.setOrientation(LinearLayout.VERTICAL);
        root.addView(list);
        View spacer = new View(this);
        root.addView(spacer, new LinearLayout.LayoutParams(1, 0, 1f));
        Button all = button("Permitir tudo", 0xFF23A55A);
        all.setOnClickListener(v -> askAll());
        root.addView(all, full(dp(52), dp(16)));
        Button later = button("Continuar", 0xFF2B2D31);
        later.setOnClickListener(v -> done());
        root.addView(later, full(dp(48), dp(10)));
        setContentView(sc);
    }

    @Override
    protected void onResume() { super.onResume(); render(); }   // voltou das configurações do Android: atualiza

    @Override
    public void onBackPressed() { done(); }

    private void render() {
        list.removeAllViews();
        for (Item i : all(this)) list.addView(row(i.title, i.why, i.ok, v -> ask(i)));
        if (CallSettings.hasAutostart())
            list.addView(row("Início automático", "Na sua marca de celular, libere o VYRON para iniciar sozinho (senão as chamadas podem não tocar com o app fechado).", autostartDone, v -> { autostartDone = true; CallSettings.open(this, "autostart"); }));
    }

    private void ask(Item i) {
        if (i.ok) return;
        if (i.perms != null && Build.VERSION.SDK_INT >= 23) {
            // já recusou com "não perguntar de novo": o Android não mostra a pergunta — abre a tela do app
            boolean blocked = false;
            for (String p : i.perms) if (!shouldShowRequestPermissionRationale(p) && getSharedPreferences(PREFS, MODE_PRIVATE).getBoolean("asked." + p, false)) blocked = true;
            if (blocked) { CallSettings.open(this, i.setting != null ? i.setting : ""); return; }
            for (String p : i.perms) getSharedPreferences(PREFS, MODE_PRIVATE).edit().putBoolean("asked." + p, true).apply();
            requestPermissions(i.perms, REQ);
            return;
        }
        if (i.setting != null) CallSettings.open(this, i.setting);
    }

    /** Pede todas as permissões do Android de uma vez; depois, o primeiro ajuste especial que faltar. */
    private void askAll() {
        List<String> perms = new ArrayList<>();
        for (Item i : missing(this)) if (i.perms != null) for (String p : i.perms) perms.add(p);
        if (!perms.isEmpty() && Build.VERSION.SDK_INT >= 23) {
            for (String p : perms) getSharedPreferences(PREFS, MODE_PRIVATE).edit().putBoolean("asked." + p, true).apply();
            requestPermissions(perms.toArray(new String[0]), REQ);
            return;
        }
        nextSetting();
    }

    private void nextSetting() {
        for (Item i : missing(this)) if (i.perms == null && i.setting != null) { CallSettings.open(this, i.setting); return; }
        if (CallSettings.hasAutostart() && !autostartDone) { autostartDone = true; CallSettings.open(this, "autostart"); return; }
        done();
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] perms, int[] results) {
        super.onRequestPermissionsResult(code, perms, results);
        render();
        if (code == REQ && perms.length > 1) nextSetting();   // veio do "Permitir tudo": segue para os ajustes especiais
    }

    private void done() {
        getSharedPreferences(PREFS, MODE_PRIVATE).edit().putLong(KEY, versionCode(this)).apply();
        if (CallSettings.notifications(this)) CallNotifier.ensureChannels(this);
        finish();
    }

    // ── tela ──
    private int dp(float v) { return Math.round(TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v, getResources().getDisplayMetrics())); }
    private LinearLayout.LayoutParams full(int h, int top) { LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, h); p.topMargin = top; return p; }
    private TextView text(String s, float sp, int color, boolean bold) {
        TextView t = new TextView(this);
        t.setText(s); t.setTextColor(color); t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        if (bold) t.setTypeface(Typeface.DEFAULT_BOLD);
        return t;
    }
    private Button button(String label, int color) {
        Button b = new Button(this);
        b.setText(label); b.setTextColor(Color.WHITE); b.setAllCaps(false); b.setTextSize(TypedValue.COMPLEX_UNIT_SP, 16);
        GradientDrawable bg = new GradientDrawable(); bg.setCornerRadius(dp(12)); bg.setColor(color);
        b.setBackground(bg);
        return b;
    }
    private View row(String title, String why, boolean ok, View.OnClickListener click) {
        LinearLayout r = new LinearLayout(this);
        r.setOrientation(LinearLayout.HORIZONTAL);
        r.setGravity(Gravity.CENTER_VERTICAL);
        r.setPadding(dp(14), dp(12), dp(12), dp(12));
        GradientDrawable bg = new GradientDrawable(); bg.setCornerRadius(dp(12)); bg.setColor(0xFF1A1C21);
        r.setBackground(bg);
        LinearLayout txt = new LinearLayout(this);
        txt.setOrientation(LinearLayout.VERTICAL);
        txt.addView(text(title, 16, Color.WHITE, true));
        txt.addView(text(why, 13, 0xFF9AA0A9, false));
        r.addView(txt, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
        if (ok) {
            TextView t = text("✔", 22, 0xFF23A55A, true);
            t.setPadding(dp(12), 0, dp(6), 0);
            r.addView(t);
        } else {
            Button b = button("Permitir", 0xFF5865F2);
            b.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14);
            b.setOnClickListener(click);
            LinearLayout.LayoutParams bp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, dp(40));
            bp.leftMargin = dp(10);
            r.addView(b, bp);
        }
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(10);
        r.setLayoutParams(lp);
        return r;
    }
}
