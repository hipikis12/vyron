// VYRON web (v6.22) — sons escolhidos no painel (/admin › Sons): chamada recebida, chamando, você entrou/saiu da sala,
// alguém entrou/saiu da sua sala, notificação, mensagem direta e aviso de sala de voz. Um interruptor em
// Configurações › Notificações desliga todos (menos o toque de chamada).
"use strict";
(function () {
  const S = { slots: {}, version: 0, audios: new Map(), last: new Map() };
  let on = true;
  try { on = localStorage.getItem("vyron.sounds") !== "0"; } catch (e) {}

  async function refresh(v) {
    if (v && v === S.version) return;
    try {
      const r = await fetch("/api/sounds", { cache: "no-store" });
      if (!r.ok) return;
      const d = await r.json();
      for (const a of S.audios.values()) { try { a.pause(); } catch (e) {} }
      S.slots = d.slots || {}; S.version = d.version || 0; S.audios.clear();
    } catch (e) {}
  }
  function audioOf(slot) {
    const s = S.slots[slot]; if (!s || !s.url) return null;
    let a = S.audios.get(slot);
    if (!a) { a = new Audio(s.url); a.preload = "auto"; S.audios.set(slot, a); }
    return a;
  }
  /** opts.loop = repete até stop(); opts.force = toca mesmo com os sons desligados (toque de chamada). */
  function play(slot, opts) {
    opts = opts || {};
    if (!on && !opts.force) return;
    const now = Date.now();
    if (!opts.loop && now - (S.last.get(slot) || 0) < 500) return;   // várias de uma vez: um som só
    S.last.set(slot, now);
    const a = audioOf(slot); if (!a) return;
    try { a.loop = !!opts.loop; a.currentTime = 0; const p = a.play(); if (p && p.catch) p.catch(() => {}); } catch (e) {}
  }
  function stop(slot) { const a = S.audios.get(slot); if (!a) return; try { a.pause(); a.currentTime = 0; a.loop = false; } catch (e) {} }

  window.VySound = { refresh, play, stop,
    get enabled() { return on; },
    set enabled(v) { on = !!v; try { localStorage.setItem("vyron.sounds", on ? "1" : "0"); } catch (e) {} } };
  refresh();
})();
