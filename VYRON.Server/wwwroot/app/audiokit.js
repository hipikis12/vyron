// VYRON web (v7.0) — o microfone e o som da versão web com o mesmo tratamento do app para Windows:
//   microfone (escolhido) → cancelamento de eco + supressão de ruído + ganho automático do navegador (cada um liga/desliga)
//   → supressão de ruído com IA (RNNoise, roda no seu computador — o mesmo do app) → corte de sons de fundo
//   (sensibilidade automática ou manual, com o medidor) → volume do microfone → "aperte para falar" → trilha enviada.
// Saída: alto-falante/fone escolhido (setSinkId, quando o navegador deixa) e volume geral.
// Tudo fica neste navegador (localStorage "vyron.audio"). Usado pela sala de voz (voice.js) e pela chamada (call.js).
"use strict";
(function () {
  const KEY = "vyron.audio";
  const touch = (() => { try { return matchMedia("(pointer: coarse)").matches && !matchMedia("(pointer: fine)").matches; } catch (e) { return false; } })();
  const D = { micId: "", spkId: "", aec: true, ns: true, agc: true, ai: !touch, gate: true, gateAuto: true, gateDb: -50,
              inVol: 100, outVol: 100, ptt: false, pttKey: "Backquote", pttRelease: 200, strong: false };
  let P = load();
  function load() {
    let o = {};
    try { o = JSON.parse(localStorage.getItem(KEY) || "{}") || {}; } catch (e) {}
    const p = Object.assign({}, D, o);
    p.gateDb = clamp(+p.gateDb, -100, 0, -50); p.inVol = clamp(+p.inVol, 0, 200, 100); p.outVol = clamp(+p.outVol, 0, 100, 100);
    if (!p.outCurve) { if (p.outVol > 0 && p.outVol < 100) p.outVol = Math.max(1, Math.round(100 * Math.cbrt(p.outVol / 100))); p.outCurve = 1; }   // v7.37: mesmo som na barra nova
    p.pttRelease = clamp(+p.pttRelease, 0, 2000, 200); if (typeof p.pttKey !== "string" || !p.pttKey) p.pttKey = D.pttKey;
    return p;
  }
  function clamp(v, a, b, d) { return Number.isFinite(v) ? Math.max(a, Math.min(b, v)) : d; }
  function save() { try { localStorage.setItem(KEY, JSON.stringify(P)); } catch (e) {} }

  const supported = !!(window.AudioContext && window.AudioWorkletNode && navigator.mediaDevices && navigator.mediaDevices.getUserMedia);
  const canSink = typeof HTMLMediaElement !== "undefined" && "setSinkId" in HTMLMediaElement.prototype;

  // ── corte de sons de fundo (o mesmo do app: decide a cada ~2,7 ms na thread de áudio) + medidor ──
  const GATE = `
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
registerProcessor("vyron-gate", VyronGate);`;

  const S = { ctx: null, raw: null, src: null, ai: null, aiOk: false, aiTried: false, gate: null, gain: null, open: null, dest: null, out: null,
              clones: new Set(), transmit: true, pttOpen: false, pttTimer: 0, meter: { db: -100, limit: -50, open: true }, building: null, noAi48: false };
  const listeners = { send: new Set(), out: new Set(), meter: new Set(), notice: new Set() };
  const emit = (k, v) => { for (const f of listeners[k]) { try { f(v); } catch (e) {} } };

  async function openRaw() {
    const a = { echoCancellation: P.aec, noiseSuppression: P.ns, autoGainControl: P.agc, channelCount: 1 };
    if (P.micId) a.deviceId = { exact: P.micId };
    try { return await navigator.mediaDevices.getUserMedia({ audio: a, video: false }); }
    catch (e) {
      if (P.micId && (e.name === "OverconstrainedError" || e.name === "NotFoundError")) { delete a.deviceId; return navigator.mediaDevices.getUserMedia({ audio: a, video: false }); }   // o microfone escolhido saiu: usa o padrão
      throw e;
    }
  }
  function newCtx() {
    // a IA precisa de 48 kHz; o Firefox não junta fontes de taxa diferente — nesse caso usa a taxa do aparelho e sem IA
    try { return new AudioContext({ sampleRate: 48000, latencyHint: "interactive" }); } catch (e) { S.noAi48 = true; return new AudioContext({ latencyHint: "interactive" }); }
  }
  async function loadAi(ctx) {
    if (S.aiTried) return S.aiOk;
    S.aiTried = true;
    try {
      if (ctx.sampleRate !== 48000) throw new Error("taxa " + ctx.sampleRate);
      await ctx.audioWorklet.addModule("/vendor/rnnoise-worklet.js");
      let wasm;
      try { wasm = await (await fetch("/vendor/rnnoise_simd.wasm")).arrayBuffer(); await WebAssembly.compile(wasm); }
      catch (e) { wasm = await (await fetch("/vendor/rnnoise.wasm")).arrayBuffer(); await WebAssembly.compile(wasm); }
      S.aiWasm = wasm; S.aiOk = true;
    } catch (e) { S.aiOk = false; S.aiErr = String(e && e.message || e); }
    return S.aiOk;
  }

  // v7.37: IA "forte" (DeepFilterNet) — só se o servidor tiver os arquivos e o navegador estiver em 48 kHz
  let dfAvail = null;
  function deepFilterAvailable() {
    if (dfAvail === null) dfAvail = fetch("/vendor/deepfilter/VERSION", { cache: "no-store" }).then(r => r.ok && !!window.VyDeepFilter && typeof Worker === "function", () => false);
    return dfAvail;
  }

  /** monta (ou remonta, mantendo a trilha enviada) a cadeia do microfone */
  async function build() {
    if (S.building) return S.building;
    S.building = (async () => {
      const raw = await openRaw();
      if (!S.ctx) {
        S.ctx = newCtx();
        await S.ctx.audioWorklet.addModule(URL.createObjectURL(new Blob([GATE], { type: "text/javascript" })));
        S.gate = new AudioWorkletNode(S.ctx, "vyron-gate", { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [1] });
        S.gate.port.onmessage = e => { S.meter = e.data; emit("meter", S.meter); };
        S.gain = S.ctx.createGain(); S.open = S.ctx.createGain(); S.dest = S.ctx.createMediaStreamDestination();
        S.gate.connect(S.gain); S.gain.connect(S.open); S.open.connect(S.dest);
        S.out = S.dest.stream.getAudioTracks()[0];
      }
      try { await S.ctx.resume(); } catch (e) {}
      if (S.raw) S.raw.getTracks().forEach(t => t.stop());
      if (S.src) { try { S.src.disconnect(); } catch (e) {} }
      if (S.ai) { try { S.ai.vyClose ? S.ai.vyClose() : S.ai.disconnect(); } catch (e) {} S.ai = null; }
      S.raw = raw; S.isLinked = false;
      try { S.src = S.ctx.createMediaStreamSource(raw); }
      catch (e) {   // Firefox: taxa diferente — refaz tudo na taxa do aparelho (sem a IA)
        raw.getTracks().forEach(t => t.stop()); S.raw = null;
        try { S.ctx.close(); } catch (e2) {}
        S.ctx = null; S.noAi48 = true; S.aiTried = true; S.aiOk = false;
        return await buildFallback();
      }
      let head = S.gate;
      // v7.37: forte (DeepFilterNet) no lugar do RNNoise; se o PC não der conta, volta sozinho para o RNNoise
      if (P.ai && P.strong && !S.dfSlow && S.ctx.sampleRate === 48000 && await deepFilterAvailable()) {
        try {
          S.ai = await VyDeepFilter.create(S.ctx, "/vendor/deepfilter/", "/app/df-worker.js?v=7390", () => {
            S.dfSlow = true; emit("notice", "A supressão de ruído forte pesou demais neste aparelho — voltando para a normal.");
            build().catch(() => {});
          });
          S.ai.connect(S.gate); head = S.ai;
        } catch (e) { S.ai = null; S.dfErr = String(e && e.message || e); }
      }
      if (head === S.gate && P.ai && await loadAi(S.ctx)) {
        try { S.ai = new AudioWorkletNode(S.ctx, "@sapphi-red/web-noise-suppressor/rnnoise", { processorOptions: { maxChannels: 1, wasmBinary: S.aiWasm } }); S.ai.connect(S.gate); head = S.ai; }
        catch (e) { S.ai = null; S.aiOk = false; }
      }
      S.head = head;
      S.raw.getAudioTracks()[0].onended = () => { if (S.clones.size) reopen().catch(() => {}); };   // tirou o microfone: volta no padrão
      applyLevels();
      return S.out;
    })();
    try { return await S.building; } finally { S.building = null; }
  }
  async function buildFallback() {   // a mesma cadeia sem forçar 48 kHz
    const raw = await openRaw();
    S.ctx = new AudioContext({ latencyHint: "interactive" });
    await S.ctx.audioWorklet.addModule(URL.createObjectURL(new Blob([GATE], { type: "text/javascript" })));
    S.gate = new AudioWorkletNode(S.ctx, "vyron-gate", { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [1] });
    S.gate.port.onmessage = e => { S.meter = e.data; emit("meter", S.meter); };
    S.gain = S.ctx.createGain(); S.open = S.ctx.createGain(); S.dest = S.ctx.createMediaStreamDestination();
    S.gate.connect(S.gain); S.gain.connect(S.open); S.open.connect(S.dest);
    S.out = S.dest.stream.getAudioTracks()[0];
    S.raw = raw; S.isLinked = false; S.src = S.ctx.createMediaStreamSource(raw); S.head = S.gate;
    applyLevels();
    return S.out;
  }
  function linked(on) {   // microfone ligado/desligado da cadeia (fechado e sem "aperte para falar": a cadeia dorme)
    if (!S.src || !S.head) return;
    if (on && !S.isLinked) { try { S.src.connect(S.head); } catch (e) {} S.isLinked = true; }
    else if (!on && S.isLinked) { try { S.src.disconnect(); } catch (e) {} S.isLinked = false; }
  }
  function sending() { return S.transmit && (!P.ptt || S.pttOpen); }
  function applyLevels() {
    if (!S.ctx) return;
    S.gate.port.postMessage({ on: !!P.gate, auto: P.gateAuto !== false, db: P.gateDb });
    S.gain.gain.value = P.inVol / 100;
    const send = sending();
    S.open.gain.setTargetAtTime(send ? 1 : 0, S.ctx.currentTime, 0.01);
    const awake = S.transmit || S.testing;   // com "aperte para falar" fica acordada (não corta o começo)
    linked(awake);
    if (awake && S.ctx.state === "suspended") S.ctx.resume().catch(() => {});
    else if (!awake && S.ctx.state === "running") S.ctx.suspend().catch(() => {});
  }
  async function reopen() { if (S.ctx || S.clones.size) await build(); }
  function teardown() {
    try { if (S.raw) S.raw.getTracks().forEach(t => t.stop()); } catch (e) {}
    try { if (S.ctx) S.ctx.close(); } catch (e) {}
    S.ctx = S.raw = S.src = S.ai = S.gate = S.gain = S.open = S.dest = S.out = S.head = null; S.isLinked = false; S.aiTried = false; S.aiOk = false;
    S.transmit = true; S.pttOpen = false;
  }

  /** Trilha do microfone já tratada (uma cópia por quem usa: sala, chamada, teste). Erro = sem microfone/permissão. */
  async function acquire() {
    if (!supported) throw new Error("navegador sem processamento de áudio");
    const out = S.out && S.out.readyState === "live" ? S.out : await build();
    const c = out.clone(); S.clones.add(c);
    applyLevels();
    return c;
  }
  function release(t) {
    if (t) { try { t.stop(); } catch (e) {} S.clones.delete(t); }
    if (!S.clones.size && !S.testing) teardown();
  }
  function setTransmit(on) { S.transmit = !!on; applyLevels(); emit("send", sending()); }

  // ── aperte para falar (tecla com a aba do VYRON em foco, ou o botão segurado na sala) ──
  function ptt(open) {
    if (!P.ptt) return;
    clearTimeout(S.pttTimer);
    if (open) { if (!S.pttOpen) { S.pttOpen = true; applyLevels(); emit("send", sending()); } }
    else S.pttTimer = setTimeout(() => { S.pttOpen = false; applyLevels(); emit("send", sending()); }, P.pttRelease);
  }
  const typing = el => el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName));
  window.addEventListener("keydown", e => { if (P.ptt && S.clones.size && e.code === P.pttKey && !e.repeat && !typing(e.target) && !S.capturing) ptt(true); }, true);
  window.addEventListener("keyup", e => { if (P.ptt && e.code === P.pttKey && !S.capturing) ptt(false); }, true);
  window.addEventListener("blur", () => { if (S.pttOpen) { clearTimeout(S.pttTimer); S.pttOpen = false; applyLevels(); emit("send", sending()); } });

  // ── saída do som ──
  function applyOut(el, vol) {
    if (!el) return;
    el.volume = Math.max(0, Math.min(1, (vol == null ? 1 : vol) * Math.pow(P.outVol / 100, 3)));   // v7.37: volume geral na curva do ouvido
    const want = P.spkId || "";
    if (canSink && el.__vySink !== want) { el.__vySink = want; el.setSinkId(want).catch(() => { el.__vySink = null; }); }
  }

  /** muda preferências; o que precisa de microfone novo reabre a cadeia (a trilha enviada continua a mesma) */
  async function set(patch) {
    const old = Object.assign({}, P);
    Object.assign(P, patch); P = Object.assign({}, D, P); save();
    if (["micId", "aec", "ns", "agc", "ai", "strong"].some(k => old[k] !== P[k]) && S.ctx) await reopen();
    else applyLevels();
    if (old.ptt !== P.ptt) { S.pttOpen = false; applyLevels(); emit("send", sending()); }
    if (old.outVol !== P.outVol || old.spkId !== P.spkId) emit("out", P);
  }
  async function devices() {
    try { const l = await navigator.mediaDevices.enumerateDevices(); return { inputs: l.filter(d => d.kind === "audioinput"), outputs: l.filter(d => d.kind === "audiooutput") }; }
    catch (e) { return { inputs: [], outputs: [] }; }
  }
  function keyName(code) {
    if (!code) return "—";
    return code.replace(/^Key/, "").replace(/^Digit/, "").replace("Backquote", "' (aspas)").replace("Space", "Espaço").replace(/^Numpad/, "Num ").replace("ControlLeft", "Ctrl esq.").replace("ControlRight", "Ctrl dir.")
      .replace("ShiftLeft", "Shift esq.").replace("ShiftRight", "Shift dir.").replace("AltLeft", "Alt").replace("AltRight", "AltGr").replace("CapsLock", "Caps Lock");
  }

  // ── tela de configurações (Configurações › Voz e áudio) ──
  function renderSettings(box, A) {
    const esc = s => String(s).replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);
    const tg = (id, on, t, d, dis) => '<label class="check aud-row"><input type="checkbox" id="' + id + '"' + (on ? " checked" : "") + (dis ? " disabled" : "") + '><span><b>' + t + "</b><small>" + d + "</small></span></label>";
    const inCall = S.clones.size > 0;
    box.innerHTML = '<h3>Voz e áudio</h3>' +
      (supported ? "" : '<div class="banner">Este navegador não tem o processamento de áudio do VYRON: a voz vai como o navegador entrega. Use o Chrome, Edge ou Firefox atualizados.</div>') +
      '<div class="card"><div class="field"><label>Microfone</label><select class="input" id="audMic"><option value="">Padrão do sistema</option></select></div>' +
      '<div class="field"><label>Saída do som</label>' + (canSink ? '<select class="input" id="audSpk"><option value="">Padrão do sistema</option></select>' : '<p class="muted small" style="margin:4px 0">Este navegador toca na saída padrão do sistema (troque nas configurações de som do computador).</p>') + "</div>" +
      '<div class="field"><label>Volume do microfone <b id="audInV"></b></label><input type="range" id="audIn" min="0" max="200" step="5"></div>' +
      '<div class="field"><label>Volume do som <b id="audOutV"></b></label><input type="range" id="audOut" min="0" max="100" step="5"></div></div>' +
      '<h3 style="margin-top:20px">Sensibilidade do microfone</h3><div class="card">' +
      tg("audGate", P.gate, "Cortar sons de fundo", "Só transmite quando você fala: teclado, ventilador e respiração ficam de fora.") +
      tg("audGateAuto", P.gateAuto, "Ajustar a sensibilidade sozinho", "O VYRON mede o ruído do seu ambiente e escolhe o limite.") +
      '<div class="aud-meter" id="audMeter" title="Barra = o seu som • traço = o limite: acima dele você transmite"><i id="audLvl"></i><b id="audLim"></b></div>' +
      '<div class="field" id="audManual"><label>Limite manual <b id="audDbV"></b></label><input type="range" id="audDb" min="-100" max="0" step="1"></div>' +
      '<div class="aud-test"><button class="btn sm" id="audTest">🎙️ Testar o microfone</button><span class="muted small" id="audTestTip">' + (inCall ? "Falando na sala agora: o medidor mostra o seu som." : "Ouça como você chega para os outros (use fone).") + "</span></div></div>" +
      '<h3 style="margin-top:20px">Tratamento da voz</h3><div class="card">' +
      tg("audAi", P.ai && !S.noAi48, "Supressão de ruído com IA", "Tira teclado, cliques, cachorro latindo e barulho da rua deixando só a voz. Roda no seu computador (gasta um pouco de processador)." + (S.noAi48 ? " Indisponível neste navegador." : ""), S.noAi48) +
      '<div id="audStrongRow" style="display:none">' + tg("audStrong", P.strong, "Supressão de ruído forte (DeepFilterNet)", "IA mais forte: separa a voz de música e de jogo. Pesa mais (no celular ou PC simples, deixe desligado — se pesar demais, o VYRON volta sozinho para a normal).") + "</div>" +
      tg("audNs", P.ns, "Supressão de ruído do navegador", "Remove ruídos constantes (ventilador, ar-condicionado).") +
      tg("audAec", P.aec, "Cancelamento de eco", "Não deixa o som da sala voltar pelo microfone quando você usa caixa de som.") +
      tg("audAgc", P.agc, "Ganho automático", "Deixa a sua voz no mesmo volume, perto ou longe do microfone.") + "</div>" +
      '<h3 style="margin-top:20px">Modo de entrada</h3><div class="card">' +
      '<label class="check aud-row"><input type="radio" name="audMode" value="vad"' + (P.ptt ? "" : " checked") + '><span><b>Detecção de voz</b><small>Transmite quando você fala.</small></span></label>' +
      '<label class="check aud-row"><input type="radio" name="audMode" value="ptt"' + (P.ptt ? " checked" : "") + '><span><b>Aperte para falar</b><small>Só transmite segurando a tecla (com a aba do VYRON aberta) ou o botão 🎙️ da sala.</small></span></label>' +
      '<div id="audPttBox"><div class="field"><label>Tecla</label><button class="btn sm" id="audKey"></button></div>' +
      '<div class="field"><label>Soltar depois de <b id="audRelV"></b></label><input type="range" id="audRel" min="0" max="1000" step="50"></div></div></div>' +
      '<p class="muted small">Fica guardado neste navegador. No app para Windows as opções ficam nas configurações dele.</p>';
    const $ = s => box.querySelector(s);
    const fill = async () => {
      const d = await devices();
      const opt = (l, cur) => l.map((x, i) => '<option value="' + esc(x.deviceId) + '"' + (x.deviceId === cur ? " selected" : "") + ">" + esc(x.label || ("Aparelho " + (i + 1))) + "</option>").join("");
      const m = $("#audMic"); if (m) m.innerHTML = '<option value="">Padrão do sistema</option>' + opt(d.inputs.filter(x => x.deviceId && x.deviceId !== "default" && x.deviceId !== "communications"), P.micId);
      const s = $("#audSpk"); if (s) s.innerHTML = '<option value="">Padrão do sistema</option>' + opt(d.outputs.filter(x => x.deviceId && x.deviceId !== "default" && x.deviceId !== "communications"), P.spkId);
    };
    fill();
    const paint = () => {
      $("#audIn").value = P.inVol; $("#audInV").textContent = P.inVol + "%";
      $("#audOut").value = P.outVol; $("#audOutV").textContent = P.outVol + "%";
      $("#audDb").value = P.gateDb; $("#audDbV").textContent = P.gateDb + " dB";
      $("#audGateAuto").disabled = !P.gate; $("#audManual").style.display = P.gate && !P.gateAuto ? "" : "none";
      $("#audPttBox").style.display = P.ptt ? "" : "none";
      $("#audKey").textContent = S.capturing ? "Aperte a tecla…" : keyName(P.pttKey);
      $("#audRel").value = P.pttRelease; $("#audRelV").textContent = P.pttRelease + " ms";
    };
    paint();
    const on = (sel, ev, f) => { const el = $(sel); if (el) el[ev] = f; };
    on("#audMic", "onchange", async e => { await set({ micId: e.target.value }); A.toast("Microfone trocado.", true); });
    on("#audSpk", "onchange", async e => { await set({ spkId: e.target.value }); if (S.testEl) applyOut(S.testEl, 1); A.toast("Saída do som trocada.", true); });
    on("#audIn", "oninput", e => { set({ inVol: +e.target.value }); paint(); });
    on("#audOut", "oninput", e => { set({ outVol: +e.target.value }); if (S.testEl) applyOut(S.testEl, 1); paint(); });
    on("#audDb", "oninput", e => { set({ gateDb: +e.target.value }); paint(); });
    on("#audGate", "onchange", e => { set({ gate: e.target.checked }); paint(); });
    on("#audGateAuto", "onchange", e => { set({ gateAuto: e.target.checked }); paint(); });
    on("#audAi", "onchange", e => set({ ai: e.target.checked }));
    on("#audStrong", "onchange", e => { S.dfSlow = false; set({ strong: e.target.checked }); });   // v7.37
    deepFilterAvailable().then(ok => { const r = $("#audStrongRow"); if (r && ok && !S.noAi48) r.style.display = ""; });
    on("#audNs", "onchange", e => set({ ns: e.target.checked }));
    on("#audAec", "onchange", e => { set({ aec: e.target.checked }); if (!e.target.checked) A.toast("Sem o cancelamento de eco, use fone para os outros não ouvirem a si mesmos."); });
    on("#audAgc", "onchange", e => set({ agc: e.target.checked }));
    box.querySelectorAll("input[name=audMode]").forEach(r => r.onchange = () => { set({ ptt: r.value === "ptt" }); paint(); });
    on("#audRel", "oninput", e => { set({ pttRelease: +e.target.value }); paint(); });
    on("#audKey", "onclick", () => {
      S.capturing = true; paint();
      const k = e => { e.preventDefault(); e.stopPropagation(); window.removeEventListener("keydown", k, true); S.capturing = false;
        if (e.code !== "Escape") set({ pttKey: e.code }); paint(); };
      window.addEventListener("keydown", k, true);
    });
    // medidor: do microfone da sala/chamada, ou do teste
    const lvl = $("#audLvl"), lim = $("#audLim");
    const pct = db => Math.max(0, Math.min(100, (db + 100)));
    const meter = m => { if (!document.body.contains(box)) return; lvl.style.width = pct(m.db) + "%"; lvl.className = m.open ? "open" : ""; lim.style.left = pct(m.limit) + "%"; lim.style.display = P.gate ? "" : "none"; };
    listeners.meter.add(meter);
    const stopTest = () => {
      if (S.testEl) { S.testEl.pause(); S.testEl.srcObject = null; S.testEl = null; }
      if (S.testTrack) { S.testing = false; release(S.testTrack); S.testTrack = null; }
      const b = $("#audTest"); if (b) b.textContent = "🎙️ Testar o microfone";
    };
    on("#audTest", "onclick", async () => {
      if (S.testTrack) { stopTest(); return; }
      try {
        S.testing = true; S.testTrack = await acquire();
        const solo = S.clones.size === 1;   // fora da sala: ouve a si mesmo (dentro da sala, só o medidor — não toca para não dar eco)
        if (solo) { S.testEl = new Audio(); S.testEl.srcObject = new MediaStream([S.testTrack]); applyOut(S.testEl, 1); S.testEl.play().catch(() => {}); }
        $("#audTest").textContent = "⏹ Parar o teste";
        $("#audTestTip").textContent = solo ? "Fale: você ouve como chega para os outros. Barra verde = transmitindo." : "Fale: a barra verde é quando você transmite.";
      } catch (e) { S.testing = false; A.toast("Não deu para abrir o microfone: " + (e.message || e)); }
    });
    // ao sair da tela: para o teste e o medidor
    const watch = setInterval(() => { if (!document.body.contains(box)) { clearInterval(watch); listeners.meter.delete(meter); stopTest(); } }, 500);
  }

  window.VyAudio = {
    supported, canSink, get prefs() { return Object.assign({}, P); }, set, devices, acquire, release, setTransmit,
    sending, ptt, applyOut, renderSettings, keyName,
    get aiActive() { return !!S.ai; }, get meter() { return S.meter; },
    on(ev, f) { listeners[ev].add(f); return () => listeners[ev].delete(f); },
    _state: S   // testes
  };
})();
