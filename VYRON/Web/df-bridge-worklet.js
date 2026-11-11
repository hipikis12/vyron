// VYRON v7.40 — ponte do DeepFilterNet na thread de áudio (ver deepfilter.js). Arquivo próprio: a página não libera scripts blob:.
// Este arquivo é igual em VYRON.Server/wwwroot/app/ e em VYRON/Web/ (app do Windows).
class VyronDfBridge extends AudioWorkletProcessor {
  constructor(o) {
    super();
    this.frame = (o.processorOptions && o.processorOptions.frame) || 480;
    this.acc = new Float32Array(this.frame); this.accN = 0;
    this.q = []; this.cur = null; this.pos = 0; this.primed = false; this.under = 0; this.blocks = 0;
    this.pending = 0;
    this.port.onmessage = e => { if (e.data && e.data.port) { this.w = e.data.port; this.w.onmessage = ev => { this.pending--; this.q.push(ev.data); }; } };
  }
  process(inputs, outputs) {
    const inp = inputs[0] && inputs[0][0], out = outputs[0] && outputs[0][0];
    if (!out) return true;
    const n = out.length;
    if (inp && this.w) {
      for (let i = 0; i < n; i++) {
        this.acc[this.accN++] = inp[i];
        if (this.accN === this.frame) { const f = this.acc; this.acc = new Float32Array(this.frame); this.accN = 0; this.pending++; this.w.postMessage(f, [f.buffer]); }
      }
    }
    // começa a tocar com 2 quadros guardados (folga para a variação do Worker)
    let have = (this.cur ? this.cur.length - this.pos : 0); for (const b of this.q) have += b.length;
    if (!this.primed && have >= 2 * this.frame) this.primed = true;
    for (let i = 0; i < n; i++) {
      if (!this.primed) { out[i] = 0; continue; }
      if (!this.cur || this.pos >= this.cur.length) { this.cur = this.q.shift() || null; this.pos = 0; }
      if (!this.cur) { out[i] = 0; this.primed = false; this.under++; continue; }
      out[i] = this.cur[this.pos++];
    }
    // a cada ~5 s: o Worker está dando conta? (muitas faltas = PC sem fôlego → a página volta para o RNNoise)
    if (++this.blocks >= 1875) { this.port.postMessage({ under: this.under, backlog: this.pending }); this.under = 0; this.blocks = 0; }
    return true;
  }
}
registerProcessor("vyron-df-bridge", VyronDfBridge);
