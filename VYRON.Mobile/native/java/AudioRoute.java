package br.com.vyronbr.app;

import android.content.Context;
import android.media.AudioDeviceCallback;
import android.media.AudioDeviceInfo;
import android.media.AudioManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;

import com.getcapacitor.JSArray;
import com.getcapacitor.JSObject;

import java.util.List;

/**
 * VYRON v6.94 — por onde sai o som da sala/chamada: alto-falante, fone do ouvido (como ligação), fone com fio/USB ou
 * Bluetooth. O WebView toca a voz no modo "conversa" do Android; aqui escolhemos o aparelho dessa conversa — vale para
 * a voz do WebView, porque é tudo o mesmo app.
 *
 * Android 12+: setCommunicationDevice (o jeito novo, por aparelho). Antes: alto-falante liga/desliga e Bluetooth SCO.
 * "auto" = o Android escolhe (fone conectado > Bluetooth > alto-falante, como sempre foi).
 * Quando um fone entra ou sai, a página recebe o evento "audioRoutes" com a lista nova.
 */
final class AudioRoute {
    private AudioRoute() { }

    /** escolha da pessoa ("auto", "speaker", "earpiece", "wired", "bluetooth" ou "dev:<id>" no Android 12+) */
    private static volatile String chosen = "auto";
    private static boolean watching;

    private static AudioManager am(Context ctx) { return (AudioManager) ctx.getApplicationContext().getSystemService(Context.AUDIO_SERVICE); }

    private static String kindOf(int type) {
        switch (type) {
            case AudioDeviceInfo.TYPE_BUILTIN_SPEAKER: return "speaker";
            case AudioDeviceInfo.TYPE_BUILTIN_EARPIECE: return "earpiece";
            case AudioDeviceInfo.TYPE_WIRED_HEADSET:
            case AudioDeviceInfo.TYPE_WIRED_HEADPHONES:
            case AudioDeviceInfo.TYPE_USB_HEADSET: return "wired";
            case AudioDeviceInfo.TYPE_BLUETOOTH_SCO: return "bluetooth";
            case AudioDeviceInfo.TYPE_HEARING_AID: return "hearing";
            default:
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S && type == AudioDeviceInfo.TYPE_BLE_HEADSET) return "bluetooth";
                return null;
        }
    }

    private static String label(String kind, CharSequence product) {
        String p = product == null ? "" : product.toString().trim();
        switch (kind) {
            case "speaker": return "Alto-falante";
            case "earpiece": return "Fone do celular (como ligação)";
            case "wired": return "Fone com fio";
            case "bluetooth": return p.isEmpty() || p.equalsIgnoreCase(Build.MODEL) ? "Bluetooth" : "Bluetooth • " + p;
            case "hearing": return "Aparelho auditivo";
            default: return kind;
        }
    }

    static JSObject list(Context ctx) {
        AudioManager a = am(ctx);
        JSArray arr = new JSArray();
        String active = "";
        if (a != null && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            AudioDeviceInfo cur = a.getCommunicationDevice();
            for (AudioDeviceInfo d : a.getAvailableCommunicationDevices()) {
                String k = kindOf(d.getType()); if (k == null) continue;
                JSObject o = new JSObject();
                o.put("id", "dev:" + d.getId()); o.put("kind", k); o.put("name", label(k, d.getProductName()));
                boolean on = cur != null && cur.getId() == d.getId();
                o.put("active", on); if (on) active = "dev:" + d.getId();
                arr.put(o);
            }
        } else if (a != null) {
            boolean wired = false, bt = false;
            for (AudioDeviceInfo d : a.getDevices(AudioManager.GET_DEVICES_OUTPUTS)) {
                String k = kindOf(d.getType());
                if ("wired".equals(k)) wired = true;
                if ("bluetooth".equals(k)) bt = true;
            }
            @SuppressWarnings("deprecation") boolean spk = a.isSpeakerphoneOn();
            @SuppressWarnings("deprecation") boolean sco = a.isBluetoothScoOn();
            String now = sco ? "bluetooth" : spk ? "speaker" : wired ? "wired" : "earpiece";
            for (String k : new String[] { "speaker", wired ? "wired" : "earpiece", bt ? "bluetooth" : null }) {
                if (k == null) continue;
                JSObject o = new JSObject(); o.put("id", k); o.put("kind", k); o.put("name", label(k, null));
                o.put("active", k.equals(now)); if (k.equals(now)) active = k;
                arr.put(o);
            }
        }
        JSObject r = new JSObject();
        r.put("routes", arr); r.put("active", active); r.put("chosen", chosen);
        return r;
    }

    /** escolhe a saída; false = não existe agora */
    @SuppressWarnings("deprecation")
    static boolean select(Context ctx, String id) {
        AudioManager a = am(ctx);
        if (a == null || id == null) return false;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            if ("auto".equals(id)) { a.clearCommunicationDevice(); chosen = "auto"; return true; }
            if (!id.startsWith("dev:")) return false;
            int want;
            try { want = Integer.parseInt(id.substring(4)); } catch (NumberFormatException e) { return false; }
            List<AudioDeviceInfo> all = a.getAvailableCommunicationDevices();
            for (AudioDeviceInfo d : all) {
                if (d.getId() != want) continue;
                if (!a.setCommunicationDevice(d)) return false;
                chosen = id; return true;
            }
            return false;
        }
        switch (id) {
            case "auto":
                a.stopBluetoothSco(); a.setBluetoothScoOn(false); a.setSpeakerphoneOn(false); chosen = "auto"; return true;
            case "speaker":
                a.stopBluetoothSco(); a.setBluetoothScoOn(false); a.setSpeakerphoneOn(true); chosen = id; return true;
            case "earpiece": case "wired":
                a.stopBluetoothSco(); a.setBluetoothScoOn(false); a.setSpeakerphoneOn(false); chosen = id; return true;
            case "bluetooth":
                a.setSpeakerphoneOn(false); a.startBluetoothSco(); a.setBluetoothScoOn(true); chosen = id; return true;
            default: return false;
        }
    }

    /**
     * v6.96 (voz nativa): no automático, a saída de uma sala em grupo — Bluetooth, senão fone com fio/USB, senão o
     * alto-falante (no modo "conversa" o Android usaria o fone do ouvido, como numa ligação).
     */
    @SuppressWarnings("deprecation")
    static void applyDefault(Context ctx) {
        AudioManager a = am(ctx);
        if (a == null || !"auto".equals(chosen)) return;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            AudioDeviceInfo bt = null, wired = null, spk = null;
            for (AudioDeviceInfo d : a.getAvailableCommunicationDevices()) {
                String k = kindOf(d.getType());
                if ("bluetooth".equals(k) && bt == null) bt = d;
                else if ("wired".equals(k) && wired == null) wired = d;
                else if ("speaker".equals(k)) spk = d;
            }
            AudioDeviceInfo pick = bt != null ? bt : wired != null ? wired : spk;
            if (pick != null) a.setCommunicationDevice(pick);
            return;
        }
        boolean wired = false, bt = false;
        for (AudioDeviceInfo d : a.getDevices(AudioManager.GET_DEVICES_OUTPUTS)) {
            String k = kindOf(d.getType());
            if ("wired".equals(k)) wired = true;
            if ("bluetooth".equals(k)) bt = true;
        }
        if (bt) { a.setSpeakerphoneOn(false); a.startBluetoothSco(); a.setBluetoothScoOn(true); }
        else a.setSpeakerphoneOn(!wired);
    }

    /** v6.96: saiu da sala (voz nativa) — devolve a saída ao Android */
    @SuppressWarnings("deprecation")
    static void release(Context ctx) {
        AudioManager a = am(ctx);
        if (a == null) return;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) { a.clearCommunicationDevice(); return; }
        a.stopBluetoothSco(); a.setBluetoothScoOn(false); a.setSpeakerphoneOn(false);
    }

    /** fone/Bluetooth entrou ou saiu: avisa a página; se a saída escolhida sumiu, volta para o automático */
    static synchronized void watch(Context ctx) {
        if (watching) return;
        AudioManager a = am(ctx);
        if (a == null) return;
        final Context app = ctx.getApplicationContext();
        a.registerAudioDeviceCallback(new AudioDeviceCallback() {
            @Override public void onAudioDevicesAdded(AudioDeviceInfo[] added) { changed(app); }
            @Override public void onAudioDevicesRemoved(AudioDeviceInfo[] removed) { changed(app); }
        }, new Handler(Looper.getMainLooper()));
        watching = true;
    }

    private static void changed(Context ctx) {
        String c = chosen;
        if (c.startsWith("dev:") && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            AudioManager a = am(ctx);
            boolean still = false;
            if (a != null) for (AudioDeviceInfo d : a.getAvailableCommunicationDevices()) if (("dev:" + d.getId()).equals(c)) still = true;
            if (!still) { if (a != null) a.clearCommunicationDevice(); chosen = "auto"; }
        }
        if (NativeVoice.getRunning()) applyDefault(ctx);   // v6.96: o fone entrou/saiu no meio da sala (voz nativa)
        VyronNativePlugin.emit("audioRoutes", list(ctx), false);
    }
}
