// VYRON v6.81 — deixa o projeto android/ (gerado pelo "cap add android") do jeito do VYRON.
// Pode rodar quantas vezes quiser: só muda o que falta. Roda sozinho no "npm run android:setup" e "npm run android:sync".
//
//  • copia o MainActivity e o plugin VyronNative (native/java) e os XML de segurança (native/res/xml)
//  • manifesto: microfone/câmera para voz e vídeo, sem backup do app (o cookie da sessão não vai para a nuvem),
//    só HTTPS, e gravação em Downloads só no Android 9 ou mais antigo
//  • versão do app = "version" do package.json (6.81.0 → versionName 6.81.0, versionCode 68100)
//  • assinatura da versão de lançamento SÓ por variáveis de ambiente (a chave nunca entra no repositório)
//  • VYRON_SERVER_URL=https://outro.dominio (opcional): aponta este build para outro servidor (ex.: teste)
//  • v6.82: avisos (FCM) — ícone, cor e canal padrão no manifesto; copia o google-services.json se você tiver um
//    (VYRON.Mobile/google-services.json ou o caminho em VYRON_GOOGLE_SERVICES). Ele fica fora do Git.
//  • v6.83: serviço de voz em primeiro plano (microphone/mediaPlayback), chamada recebida (VyronMessagingService no
//    lugar do serviço do plugin de push, tela cheia) e o firebase-messaging no app para compilar esse serviço.
//  • v6.90: bloqueio do app (androidx.biometric) — ver native/java/AppLock.java
//  • v6.87: ícone do VYRON (adaptativo, monocromático e o antigo) e tela de abertura escura com o "V" (native/icons,
//    gerados por tools/android-icons/make-icons.mjs) no lugar do ícone padrão do Capacitor
//  • v6.84: transmitir a tela do celular (ScreenCaptureService do tipo mediaProjection) e o androidx.webkit no app
//    (canal binário dos quadros até a página).
//  • v6.94: tela nativa — SDK do LiveKit para Android (io.livekit:livekit-android) e Kotlin no app (LiveScreen.kt).
//    O JitPack entra só para o grupo com.github.davidliu (o audioswitch que o LiveKit usa), nada mais vem de lá.
import { readFileSync, writeFileSync, existsSync, mkdirSync, copyFileSync, readdirSync, unlinkSync } from "node:fs";
import { join, dirname } from "node:path";
import { fileURLToPath } from "node:url";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const android = join(root, "android");
const fail = msg => { console.error("✕ " + msg); process.exit(1); };
const ok = msg => console.log("✔ " + msg);

if (!existsSync(android)) fail("A pasta android/ não existe. Rode primeiro: npm run android:setup");

const cfg = JSON.parse(readFileSync(join(root, "capacitor.config.json"), "utf8"));
const pkg = JSON.parse(readFileSync(join(root, "package.json"), "utf8"));
const appId = cfg.appId;
if (!/^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$/.test(appId)) fail("appId inválido no capacitor.config.json: " + appId);

// ── servidor: só https, só o endereço (sem caminho, porta, ? ou #) ──
// Com caminho/porta/# o Android não injeta a ponte do Capacitor do jeito novo (addDocumentStartJavaScript) e cai no
// modo antigo, que repassa a página sem os cabeçalhos de segurança (CSP) do servidor. Por isso a regra é rígida.
function serverOrigin(raw) {
  let u;
  try { u = new URL(raw); } catch { fail("VYRON_SERVER_URL inválido: " + raw); }
  if (u.protocol !== "https:") fail("O servidor precisa ser https:// (" + raw + ")");
  if (u.port || u.username || u.password || u.search || u.hash || (u.pathname && u.pathname !== "/"))
    fail("Use só o endereço do servidor, sem caminho, porta, ? ou # (ex.: https://vyronbr.com.br). Recebido: " + raw);
  return u.origin;
}
const server = serverOrigin(process.env.VYRON_SERVER_URL || cfg.server.url);

const assets = join(android, "app", "src", "main", "assets");
const capJson = join(assets, "capacitor.config.json");
if (!existsSync(capJson)) fail("android/app/src/main/assets/capacitor.config.json não existe. Rode: npx cap sync android");
const live = JSON.parse(readFileSync(capJson, "utf8"));
live.server = Object.assign({}, live.server, { url: server, cleartext: false });
writeFileSync(capJson, JSON.stringify(live, null, 2) + "\n");
const erro = join(assets, "public", "erro.html");
if (existsSync(erro)) writeFileSync(erro, readFileSync(erro, "utf8").replace(/href="https:\/\/[^"]*"/, 'href="' + server + '/app/"'));
ok("servidor: " + server + (process.env.VYRON_SERVER_URL ? " (VYRON_SERVER_URL)" : ""));

// ── v7.73: desenhos dos itens do Arsenal para as telas nativas (o MESMO items.js da página → SVG prontos num JSON) ──
{
  const src = join(root, "..", "VYRON.Server", "wwwroot", "shared", "items.js");
  if (!existsSync(src)) fail("Não achei VYRON.Server/wwwroot/shared/items.js (desenhos do Arsenal)");
  const code = readFileSync(src, "utf8");
  const vm = await import("node:vm");
  const stub = { appendChild() {}, adoptedStyleSheets: [], createElement: () => ({}) };
  const sandbox = { window: {}, document: Object.assign(stub, { head: stub, documentElement: stub }), CSSStyleSheet: class { replaceSync() {} }, Math, Object, String, Number, Array, JSON };
  vm.runInNewContext(code, sandbox, { timeout: 5000 });
  const I = sandbox.window.VyItems;
  if (!I || typeof I.art !== "function") fail("items.js não expôs VyItems.art");
  const ids = [...new Set([...code.matchAll(/"((?:frame|pet|banner|entry)\.[a-z0-9_]+)"/g)].map(m => m[1]))];
  const art = {};
  for (const id of ids) {
    let svg = id.startsWith("frame.") ? I.frameSvg(id) : id.startsWith("pet.") ? I.petSvg(id, 96) : id.startsWith("banner.") ? I.bannerSvg(id) : I.art(id, 96);
    const m = /<svg[\s\S]*<\/svg>/.exec(svg || ""); if (!m) continue;
    svg = m[0].replace(/<svg /, '<svg xmlns="http://www.w3.org/2000/svg" ');
    art[id] = svg;
  }
  const badges = {}; for (const [k, v] of Object.entries(I.BADGES || {})) badges[k] = { label: v.label, bg: v.bg, fg: v.fg };
  const rar = {}; for (const [k, v] of Object.entries(I.RAR || {})) rar[k] = { label: v.label, color: v.color };
  mkdirSync(assets, { recursive: true });
  writeFileSync(join(assets, "vyitems-art.json"), JSON.stringify({ art, badges, rar }));
  ok("desenhos do Arsenal para as telas nativas: " + Object.keys(art).length + " itens");
  if (Object.keys(art).length < 10) fail("poucos desenhos do Arsenal gerados (" + Object.keys(art).length + ")");
}

// ── código nativo e XML ──
const main = join(android, "app", "src", "main");
const javaDir = join(main, "java", ...appId.split("."));
mkdirSync(javaDir, { recursive: true });
for (const f of readdirSync(join(root, "native", "java"))) {
  const src = readFileSync(join(root, "native", "java", f), "utf8");
  // .java termina o package com ";" — o .kt (v6.94: LiveScreen.kt) não
  if (!src.startsWith("package " + appId + (f.endsWith(".kt") ? "\n" : ";"))) fail(f + ": o package não bate com o appId (" + appId + ")");
  writeFileSync(join(javaDir, f), src);
}
// MainActivity.kt do modelo (se algum dia vier em Kotlin) brigaria com o nosso .java
if (existsSync(join(javaDir, "MainActivity.kt"))) fail("Existe MainActivity.kt no projeto: apague (o VYRON usa o MainActivity.java)");
for (const sub of readdirSync(join(root, "native", "res"))) {   // xml/ (segurança), drawable/ (ícone do aviso), values/ (cor)
  const dst = join(main, "res", sub);
  mkdirSync(dst, { recursive: true });
  for (const f of readdirSync(join(root, "native", "res", sub))) {
    if (!/^(vyron_|ic_stat_vyron)/.test(f)) fail("native/res/" + sub + "/" + f + ": arquivos do VYRON começam com vyron_ (para não apagar nada do Capacitor)");
    copyFileSync(join(root, "native", "res", sub, f), join(dst, f));
  }
}
ok("MainActivity, plugin VyronNative, XML de segurança e ícone do aviso copiados");

// ── v6.87: ícone do app e tela de abertura ──
const iconsDir = join(root, "native", "icons");
if (existsSync(iconsDir)) {
  const resDir = join(main, "res");
  // a tela de abertura do modelo é splash.png em várias pastas (drawable-port-hdpi...): troca por um splash.xml só
  for (const d of readdirSync(resDir)) {
    if (!d.startsWith("drawable")) continue;
    const png = join(resDir, d, "splash.png");
    if (existsSync(png)) unlinkSync(png);
  }
  let n = 0;
  for (const sub of readdirSync(iconsDir)) {
    const dst = join(resDir, sub);
    mkdirSync(dst, { recursive: true });
    for (const f of readdirSync(join(iconsDir, sub))) {
      if (!/^(ic_launcher(_round|_foreground|_background)?\.(png|xml)|splash\.xml)$/.test(f)) fail("native/icons/" + sub + "/" + f + ": nome inesperado");
      copyFileSync(join(iconsDir, sub, f), join(dst, f)); n++;
    }
  }
  // Android 12+: o sistema mostra o ícone sobre a cor do tema — escura, como a web (antes ficava branca)
  const stylesPath = join(resDir, "values", "styles.xml");
  if (existsSync(stylesPath)) {
    let st = readFileSync(stylesPath, "utf8");
    const m = st.match(/<style\s+name="AppTheme\.NoActionBarLaunch"\s+parent="([^"]+)"\s*>([\s\S]*?)<\/style>/);
    if (m && m[1] === "Theme.SplashScreen") {
      if (!m[2].includes("windowSplashScreenBackground")) {
        st = st.replace(m[0], m[0].replace("</style>", '    <item name="windowSplashScreenBackground">@color/vyron_splash_bg</item>\n    </style>'));
        writeFileSync(stylesPath, st);
      }
    } else console.log("• aviso: o tema de abertura do modelo mudou (" + (m ? m[1] : "não achei AppTheme.NoActionBarLaunch") + ") — no Android 12+ o fundo da abertura pode ficar claro");
  }
  ok("ícone do VYRON e tela de abertura (" + n + " arquivos)");
}

// ── v6.82: Firebase (avisos do app) ──
const gsSrc = process.env.VYRON_GOOGLE_SERVICES || join(root, "google-services.json");
const gsDst = join(android, "app", "google-services.json");
if (existsSync(gsSrc)) {
  const gs = JSON.parse(readFileSync(gsSrc, "utf8"));
  const pkgs = (gs.client || []).map(c => c.client_info && c.client_info.android_client_info && c.client_info.android_client_info.package_name);
  if (!pkgs.includes(appId)) fail("O google-services.json não tem o app " + appId + " (tem: " + pkgs.join(", ") + "). Cadastre o app Android com esse pacote no Firebase.");
  if (/private_key|"type"\s*:\s*"service_account"/.test(readFileSync(gsSrc, "utf8"))) fail("Esse arquivo é a CONTA DE SERVIÇO (chave privada) — ela fica só no servidor. O app usa o google-services.json.");
  copyFileSync(gsSrc, gsDst);
  ok("Firebase: google-services.json do projeto " + (gs.project_info && gs.project_info.project_id));
} else if (existsSync(gsDst)) {
  ok("Firebase: usando o google-services.json que já está em android/app");
} else {
  console.log("• Firebase: sem google-services.json — o app funciona, mas sem avisos com o app fechado (veja ANDROID.md)");
}

// ── manifesto ──
const manPath = join(main, "AndroidManifest.xml");
let man = readFileSync(manPath, "utf8");
const perms = [
  '<uses-permission android:name="android.permission.INTERNET" />',
  '<uses-permission android:name="android.permission.RECORD_AUDIO" />',
  '<uses-permission android:name="android.permission.MODIFY_AUDIO_SETTINGS" />',
  '<uses-permission android:name="android.permission.CAMERA" />',
  '<uses-permission android:name="android.permission.WRITE_EXTERNAL_STORAGE" android:maxSdkVersion="28" />',
  '<uses-permission android:name="android.permission.POST_NOTIFICATIONS" />',
  '<uses-permission android:name="android.permission.FOREGROUND_SERVICE" />',
  '<uses-permission android:name="android.permission.FOREGROUND_SERVICE_MICROPHONE" />',
  '<uses-permission android:name="android.permission.FOREGROUND_SERVICE_MEDIA_PLAYBACK" />',
  '<uses-permission android:name="android.permission.FOREGROUND_SERVICE_MEDIA_PROJECTION" />',
  '<uses-permission android:name="android.permission.WAKE_LOCK" />',
  '<uses-permission android:name="android.permission.BLUETOOTH" android:maxSdkVersion="30" />',   // v6.94: fone Bluetooth na sala (Android 11 ou mais antigo)
  '<uses-permission android:name="android.permission.USE_FULL_SCREEN_INTENT" />',
  '<uses-permission android:name="android.permission.MANAGE_OWN_CALLS" />',   // v7.42: chamada no sistema de chamadas do Android (Core-Telecom)
  '<uses-permission android:name="android.permission.BLUETOOTH_CONNECT" />',   // v7.44: fone Bluetooth nas chamadas (Android 12+; pedida na tela de autorizações)
  '<uses-feature android:name="android.hardware.microphone" android:required="false" />',
  '<uses-feature android:name="android.hardware.camera" android:required="false" />',
  '<uses-feature android:name="android.hardware.camera.front" android:required="false" />'
];
for (const p of perms) {
  const name = p.match(/android:name="([^"]+)"/)[1];
  if (new RegExp('android:name="' + name.replace(/\./g, "\\.") + '"').test(man)) continue;
  man = man.replace(/\n([ \t]*)<application\b/, (m, sp) => "\n" + sp + p + "\n" + sp + "<application");
}
const appAttrs = {
  "android:allowBackup": "false",
  "android:dataExtractionRules": "@xml/vyron_data_extraction_rules",
  "android:networkSecurityConfig": "@xml/vyron_network_security_config",
  "android:usesCleartextTraffic": "false"
};
man = man.replace(/<application\b([^>]*)>/, (m, attrs) => {
  for (const k of Object.keys(appAttrs)) attrs = attrs.replace(new RegExp("\\s+" + k + '="[^"]*"', "g"), "");
  const add = Object.entries(appAttrs).map(([k, v]) => "\n        " + k + '="' + v + '"').join("");
  return "<application" + add + attrs + ">";
});
if (!/android:allowBackup="false"/.test(man)) fail("Não achei a tag <application> no AndroidManifest.xml");
// v6.82: ícone, cor e canal dos avisos que chegam com o app fechado
const metas = {
  "com.google.firebase.messaging.default_notification_icon": 'android:resource="@drawable/ic_stat_vyron"',
  "com.google.firebase.messaging.default_notification_color": 'android:resource="@color/vyron_red"',
  "com.google.firebase.messaging.default_notification_channel_id": 'android:value="mensagens"'
};
for (const [name, val] of Object.entries(metas)) {
  if (man.includes('android:name="' + name + '"')) continue;
  man = man.replace(/(<application\b[^>]*>)/, "$1\n        <meta-data android:name=\"" + name + "\" " + val + " />");
}
// v6.83: serviço de voz, recebedor do FCM do VYRON (tira o do plugin) e o "Recusar" da chamada
if (!/xmlns:tools=/.test(man)) man = man.replace(/<manifest\b/, '<manifest xmlns:tools="http://schemas.android.com/tools"');
const comps = {
  ".VoiceService": '<service android:name=".VoiceService" android:exported="false" android:foregroundServiceType="microphone|mediaPlayback" />',
  ".VyronMessagingService": '<service android:name=".VyronMessagingService" android:exported="false">\n            <intent-filter>\n                <action android:name="com.google.firebase.MESSAGING_EVENT" />\n            </intent-filter>\n        </service>',
  "com.capacitorjs.plugins.pushnotifications.MessagingService": '<service android:name="com.capacitorjs.plugins.pushnotifications.MessagingService" tools:node="remove" />',
  ".CallActionReceiver": '<receiver android:name=".CallActionReceiver" android:exported="false" />',
  ".ScreenCaptureService": '<service android:name=".ScreenCaptureService" android:exported="false" android:foregroundServiceType="mediaProjection" />',
  // v7.44: tela de chamada recebida nativa (por cima da tela bloqueada) e as autorizações na 1ª abertura / depois de atualizar.
  // Tema do próprio Android SEM barra de título (a v7.24–7.27 mostrou o que acontece com barra: a faixa "VYRON" em cima).
  ".IncomingCallActivity": '<activity android:name=".IncomingCallActivity" android:exported="false" android:showWhenLocked="true" android:turnScreenOn="true" android:launchMode="singleTop" android:excludeFromRecents="true" android:taskAffinity="br.com.vyronbr.app.chamada" android:theme="@android:style/Theme.DeviceDefault.NoActionBar" />',
  // v7.78: volta do "Entrar com Google" (vyron://google) — só repassa para a página
  ".GoogleBackActivity": '<activity android:name=".GoogleBackActivity" android:exported="true" android:launchMode="singleTask" android:noHistory="true" android:excludeFromRecents="true" android:theme="@android:style/Theme.Translucent.NoTitleBar">\n            <intent-filter>\n                <action android:name="android.intent.action.VIEW" />\n                <category android:name="android.intent.category.DEFAULT" />\n                <category android:name="android.intent.category.BROWSABLE" />\n                <data android:scheme="vyron" android:host="google" />\n            </intent-filter>\n        </activity>',
  ".PermissionsActivity": '<activity android:name=".PermissionsActivity" android:exported="false" android:launchMode="singleTop" android:theme="@android:style/Theme.DeviceDefault.NoActionBar" />',
  // v7.59: telas nativas (login, servidores, canais e chat) — a página continua viva por baixo (chamadas, salas, o resto)
  ".HomeActivity": '<activity android:name=".HomeActivity" android:exported="false" android:launchMode="singleTop" android:supportsPictureInPicture="true" android:resizeableActivity="true" android:windowSoftInputMode="adjustResize" android:configChanges="orientation|screenSize|screenLayout|smallestScreenSize|keyboard|keyboardHidden|navigation|uiMode|density" android:theme="@android:style/Theme.DeviceDefault.NoActionBar" />',
  // v7.54: o VYRON no "Compartilhar" do Android (fotos, vídeos, arquivos, links, texto). Tela invisível: copia e abre o app.
  ".ShareActivity": '<activity android:name=".ShareActivity" android:exported="true" android:excludeFromRecents="true" android:noHistory="true" android:taskAffinity="br.com.vyronbr.app.compartilhar" android:theme="@android:style/Theme.Translucent.NoTitleBar" android:label="VYRON">\n' +
    '            <intent-filter>\n                <action android:name="android.intent.action.SEND" />\n                <category android:name="android.intent.category.DEFAULT" />\n                <data android:mimeType="*/*" />\n            </intent-filter>\n' +
    '            <intent-filter>\n                <action android:name="android.intent.action.SEND_MULTIPLE" />\n                <category android:name="android.intent.category.DEFAULT" />\n                <data android:mimeType="*/*" />\n            </intent-filter>\n' +
    '        </activity>'
};
for (const [name, xml] of Object.entries(comps)) {
  if (man.includes('android:name="' + name + '"')) continue;
  man = man.replace(/(\n[ \t]*)<\/application>/, "\n        " + xml + "$1</application>");
}
// v7.24: janelinha (picture-in-picture) na tela principal — sala de voz assistindo uma tela e chamada de vídeo
man = man.replace(/<activity\b([^>]*android:name="\.MainActivity"[^>]*)>/, (m, attrs) => {
  if (/supportsPictureInPicture/.test(attrs)) return m;
  return "<activity" + attrs + ' android:supportsPictureInPicture="true" android:resizeableActivity="true">';
});
// v7.54: conversas recentes no "Compartilhar" (Direct Share) — os atalhos ficam ligados ao MainActivity (a tela do ícone)
man = man.replace(/(<activity\b[^>]*android:name="\.MainActivity"[^>]*>)/, (m0) => man.includes("@xml/vyron_share_targets") ? m0 :
  m0 + '\n            <meta-data android:name="android.app.shortcuts" android:resource="@xml/vyron_share_targets" />');
if (!man.includes("@xml/vyron_share_targets")) fail("Não consegui ligar os atalhos de compartilhar no MainActivity do manifesto");
if (!/supportsPictureInPicture="true"/.test(man)) fail("Não consegui ligar a janelinha (picture-in-picture) no MainActivity do manifesto");
writeFileSync(manPath, man);
ok("manifesto: microfone, câmera, sem backup, só HTTPS");

// ── versão e assinatura (build.gradle do app) ──
const gradlePath = join(android, "app", "build.gradle");
if (existsSync(gradlePath) && !/google-services/.test(readFileSync(gradlePath, "utf8"))) console.log("• aviso: o android/app/build.gradle não aplica o plugin google-services (modelo do Capacitor mudou?) — os avisos não vão funcionar");
if (!existsSync(gradlePath)) fail("android/app/build.gradle não existe (o modelo do Capacitor mudou para .kts? avise para ajustar este script)");
let gradle = readFileSync(gradlePath, "utf8");
const m = /^(\d+)\.(\d+)\.(\d+)$/.exec(pkg.version);
if (!m) fail("version do package.json precisa ser X.Y.Z: " + pkg.version);
const versionCode = (+m[1]) * 10000 + (+m[2]) * 100 + (+m[3]);
if (!/versionCode\s+\d+/.test(gradle) || !/versionName\s+"[^"]*"/.test(gradle)) fail("Não achei versionCode/versionName no android/app/build.gradle");
gradle = gradle.replace(/versionCode\s+\d+/, "versionCode " + versionCode).replace(/versionName\s+"[^"]*"/, 'versionName "' + pkg.version + '"');
// v6.83: o VyronMessagingService usa as classes do Firebase (o plugin de push as tem, mas não repassa ao app)
const FCM_MARK = "// VYRON: firebase-messaging no app";
if (!gradle.includes(FCM_MARK)) {
  gradle += `
${FCM_MARK} (VyronMessagingService — mesma versão do plugin de push)
dependencies {
    implementation "com.google.firebase:firebase-messaging:\${rootProject.ext.has('firebaseMessagingVersion') ? rootProject.ext.firebaseMessagingVersion : '25.0.1'}"
}
`;
}
// v6.84: a FrameBridge usa o androidx.webkit (o Capacitor tem, mas não repassa ao app)
const WK_MARK = "// VYRON: androidx.webkit no app";
if (!gradle.includes(WK_MARK)) {
  gradle += `
${WK_MARK} (FrameBridge — mesma versão do Capacitor)
dependencies {
    implementation "androidx.webkit:webkit:\${rootProject.ext.has('androidxWebkitVersion') ? rootProject.ext.androidxWebkitVersion : '1.12.1'}"
}
`;
}
// v6.90: bloqueio do app com digital/senha do celular (androidx.biometric — versão estável)
const BIO_MARK = "// VYRON: androidx.biometric no app";
if (!gradle.includes(BIO_MARK)) {
  gradle += `
${BIO_MARK} (AppLock)
dependencies {
    implementation "androidx.biometric:biometric:1.1.0"
}
`;
}
// v6.94: tela nativa (LiveScreen.kt) — Kotlin e o SDK do LiveKit para Android
const LK_VERSION = "2.29.0", KOTLIN_VERSION = "2.2.20", COROUTINES_VERSION = "1.10.2";
const LK_MARK = "// VYRON: LiveKit no app";
if (!gradle.includes(LK_MARK)) {
  if (!/apply plugin:\s*'com\.android\.application'/.test(gradle)) fail("Não achei apply plugin: 'com.android.application' no android/app/build.gradle");
  gradle = gradle.replace(/(apply plugin:\s*'com\.android\.application')/, "$1\napply plugin: 'kotlin-android'   " + LK_MARK + " (Kotlin)");
  gradle += `
${LK_MARK} (tela nativa — LiveScreen.kt)
dependencies {
    implementation "io.livekit:livekit-android:${LK_VERSION}"
    implementation "org.jetbrains.kotlinx:kotlinx-coroutines-android:${COROUTINES_VERSION}"
}
kotlin {
    compilerOptions {
        jvmTarget = org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_21   // igual ao Java do Capacitor (capacitor.build.gradle)
    }
}
`;
}
// v7.42: sistema de chamadas do Android (Jetpack Core-Telecom) — VyronTelecom.kt
const TELECOM_VERSION = "1.0.0", TELECOM_MARK = "// VYRON: Core-Telecom";
if (!gradle.includes(TELECOM_MARK)) {
  gradle += `
${TELECOM_MARK} (chamadas no sistema de chamadas do Android — VyronTelecom.kt)
dependencies {
    implementation "androidx.core:core-telecom:${TELECOM_VERSION}"
}
`;
}
// v7.59: telas nativas (login, servidores/canais, chat) em Kotlin + Jetpack Compose; OkHttp para a API e o tempo real
const COMPOSE_BOM = "2025.08.00", ACTIVITY_COMPOSE = "1.11.0", OKHTTP_VERSION = "4.12.0", NATIVE_MARK = "// VYRON: telas nativas (Compose)";
if (!gradle.includes(NATIVE_MARK)) {
  gradle = gradle.replace(/(apply plugin:\s*'kotlin-android'[^\n]*)/, "$1\napply plugin: 'org.jetbrains.kotlin.plugin.compose'   " + NATIVE_MARK);
  if (!gradle.includes("org.jetbrains.kotlin.plugin.compose")) fail("Não consegui ligar o compilador do Compose no android/app/build.gradle");
  gradle += `
${NATIVE_MARK} (NativeHome.kt, NativeCore.kt)
android {
    buildFeatures { compose true }
}
dependencies {
    implementation platform("androidx.compose:compose-bom:${COMPOSE_BOM}")
    implementation "androidx.compose.ui:ui"
    implementation "androidx.compose.foundation:foundation"
    implementation "androidx.compose.material3:material3"
    implementation "androidx.compose.material:material-icons-core"
    implementation "androidx.activity:activity-compose:${ACTIVITY_COMPOSE}"
    implementation "com.squareup.okhttp3:okhttp:${OKHTTP_VERSION}"
}
`;
}
if (!gradle.includes("androidx.browser:browser")) gradle += `
// VYRON v7.78: "Entrar com Google" numa aba do Chrome (Custom Tabs)
dependencies { implementation "androidx.browser:browser:1.8.0" }
`;
if (!gradle.includes("com.caverock:androidsvg")) gradle += `
// VYRON v7.73: desenhos dos itens do Arsenal (SVG) nas telas nativas
dependencies { implementation "com.caverock:androidsvg-aar:1.4" }
`;
const rootGradlePath = join(android, "build.gradle");
let rootGradle = readFileSync(rootGradlePath, "utf8");
if (!rootGradle.includes("kotlin-gradle-plugin")) {
  if (!/classpath\s+'com\.android\.tools\.build:gradle:[^']+'/.test(rootGradle)) fail("Não achei o classpath do Android Gradle Plugin em android/build.gradle");
  rootGradle = rootGradle.replace(/(classpath\s+'com\.android\.tools\.build:gradle:[^']+')/, `$1\n        classpath 'org.jetbrains.kotlin:kotlin-gradle-plugin:${KOTLIN_VERSION}'   // VYRON v6.94`);
}
if (!rootGradle.includes("jitpack.io")) {
  const m2 = rootGradle.match(/allprojects\s*\{\s*repositories\s*\{/);
  if (!m2) fail("Não achei allprojects { repositories { em android/build.gradle");
  rootGradle = rootGradle.replace(m2[0], m2[0] + `
        // VYRON v6.94: só o audioswitch do LiveKit vem do JitPack (o resto, Google e Maven Central)
        maven { url 'https://jitpack.io'; content { includeGroup 'com.github.davidliu' } }`);
}
if (!rootGradle.includes("compose-compiler-gradle-plugin")) {   // v7.59: o compilador do Compose acompanha a versão do Kotlin
  rootGradle = rootGradle.replace(/(classpath\s+'org\.jetbrains\.kotlin:kotlin-gradle-plugin:[^']+'[^\n]*)/, `$1\n        classpath 'org.jetbrains.kotlin:compose-compiler-gradle-plugin:${KOTLIN_VERSION}'   // VYRON v7.59`);
  if (!rootGradle.includes("compose-compiler-gradle-plugin")) fail("Não consegui pôr o compilador do Compose em android/build.gradle");
}
writeFileSync(rootGradlePath, rootGradle);

// v7.24: R8 na versão de lançamento (o Google pede ofuscação ≥ 25%) + símbolos do código nativo dentro do .aab
gradle = gradle.replace(/getDefaultProguardFile\('proguard-android\.txt'\)/g, "getDefaultProguardFile('proguard-android-optimize.txt')");   // o antigo desliga as otimizações
const R8_MARK = "// VYRON: R8 e símbolos nativos";
if (!gradle.includes(R8_MARK)) {
  gradle += `
${R8_MARK} (só a versão de lançamento; o APK de teste continua sem)
android {
    defaultConfig {
        ndk { debugSymbolLevel 'SYMBOL_TABLE' }   // os símbolos vão dentro do .aab (aviso "código nativo" da Play)
    }
    buildTypes {
        release {
            minifyEnabled true
            shrinkResources true
            proguardFiles getDefaultProguardFile('proguard-android-optimize.txt'), 'proguard-rules.pro', 'vyron-rules.pro'
        }
    }
}
`;
}
copyFileSync(join(root, "native", "proguard", "vyron-rules.pro"), join(android, "app", "vyron-rules.pro"));
// v7.24: sem a chave (testes do GitHub): a versão de lançamento sai assinada com a chave de TESTE, só para conferir o R8
// no emulador. Ela nunca vai para a loja (o job só publica o "vyron-android-release" com os Secrets).
const TEST_MARK = "// VYRON: lançamento de teste";
if (!gradle.includes(TEST_MARK)) {
  gradle += `
${TEST_MARK} (sem VYRON_KEYSTORE e com VYRON_RELEASE_TEST=1: assina com a chave de debug)
if (!System.getenv("VYRON_KEYSTORE") && System.getenv("VYRON_RELEASE_TEST") == "1") {
    android { buildTypes { release { signingConfig signingConfigs.debug } } }
}
`;
}

const MARK = "// VYRON: assinatura da versão de lançamento";
if (!gradle.includes(MARK)) {
  gradle += `
${MARK} (só por variáveis de ambiente; o arquivo .jks e as senhas nunca entram no repositório).
// VYRON_KEYSTORE = caminho do .jks • VYRON_KEYSTORE_PASSWORD • VYRON_KEY_ALIAS • VYRON_KEY_PASSWORD
def vyKeystore = System.getenv("VYRON_KEYSTORE")
if (vyKeystore) {
    android {
        signingConfigs {
            vyron {
                storeFile file(vyKeystore)
                storePassword System.getenv("VYRON_KEYSTORE_PASSWORD")
                keyAlias System.getenv("VYRON_KEY_ALIAS")
                keyPassword System.getenv("VYRON_KEY_PASSWORD")
            }
        }
        buildTypes {
            release {
                signingConfig signingConfigs.vyron
            }
        }
    }
}
`;
}
writeFileSync(gradlePath, gradle);
ok("versão " + pkg.version + " (código " + versionCode + ")" + (process.env.VYRON_KEYSTORE ? ", assinatura pelo VYRON_KEYSTORE" : ", sem chave de lançamento (só debug)"));
