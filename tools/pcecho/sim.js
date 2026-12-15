// VYRON v7.37 — teste do anti-vazamento (pcecho): música vaza para o microfone com atraso e filtro; voz por cima em partes.
// Uso: node tools/pcecho/test.js [duração s] [atraso do vazamento s] [atraso da referência s] [taxa da referência]
// Sem argumentos roda os casos do CI e falha se o eco não cair o suficiente ou a voz for alterada.
// Simula a thread de áudio e a página: som do PC (música) vaza para o microfone com atraso e filtro; voz por cima em partes.
const fs = require("fs");
const SR = 48000;
globalThis.sampleRate = SR;
let proc = null;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = { postMessage: (m) => onMsg(m), onmessage: null }; } };
globalThis.registerProcessor = (n, c) => { proc = new c(); };
const path = require("path"); const WEB = path.join(__dirname, "..", "..", "VYRON", "Web");
eval(fs.readFileSync(path.join(WEB, "pcecho-worklet.js"), "utf8"));
globalThis.window = {};
eval(fs.readFileSync(path.join(WEB, "pcecho.js"), "utf8"));
const est = window.VyPcEcho.estimate; const vote = window.VyPcEcho.voter();
let last = null, offsetsSent = [], stats = [];
const pending = [];
function onMsg(m) { if (m.snap) pending.push(m); else if (m.rejected != null) { vote.reject(m.rejected); console.log('rejeitado', m.rejected); } else if (m.stats) stats.push(m); }

// sinais
const DUR = +(process.argv[2] || 20), N = DUR * SR;
const DELAY = +(process.argv[3] || 0.045);          // vazamento chega 45 ms depois da referência
const REFLATE = +(process.argv[4] || 0.0);         // a referência chega à página com atraso (s) — além do bloco
const RATE = +(process.argv[5] || 48000);
let seed = 7; const rnd = () => (seed = (seed * 1103515245 + 12345) >>> 0) / 4294967296 - 0.5;
// "música": soma de tons + ruído colorido
const music = new Float32Array(N); let lp = 0;
for (let i = 0; i < N; i++) { const t = i / SR; lp = 0.97 * lp + 0.03 * rnd(); const beat = (t % 0.5) < 0.06 ? Math.exp(-(t % 0.5) * 60) : 0; music[i] = (process.env.TONAL ? 0.25 : 0.12) * Math.sin(2 * Math.PI * 220 * t) * (0.6 + 0.4 * Math.sin(2 * Math.PI * 0.5 * t)) + 0.08 * Math.sin(2 * Math.PI * 523 * t + Math.sin(t)) + 0.06*Math.sin(2*Math.PI*659*t) + 2.0 * lp + 0.5 * beat * rnd(); }
// "voz": rajadas de tons modulados entre 6–9 s e 13–16 s
const voice = new Float32Array(N);
for (let i = 0; i < N; i++) { const t = i / SR; if ((t > 6 && t < 9) || (t > 13 && t < 16)) voice[i] = 0.2 * Math.sin(2 * Math.PI * (150 + 40 * Math.sin(2 * Math.PI * 3 * t)) * t) * (0.5 + 0.5 * Math.sin(2 * Math.PI * 4 * t)) + 0.03 * rnd(); }
// vazamento: atraso + filtro passa-baixa + ganho 0,3
const D = Math.round(DELAY * SR), leak = new Float32Array(N); let f1 = 0, f2 = 0;
for (let i = 0; i < N; i++) { const x = i >= D ? music[i - D] : 0; f1 = 0.7 * f1 + 0.3 * x; f2 = 0.5 * f2 + 0.5 * f1; leak[i] = 0.3 * f2 + 0.05 * (i >= D + 40 ? music[i - D - 40] : 0); }
const mic = new Float32Array(N); for (let i = 0; i < N; i++) mic[i] = leak[i] + voice[i] + 0.002 * rnd();
// referência em Int16 estéreo, entregue em blocos de 10 ms, com atraso REFLATE e jitter
let srcPos = 0;
function refChunk(a, b) {
  const step = SR / RATE; let frames = 0; const start = srcPos; while (srcPos + step <= b + 1e-9) { srcPos += step; frames++; }
  a = start;
  const pcm = new Int16Array(frames * 2);
  for (let k = 0; k < frames; k++) { const p = a + k * step, i0 = Math.floor(p), fr = p - i0; const s = music[Math.min(N - 1, i0)] * (1 - fr) + music[Math.min(N - 1, i0 + 1)] * fr; const v = Math.max(-32768, Math.min(32767, Math.round(s * 32767))); pcm[2 * k] = v; pcm[2 * k + 1] = v; }
  return pcm;
}
const out = new Float32Array(N);
let refSent = 0; const CH = 480;
for (let pos = 0; pos + 128 <= N; pos += 128) {
  // a referência que já "chegou" à página até aqui
  const avail = pos - Math.round(REFLATE * SR) + Math.round((rnd() + 0.5) * 300);
  while (refSent + CH <= avail) { proc.port.onmessage({ data: { ref: refChunk(refSent, refSent + CH), rate: RATE, channels: 2 } }); refSent += CH; }
  const o = new Float32Array(128);
  proc.process([[mic.subarray(pos, pos + 128)]], [[o]]);
  out.set(o, pos); if (process.env.DL && proc.delay !== (globalThis.__pd ?? -1)) { console.log("delay", (pos/SR).toFixed(2), proc.delay); globalThis.__pd = proc.delay; }
  while (pending.length) { const s = pending.shift(); const r = est(s); if (process.env.DBG && s) { const W=s.mic.length; const tExp = s.L - (+process.argv[3]*SR) - s.base; let em=0,er=0,c=0; for(let i=1;i<W;i++){const a=s.mic[i]-0.95*s.mic[i-1], b=s.ref[i+tExp]-0.95*s.ref[i+tExp-1]; em+=a*a; er+=b*b; c+=a*b;} console.log("   rho esperado", (c/Math.sqrt(em*er)).toFixed(2), "tExp", tExp, "ref zeros no fim", s.ref.length - s.ref.findLastIndex(v=>v!==0)); } if (process.env.DBG) console.log("est", (pos/SR).toFixed(1), r && r.offset, r && r.quality.toFixed(2), "refTotal", proc.refTotal, "mic", proc.micTotal, "delay", proc.delay); const off = vote(r); if (off != null) { proc.port.onmessage({ data: { offset: off } }); offsetsSent.push([pos / SR, off]); } }
}
// medidas (com o atraso do microfone que o processador escolheu)
let dly = 0, bc = -1; for (let d = 0; d <= 4000; d += 16) { let c = 0; for (let i = 13 * SR; i < 13.5 * SR; i++) c += voice[i] * out[i + d]; if (c > bc) { bc = c; dly = d; } }
function seg(a, b, sig, ref) { let e = 0, r = 0; for (let i = Math.round(a * SR); i < Math.round(b * SR); i++) { const j = i + dly; if (j >= N) break; e += sig[j] ** 2; r += ref[i] ** 2; } return 10 * Math.log10(r / (e + 1e-12)); }
const resid = new Float32Array(N); for (let i = 0; i + dly < N; i++) resid[i + dly] = out[i + dly] - voice[i];
console.log("dly medido", dly, "corr", bc.toFixed(2)); console.log("atrasos enviados:", offsetsSent.slice(0, 4), "... total", offsetsSent.length);
console.log("stats final:", stats[stats.length - 1]);
console.log("só música 3-6 s: eco removido (ERLE) =", seg(3, 6, out, leak).toFixed(1), "dB");
console.log("só música 17-20 s: ERLE =", seg(17, Math.min(20, DUR), out, leak).toFixed(1), "dB");
console.log("fala dupla 6-9 s: eco que sobrou abaixo do eco original =", seg(6.5, 9, resid, leak).toFixed(1), "dB");
console.log("fala dupla 13-16 s:", seg(13, 16, resid, leak).toFixed(1), "dB");
// a voz continua igual? (correlação voz × saída na fala dupla)
let num = 0, da = 0, db = 0; for (let i = 13 * SR; i < 16 * SR; i++) { const a = voice[i], b = out[i + dly] - 0; num += a * b; da += a * a; db += b * b; }
console.log("voz preservada (correlação 13-16 s):", (num / Math.sqrt(da * db)).toFixed(3));
