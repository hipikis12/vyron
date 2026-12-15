// VYRON web v7.43 — 🕹️ Jogos: catálogo e o jogo aberto no meio do app (web, Android e a janela do app do Windows).
// O jogo roda no endereço DELE (outra VPS), numa janela isolada (iframe com sandbox): não lê a página do VYRON, não vê a
// sessão nem o e-mail. Conversa com o VYRON só por mensagens (SDK vyron-games.js), conferindo a origem dos dois lados:
//   jogo → VYRON: ready | participants | confirmSpend {request} | allowance | balance | close
//   VYRON → jogo: init {ticket, user, instance, room, ...} | ticket (renovado a cada 4 min) | participants | balance | spendResult
// Pérolas: o jogo cobra/dá pelo servidor dele (com a chave do jogo). Até o limite diário que a pessoa autorizou, desconta
// sozinho; acima, o servidor devolve um código e o jogo pede aqui a confirmação — mostrada pelo VYRON, fora do jogo.
"use strict";
(function () {
  const { Api, esc } = window.Vy;
  const G = { host: null, frame: null, game: null, origin: "", ticketTimer: 0, partTimer: 0, balTimer: 0, channelId: null, onMsg: null, busy: false };

  const fmt = n => (+n || 0).toLocaleString("pt-BR");
  function toast(t, ok) { if (window.VyApp && window.VyApp.toast) window.VyApp.toast(t, ok); }

  // ── janela do VYRON por cima do jogo (o jogo não alcança: é a página do VYRON) ──
  function dialog(html, buttons) {
    return new Promise(res => {
      const back = document.createElement("div"); back.className = "gm-modal-back";
      back.innerHTML = '<div class="gm-modal" role="dialog" aria-modal="true">' + html + '<div class="gm-modal-foot"></div></div>';
      const close = v => { back.remove(); res(v); };
      for (const b of buttons) {
        const el = document.createElement("button"); el.className = "btn " + (b.cls || ""); el.textContent = b.text;
        el.onclick = () => close(typeof b.value === "function" ? b.value(back) : b.value);
        back.querySelector(".gm-modal-foot").appendChild(el);
      }
      back.addEventListener("mousedown", e => { if (e.target === back) close(null); });
      (G.host || document.body).appendChild(back);
      const f = back.querySelector("button.primary"); if (f) setTimeout(() => f.focus(), 30);
    });
  }

  /** "Quanto este jogo pode gastar por dia sem perguntar?" */
  async function askAllowance(g, current) {
    const sug = [0, 50, 100, g.defaultAllowance || 200, 500, 1000].filter((v, i, a) => a.indexOf(v) === i).sort((a, b) => a - b);
    const cur = current == null ? (g.defaultAllowance || 200) : current;
    const html = '<h3>🔱 Pérolas em ' + esc(g.name) + "</h3><p>Este jogo usa pérolas. Até quanto ele pode gastar <b>por dia</b> sem perguntar? Acima disso o VYRON pergunta antes.</p>" +
      '<div class="gm-allow">' + sug.map(v => '<label><input type="radio" name="al" value="' + v + '"' + (v === cur ? " checked" : "") + "> " + (v === 0 ? "Sempre perguntar" : fmt(v) + " pérolas/dia") + "</label>").join("") +
      '<label><input type="radio" name="al" value="x"' + (sug.includes(cur) ? "" : " checked") + '> Outro: <input class="input gm-al-x" type="number" min="0" max="100000" value="' + (sug.includes(cur) ? "" : cur) + '"></label></div>' +
      '<p class="muted small">Dá para mudar quando quiser em ⚙ no topo do jogo. Cada cobrança aparece no extrato de pérolas (🔱).</p>';
    const v = await dialog(html, [{ text: "Cancelar", cls: "link", value: null }, { text: "Salvar", cls: "primary", value: b => {
      const sel = b.querySelector('input[name="al"]:checked'); if (!sel) return null;
      return sel.value === "x" ? Math.max(0, Math.min(100000, Math.floor(+b.querySelector(".gm-al-x").value || 0))) : +sel.value;
    } }]);
    if (v == null) return current;
    try { await Api.put("/api/games/" + encodeURIComponent(g.slug) + "/allowance", { perDay: v }); toast("Limite salvo: " + (v ? fmt(v) + " pérolas por dia sem perguntar." : "o VYRON sempre pergunta."), true); return v; }
    catch (e) { toast(e.message); return current; }
  }

  // ── catálogo ──
  async function catalog(el, opts) {
    unmount();
    G.host = el;
    el.innerHTML = '<div class="gm-cat"><div class="gm-head"><h2>🕹️ Jogos</h2><span class="gm-bal" id="gmBal"></span></div><div class="gm-grid" id="gmGrid"><div class="muted">Carregando…</div></div></div>';
    let d;
    try { d = await Api.get("/api/games"); } catch (e) { el.querySelector("#gmGrid").innerHTML = '<div class="muted">' + esc(e.message) + "</div>"; return; }
    if (G.host !== el) return;
    el.querySelector("#gmBal").textContent = "🔱 " + fmt(d.balance) + " pérolas";
    const room = opts && opts.channelId;
    if (!d.games.length) { el.querySelector("#gmGrid").innerHTML = '<div class="gm-empty">Nenhum jogo ainda. Volte em breve!</div>'; return; }
    el.querySelector("#gmGrid").innerHTML = d.games.map(g =>
      '<div class="gm-card"><div class="gm-ic">' + (g.iconUrl ? '<img src="' + esc(g.iconUrl) + '" alt="" referrerpolicy="no-referrer">' : "🎮") + '</div><div class="gm-info"><b>' + esc(g.name) + "</b><p>" + esc(g.description || "") + "</p>" +
      '<div class="gm-tags">' + (g.canRoom ? "<span>👥 joga com a sala</span>" : "") + (g.canSpend ? "<span>🔱 usa pérolas</span>" : "") + (g.canEarn ? "<span>🎁 dá pérolas</span>" : "") + "</div></div>" +
      '<div class="gm-acts"><button class="btn primary" data-play="' + esc(g.slug) + '">Jogar</button>' + (room && g.canRoom ? '<button class="btn" data-room="' + esc(g.slug) + '">Jogar com a sala</button>' : "") +
      (g.canSpend ? '<button class="btn link" data-allow="' + esc(g.slug) + '">⚙ Limite: ' + (g.allowance == null ? "não definido" : g.allowance ? fmt(g.allowance) + "/dia" : "sempre perguntar") + "</button>" : "") + "</div></div>").join("");
    el.querySelectorAll("[data-play]").forEach(b => b.onclick = () => (opts && opts.onOpen ? opts.onOpen(b.dataset.play, null) : open(el, b.dataset.play, null, opts)));
    el.querySelectorAll("[data-room]").forEach(b => b.onclick = () => (opts && opts.onOpen ? opts.onOpen(b.dataset.room, room) : open(el, b.dataset.room, room, opts)));
    el.querySelectorAll("[data-allow]").forEach(b => b.onclick = async () => { const g = d.games.find(x => x.slug === b.dataset.allow); await askAllowance(g, g.allowance); catalog(el, opts); });
  }

  // ── jogo aberto ──
  async function open(el, slug, channelId, opts) {
    unmount();
    G.host = el; G.channelId = channelId || null;
    el.innerHTML = '<div class="gm-play"><div class="gm-bar"><button class="btn link" id="gmBack">‹ Jogos</button><span class="gm-title" id="gmTitle">Abrindo…</span><span class="gm-room" id="gmRoom"></span>' +
      '<span class="gm-sp"></span><span class="gm-bal" id="gmBal"></span><button class="btn link" id="gmAllow" title="Quanto o jogo pode gastar por dia sem perguntar" hidden>⚙</button>' +
      '<button class="btn link" id="gmFull" title="Tela cheia">⛶</button><button class="btn link" id="gmClose" title="Sair do jogo">✕</button></div><div class="gm-stage" id="gmStage"><div class="gm-load">Abrindo o jogo…</div></div></div>';
    const back = () => (opts && opts.onBack ? opts.onBack() : catalog(el, opts));
    el.querySelector("#gmBack").onclick = back;
    el.querySelector("#gmClose").onclick = back;
    el.querySelector("#gmFull").onclick = () => { const s = el.querySelector("#gmStage"); if (document.fullscreenElement) document.exitFullscreen(); else if (s.requestFullscreen) s.requestFullscreen().catch(() => {}); };
    let t;
    try { t = await Api.post("/api/games/" + encodeURIComponent(slug) + "/ticket", { channelId: G.channelId }); }
    catch (e) { el.querySelector("#gmStage").innerHTML = '<div class="gm-load">' + esc(e.message) + "</div>"; return; }
    if (G.host !== el) return;
    G.game = Object.assign({ slug }, t); G.origin = t.origin;
    el.querySelector("#gmTitle").textContent = t.game;
    if (t.room) el.querySelector("#gmRoom").textContent = "👥 com a sala";
    setBalance(t.balance);
    if (t.canSpend) {
      const a = el.querySelector("#gmAllow"); a.hidden = false;
      a.onclick = async () => { G.game.allowance = await askAllowance({ slug, name: t.game, defaultAllowance: t.defaultAllowance }, G.game.allowance); post({ type: "allowance", allowance: G.game.allowance }); };
      if (t.allowance == null) G.game.allowance = await askAllowance({ slug, name: t.game, defaultAllowance: t.defaultAllowance }, null);
      if (G.host !== el) return;
    }
    const f = document.createElement("iframe");
    f.className = "gm-frame";
    f.setAttribute("sandbox", "allow-scripts allow-same-origin allow-forms allow-pointer-lock");   // sem pop-up, sem mudar a página do VYRON
    f.setAttribute("allow", "fullscreen; autoplay; gamepad");
    f.setAttribute("referrerpolicy", "no-referrer");
    f.setAttribute("title", t.game);
    f.src = t.url;
    const stage = el.querySelector("#gmStage"); stage.innerHTML = ""; stage.appendChild(f);
    G.frame = f;
    G.onMsg = e => onMessage(e);
    window.addEventListener("message", G.onMsg);
    G.ticketTimer = setInterval(renewTicket, 240000);   // o passe vale 5 min
    G.balTimer = setInterval(refreshBalance, 30000);
    if (G.channelId) G.partTimer = setInterval(sendParticipants, 4000);
  }

  function post(msg) {
    if (!G.frame || !G.frame.contentWindow || !G.origin) return;
    try { G.frame.contentWindow.postMessage(Object.assign({ vyron: 1 }, msg), G.origin); } catch (e) {}
  }
  function setBalance(b) { if (b == null || !G.host) return; G.balance = b; const el = G.host.querySelector("#gmBal"); if (el) el.textContent = "🔱 " + fmt(b); }
  async function refreshBalance() {
    try { const d = await Api.get("/api/games"); setBalance(d.balance); post({ type: "balance", balance: d.balance }); } catch (e) {}
  }
  async function renewTicket() {
    if (!G.game) return;
    try { const t = await Api.post("/api/games/" + encodeURIComponent(G.game.slug) + "/ticket", { channelId: G.channelId }); post({ type: "ticket", ticket: t.ticket }); } catch (e) {}
  }
  let lastParts = "";
  async function sendParticipants(force) {
    if (!G.game || !G.channelId) return;
    try {
      const list = await Api.get("/api/games/" + encodeURIComponent(G.game.slug) + "/participants?channelId=" + G.channelId);
      const k = JSON.stringify(list);
      if (force || k !== lastParts) { lastParts = k; post({ type: "participants", list }); }
    } catch (e) { if (e.status === 403) { clearInterval(G.partTimer); post({ type: "participants", list: [], left: true }); } }
  }

  async function onMessage(e) {
    if (!G.frame || e.source !== G.frame.contentWindow || e.origin !== G.origin) return;   // só o jogo aberto, do endereço dele
    const m = e.data; if (!m || m.vyron !== 1 || typeof m.type !== "string") return;
    const reply = (ok, data) => { if (m.id != null) post({ re: m.id, ok, data }); };
    switch (m.type) {
      case "ready": {
        const t = G.game;
        // nome e foto também vão no passe assinado (é nele que o servidor do jogo deve confiar)
        post({ type: "init", ticket: t.ticket, me: { pid: t.pid, name: t.player, avatarUrl: t.avatarUrl }, instance: t.instance, room: t.room,
          balance: G.balance, allowance: t.allowance, canSpend: t.canSpend, canEarn: t.canEarn });
        reply(true, { pid: t.pid });
        if (G.channelId) sendParticipants(true);
        break;
      }
      case "participants": if (G.channelId) { await sendParticipants(true); reply(true); } else reply(true, []); break;
      case "balance": await refreshBalance(); reply(true, { balance: G.balance }); break;
      case "allowance": {
        G.game.allowance = await askAllowance({ slug: G.game.slug, name: G.game.game, defaultAllowance: G.game.defaultAllowance }, G.game.allowance);
        post({ type: "allowance", allowance: G.game.allowance }); reply(true, { allowance: G.game.allowance });
        break;
      }
      case "confirmSpend": {
        const code = String(m.request || "");
        if (!/^r[0-9a-f]{24}$/.test(code)) { reply(false, "código inválido"); break; }
        if (G.busy) { reply(false, "já existe uma confirmação aberta"); break; }
        G.busy = true;
        try {
          const q = await Api.get("/api/games/requests/" + code);
          if (q.status !== "pending") { reply(true, { status: q.status }); post({ type: "spendResult", request: code, status: q.status }); break; }
          const ok = await dialog('<h3>🔱 Usar pérolas?</h3><p><b>' + esc(q.game) + "</b> quer usar <b>" + fmt(q.amount) + " pérolas</b>" + (q.reason ? ": " + esc(q.reason) : "") + ".</p>" +
            '<p class="muted small">Seu saldo: ' + fmt(q.balance) + " pérolas. Acima do limite diário que você autorizou, o VYRON sempre pergunta.</p>",
            [{ text: "Agora não", cls: "link", value: false }, { text: "Usar " + fmt(q.amount) + " pérolas", cls: "primary", value: true }]);
          const r = await Api.post("/api/games/requests/" + code + "/" + (ok ? "approve" : "decline"), {});
          if (r.balance != null) setBalance(r.balance);
          if (r.status === "failed" && r.error) toast(r.error);
          post({ type: "spendResult", request: code, status: r.status, balance: G.balance });
          reply(true, { status: r.status });
        } catch (err) { reply(false, err.message); }
        finally { G.busy = false; }
        break;
      }
      case "fullscreen": { const s = G.host && G.host.querySelector("#gmStage"); if (s && s.requestFullscreen && !document.fullscreenElement) s.requestFullscreen().catch(() => {}); reply(true); break; }
      case "close": { const b = G.host && G.host.querySelector("#gmBack"); if (b) b.click(); break; }
      default: reply(false, "pedido desconhecido");
    }
  }

  /** fecha o jogo de verdade (a memória do jogo volta para o PC) */
  function unmount() {
    clearInterval(G.ticketTimer); clearInterval(G.partTimer); clearInterval(G.balTimer);
    if (G.onMsg) window.removeEventListener("message", G.onMsg);
    if (G.frame) { try { G.frame.src = "about:blank"; } catch (e) {} G.frame.remove(); }
    if (document.fullscreenElement) { try { document.exitFullscreen(); } catch (e) {} }
    Object.assign(G, { frame: null, game: null, origin: "", onMsg: null, channelId: null, host: null, busy: false });
    lastParts = "";
  }

  /** Pérolas mudaram (tempo real): atualiza o saldo no topo e avisa o jogo. */
  function pearlsChanged(b) { if (G.frame) { setBalance(b); post({ type: "balance", balance: b }); } }

  window.VyGames = { catalog, open, unmount, pearlsChanged, get active() { return !!G.frame; } };
})();
