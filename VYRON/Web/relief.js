// VYRON v6.39 — "escada" para proteger a voz quando o PC está no limite (jogo pesado). Uma etapa por vez, nunca corta a voz:
//   1) desliga a supressão de ruído com IA (só nesta sala)  2) tela pela placa de vídeo (v6.40)  3) 30 fps  4) 15 fps  5) 720p
//   6) 540p  7) pausa a tela.
// Quem chama: o app (processador ≥ 90% por ~10 s, a cada ~10 s enquanto continuar) e a própria página (o navegador diz
// que a tela está limitada pelo processador). Mínimo de 8 s entre etapas. "Voltar à qualidade anterior" desfaz tudo e
// segura a escada por 3 minutos. A página que usa chama Relief.setup({...}).
// v7.88/v7.89: o app não mede mais o processador. Só a própria transmissão decide (o navegador diz "limitada pelo
// processador" e os quadros caem por ~9 s) e a escada é silenciosa (setup({ silent: true, steps: [...] })): sem aviso,
// sem selo "PC no limite", sem desligar a IA e sem pausar — só placa de vídeo, quadros e resolução, um degrau por vez.
"use strict";
(function () {
  const post = m => { try { chrome.webview.postMessage(m); } catch (e) {} };
  const S = { cfg: null, level: 0, last: 0, holdUntil: 0, done: new Set(), stack: [], fpsCap: 0, resCap: 0, orig: null, paused: false, aiWasOn: false };

  async function editEnc(fn) {
    const c = S.cfg, sender = c && c.sender();
    if (!sender || !sender.getParameters) return false;
    const p = sender.getParameters();
    if (!p.encodings || !p.encodings.length) return false;
    if (!S.orig) S.orig = p.encodings.map(e => ({ scale: e.scaleResolutionDownBy || 1, fps: e.maxFramerate || 0 }));
    p.encodings.forEach((e, i) => fn(e, S.orig[i] || { scale: 1, fps: 0 }));
    try { await sender.setParameters(p); return true; } catch (e) { return false; }
  }
  function curFps() { const q = S.cfg.fps() || 30; return S.fpsCap ? Math.min(q, S.fpsCap) : q; }
  function curHeight() { const h = S.cfg.height() || 0; return S.resCap && h > S.resCap ? S.resCap : h; }
  async function capFps(n) { S.fpsCap = n; return editEnc((e, o) => { e.maxFramerate = Math.min(o.fps || n, n); }); }
  async function capRes(h) {
    const src = S.cfg.height() || 0; if (!src) return false;
    S.resCap = h;
    const f = Math.max(1, src / h);
    return editEnc((e, o) => { e.scaleResolutionDownBy = Math.max(o.scale, f); });
  }

  const STEPS = [
    { id: "ai", ok: c => c.aiOn && c.aiOn(), run: async c => { S.aiWasOn = true; await c.aiOff(); return "Desliguei a supressão de ruído com IA nesta sala — ela usa o processador."; } },
    { id: "hw", ok: c => c.sender() && c.canHw && c.canHw(), run: async c => { const ok = await c.toHw(); if (ok) S.orig = null; return ok && "A sua tela passou a ser codificada pela placa de vídeo (H.264), tirando o peso do processador."; } },   // v6.40
    { id: "fps30", ok: c => c.sender() && curFps() > 30, run: async () => (await capFps(30)) && "A sua tela passou para 30 quadros por segundo." },
    { id: "fps15", ok: c => c.sender() && curFps() > 15, run: async () => (await capFps(15)) && "A sua tela passou para 15 quadros por segundo." },
    { id: "res720", ok: c => c.sender() && curHeight() > 760, run: async () => (await capRes(720)) && "A sua tela passou para 720p." },
    { id: "res540", ok: c => c.sender() && curHeight() > 570, run: async () => (await capRes(540)) && "A sua tela passou para 540p." },
    { id: "pause", ok: c => c.sender() && !S.paused && c.pause, run: async c => { S.paused = true; await c.pause(true); return "Pausei a imagem da sua tela para proteger a sua voz."; } },
  ];

  async function step(why) {
    const c = S.cfg; if (!c) return false;
    const now = Date.now();
    if (now < S.holdUntil || now - S.last < 8000) return false;
    for (const s of STEPS) {
      if (c.steps && !c.steps.includes(s.id)) continue;   // v7.89
      if (S.done.has(s.id) || !s.ok(c)) continue;
      S.last = now;
      let text = null;
      try { text = await s.run(c); } catch (e) { text = null; }
      S.done.add(s.id);
      if (!text) continue;
      S.stack.push(s.id); S.level = S.stack.length;
      post({ type: "relief", level: S.level, step: s.id, why: why || "", text: c.silent ? "" : text });
      if (!c.silent) c.notify("PC no limite: " + text, s.id === "pause");
      return true;
    }
    return false;
  }

  async function restore() {
    const c = S.cfg; if (!c) return;
    S.holdUntil = Date.now() + 3 * 60 * 1000;
    if (S.orig) await editEnc((e, o) => { e.scaleResolutionDownBy = o.scale; if (o.fps) e.maxFramerate = o.fps; else delete e.maxFramerate; });
    if (S.paused && c.pause) { try { await c.pause(false); } catch (e) {} }
    if (S.aiWasOn && c.aiBack) { try { await c.aiBack(); } catch (e) {} }
    S.level = 0; S.done.clear(); S.stack = []; S.fpsCap = 0; S.resCap = 0; S.orig = null; S.paused = false; S.aiWasOn = false;
    post({ type: "relief", level: 0, step: "restore", text: c.silent ? "" : "Qualidade de volta ao normal." });
  }

  /**
   * v6.41: o PC voltou ao normal → sobe UM degrau (o app chama depois de ~1 min tranquilo e de novo a cada ~30 s).
   * A placa de vídeo fica (é o melhor jeito); a IA de ruído e a imagem pausada voltam; fps e resolução voltam um passo.
   */
  async function up() {
    const c = S.cfg; if (!c || !S.stack.length) return false;
    const id = S.stack.pop(); S.done.delete(id);
    let text = "";
    if (id === "pause") { S.paused = false; if (c.pause) await c.pause(false); text = "a imagem da sua tela voltou."; }
    else if (id === "ai") { S.aiWasOn = false; if (c.aiBack) await c.aiBack(); text = "a supressão de ruído com IA voltou."; }
    else if (id !== "hw") {
      const has = x => S.stack.includes(x);
      S.fpsCap = has("fps15") ? 15 : has("fps30") ? 30 : 0;
      S.resCap = has("res540") ? 540 : has("res720") ? 720 : 0;
      const src = c.height() || 0;
      await editEnc((e, o) => {
        e.scaleResolutionDownBy = S.resCap && src ? Math.max(o.scale, src / S.resCap) : o.scale;
        if (S.fpsCap) e.maxFramerate = Math.min(o.fps || S.fpsCap, S.fpsCap); else if (o.fps) e.maxFramerate = o.fps; else delete e.maxFramerate;
      });
      text = id === "res540" ? "a sua tela voltou para 720p." : id === "res720" ? "a sua tela voltou para a resolução normal." :
             id === "fps15" ? "a sua tela voltou para 30 quadros por segundo." : "a sua tela voltou para os quadros normais.";
    }
    S.level = S.stack.length;
    post({ type: "relief", level: S.level, step: "up", text: text && !c.silent ? "PC normal: " + text : "" });
    return true;
  }

  /** A tela parou ou começou de novo: as etapas da tela recomeçam (a IA continua desligada se já estava). */
  function screenChanged() {
    ["hw", "fps30", "fps15", "res720", "res540", "pause"].forEach(id => S.done.delete(id));
    S.stack = S.stack.filter(id => id === "ai");
    S.fpsCap = 0; S.resCap = 0; S.orig = null; S.paused = false;
    S.level = S.stack.length;
    post({ type: "relief", level: S.level, step: "screen", text: "" });
  }

  window.Relief = {
    /** cfg: { sender(), fps(), height(), aiOn(), aiOff(), aiBack(), canHw(), toHw(), pause(on), notify(text, important) } */
    setup(cfg) { S.cfg = cfg; },
    step, restore, screenChanged, up,
    get level() { return S.level; },
    get paused() { return S.paused; },
  };
})();
