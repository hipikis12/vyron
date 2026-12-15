// VYRON v7.40 — corte de sons de fundo + medidor (antes era criado na hora a partir de um texto, como blob:;
// agora é um arquivo do próprio VYRON e a regra de segurança da página não precisa liberar scripts blob:).
class VyronGate extends AudioWorkletProcessor {
  constructor() {
    super();
    this.on = true; this.auto = true; this.manualDb = -50; this.floor = -60; this.open = true; this.hold = 0; this.g = 1;
    this.peak = -100; this.n = 0;
    this.port.onmessage = e => { const d = e.data || {}; if ("on" in d) this.on = !!d.on; if ("auto" in d) this.auto = !!d.auto; if ("db" in d) this.manualDb = +d.db; };
  }
  process(inputs, outputs) {
    const inp = inputs[0] && inputs[0][0], out = outputs[0] && outputs[0][0];
    if (!out) return true;
    if (!inp) { out.fill(0); if (++this.n >= 36) { this.port.postMessage({ db: -100, limit: -100, open: false }); this.n = 0; } return true; }
    const n = inp.length;
    let s = 0; for (let i = 0; i < n; i++) s += inp[i] * inp[i];
    const db = 10 * Math.log10(s / n + 1e-12);
    const limit = this.auto ? Math.max(-65, Math.min(-40, this.floor + 10)) : this.manualDb;
    if (!this.on) this.open = true;
    else {
      if (db < this.floor) this.floor += (db - this.floor) * 0.02;
      else if (!this.open) this.floor = Math.min(this.floor + 0.0027, -30);
      if (db > limit) { this.open = true; this.hold = Math.round(0.45 * sampleRate / n); }
      else if (this.hold > 0) this.hold--;
      else this.open = false;
    }
    const target = this.open ? 1 : 0;
    const k = target > this.g ? 1 - Math.exp(-1 / (0.002 * sampleRate)) : 1 - Math.exp(-1 / (0.06 * sampleRate));
    let g = this.g;
    for (let i = 0; i < n; i++) { g += (target - g) * k; out[i] = inp[i] * g; }
    this.g = g;
    if (db > this.peak) this.peak = db;
    if (++this.n >= 36) { this.port.postMessage({ db: this.peak, limit: this.on ? limit : -100, open: this.open }); this.peak = -100; this.n = 0; }
    return true;
  }
}
registerProcessor("vyron-gate", VyronGate);
