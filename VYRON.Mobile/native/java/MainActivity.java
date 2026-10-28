package br.com.vyronbr.app;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.media.AudioAttributes;
import android.media.RingtoneManager;
import android.os.Build;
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
 * v6.82: canais de aviso (mensagens, chamadas, salas de voz) — a pessoa liga/desliga cada um nas configurações do Android.
 */
public class MainActivity extends BridgeActivity {
    @Override
    public void onCreate(Bundle savedInstanceState) {
        registerPlugin(VyronNativePlugin.class);   // salvar anexos em Downloads/VYRON (antes do super.onCreate)
        super.onCreate(savedInstanceState);
        createChannels();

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

    /** Os ids batem com o "channel_id" que o servidor manda (FcmProtocol.Message). Criar de novo não muda o que a pessoa ajustou. */
    private void createChannels() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return;
        NotificationManager nm = getSystemService(NotificationManager.class);
        if (nm == null) return;

        NotificationChannel msgs = new NotificationChannel("mensagens", "Mensagens e menções", NotificationManager.IMPORTANCE_HIGH);
        msgs.setDescription("Mensagens diretas e quando alguém te menciona");
        msgs.setLockscreenVisibility(Notification.VISIBILITY_PRIVATE);
        msgs.enableVibration(true);

        NotificationChannel calls = new NotificationChannel("chamadas", "Chamadas", NotificationManager.IMPORTANCE_HIGH);
        calls.setDescription("Alguém está te ligando pelo VYRON");
        calls.setLockscreenVisibility(Notification.VISIBILITY_PRIVATE);
        calls.enableVibration(true);
        calls.setVibrationPattern(new long[] { 0, 600, 400, 600, 400, 600 });
        calls.setSound(RingtoneManager.getDefaultUri(RingtoneManager.TYPE_RINGTONE), new AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_NOTIFICATION_RINGTONE).setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build());

        NotificationChannel rooms = new NotificationChannel("salas", "Salas de voz", NotificationManager.IMPORTANCE_DEFAULT);
        rooms.setDescription("Quando alguém entra numa sala de voz dos seus servidores");
        rooms.setLockscreenVisibility(Notification.VISIBILITY_PRIVATE);

        nm.createNotificationChannel(msgs);
        nm.createNotificationChannel(calls);
        nm.createNotificationChannel(rooms);
    }
}
