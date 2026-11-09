// VYRON v7.37 — casos do anti-vazamento para o CI (roda o sim.js em processos separados e confere os números).
const { execFileSync } = require("child_process"), path = require("path");
const sim = path.join(__dirname, "sim.js");
const cases = [
  { args: ["20", "0.045", "0", "48000"], min: 15 },   // cabo do fone: 45 ms
  { args: ["20", "0.15", "0", "48000"], min: 15 },    // alto-falante longe: 150 ms
  { args: ["20", "0.02", "0.04", "48000"], min: 12 }, // a referência chega 40 ms atrasada (o microfone espera)
];
let ok = true;
for (const c of cases) {
  const out = execFileSync(process.execPath, [sim, ...c.args], { encoding: "utf8" });
  const erle = +(/17-20 s: ERLE = (-?[\d.]+)/.exec(out) || [])[1];
  const voice = +(/voz preservada \(correlação 13-16 s\): (-?[\d.]+)/.exec(out) || [])[1];
  const pass = erle >= c.min && (c.args[3] !== "48000" || c.args[2] !== "0" || voice >= 0.99);
  console.log((pass ? "OK   " : "FALHA") + " vazamento " + c.args[1] + " s, referência +" + c.args[2] + " s: eco −" + erle + " dB, voz " + voice);
  ok = ok && pass;
}
// medida errada não pode piorar o som: sem achar o atraso certo, o microfone sai igual
const out = execFileSync(process.execPath, [sim, "20", "0.3", "0.02", "48000"], { encoding: "utf8" });
const v = +(/voz preservada \(correlação 13-16 s\): (-?[\d.]+)/.exec(out) || [])[1];
console.log((v >= 0.9 ? "OK   " : "FALHA") + " atraso fora do alcance: microfone sai sem estrago (correlação " + v + ")");
ok = ok && v >= 0.9;
process.exit(ok ? 0 : 1);
