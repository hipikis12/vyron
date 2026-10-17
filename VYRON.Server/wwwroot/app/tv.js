// v6.23 — Canal de TV na web. O tocador completo (lista IPTV da própria pessoa, com endereço, porta, usuário e senha) fica no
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

  /** Coloca a faixa da TV em cima das mensagens do canal. */
  async function mount(ch) {
    const S = A().S, sid = S.serverId;
    const chat = $(".chat"); if (!chat) return;
    let el = $("#tvBanner");
    if (!el) { el = document.createElement("div"); el.id = "tvBanner"; el.className = "tv-banner"; chat.insertBefore(el, chat.firstChild); }
    el.dataset.cid = ch.id;
    el.innerHTML = '<div class="tv-ico">📺</div><div class="tv-txt"><b>Canal de TV</b><span>Carregando…</span></div>';
    let cfg;
    try { cfg = await config(sid, ch.id, true); } catch (e) { cfg = { hideAdult: true, lists: [], canManage: false }; }
    if (A().S.channelId !== ch.id || !document.body.contains(el)) return;
    const lists = cfg.lists || [];
    const canWeb = lists.length > 0 && hlsNative();
    el.innerHTML = '<div class="tv-ico">📺</div><div class="tv-txt"><b>Canal de TV</b><span>' +
      'O tocador fica no <b>app para Windows</b>: lá cada pessoa coloca a própria lista IPTV (endereço, porta, usuário e senha), que fica só no computador dela.' +
      (lists.length ? " " + (canWeb ? "Aqui dá para assistir as listas abertas do canal." : "As listas abertas do canal também tocam no app" + (hlsNative() ? "." : " (este navegador não toca TV ao vivo sozinho).")) : "") +
      '</span></div><div class="tv-acts">' +
      (canWeb ? '<button class="btn primary sm" data-tv="watch">▶ Assistir aqui</button>' : "") +
      '<a class="btn sm" href="/baixar/" target="_blank" rel="noopener">Baixar o app</a>' +
      (cfg.canManage ? '<button class="btn sm" data-tv="cfg" title="Listas abertas e categorias +18">⚙ Configurar</button>' : "") +
      "</div>";
    const w = $('[data-tv="watch"]', el); if (w) w.onclick = () => watch(ch, cfg);
    const c = $('[data-tv="cfg"]', el); if (c) c.onclick = () => configure(ch, cfg);
  }

  /** Um admin mudou a configuração: atualiza a faixa se o canal está aberto. */
  function changed(cid) {
    cfgCache.delete(cid);
    const S = A().S, ch = S.channels.find(x => x.id === cid);
    if (ch && S.channelId === cid && $("#tvBanner")) mount(ch);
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
    let name = null, group = "";
    for (const raw of text.split("\n")) {
      const line = raw.trim(); if (!line) continue;
      if (/^#EXTINF/i.test(line)) {
        const g = /group-title="([^"]*)"/i.exec(line); group = g ? g[1].trim() : "";
        const stripped = line.replace(/[A-Za-z0-9_-]+="[^"]*"/g, "");
        const i = stripped.indexOf(","); name = i >= 0 ? stripped.slice(i + 1).trim() : "";
        continue;
      }
      if (line[0] === "#" || name === null) continue;
      let u; try { u = new URL(line); } catch (e) { name = null; continue; }
      const n = name || "Canal"; name = null;
      if (u.protocol !== "https:") continue;                       // página https só toca https
      if (hideAdult && (ADULT.test(group) || ADULT.test(n))) continue;
      out.push({ name: n, group: group || "Sem categoria", url: u.href });
      if (out.length > 20000) break;
    }
    return out;
  }

  function watch(ch, cfg) {
    const lists = cfg.lists || [];
    const back = A().modal("📺 " + ch.name,
      '<div class="tv-web"><div class="tv-side"><select class="input" id="tvSrc">' + lists.map((l, i) => '<option value="' + i + '">' + esc(l.name) + "</option>").join("") + "</select>" +
      '<input class="input" id="tvQ" placeholder="Procurar" maxlength="80"><div class="tv-items" id="tvItems"><p class="muted small">Carregando…</p></div></div>' +
      '<div class="tv-stage"><video id="tvVideo" controls playsinline autoplay></video><div class="tv-now muted small" id="tvNow">Escolha um canal.</div></div></div>',
      [], { wide: true });
    back.classList.add("tv-modal");
    const video = $("#tvVideo", back), items = $("#tvItems", back), q = $("#tvQ", back), now = $("#tvNow", back);
    let all = [], playing = "";
    const render = () => {
      const t = q.value.trim().toLowerCase();
      const f = all.filter(x => !t || x.name.toLowerCase().includes(t)).slice(0, 600);
      items.innerHTML = f.length ? f.map((x, i) => '<div class="tv-item" data-i="' + all.indexOf(x) + '"><span>' + esc(x.name) + '</span><small class="muted">' + esc(x.group) + "</small></div>").join("")
        : '<p class="muted small">' + (all.length ? "Nada encontrado." : "Esta lista não tem canais que o navegador consiga tocar.") + "</p>";
    };
    const load = async () => {
      const l = lists[+$("#tvSrc", back).value]; if (!l) return;
      items.innerHTML = '<p class="muted small">Carregando…</p>'; all = [];
      try {
        const r = await fetch(l.url, { credentials: "omit", referrerPolicy: "no-referrer" });
        if (!r.ok) throw new Error("A lista respondeu " + r.status + ".");
        const text = await r.text();
        all = parseM3u(text.length > 32 * 1024 * 1024 ? text.slice(0, 32 * 1024 * 1024) : text, cfg.hideAdult !== false);
        render();
      } catch (e) {
        items.innerHTML = '<p class="muted small">Esta lista não deixa o navegador abrir. No app para Windows ela funciona.</p>';
      }
    };
    $("#tvSrc", back).onchange = load;
    q.oninput = render;
    items.onclick = e => {
      const it = e.target.closest(".tv-item"); if (!it) return;
      const x = all[+it.dataset.i]; if (!x) return;
      items.querySelectorAll(".tv-item.on").forEach(n => n.classList.remove("on")); it.classList.add("on");
      now.textContent = playing = x.name;
      video.src = x.url;
      video.play().catch(() => {});
    };
    video.onerror = () => { if (video.getAttribute("src")) now.textContent = playing + " — não deu para tocar aqui. Tente outro, ou use o app para Windows."; };
    // fechar o modal para o vídeo
    new MutationObserver((_, obs) => { if (!document.body.contains(back)) { try { video.pause(); video.removeAttribute("src"); video.load(); } catch (e) {} obs.disconnect(); } }).observe(document.body, { childList: true });
    load();
  }

  async function openConfig(ch) {
    try { configure(ch, await config(A().S.serverId, ch.id, true)); } catch (e) { A().toast(e.message); }
  }

  window.VyTv = { mount, changed, configure, openConfig, parseM3u };
})();
