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
      '<p class="muted small" style="margin:8px 0 0">Você entra no <b>site da Steam</b> — o VYRON nunca vê a sua senha, só o seu ID público. Os dados são lidos de novo a cada poucas horas (para o perfil, o ranking dos seus servidores e os desafios). Desconectou, tudo é apagado do VYRON. O VYRON não tem ligação com a Valve.</p></div>';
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
      sw("nowPlaying", p.nowPlaying, "“Jogando agora”") + sw("hours", p.hours, "Mostrar quantas horas eu jogo") +
      sw("ranking", p.ranking !== false, "Participar dos rankings dos meus servidores", "pontos por horas e conquistas da temporada") + "</div>" +   // v7.16
      '<div id="stmCh"></div>' +
      '<h3 style="margin-top:20px">Como os outros veem</h3><div id="stmPrev">' + (p.card ? cardHtml(me.card) || '<p class="muted">Carregando os dados da Steam…</p>' : '<p class="muted">O cartão Steam está escondido.</p>') + "</div>" + reads;
    bind(box);
    challenges($("#stmCh", box));   // v7.16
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

  // ── v7.16: pódios das temporadas no perfil ──
  function awardsHtml(list) {
    if (!list || !list.length) return "";
    const medal = ["", "🥇", "🥈", "🥉"];
    return '<div class="stm-awards">' + list.map(a => '<span class="stm-award p' + a.place + '" title="Ranking Steam de ' + esc(a.month) + " em " + esc(a.server) + '">' + medal[a.place] + " " + a.place + "º · " + esc(a.month) + " · " + esc(a.server) + "</span>").join("") + "</div>";
  }

  // ── v7.16 (fase 4): desafios da semana ──
  async function challenges(el) {
    if (!el) return;
    let d; try { d = await Api.get("/api/steam/challenges"); } catch (e) { el.innerHTML = ""; return; }
    if (!d.enabled) { el.innerHTML = ""; return; }
    const days = Math.max(0, Math.ceil((new Date(d.endsAt) - Date.now()) / 86400000));
    const fmt = (x, c) => c.unit === "min" ? (Math.floor(x / 60) + " h " + String(x % 60).padStart(2, "0")) : num(x);
    el.innerHTML = '<div class="card stm-ch"><div class="stm-ch-top"><b>🎯 Desafios da semana</b><span class="muted small">renovam em ' + days + (days === 1 ? " dia" : " dias") + " · " + num(d.earned) + " de " + num(d.cap) + " pérolas nesta semana</span></div>" +
      (!d.linked ? '<p class="muted small">Conecte a Steam para participar.</p>' : "") +
      d.items.map(c => {
        const pct = Math.min(100, Math.round(c.progress * 100 / c.goal));
        return '<div class="stm-chi' + (c.claimed ? " ok" : "") + '"><div class="stm-chi-top"><b>' + esc(c.title) + '</b><span class="stm-rew">' + (c.claimed ? "✓ " : "+") + num(c.reward) + " 🫧</span></div>" +
          '<div class="stm-bar"><i style="width:' + pct + '%"></i></div><div class="stm-chi-foot"><small class="muted">' + (c.goal > 1 ? fmt(c.progress, c) + " de " + fmt(c.goal, c) : c.done ? "cumprido" : "ainda não") + "</small>" +
          (c.claimed ? '<small style="color:var(--green)">resgatado</small>' : c.done ? '<button class="btn sm primary" data-claim="' + esc(c.id) + '">Resgatar</button>' : "") + "</div></div>";
      }).join("") +
      '<p class="muted small" style="margin:8px 0 0">A Steam leva alguns minutos para mostrar o que você jogou. Conta o que você jogou nesta semana (no máximo 6 h por dia).</p></div>';
    el.querySelectorAll("[data-claim]").forEach(b => b.onclick = async () => {
      b.disabled = true;
      try { const r = await Api.post("/api/steam/challenges/" + encodeURIComponent(b.dataset.claim) + "/claim"); A().toast(r.message || "Resgatado!", true); challenges(el); }
      catch (e) { A().toast(e.message); b.disabled = false; }
    });
  }

  // ── v7.16 (fases 2 e 3): 🎮 Jogos do servidor — quem joga o quê e o ranking da temporada ──
  const sv = { sid: 0, tab: "jogos", rtab: "geral", season: "" };
  function srvName(sid) { const s = (A().S.servers || []).find(x => x.id === sid); return s ? s.name : "Servidor"; }

  /** Abre "🎮 Jogos" do servidor: num modal (web) ou na página toda (?embed=jogos no app para Windows). */
  async function openServer(sid, host) {
    sv.sid = sid;
    let info;
    try { info = await Api.get("/api/servers/" + sid + "/steam"); } catch (e) { A().toast(e.message); return; }
    if (!info.enabled) { A().toast("A integração com a Steam não está disponível agora."); return; }
    const tabs = [info.finder && ["jogos", "🕹️ Quem joga o quê"], (info.ranking || info.canManage) && info.rankingSite && ["ranking", "🏆 Ranking"], info.challenges && ["desafios", "🎯 Desafios"]].filter(Boolean);
    if (!tabs.length) { A().toast("As telas da Steam estão desligadas."); return; }
    if (!tabs.some(t => t[0] === sv.tab)) sv.tab = tabs[0][0];
    const body = '<div class="stm-srv">' + (!info.linked ? '<div class="note">🎮 Você ainda não conectou a sua Steam. <a href="#" data-stm-connect>Conectar</a> para aparecer aqui e no ranking.</div>' : "") +
      '<div class="stm-tabs">' + tabs.map(t => '<button class="stm-tab' + (t[0] === sv.tab ? " on" : "") + '" data-stab="' + t[0] + '">' + t[1] + "</button>").join("") + '</div><div id="stmBody"></div></div>';
    let root;
    if (host) { host.innerHTML = '<h3>🎮 Jogos — ' + esc(info.serverName || srvName(sid)) + "</h3>" + body; root = host; }
    else root = A().modal("🎮 Jogos — " + srvName(sid), body, [], { wide: true, cls: "stm-modal" });
    const render = () => {
      root.querySelectorAll("[data-stab]").forEach(b => b.classList.toggle("on", b.dataset.stab === sv.tab));
      const el = $("#stmBody", root);
      if (sv.tab === "jogos") gamesTab(el, root);
      else if (sv.tab === "ranking") rankingTab(el, info);
      else challenges(el);
    };
    root.querySelectorAll("[data-stab]").forEach(b => b.onclick = () => { sv.tab = b.dataset.stab; render(); });
    const cn = root.querySelector("[data-stm-connect]");
    if (cn) cn.onclick = e => { e.preventDefault(); if (host) settings(host); else { root.remove(); A().openSettings("steam"); } };
    render();
  }

  async function gamesTab(el, root) {
    el.innerHTML = A().skelBlock(4);
    let d; try { d = await Api.get("/api/servers/" + sv.sid + "/steam/games"); } catch (e) { el.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (!d.games.length) { el.innerHTML = '<div class="empty-mini">Ninguém deste servidor mostrou os jogos ainda. Quem conectar a Steam (Configurações › 🎮 Steam) aparece aqui.</div>'; return; }
    const S = A().S, voice = S.serverId === sv.sid && Array.isArray(S.voice) ? S.voice : [];
    const room = uid => { const v = voice.find(x => x.userId === uid); if (!v) return ""; const c = (S.channels || []).find(x => x.id === v.channelId); return c ? c.name : "sala de voz"; };
    el.innerHTML = '<p class="muted small" style="margin:0 0 10px">' + num(d.linked) + (d.linked === 1 ? " pessoa conectou" : " pessoas conectaram") + " a Steam neste servidor. Toque num jogo para ver quem joga.</p>" +
      d.games.map((g, i) => '<details class="stm-gg"' + (i < 2 ? " open" : "") + '><summary><img class="stm-cov" alt="" loading="lazy" src="' + cover(g.appId) + '"><span class="stm-gi"><b>' + esc(g.name) + "</b><small>" +
        num(g.count) + (g.count === 1 ? " pessoa" : " pessoas") + (g.playing ? ' · <span class="stm-live">● ' + g.playing + " jogando agora</span>" : "") + "</small></span></summary>" +
        g.players.map(p => { const r = room(p.userId); return '<div class="stm-pl">' + A().avatar(p.userId, p.name, p.avatarUrl) + '<div class="stm-gi"><b>' + esc(p.name) + "</b><small>" +
          (p.playing ? '<span class="stm-live">● jogando agora</span>' : r ? "🔊 na sala " + esc(r) : p.status === "Offline" ? "offline" : "online") + (p.hours != null ? " · " + num(p.hours) + " h" : "") + (p.recent && !p.playing ? " · jogou nas últimas 2 semanas" : "") + "</small></div>" +
          (p.userId !== S.me.id ? '<button class="btn sm' + (p.playing || p.status !== "Offline" ? " primary" : "") + '" data-call="' + p.userId + '" data-game="' + esc(g.name) + '">Chamar</button>' : '<small class="muted">você</small>') + "</div>"; }).join("") +
        "</details>").join("");
    bind(el);
    el.querySelectorAll("[data-call]").forEach(b => b.onclick = () => call(+b.dataset.call, b.dataset.game, root));
  }

  /** "Chamar": abre a conversa com a pessoa com o convite já escrito (você revisa e envia). */
  async function call(uid, game, root) {
    const S = A().S, vc = window.VyVoice && VyVoice.channelId ? (S.channels || []).find(c => c.id === VyVoice.channelId) : null;
    const text = "🎮 Bora jogar " + game + "?" + (vc ? " Estou na sala de voz " + vc.name + " do " + srvName(S.serverId) + " — cola lá!" : " Chama na sala de voz do " + srvName(sv.sid) + "!");
    if (document.body.classList.contains("embed")) {   // app para Windows: copia o convite
      try { await navigator.clipboard.writeText(text); A().toast("Convite copiado. Cole na conversa com a pessoa.", true); } catch (e) { A().toast(text); }
      return;
    }
    if (root && root.classList.contains("modal-back")) root.remove();
    try {
      await A().dmWith(uid);
      const ta = document.getElementById("input");
      if (ta) { ta.value = text; ta.dispatchEvent(new Event("input")); ta.focus(); }
    } catch (e) { A().toast(e.message); }
  }

  async function rankingTab(el, info) {
    el.innerHTML = A().skelBlock(5);
    if (!info.ranking) {
      el.innerHTML = '<div class="empty-mini">O ranking está desligado neste servidor.</div>' + (info.canManage ? '<button class="btn primary" id="stmRkOn">Ligar o ranking</button>' : "");
      const on = $("#stmRkOn", el); if (on) on.onclick = async () => { try { await Api.put("/api/servers/" + sv.sid + "/steam/ranking", { off: false }); info.ranking = true; info.rankingOff = false; rankingTab(el, info); } catch (e) { A().toast(e.message); } };
      return;
    }
    let d; try { d = await Api.get("/api/servers/" + sv.sid + "/steam/ranking?tab=" + encodeURIComponent(sv.rtab) + (sv.season ? "&season=" + sv.season : "")); } catch (e) { el.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    const days = Math.max(0, Math.ceil((new Date(d.season.endsAt) - Date.now()) / 86400000));
    const medal = p => p <= 3 ? '<span class="stm-medal m' + p + '">' + p + "</span>" : '<span class="stm-pos">' + p + "</span>";
    const unit = sv.rtab.startsWith("app:") ? " h" : " pts";
    const row = r => '<div class="stm-rk' + (r.me ? " me" : "") + (r.pos === 1 ? " first" : "") + '">' + medal(r.pos) + A().avatar(r.userId, r.name, r.avatarUrl) + '<div class="stm-gi"><b>' + esc(r.me ? r.name + " (você)" : r.name) + "</b><small>" +
      (sv.rtab.startsWith("app:") ? "" : num(r.hours) + " h · " + num(r.achCount) + " conquistas") + "</small></div><b class=\"stm-pts\">" + num(r.points) + unit + "</b></div>";
    const prizes = d.prizes.some(x => x > 0) ? "Prêmios: 🥇 " + num(d.prizes[0]) + " · 🥈 " + num(d.prizes[1]) + " · 🥉 " + num(d.prizes[2]) + " pérolas e o selo no perfil" : "Pódio com selo no perfil";
    el.innerHTML = '<div class="stm-rk-head"><div><b>' + esc(d.season.label) + "</b> <span class=\"muted small\">" + (d.season.current ? "· termina em " + days + (days === 1 ? " dia" : " dias") : "· encerrada") + " · " + num(d.participants) + " pontuando</span></div>" +
      '<button class="btn sm link" id="stmSeason">' + (d.season.current ? "Temporada anterior" : "Temporada atual") + "</button></div>" +
      '<div class="note small">' + prizes + (d.participants < d.minPlayers ? " — precisa de pelo menos " + d.minPlayers + " pessoas pontuando no servidor (faltam " + (d.minPlayers - d.participants) + ")." : ".") + "</div>" +
      '<div class="stm-rtabs">' + d.tabs.map(t => '<button class="stm-rtab' + (t.id === sv.rtab ? " on" : "") + '" data-rtab="' + esc(t.id) + '">' + esc(t.name) + "</button>").join("") + "</div>" +
      (d.rows.length ? d.rows.map(row).join("") : '<div class="empty-mini">Ninguém pontuou ainda nesta temporada. Os pontos aparecem algumas horas depois de jogar.</div>') +
      (d.me ? '<div class="stm-gap">…</div>' + row(d.me) : "") +
      (d.ahead > 0 ? '<p class="small" style="color:var(--accent)">Faltam ' + num(d.ahead) + unit + " para você subir uma posição.</p>" : "") +
      (!info.inRanking && info.linked ? '<p class="muted small">Você está fora dos rankings (Configurações › 🎮 Steam).</p>' : "") +
      (d.lastWinners.length ? '<div class="stm-last"><b>Pódio de ' + esc(d.lastWinners[0].label) + ":</b> " + d.lastWinners.map(w => ["", "🥇", "🥈", "🥉"][w.place] + " " + esc(w.name)).join(" · ") + "</div>" : "") +
      '<p class="muted small">Como conta: 1 ponto por hora jogada na temporada (até 6 h por dia) + conquistas desbloqueadas na temporada (comum 10 · rara 40 · muito rara 120, pela % de jogadores no mundo que têm). Cada pessoa leva prêmio de no máximo 1 servidor por temporada.</p>' +
      (info.canManage ? '<button class="btn sm danger" id="stmRkOff">Desligar o ranking neste servidor</button>' : "");
    el.querySelectorAll("[data-rtab]").forEach(b => b.onclick = () => { sv.rtab = b.dataset.rtab; rankingTab(el, info); });
    $("#stmSeason", el).onclick = () => { sv.season = d.season.current ? "anterior" : ""; sv.rtab = "geral"; rankingTab(el, info); };
    const off = $("#stmRkOff", el);
    if (off) off.onclick = async () => {
      if (!await A().confirmBox("Desligar o ranking", "O ranking da Steam some deste servidor (os pontos de cada pessoa continuam guardados). Dá para ligar de novo depois.", "Desligar", true)) return;
      try { await Api.put("/api/servers/" + sv.sid + "/steam/ranking", { off: true }); info.ranking = false; rankingTab(el, info); } catch (e) { A().toast(e.message); }
    };
  }

  window.VySteam = { cardHtml, bind, settings, awardsHtml, challenges, openServer };
})();
