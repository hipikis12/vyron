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
    if (!bridgeLoaded) bridgeLoaded = ctx.audioWorklet.addModule(new URL("df-bridge-worklet.js", new URL(workerUrl, location.href)).href);   // v7.40: ao lado do df-worker.js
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
