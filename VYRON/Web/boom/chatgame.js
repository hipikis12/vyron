/* VYRON Estúdio — base dos jogos do chat (Sumô de Slimes, Futebol 3D): configuração, som e ligação com o Estúdio.
 * O Estúdio abre a página num quadro escondido, dá o ritmo (tiktok-boot.js) e copia o desenho de #gameCanvas.
 * Ligação igual à do VYRON BOOM: window.BoomTikTok.event / setConfig / demo e window.BoomArenaGame.tiktok.status. */
(function () {
  'use strict';
  const KEY = 'vyron-boom-tiktok-cfg';
  let cfg = {};
  try { cfg = JSON.parse(localStorage.getItem(KEY) || '{}') || {}; } catch (_) { cfg = {}; }
  const q = new URLSearchParams(location.search);
  if (q.has('v')) cfg.vertical = q.get('v') !== '0';
  const G = { cfg, game: null, audioOut: null };

  /** Som: dentro do Estúdio vai para a mistura da live (o mesmo AudioContext); fora, para os alto-falantes. */
  G.audio = function () {
    if (G.audioOut) return G.audioOut;
    let b = null;
    try { b = window.parent !== window ? window.parent.__vyBoomAudio : null; } catch (_) { b = null; }
    if (b && b.ctx && b.input) G.audioOut = { ctx: b.ctx, out: b.input };
    else {
      try { const ctx = new (window.AudioContext || window.webkitAudioContext)(); G.audioOut = { ctx, out: ctx.destination }; }
      catch (_) { G.audioOut = null; }
    }
    return G.audioOut;
  };
  G.soundOn = () => cfg.sound !== false;
  G.musicOn = () => cfg.music === true;
  /** Toca um AudioBuffer (efeitos gerados na hora). */
  G.play = function (buf, vol) {
    if (!buf || !G.soundOn()) return;
    const a = G.audio(); if (!a) return;
    try {
      if (a.ctx.state === 'suspended') a.ctx.resume().catch(() => {});
      const s = a.ctx.createBufferSource(), g = a.ctx.createGain();
      s.buffer = buf; g.gain.value = Math.max(0, Math.min(2, vol == null ? 1 : vol));
      s.connect(g); g.connect(a.out); s.start();
      return s;
    } catch (_) { return null; }
  };
  /** Gera um som curto: fn(t, i, n) → amostra de -1 a 1. */
  G.synth = function (dur, fn, rate) {
    const a = G.audio(); if (!a) return null;
    rate = rate || 22050;
    const n = Math.max(1, Math.floor(rate * dur)), buf = a.ctx.createBuffer(1, n, rate), d = buf.getChannelData(0);
    for (let i = 0; i < n; i++) d[i] = Math.max(-1, Math.min(1, fn(i / rate, i, n)));
    return buf;
  };
  /** Laço: dt em segundos (o Estúdio dá o ritmo; sozinho no navegador, requestAnimationFrame). */
  G.run = function (game) {
    G.game = game;
    let last = performance.now();
    function frame() {
      const now = performance.now(), dt = Math.min(0.1, Math.max(0, (now - last) / 1000)); last = now;
      try { game.frame(dt); } catch (e) { console.error(e); }
      requestAnimationFrame(frame);
    }
    requestAnimationFrame(frame);
  };
  G.fold = s => String(s || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
  G.cleanName = (n, max) => {
    const s = String(n || '').replace(/[\u0000-\u001f\u007f‪-‮⁦-⁩]/g, '').replace(/\s+/g, ' ').trim();
    if (!s) return null;
    return s.length <= (max || 24) ? s : s.slice(0, (max || 24) - 1) + '.';
  };
  window.BoomTikTok = Object.freeze({
    config: () => cfg,
    setConfig(o) {
      const before = cfg; cfg = Object.assign({}, cfg, o || {}); G.cfg = cfg;
      try { localStorage.setItem(KEY, JSON.stringify(cfg)); } catch (_) {}
      try { G.game && G.game.onConfig && G.game.onConfig(cfg, before); } catch (e) { console.error(e); }
      return { cfg, needsNewRound: false };
    },
    event(ev) { try { return !!(G.game && G.game.event && G.game.event(ev || {})); } catch (e) { console.error(e); return false; } },
    demo(n) { return G.game && G.game.demo ? G.game.demo(n) : 0; },
    resetSeason() { if (G.game && G.game.resetSeason) G.game.resetSeason(); },
    statusText() { return G.game && G.game.statusText ? G.game.statusText() : ''; },
    state() { return G.game && G.game.state ? G.game.state() : {}; }
  });
  window.BoomArenaGame = { stream: null, tiktok: {
    status() { return G.game && G.game.status ? G.game.status() : { phase: 'playing', characters: [] }; },
    nextRound() { if (G.game && G.game.nextRound) G.game.nextRound(); }
  } };
  window.VyGame = G;
})();
