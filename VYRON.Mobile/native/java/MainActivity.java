package br.com.vyronbr.app;

import android.os.Bundle;
import android.view.View;
import android.webkit.WebSettings;
import android.webkit.WebView;

import androidx.core.graphics.Insets;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowInsetsCompat;

import com.getcapacitor.BridgeActivity;

/**
 * VYRON v6.81 — app Android. É a casca do Capacitor abrindo a versão web do servidor (server.url no
 * capacitor.config.json). Nenhuma chave nem segredo fica aqui: tudo que é secreto continua só no servidor.
 * Copiado para android/app/src/main/java/br/com/vyronbr/app/ pelo scripts/patch-android.mjs.
 */
public class MainActivity extends BridgeActivity {
    @Override
    public void onCreate(Bundle savedInstanceState) {
        registerPlugin(VyronNativePlugin.class);   // salvar anexos em Downloads/VYRON (antes do super.onCreate)
        super.onCreate(savedInstanceState);

        WebView web = getBridge().getWebView();
        WebSettings s = web.getSettings();
        // toque de chamada recebida e a voz da sala tocam sem precisar tocar na tela antes
        s.setMediaPlaybackRequiresUserGesture(false);
        // a página vem só do servidor (https): nada de abrir arquivos do aparelho por file:// nem localização
        s.setAllowFileAccess(false);
        s.setGeolocationEnabled(false);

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
    }
}
