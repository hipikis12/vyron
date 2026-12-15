package br.com.vyronbr.app;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.webkit.CookieManager;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import com.getcapacitor.CapConfig;
import com.getcapacitor.JSObject;

import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;

/**
 * VYRON v7.44 — tela de CHAMADA RECEBIDA nativa (sem a página web): abre na hora por cima da tela bloqueada (aviso em tela
 * cheia), com a foto e o nome de quem liga, Atender e Recusar. Antes a tela cheia abria o app inteiro (a página) só para
 * mostrar a chamada — lento e, com o app fechado, às vezes a chamada acabava antes de aparecer.
 *  • Atender → abre o VYRON já atendendo (MainActivity, ACTION_ANSWER).
 *  • Recusar → direto no servidor (CallServer), sem abrir o app.
 * O toque continua sendo o do aviso do Android (canal "Chamadas"); a tela fecha sozinha quando a chamada acaba.
 */
public class IncomingCallActivity extends Activity {
    private static volatile IncomingCallActivity current;
    private long conv;
    private String callId = "", name = "", fromUserId = "", avatar = "";
    private final Handler ui = new Handler(Looper.getMainLooper());

    /** A chamada acabou (atendida em outro aparelho, desistiram, tempo esgotado): fecha a tela se for desta conversa. */
    static void close(long conversationId) {
        IncomingCallActivity a = current;
        if (a != null && (conversationId <= 0 || a.conv == conversationId)) a.runOnUiThread(a::finish);
    }

    static Intent intent(Context ctx, long conv, String callId, String name, String fromUserId, String avatar, boolean video) {
        return new Intent(ctx, IncomingCallActivity.class)
            .setFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_NO_USER_ACTION)
            .putExtra("conversationId", conv).putExtra("callId", callId).putExtra("fromName", name)
            .putExtra("fromUserId", fromUserId).putExtra("fromAvatar", avatar).putExtra("video", video);
    }

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1) { setShowWhenLocked(true); setTurnScreenOn(true); }
        else getWindow().addFlags(WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED | WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        getWindow().setStatusBarColor(0xFF0A0B0E);
        getWindow().setNavigationBarColor(0xFF0A0B0E);
        read(getIntent());
        build();
        current = this;
        ui.postDelayed(this::finish, 42_000);   // o toque da central de chamadas dura 40 s
    }

    @Override
    protected void onNewIntent(Intent i) { super.onNewIntent(i); read(i); build(); }

    @Override
    protected void onDestroy() { if (current == this) current = null; ui.removeCallbacksAndMessages(null); super.onDestroy(); }

    @Override
    public void onBackPressed() { moveTaskToBack(true); }   // voltar não recusa: a chamada continua tocando no aviso

    private void read(Intent i) {
        conv = i.getLongExtra("conversationId", 0);
        callId = str(i.getStringExtra("callId"));
        name = str(i.getStringExtra("fromName"));
        fromUserId = str(i.getStringExtra("fromUserId"));
        avatar = str(i.getStringExtra("fromAvatar"));
        if (name.isEmpty()) name = "Alguém";
    }

    private static String str(String s) { return s == null ? "" : s; }
    private int dp(float v) { return Math.round(TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v, getResources().getDisplayMetrics())); }

    private void build() {
        boolean video = getIntent().getBooleanExtra("video", false);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setGravity(Gravity.CENTER_HORIZONTAL);
        root.setBackgroundColor(0xFF0A0B0E);
        root.setPadding(dp(24), dp(72), dp(24), dp(56));

        TextView app = text("VYRON", 13, 0xFF8B93A1, false);
        app.setLetterSpacing(0.2f);
        root.addView(app);

        FrameLayout av = new FrameLayout(this);
        LinearLayout.LayoutParams avp = new LinearLayout.LayoutParams(dp(132), dp(132));
        avp.topMargin = dp(48);
        GradientDrawable circle = new GradientDrawable();
        circle.setShape(GradientDrawable.OVAL);
        circle.setColor(colorOf(fromUserId));
        av.setBackground(circle);
        TextView initial = text(name.substring(0, 1).toUpperCase(), 52, Color.WHITE, true);
        initial.setGravity(Gravity.CENTER);
        av.addView(initial, new FrameLayout.LayoutParams(FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT));
        ImageView photo = new ImageView(this);
        photo.setScaleType(ImageView.ScaleType.CENTER_CROP);
        photo.setClipToOutline(true);
        photo.setBackground(circle);
        photo.setVisibility(View.GONE);
        av.addView(photo, new FrameLayout.LayoutParams(FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT));
        root.addView(av, avp);
        loadPhoto(photo);

        TextView who = text(name, 30, Color.WHITE, true);
        who.setGravity(Gravity.CENTER);
        LinearLayout.LayoutParams wp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        wp.topMargin = dp(24);
        root.addView(who, wp);
        TextView sub = text(video ? "Chamada de vídeo pelo VYRON" : "Chamada pelo VYRON", 16, 0xFFB5BAC1, false);
        sub.setGravity(Gravity.CENTER);
        root.addView(sub);

        View spacer = new View(this);
        root.addView(spacer, new LinearLayout.LayoutParams(1, 0, 1f));

        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER);
        row.addView(button("Recusar", 0xFFE5222E, v -> decline()));
        View gap = new View(this);
        row.addView(gap, new LinearLayout.LayoutParams(dp(72), 1));
        row.addView(button("Atender", 0xFF23A55A, v -> answer()));
        root.addView(row);
        setContentView(root);
    }

    private TextView text(String s, float sp, int color, boolean bold) {
        TextView t = new TextView(this);
        t.setText(s); t.setTextColor(color); t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        if (bold) t.setTypeface(Typeface.DEFAULT_BOLD);
        t.setMaxLines(2);
        return t;
    }

    private View button(String label, int color, View.OnClickListener click) {
        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        col.setGravity(Gravity.CENTER_HORIZONTAL);
        TextView b = text("📞", 30, Color.WHITE, false);
        b.setGravity(Gravity.CENTER);
        GradientDrawable bg = new GradientDrawable();
        bg.setShape(GradientDrawable.OVAL);
        bg.setColor(color);
        b.setBackground(bg);
        if (label.equals("Recusar")) b.setRotation(135);
        b.setOnClickListener(click);
        b.setContentDescription(label);
        col.addView(b, new LinearLayout.LayoutParams(dp(76), dp(76)));
        TextView l = text(label, 14, 0xFFDBDEE1, false);
        l.setGravity(Gravity.CENTER);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(10);
        col.addView(l, lp);
        return col;
    }

    private static int colorOf(String uid) {
        int[] c = { 0xFFE5222E, 0xFF757E8A, 0xFF3BA55C, 0xFFFAA61A, 0xFF5865F2, 0xFFEB459E };
        int n = 0; try { n = Integer.parseInt(uid); } catch (Exception ignored) { }
        return c[((n % 6) + 6) % 6];
    }

    /** Foto de quem liga (só do próprio servidor do VYRON, com a sessão do app). */
    private void loadPhoto(ImageView img) {
        final String a = avatar;
        if (a.isEmpty() || !(a.startsWith("/") && !a.startsWith("//"))) return;
        final Context app = getApplicationContext();
        new Thread(() -> {
            HttpURLConnection c = null;
            try {
                String origin = CallServer.origin(CapConfig.loadDefault(app).getServerUrl());
                if (origin == null) return;
                c = (HttpURLConnection) new URL(origin + a).openConnection();
                c.setConnectTimeout(5000); c.setReadTimeout(5000);
                String cookie = CookieManager.getInstance().getCookie(origin);
                if (cookie != null) c.setRequestProperty("Cookie", cookie);
                if (c.getResponseCode() != 200 || c.getContentLength() > 4_000_000) return;
                Bitmap bmp;
                try (InputStream in = c.getInputStream()) { bmp = BitmapFactory.decodeStream(in); }
                if (bmp == null) return;
                final Bitmap fb = bmp;
                ui.post(() -> { img.setImageBitmap(fb); img.setVisibility(View.VISIBLE); });
            } catch (Exception ignored) {
            } finally { if (c != null) c.disconnect(); }
        }, "vyron-call-photo").start();
    }

    private void answer() {
        CallNotifier.cancel(this, conv);
        startActivity(new Intent(this, MainActivity.class).setAction(CallNotifier.ACTION_ANSWER)
            .setFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP)
            .putExtra("conversationId", conv).putExtra("callId", callId).putExtra("fromName", name).putExtra("fromUserId", fromUserId));
        finish();
    }

    private void decline() {
        CallNotifier.cancel(this, conv);
        CallServer.decline(this, callId);
        try { VyronTelecom.rejected(conv); } catch (Throwable ignored) { }
        JSObject d = new JSObject(); d.put("action", "decline"); d.put("conversationId", conv); d.put("callId", callId);
        VyronNativePlugin.emit("callAction", d, false);
        finish();
    }
}
