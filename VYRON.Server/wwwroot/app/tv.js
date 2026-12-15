// v6.23/v6.24 — Canal de TV na web. O tocador completo (lista IPTV da própria pessoa, com endereço, porta, usuário e senha) fica no
// app para Windows: o navegador não toca a maioria das listas (http sem cadeado, sem permissão de acesso, áudio AC3).
// Aqui: a faixa explicando, a configuração dos admins (listas públicas e "esconder +18") e, quando o navegador toca HLS
// sozinho (iPhone/iPad, Safari, Android), as listas PÚBLICAS do canal (https, sem login).
(function () {
  "use strict";
  const { Api, esc } = window.Vy;
  const A = () => window.VyApp;
  const $ = (s, r) => (r || document).querySelector(s);
  const ADULT = /(\badult|\badulto|\bxxx|\+\s?18\b|\b18\s?\+|\bporn|\berotic|\ber[oó]tic|\bhentai|\bsexy?\b|\bplayboy|\bbrazzers|\bhustler|\bpenthouse|\bprivate\s?tv)/i;

  let cfgCache = new Map();   // channelId → config

  function hlsNative() {
    try { const v = document.createElement("video"); return !!(v.canPlayType("application/vnd.apple.mpegurl") || v.canPlayType("application/x-mpegURL")); } catch (e) { return false; }
  }

  async function config(sid, cid, fresh) {
    if (!fresh && cfgCache.has(cid)) return cfgCache.get(cid);
    const c = await Api.get("/api/servers/" + sid + "/channels/" + cid + "/tv");
    cfgCache.set(cid, c);
    return c;
  }

  /**
   * v6.24: a TV fica na área central do canal (no lugar das mensagens); o botão 💬/📺 no cabeçalho alterna com o chat.
   * Clicar num canal abre o vídeo em tela cheia.
   */
  async function mount(ch) {
    const S = A().S, sid = S.serverId;
    const chat = $(".chat"); if (!chat) return;
    let el = $("#tvView");
    if (!el) { el = document.createElement("div"); el.id = "tvView"; el.className = "tv-view"; chat.insertBefore(el, chat.firstChild); }
    chat.classList.add("tv-on");
    const head = $(".main-head");
    if (head && !$("[data-tvtoggle]", head)) {
      const b = document.createElement("button"); b.className = "icon-btn"; b.dataset.tvtoggle = "1";
      const pins = $('[data-act="pins"]', head); head.insertBefore(b, pins || null);
      b.onclick = () => { chat.classList.toggle("tv-on"); syncToggle(b, chat); if (!chat.classList.contains("tv-on")) { const m = $("#msgs"); if (m) m.scrollTop = m.scrollHeight; } };
      syncToggle(b, chat);
    }
    el.dataset.cid = ch.id;
    el.innerHTML = '<div class="tv-top"><div class="tv-txt"><b>📺 ' + esc(ch.name) + '</b><span class="muted small">Carregando…</span></div></div>';
    let cfg;
    try { cfg = await config(sid, ch.id, true); } catch (e) { cfg = { hideAdult: true, lists: [], canManage: false }; }
    if (A().S.channelId !== ch.id || !document.body.contains(el)) return;
    render(el, ch, cfg);
  }

  function syncToggle(b, chat) {
    const on = chat.classList.contains("tv-on");
    b.textContent = on ? "💬" : "📺"; b.title = on ? "Ver o chat do canal" : "Ver a TV";
  }

  function render(el, ch, cfg) {
    if (cfg.canUse === false) {   // v6.25: sem a permissão "Usar a TV"
      el.innerHTML = '<div class="tv-top"><div class="tv-txt"><b>📺 ' + esc(ch.name) + '</b><span class="muted small">Sem permissão para usar a TV neste servidor.</span></div><div class="tv-acts">' +
        (cfg.canManage ? '<button class="btn sm" data-tv="cfg" title="Listas abertas e categorias +18">⚙ Configurar</button>' : "") + "</div></div>" +
        '<div class="tv-grid"><div class="tv-empty"><div class="big">🔒</div><p>Para escolher canais, filmes e séries e transmitir na sala, você precisa de um cargo com a permissão <b>Usar a TV</b>. Peça a um admin do servidor.</p><p class="muted small">Quando alguém transmitir na sala de voz, você assiste por lá.</p></div></div>';
      const c0 = $('[data-tv="cfg"]', el); if (c0) c0.onclick = () => configure(ch, cfg);
      return;
    }
    const lists = cfg.lists || [];
    const canWeb = lists.length > 0 && hlsNative();
    el.innerHTML = '<div class="tv-top">' +
      '<div class="tv-txt"><b>📺 ' + esc(ch.name) + '</b><span class="muted small">A sua lista IPTV (com usuário e senha) toca no <b>app para Windows</b>, com capas, filmes e séries.' +
      (lists.length ? (canWeb ? " Aqui: as listas abertas do canal." : " As listas abertas do canal também tocam no app" + (hlsNative() ? "." : " (este navegador não toca TV ao vivo sozinho).")) : "") + "</span></div>" +
      '<div class="tv-acts">' +
      (canWeb && lists.length > 1 ? '<select class="input" id="tvSrc">' + lists.map((l, i) => '<option value="' + i + '">' + esc(l.name) + "</option>").join("") + "</select>" : "") +
      (canWeb ? '<input class="input" id="tvQ" placeholder="Procurar" maxlength="80">' : "") +
      '<a class="btn sm" href="/baixar/" target="_blank" rel="noopener">Baixar o app</a>' +
      (cfg.canManage ? '<button class="btn sm" data-tv="cfg" title="Listas abertas e categorias +18">⚙ Configurar</button>' : "") +
      '</div></div><div class="tv-grid" id="tvGrid">' + (canWeb ? '<p class="muted small">Carregando…</p>' : '<div class="tv-empty"><div class="big">📺</div><p>Abra este canal no <b>app do VYRON para Windows</b> para assistir com a sua lista.</p><a class="btn primary" href="/baixar/" target="_blank" rel="noopener">Baixar o app</a></div>') + "</div>";
    const c = $('[data-tv="cfg"]', el); if (c) c.onclick = () => configure(ch, cfg);
    if (!canWeb) return;
    const grid = $("#tvGrid", el), q = $("#tvQ", el), sel = $("#tvSrc", el);
    let all = [];
    const draw = () => {
      const t = (q.value || "").trim().toLowerCase();
      const f = all.filter(x => !t || x.name.toLowerCase().includes(t)).slice(0, 800);
      grid.innerHTML = f.length ? f.map(x => '<button class="tv-card" data-i="' + all.indexOf(x) + '" title="' + esc(x.name) + '"><span class="tv-logo">' +
          (x.logo && /^https:/i.test(x.logo) ? '<img loading="lazy" referrerpolicy="no-referrer" alt="" src="' + esc(x.logo) + '" onerror="this.remove()">' : "") + "<i>" + esc((x.name || "?").slice(0, 1).toUpperCase()) + '</i></span><span class="tv-name">' + esc(x.name) + '</span><small class="muted">' + esc(x.group) + "</small></button>").join("")
        : '<p class="muted small">' + (all.length ? "Nada encontrado." : "Esta lista não tem canais que o navegador consiga tocar.") + "</p>";
    };
    const load = async () => {
      const l = lists[sel ? +sel.value : 0]; if (!l) return;
      grid.innerHTML = '<p class="muted small">Carregando…</p>'; all = [];
      try {
        const r = await fetch(l.url, { credentials: "omit", referrerPolicy: "no-referrer" });
        if (!r.ok) throw new Error("A lista respondeu " + r.status + ".");
        const text = await r.text();
        all = parseM3u(text.length > 32 * 1024 * 1024 ? text.slice(0, 32 * 1024 * 1024) : text, cfg.hideAdult !== false);
        draw();
      } catch (e) {
        grid.innerHTML = '<p class="muted small">Esta lista não deixa o navegador abrir. No app para Windows ela funciona.</p>';
      }
    };
    if (sel) sel.onchange = load;
    q.oninput = draw;
    grid.onclick = e => { const b = e.target.closest(".tv-card"); if (!b) return; const x = all[+b.dataset.i]; if (x) play(x, all); };
    load();
  }

  // iPhone: o Safari não deixa uma página inteira ir para tela cheia — só o vídeo, pelo player do próprio iPhone.
  // Sem "playsinline", o iPhone já abre o vídeo em tela cheia quando ele começa a tocar (precisa ser no toque).
  const iPhone = /iPhone|iPod/.test(navigator.userAgent) || (/Macintosh/.test(navigator.userAgent) && navigator.maxTouchPoints > 1 && !document.documentElement.requestFullscreen);
  const pageFullscreen = () => !iPhone && !!(document.documentElement.requestFullscreen || document.documentElement.webkitRequestFullscreen);

  /** Abre o canal em tela cheia (no iPhone, o player do próprio aparelho). */
  function play(x, all) {
    let ov = $("#tvFull");
    if (!ov) {
      ov = document.createElement("div"); ov.id = "tvFull"; ov.className = "tv-full";
      ov.innerHTML = '<video autoplay controls' + (pageFullscreen() ? " playsinline" : "") + ' x-webkit-airplay="allow"></video><div class="tv-full-bar"><b></b><span class="sp"></span><button class="icon-btn" data-prev title="Canal anterior">⏮</button><button class="icon-btn" data-next title="Próximo canal">⏭</button>' +
        (!pageFullscreen() ? '<button class="icon-btn" data-fs title="Tela cheia">⛶</button>' : "") + '<button class="icon-btn" data-x title="Fechar">✕</button></div>';
      document.body.appendChild(ov);
      const v = $("video", ov);
      const fsEl = () => document.fullscreenElement || document.webkitFullscreenElement;
      const close = () => { try { v.pause(); v.removeAttribute("src"); v.load(); } catch (e) {} ov.remove(); document.removeEventListener("fullscreenchange", onFs); document.removeEventListener("webkitfullscreenchange", onFs); document.removeEventListener("keydown", onKey); try { screen.orientation && screen.orientation.unlock && screen.orientation.unlock(); } catch (e) {} };
      const onFs = () => { if (!fsEl() && document.body.contains(ov)) close(); };
      const onKey = e => { if (e.key === "Escape" && !fsEl()) close(); };
      document.addEventListener("fullscreenchange", onFs);
      document.addEventListener("webkitfullscreenchange", onFs);
      document.addEventListener("keydown", onKey);
      $("[data-x]", ov).onclick = () => { if (fsEl()) (document.exitFullscreen || document.webkitExitFullscreen).call(document); close(); };
      const fs = $("[data-fs]", ov); if (fs) fs.onclick = () => nativeFull(v);
      v.onerror = () => { const b = $(".tv-full-bar b", ov); if (b && v.getAttribute("src")) b.textContent = (ov.dataset.name || "") + " — não deu para tocar aqui. Tente outro canal, ou use o app para Windows."; };
    }
    const v = $("video", ov);
    const zap = d => { const i = all.indexOf(ov._cur); const n = all[i + d]; if (n) play(n, all); };
    $("[data-prev]", ov).onclick = () => zap(-1);
    $("[data-next]", ov).onclick = () => zap(1);
    ov._cur = x; ov.dataset.name = x.name;
    $(".tv-full-bar b", ov).textContent = x.name;
    v.src = x.url;
    const p = v.play(); if (p && p.catch) p.catch(() => {});   // no toque: no iPhone já abre em tela cheia
    if (pageFullscreen()) {
      if (!fsEl2()) {
        const req = ov.requestFullscreen || ov.webkitRequestFullscreen;
        try { const r = req.call(ov); if (r && r.then) r.then(lockLandscape, () => {}); else lockLandscape(); } catch (e) {}
      }
    } else nativeFull(v);
  }
  const fsEl2 = () => document.fullscreenElement || document.webkitFullscreenElement;
  function lockLandscape() { try { if (screen.orientation && screen.orientation.lock && matchMedia("(pointer:coarse)").matches) screen.orientation.lock("landscape").catch(() => {}); } catch (e) {} }
  function nativeFull(v) {
    const go = () => { try { if (v.webkitEnterFullscreen) v.webkitEnterFullscreen(); else if (v.requestFullscreen) v.requestFullscreen().catch(() => {}); } catch (e) {} };
    if (v.readyState >= 1) go(); else v.addEventListener("loadedmetadata", go, { once: true });
  }

  /** Um admin mudou a configuração: atualiza a TV se o canal está aberto. */
  function changed(cid) {
    cfgCache.delete(cid);
    const S = A().S, ch = S.channels.find(x => x.id === cid);
    if (ch && S.channelId === cid && $("#tvView")) mount(ch);
  }

  // ── configuração (quem pode gerenciar canais) ──────────────
  function configure(ch, cfg) {
    const lines = (cfg.lists || []).map(l => l.name + " | " + l.url).join("\n");
    A().modal("Configurar canal de TV",
      '<label class="choice"><input type="checkbox" id="tvAdult"' + (cfg.hideAdult ? " checked" : "") + '> <span><b>Esconder categorias +18</b><small>Ninguém vê categorias adultas neste canal, mesmo que a lista da pessoa tenha.</small></span></label>' +
      '<div class="field" style="margin-top:14px"><label>Listas públicas para todos — uma por linha: Nome | endereço</label><textarea class="input" id="tvLists" rows="6" placeholder="Canais abertos | https://exemplo.com/lista.m3u">' + esc(lines) + "</textarea></div>" +
      '<p class="muted small">Só listas abertas, em https (ex.: canais que transmitem de graça pela internet). Assinatura é pessoal: cada um coloca a sua no app, e o VYRON recusa listas com usuário e senha.</p><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async back => {
        const lists = [];
        for (const raw of $("#tvLists", back).value.split("\n")) {
          const line = raw.trim(); if (!line) continue;
          const bar = line.indexOf("|");
          let name, url;
          if (bar >= 0) { name = line.slice(0, bar).trim(); url = line.slice(bar + 1).trim(); }
          else { url = line; try { name = new URL(line).host; } catch (e) { name = "Lista"; } }
          lists.push({ name: name || "Lista", url });
        }
        const r = await Api.put("/api/servers/" + A().S.serverId + "/channels/" + ch.id + "/tv", { hideAdult: $("#tvAdult", back).checked, lists });
        cfgCache.set(ch.id, r);
        mount(ch);
      } }], { wide: true });
  }

  // ── assistir as listas abertas (navegador com HLS) ─────────
  function parseM3u(text, hideAdult) {
    const out = [];
    let name = null, group = "", logo = "";
    for (const raw of text.split("\n")) {
      const line = raw.trim(); if (!line) continue;
      if (/^#EXTINF/i.test(line)) {
        const g = /group-title="([^"]*)"/i.exec(line); group = g ? g[1].trim() : "";
        const lg = /tvg-logo="([^"]*)"/i.exec(line); logo = lg ? lg[1].trim() : "";
        const stripped = line.replace(/[A-Za-z0-9_-]+="[^"]*"/g, "");
        const i = stripped.indexOf(","); name = i >= 0 ? stripped.slice(i + 1).trim() : "";
        continue;
      }
      if (line[0] === "#" || name === null) continue;
      let u; try { u = new URL(line); } catch (e) { name = null; continue; }
      const n = name || "Canal"; name = null;
      if (u.protocol !== "https:") continue;                       // página https só toca https
      if (hideAdult && (ADULT.test(group) || ADULT.test(n))) continue;
      out.push({ name: n, group: group || "Sem categoria", url: u.href, logo });
      if (out.length > 20000) break;
    }
    return out;
  }

  async function openConfig(ch) {
    try { configure(ch, await config(A().S.serverId, ch.id, true)); } catch (e) { A().toast(e.message); }
  }

  window.VyTv = { mount, changed, configure, openConfig, parseM3u };
})();
