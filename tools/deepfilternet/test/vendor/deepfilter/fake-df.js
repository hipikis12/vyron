// imitação do pacote do wasm-bindgen (no-modules): metade do volume
self.wasm_bindgen = Object.assign(async function (url) { const r = await fetch(url); if (!r.ok) throw new Error("sem wasm"); }, {
  df_create: (model, lim) => { if (!(model instanceof Uint8Array) || model.length < 4) throw new Error("modelo"); return 1; },
  df_get_frame_length: () => 480,
  df_process_frame: (st, inp) => { if (inp.length !== 480) throw new Error("quadro " + inp.length); const o = new Float32Array(480); for (let i = 0; i < 480; i++) o[i] = inp[i] * 0.5; return o; }
});
