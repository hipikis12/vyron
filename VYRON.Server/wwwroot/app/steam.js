// VYRON web (v7.15) — Steam, fase 1: conectar a conta (entrar pelo site da Steam), escolher o que aparece no perfil
// e o cartão Steam no perfil (nível, horas, jogos mais jogados, conquistas, conquista mais rara e "jogando agora").
// A chave da Steam fica só no servidor; aqui só chega o que a pessoa escolheu mostrar.
"use strict";
(function () {
  const { Api, esc, fmtDate } = window.Vy;
  const $ = (s, r) => (r || document).querySelector(s);
  const A = () => window.VyApp;
  const num = n => (+n || 0).toLocaleString("pt-BR");
  const cover = id => "https://cdn.cloudflare.steamstatic.com/steam/apps/" + (+id || 0) + "/header.jpg";
  const PROBLEM = {
    "perfil privado": "O seu perfil da Steam está privado. Na Steam: Perfil › Editar perfil › Privacidade › “Meu perfil” = Público.",
    "detalhes de jogos privados": "Os seus jogos estão privados. Na Steam: Perfil › Editar perfil › Privacidade › “Detalhes de jogos” = Público.",
    "limite de pedidos do dia": "A Steam está ocupada hoje. Os dados atualizam sozinhos mais tarde.",
    "a Steam não respondeu": "A Steam não respondeu agora. Tente atualizar daqui a pouco."
  };

  /** Cartão Steam dentro do perfil (HTML). s = objeto "steam" do perfil (null = nada). */
  function cardHtml(s) {
    if (!s) return "";
    const stat = (k, v) => v == null ? "" : '<div class="stm-stat"><span>' + k + "</span><b>" + v + "</b></div>";
    const stats = stat("Nível", num(s.level)) + stat("Total", s.totalHours != null ? num(s.totalHours) + " h" : null) + stat("2 semanas", s.twoWeeksHours != null ? num(s.twoWeeksHours) + " h" : null) +
      stat("Jogos", s.gameCount ? num(s.gameCount) : null);
    const now = s.nowPlaying ? '<div class="stm-game now"><img class="stm-cov" alt="" loading="lazy" src="' + cover(s.nowPlaying.appId) + '"><div class="stm-gi"><b>' + esc(s.nowPlaying.name) + '</b><small class="stm-live">● Jogando agora</small></div></div>' : "";
    const games = (s.games || []).filter(g => !s.nowPlaying || g.appId !== s.nowPlaying.appId).map(g => {
      const pct = g.total ? Math.round(g.got * 100 / g.total) : null;
      const sub = [g.hours != null ? num(g.hours) + " h" : "", pct != null ? (pct === 100 ? '<span class="stm-gold">100% ★</span>' : pct + "% das conquistas") : "", g.recent ? "jogou nas últimas 2 semanas" : ""].filter(Boolean).join(" · ");
      return '<div class="stm-game"><img class="stm-cov" alt="" loading="lazy" src="' + cover(g.appId) + '"><div class="stm-gi"><b>' + esc(g.name) + "</b><small>" + sub + "</small>" +
        (pct != null ? '<div class="stm-bar"><i style="width:' + pct + '%"></i></div>' : "") + "</div></div>";
    }).join("");
    const rare = s.rare ? '<div class="stm-rare">💎 Conquista mais rara: <b>' + esc(s.rare.name) + "</b> (" + esc(s.rare.game) + ") — só " + String(s.rare.percent).replace(".", ",") + "% dos jogadores têm</div>" : "";
    const priv = !s.isPublic ? '<div class="stm-rare muted">O perfil da Steam está privado: só o nível aparece.</div>' : "";
    return '<div class="stm-card"><div class="stm-top"><b class="stm-brand">STEAM</b>' + (s.persona ? '<span class="muted small">' + esc(s.persona) + "</span>" : "") +
      (s.profileUrl ? '<a class="stm-link" href="' + esc(s.profileUrl) + '" target="_blank" rel="noopener noreferrer">ver perfil ↗</a>' : "") + "</div>" +
      '<div class="stm-stats">' + stats + "</div>" + now + games + rare + priv + "</div>";
  }

  /** Capas que não existem (jogo sem imagem) somem em vez de aparecer quebradas. */
  function bind(root) {
    root.querySelectorAll("img.stm-cov").forEach(img => img.addEventListener("error", () => img.classList.add("gone"), { once: true }));
  }

  /** Configurações › 🎮 Steam */
  async function settings(box) {
    box.innerHTML = "<h3>🎮 Steam</h3>" + A().skelBlock(3);
    let me;
    try { me = await Api.get("/api/steam/me"); } catch (e) { box.innerHTML = '<h3>🎮 Steam</h3><p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (!me.enabled) { box.innerHTML = '<h3>🎮 Steam</h3><p class="muted">A integração com a Steam não está disponível agora.</p>'; return; }
    const reads = '<div class="card"><b>O que o VYRON lê da Steam</b><ul class="muted stm-list"><li>Nome, avatar e nível</li><li>Jogos, horas totais e das últimas 2 semanas</li><li>Conquistas dos seus jogos mais jogados e o que você está jogando agora</li></ul>' +
      '<p class="muted small" style="margin:8px 0 0">Você entra no <b>site da Steam</b> — o VYRON nunca vê a sua senha, só o seu ID público. Os dados são lidos de novo a cada poucas horas, só quando alguém abre o seu perfil. Desconectou, tudo é apagado do VYRON. O VYRON não tem ligação com a Valve.</p></div>';
    if (!me.linked) {
      box.innerHTML = '<h3>🎮 Steam</h3><p class="muted" style="margin-top:-8px">Mostre seus jogos, horas e conquistas no seu perfil do VYRON.</p>' +
        '<button class="btn stm-btn" id="stmGo"><span class="stm-ico"></span>Entrar com a Steam</button>' + reads +
        '<p class="muted small">Dica: na Steam, deixe <b>Detalhes de jogos = Público</b> (Perfil › Editar perfil › Privacidade). Se ficar privado, o VYRON só mostra o nível.</p>';
      $("#stmGo", box).onclick = () => connect(box);
      return;
    }
    const p = me.prefs, c = me.card || {};
    const sw = (k, on, txt, sub) => '<label class="check stm-sw"><input type="checkbox" data-pref="' + k + '"' + (on ? " checked" : "") + "> <span>" + esc(txt) + (sub ? '<small class="muted"> — ' + esc(sub) + "</small>" : "") + "</span></label>";
    box.innerHTML = '<h3>🎮 Steam</h3>' +
      '<div class="card stm-who">' + (c.avatar ? '<img class="stm-av" alt="" src="' + esc(c.avatar) + '">' : '<span class="stm-av stm-ico"></span>') +
      '<div style="flex:1;min-width:0"><b>' + esc(c.persona || "Conta da Steam") + '</b><div class="small" style="color:var(--green)">● Conectada' + (c.level ? " · nível " + num(c.level) : "") + "</div>" +
      (me.refreshedAt ? '<div class="muted small">Atualizado ' + esc(fmtDate(me.refreshedAt)) + "</div>" : "") + "</div>" +
      '<button class="btn sm" id="stmRef">Atualizar</button><button class="btn sm danger" id="stmOff">Desconectar</button></div>' +
      (me.problem ? '<div class="note warn">⚠ ' + esc(PROBLEM[me.problem] || me.problem) + "</div>" : "") +
      '<div class="card"><b>O que aparece no seu perfil</b>' +
      sw("card", p.card, "Cartão Steam no perfil", "se desligar, ninguém vê nada da Steam") + sw("games", p.games, "Jogos mais jogados") + sw("achievements", p.achievements, "Conquistas e a conquista mais rara") +
      sw("nowPlaying", p.nowPlaying, "“Jogando agora”") + sw("hours", p.hours, "Mostrar quantas horas eu jogo") + "</div>" +
      '<h3 style="margin-top:20px">Como os outros veem</h3><div id="stmPrev">' + (p.card ? cardHtml(me.card) || '<p class="muted">Carregando os dados da Steam…</p>' : '<p class="muted">O cartão Steam está escondido.</p>') + "</div>" + reads;
    bind(box);
    box.querySelectorAll("[data-pref]").forEach(ch => ch.onchange = async () => {
      const body = {}; box.querySelectorAll("[data-pref]").forEach(x => body[x.dataset.pref] = x.checked);
      try { await Api.put("/api/steam/prefs", body); settings(box); } catch (e) { A().toast(e.message); ch.checked = !ch.checked; }
    });
    $("#stmRef", box).onclick = async () => {
      try { await Api.post("/api/steam/refresh"); A().toast("Dados da Steam atualizados.", true); settings(box); } catch (e) { A().toast(e.message); }
    };
    $("#stmOff", box).onclick = async () => {
      if (!await A().confirmBox("Desconectar a Steam", "O cartão Steam sai do seu perfil e tudo o que veio da Steam é apagado do VYRON. Você pode conectar de novo quando quiser.", "Desconectar", true)) return;
      try { await Api.del("/api/steam"); A().toast("Steam desconectada.", true); settings(box); } catch (e) { A().toast(e.message); }
    };
  }

  /** Abre o site da Steam. Na volta (outra aba ou o navegador), esta tela confere sozinha quando você voltar. */
  async function connect(box) {
    // app para Windows (janela do VYRON): o endereço da Steam abre no navegador do Windows; Android: o app decide
    const inApp = document.body.classList.contains("embed") || (window.VyNative && VyNative.isApp);
    const w = inApp ? null : window.open("about:blank", "_blank");   // abre já no clique (senão o navegador bloqueia)
    let r;
    try { r = await Api.post("/api/steam/start"); } catch (e) { if (w) w.close(); A().toast(e.message); return; }
    if (inApp) { if (window.VyNative && VyNative.isApp) window.open(r.url, "_blank"); else location.href = r.url; }
    else if (w) { w.opener = null; w.location.href = r.url; }
    else { location.href = r.url; return; }   // bloqueou a janela nova: vai na mesma aba
    box.innerHTML = '<h3>🎮 Steam</h3><div class="card"><p style="margin-top:0">Entre na sua conta <b>no site da Steam</b> que abriu. Quando terminar, volte para cá.</p><button class="btn primary" id="stmBack">Já entrei</button></div>';
    const check = () => { if (document.visibilityState === "visible" && box.isConnected) settings(box); };
    $("#stmBack", box).onclick = check;
    document.addEventListener("visibilitychange", check, { once: true });
    window.addEventListener("focus", check, { once: true });
  }

  window.VySteam = { cardHtml, bind, settings };
})();
