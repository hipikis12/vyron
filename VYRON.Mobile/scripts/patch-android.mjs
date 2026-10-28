// VYRON v6.81 — deixa o projeto android/ (gerado pelo "cap add android") do jeito do VYRON.
// Pode rodar quantas vezes quiser: só muda o que falta. Roda sozinho no "npm run android:setup" e "npm run android:sync".
//
//  • copia o MainActivity e o plugin VyronNative (native/java) e os XML de segurança (native/res/xml)
//  • manifesto: microfone/câmera para voz e vídeo, sem backup do app (o cookie da sessão não vai para a nuvem),
//    só HTTPS, e gravação em Downloads só no Android 9 ou mais antigo
//  • versão do app = "version" do package.json (6.81.0 → versionName 6.81.0, versionCode 68100)
//  • assinatura da versão de lançamento SÓ por variáveis de ambiente (a chave nunca entra no repositório)
//  • VYRON_SERVER_URL=https://outro.dominio (opcional): aponta este build para outro servidor (ex.: teste)
import { readFileSync, writeFileSync, existsSync, mkdirSync, copyFileSync, readdirSync } from "node:fs";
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

// ── código nativo e XML ──
const main = join(android, "app", "src", "main");
const javaDir = join(main, "java", ...appId.split("."));
mkdirSync(javaDir, { recursive: true });
for (const f of readdirSync(join(root, "native", "java"))) {
  const src = readFileSync(join(root, "native", "java", f), "utf8");
  if (!src.startsWith("package " + appId + ";")) fail(f + ": o package não bate com o appId (" + appId + ")");
  writeFileSync(join(javaDir, f), src);
}
// MainActivity.kt do modelo (se algum dia vier em Kotlin) brigaria com o nosso .java
if (existsSync(join(javaDir, "MainActivity.kt"))) fail("Existe MainActivity.kt no projeto: apague (o VYRON usa o MainActivity.java)");
const xmlDir = join(main, "res", "xml");
mkdirSync(xmlDir, { recursive: true });
for (const f of readdirSync(join(root, "native", "res", "xml"))) copyFileSync(join(root, "native", "res", "xml", f), join(xmlDir, f));
ok("MainActivity, plugin VyronNative e XML de segurança copiados");

// ── manifesto ──
const manPath = join(main, "AndroidManifest.xml");
let man = readFileSync(manPath, "utf8");
const perms = [
  '<uses-permission android:name="android.permission.INTERNET" />',
  '<uses-permission android:name="android.permission.RECORD_AUDIO" />',
  '<uses-permission android:name="android.permission.MODIFY_AUDIO_SETTINGS" />',
  '<uses-permission android:name="android.permission.CAMERA" />',
  '<uses-permission android:name="android.permission.WRITE_EXTERNAL_STORAGE" android:maxSdkVersion="28" />',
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
writeFileSync(manPath, man);
ok("manifesto: microfone, câmera, sem backup, só HTTPS");

// ── versão e assinatura (build.gradle do app) ──
const gradlePath = join(android, "app", "build.gradle");
if (!existsSync(gradlePath)) fail("android/app/build.gradle não existe (o modelo do Capacitor mudou para .kts? avise para ajustar este script)");
let gradle = readFileSync(gradlePath, "utf8");
const m = /^(\d+)\.(\d+)\.(\d+)$/.exec(pkg.version);
if (!m) fail("version do package.json precisa ser X.Y.Z: " + pkg.version);
const versionCode = (+m[1]) * 10000 + (+m[2]) * 100 + (+m[3]);
if (!/versionCode\s+\d+/.test(gradle) || !/versionName\s+"[^"]*"/.test(gradle)) fail("Não achei versionCode/versionName no android/app/build.gradle");
gradle = gradle.replace(/versionCode\s+\d+/, "versionCode " + versionCode).replace(/versionName\s+"[^"]*"/, 'versionName "' + pkg.version + '"');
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
