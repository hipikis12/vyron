// VYRON v7.37 — supressão de ruído "forte" (DeepFilterNet 3, MIT/Apache-2.0, github.com/Rikorose/DeepFilterNet).
// Separa a voz de música, jogo e barulho bem melhor que o RNNoise, mas pesa mais (por isso é opção, e sai sozinha se o PC
// não der conta). Os arquivos (df.js, df_bg.wasm e o modelo) ficam em /vendor/deepfilter/ — instalados pelo
// tools/deepfilternet/build.sh; sem eles a opção nem aparece e vale o RNNoise.
//
// Como roda: o processador de áudio (thread de áudio) junta o microfone em quadros de 10 ms e manda para um Worker
// (o WebAssembly do DeepFilterNet precisa do que o AudioWorklet não tem); o Worker devolve o quadro limpo.
// Atraso extra: ~30 ms (quadro + folga) mais o do próprio modelo.
// Este arquivo é igual em VYRON.Server/wwwroot/app/ e em VYRON/Web/ (app do Windows).
(function () {
  const BRIDGE = `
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
registerProcessor("vyron-df-bridge", VyronDfBridge);`;

  let bridgeLoaded = null;

  /**
   * base: onde estão os arquivos ("/vendor/deepfilter/" na web; "vendor/deepfilter/" no app). workerUrl: o df-worker.js.
   * Devolve o nó do processador (entra no lugar do RNNoise) ou lança erro. onSlow(): o PC não está dando conta.
   */
  async function create(ctx, base, workerUrl, onSlow) {
    if (ctx.sampleRate !== 48000) throw new Error("precisa de 48 kHz");
    const worker = new Worker(workerUrl);
    const ready = new Promise((res, rej) => {
      const t = setTimeout(() => rej(new Error("o DeepFilterNet demorou para carregar")), 20000);
      worker.onmessage = e => { const m = e.data || {}; if (m.ready) { clearTimeout(t); res(m); } else if (m.error) { clearTimeout(t); rej(new Error(m.error)); } };
      worker.onerror = e => { clearTimeout(t); rej(new Error(e.message || "falha no Worker")); };
    });
    const ch = new MessageChannel();
    worker.postMessage({ init: true, base, port: ch.port1 }, [ch.port1]);
    let info;
    try { info = await ready; } catch (e) { worker.terminate(); throw e; }
    if (!bridgeLoaded) bridgeLoaded = ctx.audioWorklet.addModule(URL.createObjectURL(new Blob([BRIDGE], { type: "text/javascript" })));
    await bridgeLoaded;
    const node = new AudioWorkletNode(ctx, "vyron-df-bridge", { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [1], channelCount: 1, channelCountMode: "explicit", processorOptions: { frame: info.frame } });
    node.port.postMessage({ port: ch.port2 }, [ch.port2]);
    let bad = 0;
    node.port.onmessage = e => {
      const m = e.data || {};
      if (m.under > 40 || m.backlog > 20) { if (++bad >= 2 && onSlow) { onSlow(); bad = -1e9; } } else if (bad > 0) bad = 0;
    };
    node.vyClose = () => { try { node.disconnect(); } catch (e) {} worker.terminate(); };
    return node;
  }

  window.VyDeepFilter = { create };
})();
