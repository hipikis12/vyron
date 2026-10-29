// VYRON v6.87 — gera os ícones do app Android a partir do logo (VYRON.Server/wwwroot/shared/vyron-mark.svg).
// Uso (na pasta do repositório, com o Playwright/Chromium instalados): node tools/android-icons/make-icons.mjs
// Saída: VYRON.Mobile/native/icons/mipmap-*/ (o scripts/patch-android.mjs copia para o projeto Android).
//  • ic_launcher_foreground.png — o "V" no meio, fundo transparente (ícone adaptativo do Android 8+; também o monocromático)
//  • ic_launcher_background.png — fundo escuro com o brilho vermelho e a grade do logo
//  • ic_launcher.png / ic_launcher_round.png — ícone pronto (Android 7 e lançadores que não usam o adaptativo)
import { readFileSync, mkdirSync, writeFileSync } from "node:fs";
import { join, dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { createRequire } from "node:module";

const require = createRequire(import.meta.url);
const { chromium } = require("playwright");
const repo = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const mark = readFileSync(join(repo, "VYRON.Server", "wwwroot", "shared", "vyron-mark.svg"), "utf8");
const out = join(repo, "VYRON.Mobile", "native", "icons");

// o "V" do logo ocupa x 4–96 e y 14.8–90.9 no viewBox 0–100; centraliza na vertical
const markBody = mark.replace(/^<svg[^>]*>/, "").replace(/<\/svg>\s*$/, "");
const markSvg = size => `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 2.8 100 100">${markBody}</svg>`;

// fundo: mesmo do vyron-logo.svg (brilho vermelho em cima, quase preto nas bordas) com a grade fininha
const bgSvg = (size, round) => `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 0 108 108">
<defs><radialGradient id="bg" cx=".5" cy=".42" r=".7"><stop offset="0" stop-color="#3a1216"/><stop offset=".5" stop-color="#18181c"/><stop offset="1" stop-color="#0e0f12"/></radialGradient>
<pattern id="grid" width="6.75" height="6.75" patternUnits="userSpaceOnUse"><path d="M6.75 0H0V6.75" fill="none" stroke="#ff2a3a" stroke-opacity=".07" stroke-width=".42"/></pattern></defs>
${round ? '<circle cx="54" cy="54" r="54" fill="url(#bg)"/><circle cx="54" cy="54" r="54" fill="url(#grid)"/>' : '<rect width="108" height="108" fill="url(#bg)"/><rect width="108" height="108" fill="url(#grid)"/>'}</svg>`;

// densidades do Android: ícone (48dp) e camadas do adaptativo (108dp)
const DENS = { mdpi: 1, hdpi: 1.5, xhdpi: 2, xxhdpi: 3, xxxhdpi: 4 };

const browser = await chromium.launch();
const page = await browser.newPage();
async function render(html, size, file) {
  await page.setViewportSize({ width: size, height: size });
  await page.setContent(`<!doctype html><html><head><style>html,body{margin:0;background:transparent}svg,div{display:block}</style></head><body>${html}</body></html>`);
  const buf = await page.screenshot({ omitBackground: true, clip: { x: 0, y: 0, width: size, height: size } });
  writeFileSync(file, buf);
}
// o "V" dentro da área segura do adaptativo (66dp de 108dp): 48% do lado (as pontas do "V" ficam dentro do círculo)
const fg = s => `<div style="width:${s}px;height:${s}px;display:flex;align-items:center;justify-content:center">${markSvg(Math.round(s * 0.48))}</div>`;
// ícone pronto: fundo + "V" um pouco maior (sem a margem do adaptativo)
const full = (s, round) => `<div style="position:relative;width:${s}px;height:${s}px">${bgSvg(s, round)}<div style="position:absolute;inset:0;display:flex;align-items:center;justify-content:center">${markSvg(Math.round(s * 0.74))}</div></div>`;

for (const [d, k] of Object.entries(DENS)) {
  const dir = join(out, "mipmap-" + d); mkdirSync(dir, { recursive: true });
  const icon = Math.round(48 * k), layer = Math.round(108 * k);
  await render(fg(layer), layer, join(dir, "ic_launcher_foreground.png"));
  await render(bgSvg(layer, false), layer, join(dir, "ic_launcher_background.png"));
  await render(full(icon, false).replace("<svg", '<svg style="border-radius:' + Math.round(icon * 0.22) + 'px;overflow:hidden"'), icon, join(dir, "ic_launcher.png"));
  await render(full(icon, true), icon, join(dir, "ic_launcher_round.png"));
}
// prévia para conferir (não vai para o app)
await render(full(512, false), 512, join(out, "preview-512.png"));
await browser.close();
console.log("ícones gerados em", out);
