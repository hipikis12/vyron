package br.com.vyronbr.app;

import android.Manifest;
import android.app.Activity;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.os.PowerManager;
import android.provider.Settings;

import androidx.core.app.NotificationManagerCompat;
import androidx.core.content.ContextCompat;

import com.getcapacitor.JSObject;

import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/**
 * VYRON v7.42→v7.44 — o que o Android precisa liberar para as chamadas e a voz funcionarem (avisos, microfone, câmera,
 * fone Bluetooth, tela cheia na tela bloqueada, sem limite de bateria) e as telas de ajuste certas para cada um.
 * Usado pela tela de autorizações (PermissionsActivity) e pela página (Configurações › Notificações e som).
 */
final class CallSettings {
    private CallSettings() { }

    static boolean granted(Context c, String p) { return ContextCompat.checkSelfPermission(c, p) == PackageManager.PERMISSION_GRANTED; }

    static boolean notifications(Context c) {
        if (Build.VERSION.SDK_INT >= 33 && !granted(c, Manifest.permission.POST_NOTIFICATIONS)) return false;
        return NotificationManagerCompat.from(c).areNotificationsEnabled();
    }
    static boolean callChannel(Context c) {
        if (Build.VERSION.SDK_INT < 26) return true;
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        NotificationChannel ch = nm == null ? null : nm.getNotificationChannel(CallNotifier.CHANNEL_CALLS);
        return ch == null || ch.getImportance() >= NotificationManager.IMPORTANCE_HIGH;
    }
    static boolean mic(Context c) { return granted(c, Manifest.permission.RECORD_AUDIO); }
    static boolean camera(Context c) { return granted(c, Manifest.permission.CAMERA); }
    static boolean bluetooth(Context c) { return Build.VERSION.SDK_INT < 31 || granted(c, Manifest.permission.BLUETOOTH_CONNECT); }
    static boolean fullScreen(Context c) { return CallNotifier.canFullScreen(c); }
    static boolean battery(Context c) {
        if (Build.VERSION.SDK_INT < 23) return true;
        PowerManager pm = (PowerManager) c.getSystemService(Context.POWER_SERVICE);
        return pm == null || pm.isIgnoringBatteryOptimizations(c.getPackageName());
    }
    static String brand() { return Build.MANUFACTURER == null ? "" : Build.MANUFACTURER.toLowerCase(Locale.ROOT); }

    static JSObject status(Context c) {
        JSObject r = new JSObject();
        r.put("notifications", notifications(c));
        r.put("callChannel", callChannel(c));
        r.put("fullScreen", fullScreen(c));
        r.put("battery", battery(c));
        r.put("mic", mic(c));
        r.put("camera", camera(c));
        r.put("bluetooth", bluetooth(c));
        r.put("telecom", VyronTelecom.supported());
        r.put("manufacturer", brand());
        r.put("sdk", Build.VERSION.SDK_INT);
        return r;
    }

    static final String[][] AUTOSTART = {
        { "xiaomi", "com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity" },
        { "redmi", "com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity" },
        { "poco", "com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity" },
        { "oppo", "com.coloros.safecenter", "com.coloros.safecenter.permission.startup.StartupAppListActivity" },
        { "realme", "com.coloros.safecenter", "com.coloros.safecenter.startupapp.StartupAppListActivity" },
        { "vivo", "com.iqoo.secure", "com.iqoo.secure.ui.phoneoptimize.AddWhiteListActivity" },
        { "huawei", "com.huawei.systemmanager", "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity" },
        { "honor", "com.huawei.systemmanager", "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity" },
        { "samsung", "com.samsung.android.lool", "com.samsung.android.sm.battery.ui.BatteryActivity" },
        { "asus", "com.asus.mobilemanager", "com.asus.mobilemanager.MainActivity" },
    };
    /** Marca com tela de "início automático" conhecida? */
    static boolean hasAutostart() { String m = brand(); for (String[] k : AUTOSTART) if (m.contains(k[0])) return true; return false; }

    /** Abre o ajuste: fullscreen | battery | autostart | channel | notifications. Por último, a tela do app nas configurações. */
    static boolean open(Activity a, String what) {
        if (a == null) return false;
        String pkg = a.getPackageName();
        List<Intent> tries = new ArrayList<>();
        switch (what == null ? "" : what) {
            case "fullscreen":
                if (Build.VERSION.SDK_INT >= 34) tries.add(new Intent(Settings.ACTION_MANAGE_APP_USE_FULL_SCREEN_INTENT, Uri.parse("package:" + pkg)));
                break;
            case "battery":
                // a lista "Otimização de bateria" (sem pedir a permissão especial — a Play só libera para poucos tipos de app)
                if (Build.VERSION.SDK_INT >= 23) tries.add(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS));
                break;
            case "autostart": {
                String m = brand();
                for (String[] k : AUTOSTART) if (m.contains(k[0])) tries.add(new Intent().setComponent(new ComponentName(k[1], k[2])));
                break;
            }
            case "channel":
                if (Build.VERSION.SDK_INT >= 26) tries.add(new Intent(Settings.ACTION_CHANNEL_NOTIFICATION_SETTINGS)
                    .putExtra(Settings.EXTRA_APP_PACKAGE, pkg).putExtra(Settings.EXTRA_CHANNEL_ID, CallNotifier.CHANNEL_CALLS));
                break;
            case "notifications":
                if (Build.VERSION.SDK_INT >= 26) tries.add(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, pkg));
                break;
            default: break;
        }
        tries.add(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + pkg)));
        for (Intent i : tries) {
            try { a.startActivity(i); return true; } catch (Exception ignored) { }
        }
        return false;
    }
}
