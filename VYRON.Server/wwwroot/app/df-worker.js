// VYRON v7.37 — Worker do DeepFilterNet (ver deepfilter.js). Carrega o WebAssembly e o modelo da pasta "base"
// (mesmo endereço do VYRON; nada da internet) e limpa cada quadro de 10 ms que o processador de áudio manda.
// Este arquivo é igual em VYRON.Server/wwwroot/app/ e em VYRON/Web/ (app do Windows).
/* global wasm_bindgen */
let st = 0;
self.onmessage = async e => {
  const m = e.data || {};
  if (!m.init) return;
  try {
    const base = new URL(m.base, self.location.href).href;
    if (new URL(base).origin !== self.location.origin) throw new Error("origem diferente");   // só do próprio VYRON
    importScripts(base + "df.js");
    await wasm_bindgen(base + "df_bg.wasm");
    const model = new Uint8Array(await (await fetch(base + "model.tar.gz")).arrayBuffer());
    st = wasm_bindgen.df_create(model, 100);   // limite de atenuação: 100 dB (o modelo decide quanto tirar)
    const frame = wasm_bindgen.df_get_frame_length(st);
    const port = m.port;
    port.onmessage = ev => {
      const inp = ev.data;
      let out;
      try { out = wasm_bindgen.df_process_frame(st, inp); } catch (err) { out = inp; }   // nunca devolve silêncio por erro
      port.postMessage(out, [out.buffer]);
    };
    self.postMessage({ ready: true, frame });
  } catch (err) { self.postMessage({ error: String(err && err.message || err) }); }
};
