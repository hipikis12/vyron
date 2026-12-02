package br.com.vyronbr.app;

import android.app.Activity;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;

import com.getcapacitor.JSObject;

/**
 * VYRON v7.79 — volta do "Entrar com Google" pelo app Android. O login acontece numa aba do Chrome (o Google não deixa entrar pelo
 * navegador embutido do app); no fim, o servidor abre vyron://google?r=…&code=… (intent:// com o pacote do VYRON).
 * Esta tela invisível só repassa o resultado para a página (que troca o código + o verificador que só ela tem pela sessão)
 * e traz o app para a frente, fechando a aba do Chrome. O código sozinho não vale nada.
 */
public class GoogleBackActivity extends Activity {
    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        Uri u = getIntent() == null ? null : getIntent().getData();
        if (u != null && "vyron".equals(u.getScheme()) && "google".equals(u.getHost())) {
            String r = clean(u.getQueryParameter("r"), 20, "[a-z-]*");
            String code = clean(u.getQueryParameter("code"), 100, "[A-Za-z0-9_-]*");
            JSObject d = new JSObject(); d.put("r", r); d.put("code", code);
            VyronNativePlugin.emit("googleBack", d, true);
        }
        Intent i = new Intent(this, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        try { startActivity(i); } catch (Exception ignored) { }
        finish();
    }

    private static String clean(String v, int max, String re) {
        if (v == null || v.length() > max || !v.matches(re)) return "";
        return v;
    }
}
