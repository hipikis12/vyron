// VYRON v6.81 — roda o Gradle do projeto android/ no Windows (gradlew.bat) ou Linux/Mac (./gradlew).
// Uso (de dentro de android/): node ../scripts/gradle.mjs assembleDebug
import { spawnSync } from "node:child_process";
const win = process.platform === "win32";
const r = spawnSync(win ? "gradlew.bat" : "./gradlew", process.argv.slice(2), { stdio: "inherit", shell: win });
process.exit(r.status ?? 1);
