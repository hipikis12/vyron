// VYRON (v6.21) — mensagem de áudio: gravar (com a escolha "temporário" na hora de enviar) e tocar.
// O MESMO arquivo é usado pela versão web (wwwroot/shared/voicemsg.js) e pelo app para Windows (VYRON/Web/voicemsg.js,
// dentro da página do chat). A compilação automática do GitHub confere que as duas cópias são iguais.
//
//  • Gravar: VyAudioMsg.record(host, { once, maxMs }) mostra a barra de gravação dentro de "host" e devolve
//    { blob, mime, ms, wave, once } ao enviar (ou null se cancelar).
//  • Tocar: VyAudioMsg.html(att, ctx) desenha o áudio; VyAudioMsg.hydrate(root, ctx) liga os botões.
//    ctx = { me, mine, fetch(att, once) → Promise<Blob>, heard(att) (opcional), toast(msg) }
//  • Temporário ("ouvir uma vez"): o áudio inteiro vem uma vez só; depois de ouvir, some (o servidor recusa a segunda vez).
"use strict";
(function () {
  const WAVE = "0123456789abcdefghijklmnopqrstuv";   // 32 níveis, um caractere cada (até 64 barras)
  const BARS = 48;
  const esc = s => String(s == null ? "" : s).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  const fmt = ms => { const s = Math.max(0, Math.round(ms / 1000)); return Math.floor(s / 60) + ":" + String(s % 60).padStart(2, "0"); };

  // estilos próprios (iguais na web e no app; usam as cores do tema quando existem)
  (function css() {
    if (document.getElementById("vy-voice-css")) return;
    const css =
      ".vy-msg{display:inline-flex;align-items:center;gap:10px;max-width:min(440px,100%);padding:8px 12px;border-radius:18px;background:var(--panel,#2b2d31);margin:2px 0;flex-wrap:wrap}" +
      ".vy-msg.once{box-shadow:inset 0 0 0 1px rgba(250,168,26,.55)}" +
      ".vy-play{width:36px;height:36px;border-radius:50%;border:0;background:var(--accent,#e5222e);color:#fff;font-size:14px;cursor:pointer;flex:none;display:inline-flex;align-items:center;justify-content:center}" +
      ".vy-play.off{background:rgba(255,255,255,.08);cursor:default}" +
      ".vy-wave{display:flex;align-items:center;gap:2px;height:30px;flex:1;min-width:120px;cursor:pointer}" +
      ".vy-wave i{flex:1;min-width:2px;max-width:4px;border-radius:2px;background:rgba(255,255,255,.28)}.vy-wave i.on{background:var(--accent,#e5222e)}" +
      ".vy-msg.sent .vy-wave,.vy-msg.heard .vy-wave{cursor:default;opacity:.45}" +
      ".vy-t{font-size:12px;color:var(--muted,#b5bac1);min-width:34px;font-variant-numeric:tabular-nums}" +
      ".vy-rate{border:0;background:rgba(255,255,255,.08);color:var(--text-normal,#dbdee1);border-radius:10px;font-size:11px;padding:2px 7px;cursor:pointer}" +
      ".vy-rate.on{background:var(--accent,#22e4d6);color:#04201e;font-weight:700}" +
      ".vy-tag{flex-basis:100%;font-size:11.5px;color:#faa81a;margin-left:46px}" +
      ".vy-rec{display:flex;align-items:center;gap:10px;padding:8px 10px;border-radius:8px;background:var(--input,#383a40);min-height:44px;box-sizing:border-box;flex-wrap:wrap}" +
      ".vy-rec button{border:0;cursor:pointer;border-radius:16px;font-size:13px;height:32px;padding:0 12px;background:rgba(255,255,255,.08);color:var(--text-normal,#dbdee1)}" +
      ".vy-rec .vy-rec-x{width:32px;padding:0}.vy-rec .vy-rec-go{width:40px;padding:0;background:var(--accent,#e5222e);color:#fff;font-size:15px}" +
      ".vy-rec .vy-rec-once.on{background:#faa81a;color:#1e1f22;font-weight:600}" +
      ".vy-rec-dot{width:10px;height:10px;border-radius:50%;background:#f23f43;animation:vyblink 1s infinite;flex:none}" +
      ".vy-rec-t{font-variant-numeric:tabular-nums;color:var(--text,#f2f3f5);min-width:38px}" +
      ".vy-rec-lv{display:flex;align-items:center;gap:2px;height:26px;flex:1;min-width:60px;overflow:hidden}.vy-rec-lv i{width:3px;border-radius:2px;background:#f23f43;flex:none}" +
      "@keyframes vyblink{50%{opacity:.25}}" +
      "@media (max-width:640px){.vy-rec .vy-rec-once{font-size:12px;padding:0 9px}.vy-tag{margin-left:0}}";
    // v6.95: folha de estilo "construída" (não é um <style> na página) — vale com a CSP sem estilo embutido
    try {
      if (window.CSSStyleSheet && "adoptedStyleSheets" in document) {
        const sh = new CSSStyleSheet(); sh.replaceSync(css);
        document.adoptedStyleSheets = [...document.adoptedStyleSheets, sh];
        const mark = document.createElement("meta"); mark.id = "vy-voice-css"; (document.head || document.documentElement).appendChild(mark);
        return;
      }
    } catch (e) {}
    const s = document.createElement("style"); s.id = "vy-voice-css"; s.textContent = css;   // navegador antigo
    (document.head || document.documentElement).appendChild(s);
  })();

  function supported() { return !!(navigator.mediaDevices && navigator.mediaDevices.getUserMedia && window.MediaRecorder); }

  function pickMime() {
    const list = ["audio/webm;codecs=opus", "audio/ogg;codecs=opus", "audio/mp4", "audio/webm"];
    for (const m of list) { try { if (MediaRecorder.isTypeSupported(m)) return m; } catch (e) {} }
    return "";
  }
  function extOf(mime) { return /ogg/.test(mime) ? "ogg" : /mp4|aac/.test(mime) ? "m4a" : "webm"; }

  /** Reduz os níveis medidos (0–1) para até BARS barras e codifica em texto (0–v). */
  function encodeWave(levels) {
    if (!levels.length) return "";
    const n = Math.min(BARS, levels.length), out = [];
    let peak = 0; for (const v of levels) peak = Math.max(peak, v);
    const scale = peak > 0.01 ? 1 / peak : 1;
    for (let i = 0; i < n; i++) {
      const a = Math.floor(i * levels.length / n), b = Math.max(a + 1, Math.floor((i + 1) * levels.length / n));
      let m = 0; for (let j = a; j < b; j++) m = Math.max(m, levels[j]);
      out.push(WAVE[Math.max(1, Math.min(31, Math.round(Math.sqrt(m * scale) * 31)))]);
    }
    return out.join("");
  }
  function decodeWave(s) {
    const v = [...String(s || "")].map(c => Math.max(0, WAVE.indexOf(c)) / 31);
    if (v.length) return v;
    return Array.from({ length: 32 }, (_, i) => 0.25 + 0.2 * Math.abs(Math.sin(i * 1.7)));   // sem ondas: desenho neutro
  }

  // ── gravar ───────────────────────────────────────────────
  let recording = null;
  function busy() { return !!recording; }

  function record(host, opts) {
    opts = opts || {};
    if (recording) return Promise.resolve(null);
    const maxMs = opts.maxMs || 15 * 60 * 1000;
    return new Promise(async resolve => {
      let stream;
      try { stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true } }); }
      catch (e) {
        const msg = e && e.name === "NotAllowedError" ? "Sem permissão para usar o microfone. Libere o microfone para o VYRON e tente de novo."
          : e && e.name === "NotFoundError" ? "Nenhum microfone encontrado." : "Não foi possível abrir o microfone: " + (e && e.message || e);
        if (opts.toast) opts.toast(msg);
        resolve(null); return;
      }
      const mime = pickMime();
      let rec;
      try { rec = new MediaRecorder(stream, Object.assign({ audioBitsPerSecond: 32000 }, mime ? { mimeType: mime } : {})); }
      catch (e) { stream.getTracks().forEach(t => t.stop()); if (opts.toast) opts.toast("Este navegador não grava áudio."); resolve(null); return; }
      const chunks = [], levels = [];
      let once = !!opts.once, started = performance.now(), done = false, timer = 0, ac = null, an = null, buf = null;
      try {
        ac = new (window.AudioContext || window.webkitAudioContext)();
        const src = ac.createMediaStreamSource(stream); an = ac.createAnalyser(); an.fftSize = 1024; src.connect(an);
        if (ac.state === "suspended" && ac.resume) ac.resume().catch(() => {});   // alguns navegadores começam parados
        buf = new Float32Array(an.fftSize);
      } catch (e) { ac = null; }

      const bar = document.createElement("div");
      bar.className = "vy-rec";
      bar.innerHTML = '<button type="button" class="vy-rec-x" title="Cancelar (Esc)">🗑</button><span class="vy-rec-dot"></span><span class="vy-rec-t">0:00</span>' +
        '<div class="vy-rec-lv"></div>' +
        '<button type="button" class="vy-rec-once" aria-pressed="false" title="Temporário: cada pessoa ouve uma vez e o áudio some">⏱ Temporário</button>' +
        '<button type="button" class="vy-rec-go" title="Enviar (Enter)">➤</button>';
      host.appendChild(bar);
      const lv = bar.querySelector(".vy-rec-lv"), tEl = bar.querySelector(".vy-rec-t"), onceBtn = bar.querySelector(".vy-rec-once");
      const live = [];
      const paintOnce = () => { onceBtn.classList.toggle("on", once); onceBtn.setAttribute("aria-pressed", once ? "true" : "false"); onceBtn.textContent = once ? "⏱ Temporário: ouvir uma vez" : "⏱ Temporário"; };
      paintOnce();
      onceBtn.onclick = () => { once = !once; paintOnce(); };

      const finish = send => {
        if (done) return; done = true;
        clearInterval(timer); document.removeEventListener("keydown", keys, true);
        const ms = Math.round(performance.now() - started);
        rec.onstop = () => {
          stream.getTracks().forEach(t => t.stop()); try { if (ac) ac.close(); } catch (e) {}
          bar.remove(); recording = null;
          if (!send) { resolve(null); return; }
          if (ms < 700) { if (opts.toast) opts.toast("Áudio curto demais: segure por pelo menos 1 segundo."); resolve(null); return; }
          const type = (rec.mimeType || mime || "audio/webm").split(";")[0];
          resolve({ blob: new Blob(chunks, { type }), mime: type, ext: extOf(type), ms: Math.min(ms, maxMs), wave: encodeWave(levels), once });
        };
        try { rec.stop(); } catch (e) { rec.onstop(); }
      };
      const keys = e => {
        if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); finish(false); }
        else if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); e.stopPropagation(); finish(true); }
      };
      document.addEventListener("keydown", keys, true);
      bar.querySelector(".vy-rec-x").onclick = () => finish(false);
      bar.querySelector(".vy-rec-go").onclick = () => finish(true);
      rec.ondataavailable = e => { if (e.data && e.data.size) chunks.push(e.data); };
      rec.start(250);
      recording = { finish };
      timer = setInterval(() => {
        const ms = performance.now() - started;
        tEl.textContent = fmt(ms);
        let v = 0;
        if (an) { an.getFloatTimeDomainData(buf); let s = 0; for (let i = 0; i < buf.length; i++) s += buf[i] * buf[i]; v = Math.sqrt(s / buf.length); }
        levels.push(v);
        live.push(v); if (live.length > 40) live.shift();
        lv.innerHTML = live.map(x => '<i style="height:' + Math.max(8, Math.min(100, Math.round(Math.sqrt(x) * 260))) + '%"></i>').join("");
        if (ms >= maxMs) { if (opts.toast) opts.toast("Limite de 15 minutos: o áudio foi enviado."); finish(true); }
      }, 100);
    });
  }
  /** Para a gravação em andamento (trocou de conversa, saiu da página): cancela sem enviar. */
  function cancel() { if (recording) recording.finish(false); }

  // ── tocar ────────────────────────────────────────────────
  const players = new Map();   // id do anexo → { audio, url, once, played } (sobrevive aos redesenhos da lista)
  // v7.65: velocidade dos áudios (1×, 1,5×, 2×) — escolhida uma vez, vale para todos os áudios e fica guardada neste aparelho
  const RATES = [1, 1.5, 2];
  let rate = 1;
  try { const r = parseFloat(localStorage.getItem("vyron.voiceRate") || "1"); if (RATES.includes(r)) rate = r; } catch (e) {}
  const rateText = r => String(r).replace(".", ",") + "×";
  function setRate(r) {
    rate = r;
    try { localStorage.setItem("vyron.voiceRate", String(r)); } catch (e) {}
    for (const [, p] of players) if (p.audio) { p.audio.playbackRate = r; try { p.audio.preservesPitch = true; } catch (e) {} }
    for (const b of document.querySelectorAll(".vy-rate")) { b.textContent = rateText(r); b.classList.toggle("on", r !== 1); }
  }

  /** Situação do áudio temporário para quem está vendo. */
  function stateOf(att, ctx) {
    if (!att.once) return "play";
    const heard = att.heardBy || [];
    if (ctx.mine) return "sent";
    if (players.has(att.id)) return "play";   // já baixou nesta tela: pode terminar de ouvir
    if (att.gone || heard.includes(ctx.me)) return "heard";
    return "ready";
  }

  function html(att, ctx) {
    const st = stateOf(att, ctx), wave = decodeWave(att.waveform), dur = att.durationMs || 0;
    const bars = wave.map(v => '<i style="height:' + Math.round(14 + v * 86) + '%"></i>').join("");
    const heardN = (att.heardBy || []).length;
    let label = fmt(dur), side = "", cls = "vy-msg";
    if (att.once) cls += " once";
    if (st === "sent") { cls += " sent"; side = '<span class="vy-tag">⏱ Temporário' + (heardN ? " • ouvido" + (ctx.dm ? "" : " por " + heardN) + " ✓" : " • ainda não ouvido") + "</span>"; }
    else if (st === "heard") { cls += " heard"; side = '<span class="vy-tag">⏱ Temporário • você já ouviu</span>'; }
    else if (st === "ready") side = '<span class="vy-tag">⏱ Temporário • ouvir uma vez</span>';
    const btn = st === "sent" || st === "heard" ? '<span class="vy-play off" aria-hidden="true">🎙</span>'
      : '<button type="button" class="vy-play" data-vy-play="' + att.id + '" title="' + (st === "ready" ? "Ouvir (uma vez só — depois some)" : "Tocar") + '">▶</button>';
    return '<div class="' + cls + '" data-vy="' + att.id + '" data-state="' + st + '">' + btn +
      '<div class="vy-wave" data-vy-seek="' + att.id + '">' + bars + '</div><span class="vy-t">' + label + "</span>" +
      (st === "play" || st === "ready" ? '<button type="button" class="vy-rate' + (rate !== 1 ? " on" : "") + '" data-vy-rate="' + att.id + '" title="Velocidade (vale para todos os áudios)">' + rateText(rate) + "</button>" : "") + side + "</div>";
  }

  function paint(id) {
    const p = players.get(id);
    for (const el of document.querySelectorAll('.vy-msg[data-vy="' + id + '"]')) {
      const btn = el.querySelector(".vy-play"); if (btn && p) btn.textContent = p.audio && !p.audio.paused ? "❚❚" : "▶";
      const bars = el.querySelectorAll(".vy-wave i"), a = p && p.audio;
      const frac = a && a.duration && isFinite(a.duration) ? a.currentTime / a.duration : 0;
      bars.forEach((b, i) => b.classList.toggle("on", (i + 0.5) / bars.length <= frac));
      const t = el.querySelector(".vy-t");
      if (t && a) t.textContent = a.paused && !a.currentTime ? fmt(p.durMs || (isFinite(a.duration) ? a.duration * 1000 : 0)) : fmt(a.currentTime * 1000);
      const r = el.querySelector(".vy-rate"); if (r) r.textContent = rateText(rate);
    }
  }

  function stopOthers(id) { for (const [k, p] of players) if (k !== id && p.audio && !p.audio.paused) { p.audio.pause(); paint(k); } }

  async function toggle(att, ctx) {
    const id = att.id;
    let p = players.get(id);
    if (p && p.audio) { if (p.audio.paused) { stopOthers(id); p.audio.play().catch(() => {}); } else p.audio.pause(); paint(id); return; }
    if (p && p.loading) return;
    const st = stateOf(att, ctx);
    if (st === "sent" || st === "heard") return;
    p = { loading: true, once: !!att.once, durMs: att.durationMs || 0 }; players.set(id, p);
    for (const el of document.querySelectorAll('.vy-msg[data-vy="' + id + '"] .vy-play')) el.textContent = "…";
    let blob;
    try { blob = await ctx.fetch(att, !!att.once); }
    catch (e) {
      players.delete(id);
      if (ctx.toast) ctx.toast(e && e.message ? e.message : "Não foi possível tocar o áudio.");
      if (att.once && e && (e.status === 410 || e.status === 403)) { att.heardBy = (att.heardBy || []).concat([ctx.me]); if (ctx.changed) ctx.changed(att); }
      for (const el of document.querySelectorAll('.vy-msg[data-vy="' + id + '"] .vy-play')) el.textContent = "▶";
      return;
    }
    const url = URL.createObjectURL(blob), audio = new Audio(url);
    audio.playbackRate = rate; audio.defaultPlaybackRate = rate; try { audio.preservesPitch = true; } catch (e) {}   // v7.65
    p.loading = false; p.audio = audio; p.url = url;
    if (att.once) { att.heardBy = (att.heardBy || []).concat([ctx.me]); }   // o servidor já marcou como ouvido
    audio.ontimeupdate = () => paint(id);
    audio.onplay = audio.onpause = () => paint(id);
    audio.onended = () => {
      if (att.once) {   // temporário: terminou de ouvir — some de vez
        URL.revokeObjectURL(url); players.delete(id);
        if (ctx.changed) ctx.changed(att);
        return;
      }
      audio.currentTime = 0; paint(id);
    };
    stopOthers(id);
    try { await audio.play(); } catch (e) { if (ctx.toast) ctx.toast("O navegador não conseguiu tocar este áudio."); }
    paint(id);
  }

  /** Liga os botões dos áudios dentro de root. ctxOf(attId) → { att, me, mine, dm, fetch, toast, changed }. */
  function hydrate(root, ctxOf) {
    for (const el of root.querySelectorAll(".vy-msg:not([data-vy-on])")) {
      el.dataset.vyOn = "1";
      const id = +el.dataset.vy;
      el.addEventListener("click", ev => {
        const c = ctxOf(id); if (!c || !c.att) return;
        if (ev.target.closest("[data-vy-play]")) { ev.stopPropagation(); toggle(c.att, c); return; }
        const r = ev.target.closest("[data-vy-rate]");
        if (r) { ev.stopPropagation(); setRate(RATES[(RATES.indexOf(rate) + 1) % RATES.length]); return; }   // v7.65: muda já (antes só depois de começar a tocar) e vale para todos
        const w = ev.target.closest("[data-vy-seek]");
        if (w) { ev.stopPropagation(); const p = players.get(id); if (!p || !p.audio || !p.audio.duration || !isFinite(p.audio.duration)) return; const b = w.getBoundingClientRect(); p.audio.currentTime = Math.max(0, Math.min(1, (ev.clientX - b.left) / b.width)) * p.audio.duration; paint(id); }
      });
      if (players.has(id)) paint(id);
    }
  }

  /** Trocou de conversa: para o que está tocando (o temporário que estava no meio já foi gasto). */
  function stopAll() { for (const [k, p] of players) { if (p.audio) { p.audio.pause(); if (p.once) { URL.revokeObjectURL(p.url); players.delete(k); } } } }

  window.VyAudioMsg = { get rate() { return rate; }, setRate, supported, record, cancel, busy, html, hydrate, stopAll, encodeWave, decodeWave, fmt };
})();
