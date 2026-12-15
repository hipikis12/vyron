// VYRON — painel de administração do site (v5.8). Só abre para administradores (o servidor confere em cada chamada).
"use strict";
(function () {
  const { Session, Api, esc, fmtDate, fmtBytes, mediaUrl } = window.Vy;
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => [...(r || document).querySelectorAll(s)];
  const root = $("#root");
  const COLORS = ["#e5222e", "#757e8a", "#3ba55c", "#faa61a", "#5865f2", "#eb459e"];
  let me = null, page = "overview";
  // v6.3: funções da equipe (dono vê tudo; o servidor confere de novo em cada ação)
  let roles = new Set();
  const ROLE_LABEL = { owner: "Dono", mod: "Moderação de conteúdo", sales: "Planos e promoções", tech: "Suporte técnico" };
  const can = (...a) => roles.has("owner") || a.some(x => roles.has(x));
  const PAGES = [["overview", "📊 Visão geral", []], ["users", "👤 Usuários", []], ["online", "🟢 Online agora", []], ["servers", "🗂️ Servidores", []], ["moderation", "🛡️ Moderação", ["mod"]], ["feedback", "💬 Opiniões", []],
    ["plans", "💎 Planos", ["sales"]], ["pearls", "🔱 Pérolas e itens", ["sales"]], ["steam", "🎮 Steam", ["tech"]], ["emails", "📧 E-mails", ["mod", "tech"]], ["messages", "📣 Mensagens e avisos", ["sales", "tech"]], ["errors", "⚠️ Erros", ["tech"]], ["usage", "📈 Uso das VPS", ["tech"]], ["calls", "📞 Chamadas", ["tech"]], ["perf", "⏱️ Desempenho", ["tech"]], ["games", "🕹️ Jogos", ["tech"]],
    ["settings", "⚙️ Configurações", ["tech"]], ["sounds", "🔔 Sons", ["tech"]], ["maintenance", "🛠️ Manutenção", ["tech"]], ["security", "🔐 Segurança", []], ["audit", "📜 Registro", ["owner"]]];
  let onlineTimer = 0, onlineQ = "", onlineFilter = "";   // v7.81
  const st = { users: { q: "", filter: "", skip: 0 }, servers: { q: "", skip: 0 }, errors: { days: 7, source: "", q: "" } };

  function toast(text, ok) { const t = document.createElement("div"); t.className = "toast" + (ok ? " ok" : ""); t.textContent = text; $("#toasts").appendChild(t); setTimeout(() => t.remove(), 4500); }
  function initials(n) { const p = String(n || "?").trim().split(/\s+/).filter(Boolean); return !p.length ? "?" : p.length === 1 ? p[0][0].toUpperCase() : (p[0][0] + p[1][0]).toUpperCase(); }
  function avatar(id, name, url) { const src = mediaUrl(url); return '<div class="av" style="background:' + COLORS[((id % 6) + 6) % 6] + '">' + (src ? '<img src="' + esc(src) + '" alt="">' : esc(initials(name))) + "</div>"; }
  const num = n => (+n || 0).toLocaleString("pt-BR");
  function ago(v) {
    if (!v) return "nunca";
    const s = (Date.now() - new Date(v)) / 1000;
    if (s < 90) return "agora"; if (s < 3600) return Math.round(s / 60) + " min atrás"; if (s < 86400) return Math.round(s / 3600) + " h atrás";
    if (s < 86400 * 30) return Math.round(s / 86400) + " dias atrás"; return fmtDate(v, false);
  }

  function modal(title, html, buttons) {
    const back = document.createElement("div"); back.className = "modal-back";
    back.innerHTML = '<div class="modal"><div class="modal-head"><h2>' + esc(title) + '</h2><button class="icon-btn" data-x>✕</button></div><div class="modal-body">' + html + '</div><div class="modal-foot"></div></div>';
    const close = () => back.remove();
    $("[data-x]", back).onclick = close;
    back.addEventListener("mousedown", e => { if (e.target === back) close(); });
    for (const b of buttons || [{ text: "Fechar" }]) {
      const el = document.createElement("button"); el.className = "btn " + (b.cls || ""); el.textContent = b.text;
      el.onclick = async () => { if (!b.onClick) { close(); return; } el.disabled = true; try { if (await b.onClick(back) !== false) close(); } catch (e) { const er = $(".error-text", back); if (er) er.textContent = e.message; else toast(e.message); } finally { el.disabled = false; } };
      $(".modal-foot", back).appendChild(el);
    }
    document.body.appendChild(back);
    const f = $("input", back); if (f) setTimeout(() => f.focus(), 30);
    return back;
  }
  const confirmBox = (title, text, ok, danger) => new Promise(res => modal(title, "<p>" + esc(text) + "</p>", [{ text: "Cancelar", cls: "link", onClick: () => res(false) }, { text: ok, cls: danger ? "danger" : "primary", onClick: () => res(true) }]));

  // ── entrar ─────────────────────────────────────────────────
  function showLogin(msg) {
    root.innerHTML = '<div class="auth"><form class="auth-card"><div class="brand"><div class="logo">V</div><b>VYRON</b></div><h1>Administração</h1><p class="sub">Entre com uma conta de administrador.</p>' +
      '<div class="field"><label>Usuário ou e-mail</label><input class="input" name="u" autocomplete="username" required></div><div class="field"><label>Senha</label><input class="input" name="p" type="password" autocomplete="current-password" required></div>' +
      '<div class="error-text">' + esc(msg || "") + '</div><button class="btn primary" type="submit">Entrar</button><div class="switch"><a href="/app/">Ir para a versão web</a></div></form></div>';
    const f = $("form", root);
    f.onsubmit = async e => {
      e.preventDefault();
      const d = Object.fromEntries(new FormData(f).entries());
      try { const r = await Api.post("/api/auth/login", { username: d.u.trim(), password: d.p, remember: false }, { noLogout: true }); Session.save(r, false); await boot(); }
      catch (ex) { $(".error-text", f).textContent = ex.message; }
    };
  }
  Api.onUnauthorized = () => { Session.clear(); showLogin("Sua sessão terminou. Entre de novo."); };
  Api.onLocked = msg => showUnlock(msg);   // v6.2: o painel bloqueou (30 min sem uso) → pede a senha de novo

  // ── v6.2: painel bloqueado — confirmar a senha (e o código do app autenticador) ──
  let lockInfo = null;
  async function showUnlock(msg) {
    try { lockInfo = await Api.get("/api/admin/lock", { noLock: true }); } catch (e) { lockInfo = lockInfo || {}; }
    if (lockInfo.legacySession) {
      root.innerHTML = '<div class="auth"><div class="auth-card"><div class="brand"><div class="logo">V</div><b>VYRON</b></div><h1>Entre de novo</h1><p class="sub">O painel agora usa sessões protegidas. Saia e entre de novo para continuar.</p>' +
        '<button class="btn primary" id="relog" style="width:100%">Sair e entrar de novo</button></div></div>';
      $("#relog").onclick = async () => { await Session.logout(); showLogin(); };
      return;
    }
    root.innerHTML = '<div class="auth"><form class="auth-card lock-card"><div class="brand"><div class="logo">V</div><b>VYRON</b></div><div class="lock-ic">🔒</div><h1>Painel bloqueado</h1>' +
      '<p class="sub">Por segurança, confirme a sua senha' + (lockInfo.totpEnabled ? " e o código do app autenticador" : "") + ". Fica liberado por " + (lockInfo.minutes || 30) + " min sem uso, só neste navegador.</p>" +
      (lockInfo.ipAllowed === false ? '<div class="banner bad">Esta rede não está na lista de IPs permitidos do painel.</div>' : "") +
      '<div class="field"><label>Senha de ' + esc(me ? me.username : "") + '</label><input class="input" name="p" type="password" autocomplete="current-password" required></div>' +
      (lockInfo.totpEnabled ? '<div class="field"><label>Código de 6 dígitos</label><input class="input code-in" name="c" inputmode="numeric" autocomplete="one-time-code" maxlength="7" pattern="[0-9 ]*" required></div>' : "") +
      '<div class="error-text">' + esc(msg && !/bloqueado/i.test(msg) ? msg : "") + '</div><button class="btn primary" type="submit">Desbloquear</button>' +
      '<div class="switch"><a id="lkOut">Sair</a> • <a href="/app/">Versão web</a></div></form></div>';
    const f = $("form", root);
    $("#lkOut").onclick = async () => { await Session.logout(); showLogin(); };
    f.onsubmit = async e => {
      e.preventDefault();
      const d = Object.fromEntries(new FormData(f).entries());
      try { await Api.post("/api/admin/unlock", { password: d.p, code: d.c || null }, { noLogout: true, noLock: true }); await shell(); }
      catch (ex) { $(".error-text", f).textContent = ex.message; const p = $("[name=p]", f); p.value = ""; p.focus(); }
    };
  }

  async function boot() {
    if (!Session.active()) { showLogin(); return; }
    await Session.migrate();   // v6.2: sessão antiga vira cookie protegido
    if (!Session.active()) { showLogin("Sua sessão terminou. Entre de novo."); return; }
    try { me = await Api.get("/api/auth/me"); }
    catch (e) { if (e.status === 401) { Session.clear(); showLogin(); } else root.innerHTML = '<div class="auth"><div class="auth-card"><p class="sub">' + esc(e.message) + "</p></div></div>"; return; }
    if (!me.isAdmin) {
      root.innerHTML = '<div class="auth"><div class="auth-card"><div class="brand"><div class="logo">V</div><b>VYRON</b></div><h1>Sem acesso</h1><p class="sub">A conta <b>' + esc(me.username) + "</b> não é administradora do site.</p>" +
        '<a class="btn primary" href="/app/" style="width:100%">Ir para a versão web</a><div class="switch"><a id="other">Entrar com outra conta</a></div></div></div>';
      $("#other").onclick = async () => { await Session.logout(); showLogin(); };
      return;
    }
    try { lockInfo = await Api.get("/api/admin/lock", { noLock: true }); } catch (e) { lockInfo = { unlocked: false }; }
    if (!lockInfo.unlocked) { showUnlock(); return; }
    await shell();
  }

  async function shell() {
    try { lockInfo = await Api.get("/api/admin/lock", { noLock: true }); } catch (e) { }
    roles = new Set((lockInfo && lockInfo.roles) || []);
    const mine = PAGES.filter(([, , a]) => !a.length || can(...a));
    root.innerHTML = '<div class="adm"><nav class="adm-nav"><div class="brand"><div class="logo">V</div><div><b style="font-size:18px">VYRON</b><small>Administração</small></div></div>' +
      mine.map(([k, t]) => '<button data-page="' + k + '">' + t + "</button>").join("") +
      '<div class="sp"></div><button data-go="lock">🔒 Bloquear o painel</button><button data-go="app">💬 Abrir a versão web</button><button data-go="out">🚪 Sair</button><div class="me">Conectado como<b>' + esc(me.username) + "</b>" + esc(roles.has("owner") ? "Dono" : [...roles].map(r => ROLE_LABEL[r] || r).join(", ")) + '</div></nav><main class="adm-main" id="pg"></main></div>';
    $$("[data-page]").forEach(b => b.onclick = () => show(b.dataset.page));
    $('[data-go="app"]').onclick = () => location.href = "/app/";
    $('[data-go="out"]').onclick = async () => { await Session.logout(); showLogin(); };
    $('[data-go="lock"]').onclick = async () => { try { await Api.post("/api/admin/lock"); } catch (e) {} showUnlock(); };
    const h = (location.hash || "").slice(1);
    show(mine.some(([k]) => k === h) ? h : "overview");
    fbBadge();
  }

  // ── v6.18: opiniões (canal "fale com o VYRON" de todos os servidores) ──
  let fbTimer = 0, fbBadgeTimer = 0;
  const fb = { status: "esperando", kind: "", q: "", open: null };
  const FB_KINDS = { pergunta: "❓ Pergunta", reclamacao: "⚠️ Reclamação", opiniao: "💡 Opinião" };
  const FB_STATUS = { aberta: "aberta", respondida: "respondida", resolvida: "resolvida" };
  /** Número de conversas esperando resposta, ao lado de "💬 Opiniões" no menu (atualiza a cada minuto). */
  async function fbBadge() {
    clearTimeout(fbBadgeTimer);
    try {
      const r = await Api.get("/api/admin/feedback/count");
      const b = $('[data-page="feedback"]');
      if (b) b.innerHTML = "💬 Opiniões" + (r.waiting ? ' <span class="nav-badge">' + Math.min(r.waiting, 99) + "</span>" : "");
    } catch (e) {}
    fbBadgeTimer = setTimeout(fbBadge, 60000);
  }
  async function feedback() {
    const pg = $("#pg");
    if (!$("#fbWrap")) {
      pg.innerHTML = "<h1>Opiniões</h1><p class='lead'>O que os usuários mandam pelo canal <b>💬 fale-com-o-vyron</b> (fica no topo de todos os servidores). Só a equipe vê; a resposta volta para a pessoa no mesmo canal.</p>" +
        '<div class="toolbar fb-tools"><div class="seg" id="fbStatus">' + [["esperando", "Esperando resposta"], ["aberta", "Abertas"], ["respondida", "Respondidas"], ["resolvida", "Resolvidas"], ["", "Todas"]].map(([k, t]) => '<button data-st="' + k + '">' + t + "</button>").join("") + "</div>" +
        '<select class="input" id="fbKind" style="width:auto"><option value="">Todos os tipos</option>' + Object.entries(FB_KINDS).map(([k, t]) => '<option value="' + k + '">' + t + "</option>").join("") + "</select>" +
        '<input class="input" id="fbQ" placeholder="Buscar por nome ou texto" style="width:220px"><button class="btn" id="fbCfg">⚙️ Canal</button></div>' +
        '<div class="fb-wrap" id="fbWrap"><div class="panel fb-list" id="fbList"><p class="muted">Carregando...</p></div><div class="panel fb-conv" id="fbConv"><p class="muted">Escolha uma conversa.</p></div></div>';
      $$("#fbStatus button").forEach(b => b.onclick = () => { fb.status = b.dataset.st; fbList(); });
      $("#fbKind").onchange = e => { fb.kind = e.target.value; fbList(); };
      let qt = 0; $("#fbQ").oninput = e => { clearTimeout(qt); qt = setTimeout(() => { fb.q = e.target.value.trim(); fbList(); }, 350); };
      $("#fbCfg").onclick = fbSettings;
    }
    $("#fbKind").value = fb.kind; $("#fbQ").value = fb.q;
    await fbList();
    if (fb.open) await fbOpen(fb.open, true);
    clearTimeout(fbTimer);
    fbTimer = setTimeout(function tick() { if (page === "feedback") { fbList(true); fbTimer = setTimeout(tick, 30000); } }, 30000);
  }
  async function fbList(quiet) {
    $$("#fbStatus button").forEach(b => b.classList.toggle("on", b.dataset.st === fb.status));
    const box = $("#fbList"); if (!box) return;
    let d;
    try { d = await Api.get("/api/admin/feedback?status=" + encodeURIComponent(fb.status) + "&kind=" + encodeURIComponent(fb.kind) + "&q=" + encodeURIComponent(fb.q)); }
    catch (e) { if (!quiet) box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "feedback") return;
    const b = $('[data-page="feedback"]'); if (b) b.innerHTML = "💬 Opiniões" + (d.waiting ? ' <span class="nav-badge">' + Math.min(d.waiting, 99) + "</span>" : "");
    const count = k => (d.kinds.find(x => x.kind === k) || { n: 0 }).n;
    box.innerHTML = '<div class="fb-sum muted small">' + Object.keys(FB_KINDS).map(k => FB_KINDS[k] + ": <b>" + num(count(k)) + "</b>").join(" • ") + (d.settings.enabled ? "" : ' • <span class="tag">canal desligado</span>') + "</div>" +
      (d.items.length ? d.items.map(t => '<button class="fb-item' + (fb.open === t.userId ? " on" : "") + (t.unread ? " new" : "") + '" data-u="' + t.userId + '">' + avatar(t.userId, t.displayName, t.avatarUrl) +
        '<span class="fb-main"><span class="fb-top"><b>' + esc(t.displayName) + '</b><span class="muted small">@' + esc(t.username) + "</span>" + (t.unread ? '<span class="nav-badge">' + t.unread + "</span>" : "") + '<span class="fb-when">' + esc(ago(t.lastAt)) + "</span></span>" +
        '<span class="fb-prev">' + (t.lastFromStaff ? "<i>Equipe:</i> " : "") + esc(t.preview) + "</span>" +
        '<span class="fb-tags"><span class="tag k-' + esc(t.lastKind) + '">' + esc(FB_KINDS[t.lastKind] || t.lastKindLabel) + '</span><span class="tag s-' + esc(t.status) + '">' + esc(FB_STATUS[t.status] || t.status) + "</span></span></span></button>").join("")
        : '<p class="muted">' + (fb.status === "esperando" ? "Nada esperando resposta. 🎉" : "Nenhuma conversa aqui.") + "</p>");
    $$(".fb-item", box).forEach(el => el.onclick = () => fbOpen(+el.dataset.u));
  }
  async function fbOpen(userId, quiet) {
    fb.open = userId;
    $$(".fb-item").forEach(el => el.classList.toggle("on", +el.dataset.u === userId));
    const box = $("#fbConv"); if (!box) return;
    if (!quiet) box.innerHTML = '<p class="muted">Carregando...</p>';
    let d;
    try { d = await Api.get("/api/admin/feedback/" + userId); } catch (e) { box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (fb.open !== userId || page !== "feedback") return;
    const u = d.user || { id: userId, username: "(conta excluída)", displayName: "(conta excluída)" };
    box.innerHTML = '<div class="fb-head">' + avatar(u.id, u.displayName, u.avatarUrl) + '<div><b>' + esc(u.displayName) + '</b> <span class="muted small">@' + esc(u.username) + " • nº " + u.id + (u.premium ? " • 💎 Premium" : "") + (u.disabled ? ' • <span class="tag">desativada</span>' : "") + "</span>" +
      '<div class="muted small">' + (u.createdAt ? "Conta desde " + esc(fmtDate(u.createdAt, false)) : "") + "</div></div>" +
      '<select class="input" id="fbSt" style="width:auto;margin-left:auto">' + Object.keys(FB_STATUS).map(k => '<option value="' + k + '"' + (d.status === k ? " selected" : "") + ">" + FB_STATUS[k] + "</option>").join("") + "</select></div>" +
      '<div class="fb-msgs" id="fbMsgs">' + d.messages.map(m => '<div class="fb-msg' + (m.fromStaff ? " staff" : "") + '"><div class="fb-meta">' + (m.fromStaff ? "🛡️ " + esc(m.staffName || "Equipe") : '<span class="tag k-' + esc(m.kind) + '">' + esc(FB_KINDS[m.kind] || m.kindLabel) + "</span>" + (m.server ? ' <span class="muted small">em ' + esc(m.server) + "</span>" : "")) +
        ' <span class="muted small">' + esc(fmtDate(m.createdAt, true)) + (m.client ? " • " + esc(m.client) : "") + "</span></div><div class='fb-text'>" + esc(m.text) + "</div></div>").join("") + "</div>" +
      '<div class="fb-reply"><textarea class="input" id="fbText" rows="3" maxlength="4000" placeholder="Responder a ' + esc(u.displayName) + '... (a pessoa recebe no canal fale-com-o-vyron)"></textarea>' +
      '<div class="error-text" id="fbErr"></div><div class="actions"><button class="btn primary" id="fbSend">Responder</button><button class="btn" id="fbSendClose">Responder e resolver</button></div></div>';
    const msgs = $("#fbMsgs"); msgs.scrollTop = msgs.scrollHeight;
    $("#fbSt").onchange = async e => { try { await Api.post("/api/admin/feedback/" + userId + "/status", { status: e.target.value }); toast("Situação: " + FB_STATUS[e.target.value], true); fbList(true); } catch (x) { toast(x.message); } };
    const send = async resolve => {
      const text = $("#fbText").value.trim(); if (!text) { $("#fbErr").textContent = "Escreva a resposta."; return; }
      try { await Api.post("/api/admin/feedback/" + userId + "/reply", { text, resolve }); toast("Resposta enviada.", true); await fbOpen(userId, true); fbList(true); fbBadge(); }
      catch (x) { $("#fbErr").textContent = x.message; }
    };
    $("#fbSend").onclick = () => send(false); $("#fbSendClose").onclick = () => send(true);
    if (!quiet) fbBadge();
  }
  async function fbSettings() {
    let s; try { s = await Api.get("/api/admin/feedback/settings"); } catch (e) { toast(e.message); return; }
    modal("Canal de opiniões", '<label class="check"><input type="checkbox" id="fsOn"' + (s.enabled ? " checked" : "") + "> Mostrar o canal no topo de todos os servidores (app e web)</label>" +
      '<div class="field" style="margin-top:12px"><label>Nome do canal</label><input class="input" id="fsName" maxlength="40" value="' + esc(s.name) + '"></div>' +
      '<div class="field"><label>Texto de apresentação (opcional)</label><textarea class="input" id="fsIntro" rows="3" maxlength="400" placeholder="Ex.: Respondemos em até 1 dia útil.">' + esc(s.intro || "") + "</textarea></div>" +
      '<p class="muted small">Só a função Suporte técnico (ou o dono) pode mudar isto.</p><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async b => { await Api.put("/api/admin/feedback/settings", { enabled: $("#fsOn", b).checked, name: $("#fsName", b).value, intro: $("#fsIntro", b).value }); toast("Canal salvo.", true); fbList(true); } }]);
  }

  // ── v6.3: moderação do VYRON (fila de denúncias graves/repassadas e lista global de palavras) ──
  let modTab = "reports", modStatus = "open", modLevel = "site";
  async function moderation() {
    const pg = $("#pg");
    pg.innerHTML = "<h1>Moderação</h1><p class='lead'>Denúncias que chegam à equipe do VYRON (motivos graves, mensagens diretas, perfis e o que os servidores repassam) e a lista de palavras que vale em todos os servidores.</p>" +
      '<div class="toolbar"><button class="btn' + (modTab === "reports" ? " primary" : "") + '" data-tab="reports">⚑ Denúncias</button><button class="btn' + (modTab === "sanctions" ? " primary" : "") + '" data-tab="sanctions">⏱ Punições e pontos</button><button class="btn' + (modTab === "filter" ? " primary" : "") + '" data-tab="filter">🛡️ Lista global</button></div><div id="modBox"><p class="muted">Carregando...</p></div>';
    $$("[data-tab]").forEach(b => b.onclick = () => { modTab = b.dataset.tab; moderation(); });
    const box = $("#modBox");
    if (modTab === "reports") {
      let d; try { d = await Api.get("/api/admin/reports?status=" + modStatus + "&level=" + modLevel); } catch (e) { box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
      if (page !== "moderation") return;
      box.innerHTML = '<div class="toolbar"><select class="input" id="mSt"><option value="open">Abertas</option><option value="all">Todas</option></select><select class="input" id="mLv"><option value="site">Fila do VYRON</option><option value="all">Inclui as dos servidores (só ver)</option></select>' +
        '<span class="muted small">' + d.open + " abertas para o VYRON • " + d.openServers + " abertas nos servidores</span></div>" +
        '<div class="banner warn" style="margin:8px 0">Conteúdo envolvendo <b>abuso de criança ou adolescente</b>: não apague a prova do disco — denuncie em <b>new.safernet.org.br</b> ou à Polícia Federal e guarde o número da denúncia. Risco à vida: a pessoa recebe o contato do CVV (188).</div><div id="mList"></div>';
      $("#mSt").value = modStatus; $("#mLv").value = modLevel;
      $("#mSt").onchange = e => { modStatus = e.target.value; moderation(); };
      $("#mLv").onchange = e => { modLevel = e.target.value; moderation(); };
      window.VyMod.renderReports($("#mList"), d.reports.map(r => r.level === "site" ? r : Object.assign({}, r, { status: r.status === "open" ? "view" : r.status })), {
        actions: d.actions, confirm: confirmBox, toast,
        onResolve: async (r, action, note, minutes) => { await Api.post("/api/admin/reports/" + r.id + "/resolve", { action, note, minutes }); toast("Pronto.", true); moderation(); },
        onRecord: r => showRecord(r.targetId, r.target)
      });
      return;
    }
    if (modTab === "sanctions") {
      let d; try { d = await Api.get("/api/admin/moderation"); } catch (e) { box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
      if (page !== "moderation") return;
      const s = d.settings, cats = d.categories;
      box.innerHTML = '<div class="panel"><h2>Suspensos agora</h2>' + (d.suspended.length ? '<table class="grid"><thead><tr><th>Conta</th><th>Até</th><th>Motivo</th><th></th></tr></thead><tbody>' +
          d.suspended.map(x => "<tr><td>#" + x.userId + " " + esc(x.user) + "</td><td>" + esc(fmtDate(x.until)) + (x.automatic ? ' <span class="tag">automático</span>' : "") + "</td><td>" + esc(x.reason) + '</td><td><a data-lift="' + x.id + '">Retirar</a> • <a data-rec="' + x.userId + '" data-name="' + esc(x.user) + '">ficha</a></td></tr>').join("") + "</tbody></table>" : '<p class="muted">Ninguém.</p>') +
        '<p class="muted small">Silenciados em servidores agora: ' + d.activeTimeouts + ". Para suspender alguém sem denúncia: Usuários › ⋯ › Suspender.</p></div>" +
        '<div class="panel"><h2>Pontos por categoria</h2><p class="muted small">Quanto cada infração vale (filtro que bloqueia/esconde e denúncia confirmada). "Risco à própria pessoa" nunca vale pontos: quem pede ajuda não é punido.</p><div class="form-grid">' +
          cats.filter(c => c.id !== "risco").map(c => '<div class="field"><label>' + esc(c.label) + '</label><input class="input pt" type="number" min="0" max="50" data-k="' + esc(c.id) + '" value="' + (s.points[c.id] ?? 1) + '" style="width:100px"></div>').join("") +
        '</div><div class="field"><label>Os pontos vencem em</label><div class="unit"><input class="input" id="ttl" type="number" min="1" max="365" value="' + s.pointsTtlDays + '"><span>dias</span></div></div></div>' +
        '<div class="panel"><h2>Escada do VYRON</h2><p class="muted small">Pontos somados no VYRON inteiro (lista global e denúncias decididas aqui). "Suspender" = a conta só lê. "Para a fila" = vai para as denúncias para alguém decidir (banir é sempre decisão humana).</p><div id="sLad"></div></div>' +
        '<div class="panel"><h2>Escada padrão dos servidores</h2><p class="muted small">Vale para os servidores que não mudaram a deles.</p><div id="vLad"></div></div>' +
        '<div class="panel"><h2>💛 Acolhimento (risco de suicídio ou de se machucar)</h2><p class="muted small">Quando alguém escreve algo como "quero morrer" ou "vou me matar", a mensagem sai normal e <b>sem punição</b>; só a pessoa recebe um recado gentil com o CVV (188) e o SAMU (192). ' +
          'A moderação do servidor recebe um alerta discreto (menores de 18 vão para a fila do VYRON; DMs de adultos não alertam ninguém). Com risada junto (kkk, 😂) só vai o recado. "Quero morrer de rir/vergonha…" é ignorado.</p>' +
          '<label class="check"><input type="checkbox" id="supOn"' + (s.supportEnabled !== false ? " checked" : "") + "> Ligado</label>" +
          '<div class="field" style="margin-top:10px"><label>Frases extras (uma por linha, além das padrão)</label><textarea class="input" id="supExtra" rows="4" maxlength="8000" placeholder="ex.: não vejo sentido em nada">' + esc((s.supportPhrases || []).join("\n")) + "</textarea></div>" +
          '<details><summary class="small">Ver as ' + (d.supportDefaults || []).length + " frases padrão</summary><p class=\"muted small\">" + esc((d.supportDefaults || []).join(" • ")) + "</p></details></div>" +
        '<div class="panel"><h2>🤖 Moderação por IA (segunda camada)</h2><p class="muted small">A IA só olha <b>denúncias</b> (de pessoas ou do filtro) — nunca as conversas. Primeiro a <b>OpenAI Moderation</b> (gratuita) faz a triagem; os casos duvidosos vão para o <b>Claude Haiku</b> (Anthropic), que entende gíria e contexto e escreve um resumo. ' +
          'O parecer aparece no cartão da denúncia; quem decide é sempre uma pessoa. Os nomes vão trocados por "Pessoa A/B".</p>' +
          '<p class="small">Chaves no servidor (/etc/vyron.env): OpenAI ' + (d.ai && d.ai.openAi ? '<span class="tag on">configurada</span>' : '<span class="tag off">falta Ai__OpenAiKey</span>') +
          ' • Claude ' + (d.ai && d.ai.anthropic ? '<span class="tag on">configurada</span>' : '<span class="tag off">falta Ai__AnthropicKey</span>') + ' • Análises hoje: <b>' + ((d.ai && d.ai.usedToday) || 0) + "</b></p>" +
          '<label class="check"><input type="checkbox" id="aiOn"' + (s.aiEnabled ? " checked" : "") + "> Ligada</label>" +
          '<div class="field" style="margin-top:8px"><label>Limite de análises por dia (custo)</label><input class="input" id="aiLimit" type="number" min="1" max="100000" value="' + (s.aiDailyLimit || 300) + '" style="width:140px"></div></div>' +
        '<div class="error-text" id="msErr"></div><button class="btn primary" id="msSave">Salvar</button>';
      const siteEd = window.VyMod.ladderEditor($("#sLad"), s.siteLadder, [["suspend", "Suspender"], ["review", "Para a fila"]]);
      const srvEd = window.VyMod.ladderEditor($("#vLad"), s.serverLadder, [["timeout", "Silenciar"], ["kick", "Expulsar"]]);
      $$("[data-lift]").forEach(a => a.onclick = async () => { try { await Api.del("/api/admin/sanctions/" + a.dataset.lift); toast("Suspensão retirada.", true); moderation(); } catch (e) { toast(e.message); } });
      $$("[data-rec]").forEach(a => a.onclick = () => showRecord(+a.dataset.rec, a.dataset.name));
      $("#msSave").onclick = async () => {
        const points = {}; $$(".pt").forEach(i => points[i.dataset.k] = +i.value || 0);
        try { await Api.put("/api/admin/moderation", { pointsTtlDays: +$("#ttl").value || 30, points, siteLadder: siteEd.read(), serverLadder: srvEd.read(), supportEnabled: $("#supOn").checked, aiEnabled: $("#aiOn").checked, aiDailyLimit: +$("#aiLimit").value || 300, supportPhrases: $("#supExtra").value.split("\n").map(x => x.trim()).filter(Boolean) }); toast("Moderação salva.", true); moderation(); }
        catch (e) { $("#msErr").textContent = e.message; }
      };
      return;
    }
    let d; try { d = await Api.get("/api/admin/filter"); } catch (e) { box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "moderation") return;
    box.innerHTML = '<p class="muted">Vale em todos os servidores e nas mensagens diretas; ninguém desliga. Os servidores podem acrescentar a própria lista (hoje: ' + d.serverRules + ' termos somados). <a id="mStarter">Recolocar a lista inicial sugerida</a></p><div id="fBox"></div>';
    $("#mStarter").onclick = async () => { try { const r = await Api.post("/api/admin/filter/starter"); toast(r.added + " termo(s) adicionados.", true); moderation(); } catch (e) { toast(e.message); } };
    window.VyMod.renderFilter($("#fBox"), d, {
      allowRegex: true,
      onAdd: async rule => { await Api.post("/api/admin/filter", rule); toast("Termo adicionado.", true); moderation(); },
      onDelete: async id => { if (!(await confirmBox("Lista global", "Remover este termo da lista do VYRON?", "Remover", true))) return; await Api.del("/api/admin/filter/" + id); moderation(); },
      onTest: text => Api.post("/api/admin/filter/test", { text })
    });
  }

  async function showRecord(uid, name) {
    try { const d = await Api.get("/api/admin/users/" + uid + "/record"); modal("Ficha de " + name + " no VYRON", window.VyMod.recordHtml(d)); } catch (e) { toast(e.message); }
  }

  // ── v6.3: mensagens do VYRON e avisos gerais ──
  async function messages() {
    const pg = $("#pg");
    pg.innerHTML = "<h1>Mensagens e avisos</h1><p class='lead'>Mensagens aparecem na caixa <b>📣 VYRON</b> da barra de servidores (web e app). Avisos aparecem numa faixa no topo para todo mundo.</p><p class='muted'>Carregando...</p>";
    let list = [], ann = [];
    try { [list, ann] = await Promise.all([can("sales") ? Api.get("/api/admin/broadcasts") : Promise.resolve(null), Api.get("/api/admin/announcements")]); }
    catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "messages") return;
    let img = "";
    pg.innerHTML = "<h1>Mensagens e avisos</h1><p class='lead'>Mensagens aparecem na caixa <b>📣 VYRON</b> da barra de servidores (web e app). Avisos aparecem numa faixa no topo para todo mundo.</p>" +
      (list ? '<div class="panel"><h2>Nova mensagem do VYRON</h2><div class="form-grid">' +
        '<div class="field"><label>Para quem</label><select class="input" id="bTarget"><option value="all">Todos os usuários</option><option value="server">Membros de um servidor</option><option value="channel">Quem vê um canal</option><option value="user">Uma pessoa</option></select></div>' +
        '<div class="field hidden" id="bSrvF"><label>Nº do servidor</label><input class="input" id="bSrv" type="number" min="1"></div>' +
        '<div class="field hidden" id="bChF"><label>Nº do canal</label><input class="input" id="bCh" type="number" min="1"></div>' +
        '<div class="field hidden" id="bUserF"><label>Usuário (nome ou nº)</label><input class="input" id="bUser" maxlength="40"></div>' +
        '<div class="field"><label>Tipo</label><select class="input" id="bKind"><option value="text">Mensagem simples</option><option value="promo">Promoção (cartão com imagem e botão)</option></select></div>' +
        '<div class="field"><label>Some depois de</label><select class="input" id="bDays"><option value="0">não some</option><option value="1">1 dia</option><option value="3">3 dias</option><option value="7" selected>7 dias</option><option value="30">30 dias</option></select></div></div>' +
        '<div class="field"><label>Título</label><input class="input" id="bTitle" maxlength="120"></div>' +
        '<div class="field"><label>Texto</label><textarea class="input" id="bBody" rows="4" maxlength="2000"></textarea></div>' +
        '<div class="form-grid"><div class="field"><label>Imagem (opcional)</label><input class="input" id="bImg" type="file" accept="image/png,image/jpeg,image/gif,image/webp"><div class="muted small" id="bImgSt"></div></div>' +
        '<div class="field"><label>Texto do botão (opcional)</label><input class="input" id="bBtn" maxlength="40" placeholder="Ver oferta"></div>' +
        '<div class="field"><label>Link do botão (https://)</label><input class="input" id="bUrl" maxlength="500" placeholder="https://..."></div></div>' +
        '<div class="error-text" id="bErr"></div><button class="btn primary" id="bSend">Enviar</button></div>' +
        '<div class="panel"><h2>Enviadas</h2>' + (list.length ? '<table class="grid"><thead><tr><th>Quando</th><th>Para</th><th>Título</th><th>Leram</th><th></th></tr></thead><tbody>' +
          list.map(b => "<tr><td>" + esc(fmtDate(b.createdAt)) + (b.active ? "" : ' <span class="tag">vencida</span>') + "</td><td>" + esc(b.to) + "</td><td>" + (b.kind === "promo" ? "🎁 " : "") + esc(b.title) + '</td><td>' + num(b.seen) + '</td><td><a data-delb="' + b.id + '">Apagar</a></td></tr>').join("") + "</tbody></table>" : '<p class="muted">Nenhuma ainda.</p>') + "</div>" : "") +
      '<div class="panel"><h2>Avisos (faixa no topo)</h2><div class="form-grid">' +
        '<div class="field" style="grid-column:1/-1"><label>Texto do aviso</label><input class="input" id="aText" maxlength="300" placeholder="Ex.: Hoje às 23h teremos uma manutenção rápida."></div>' +
        '<div class="field"><label>Tipo</label><select class="input" id="aLevel"><option value="info">📣 Informação</option><option value="warn">⚠️ Atenção</option><option value="urgent">🚨 Urgente</option></select></div>' +
        '<div class="field"><label>Some depois de</label><select class="input" id="aHours"><option value="0">não some</option><option value="2">2 horas</option><option value="12">12 horas</option><option value="24" selected>1 dia</option><option value="72">3 dias</option><option value="168">7 dias</option></select></div>' +
        '<div class="field"><label>Texto do link (opcional)</label><input class="input" id="aLinkT" maxlength="40"></div><div class="field"><label>Link (https://)</label><input class="input" id="aLink" maxlength="500"></div></div>' +
        '<div class="error-text" id="aErr"></div><button class="btn primary" id="aAdd">Publicar aviso</button>' +
        (ann.length ? '<table class="grid" style="margin-top:12px"><tbody>' + ann.map(a => "<tr><td>" + ({ info: "📣", warn: "⚠️", urgent: "🚨" }[a.level] || "") + " " + esc(a.text) + "</td><td>" + (a.active ? (a.until ? "até " + esc(fmtDate(a.until)) : "sem prazo") : '<span class="tag">vencido</span>') + '</td><td><a data-dela="' + esc(a.id) + '">Tirar</a></td></tr>').join("") + "</tbody></table>" : "") + "</div>";
    if (list) {
      const sync = () => { const t = $("#bTarget").value; $("#bSrvF").classList.toggle("hidden", t !== "server"); $("#bChF").classList.toggle("hidden", t !== "channel"); $("#bUserF").classList.toggle("hidden", t !== "user"); };
      $("#bTarget").onchange = sync;
      $("#bImg").onchange = async () => {
        const f = $("#bImg").files[0]; if (!f) { img = ""; return; }
        $("#bImgSt").textContent = "Enviando...";
        try { const fd = new FormData(); fd.append("file", f); const r = await Api.upload("/api/admin/promo-image", fd); img = r.url; $("#bImgSt").textContent = "✔ Imagem pronta"; }
        catch (e) { img = ""; $("#bImgSt").textContent = e.message; }
      };
      $("#bSend").onclick = async () => {
        $("#bErr").textContent = "";
        const t = $("#bTarget").value;
        const body = { target: t, serverId: +$("#bSrv").value || null, channelId: +$("#bCh").value || null, user: $("#bUser").value.trim() || null, kind: $("#bKind").value,
          title: $("#bTitle").value.trim(), body: $("#bBody").value.trim(), imageUrl: img || null, buttonText: $("#bBtn").value.trim() || null, buttonUrl: $("#bUrl").value.trim() || null, days: +$("#bDays").value || null };
        if (t === "all" && !await confirmBox("Enviar para todos", "Todos os usuários do VYRON vão receber \"" + body.title + "\".", "Enviar para todos", false)) return;
        try { await Api.post("/api/admin/broadcasts", body); toast("Mensagem enviada.", true); messages(); } catch (e) { $("#bErr").textContent = e.message; }
      };
      $$("[data-delb]").forEach(a => a.onclick = async () => { if (!await confirmBox("Apagar mensagem", "Ela some da caixa de todo mundo.", "Apagar", true)) return; try { await Api.del("/api/admin/broadcasts/" + a.dataset.delb); messages(); } catch (e) { toast(e.message); } });
    }
    $("#aAdd").onclick = async () => {
      $("#aErr").textContent = "";
      try { await Api.post("/api/admin/announcements", { text: $("#aText").value.trim(), level: $("#aLevel").value, linkText: $("#aLinkT").value.trim() || null, linkUrl: $("#aLink").value.trim() || null, hours: +$("#aHours").value || null }); toast("Aviso publicado.", true); messages(); }
      catch (e) { $("#aErr").textContent = e.message; }
    };
    $$("[data-dela]").forEach(a => a.onclick = async () => { try { await Api.del("/api/admin/announcements/" + a.dataset.dela); messages(); } catch (e) { toast(e.message); } });
  }

  // ── v6.3: manutenção ──
  async function maintenance() {
    const pg = $("#pg");
    let m; try { m = await Api.get("/api/admin/maintenance"); } catch (e) { pg.innerHTML = '<h1>Manutenção</h1><p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "maintenance") return;
    pg.innerHTML = "<h1>Manutenção</h1><p class='lead'>Com a manutenção ligada, a web e o app mostram a tela «Em manutenção» para todo mundo, menos para a equipe (que continua usando para testar). Quando desligar, voltam sozinhos.</p>" +
      '<div class="panel">' + (m.on ? '<div class="banner bad">🛠️ Manutenção LIGADA desde ' + esc(fmtDate(m.since)) + (m.by ? " por " + esc(m.by) : "") + (m.until ? " — previsão " + esc(fmtDate(m.until)) : "") + "</div>" : '<div class="banner good">✅ O VYRON está no ar.</div>') +
      '<div class="field"><label>Mensagem para os usuários</label><textarea class="input" id="mMsg" rows="3" maxlength="500" placeholder="Estamos fazendo uma manutenção para melhorar o VYRON. Volta já!">' + esc(m.message || "") + "</textarea></div>" +
      '<div class="field"><label>Previsão de volta</label><select class="input" id="mMin"><option value="0">sem previsão</option><option value="15">15 min</option><option value="30" selected>30 min</option><option value="60">1 hora</option><option value="120">2 horas</option><option value="360">6 horas</option></select></div>' +
      '<div class="error-text" id="mErr"></div>' + (m.on ? '<button class="btn success" id="mOff">Desligar a manutenção</button> <button class="btn" id="mUpd">Atualizar a mensagem</button>' : '<button class="btn danger" id="mOn">Ligar a manutenção</button>') +
      '<p class="muted small" style="margin-top:12px">Dica: avise antes com um aviso (Mensagens e avisos › Avisos). Pagamentos do Mercado Pago continuam sendo recebidos durante a manutenção.</p></div>';
    const set = async on => { try { await Api.put("/api/admin/maintenance", { on, message: $("#mMsg").value.trim(), minutes: +$("#mMin").value || null }); toast(on ? "Manutenção ligada." : "Manutenção desligada — o VYRON voltou.", true); maintenance(); } catch (e) { $("#mErr").textContent = e.message; } };
    if ($("#mOn")) $("#mOn").onclick = async () => { if (await confirmBox("Ligar a manutenção", "Todo mundo (menos a equipe) vai ver a tela de manutenção e não vai conseguir usar o VYRON até você desligar.", "Ligar", true)) set(true); };
    if ($("#mOff")) $("#mOff").onclick = () => set(false);
    if ($("#mUpd")) $("#mUpd").onclick = () => set(true);
  }

  // ── v6.2: segurança do painel (verificação em duas etapas) ──
  async function security() {
    const pg = $("#pg");
    pg.innerHTML = "<h1>Segurança</h1><p class='lead'>Proteções do painel de administração.</p><p class='muted'>Carregando...</p>";
    let s; try { s = await Api.get("/api/admin/lock"); } catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "security") return;
    pg.innerHTML = "<h1>Segurança</h1><p class='lead'>Proteções do painel de administração.</p>" +
      '<div class="panel"><h2>Verificação em duas etapas ' + (s.totpEnabled ? '<span class="tag ok">ligada</span>' : '<span class="tag">desligada</span>') + "</h2>" +
      "<p class='muted'>Além da senha, o painel pede um código de 6 dígitos que muda a cada 30 segundos no app autenticador do seu celular (Google Authenticator, Microsoft Authenticator, Authy...). Mesmo que alguém descubra a sua senha, não entra no painel.</p>" +
      '<div id="tfa">' + (s.totpEnabled
        ? '<div class="toolbar"><input class="input" id="tfaOff" inputmode="numeric" maxlength="7" placeholder="código atual" style="width:150px"><button class="btn danger" id="tfaDis">Desligar</button></div>'
        : '<button class="btn primary" id="tfaSetup">Ligar a verificação em duas etapas</button>') + "</div></div>" +
      '<div class="panel"><h2>Como o painel se protege</h2><ul class="plain">' +
      "<li>🔒 Abre <b>bloqueado</b>: pede a senha" + (s.totpEnabled ? " e o código" : "") + " e fica liberado por " + s.minutes + " min sem uso, <b>só nesta sessão</b>. Use «Bloquear o painel» ao sair do computador.</li>" +
      "<li>⛔ 5 tentativas erradas bloqueiam o desbloqueio por 15 minutos.</li>" +
      "<li>🌐 Redes permitidas: " + (s.ipAllowed ? "esta rede está liberada" : "<b>esta rede não está na lista</b>") + ". Para limitar, coloque em /etc/vyron.env: <code>Security__AdminAllowedIps__0=189.40.0.0/16</code> e reinicie o serviço.</li>" +
      "<li>📜 Tudo que muda algo pelo painel fica no <a id='goAudit'>Registro</a> (guardado por 1 ano).</li>" +
      "<li>🍪 A sessão da web fica num cookie protegido (HttpOnly, Secure, SameSite=Strict): um script não consegue roubá-la.</li></ul></div>";
    $("#goAudit").onclick = () => show("audit");
    const setup = $("#tfaSetup");
    if (setup) setup.onclick = async () => {
      let r; try { r = await Api.post("/api/admin/2fa/setup"); } catch (e) { toast(e.message); return; }
      const nice = r.secret.replace(/(.{4})/g, "$1 ").trim();
      $("#tfa").innerHTML = '<ol class="steps"><li>No app autenticador do celular, toque em <b>+</b> › <b>Inserir chave de configuração</b> (ou "digitar código").</li>' +
        '<li>Conta: <b>VYRON</b> • Chave: <code class="secret">' + esc(nice) + '</code> <button class="btn sm" id="cpy">Copiar</button> • Tipo: <b>baseado em tempo</b>.</li>' +
        '<li>No celular, este link também abre o app: <a href="' + esc(r.uri) + '">adicionar ao autenticador</a>.</li>' +
        '<li>Digite o código que aparecer:</li></ol><div class="toolbar"><input class="input" id="tfaCode" inputmode="numeric" maxlength="7" placeholder="000000" style="width:150px"><button class="btn primary" id="tfaOn">Confirmar e ligar</button></div><div class="error-text" id="tfaErr"></div>';
      $("#cpy").onclick = () => { try { navigator.clipboard.writeText(r.secret); toast("Chave copiada.", true); } catch (e) {} };
      $("#tfaOn").onclick = async () => {
        try { await Api.post("/api/admin/2fa/enable", { code: $("#tfaCode").value }); toast("Verificação em duas etapas ligada.", true); security(); }
        catch (e) { $("#tfaErr").textContent = e.message; }
      };
    };
    const dis = $("#tfaDis");
    if (dis) dis.onclick = async () => {
      if (!(await confirmBox("Duas etapas", "Desligar a verificação em duas etapas do painel?", "Desligar", true))) return;
      try { await Api.post("/api/admin/2fa/disable", { code: $("#tfaOff").value }); toast("Desligada.", true); security(); } catch (e) { toast(e.message); }
    };
  }

  // ── v6.2: registro do painel ──
  async function audit() {
    const pg = $("#pg");
    pg.innerHTML = "<h1>Registro do painel</h1><p class='lead'>Quem fez o quê pelo painel de administração (últimas 300 ações).</p><p class='muted'>Carregando...</p>";
    let rows; try { rows = await Api.get("/api/admin/audit"); } catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "audit") return;
    const label = a => {
      const m = /^(POST|PUT|PATCH|DELETE) \/api\/(admin|diagnostics)\/(.*)$/.exec(a); if (!m) return a;
      const p = m[3];
      const map = [[/^users\/\d+\/disabled$/, "Ativou/desativou conta"], [/^users\/\d+\/admin$/, "Mudou administrador"], [/^users\/\d+\/logout$/, "Encerrou sessões de alguém"],
        [/^users\/\d+\/reset-password$/, "Gerou senha temporária"], [/^users\/\d+\/email$/, "Corrigiu e-mail"], [/^users\/\d+\/premium$/, "Deu/tirou dias de Premium"],
        [/^servers\/\d+$/, "Excluiu servidor"], [/^plans$/, "Salvou os planos"], [/^settings$/, "Salvou as configurações"], [/^lock$/, "Bloqueou o painel"], [/^errors/, "Apagou relatórios de erro"]];
      for (const [rx, t] of map) if (rx.test(p)) return t + " (" + p + ")";
      return a;
    };
    pg.innerHTML = "<h1>Registro do painel</h1><p class='lead'>Quem fez o quê pelo painel de administração (últimas 300 ações). Guardado por 1 ano.</p>" +
      '<div class="panel"><div class="scroll-x"><table class="grid"><thead><tr><th>Quando</th><th>Administrador</th><th>Ação</th><th>Detalhes</th><th>Rede</th></tr></thead><tbody>' +
      (rows.length ? rows.map(r => "<tr><td>" + esc(fmtDate(r.at, true)) + "</td><td>" + esc(r.admin) + "</td><td>" + esc(label(r.action)) + "</td><td class='muted small'>" + esc(r.detail) + "</td><td class='muted small'>" + esc(r.ipPrefix) + "</td></tr>").join("")
        : '<tr><td colspan="5" class="muted">Nada registrado ainda.</td></tr>') + "</tbody></table></div></div>";
  }

  function show(p) {
    page = p; location.hash = p;
    $$("[data-page]").forEach(b => b.classList.toggle("active", b.dataset.page === p));
    clearTimeout(usageTimer);
    clearTimeout(fbTimer);
    clearTimeout(onlineTimer);
    ({ overview, users, online, servers, errors, plans, pearls, steam, emails, usage, calls, perf, games, settings, moderation, security, audit, messages, maintenance, feedback, sounds })[p]();
  }

  // ── v7.81: 🟢 Online agora — em que app cada pessoa está e o que transmite na voz ──
  async function online() {
    const pg = $("#pg");
    const head = "<h1>Online agora</h1><p class='lead'>Quem está conectado, em qual app (Windows, web, Android) e, em chamada, o que está transmitindo: só áudio, tela ou câmera. Atualiza sozinho a cada 10 s. Só a situação de agora — nada do conteúdo do áudio ou da tela.</p>";
    if (!$("#onList", pg)) pg.innerHTML = head + "<p class='muted'>Carregando...</p>";
    let d;
    try { d = await Api.get("/api/admin/online"); } catch (e) { pg.innerHTML = head + '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "online") return;
    const PL = { windows: "🖥️ Windows", web: "🌐 Web", "web-celular": "📱 Web no celular", android: "🤖 Android", app: "💻 App (outro sistema)" };
    const ver = v => (v || "").replace(/-web$/i, "");
    const dur = t => { if (!t) return ""; const s = Math.max(0, (Date.now() - new Date(t)) / 1000); return s < 60 ? Math.round(s) + " s" : s < 3600 ? Math.round(s / 60) + " min" : Math.floor(s / 3600) + " h " + Math.round((s % 3600) / 60) + " min"; };
    const pill = (t, cls) => '<span class="pill' + (cls ? " " + cls : "") + '">' + t + "</span>";
    const what = c => {
      const m = c.media, out = [];
      const screen = m ? m.screen : c.streaming, cam = m ? m.camera : c.video;
      const micOff = c.deafened || c.serverMuted || c.serverDeafened || c.muted || (m && (!m.mic || m.micMuted));
      if (screen) out.push(pill("🖥️ tela" + (m && m.screenAudio ? " + som" : ""), "live"));
      if (cam) out.push(pill("📷 câmera", "live"));
      out.push(micOff ? pill(c.deafened || c.serverDeafened ? "🔇 ensurdecido" : "🎙️ mudo", "off") : pill("🎤 áudio", "ok"));
      if (!screen && !cam) out.push("<span class='muted small'>só áudio</span>");
      if (c.serverMuted || c.serverDeafened) out.push("<span class='muted small'>(pelo moderador)</span>");
      if (c.hot) out.push(pill("🔥 PC no limite", "off"));
      if (!m) out.push("<span class='muted small' title='O servidor de voz não mostrou essa pessoa agora (pode estar conectando, ou é uma sala no Tencent). Vale o que o app informou.'>conforme o app</span>");
      return out.join(" ");
    };
    const rows = d.users.filter(u => {
      if (onlineFilter === "call" && !u.call) return false;
      if (onlineFilter && onlineFilter !== "call" && !u.apps.some(a => a.platform === onlineFilter)) return false;
      if (onlineQ && !(u.username + " " + u.displayName).toLowerCase().includes(onlineQ)) return false;
      return true;
    });
    const card = (n, t, f) => '<button class="btn sm' + (onlineFilter === f ? " primary" : "") + '" data-of="' + f + '">' + t + " <b>" + num(n) + "</b></button>";
    const scroll = $("#onList", pg) ? $("#onList", pg).scrollTop : 0;
    pg.innerHTML = head +
      '<div class="toolbar">' + card(d.total, "Todos", "") + card(d.inCall, "📞 Em chamada", "call") + card(d.windows, PL.windows, "windows") + card(d.web, PL.web, "web") +
      card(d.webMobile, PL["web-celular"], "web-celular") + card(d.android, PL.android, "android") + (d.other ? card(d.other, PL.app, "app") : "") +
      '<input class="input sm" id="onQ" placeholder="Buscar pessoa" value="' + esc(onlineQ) + '" style="max-width:200px"></div>' +
      (d.mediaOk ? "" : "<p class='muted small'>O servidor de voz não respondeu agora: o que cada um transmite vem do que o app informou.</p>") +
      '<div class="panel"><div class="scroll-x" id="onList"><table class="grid"><thead><tr><th>Pessoa</th><th>App</th><th>Chamada</th><th>Transmitindo</th></tr></thead><tbody>' +
      (rows.length ? rows.map(u => "<tr><td><div style='display:flex;gap:8px;align-items:center'>" + avatar(u.userId, u.displayName, u.avatarUrl) + "<div><b>" + esc(u.displayName) + "</b><div class='muted small'>@" + esc(u.username) + "</div></div></div></td>" +
        "<td>" + (u.apps.length ? u.apps.map(a => esc(PL[a.platform] || a.platform || "?") + (ver(a.version) ? " <span class='muted small'>v" + esc(ver(a.version)) + "</span>" : "") + (a.connections > 1 ? " <span class='muted small'>×" + a.connections + "</span>" : "") +
          "<div class='muted small'>há " + esc(dur(a.since)) + "</div>").join("") : "<span class='muted small'>sem conexão em tempo real</span>") + "</td>" +
        "<td>" + (u.call ? (u.call.kind === "dm" ? "📞 Chamada direta" : "🔊 " + esc(u.call.channelName) + "<div class='muted small'>" + esc(u.call.serverName) + "</div>") +
          (u.call.since ? "<div class='muted small'>há " + esc(dur(u.call.since)) + (u.call.media && u.call.media.node ? " · VPS " + esc(u.call.media.node) : "") + "</div>" : "") : "<span class='muted'>—</span>") + "</td>" +
        "<td>" + (u.call ? what(u.call) : "<span class='muted'>—</span>") + "</td></tr>").join("")
        : '<tr><td colspan="4" class="muted">Ninguém' + (onlineFilter || onlineQ ? " com esse filtro" : " online agora") + ".</td></tr>") +
      "</tbody></table></div>" + (d.more ? "<p class='muted small'>E mais " + num(d.more) + " pessoas (a lista mostra as primeiras 1000).</p>" : "") + "</div>";
    $("#onList", pg).scrollTop = scroll;
    $$("[data-of]", pg).forEach(b => b.onclick = () => { onlineFilter = b.dataset.of; online(); });
    const q = $("#onQ", pg); let qt = 0;
    q.oninput = () => { clearTimeout(qt); qt = setTimeout(() => { onlineQ = q.value.trim().toLowerCase(); online().then(() => { const n = $("#onQ"); if (n) { n.focus(); n.setSelectionRange(n.value.length, n.value.length); } }); }, 300); };
    clearTimeout(onlineTimer);
    onlineTimer = setTimeout(() => { if (page === "online" && !(document.activeElement && document.activeElement.id === "onQ")) online(); else if (page === "online") onlineTimer = setTimeout(online, 10000); }, 10000);
  }

  // ── v6.22: sons do VYRON (app e web) ─────────────────────
  let sndAudio = null;
  function sndPlay(url) { try { if (sndAudio) sndAudio.pause(); sndAudio = new Audio(url); sndAudio.play().catch(() => toast("O navegador não tocou o som.")); } catch (e) {} }
  async function sounds() {
    const pg = $("#pg");
    pg.innerHTML = "<h1>Sons</h1><p class='lead'>O som de cada evento no app para Windows e na versão web. Ouça, escolha e salve: vale para todo mundo na hora.</p><p class='muted'>Carregando...</p>";
    let d;
    try { d = await Api.get("/api/admin/sounds"); } catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "sounds") return;
    const lib = d.library, byId = new Map(lib.map(x => [x.id, x]));
    const opt = (cur) => '<option value=""' + (cur === "" ? " selected" : "") + ">— Sem som —</option>" +
      '<optgroup label="Sons do VYRON">' + lib.filter(x => x.builtin).map(x => '<option value="' + esc(x.id) + '"' + (x.id === cur ? " selected" : "") + ">" + esc(x.name) + "</option>").join("") + "</optgroup>" +
      (lib.some(x => !x.builtin) ? '<optgroup label="Enviados pela equipe">' + lib.filter(x => !x.builtin).map(x => '<option value="' + esc(x.id) + '"' + (x.id === cur ? " selected" : "") + ">" + esc(x.name) + "</option>").join("") + "</optgroup>" : "");
    pg.innerHTML = "<h1>Sons</h1><p class='lead'>O som de cada evento no app para Windows e na versão web. Ouça, escolha e salve: vale para todo mundo na hora.</p>" +
      '<div class="panel"><h2>Eventos</h2><div class="scroll-x"><table class="grid snd"><thead><tr><th>Evento</th><th>Som</th><th></th></tr></thead><tbody>' +
      d.events.map(ev => '<tr data-slot="' + esc(ev.key) + '"><td><b>' + esc(ev.label) + "</b>" + (ev.loop ? ' <span class="pill">repete</span>' : "") + '<div class="muted small">' + esc(ev.hint) + "</div></td>" +
        '<td><select class="input">' + opt(d.slots[ev.key] ?? ev.default) + '</select></td><td><button class="btn sm" data-play>▶ Ouvir</button></td></tr>').join("") +
      '</tbody></table></div><div class="error-text" id="sndErr"></div><button class="btn primary" id="sndSave">Salvar escolhas</button></div>' +
      '<div class="panel"><h2>Biblioteca</h2><p class="muted">Os sons do VYRON são gerados pelo próprio servidor. Envie os seus em <b>MP3 ou WAV, até ' + Math.round(d.maxBytes / 1024) + ' KB</b> (curtos; para os que repetem, deixe um silêncio no fim).</p>' +
      '<div class="snd-up"><input class="input" id="sndName" maxlength="40" placeholder="Nome do som"><input type="file" id="sndFile" accept=".mp3,.wav,audio/mpeg,audio/wav"><button class="btn primary" id="sndUp">Enviar som</button></div>' +
      '<div class="scroll-x"><table class="grid"><thead><tr><th>Som</th><th>Tipo</th><th></th></tr></thead><tbody>' +
      lib.map(x => '<tr data-id="' + esc(x.id) + '"><td>' + (x.builtin ? esc(x.name) : '<input class="input sm" value="' + esc(x.name) + '" maxlength="40" data-name>') + "</td><td class='muted small'>" + (x.builtin ? "VYRON" : esc(x.ext.toUpperCase()) + " • " + Math.max(1, Math.round(x.size / 1024)) + " KB") +
        '</td><td class="nowrap"><button class="btn sm" data-play>▶</button>' + (x.builtin ? "" : ' <button class="btn sm" data-ren>Salvar nome</button> <button class="btn sm danger" data-del>Apagar</button>') + "</td></tr>").join("") +
      "</tbody></table></div></div>";
    $$("tr[data-slot] [data-play]", pg).forEach(b => b.onclick = () => { const v = b.closest("tr").querySelector("select").value; if (!v) { toast("Sem som escolhido."); return; } const x = byId.get(v); if (x) sndPlay(x.url); });
    $$("tr[data-id] [data-play]", pg).forEach(b => b.onclick = () => { const x = byId.get(b.closest("tr").dataset.id); if (x) sndPlay(x.url); });
    $("#sndSave", pg).onclick = async () => {
      const slots = {}; $$("tr[data-slot]", pg).forEach(r => slots[r.dataset.slot] = r.querySelector("select").value);
      try { await Api.put("/api/admin/sounds/slots", { slots }); toast("Sons salvos: o app e a web já usam os novos.", true); } catch (e) { $("#sndErr", pg).textContent = e.message; }
    };
    $("#sndUp", pg).onclick = async () => {
      const f = $("#sndFile", pg).files[0]; if (!f) { toast("Escolha um arquivo MP3 ou WAV."); return; }
      if (f.size > d.maxBytes) { toast("O som precisa ter até " + Math.round(d.maxBytes / 1024) + " KB."); return; }
      const form = new FormData(); form.append("file", f, f.name); form.append("name", $("#sndName", pg).value.trim());
      try { await Api.upload("/api/admin/sounds", form); toast("Som enviado.", true); sounds(); } catch (e) { toast(e.message); }
    };
    $$("[data-ren]", pg).forEach(b => b.onclick = async () => { const r = b.closest("tr"); try { await Api.patch("/api/admin/sounds/" + r.dataset.id, { name: r.querySelector("[data-name]").value.trim() }); toast("Nome salvo.", true); sounds(); } catch (e) { toast(e.message); } });
    $$("[data-del]", pg).forEach(b => b.onclick = async () => { const r = b.closest("tr"); if (!confirm("Apagar este som? Os eventos que usam voltam para o som padrão.")) return; try { await Api.del("/api/admin/sounds/" + r.dataset.id); toast("Som apagado.", true); sounds(); } catch (e) { toast(e.message); } });
  }

  // ── v6.0: planos ───────────────────────────────────────────
  const brl = v => (+v || 0).toLocaleString("pt-BR", { style: "currency", currency: "BRL" });

  // ── v7.12: controle da loja — preço de cada item, à venda ou não, destaque, novo e promoção geral ──
  const SLOT_PT = { frame: "Moldura", banner: "Banner", name: "Nome", pet: "Mascote", badge: "Selo", entry: "Entrada", bubble: "Bolha" };
  const RAR_PT = { comum: "Comum", raro: "Raro", epico: "Épico", lendario: "Lendário", unico: "Único" };
  async function shopAdmin() {
    const box = $("#shopAdm"); if (!box) return;
    let d;
    try { d = await Api.get("/api/admin/shop"); } catch (e) { box.innerHTML = '<h2>🛒 Loja</h2><p class="error-text">' + esc(e.message) + "</p>"; return; }
    const s = d.settings, f = { q: "", slot: "", only: "" };
    const until = s.saleUntil ? new Date(s.saleUntil) : null;
    const local = dt => { const p = n => String(n).padStart(2, "0"); return dt.getFullYear() + "-" + p(dt.getMonth() + 1) + "-" + p(dt.getDate()) + "T" + p(dt.getHours()) + ":" + p(dt.getMinutes()); };
    box.innerHTML = '<h2>🛒 Loja: itens, preços e promoção</h2>' +
      '<p class="muted small">Mude o preço, tire ou coloque à venda, marque ⭐ destaque (aparece primeiro, com selo) ou ✨ novo. Itens únicos nunca vão à venda. As edições limitadas mantêm o número de cópias. Vale na hora para todo mundo.</p>' +
      '<div class="form-grid"><div class="field"><label>Promoção em toda a loja</label><div class="unit"><input class="input" type="number" min="0" max="90" id="shSale" value="' + (s.salePercent || 0) + '"><span>% de desconto</span></div></div>' +
      '<div class="field"><label>Termina em (vazio = até desligar)</label><input class="input" type="datetime-local" id="shUntil" value="' + (until ? local(until) : "") + '"></div>' +
      '<div class="field"><label>Nome da promoção</label><input class="input" id="shTitle" maxlength="60" placeholder="Semana do Carnaval" value="' + esc(s.saleTitle || "") + '"></div></div>' +
      (d.saleNow ? '<div class="banner good">Promoção valendo agora: ' + d.saleNow + "% de desconto.</div>" : "") +
      '<div class="form-grid" style="margin-top:8px"><div class="field"><label>Buscar</label><input class="input" id="shQ" placeholder="nome ou id"></div>' +
      '<div class="field"><label>Espaço</label><select class="input" id="shSlot"><option value="">Todos</option>' + Object.keys(SLOT_PT).map(k => '<option value="' + k + '">' + SLOT_PT[k] + "</option>").join("") + "</select></div>" +
      '<div class="field"><label>Mostrar</label><select class="input" id="shOnly"><option value="">Todos</option><option value="sale">À venda</option><option value="off">Fora da loja</option><option value="custom">Mudados por você</option><option value="limited">Edição limitada</option></select></div></div>' +
      '<div style="overflow:auto"><table class="grid" id="shTbl"><thead><tr><th>Item</th><th>Espaço</th><th>Raridade</th><th>Preço (pérolas)</th><th>À venda</th><th>⭐</th><th>✨</th><th>Com quem</th><th>Vendas 30 dias</th></tr></thead><tbody></tbody></table></div>' +
      '<div class="error-text" id="shErr"></div><div style="display:flex;gap:8px;margin-top:10px"><button class="btn primary" id="shSave">Salvar a loja</button><button class="btn" id="shReset">Voltar tudo ao padrão</button></div>';
    const state = new Map(d.items.map(i => [i.id, { price: i.price, shop: i.shop, featured: i.featured, isNew: i.isNew }]));
    const paint = () => {
      const q = f.q.toLowerCase();
      const rows = d.items.filter(i => (!f.slot || i.slot === f.slot) && (!q || i.name.toLowerCase().includes(q) || i.id.includes(q)) &&
        (!f.only || (f.only === "sale" ? state.get(i.id).shop : f.only === "off" ? !state.get(i.id).shop : f.only === "custom" ? i.custom : i.limited)));
      $("#shTbl tbody").innerHTML = rows.map(i => { const st = state.get(i.id);
        return '<tr data-id="' + esc(i.id) + '"><td><b>' + esc(i.name) + '</b><div class="muted small">' + esc(i.id) + (i.tag ? " · " + esc(i.tag) : "") + (i.limited ? " · " + i.maxCopies + " cópias" : "") + "</div></td><td>" + esc(SLOT_PT[i.slot] || i.slot) + "</td><td>" + esc(RAR_PT[i.rarity] || i.rarity) + "</td>" +
          '<td><input class="input" type="number" min="1" style="width:110px" data-k="price" value="' + (st.price || 0) + '"' + (i.unique ? " disabled" : "") + '>' + (st.price !== i.defaultPrice && !i.unique ? '<div class="muted small">padrão ' + num(i.defaultPrice) + "</div>" : "") + "</td>" +
          '<td><input type="checkbox" data-k="shop"' + (st.shop ? " checked" : "") + (i.unique ? " disabled title=\"Item único: só a equipe entrega\"" : "") + "></td>" +
          '<td><input type="checkbox" data-k="featured"' + (st.featured ? " checked" : "") + '></td><td><input type="checkbox" data-k="isNew"' + (st.isNew ? " checked" : "") + "></td>" +
          "<td>" + num(i.owned) + "</td><td>" + num(i.sales30) + (i.pearls30 ? '<div class="muted small">' + num(i.pearls30) + " pérolas</div>" : "") + "</td></tr>"; }).join("") || '<tr><td colspan="9" class="muted">Nenhum item.</td></tr>';
      $$("#shTbl [data-k]").forEach(inp => inp.onchange = () => { const st = state.get(inp.closest("tr").dataset.id); const k = inp.dataset.k; st[k] = inp.type === "checkbox" ? inp.checked : Math.max(1, +inp.value || 1); });
    };
    $("#shQ").oninput = e => { f.q = e.target.value.trim(); paint(); };
    $("#shSlot").onchange = e => { f.slot = e.target.value; paint(); };
    $("#shOnly").onchange = e => { f.only = e.target.value; paint(); };
    paint();
    const save = async items => {
      const u = $("#shUntil").value;
      try {
        const r = await Api.put("/api/admin/shop", { salePercent: +$("#shSale").value || 0, saleUntil: u ? new Date(u).toISOString() : null, saleTitle: $("#shTitle").value.trim(), items });
        toast("Loja salva (" + r.items + " itens com regra própria" + (r.saleNow ? ", promoção de " + r.saleNow + "% valendo" : "") + ").", true); shopAdmin();
      } catch (ex) { $("#shErr").textContent = ex.message; }
    };
    $("#shSave").onclick = () => save(d.items.map(i => { const st = state.get(i.id); return { id: i.id, price: st.price, shop: st.shop, featured: st.featured, new: st.isNew }; }));
    $("#shReset").onclick = async () => { if (!(await confirmBox("Loja", "Voltar todos os itens ao preço e à situação padrão (e tirar destaques)? A promoção continua como estiver nos campos acima.", "Voltar ao padrão"))) return; save([]); };
  }

  // ── v7.04: pérolas (ganhos por atividade, pacotes à venda) e entrega de itens (inclusive os únicos) ──
  // ── v7.16: e-mails — conferir os cadastrados (domínio que não recebe, digitação, descartável) e a confirmação ──
  const em = { filter: "problem", q: "", skip: 0 };
  async function emails() {
    const pg = $("#pg");
    const head = "<h1>E-mails</h1><p class='lead'>Confira os e-mails das contas: os que não recebem e-mail (domínio não existe), com erro de digitação (gmial.com), descartáveis e os que ainda não foram confirmados pelo link.</p>";
    pg.innerHTML = head + "<p class='muted'>Carregando...</p>";
    let d;
    try { d = await Api.get("/api/admin/emails?filter=" + em.filter + "&q=" + encodeURIComponent(em.q) + "&skip=" + em.skip); } catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "emails") return;
    const s = d.stats, st = d.settings;
    const pct = (a, b) => b ? Math.round(a * 100 / b) + "%" : "—";
    const F = [["problem", "Com problema (" + num(s.problems) + ")"], ["unconfirmed", "Não confirmados (" + num(s.withEmail - s.confirmed) + ")"], ["noemail", "Sem e-mail (" + num(s.noEmail) + ")"], ["all", "Todos"]];
    pg.innerHTML = head +
      '<div class="cards"><div class="stat"><div class="k">Contas</div><div class="v">' + num(s.total) + '</div></div><div class="stat good"><div class="k">E-mail confirmado</div><div class="v">' + num(s.confirmed) + " <small>" + pct(s.confirmed, s.withEmail) + "</small></div></div>" +
      '<div class="stat ' + (s.problems ? "bad" : "good") + '"><div class="k">Com problema</div><div class="v">' + num(s.problems) + '</div></div><div class="stat"><div class="k">Cadastros na semana (confirmados)</div><div class="v">' + num(s.newWeek) + " <small>(" + num(s.newWeekConfirmed) + ")</small></div></div>" +
      '<div class="stat ' + (d.mailConfigured ? "good" : "bad") + '"><div class="k">Envio de e-mail</div><div class="v">' + (d.mailConfigured ? "Ligado" : "Falta Mail__From") + "</div></div></div>" +
      '<div class="panel"><h2>Regras no cadastro</h2><form id="emf">' +
      '<label class="check"><input type="checkbox" name="checkDomain"' + (st.checkDomain ? " checked" : "") + "> Recusar domínio que não recebe e-mail (confere o DNS/MX na hora)</label>" +
      '<label class="check"><input type="checkbox" name="blockDisposable"' + (st.blockDisposable ? " checked" : "") + "> Recusar e-mails descartáveis (mailinator, 10minutemail, yopmail...)</label>" +
      '<label class="check"><input type="checkbox" name="sendConfirmation"' + (st.sendConfirmation ? " checked" : "") + "> Mandar o link “confirme o seu e-mail” (no cadastro e ao trocar o e-mail)</label>" +
      '<p class="muted small">Erros de digitação nos provedores comuns (gmial.com, hotmial.com, gmail.com.br, .con) são sempre recusados com a sugestão do certo. Quem não confirma vê uma faixa pedindo para confirmar; a conta continua funcionando.</p>' +
      '<button class="btn primary" type="submit">Salvar regras</button> <button class="btn" type="button" id="emScan">🔎 Conferir todos os e-mails agora</button> <span class="muted small" id="emScanOut"></span></form></div>' +
      '<div class="panel"><div class="toolbar">' + F.map(([k, t]) => '<button class="btn sm' + (em.filter === k ? " primary" : "") + '" data-emf="' + k + '">' + esc(t) + "</button>").join(" ") +
      '<input class="input" id="emQ" placeholder="buscar usuário ou e-mail" value="' + esc(em.q) + '" style="max-width:260px;margin-left:auto"></div>' +
      '<table class="grid"><tr><th>Usuário</th><th>E-mail</th><th>Situação</th><th>Criada</th><th>Último acesso</th><th></th></tr>' +
      (d.rows.map(r => "<tr><td>@" + esc(r.username) + "</td><td>" + esc(r.email || "—") + "</td><td>" +
        (r.issue ? '<span class="pill bad">⚠ ' + esc(r.issueLabel) + "</span>" : r.confirmed ? '<span class="pill good">✓ confirmado</span>' : r.email ? '<span class="pill">não confirmado</span>' : '<span class="pill">sem e-mail</span>') + "</td><td>" +
        esc(new Date(r.createdAt).toLocaleDateString("pt-BR")) + "</td><td>" + (r.lastLoginAt ? esc(new Date(r.lastLoginAt).toLocaleDateString("pt-BR")) : "—") + "</td><td>" +
        (r.email && !r.confirmed ? '<button class="btn sm" data-emr="' + r.id + '">Mandar link</button> ' : "") + (r.issue ? '<button class="btn sm" data-emok="' + r.id + '">Está certo</button>' : "") + "</td></tr>").join("") || '<tr><td colspan="6" class="muted">Nenhuma conta aqui.</td></tr>') +
      "</table>" + (d.count > em.skip + 50 || em.skip ? '<div class="toolbar">' + (em.skip ? '<button class="btn sm" id="emPrev">‹ Anteriores</button>' : "") + '<span class="muted small">' + num(em.skip + 1) + "–" + num(Math.min(d.count, em.skip + 50)) + " de " + num(d.count) + "</span>" + (d.count > em.skip + 50 ? '<button class="btn sm" id="emNext">Próximos ›</button>' : "") + "</div>" : "") +
      '<p class="muted small">Contas com e-mail errado: a pessoa vê uma faixa “Corrija o seu e-mail” ao entrar. Se for conta falsa/robô, desative em 👤 Usuários.</p></div>';
    $$("[data-emf]").forEach(b => b.onclick = () => { em.filter = b.dataset.emf; em.skip = 0; emails(); });
    let qt; $("#emQ").oninput = e => { clearTimeout(qt); qt = setTimeout(() => { em.q = e.target.value.trim(); em.skip = 0; emails(); }, 400); };
    if ($("#emPrev")) $("#emPrev").onclick = () => { em.skip = Math.max(0, em.skip - 50); emails(); };
    if ($("#emNext")) $("#emNext").onclick = () => { em.skip += 50; emails(); };
    $$("[data-emr]").forEach(b => b.onclick = async () => { try { await Api.post("/api/admin/emails/" + b.dataset.emr + "/resend"); toast("Link de confirmação enviado.", true); } catch (e) { toast(e.message); } });
    $$("[data-emok]").forEach(b => b.onclick = async () => { try { await Api.post("/api/admin/emails/" + b.dataset.emok + "/ok"); toast("Marcado como certo.", true); emails(); } catch (e) { toast(e.message); } });
    $("#emf").onsubmit = async e => {
      e.preventDefault(); const f = e.target;
      try { await Api.put("/api/admin/emails/settings", { checkDomain: f.elements.checkDomain.checked, blockDisposable: f.elements.blockDisposable.checked, sendConfirmation: f.elements.sendConfirmation.checked }); toast("Regras salvas.", true); } catch (ex) { toast(ex.message); }
    };
    $("#emScan").onclick = async () => {
      const b = $("#emScan"); b.disabled = true; $("#emScanOut").textContent = "Conferindo (pode levar um minuto)...";
      try { const r = await Api.post("/api/admin/emails/scan"); toast("Conferidos " + num(r.checkedCount) + " e-mails (" + num(r.domains) + " domínios): " + num(r.problems) + " com problema.", true); em.filter = "problem"; em.skip = 0; emails(); }
      catch (e) { $("#emScanOut").textContent = e.message; b.disabled = false; }
    };
  }

  // ── v7.15: Steam (fase 1) — ligar/desligar; a chave fica só no servidor (Steam__ApiKey no /etc/vyron.env) ──
  async function steam() {
    const pg = $("#pg");
    const head = "<h1>Steam</h1><p class='lead'>As pessoas conectam a conta da Steam (entrando pelo site da Steam) e mostram no perfil o nível, os jogos mais jogados, as horas e as conquistas. Cada pessoa escolhe o que aparece; desconectar apaga tudo.</p>";
    pg.innerHTML = head + "<p class='muted'>Carregando...</p>";
    let d;
    try { d = await Api.get("/api/admin/steam"); } catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "steam") return;
    const s = d.settings;
    pg.innerHTML = head +
      '<div class="cards"><div class="stat ' + (d.active ? "good" : "bad") + '"><div class="k">Situação</div><div class="v">' + (d.active ? "Ligada" : s.enabled ? "Falta a chave" : "Desligada") + "</div></div>" +
      '<div class="stat ' + (d.hasKey ? "good" : "bad") + '"><div class="k">Chave da Steam Web API</div><div class="v">' + (d.hasKey ? "Configurada" : "Falta") + "</div></div>" +
      '<div class="stat"><div class="k">Contas conectadas</div><div class="v">' + num(d.linked) + '</div></div><div class="stat"><div class="k">Atualizadas em 24 h</div><div class="v">' + num(d.updated24h) + "</div></div>" +
      '<div class="stat"><div class="k">Perfis privados</div><div class="v">' + num(d.privateProfiles) + '</div></div><div class="stat"><div class="k">Pedidos à Steam hoje</div><div class="v">' + num(d.callsToday) + " / " + num(s.dailyCallCap) + "</div></div></div>" +
      (d.lastError ? '<p class="error-text">Último problema com a Steam: ' + esc(d.lastError) + "</p>" : "") +
      (!d.hasKey ? '<div class="panel"><h2>Como configurar a chave</h2><ol class="muted" style="line-height:1.8"><li>Entre em <b>steamcommunity.com/dev/apikey</b> com uma conta da Steam (domínio: <b>vyronbr.com.br</b>).</li>' +
        "<li>Na VPS do app, coloque no <code>/etc/vyron.env</code>: <code>Steam__ApiKey=SUA_CHAVE</code> (e, se ainda não tiver, <code>App__PublicUrl=https://vyronbr.com.br</code>).</li>" +
        "<li>Reinicie: <code>systemctl restart vyron</code>. A chave nunca vai para o app nem para a página.</li></ol></div>" : "") +
      (!d.publicUrl ? '<p class="muted small">Recomendado: <code>App__PublicUrl=https://vyronbr.com.br</code> no /etc/vyron.env (o endereço de volta da Steam não depende do cabeçalho do pedido).</p>' : "") +
      '<form id="stf"><div class="panel"><h2>Integração</h2><label class="check"><input type="checkbox" name="enabled"' + (s.enabled ? " checked" : "") + "> Steam ligada (\"Conectar a Steam\" nas configurações e o cartão Steam no perfil)</label>" +
      '<div class="form-grid" style="margin-top:12px"><div class="field"><label>Ler os dados de novo a cada</label><div class="unit"><input class="input" type="number" min="1" max="48" name="refreshHours" value="' + s.refreshHours + '"><span>horas</span></div></div>' +
      '<div class="field"><label>Limite de pedidos à Steam por dia (a Steam permite 100.000)</label><input class="input" type="number" min="100" max="100000" name="dailyCallCap" value="' + s.dailyCallCap + '"></div></div>' +
      '<p class="muted small">Desligada: ninguém vê nada da Steam e ninguém conecta (os dados de quem já conectou ficam guardados até a pessoa desconectar ou excluir a conta).</p></div>' +
      // v7.16: fases 2, 3 e 4 — cada uma liga/desliga
      '<div class="panel"><h2>Fase 2 — Quem joga o quê</h2><label class="check"><input type="checkbox" name="finder"' + (s.finder ? " checked" : "") + "> Em cada servidor, “🎮 Jogos e ranking › Quem joga o quê”: os jogos das pessoas e quem está jogando agora, com o botão Chamar</label></div>" +
      '<div class="panel"><h2>Fase 3 — Ranking dos servidores (temporada do mês)</h2><label class="check"><input type="checkbox" name="ranking"' + (s.ranking ? " checked" : "") + "> Ranking ligado (o dono de cada servidor também pode desligar no servidor dele)</label>" +
      '<div class="form-grid" style="margin-top:12px"><div class="field"><label>Mínimo de pessoas pontuando para ter prêmio</label><input class="input" type="number" min="2" max="1000" name="rankingMinPlayers" value="' + s.rankingMinPlayers + '"></div>' +
      '<div class="field"><label>🥇 1º lugar</label><div class="unit"><input class="input" type="number" min="0" name="prize1" value="' + s.prize1 + '"><span>pérolas</span></div></div>' +
      '<div class="field"><label>🥈 2º lugar</label><div class="unit"><input class="input" type="number" min="0" name="prize2" value="' + s.prize2 + '"><span>pérolas</span></div></div>' +
      '<div class="field"><label>🥉 3º lugar</label><div class="unit"><input class="input" type="number" min="0" name="prize3" value="' + s.prize3 + '"><span>pérolas</span></div></div></div>' +
      '<p class="muted small">Pontos: 1 por hora jogada na temporada (até 6 h por dia) + conquistas da temporada (comum 10 · rara 40 · muito rara 120). No fim do mês o pódio vira selo no perfil e as pérolas caem sozinhas. Cada pessoa ganha prêmio de no máximo 1 servidor por temporada (o melhor lugar) — servidor pequeno criado só para ganhar não leva nada abaixo do mínimo.</p></div>' +
      '<div class="panel"><h2>Fase 4 — Desafios da semana</h2><label class="check"><input type="checkbox" name="challenges"' + (s.challenges ? " checked" : "") + "> Desafios da semana (3 por semana, trocam toda segunda)</label>" +
      '<div class="form-grid" style="margin-top:12px"><div class="field"><label>Máximo por pessoa por semana</label><div class="unit"><input class="input" type="number" min="0" max="10000" name="challengeWeeklyCap" value="' + s.challengeWeeklyCap + '"><span>pérolas</span></div></div></div></div>' +
      '<div class="error-text" id="stErr"></div><button class="btn primary" type="submit">Salvar</button></form>';
    $("#stf").onsubmit = async e => {
      e.preventDefault(); const f = e.target;
      const g = n => f.elements[n];
      const body = { enabled: g("enabled").checked, refreshHours: +g("refreshHours").value || 3, dailyCallCap: +g("dailyCallCap").value || 90000,
        finder: g("finder").checked, ranking: g("ranking").checked, rankingMinPlayers: +g("rankingMinPlayers").value || 10, prize1: +g("prize1").value || 0, prize2: +g("prize2").value || 0, prize3: +g("prize3").value || 0,
        challenges: g("challenges").checked, challengeWeeklyCap: +g("challengeWeeklyCap").value || 0 };
      try { const r = await Api.put("/api/admin/steam", body); toast(r.active ? "Steam ligada." : body.enabled ? "Salvo — falta a chave da Steam no servidor." : "Steam desligada.", true); steam(); } catch (ex) { $("#stErr").textContent = ex.message; }
    };
  }

  async function pearls() {
    const pg = $("#pg");
    const head = "<h1>Pérolas e itens</h1><p class='lead'>Arsenal Abissal: as pessoas ganham pérolas usando o VYRON e trocam por molduras, banners, efeitos no nome, mascotes e mais. Itens únicos (1 de 1) só a equipe entrega — não se compram.</p>";
    pg.innerHTML = head + "<p class='muted'>Carregando...</p>";
    let d;
    try { d = await Api.get("/api/admin/pearls"); } catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "pearls") return;
    const s = d.settings, cnt = new Map((d.owned || []).map(x => [x.itemId, x.n]));
    const ck = (name, v, txt) => '<label class="check"><input type="checkbox" name="' + name + '"' + (v ? " checked" : "") + "> " + esc(txt) + "</label>";
    const nf = (name, v, label, unit) => '<div class="field"><label>' + esc(label) + '</label><div class="unit"><input class="input" type="number" min="0" step="1" name="' + name + '" value="' + (+v || 0) + '">' + (unit ? "<span>" + esc(unit) + "</span>" : "") + "</div></div>";
    const packs = (s.packs || []).map((p, i) => '<tr><td><input class="input" name="pk' + i + '.id" value="' + esc(p.id) + '" maxlength="20"></td><td><input class="input" type="number" min="1" name="pk' + i + '.pearls" value="' + p.pearls + '"></td><td><input class="input" type="number" min="0.5" step="0.01" name="pk' + i + '.price" value="' + p.price + '"></td></tr>').join("");
    pg.innerHTML = head +
      '<div class="cards"><div class="stat"><div class="k">Pérolas com as pessoas</div><div class="v">' + num(d.totalPearls) + '</div></div><div class="stat"><div class="k">Itens entregues/comprados</div><div class="v">' + num([...cnt.values()].reduce((a, b) => a + b, 0)) + "</div></div>" +
      '<div class="stat ' + (d.mercadoPago ? "good" : "bad") + '"><div class="k">Mercado Pago</div><div class="v">' + (d.mercadoPago ? "Ligado" : "Falta") + "</div></div></div>" +
      '<form id="pef"><div class="panel"><h2>Ganhar pérolas</h2>' + ck("enabled", s.enabled, "Pérolas e Arsenal ligados") +
      '<div class="form-grid" style="margin-top:12px">' + nf("dailyLogin", s.dailyLogin, "Entrada do dia", "pérolas") + nf("voicePer10Min", s.voicePer10Min, "A cada 10 min em sala de voz (com 2+ pessoas, sem ensurdecer)", "pérolas") +
      nf("voiceDailyCap", s.voiceDailyCap, "Limite por dia (voz)", "pérolas") + nf("messageReward", s.messageReward, "Por mensagem (no máximo 1 por minuto)", "pérolas") + nf("messageDailyCap", s.messageDailyCap, "Limite por dia (mensagens)", "pérolas") + "</div></div>" +
      '<div class="panel"><h2>Vender pérolas (Mercado Pago)</h2>' + ck("shopEnabled", s.shopEnabled, "Pacotes de pérolas à venda") +
      '<div class="form-grid" style="margin-top:12px">' + nf("buyMinAge", s.buyMinAge, "Idade mínima para comprar", "anos") +
      nf("premiumPearls30", s.premiumPearls30, "Premium de 30 dias com pérolas (0 = desligado)", "pérolas") + nf("giftsPerDay", s.giftsPerDay, "Presentes por pessoa por dia (itens e Premium)", "presentes") + "</div>" +
      '<table class="grid"><tr><th>Pacote</th><th>Pérolas</th><th>Preço (R$)</th></tr>' + packs + "</table>" +
      '<p class="muted small">Sem caixas de prêmio pagas: quem compra sabe exatamente o que leva. A pessoa precisa ter a data de nascimento na conta e a idade mínima. Estorno no Mercado Pago tira as pérolas de volta.</p></div>' +
      '<div class="error-text" id="peErr"></div><button class="btn primary" type="submit">Salvar</button></form>' +
      '<div class="panel" style="margin-top:16px"><h2>Entregar item ou pérolas</h2><form id="paw"><div class="form-grid">' +
      '<div class="field"><label>Usuário</label><input class="input" name="username" maxlength="40" placeholder="@usuario" required></div>' +
      '<div class="field"><label>Item (opcional)</label><select class="input" name="itemId"><option value="">— nenhum —</option>' +
      d.items.map(i => '<option value="' + esc(i.id) + '">' + esc(i.name) + " · " + esc(i.rarity) + (i.unique ? " · ÚNICO" : "") + (!i.shop ? " · só evento" : "") + " (" + (cnt.get(i.id) || 0) + ")</option>").join("") + "</select></div>" +
      '<div class="field"><label>Pérolas (pode ser negativo)</label><input class="input" type="number" name="pearls" value="0" step="1"></div>' +
      '<div class="field"><label>Motivo / recado</label><input class="input" name="note" maxlength="120" placeholder="Campeão do torneio de outubro"></div></div>' +
      '<div class="error-text" id="pawErr"></div><button class="btn primary" type="submit">Entregar</button></form></div>' +
      '<div class="panel" style="margin-top:16px" id="shopAdm"><h2>🛒 Loja: itens, preços e promoção</h2><p class="muted">Carregando...</p></div>';
    shopAdmin();
    $("#pef").onsubmit = async e => {
      e.preventDefault(); const f = e.target, g = n => f.elements[n];
      const body = { enabled: g("enabled").checked, shopEnabled: g("shopEnabled").checked };
      for (const k of ["dailyLogin", "voicePer10Min", "voiceDailyCap", "messageReward", "messageDailyCap", "buyMinAge", "premiumPearls30", "giftsPerDay"]) body[k] = +g(k).value || 0;
      body.packs = (s.packs || []).map((p, i) => ({ id: g("pk" + i + ".id").value.trim(), pearls: +g("pk" + i + ".pearls").value || 0, price: +g("pk" + i + ".price").value || 0 })).filter(p => p.id && p.pearls > 0 && p.price > 0);
      try { await Api.put("/api/admin/pearls", body); toast("Pérolas salvas.", true); pearls(); } catch (ex) { $("#peErr").textContent = ex.message; }
    };
    $("#paw").onsubmit = async e => {
      e.preventDefault(); const f = e.target;
      const body = { username: f.elements.username.value.trim(), itemId: f.elements.itemId.value || null, pearls: +f.elements.pearls.value || 0, note: f.elements.note.value.trim() };
      if (!body.itemId && !body.pearls) { $("#pawErr").textContent = "Escolha um item ou um número de pérolas."; return; }
      try { const r = await Api.post("/api/admin/items/award", body); toast("Entregue para @" + r.user + (r.item ? ": " + r.item : "") + (r.pearls != null ? " · saldo " + num(r.pearls) : ""), true); pearls(); } catch (ex) { $("#pawErr").textContent = ex.message; }
    };
  }
  async function plans() {
    const pg = $("#pg");
    pg.innerHTML = "<h1>Planos</h1><p class='lead'>Grátis, Premium (Mercado Pago) e servidores com Tencent próprio. O que cada plano pode fazer vale no app, na web e no servidor.</p><p class='muted'>Carregando...</p>";
    let d, subs, tu;
    try { [d, subs, tu] = await Promise.all([Api.get("/api/admin/plans"), Api.get("/api/admin/subscribers"), Api.get("/api/admin/tencent-usage")]); }
    catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "plans") return;
    const s = d.settings, Q = d.qualities;
    const tiers = [["free", "Grátis"], ["premium", "Premium"], ["serverTencent", "Servidor com Tencent próprio"]];
    const qSel = (name, v) => '<select class="input" name="' + name + '">' + Q.map(q => '<option' + (q === v ? " selected" : "") + ">" + q + "</option>").join("") + "</select>";
    const ck = (name, v, txt) => '<label class="check"><input type="checkbox" name="' + name + '"' + (v ? " checked" : "") + "> " + esc(txt || "") + "</label>";
    const matrix = '<table class="grid tiers"><thead><tr><th></th>' + tiers.map(([, t]) => "<th>" + esc(t) + "</th>").join("") + "</tr></thead><tbody>" +
      "<tr><td>Ligar a câmera</td>" + tiers.map(([k]) => "<td>" + ck(k + ".camera", s[k].camera) + "</td>").join("") + "</tr>" +
      "<tr><td>Transmitir a tela</td>" + tiers.map(([k]) => "<td>" + ck(k + ".screen", s[k].screen) + "</td>").join("") + "</tr>" +
      // v6.58.1: o limite da transmissão pelo app (placa de vídeo) fica aqui, na coluna do Premium
      "<tr><td>Tela pelo app (placa de vídeo) — até<br><span class=\"muted small\">automática: baixa sozinha se o PC não aguentar</span></td>" + tiers.map(([k]) => "<td>" +
        (k === "premium" ? '<select class="input" name="nativeMax">' + [[1080, "1080p • 60 fps"], [1440, "1440p (2K) • 60 fps"], [2160, "2160p (4K) • 60 fps"]].map(([v, t]) => '<option value="' + v + '"' + ((s.nativeMaxHeight || 1440) === v ? " selected" : "") + ">" + t + "</option>").join("") + "</select>"
          : k === "free" ? '<span class="muted small">a mesma da linha de baixo</span>' : '<span class="muted small">—</span>') + "</td>").join("") + "</tr>" +
      "<tr><td>Tela no Tencent e no navegador — até</td>" + tiers.map(([k]) => "<td>" + qSel(k + ".maxQuality", s[k].maxQuality) + "</td>").join("") + "</tr>" +
      "<tr><td>Assistir em alta qualidade</td>" + tiers.map(([k]) => "<td>" + ck(k + ".watchHQ", s[k].watchHQ) + "</td>").join("") + "</tr>" +
      "<tr><td>Envio de arquivos (MB, 0 = limite do site)</td>" + tiers.map(([k]) => '<td><input class="input" type="number" min="0" max="2000" name="' + k + '.maxUploadMB" value="' + s[k].maxUploadMB + '" style="width:110px"></td>').join("") + "</tr>" +
      "<tr><td>Espaço de arquivos por servidor (MB, 0 = sem limite)<br><span class=\"muted small\">vale o plano do dono do servidor</span></td>" + tiers.map(([k]) => "<td>" + (k === "serverTencent" ? '<span class="muted small">plano do dono</span>' : '<input class="input" type="number" min="0" name="' + k + '.serverStorageMB" value="' + (s[k].serverStorageMB ?? 0) + '" style="width:110px">') + "</td>").join("") + "</tr>" +
      "<tr><td>Visual personalizado (cores e fonte)</td>" + tiers.map(([k]) => "<td>" + (k === "serverTencent" ? '<span class="muted small">é da pessoa</span>' : ck(k + ".themes", s[k].themes)) + "</td>").join("") + "</tr>" +
      "<tr><td>Ocultar o IP nas chamadas de DM<br><span class=\"muted small\">com quem não é amigo fica sempre oculto, para todos</span></td>" + tiers.map(([k]) => "<td>" + (k === "serverTencent" ? '<span class="muted small">é da pessoa</span>' : ck(k + ".hideIp", s[k].hideIp)) + "</td>").join("") + "</tr>" +
      "</tbody></table>";
    const card = (k, v, sub, cls) => '<div class="stat ' + (cls || "") + '"><div class="k">' + esc(k) + '</div><div class="v">' + v + '</div><div class="s">' + esc(sub || "") + "</div></div>";
    const own = tu.own || {}, off = tu.official;
    const capPct = tu.cap ? Math.min(100, Math.round(tu.monthMinutes / tu.cap * 100)) : 0;
    let tencentHtml = '<div class="cards">' +
      card("Tencent do VYRON (mês)", num(tu.monthMinutes) + " min", "contagem própria • " + num(own.monthAudio) + " áudio, " + num(own.monthVideo) + " com vídeo", tu.capReached ? "bad" : "") +
      card("Hoje", num(own.today ? own.today.audio + own.today.video : 0) + " min", "contagem própria") +
      card("Limite do mês", tu.cap ? num(tu.cap) + " min" : "sem limite", tu.cap ? capPct + "% usado" + (tu.capReached ? " — atingido" : "") : "defina abaixo", tu.capReached ? "bad" : capPct >= 85 ? "warn" : "good") +
      card("Oficial (Tencent)", off && off.ok ? off.totals.reduce((a, b) => a + b, 0).toLocaleString("pt-BR") : "—", off && off.ok ? "custo estimado " + off.estimatedCost + " " + off.currency : tu.officialConfigured ? (off && off.error ? off.error : (tu.officialError || "erro")) : "falta a chave da API em /etc/vyron.env") + "</div>";
    if (off && off.ok) tencentHtml += '<table class="grid"><thead><tr><th>Tipo</th>' + off.keys.map(k => "<th>" + esc(k) + "</th>").join("") + "</tr></thead><tbody><tr><td>Mês (oficial)</td>" + off.totals.map(v => "<td>" + num(v) + "</td>").join("") + "</tr></tbody></table><p class='muted small'>De " + esc(off.from) + " até " + esc(off.to) + ". Os números de hoje chegam com atraso na Tencent.</p>";
    const days = own.days || [];
    const maxDay = Math.max(1, ...days.map(x => x.audio + x.video));
    if (days.length) tencentHtml += '<h3 style="margin:14px 0 6px;font-size:13px;color:var(--muted)">Minutos por dia (contagem própria, Tencent do VYRON)</h3><div class="bars">' + days.map(x =>
      '<div class="bar-col" title="' + esc(x.day + ": " + x.audio + " min áudio, " + x.video + " min com vídeo") + '"><div class="bar-pair"><div class="b" style="height:' + Math.round(x.video / maxDay * 100) + '%"></div><div class="b alt" style="height:' + Math.round(x.audio / maxDay * 100) + '%"></div></div><span class="lbl">' + x.day.slice(8) + "</span></div>").join("") + '</div><div class="legend"><span><i style="background:var(--accent)"></i>Com vídeo</span><span><i style="background:#5865f2"></i>Só áudio</span></div>';
    if ((own.servers || []).length) tencentHtml += "<p class='muted small'>Servidores com Tencent próprio neste mês: " + own.servers.map(x => "#" + x.serverId + " (" + num(x.minutes) + " min)").join(", ") + "</p>";

    pg.innerHTML = "<h1>Planos</h1><p class='lead'>Grátis, Premium (Mercado Pago) e servidores com Tencent próprio. O que cada plano pode fazer vale no app, na web e no servidor.</p>" +
      '<div class="cards">' +
      card("Premium ativos", num(d.premiumUsers), "pagantes e cortesias", "good") +
      card("Receita do mês", brl(d.revenueMonth), "total " + brl(d.revenueTotal)) +
      card("Servidores com Tencent próprio", num(d.serversWithTencent), s.serverTencentEnabled ? "função ligada" : "função desligada") +
      card("Mercado Pago", d.mercadoPago ? (d.mercadoPagoTest ? "Teste" : "Ligado") : "Falta", d.mercadoPago ? (d.webhookSecret ? "avisos assinados" : "⚠ falta MercadoPago__WebhookSecret: avisos recusados, só \"Já paguei\" confirma") : "MercadoPago__AccessToken", d.mercadoPago ? (!d.webhookSecret ? "bad" : d.mercadoPagoTest ? "warn" : "good") : "bad") + "</div>" +
      (d.mercadoPago ? "" : '<div class="banner bad">Para vender, coloque em /etc/vyron.env: <code>MercadoPago__AccessToken=APP_USR-...</code> e <code>MercadoPago__WebhookSecret=...</code> (Mercado Pago → Suas integrações → Webhooks, URL <code>' + esc(d.webhookUrl) + "</code>, evento Pagamentos) e reinicie o serviço.</div>") +
      '<form id="plf">' +
      '<div class="panel"><h2>Premium</h2>' + ck("premiumEnabled", s.premiumEnabled, "Planos ligados (desligado = todo mundo com tudo liberado, como antes)") +
      '<div class="form-grid" style="margin-top:12px"><div class="field">' + ck("monthlyEnabled", s.monthlyEnabled, "Mensal (30 dias)") + '<div class="unit"><span>R$</span><input class="input" type="number" step="0.01" min="0.5" name="monthlyPrice" value="' + s.monthlyPrice + '"></div></div>' +
      '<div class="field">' + ck("annualEnabled", s.annualEnabled, "Anual (365 dias)") + '<div class="unit"><span>R$</span><input class="input" type="number" step="0.01" min="0.5" name="annualPrice" value="' + s.annualPrice + '"></div></div></div>' +
      '<p class="muted small">Pagamento único pelo Checkout Pro (PIX, cartão ou boleto): aprovado, soma os dias ao Premium da pessoa. Renovação: ela compra de novo (os dias se somam).</p></div>' +
      '<div class="panel"><h2>O que cada plano pode</h2>' + matrix +
      '<p class="muted small">Tela pelo app no Premium (e com os planos desligados): vai até a resolução do monitor de quem transmite, sem passar do limite escolhido. 4K pede muita internet de quem transmite, de quem assiste e da VPS (cada pessoa assistindo recebe ~16 Mbps).</p>' +
      ck("freeCanUseVyronTencent", s.freeCanUseVyronTencent, "Grátis pode levar câmera/tela para o Tencent do VYRON (custa minutos). Desligado: Grátis só transmite no servidor próprio, quando houver capacidade.") + "</div>" +
      '<div class="panel"><h2>Servidores com Tencent próprio</h2>' + ck("serverTencentEnabled", s.serverTencentEnabled, "Donos de servidor podem usar o próprio Tencent (SDKAppID + chave) — salas 100% Tencent, pagas pelo dono") +
      ck("serverTencentRequiresPremium", s.serverTencentRequiresPremium, "Só donos com Premium podem ligar") + '<p class="muted small">O dono configura na versão web (Configurações do servidor → Tencent próprio). Funciona em todos os apps. O que os membros podem fazer nessas salas é a coluna "Servidor com Tencent próprio" acima (somada ao plano de cada um).</p></div>' +
      '<div class="panel"><h2>Permissões protegidas no Tencent</h2>' + ck("trtcStrict", s.trtcStrict, "Controle avançado de permissões ligado no console do TRTC do VYRON") +
      '<p class="muted small">Ligado, cada entrada numa sala do Tencent leva um passe (PrivateMapKey) dizendo o que a pessoa pode enviar: sem câmera/tela no plano, o próprio Tencent recusa — nem um app modificado consegue. ' +
      "<b>Ordem:</b> 1) espere todos estarem no app 6.1 ou mais novo; 2) marque aqui e salve; 3) ligue no console do Tencent (Gerenciamento de aplicativos → seu app → Recursos avançados → Controle avançado de permissões). " +
      "Para desligar, faça ao contrário. Com isto marcado, apps anteriores à 6.1 não entram nas salas do Tencent (recebem o aviso para atualizar).</p></div>" +
      '<div class="panel"><h2>Tencent do VYRON — limite e preços</h2><div class="form-grid">' +
      '<div class="field"><label>Limite de minutos por mês</label><div class="unit"><input class="input" type="number" min="0" name="cap" value="' + s.tencentMonthlyCapMinutes + '"><span>min (0 = sem limite)</span></div></div>' +
      '<div class="field"><label>Preço por 1.000 min (para a estimativa)</label><div class="unit"><input class="input" name="cur" value="' + esc(s.priceCurrency) + '" style="width:70px"><span>moeda</span></div></div>' +
      [["priceAudio", "Áudio"], ["priceSD", "SD"], ["priceHD", "HD"], ["priceFHD", "Full HD+"]].map(([k, t]) => '<div class="field"><label>' + t + '</label><input class="input" type="number" step="0.01" min="0" name="' + k + '" value="' + s[k] + '" style="width:120px"></div>').join("") +
      "</div>" + ck("capBlocks", s.tencentCapBlocksVideo, "Passou do limite: câmera e tela deixam de usar o Tencent do VYRON até virar o mês (voz continua)") + "</div>" +
      '<div class="error-text" id="plErr"></div><button class="btn primary" type="submit">Salvar planos</button></form>' +
      '<div class="panel" style="margin-top:20px"><h2>Consumo do Tencent <a id="tuRefresh" class="small">atualizar números oficiais</a></h2>' + tencentHtml + "</div>" +
      '<div class="panel"><h2>Assinantes</h2><div class="toolbar"><input class="input" id="grUser" placeholder="Nº da conta" style="width:130px"><input class="input" id="grDays" type="number" value="30" style="width:100px"><span class="muted">dias</span><input class="input" id="grNote" placeholder="Motivo (opcional)"><button class="btn" id="grGo">Dar dias de Premium</button></div>' +
      '<div class="scroll-x"><table class="grid"><thead><tr><th>Conta</th><th>E-mail</th><th>Premium até</th><th>Plano</th><th></th></tr></thead><tbody>' +
      (subs.users.length ? subs.users.map(u => "<tr><td>#" + u.id + " " + esc(u.username) + "</td><td>" + esc(u.email || "—") + "</td><td>" + (u.active ? '<span class="tag" style="background:rgba(35,165,90,.2);color:#7fe0a5">ativo</span> ' : '<span class="tag">venceu</span> ') + esc(fmtDate(u.premiumUntil, false)) + "</td><td>" + esc(u.premiumPlan || "") + '</td><td><a data-grant="' + u.id + '">+30 dias</a></td></tr>').join("") : '<tr><td colspan="5" class="muted">Ninguém com Premium ainda.</td></tr>') +
      "</tbody></table></div></div>" +
      '<div class="panel"><h2>Pagamentos</h2><div class="scroll-x"><table class="grid"><thead><tr><th>#</th><th>Conta</th><th>Plano</th><th>Valor</th><th>Situação</th><th>Forma</th><th>Criado</th></tr></thead><tbody>' +
      (subs.payments.length ? subs.payments.map(p => "<tr><td>" + p.id + "</td><td>#" + p.userId + " " + esc(p.username) + "</td><td>" + esc(p.admin ? "cortesia (" + p.days + " d)" : p.plan) + "</td><td>" + brl(p.amount) + "</td><td>" + esc(p.status) + "</td><td>" + esc(p.method || "") + "</td><td>" + esc(fmtDate(p.createdAt, true)) + "</td></tr>").join("") : '<tr><td colspan="7" class="muted">Nenhum pagamento ainda.</td></tr>') +
      "</tbody></table></div></div>";

    $("#tuRefresh").onclick = async () => { try { await Api.get("/api/admin/tencent-usage?refresh=true"); plans(); } catch (e) { toast(e.message); } };
    const grant = async (uid, days, note) => {
      try { const r = await Api.post("/api/admin/users/" + uid + "/premium", { days, note }); toast("Premium até " + (r.premiumUntil ? fmtDate(r.premiumUntil, false) : "— (removido)"), true); plans(); } catch (e) { toast(e.message); }
    };
    $("#grGo").onclick = () => { const u = +$("#grUser").value, dd = +$("#grDays").value; if (!u || !dd) { toast("Informe o nº da conta e os dias (negativo tira)."); return; } grant(u, dd, $("#grNote").value.trim()); };
    $$("[data-grant]").forEach(a => a.onclick = () => grant(+a.dataset.grant, 30, "cortesia"));
    $("#plf").onsubmit = async e => {
      e.preventDefault();
      const f = e.target, val = n => f.elements[n], chk = n => !!(val(n) && val(n).checked);
      const tier = k => ({ camera: chk(k + ".camera"), screen: chk(k + ".screen"), maxQuality: val(k + ".maxQuality").value, watchHQ: chk(k + ".watchHQ"), maxUploadMB: +val(k + ".maxUploadMB").value || 0, themes: k === "serverTencent" ? false : chk(k + ".themes"), hideIp: k === "serverTencent" ? false : chk(k + ".hideIp"), serverStorageMB: k === "serverTencent" ? 0 : (+val(k + ".serverStorageMB").value || 0) });
      const body = {
        premiumEnabled: chk("premiumEnabled"), monthlyEnabled: chk("monthlyEnabled"), annualEnabled: chk("annualEnabled"),
        monthlyPrice: +val("monthlyPrice").value, annualPrice: +val("annualPrice").value,
        serverTencentEnabled: chk("serverTencentEnabled"), serverTencentRequiresPremium: chk("serverTencentRequiresPremium"),
        free: tier("free"), premium: tier("premium"), serverTencent: tier("serverTencent"),
        freeCanUseVyronTencent: chk("freeCanUseVyronTencent"),
        tencentMonthlyCapMinutes: +val("cap").value || 0, tencentCapBlocksVideo: chk("capBlocks"),
        priceAudio: +val("priceAudio").value, priceSD: +val("priceSD").value, priceHD: +val("priceHD").value, priceFHD: +val("priceFHD").value, priceCurrency: val("cur").value,
        trtcStrict: chk("trtcStrict"),
        nativeMaxHeight: +val("nativeMax").value || 1440   // v6.58
      };
      $("#plErr").textContent = "";
      if (body.trtcStrict !== !!s.trtcStrict && !(await confirmBox("Permissões no Tencent", body.trtcStrict
        ? "Marcar as permissões protegidas? Quem estiver numa sala do Tencent entra de novo, e apps anteriores à 6.1 deixam de entrar nelas. Ligue no console do Tencent só depois de salvar."
        : "Desmarcar? Desligue primeiro no console do Tencent — senão ninguém entra nas salas do Tencent.", body.trtcStrict ? "Marcar" : "Desmarcar"))) return;
      if (body.premiumEnabled !== s.premiumEnabled && !(await confirmBox("Planos", body.premiumEnabled ? "Ligar os planos? Quem não tem Premium passa a ter os limites do Grátis." : "Desligar os planos? Todo mundo volta a ter tudo liberado.", body.premiumEnabled ? "Ligar" : "Desligar"))) return;
      try { await Api.put("/api/admin/plans", body); toast("Planos salvos.", true); plans(); } catch (ex) { $("#plErr").textContent = ex.message; }
    };
  }

  // ── v5.11: uso das VPS ─────────────────────────────────────
  let usageTimer = 0, usageRange = "1h";
  function chart(series, keys, max, unit) {
    const W = 560, H = 120, n = series.length;
    if (n < 2) return '<div class="chart empty muted small">Juntando dados (aparece em 1–2 min)...</div>';
    const top = Math.max(max || 0, ...series.flatMap(s => keys.map(k => +s[k.k] || 0)), 1);
    const x = i => (i / (n - 1) * W).toFixed(1), y = v => (H - (v / top) * (H - 6) - 3).toFixed(1);
    const lines = keys.map(k => '<polyline fill="none" stroke="' + k.c + '" stroke-width="2" stroke-linejoin="round" points="' + series.map((s, i) => x(i) + "," + y(+s[k.k] || 0)).join(" ") + '"/>').join("");
    const t0 = new Date(series[0].at), t1 = new Date(series[n - 1].at);
    const hm = d => d.toLocaleTimeString("pt-BR", { hour: "2-digit", minute: "2-digit" });
    return '<div class="chart"><svg viewBox="0 0 ' + W + " " + H + '" preserveAspectRatio="none">' +
      '<line x1="0" x2="' + W + '" y1="' + y(top / 2) + '" y2="' + y(top / 2) + '" class="gl"/>' + lines + "</svg>" +
      '<div class="axis"><span>' + hm(t0) + '</span><span class="muted">máx. ' + (Math.round(top * 10) / 10) + unit + "</span><span>" + hm(t1) + "</span></div>" +
      '<div class="legend">' + keys.map(k => '<span><i style="background:' + k.c + '"></i>' + esc(k.t) + "</span>").join("") + "</div></div>";
  }
  function level(v, lim) { return v >= lim ? "bad" : v >= lim * 0.85 ? "warn" : "good"; }
  // v7.39: chamadas — em andamento e as últimas 300, com o motivo do fim e o passo a passo (para achar "a ligação caiu")
  async function calls() {
    const pg = $("#pg");
    const head = "<h1>Chamadas</h1><p class='lead'>Chamadas de mensagem direta e em grupo: onde tocou, quem atendeu e em que aparelho, e por que acabou. Fica na memória do servidor (as últimas 300; some ao reiniciar).</p>";
    pg.innerHTML = head + "<p class='muted'>Carregando...</p>";
    let d;
    try { d = await Api.get("/api/admin/calls"); } catch (e) { pg.innerHTML = head + '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "calls") return;
    const dev = x => ({ android: "📱 celular", pc: "💻 PC", web: "🌐 web" })[x] || "";
    const st = x => ({ joined: "na chamada", ringing: "tocando", declined: "recusou", missed: "não atendeu", left: "saiu" })[x] || x;
    const people = l => l.map(p => esc(p.name) + " <span class='muted small'>(" + esc(st(p.state)) + (p.device ? " · " + dev(p.device) : "") + ")</span>").join(", ");
    const dur = s => s < 60 ? s + " s" : Math.floor(s / 60) + " min " + (s % 60) + " s";
    pg.innerHTML = head + '<div class="toolbar"><button class="btn sm" id="clRe">↻ Atualizar</button></div>' +
      '<div class="panel"><h2>Agora (' + d.active.length + ")</h2>" + (d.active.length ? d.active.map(c => "<p>" + (c.mode === "room" ? "👥 grupo" : "📞 a dois") + " · " + esc(c.state === "ringing" ? "tocando" : "em andamento") + " · " + people(c.people) + " <span class='muted small'>" + esc(ago(c.at)) + "</span></p>").join("") : "<p class='muted'>Nenhuma chamada agora.</p>") + "</div>" +
      '<div class="panel"><h2>Últimas</h2>' + (d.recent.length ? '<table class="grid"><thead><tr><th>Quando</th><th>Tipo</th><th>Pessoas</th><th>Fim</th><th>Duração</th><th></th></tr></thead><tbody>' +
        d.recent.map((c, i) => "<tr><td>" + esc(fmtDate(c.at, true)) + "</td><td>" + (c.mode === "room" ? "👥 grupo" : c.video ? "📹 vídeo" : "📞 voz") + (c.legacy ? " <span class='muted small'>(app antigo)</span>" : "") + "</td><td>" + people(c.people) + "</td><td>" +
          esc(c.reasonText) + "</td><td>" + (c.answered ? dur(c.seconds) : "—") + '</td><td><button class="btn sm" data-log="' + i + '">Passo a passo</button></td></tr>').join("") + "</tbody></table>" : "<p class='muted'>Nenhuma chamada desde que o servidor ligou.</p>") + "</div>";
    $("#clRe").onclick = () => calls();
    pg.querySelectorAll("[data-log]").forEach(b => b.onclick = () => {
      const c = d.recent[+b.dataset.log];
      modal("Chamada " + c.id, "<pre style='white-space:pre-wrap;font-size:12px;line-height:1.6'>" + esc((c.log || []).join("\n")) + "</pre>");
    });
  }

  // ── v7.43: 🕹️ Jogos — jogos de navegador de outra VPS, abertos dentro do app numa janela isolada ──
  async function games() {
    const pg = $("#pg");
    const head = "<h1>Jogos</h1><p class='lead'>Jogos de navegador hospedados em outra VPS. Abrem no meio do app (web, Android e Windows) numa janela isolada: o jogo recebe um passe assinado com o id da pessoa só para ele, nome e foto — nunca a sessão nem o e-mail. Pérolas só de servidor para servidor, com a chave do jogo e os limites daqui.</p>";
    pg.innerHTML = head + "<p class='muted'>Carregando...</p>";
    let list;
    try { list = await Api.get("/api/admin/games"); } catch (e) { pg.innerHTML = head + '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "games") return;
    const yes = v => v ? '<span class="tag on">sim</span>' : '<span class="tag off">não</span>';
    pg.innerHTML = head + '<div class="toolbar"><button class="btn primary" id="gmNew">+ Novo jogo</button> <a class="btn link" href="/.well-known/vyron-games-jwks.json" target="_blank" rel="noopener">Chave pública dos passes</a></div>' +
      '<div class="panel">' + (list.length ? '<table class="grid"><thead><tr><th>Jogo</th><th>Endereço</th><th>Ligado</th><th>Sala</th><th>Dá</th><th>Cobra</th><th>Limites</th><th>30 dias</th><th></th></tr></thead><tbody>' +
        list.map((g, i) => "<tr><td><b>" + esc(g.name) + "</b><br><span class='muted small'>" + esc(g.slug) + "</span></td><td class='small'>" + esc(g.url) + "</td><td>" + yes(g.enabled) + "</td><td>" + yes(g.canRoom) + "</td><td>" + yes(g.canEarn) + "</td><td>" + yes(g.canSpend) +
          "</td><td class='small'>dá até " + num(g.earnPerUserDay) + "/dia por pessoa<br>cobra até " + num(g.spendMaxPerTx) + " por vez<br>sugestão " + num(g.defaultAllowance) + "/dia</td><td class='small'>" + num(g.players30) + " jogadores<br>gastaram " + num(g.spent30) + " • ganharam " + num(g.earned30) +
          '</td><td><button class="btn sm" data-ed="' + i + '">Editar</button> <button class="btn sm" data-key="' + i + '">Chave nova</button><br><span class="muted small">' + (g.hasKey ? "chave " + esc(g.keyHint) + "…" : "sem chave") + "</span></td></tr>").join("") + "</tbody></table>"
        : "<p class='muted'>Nenhum jogo cadastrado.</p>") + "</div>" +
      '<div class="panel"><h2>Como o jogo usa o VYRON</h2><ol class="small"><li>A página do jogo inclui o <code>vyron-games.js</code> (SDK, em tools/games-sdk do projeto) e chama <code>VyronGames.connect()</code>: recebe o passe, quem joga e (na sala) quem está na sala.</li>' +
      "<li>O servidor do jogo confere o passe (ES256, iss <code>vyron</code>, aud = endereço curto do jogo) com a chave pública e cria a sessão dele.</li>" +
      "<li>Pérolas: o servidor do jogo chama <code>POST /api/game-server/spend</code> ou <code>/earn</code> com <code>Authorization: Bearer &lt;chave&gt;</code>, o <code>pid</code>, a quantidade e um <code>ref</code> único (repetir o mesmo ref não cobra duas vezes).</li>" +
      "<li>Dentro do limite que a pessoa autorizou (por dia), a cobrança passa na hora. Acima, a resposta é <code>needs_approval</code> + código: o jogo chama <code>VyronGames.confirmSpend(código)</code> e o VYRON pergunta na tela dele.</li></ol></div>";
    $("#gmNew").onclick = () => edit(null);
    $$("[data-ed]").forEach(b => b.onclick = () => edit(list[+b.dataset.ed]));
    $$("[data-key]").forEach(b => b.onclick = async () => {
      const g = list[+b.dataset.key];
      if (!(await confirmBox("Chave nova para " + g.name + "?", "A chave atual para de funcionar na hora — troque no servidor do jogo logo em seguida.", "Gerar chave nova", true))) return;
      try { const r = await Api.post("/api/admin/games/" + g.id + "/key"); showKey(g.name, r.key); } catch (e) { toast(e.message); }
    });
    function showKey(name, key) {
      const back = modal("Chave do servidor de " + name, "<p>Copie agora e guarde só no servidor do jogo (variável de ambiente, nunca na página do jogo). <b>Ela não aparece de novo</b> — o VYRON guarda só o resumo (hash).</p>" +
        '<input class="input gm-key" readonly value="' + esc(key) + '" style="width:100%;font-family:monospace">', [{ text: "Copiei", cls: "primary" }]);
      const inp = back && back.querySelector(".gm-key"); if (inp) { inp.onclick = () => inp.select(); setTimeout(() => inp.select(), 50); }
    }
    function edit(g) {
      const v = g || { slug: "", name: "", description: "", iconUrl: "", url: "https://", enabled: false, canRoom: true, canEarn: false, canSpend: false, earnPerUserDay: 50, spendMaxPerTx: 100, defaultAllowance: 200, position: 0 };
      const f = (k, label, type, extra) => '<div class="field"><label>' + label + '</label><input class="input" name="' + k + '" type="' + (type || "text") + '" value="' + esc(String(v[k] ?? "")) + '"' + (extra || "") + "></div>";
      const c = (k, label) => '<label class="check"><input type="checkbox" name="' + k + '"' + (v[k] ? " checked" : "") + "> " + label + "</label>";
      modal(g ? "Editar " + g.name : "Novo jogo",
        f("slug", "Endereço curto (a-z, 0-9, -)", "text", g ? " disabled" : "") + f("name", "Nome") + f("description", "Descrição curta") + f("url", "Endereço do jogo (https://…)") + f("iconUrl", "Ícone (https://… ou /media/…)") +
        c("enabled", "Ligado (aparece para todo mundo)") + c("canRoom", "Joga junto com a sala de voz (vê nome e foto de quem está nela)") + c("canEarn", "Pode DAR pérolas") + c("canSpend", "Pode COBRAR pérolas") +
        f("earnPerUserDay", "Máximo que pode dar por pessoa por dia", "number", ' min="0"') + f("spendMaxPerTx", "Maior cobrança de uma vez", "number", ' min="1"') +
        f("defaultAllowance", "Sugestão de \"pode gastar sem perguntar\" (por dia)", "number", ' min="0"') + f("position", "Ordem no catálogo", "number", ' min="0"') + '<div class="error-text"></div>',
        [{ text: "Cancelar", cls: "link" }, { text: g ? "Salvar" : "Criar", cls: "primary", onClick: async back => {
          const val = n => back.querySelector('[name="' + n + '"]');
          const body = { slug: g ? g.slug : val("slug").value.trim(), name: val("name").value.trim(), description: val("description").value.trim(), url: val("url").value.trim(), iconUrl: val("iconUrl").value.trim(),
            enabled: val("enabled").checked, canRoom: val("canRoom").checked, canEarn: val("canEarn").checked, canSpend: val("canSpend").checked,
            earnPerUserDay: +val("earnPerUserDay").value || 0, spendMaxPerTx: +val("spendMaxPerTx").value || 1, defaultAllowance: +val("defaultAllowance").value || 0, position: +val("position").value || 0 };
          if (g) { await Api.put("/api/admin/games/" + g.id, body); toast("Jogo salvo.", true); games(); }
          else { const r = await Api.post("/api/admin/games", body); games(); showKey(body.name, r.key); }
        } }]);
    }
  }

  // ── v7.40: desempenho — rotas mais pesadas, conexões do banco, tempo real e caches (memória do servidor; zera ao reiniciar) ──
  let perfTimer = null;
  async function perf() {
    const pg = $("#pg");
    const head = "<h1>Desempenho</h1><p class='lead'>Quanto tempo as rotas da API levam, quantas conexões do banco estão em uso e quantas pessoas estão conectadas no tempo real. Atualiza a cada 10 s.</p>";
    if (!$("#perfRoot")) pg.innerHTML = head + "<div id='perfRoot'><p class='muted'>Carregando...</p></div>";
    let d;
    try { d = await Api.get("/api/admin/metrics"); } catch (e) { $("#perfRoot").innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "perf") return;
    const card = (k, v, sub, cls) => '<div class="stat ' + (cls || "") + '"><div class="k">' + esc(k) + '</div><div class="v">' + v + '</div><div class="s">' + esc(sub || "") + "</div></div>";
    const db = d.db, rt = d.realtime, c = d.cache, p = d.process;
    const hitPct = c.hits + c.misses > 0 ? Math.round(100 * c.hits / (c.hits + c.misses)) + "%" : "—";
    let html = '<div class="toolbar"><button class="btn sm" id="pfRe">↻ Atualizar</button> <button class="btn sm" id="pfZero">Zerar contagem</button> <span class="muted small">contando desde ' + esc(fmtDate(d.since, true)) + "</span></div>";
    html += '<div class="cards">' +
      card("Banco: pedidos", db.inUse + " / " + db.max, "em uso agora · pico " + db.peak, db.peak >= db.max ? "bad" : "") +
      card("Banco: tarefas de fundo", db.bgInUse + " / " + db.bgMax, "em uso agora · pico " + db.bgPeak, db.bgPeak >= db.bgMax ? "warn" : "") +
      card("Espera por conexão", num(db.waitAvgMs) + " ms", "média · pior " + num(db.waitMaxMs) + " ms · " + num(db.waitSlow) + " acima de 0,5 s", db.waitMaxMs > 2000 ? "bad" : "") +
      card("Tempo real", num(rt.connections), num(rt.online) + " pessoas online · " + num(rt.publicViewers) + " vendo o geral") +
      card("Memória guardada", hitPct, "aproveitamento · " + num(c.audiences) + " públicos de canal · " + num(c.authors) + " perfis") +
      card("Processo", num(p.memoryMb) + " MB", num(p.threads) + " threads · " + num(p.pendingWork) + " na fila · ligado há " + num(p.uptimeMin) + " min", p.pendingWork > 100 ? "bad" : "") +
      (db.down ? card("Banco", "fora do ar", "o servidor responde 'instabilidade' até voltar", "bad") : "") +
      (p.watchdog ? card("Vigia do systemd", "ok", "último aviso " + esc(ago(p.watchdog))) : "") +
      "</div>";
    html += '<div class="panel"><h2>Rotas mais pesadas (tempo total)</h2>' + (d.routes.length ? '<table class="grid"><thead><tr><th>Rota</th><th>Vezes</th><th>Média</th><th>Pior</th><th>&gt; 1 s</th><th>Erros</th></tr></thead><tbody>' +
      d.routes.map(r => "<tr><td><code>" + esc(r.route) + "</code></td><td>" + num(r.count) + "</td><td>" + num(r.avgMs) + " ms</td><td>" + num(r.maxMs) + " ms</td><td>" + (r.slow ? "<b>" + num(r.slow) + "</b>" : "0") + "</td><td>" + (r.errors ? "<b>" + num(r.errors) + "</b>" : "0") + "</td></tr>").join("") +
      "</tbody></table>" : "<p class='muted'>Nenhum pedido contado ainda.</p>") + "</div>";
    $("#perfRoot").innerHTML = html;
    $("#pfRe").onclick = () => perf();
    $("#pfZero").onclick = async () => { try { await Api.post("/api/admin/metrics/reset"); perf(); } catch (e) { toast(e.message); } };
    clearTimeout(perfTimer);
    perfTimer = setTimeout(() => { if (page === "perf") perf(); }, 10000);
  }

  async function usage() {
    const pg = $("#pg");
    if (!$("#usageRoot")) pg.innerHTML = "<h1>Uso das VPS</h1><p class='lead'>CPU, memória, rede e disco de cada VPS, e a carga do servidor de mídia. Atualiza sozinho a cada 15 s.</p><div id='usageRoot'><p class='muted'>Carregando...</p></div>";
    let u;
    try { u = await Api.get("/api/admin/usage?range=" + usageRange); } catch (e) { $("#usageRoot").innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "usage") return;
    const L = u.limits;
    let html = '<div class="toolbar"><div class="seg">' + [["1h", "Última hora"], ["24h", "24 horas"]].map(([k, t]) => '<button class="btn sm' + (usageRange === k ? " primary" : "") + '" data-range="' + k + '">' + t + "</button>").join("") + "</div></div>";
    if (u.overloaded) html += '<div class="banner bad"><b>VPS perto do limite</b> — ' + esc(u.reason || "") + (u.videoOnOwnServer && L.autoFallback ? ". Câmera e tela estão indo para o Tencent até aliviar." : ".") + "</div>";
    else if (u.videoOnOwnServer) html += '<div class="banner good">Câmera e tela rodando no servidor próprio. ' + (L.autoFallback ? "Se a VPS chegar perto do limite, passam para o Tencent sozinhas." : "Troca automática para o Tencent desligada.") + "</div>";
    const m = u.media || {};
    html += '<div class="cards">' +
      '<div class="stat"><div class="k">Online agora</div><div class="v">' + num(u.online) + '</div><div class="s">' + num((u.rooms || []).length) + " sala(s) de voz com gente</div></div>" +
      '<div class="stat"><div class="k">Servidor de mídia</div><div class="v">' + num(m.participants) + '</div><div class="s">conexões em ' + num(m.rooms) + " sala(s)</div></div>" +
      '<div class="stat"><div class="k">Vídeo no servidor próprio</div><div class="v">' + num(m.videoTracks) + '</div><div class="s">trilhas de câmera/tela • ' + num(m.audioTracks) + " de áudio</div></div>" +
      '<div class="stat ' + (u.videoNow ? "good" : "warn") + '"><div class="k">Câmera e tela agora</div><div class="v" style="font-size:20px">' + (u.videoNow ? "Servidor próprio" : "Tencent") + '</div><div class="s">' + esc(u.videoOnOwnServer ? (u.videoNow ? "dentro do limite" : "limite atingido") : "modo automático/Tencent") + "</div></div></div>";
    for (const n of u.nodes) {
      const s = n.latest || {};
      const net = Math.max(+s.netInMbps || 0, +s.netOutMbps || 0);
      html += '<div class="panel node"><h2>🖥️ ' + esc(n.name) + ' <span class="tag">' + esc(n.local ? "esta VPS" : (n.role || "VPS")) + "</span>" + (n.online ? "" : ' <span class="tag bad">sem notícias desde ' + esc(ago(n.lastSeen)) + "</span>") + "</h2>" +
        '<div class="cards">' +
        '<div class="stat ' + level(+s.cpuPct || 0, L.cpuLimitPct) + '"><div class="k">CPU</div><div class="v">' + (s.cpuPct ?? "—") + '%</div><div class="s">limite ' + L.cpuLimitPct + "% • carga " + (s.load1 ?? "—") + "</div></div>" +
        '<div class="stat ' + level(+s.memPct || 0, L.memLimitPct) + '"><div class="k">Memória</div><div class="v">' + (s.memPct ?? "—") + '%</div><div class="s">' + num(s.memUsedMb) + " de " + num(s.memTotalMb) + " MB</div></div>" +
        '<div class="stat ' + (L.bandwidthLimitMbps ? level(net, L.bandwidthLimitMbps * L.bandwidthLimitPct / 100) : "") + '"><div class="k">Rede</div><div class="v" style="font-size:22px">↓ ' + (s.netInMbps ?? 0) + " ↑ " + (s.netOutMbps ?? 0) + '</div><div class="s">Mbps' + (L.bandwidthLimitMbps ? " • banda " + num(L.bandwidthLimitMbps) + " Mbps" : " • sem limite definido") + "</div></div>" +
        '<div class="stat ' + level(+s.diskPct || 0, 90) + '"><div class="k">Disco</div><div class="v">' + (s.diskPct ?? "—") + '%</div><div class="s">usado</div></div></div>' +
        '<div class="charts">' +
        "<div><h3>CPU e memória (%)</h3>" + chart(n.series, [{ k: "cpuPct", c: "#e5222e", t: "CPU" }, { k: "memPct", c: "#5865f2", t: "Memória" }], 100, "%") + "</div>" +
        "<div><h3>Rede (Mbps)</h3>" + chart(n.series, [{ k: "netOutMbps", c: "#faa61a", t: "Enviando" }, { k: "netInMbps", c: "#3ba55c", t: "Recebendo" }], L.bandwidthLimitMbps || 0, " Mbps") + "</div>" +
        "</div></div>";
    }
    // v7.37: tempo de resposta app → VPS (número + mini gráfico; vermelho = sem resposta)
    function pingCell(n) {
      const p = (n.pings || []).slice(-90);
      if (!p.length) return '<span class="muted">—</span>';
      const ok = p.filter(x => x >= 0), max = Math.max(50, ...ok), W = 120, H = 26, step = W / Math.max(1, p.length - 1);
      const pts = p.map((x, i) => (i * step).toFixed(1) + "," + (x < 0 ? H : (H - 2 - (x / max) * (H - 4))).toFixed(1)).join(" ");
      const fails = p.map((x, i) => x < 0 ? '<rect x="' + (i * step - 1).toFixed(1) + '" y="0" width="2" height="' + H + '" fill="#da373c"/>' : "").join("");
      const lost = p.length - ok.length;
      return '<b>' + (n.lastMs != null ? n.lastMs + " ms" : "sem resposta") + "</b>" + (n.lastPath && n.lastPath !== "interno" ? ' <span class="tag warn">pelo endereço público</span>' : "") +
        '<div><svg width="' + W + '" height="' + H + '" viewBox="0 0 ' + W + " " + H + '" style="display:block">' + fails + '<polyline fill="none" stroke="#3ba55c" stroke-width="1.5" points="' + pts + '"/></svg></div>' +
        '<div class="muted small">' + (lost ? lost + " sem resposta em " + p.length : "todas responderam") + "</div>";
    }
    // v6.5: VPS de voz — onde cada sala está, quem ainda entra (prioridade Premium) e ajustes
    const vo = u.voice || { nodes: [] };
    if (vo.nodes.length) {
      const stCls = st => /fora|cheio|não configurado/.test(st) ? "bad" : /só Premium|não recebe/.test(st) ? "warn" : "good";
      html += '<div class="panel"><h2>🎙️ Servidores de voz</h2><p class="muted">Cada sala fica inteira numa VPS. Sala nova vai para a mais folgada. ' +
        'Reserva do Premium: <b>' + vo.reservePct + '%</b> de cada VPS (pessoas, CPU e rede) — o Grátis entra só no que sobra (mude em <a href="#settings" id="toSettings">Configurações</a>). ' +
        'Ninguém é tirado de uma sala para dar lugar a outro.</p>' +
        '<table class="grid"><thead><tr><th>VPS</th><th>Situação</th><th>Resposta ao app</th><th>Pessoas</th><th>Salas</th><th>Ocupação</th><th>Ajustes</th></tr></thead><tbody>' +
        vo.nodes.map(n => "<tr><td><b>" + esc(n.name) + '</b><div class="muted small">' + esc(n.url) + "</div></td>" +
          '<td><span class="tag ' + stCls(n.state) + '">' + esc(n.state) + "</span>" + (n.premiumOnly ? ' <span class="tag">só Premium</span>' : "") + (n.hasUsage ? "" : '<div class="muted small">sem agente de uso: só conta pessoas</div>') + "</td>" +
          "<td>" + pingCell(n) + "</td>" +   // v7.37: quanto a VPS demora para responder ao app (últimos ~15 min)
          "<td>" + num(n.people) + (n.maxPeople ? " / " + num(n.maxPeople) : "") + "</td><td>" + num(n.rooms) + "</td><td>" + (n.healthy ? num(n.busy) + "%" : "—") + "</td>" +
          '<td><label class="check small"><input type="checkbox" data-mn="drain" data-node="' + esc(n.name) + '"' + (n.draining ? " checked" : "") + "> Não receber salas novas</label>" +
          '<label class="check small"><input type="checkbox" data-mn="vip" data-node="' + esc(n.name) + '"' + (n.premiumOnly ? " checked" : "") + "> Só Premium</label>" +
          '<div class="unit small"><input class="input sm" type="number" min="0" max="100000" data-mn="max" data-node="' + esc(n.name) + '" value="' + (n.maxPeople || 0) + '" title="0 = sem número fixo (vale a CPU e a rede)"><span>pessoas no máx.</span></div></td></tr>').join("") +
        "</tbody></table>" +
        '<p class="muted small">"Não receber salas novas": para desligar ou trocar uma VPS sem cortar ninguém — as salas que já estão nela continuam até esvaziar. ' +
        'Se uma VPS cair, as salas dela passam sozinhas para outra (os apps reconectam em 1–2 s). Para adicionar uma VPS de voz: <code>cluster.sh media-add</code> (veja INFRA-3VPS.md).</p>' +
        // v7.37: oscilações do lado do app (não derrubam nada; só viram erro se durarem)
        ((vo.blips || []).length ? '<h3 style="margin-top:14px">Oscilações do app (não contaram como queda)</h3><table class="grid"><thead><tr><th>Quando</th><th>O que houve</th><th>Como o app estava</th></tr></thead><tbody>' +
          vo.blips.map(b => "<tr><td>" + esc(fmtDate(b.at, true)) + "</td><td>" + esc(b.reason) + '</td><td class="small">' + esc(b.app) + "</td></tr>").join("") + "</tbody></table>"
          : '<p class="muted small">Nenhuma oscilação do app com as VPS desde que o app ligou.</p>') + "</div>";
    }
    if ((u.rooms || []).length) html += '<div class="panel"><h2>Salas de voz agora</h2><table class="grid"><thead><tr><th>Canal</th><th>Pessoas</th><th>Câmera/tela</th><th>Onde</th></tr></thead><tbody>' +
      u.rooms.map(r => "<tr><td>#" + r.channelId + "</td><td>" + r.users + "</td><td>" + (r.video ? "sim" : "não") + "</td><td>" + (r.mode === "trtc" ? "Tencent" : "Servidor próprio") + "</td></tr>").join("") + "</tbody></table></div>";
    html += '<div class="panel"><h2>Outras VPS</h2><p class="muted">Quando você tiver mais VPS (por exemplo, outro servidor de mídia), instale nelas o agente de uso para aparecerem aqui:</p>' +
      (u.agentConfigured ? '<pre class="stack">sudo bash usage-agent.sh install https://' + esc(location.host) + ' SEU_TOKEN nome-da-vps mídia</pre><p class="muted small">O script fica em <code>deploy/usage-agent.sh</code>. O token está no servidor principal: <code>sudo grep Usage__NodeToken /etc/vyron.env</code>.</p>'
        : '<p class="muted small">Falta o token: rode o deploy de novo (o server-setup.sh cria <code>Usage__NodeToken</code> em /etc/vyron.env) e reinicie o serviço.</p>') + "</div>";
    $("#usageRoot").innerHTML = html;
    $$("[data-range]").forEach(b => b.onclick = () => { usageRange = b.dataset.range; usage(); });
    if ($("#toSettings")) $("#toSettings").onclick = e => { e.preventDefault(); show("settings"); };
    $$("[data-mn]").forEach(el => el.onchange = async () => {
      const name = el.dataset.node, n = vo.nodes.find(x => x.name === name); if (!n) return;
      const get = k => $('[data-mn="' + k + '"][data-node="' + CSS.escape(name) + '"]');
      const body = { draining: get("drain").checked, premiumOnly: get("vip").checked, maxPeople: Math.max(0, +get("max").value || 0) };
      if (body.draining && !n.draining && !(await confirmBox("Servidor de voz " + name, "Salas novas deixam de ir para esta VPS. Quem já está nela continua até sair. Continuar?", "Não receber salas novas"))) { el.checked = false; return; }
      try { await Api.put("/api/admin/media-nodes/" + encodeURIComponent(name), body); toast("Servidor de voz " + name + " ajustado.", true); }
      catch (ex) { toast(ex.message); }
      usage();
    });
    clearTimeout(usageTimer);
    usageTimer = setTimeout(() => { if (page === "usage") usage(); }, 15000);
  }

  // ── v5.10: configurações do site ───────────────────────────
  async function settings() {
    const pg = $("#pg");
    pg.innerHTML = "<h1>Configurações</h1><p class='lead'>Limites de envio de arquivos e onde rodam as salas de voz e vídeo. Vale na hora, sem reiniciar.</p><p class='muted'>Carregando...</p>";
    let s;
    try { s = await Api.get("/api/admin/settings"); } catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "settings") return;
    const v = s.values;
    const opt = (val, title, text) => '<label class="choice"><input type="radio" name="voice" value="' + val + '"' + (v.voiceBackend === val ? " checked" : "") + '><span><b>' + esc(title) + "</b><small>" + esc(text) + "</small></span></label>";
    pg.innerHTML = "<h1>Configurações</h1><p class='lead'>Limites de envio de arquivos e onde rodam as salas de voz e vídeo. Vale na hora, sem reiniciar.</p>" +
      '<form id="cfg">' +
      '<div class="panel"><h2>Tamanho dos arquivos</h2><div class="form-grid">' +
      '<div class="field"><label>Anexos (mensagens e DMs)</label><div class="unit"><input class="input" type="number" name="up" min="1" max="' + s.maxUploadLimitMB + '" value="' + v.maxUploadMB + '"><span>MB</span></div><small class="muted">De 1 a ' + num(s.maxUploadLimitMB) + " MB por arquivo.</small></div>" +
      '<div class="field"><label>Fotos de perfil e ícones de servidor</label><div class="unit"><input class="input" type="number" name="img" min="1" max="50" value="' + v.maxImageMB + '"><span>MB</span></div><small class="muted">De 1 a 50 MB (GIF animado conta o arquivo original).</small></div>' +
      '<div class="field"><label>Emojis dos servidores</label><div class="unit"><input class="input" type="number" name="emo" min="32" max="4096" value="' + v.maxEmojiKB + '"><span>KB</span></div><small class="muted">De 32 a 4096 KB.</small></div>' +
      "</div></div>" +
      '<div class="panel"><h2>Salas de voz e vídeo</h2><p class="muted">Servidor de mídia próprio (LiveKit): <b>' + esc(s.liveKit) + "</b> • salas com gente agora: " + num(s.rooms) + "</p>" +
      opt("auto", "Automático (recomendado)", "Só voz no servidor próprio (sem custo por minuto). Quando alguém liga câmera ou tela, a sala passa para o Tencent.") +
      opt("own", "Tudo no servidor próprio", "Voz, câmera e transmissão de tela no servidor próprio — sem Tencent. Usa mais banda e CPU da VPS. Apps antigos (antes da 5.10) ainda mandam a sala para o Tencent quando ligam câmera/tela.") +
      opt("tencent", "Tudo no Tencent", "Todas as salas no Tencent (cobrado por minuto). A versão web não entra em salas do Tencent.") +
      '<p class="muted small">Ao trocar, as salas com gente agora reconectam sozinhas no modo novo (1–2 s). Quem está transmitindo não é cortado: a sala muda quando a transmissão acabar.</p></div>' +
      '<div class="panel"><h2>Capacidade da VPS</h2><p class="muted">Com "Tudo no servidor próprio", quando a VPS chega perto destes limites por 30 s, câmera e tela passam para o Tencent sozinhas (a voz continua no servidor próprio). Volta quando a VPS aliviar por 2 min. Acompanhe em <a href="#usage" id="toUsage">Uso das VPS</a>.</p><div class="form-grid">' +
      '<div class="field"><label>CPU</label><div class="unit"><input class="input" type="number" name="cpu" min="30" max="100" value="' + v.cpuLimitPct + '"><span>%</span></div></div>' +
      '<div class="field"><label>Memória</label><div class="unit"><input class="input" type="number" name="mem" min="30" max="100" value="' + v.memLimitPct + '"><span>%</span></div></div>' +
      '<div class="field"><label>Banda contratada da VPS</label><div class="unit"><input class="input" type="number" name="bw" min="0" max="100000" value="' + v.bandwidthLimitMbps + '"><span>Mbps</span></div><small class="muted">0 = não controlar a rede.</small></div>' +
      '<div class="field"><label>Perto do limite da banda em</label><div class="unit"><input class="input" type="number" name="bwp" min="30" max="100" value="' + v.bandwidthLimitPct + '"><span>%</span></div></div>' +
      '</div><label class="check" style="margin-top:12px"><input type="checkbox" name="auto"' + (v.autoFallback !== false ? " checked" : "") + '> Passar câmera e tela para o Tencent quando a VPS estiver perto do limite</label></div>' +
      '<div class="panel"><h2>Prioridade do Premium nos servidores de voz</h2><p class="muted">Parte de cada VPS de voz guardada só para assinantes Premium. ' +
      'Com 20%: o Grátis entra até 80% da capacidade (pessoas, CPU e rede — os limites acima); os últimos 20% são só do Premium. ' +
      'Quando não sobra lugar, o Grátis recebe "servidores cheios, tente em instantes" e o Premium que abre uma sala nova vai para o Tencent do VYRON (se o plano dele permitir). ' +
      'Ninguém é tirado de uma sala para dar lugar a outro. Com os planos desligados, todos contam como Premium.</p><div class="form-grid">' +
      '<div class="field"><label>Reserva do Premium</label><div class="unit"><input class="input" type="number" name="vipres" min="0" max="90" value="' + (v.premiumReservePct ?? 20) + '"><span>%</span></div><small class="muted">0 = sem prioridade. Máximo 90%.</small></div></div></div>' +
      '<div class="error-text" id="cfgErr"></div><button class="btn primary" type="submit">Salvar configurações</button></form><div id="featRoot"></div>';   // v7.35: lojas e IA
    $("#toUsage").onclick = e => { e.preventDefault(); show("usage"); };
    $("#cfg").onsubmit = async e => {
      e.preventDefault();
      const f = new FormData(e.target);
      const body = { maxUploadMB: +f.get("up"), maxImageMB: +f.get("img"), maxEmojiKB: +f.get("emo"), voiceBackend: f.get("voice") || "auto",
        cpuLimitPct: +f.get("cpu"), memLimitPct: +f.get("mem"), bandwidthLimitMbps: +f.get("bw"), bandwidthLimitPct: +f.get("bwp"), autoFallback: !!f.get("auto"), premiumReservePct: +f.get("vipres") };
      $("#cfgErr").textContent = "";
      if (body.voiceBackend !== v.voiceBackend && !(await confirmBox("Salas de voz", "As salas com gente agora vão reconectar no modo novo. Continuar?", "Trocar"))) return;
      try { const r = await Api.put("/api/admin/settings", body); toast("Configurações salvas.", true); Object.assign(v, r); settings(); }
      catch (ex) { $("#cfgErr").textContent = ex.message; }
    };
    features();   // v7.35
  }

  // ── v7.35: liga/desliga das lojas (3 jeitos de receber) e da IA (OpenRouter) ──
  async function features() {
    const box = $("#featRoot"); if (!box) return;
    let r;
    try { r = await Api.get("/api/admin/features"); } catch (e) { box.innerHTML = ""; return; }
    const v = r.values;
    const ck = (k, t, s) => '<label class="check"><input type="checkbox" data-f="' + k + '"' + (v[k] ? " checked" : "") + "> <b>" + esc(t) + "</b>" + (s ? '<br><small class="muted">' + s + "</small>" : "") + "</label>";
    box.innerHTML = '<div class="panel"><h2>🛍️ Lojas</h2>' +
      ck("shops", "Lojas nos servidores", "Desligado: as lojas somem para todo mundo e ninguém compra (os dados ficam guardados).") +
      ck("shopPixManual", "Pix pela chave da loja", "\"Copia e cola\" com o valor; a equipe da loja confirma a venda.") +
      ck("shopMpOAuth", "Conectar com Mercado Pago", r.mpApp ? "A loja autoriza no Mercado Pago (token do VYRON, revogável, renovado sozinho). Confirmação automática."
        : "Falta a aplicação do Mercado Pago do VYRON: <code>MercadoPago__ShopClientId</code> e <code>MercadoPago__ShopClientSecret</code> em /etc/vyron.env. Endereço de retorno: <code>" + esc(r.mpRedirect) + "</code>") +
      ck("shopExtWebhook", "Sistema da própria loja (webhook)", "As chaves do Mercado Pago ficam só com a loja; o sistema dela avisa o VYRON (assinado) quando o Pix é pago.") +
      ck("shopAssistantAi", "IA no atendimento automático das lojas", "Desligado: as respostas automáticas usam só a pergunta frequente mais parecida.") + "</div>" +
      // v7.37: Tencent do VYRON como reserva (desligado: tudo nas VPS, uma cobrindo a outra)
      '<div class="panel"><h2>🎙️ Voz — reserva no Tencent</h2>' +
      ck("tencentFallback", "Usar o Tencent do VYRON como reserva", "Desligado (recomendado com VPS em redundância): voz, câmera e tela ficam só nas VPS; se uma cai, as salas vão para a outra; sem nenhuma no ar, as salas tentam reconectar sozinhas a cada poucos segundos. Ligado: como antes (VPS fora, cheia, câmera/tela com a VPS no limite ou rede bloqueada vão para o Tencent, que cobra por minuto). Servidores com o Tencent próprio do dono não mudam.") + "</div>" +
      // v7.52: voz nativa do app Android (chamadas e salas) — desligada até confirmar num celular de verdade
      '<div class="panel"><h2>📱 Voz nativa no app Android</h2>' +
      ck("androidNativeVoice", "Voz nativa nas chamadas e nas salas (app Android)", "Ligado: o app Android fala pelo motor nativo (som estável com a tela desligada e no fone Bluetooth); as chamadas com o app passam pela sala na VPS de voz. Desligado (padrão): tudo pelo navegador interno do app, como sempre. Se o app fechar enquanto a voz nativa liga, aquele celular volta sozinho para o navegador interno.") + "</div>" +
      '<div class="panel"><h2>🤖 VYRON IA (OpenRouter)</h2>' +
      (r.openRouter ? '<p class="muted small">Chave do OpenRouter configurada no servidor.</p>' : '<div class="banner bad">Falta a chave: <code>OpenRouter__ApiKey=...</code> em /etc/vyron.env (e reiniciar o serviço). Ela nunca vai para o app nem para a página.</div>') +
      ck("guideAi", "IA no canal geral do servidor geral", (r.publicServer ? "Responde perguntas (com \"?\") e quem chama @ia, para orientar os novos usuários. Ao ligar, ela se apresenta no canal." : "Crie o servidor geral em Servidores para a IA ter onde conversar.")) +
      '<div class="form-grid"><div class="field"><label>Modelo do OpenRouter</label><input class="input" data-fv="aiModel" value="' + esc(v.aiModel) + '" placeholder="openai/gpt-4o-mini"><small class="muted">Nome como aparece em openrouter.ai/models (vale também para a IA das lojas).</small></div>' +
      '<div class="field"><label>Respostas por dia (VYRON inteiro)</label><input class="input" type="number" min="0" max="20000" data-fv="guideDailyCap" value="' + v.guideDailyCap + '"><small class="muted">Hoje: ' + (+r.guideToday) + "</small></div>" +
      '<div class="field"><label>Respostas por pessoa por hora</label><input class="input" type="number" min="1" max="200" data-fv="guidePerUserHour" value="' + v.guidePerUserHour + '"></div></div>' +
      '<div class="field"><label>O que a IA precisa saber (além do resumo do VYRON)</label><textarea class="input" rows="6" maxlength="12000" data-fv="guideKnowledge" placeholder="Ex.: como criar servidor, onde fica a loja, regras do servidor geral, links úteis...">' + esc(v.guideKnowledge || "") + "</textarea></div>" +
      '<div class="error-text" id="ftErr"></div><button class="btn primary" id="ftSave">Salvar lojas e IA</button>' +
      ((r.guideLog || []).length ? '<h3 style="margin-top:18px">Últimas respostas da IA</h3><table class="grid"><thead><tr><th>Quando</th><th>Pergunta</th><th>Resposta</th></tr></thead><tbody>' +
        r.guideLog.map(x => "<tr><td>" + esc(fmtDate(x.at, true)) + "</td><td>" + esc(x.q) + "</td><td>" + esc(x.a) + "</td></tr>").join("") + "</tbody></table>" : "") + "</div>";
    $("#ftSave").onclick = async () => {
      $("#ftErr").textContent = "";
      const body = Object.assign({}, v);
      $$("[data-f]", box).forEach(i => body[i.dataset.f] = i.checked);
      $$("[data-fv]", box).forEach(i => body[i.dataset.fv] = i.type === "number" ? +i.value : i.value.trim());
      if (body.guideAi && !v.guideAi && !(await confirmBox("VYRON IA", "A IA vai responder no canal geral do servidor geral e se apresentar lá. Ligar agora?", "Ligar"))) return;
      try { await Api.put("/api/admin/features", body); toast("Lojas e IA salvas.", true); features(); } catch (e) { $("#ftErr").textContent = e.message; }
    };
  }

  // ── visão geral ────────────────────────────────────────────
  async function overview() {
    const pg = $("#pg");
    pg.innerHTML = "<h1>Visão geral</h1><p class='lead'>Como o VYRON está agora.</p><p class='muted'>Carregando...</p>";
    let s;
    try { s = await Api.get("/api/admin/stats"); } catch (e) { pg.innerHTML += '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (page !== "overview") return;
    const card = (k, v, sub, cls) => '<div class="stat ' + (cls || "") + '"><div class="k">' + esc(k) + '</div><div class="v">' + v + '</div><div class="s">' + esc(sub || "") + "</div></div>";
    const max = Math.max(1, ...s.days.map(d => Math.max(d.signups, d.messages)));
    const maxS = Math.max(1, ...s.days.map(d => d.signups));
    const bars = s.days.map(d => {
      const day = d.day.slice(8) + "/" + d.day.slice(5, 7);
      return '<div class="bar-col" title="' + esc(day + ": " + d.messages + " mensagens, " + d.signups + " cadastros") + '"><div class="bar-pair"><div class="b" style="height:' + Math.round(d.messages / max * 100) + '%"></div><div class="b alt" style="height:' + Math.round(d.signups / maxS * 100) + '%"></div></div><span class="lbl">' + day + "</span></div>";
    }).join("");
    // v6.11: avisos do monitoramento no topo
    const alerts = (s.alerts || []).map(a => '<div class="banner ' + (a.level === "bad" ? "bad" : "warn") + '">' + (a.level === "bad" ? "⛔ " : "⚠️ ") + esc(a.text) + ' <span class="muted small">desde ' + esc(fmtDate(a.since, true)) + "</span></div>").join("");
    pg.innerHTML = "<h1>Visão geral</h1><p class='lead'>Como o VYRON está agora. <a id='refresh'>Atualizar</a></p>" + alerts +
      (!(s.alerts || []).length && s.healthCheckedAt ? '<div class="banner good">✅ Monitoramento: tudo certo (conferido ' + esc(fmtDate(s.healthCheckedAt, true)) + ").</div>" : "") +
      '<div class="cards">' +
      card("Online agora", num(s.online), num(s.inVoice) + " em salas de voz", "good") +
      card("Usuários", num(s.users), num(s.newUsers7d) + " novos em 7 dias") +
      card("Ativos", num(s.active24h), num(s.active7d) + " nos últimos 7 dias") +
      card("Sem e-mail", num(s.usersWithoutEmail), "contas antigas", s.usersWithoutEmail ? "warn" : "") +
      card("Servidores", num(s.servers), num(s.channels) + " canais") +
      card("Mensagens", num(s.messages), num(s.messages24h) + " nas últimas 24 h") +
      card("Arquivos", fmtBytes(s.storageBytes), num(s.storageFiles) + " arquivos no disco") +
      card("Erros 24 h", num(s.errors24h), "relatórios de erro", s.errors24h ? "bad" : "good") +
      "</div>" +
      '<div class="panel"><h2>Últimos 14 dias</h2><div class="bars">' + bars + '</div><div class="legend"><span><i style="background:var(--accent)"></i>Mensagens</span><span><i style="background:#5865f2"></i>Cadastros (escala própria)</span></div></div>' +
      '<div class="panel"><h2>Servidor</h2><dl class="kv"><dt>Versão</dt><dd>' + esc(s.version || "—") + "</dd><dt>No ar há</dt><dd>" + esc(uptime(s.uptimeMinutes)) + "</dd><dt>Memória</dt><dd>" + num(s.memoryMb) + " MB</dd>" +
      "<dt>Banco de dados</dt><dd>" + fmtBytes(s.databaseBytes) + "</dd><dt>Voz própria (LiveKit)</dt><dd>" + esc(s.liveKit) + "</dd><dt>Cadastro</dt><dd>" + (s.registrationOpen ? "aberto" : "fechado") + (s.requireEmail ? " • e-mail obrigatório" : "") + "</dd>" +
      "<dt>Contas desativadas</dt><dd>" + num(s.disabledUsers) + "</dd><dt>Webhooks</dt><dd>" + num(s.webhooks) + "</dd>" +
      "<dt>Cópia do banco</dt><dd>" + esc(s.backupDb || "—") + "</dd><dt>Cópia do servidor</dt><dd>" + esc(s.backupApp || "—") + "</dd><dt>Limpeza automática</dt><dd>" + esc(s.cleanup || "—") + "</dd></dl></div>";
    $("#refresh").onclick = overview;
  }
  function uptime(m) { m = +m || 0; const d = Math.floor(m / 1440), h = Math.floor(m % 1440 / 60), mi = m % 60; return (d ? d + " d " : "") + (h ? h + " h " : "") + mi + " min"; }

  // ── usuários ───────────────────────────────────────────────
  async function users() {
    const pg = $("#pg"), q = st.users;
    pg.innerHTML = "<h1>Usuários</h1><p class='lead'>Procure contas, desative quem abusa, gere senha temporária para quem esqueceu e corrija e-mails.</p>" +
      '<div class="toolbar"><input class="input" id="uq" placeholder="Buscar por nome, e-mail ou nº da conta" value="' + esc(q.q) + '"><select class="input" id="uf">' +
      [["", "Todas"], ["admins", "Equipe"], ["disabled", "Desativadas"], ["noemail", "Sem e-mail"]].map(([v, t]) => '<option value="' + v + '"' + (q.filter === v ? " selected" : "") + ">" + t + "</option>").join("") +
      '</select><button class="btn primary" id="ugo">Buscar</button></div><div class="panel scroll-x" id="ulist"><p class="muted">Carregando...</p></div>';
    const go = () => { q.q = $("#uq").value.trim(); q.filter = $("#uf").value; q.skip = 0; loadUsers(); };
    $("#ugo").onclick = go; $("#uf").onchange = go; $("#uq").addEventListener("keydown", e => { if (e.key === "Enter") go(); });
    loadUsers();
  }
  async function loadUsers() {
    const q = st.users, box = $("#ulist"); if (!box) return;
    let r;
    try { r = await Api.get("/api/admin/users?take=50&skip=" + q.skip + "&q=" + encodeURIComponent(q.q) + "&filter=" + encodeURIComponent(q.filter)); }
    catch (e) { box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (!r.users.length) { box.innerHTML = '<p class="muted">Nenhuma conta encontrada.</p>'; return; }
    box.innerHTML = '<table class="grid"><thead><tr><th>Conta</th><th>E-mail</th><th>Situação</th><th>Criada</th><th>Último acesso</th><th>Servidores</th><th></th></tr></thead><tbody>' +
      r.users.map(u => '<tr data-id="' + u.id + '"><td><div class="u">' + avatar(u.id, u.displayName, u.avatarUrl) + '<div class="nm"><b>' + esc(u.displayName) + "</b><small>@" + esc(u.username) + " • nº " + u.id + "</small></div></div></td>" +
        "<td>" + (u.email ? esc(u.email) : '<span class="muted">—</span>') + "</td><td>" +
        (u.root ? '<span class="tag root">principal</span>' : u.admin ? '<span class="tag admin">dono</span>' : (u.roles || []).map(r => '<span class="tag admin">' + esc((ROLE_LABEL[r] || r).split(" ")[0].toLowerCase()) + "</span>").join("")) + (u.disabled ? '<span class="tag off">desativada</span>' : u.online ? '<span class="tag on">online</span>' : "") + (u.locked ? '<span class="tag lock">bloqueada</span>' : "") +
        "</td><td>" + esc(fmtDate(u.createdAt, false)) + "</td><td>" + esc(ago(u.lastLoginAt)) + "</td><td>" + u.servers + (u.owns ? ' <span class="muted small">(dono de ' + u.owns + ")</span>" : "") + "</td>" +
        '<td><div class="actions"><button class="btn sm" data-a="menu">Ações ▾</button></div></td></tr>').join("") + "</tbody></table>" +
      '<div class="pager"><span>' + num(q.skip + 1) + "–" + num(q.skip + r.users.length) + " de " + num(r.total) + '</span><span><button class="btn sm" id="uprev"' + (q.skip <= 0 ? " disabled" : "") + '>Anterior</button> <button class="btn sm" id="unext"' + (q.skip + 50 >= r.total ? " disabled" : "") + ">Próxima</button></span></div>";
    $("#uprev").onclick = () => { q.skip = Math.max(0, q.skip - 50); loadUsers(); };
    $("#unext").onclick = () => { q.skip += 50; loadUsers(); };
    $$("[data-a=menu]", box).forEach(b => b.onclick = () => userActions(r.users.find(u => u.id === +b.closest("tr").dataset.id)));
  }
  function userActions(u) {
    const self = u.id === me.userId;
    const back = modal(u.displayName + " (@" + u.username + ")", '<dl class="kv"><dt>Conta nº</dt><dd>' + u.id + "</dd><dt>E-mail</dt><dd>" + esc(u.email || "—") + "</dd><dt>Criada</dt><dd>" + esc(fmtDate(u.createdAt)) + "</dd><dt>Último acesso</dt><dd>" + esc(fmtDate(u.lastLoginAt)) + "</dd>" +
      "<dt>Servidores</dt><dd>" + u.servers + (u.owns ? " (dono de " + u.owns + ")" : "") + '</dd></dl><div style="display:flex;flex-direction:column;gap:8px;margin-top:16px">' +
      (u.roles && u.roles.length ? '<p class="small">Equipe: <b>' + esc(u.roles.map(r => ROLE_LABEL[r] || r).join(", ")) + "</b></p>" : "") +
      (can("owner") ? '<button class="btn" data-x2="email">✉️ Corrigir e-mail</button>' : "") +
      (self ? "" : (can("owner") ? '<button class="btn" data-x2="reset">🔑 Gerar senha temporária</button>' : "") + (can("mod", "tech") ? '<button class="btn" data-x2="logout">🚪 Encerrar sessões</button>' : "")) +
      (self || u.root || !can("mod") ? "" : '<button class="btn" data-x2="suspend">⏱ Suspender (só lê)</button><button class="btn" data-x2="record">📋 Ficha de moderação</button>') +
      (self || u.root || !can("owner") ? "" : '<button class="btn" data-x2="roles">👥 Função na equipe</button>') +
      (self || u.root || !can("mod") ? "" : '<button class="btn ' + (u.disabled ? "success" : "danger") + '" data-x2="disable">' + (u.disabled ? "✅ Reativar conta" : "⛔ Desativar conta") + "</button>") +
      "</div>", [{ text: "Fechar" }]);
    const act = async k => {
      try {
        if (k === "email") {
          back.remove();
          modal("E-mail de @" + u.username, '<div class="field"><label>E-mail (vazio = remover)</label><input class="input" id="ne" type="email" value="' + esc(u.email) + '"></div><div class="error-text"></div>',
            [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async b => { await Api.post("/api/admin/users/" + u.id + "/email", { email: $("#ne", b).value.trim() }); toast("E-mail atualizado.", true); loadUsers(); } }]);
          return;
        }
        if (k === "reset") {
          if (!await confirmBox("Senha temporária", "A senha atual de @" + u.username + " deixa de funcionar e todas as sessões dela são encerradas. Você vai ver a senha nova só uma vez.", "Gerar senha", true)) return;
          const r = await Api.post("/api/admin/users/" + u.id + "/reset-password");
          back.remove();
          modal("Senha temporária de @" + u.username, '<p>Passe esta senha para a pessoa por um canal seguro e peça para ela trocar em Configurações › Minha conta.</p><div class="field"><input class="input" readonly value="' + esc(r.password) + '" style="font-family:Consolas,monospace;font-size:18px;letter-spacing:.05em"></div>',
            [{ text: "Copiar", cls: "primary", onClick: async () => { try { await navigator.clipboard.writeText(r.password); toast("Copiada.", true); } catch (e) { toast("Não foi possível copiar."); } return false; } }, { text: "Fechar" }]);
          return;
        }
        if (k === "record") { back.remove(); showRecord(u.id, "@" + u.username); return; }
        if (k === "suspend") {
          back.remove();
          modal("Suspender @" + u.username, '<p class="muted" style="margin-top:0">A pessoa continua lendo, mas não escreve em lugar nenhum (servidores e DMs) e não cria servidores.</p><div class="field"><label>Por quanto tempo</label>' + window.VyMod.durSelect("spDur", 24 * 60) +
            '</div><div class="field"><label>Motivo (a pessoa vê)</label><input class="input" id="spWhy" maxlength="300"></div><div class="error-text"></div>',
            [{ text: "Cancelar", cls: "link" }, { text: "Suspender", cls: "danger", onClick: async b => { await Api.post("/api/admin/users/" + u.id + "/suspend", { minutes: +$(".spDur", b).value, reason: $("#spWhy", b).value.trim() }); toast("Conta suspensa.", true); } }]);
          return;
        }
        if (k === "logout") { await Api.post("/api/admin/users/" + u.id + "/logout"); toast("Sessões encerradas.", true); back.remove(); loadUsers(); return; }
        if (k === "roles") {   // v6.3: dono escolhe a função de cada pessoa da equipe
          back.remove();
          const cur = new Set(u.roles || []);
          modal("Função de @" + u.username + " na equipe", '<p class="muted" style="margin-top:0">Cada função só vê a sua parte do painel. O servidor confere em cada ação.</p>' +
            '<label class="check"><input type="checkbox" id="rOwner"' + (u.admin ? " checked" : "") + '> <b>Dono</b> — vê e muda tudo, inclusive as funções da equipe</label><hr>' +
            [["mod", "Moderação de conteúdo — denúncias, filtro, punições, desativar contas"], ["sales", "Planos e promoções — planos, assinantes, Premium, mensagens e avisos"], ["tech", "Suporte técnico — uso das VPS, erros, configurações, manutenção e avisos"]]
              .map(([k2, t]) => '<label class="check"><input type="checkbox" class="rr" value="' + k2 + '"' + (cur.has(k2) ? " checked" : "") + "> " + esc(t) + "</label>").join("") + '<div class="error-text"></div>',
            [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async b => {
              const owner = $("#rOwner", b).checked;
              if (owner && !u.admin && !await confirmBox("Tornar dono", "@" + u.username + " vai poder ver e mudar tudo neste painel.", "Tornar dono", true)) return false;
              if (owner !== !!u.admin) await Api.post("/api/admin/users/" + u.id + "/admin", { value: owner });
              await Api.post("/api/admin/users/" + u.id + "/roles", { roles: $$(".rr:checked", b).map(x => x.value) });
              toast("Funções salvas.", true); loadUsers();
            } }]);
          return;
        }
        if (k === "disable") {
          if (!u.disabled && !await confirmBox("Desativar conta", "@" + u.username + " sai de todos os dispositivos na hora e não consegue mais entrar. As mensagens continuam. Dá para reativar depois.", "Desativar", true)) return;
          await Api.post("/api/admin/users/" + u.id + "/disabled", { value: !u.disabled }); toast(u.disabled ? "Conta reativada." : "Conta desativada.", true); back.remove(); loadUsers();
        }
      } catch (e) { toast(e.message); }
    };
    $$("[data-x2]", back).forEach(b => b.onclick = () => act(b.dataset.x2));
  }

  // ── servidores ─────────────────────────────────────────────
  async function servers() {
    const pg = $("#pg"), q = st.servers;
    pg.innerHTML = "<h1>Servidores</h1><p class='lead'>Todos os servidores criados no VYRON.</p><div class='toolbar'><input class='input' id='sq' placeholder='Buscar pelo nome' value='" + esc(q.q) + "'><button class='btn primary' id='sgo'>Buscar</button></div><div class='panel scroll-x' id='slist'><p class='muted'>Carregando...</p></div>";
    const go = () => { q.q = $("#sq").value.trim(); q.skip = 0; loadServers(); };
    $("#sgo").onclick = go; $("#sq").addEventListener("keydown", e => { if (e.key === "Enter") go(); });
    $(".toolbar", pg).insertAdjacentHTML("beforebegin", '<div id="pubBox"></div><div id="pinBox"></div><div id="trustBox"></div>');   // v7.30; v7.32: confiança das lojas
    loadServers(); loadPublic(); loadPins(); loadTrust();
  }

  // ── v7.30: servidor geral (aberto a todos) ─────────────────
  async function loadPublic() {
    const box = $("#pubBox"); if (!box) return;
    let r;
    try { r = await Api.get("/api/admin/public-server"); }
    catch (e) { box.innerHTML = ""; return; }   // só o dono do VYRON vê este quadro
    if (!r.exists) {
      box.innerHTML = '<div class="panel"><h2>🌐 Servidor geral</h2><p class="muted">Um servidor aberto que aparece para <b>todo mundo</b>: cada pessoa entra sozinha ao abrir o VYRON ' +
        '(sem aviso de "entrou" no canal). Vem com os canais <b>geral</b> (texto), <b>Geral</b> (voz) e <b>Ausente</b>, e a imagem do VYRON. Quem sair não volta sozinho — volta pelo convite permanente. ' +
        'O dono pode encerrar (excluir) como qualquer servidor; você também encerra por aqui.</p><div class="form-grid">' +
        '<div class="field"><label>Nome</label><input class="input" id="pubName" maxlength="100" value="VYRON — Geral"></div>' +
        '<div class="field"><label>Dono (usuário)</label><input class="input" id="pubOwner" placeholder="vazio = você"><small class="muted">Se for outra pessoa, você entra como Admin.</small></div></div>' +
        '<div class="error-text" id="pubErr"></div><button class="btn primary" id="pubCreate">Criar servidor geral</button></div>';
      $("#pubCreate").onclick = async () => {
        $("#pubErr").textContent = "";
        if (!await confirmBox("Servidor geral", "Todas as contas do VYRON vão ver e entrar neste servidor. Criar agora?", "Criar")) return;
        try { await Api.post("/api/admin/public-server", { name: $("#pubName").value.trim(), owner: $("#pubOwner").value.trim() }); toast("Servidor geral criado.", true); loadPublic(); loadServers(); }
        catch (e) { $("#pubErr").textContent = e.message; }
      };
      return;
    }
    box.innerHTML = '<div class="panel"><h2>🌐 Servidor geral <span class="tag good">aberto a todos</span></h2><div class="u">' + avatar(r.serverId, r.name, r.iconUrl) +
      '<div class="nm"><b>' + esc(r.name) + "</b><small>nº " + r.serverId + " • dono @" + esc(r.owner || "?") + " • " + num(r.members) + " membro(s)" + (r.left ? " • " + num(r.left) + " saíram" : "") + "</small></div></div>" +
      '<p class="muted small">Convite permanente (para quem saiu voltar): <code>' + esc(r.inviteCode) + "</code></p>" +
      '<button class="btn danger sm" id="pubClose">Encerrar servidor geral</button></div>';
    $("#pubClose").onclick = async () => {
      if (!await confirmBox("Encerrar servidor geral", "Isso exclui o servidor geral para todo mundo (canais, mensagens e arquivos). Não dá para desfazer.", "Encerrar", true)) return;
      try { await Api.del("/api/admin/public-server"); toast("Servidor geral encerrado.", true); loadPublic(); loadServers(); } catch (e) { toast(e.message); }
    };
  }

  // ── v7.32: confiança das lojas — selo, disputas (com a conversa congelada) e golpistas ──
  async function loadTrust() {
    const box = $("#trustBox"); if (!box) return;
    let r;
    try { r = await Api.get("/api/admin/shop-trust"); } catch (e) { box.innerHTML = ""; return; }
    const pend = r.verifications.filter(v => v.status === "pending"), open = r.disputes.filter(d => d.status === "open");
    box.innerHTML = '<div class="panel"><h2>🛍️ Confiança das lojas' + (pend.length + open.length ? ' <span class="tag bad">' + (pend.length + open.length) + " para analisar</span>" : "") + "</h2>" +
      "<h3>Pedidos de selo</h3>" + (r.verifications.length ? '<table class="grid"><thead><tr><th>Loja</th><th>Dono</th><th>Documento</th><th>Nome / razão social</th><th>Contato</th><th>Situação</th><th></th></tr></thead><tbody>' +
        r.verifications.map(v => '<tr data-v="' + v.id + '"><td>' + esc(v.server) + "<small class='muted'> nº " + v.serverId + "</small></td><td>@" + esc(v.owner) + "</td><td>" + esc(v.docType.toUpperCase()) + " " + esc(v.docShown) +
          (v.otherAccounts && v.otherAccounts.length ? '<div class="tag bad">mesmo documento: @' + v.otherAccounts.map(esc).join(", @") + "</div>" : "") + "</td><td>" + esc(v.legalName) + "</td><td>" + esc(v.contact) + "</td><td>" + esc(v.status) + (v.note ? "<div class='muted small'>" + esc(v.note) + "</div>" : "") + "</td><td>" +
          (v.status === "pending" ? '<button class="btn sm primary" data-va="1">Aprovar</button> <button class="btn sm danger" data-va="0">Recusar</button>' : "") + "</td></tr>").join("") + "</tbody></table>" : '<p class="muted">Nenhum pedido.</p>') +
      '<p class="muted small">CNPJ: confira em <a href="https://solucoes.receita.fazenda.gov.br/servicos/cnpjreva/cnpjreva_solicitacao.asp" target="_blank" rel="noopener">consulta da Receita</a>. CPF: o VYRON guarda só os últimos dígitos — confirme pelo contato informado.</p>' +
      "<h3>Disputas</h3>" + (r.disputes.length ? r.disputes.map(d => '<div class="card" data-d="' + d.id + '"><b>' + esc(d.server) + "</b> • ticket nº " + (d.ticket ? String(d.ticket.number).padStart(4, "0") + " (" + esc(d.ticket.productName) + ", cliente @" + esc(d.ticket.customer) + (d.ticket.sold ? ", marcado vendido" : "") + ")" : "?") +
        " • dono @" + esc(d.shopOwner) + " • aberta por @" + esc(d.openedBy) + " em " + esc(fmtDate(d.createdAt, true)) + "<p>" + esc(d.reason || "(sem motivo escrito)") + "</p>" +
        (d.status === "open" ? '<button class="btn sm" data-da="tr">Ver conversa congelada</button> <button class="btn sm primary" data-da="res">Resolver</button>' : '<p class="muted small">Resolvida: ' + esc(d.resolution) + "</p>") + "</div>").join("") : '<p class="muted">Nenhuma disputa.</p>') +
      '<h3>Golpistas confirmados</h3><p class="muted small">A loja recebe um alerta quando a conta abre ticket; quem recebe DM dela é avisado; loja de um golpista fica suspensa.</p>' +
      '<div class="toolbar"><input class="input" id="scU" placeholder="usuário"><input class="input" id="scR" placeholder="motivo (fica no registro)" style="flex:1"><button class="btn danger" id="scAdd">Marcar</button></div>' +
      (r.scammers.length ? '<table class="grid"><tbody>' + r.scammers.map(s => '<tr data-s="' + s.id + '"><td>@' + esc(s.username) + "</td><td>" + esc(s.reason) + "</td><td>" + esc(fmtDate(s.createdAt, false)) + '</td><td><button class="btn sm" data-sd>Tirar a marca</button></td></tr>').join("") + "</tbody></table>" : '<p class="muted">Ninguém marcado.</p>') + "</div>";
    $$("[data-va]", box).forEach(b => b.onclick = async () => {
      const id = +b.closest("tr").dataset.v, ok = b.dataset.va === "1";
      const note = ok ? "" : (prompt("Motivo da recusa (o dono vê):") || "");
      try { await Api.post("/api/admin/shop-verifications/" + id, { approve: ok, note }); toast(ok ? "Selo aprovado." : "Pedido recusado.", true); loadTrust(); } catch (e) { toast(e.message); }
    });
    $$("[data-da]", box).forEach(b => b.onclick = () => {
      const d = r.disputes.find(x => x.id === +b.closest("[data-d]").dataset.d); if (!d) return;
      if (b.dataset.da === "tr") {
        let rows = []; try { rows = JSON.parse(d.transcript || "[]"); } catch (e) {}
        modal("Conversa congelada — disputa nº " + d.id, '<div style="max-height:60vh;overflow:auto">' + rows.map(x => "<p><small class='muted'>" + esc(fmtDate(x.at, true)) + "</small> <b>" + esc(x.user) + "</b><br>" + esc(x.text || "").replace(/\n/g, "<br>") + (x.file ? "<br><small>📎 " + esc(x.file) + "</small>" : "") + "</p>").join("") + "</div>", [{ text: "Fechar", cls: "primary" }]);
        return;
      }
      modal("Resolver disputa nº " + d.id, '<div class="field"><label>Decisão (vai para o cliente e para a loja)</label><textarea class="input" id="dsRes" rows="3" maxlength="1000"></textarea></div>' +
        '<label class="check"><input type="radio" name="dsF" value="0" checked> Não marcar ninguém</label>' +
        (d.ticket ? '<label class="check"><input type="radio" name="dsF" value="' + d.ticket.customerId + '"> Marcar o cliente @' + esc(d.ticket.customer) + " como golpista</label>" : "") +
        (d.shopOwnerId ? '<label class="check"><input type="radio" name="dsF" value="' + d.shopOwnerId + '"> Marcar o dono da loja @' + esc(d.shopOwner) + " como golpista (a loja fica suspensa)</label>" : "") + '<div class="error-text"></div>',
        [{ text: "Cancelar", cls: "link" }, { text: "Resolver", cls: "primary", onClick: async back => {
          const f = +($('input[name="dsF"]:checked', back) || {}).value || 0;
          await Api.post("/api/admin/shop-disputes/" + d.id + "/resolve", { resolution: $("#dsRes", back).value.trim(), flagScammer: f > 0, scammerUserId: f || null });
          toast("Disputa resolvida.", true); loadTrust();
        } }]);
    });
    $("#scAdd", box).onclick = async () => { try { await Api.post("/api/admin/scam-flags", { username: $("#scU", box).value.trim(), reason: $("#scR", box).value.trim() }); toast("Conta marcada.", true); loadTrust(); } catch (e) { toast(e.message); } };
    $$("[data-sd]", box).forEach(b => b.onclick = async () => { try { await Api.del("/api/admin/scam-flags/" + b.closest("tr").dataset.s); loadTrust(); } catch (e) { toast(e.message); } });
  }

  // ── v7.30: VPS de voz fixa para um servidor ────────────────
  async function loadPins() {
    const box = $("#pinBox"); if (!box) return;
    let r;
    try { r = await Api.get("/api/admin/voice-pins"); } catch (e) { box.innerHTML = ""; return; }
    if (!r.nodes.length) { box.innerHTML = ""; return; }   // sem VPS de voz própria: nada para fixar
    const onDownTxt = { other: "vai para outra VPS", unavailable: '"Servidor privado indisponível"' };
    const nodeOpts = sel => r.nodes.map(n => '<option value="' + esc(n.name) + '"' + (n.name === sel ? " selected" : "") + ">" + esc(n.name) + (n.healthy ? "" : " (fora do ar)") + "</option>").join("");
    box.innerHTML = '<div class="panel"><h2>🎙️ VPS de voz fixa por servidor</h2><p class="muted">As salas de voz do servidor escolhido abrem sempre nesta VPS (sem as regras de "só Premium", "não receber salas novas" e reserva — só o máximo de pessoas). ' +
      'Os outros servidores continuam como sempre. Se ela cair: as salas vão para outra VPS, ou ninguém entra e aparece <i>"Servidor privado indisponível"</i> (nunca vai para o Tencent).</p>' +
      (r.pins.length ? '<table class="grid"><thead><tr><th>Servidor</th><th>VPS</th><th>Se cair</th><th></th></tr></thead><tbody>' +
        r.pins.map(p => '<tr data-sid="' + p.serverId + '"><td><b>' + esc(p.serverName) + "</b><small class='muted'> nº " + p.serverId + "</small></td><td>" + esc(p.node) + "</td><td>" + onDownTxt[p.onDown] + '</td><td><button class="btn sm" data-pin="del">Soltar</button></td></tr>').join("") + "</tbody></table>" : '<p class="muted small">Nenhum servidor com VPS fixa.</p>') +
      '<div class="form-grid" style="margin-top:12px"><div class="field"><label>Servidor (nº)</label><input class="input" id="pinSid" type="number" min="1" placeholder="ex.: 12"><small class="muted">O número aparece na lista abaixo.</small></div>' +
      '<div class="field"><label>VPS de voz</label><select class="input" id="pinNode">' + nodeOpts("") + "</select></div>" +
      '<div class="field"><label>Se a VPS cair</label><select class="input" id="pinDown"><option value="other">As salas vão para outra VPS</option><option value="unavailable">Ninguém entra: "Servidor privado indisponível"</option></select></div></div>' +
      '<div class="error-text" id="pinErr"></div><button class="btn primary" id="pinSave">Fixar VPS</button></div>';
    $("#pinSave").onclick = async () => {
      $("#pinErr").textContent = "";
      const sid = +$("#pinSid").value; if (!sid) { $("#pinErr").textContent = "Informe o número do servidor."; return; }
      try { await Api.put("/api/admin/voice-pins/" + sid, { node: $("#pinNode").value, onDown: $("#pinDown").value }); toast("VPS de voz fixada.", true); loadPins(); }
      catch (e) { $("#pinErr").textContent = e.message; }
    };
    $$("[data-pin=del]", box).forEach(b => b.onclick = async () => {
      const sid = +b.closest("tr").dataset.sid;
      try { await Api.put("/api/admin/voice-pins/" + sid, { node: "", onDown: "other" }); toast("O servidor voltou a usar qualquer VPS.", true); loadPins(); } catch (e) { toast(e.message); }
    });
  }
  async function loadServers() {
    const q = st.servers, box = $("#slist"); if (!box) return;
    let r;
    try { r = await Api.get("/api/admin/servers?take=50&skip=" + q.skip + "&q=" + encodeURIComponent(q.q)); }
    catch (e) { box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (!r.servers.length) { box.innerHTML = '<p class="muted">Nenhum servidor.</p>'; return; }
    box.innerHTML = '<table class="grid"><thead><tr><th>Servidor</th><th>Dono</th><th>Membros</th><th>Canais</th><th>Mensagens</th><th>Última mensagem</th><th>Criado</th><th></th></tr></thead><tbody>' +
      r.servers.map(s => '<tr data-id="' + s.id + '"><td><div class="u">' + avatar(s.id, s.name, s.iconUrl) + '<div class="nm"><b>' + esc(s.name) + "</b><small>nº " + s.id + (s.inVoice ? " • " + s.inVoice + " na voz" : "") + "</small></div></div></td>" +
        "<td>@" + esc(s.owner) + "</td><td>" + num(s.members) + "</td><td>" + num(s.channels) + "</td><td>" + num(s.messages) + "</td><td>" + esc(ago(s.lastMessageAt)) + "</td><td>" + esc(fmtDate(s.createdAt, false)) + "</td>" +
        '<td><div class="actions"><button class="btn danger sm" data-a="del">Excluir</button></div></td></tr>').join("") + "</tbody></table>" +
      '<div class="pager"><span>' + num(q.skip + 1) + "–" + num(q.skip + r.servers.length) + " de " + num(r.total) + '</span><span><button class="btn sm" id="sprev"' + (q.skip <= 0 ? " disabled" : "") + '>Anterior</button> <button class="btn sm" id="snext"' + (q.skip + 50 >= r.total ? " disabled" : "") + ">Próxima</button></span></div>";
    $("#sprev").onclick = () => { q.skip = Math.max(0, q.skip - 50); loadServers(); };
    $("#snext").onclick = () => { q.skip += 50; loadServers(); };
    $$("[data-a=del]", box).forEach(b => b.onclick = () => {
      const s = r.servers.find(x => x.id === +b.closest("tr").dataset.id);
      modal("Excluir " + s.name, '<p>Isso apaga o servidor <b>para todo mundo</b>: canais, mensagens, arquivos, cargos e emojis. Não dá para desfazer.</p><div class="field"><label>Digite o nome do servidor para confirmar</label><input class="input" id="cn"></div><div class="error-text"></div>',
        [{ text: "Cancelar", cls: "link" }, { text: "Excluir servidor", cls: "danger", onClick: async back => {
          if ($("#cn", back).value.trim() !== s.name) throw new Error("O nome digitado não confere.");
          await Api.del("/api/admin/servers/" + s.id); toast("Servidor excluído.", true); loadServers();
        } }]);
    });
  }

  // ── erros ──────────────────────────────────────────────────
  async function errors() {
    const pg = $("#pg"), q = st.errors;
    pg.innerHTML = "<h1>Erros</h1><p class='lead'>Erros que aconteceram nos apps, nas páginas e no próprio servidor (sem conteúdo de mensagens).</p>" +
      '<div class="toolbar"><input class="input" id="eq" placeholder="Filtrar pelo texto" value="' + esc(q.q) + '"><select class="input" id="es">' + [["", "Todas as origens"], ["app", "App"], ["page", "Páginas"], ["server", "Servidor"], ["csp", "Segurança (CSP)"]].map(([v, t]) => '<option value="' + v + '"' + (q.source === v ? " selected" : "") + ">" + t + "</option>").join("") +
      '</select><select class="input" id="ed">' + [[1, "24 horas"], [7, "7 dias"], [30, "30 dias"]].map(([v, t]) => '<option value="' + v + '"' + (q.days === v ? " selected" : "") + ">" + t + "</option>").join("") +
      '</select><button class="btn primary" id="ego">Filtrar</button><span style="flex:1"></span><button class="btn danger sm" id="eclear">Apagar todos</button></div><div class="panel scroll-x" id="elist"><p class="muted">Carregando...</p></div>';
    const go = () => { q.q = $("#eq").value.trim(); q.source = $("#es").value; q.days = +$("#ed").value; loadErrors(); };
    $("#ego").onclick = go; $("#es").onchange = go; $("#ed").onchange = go; $("#eq").addEventListener("keydown", e => { if (e.key === "Enter") go(); });
    $("#eclear").onclick = async () => { if (!await confirmBox("Apagar relatórios", "Apagar todos os relatórios de erro?", "Apagar", true)) return; try { await Api.del("/api/diagnostics/errors"); loadErrors(); } catch (e) { toast(e.message); } };
    loadErrors();
  }
  async function loadErrors() {
    const q = st.errors, box = $("#elist"); if (!box) return;
    let list;
    try { list = await Api.get("/api/diagnostics/errors?days=" + q.days + "&source=" + encodeURIComponent(q.source) + "&q=" + encodeURIComponent(q.q)); }
    catch (e) { box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (!list.length) { box.innerHTML = '<p class="muted">Nenhum erro nesse período. 🎉</p>'; return; }
    box.innerHTML = '<table class="grid"><thead><tr><th>Última vez</th><th>Vezes</th><th>Pessoas</th><th>Origem</th><th>Onde</th><th>Mensagem</th><th>Versão</th></tr></thead><tbody>' +
      list.map(e => '<tr class="err-row" data-id="' + e.id + '"><td>' + esc(ago(e.lastAt)) + "</td><td>" + num(e.count) + "</td><td>" + num(e.users) + "</td><td>" + esc(e.source) + "</td><td>" + esc(e.area) + '</td><td class="err-msg">' + esc(e.message) + "</td><td>" + esc(e.appVersion) + "</td></tr>").join("") + "</tbody></table>";
    $$(".err-row", box).forEach(r => r.onclick = () => errorDetail(+r.dataset.id));
  }
  async function errorDetail(id) {
    try {
      const e = await Api.get("/api/diagnostics/errors/" + id);
      const back = modal("Erro nº " + e.id, '<dl class="kv"><dt>Origem</dt><dd>' + esc(e.source + " • " + e.kind) + "</dd><dt>Onde</dt><dd>" + esc(e.area) + "</dd><dt>Vezes</dt><dd>" + num(e.count) + " (" + num(e.users) + " pessoas)</dd><dt>Primeira</dt><dd>" + esc(fmtDate(e.createdAt)) + "</dd><dt>Última</dt><dd>" + esc(fmtDate(e.lastAt)) + "</dd>" +
        "<dt>Versão</dt><dd>" + esc(e.appVersion || "—") + "</dd><dt>Sistema</dt><dd>" + esc(e.os || "—") + "</dd><dt>Usuário</dt><dd>" + esc(e.user || "—") + "</dd></dl>" +
        "<h4>Mensagem</h4><pre class='stack'>" + esc(e.message) + "</pre>" + (e.stack ? "<h4>Pilha</h4><pre class='stack'>" + esc(e.stack) + "</pre>" : "") + (e.context ? "<h4>O que o app estava fazendo</h4><pre class='stack'>" + esc(e.context) + "</pre>" : "") + (e.crumbs ? "<h4>Passos antes do erro</h4><pre class='stack'>" + esc(e.crumbs) + "</pre>" : ""),
        [{ text: "Apagar este", cls: "danger", onClick: async () => { await Api.del("/api/diagnostics/errors/" + id); loadErrors(); } }, { text: "Fechar" }]);
      $(".modal", back).classList.add("wide");
    } catch (ex) { toast(ex.message); }
  }

  boot();
})();
