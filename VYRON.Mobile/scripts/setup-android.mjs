// VYRON v6.81 — prepara (ou atualiza) o projeto Android: cap add android (1ª vez), cap sync e o patch do VYRON.
import { spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import { join, dirname } from "node:path";
import { fileURLToPath } from "node:url";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const win = process.platform === "win32";
function run(cmd, args) {
  console.log("> " + cmd + " " + args.join(" "));
  const r = spawnSync(cmd, args, { cwd: root, stdio: "inherit", shell: win });
  if (r.status !== 0) process.exit(r.status || 1);
}
if (!existsSync(join(root, "node_modules", "@capacitor", "cli"))) run("npm", ["install"]);
if (!existsSync(join(root, "android"))) run("npx", ["cap", "add", "android"]);
run("npx", ["cap", "sync", "android"]);
run("node", [join("scripts", "patch-android.mjs")]);
console.log("\nPronto. Abra no Android Studio com: npm run android:open  (ou gere o APK de teste: npm run android:apk)");
