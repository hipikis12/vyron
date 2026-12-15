// VYRON web (v5.9) — gerenciar servidor, canais, categorias, cargos, membros, emojis, integrações e auditoria.
// O servidor confere todas as permissões de novo; aqui só escondemos o que a pessoa não pode fazer.
"use strict";
(function () {
  const { Api, esc, fmtDate, mediaUrl } = window.Vy;
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => [...(r || document).querySelectorAll(s)];
  const A = () => window.VyApp;
  const P = { ManageChannels: 1, ManageMessages: 2, KickMembers: 4, BanMembers: 8, ModerateVoice: 16, ManageRoles: 32, ManageServer: 64, UseTv: 128 };
  const PERM_INFO = [
    [P.ManageServer, "Gerenciar servidor", "Nome, ícone, sala Ausente e emojis."],
    [P.ManageRoles, "Gerenciar cargos", "Criar/editar cargos abaixo do seu e dar ou tirar esses cargos."],
    [P.ManageChannels, "Gerenciar canais", "Criar, renomear, excluir canais e categorias; integrações."],
    [P.ManageMessages, "Gerenciar mensagens", "Apagar mensagens de outras pessoas, fixar e marcar todos com @all."],
    [P.KickMembers, "Expulsar membros", "Tirar pessoas do servidor (podem voltar com convite)."],
    [P.BanMembers, "Banir membros", "Tirar e impedir a volta com convites."],
    [P.ModerateVoice, "Moderar voz", "Silenciar, ensurdecer e desconectar nas salas de voz."],
    [P.UseTv, "Usar a TV", "Escolher canais, filmes e séries no canal de TV (app para Windows) e transmitir na sala de voz."]   // v6.25
  ];
  const ROLE_NAMES = { Owner: "Dono", Admin: "Admin", Moderator: "Moderador", Member: "Membro" };
  const rank = r => ({ Owner: 4, Admin: 3, Moderator: 2, Member: 1 }[r] || 0);
  const server = () => A().S.servers.find(s => s.id === A().S.serverId);
  const sid = () => A().S.serverId;
  const can = p => A().can(p);

  async function pickImage(maxBytes) {
    return new Promise(res => {
      const inp = document.createElement("input"); inp.type = "file"; inp.accept = "image/png,image/jpeg,image/gif,image/webp";
      inp.onchange = () => {
        const f = inp.files[0]; if (!f) return res(null);
        if (f.size > maxBytes) { A().toast("Imagem grande demais (máximo " + Math.round(maxBytes / 1024) + " KB)."); return res(null); }
        res(f);
      };
      inp.click();
    });
  }

  // ── menus de canal, categoria e membro ─────────────────────
  function channelMenu(cid, x, y) {
    const S = A().S, c = S.channels.find(ch => ch.id === cid); if (!c) return;
    const text = c.type !== "Voice";
    const items = [{ text: text ? "Abrir canal" : "Entrar na sala", onClick: () => A().openChannel(cid) }];
    items.push({ text: "Convidar para " + (text ? "o canal" : "a sala"), onClick: () => inviteTo(c) });
    items.push({ text: "Copiar nome do canal", onClick: () => copy(c.name) });
    if (can(P.ManageChannels)) {
      items.push("-");
      items.push({ text: "Renomear canal", onClick: () => renameChannel(c) });
      if (c.type === "Tv") items.push({ text: "Configurar TV (listas e +18)", onClick: () => window.VyApp.need("VyTv").then(m => m.openConfig(c), () => window.VyApp.toast("Não carregou. Tente de novo.")) });   // v6.23 • v7.85: sob demanda
      if (text) items.push({ text: "Integrações (webhooks e bots)", onClick: () => webhooks(c) });
      items.push({ text: "Excluir canal", danger: true, onClick: () => deleteChannel(c) });
    }
    A().openCtx(x, y, items);
  }
  function categoryMenu(catId, x, y) {
    if (!can(P.ManageChannels)) return;
    const cat = A().S.categories.find(c => c.id === catId); if (!cat) return;
    A().openCtx(x, y, [
      { text: "Renomear categoria", onClick: () => prompt1("Renomear categoria", "Nome", cat.name, 100, async v => { await Api.patch("/api/servers/" + sid() + "/categories/" + cat.id, { name: v }); await A().loadChannels(); }) },
      { text: "Excluir categoria", danger: true, onClick: async () => {
        if (!await A().confirmBox("Excluir categoria", "Excluir \"" + cat.name + "\"? Os canais dela continuam, só ficam sem categoria.", "Excluir", true)) return;
        try { await Api.del("/api/servers/" + sid() + "/categories/" + cat.id); await A().loadChannels(); } catch (e) { A().toast(e.message); }
      } }
    ]);
  }
  // v7.36: o menu da pessoa agora é um só (app.js › userMenu); aqui ficam os itens de moderação do servidor
  function memberMenu(uid, x, y) { A().userMenu(uid, x, y); }
  function outranks(uid) {
    const S = A().S, m = S.members.find(z => z.userId === uid), me = S.members.find(z => z.userId === S.me.id);
    if (!m || !me) return false;
    if (uid === S.me.id) return true;
    return m.role !== "Owner" && (me.role === "Owner" || rank(me.role) > rank(m.role));
  }
  function memberModItems(uid) {
    const S = A().S, m = S.members.find(z => z.userId === uid); if (!m) return [];
    const me = S.members.find(z => z.userId === S.me.id);
    const items = [];
    const above = me && (rank(me.role) > rank(m.role) || me.role === "Owner");
    if (uid !== S.me.id && m.role !== "Owner") {
      const mod = [];
      if (can(P.ManageRoles)) mod.push({ text: "Cargos...", onClick: () => memberRoles(m) });
      if (me && rank(me.role) >= 3 && above) mod.push({ text: "Cargo base...", onClick: () => baseRole(m) });
      if (can(P.KickMembers) && above) mod.push({ text: "⏱ Silenciar " + m.displayName + "...", onClick: () => timeoutMember(m) });   // v6.3
      if (can(P.ManageMessages)) mod.push({ text: "Ver ficha de moderação", onClick: () => showRecord(uid, m.displayName) });
      if (can(P.KickMembers) && above) mod.push({ text: "Expulsar " + m.displayName, danger: true, onClick: () => kick(m) });
      if (can(P.BanMembers) && above) mod.push({ text: "Banir " + m.displayName, danger: true, onClick: () => ban(m) });
      if (mod.length) items.push(...mod);
    }
    return items;
  }
  async function copy(t) { try { await navigator.clipboard.writeText(t); A().toast("Copiado.", true); } catch (e) { A().toast("Não foi possível copiar."); } }

  function prompt1(title, label, value, max, onSave) {
    A().modal(title, '<div class="field"><label>' + esc(label) + '</label><input class="input" id="p1" maxlength="' + max + '" value="' + esc(value || "") + '"></div><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async b => { const v = $("#p1", b).value.trim(); if (!v) throw new Error("Escreva um nome."); await onSave(v); } }]);
  }

  async function inviteTo(c) {
    try {
      const inv = await Api.post("/api/servers/" + sid() + "/invites", { expiresInHours: 24, maxUses: 0, channelId: c.id });
      A().modal("Convite para " + (c.type === "Voice" ? "🔊 " : "#") + c.name, '<p class="muted">Quem entrar com este código cai direto ' + (c.type === "Voice" ? "na sala" : "no canal") + '. Vale por 24 horas.</p><div class="field"><label>Código</label><input class="input" readonly value="' + esc(inv.code) + '"></div>',
        [{ text: "Copiar código", cls: "primary", onClick: async () => { await copy(inv.code); } }]);
    } catch (e) { A().toast(e.message); }
  }
  function renameChannel(c) {
    prompt1("Renomear canal", "Nome do canal", c.name, 100, async v => { await Api.patch("/api/servers/" + sid() + "/channels/" + c.id, { name: v }); await A().loadChannels(); });
  }
  async function deleteChannel(c) {
    if (!await A().confirmBox("Excluir canal", "Excluir " + (c.type === "Voice" ? "a sala " : "#") + c.name + "? As mensagens e arquivos dele serão apagados. Não dá para desfazer.", "Excluir canal", true)) return;
    try {
      await Api.del("/api/servers/" + sid() + "/channels/" + c.id);
      const S = A().S; await A().loadChannels();
      if (S.channelId === c.id) { const next = S.channels.find(x => x.type !== "Voice"); if (next) A().openChannel(next.id); }
    } catch (e) { A().toast(e.message); }
  }
  function newCategory() {
    prompt1("Criar categoria", "Nome da categoria", "", 100, async v => { await Api.post("/api/servers/" + sid() + "/categories", { name: v }); await A().loadChannels(); });
  }

  async function kick(m) {
    if (!await A().confirmBox("Expulsar " + m.displayName, "Tirar @" + m.username + " do servidor? A pessoa pode voltar com um convite.", "Expulsar", true)) return;
    try { await Api.del("/api/servers/" + sid() + "/members/" + m.userId); A().toast("Expulso.", true); await A().loadMembers(); } catch (e) { A().toast(e.message); }
  }
  function ban(m) {
    A().modal("Banir " + m.displayName, '<p>@' + esc(m.username) + ' sai do servidor e não consegue voltar com convites.</p><div class="field"><label>Motivo (opcional, fica no registro de auditoria)</label><input class="input" id="br" maxlength="200"></div><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Banir", cls: "danger", onClick: async b => { await Api.post("/api/servers/" + sid() + "/bans/" + m.userId, { reason: $("#br", b).value.trim() }); A().toast("Banido.", true); await A().loadMembers(); } }]);
  }
  function baseRole(m) {
    const meOwner = (server() || {}).role === "Owner";
    const opts = [["Member", "Membro — só as permissões dos cargos personalizados"], ["Moderator", "Moderador — mensagens, expulsar, banir e moderar voz"]].concat(meOwner ? [["Admin", "Admin — todas as permissões, abaixo só do dono"]] : []);
    A().modal("Cargo base de " + m.displayName, opts.map(([v, t]) => '<label class="check" style="margin:8px 0"><input type="radio" name="br" value="' + v + '"' + (m.role === v ? " checked" : "") + "> " + esc(t) + "</label>").join("") + '<div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async b => { const v = ($("input[name=br]:checked", b) || {}).value; if (!v || v === m.role) return; await Api.patch("/api/servers/" + sid() + "/members/" + m.userId + "/role", { role: v }); await A().loadMembers(); } }]);
  }
  async function memberRoles(m) {
    let roles;
    try { roles = await Api.get("/api/servers/" + sid() + "/roles"); } catch (e) { A().toast(e.message); return; }
    if (!roles.length) { A().toast("Este servidor ainda não tem cargos personalizados. Crie em Configurações do servidor › Cargos."); return; }
    const has = new Set(m.roleIds || []);
    A().modal("Cargos de " + m.displayName, roles.map(r => '<label class="check" style="margin:8px 0"><input type="checkbox" value="' + r.id + '"' + (has.has(r.id) ? " checked" : "") + '> <span style="color:' + esc(r.color || "var(--text)") + ';font-weight:600">' + esc(r.name) + "</span></label>").join("") + '<div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async b => { const ids = $$("input[type=checkbox]:checked", b).map(x => +x.value); await Api.put("/api/servers/" + sid() + "/members/" + m.userId + "/roles", { roleIds: ids }); await A().loadMembers(); } }]);
  }

  // ── integrações (webhooks e bots) ──────────────────────────
  async function webhooks(c) {
    const back = A().modal("Integrações de #" + c.name, '<p class="muted" style="margin-top:0">Webhook: outros sistemas mandam avisos para este canal. Bot: comandos como <code>!ping</code> vão para o endereço do seu bot. ' +
      '<a href="/ajuda/#bots" target="_blank" rel="noopener">Como criar bots</a></p><div id="whList">' + A().skelBlock(3) + '</div>',
      [{ text: "Novo webhook", cls: "primary", onClick: () => { editHook(c, null); return false; } }, { text: "Fechar" }], { wide: true });
    back.dataset.cid = c.id;
    await loadHooks(back, c);
  }
  async function loadHooks(back, c) {
    const box = $("#whList", back); if (!box) return;
    let list;
    try { list = await Api.get("/api/channels/" + c.id + "/webhooks"); } catch (e) { box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (!list.length) { box.innerHTML = '<div class="empty">Nenhuma integração ainda.<br>Crie um webhook para receber avisos do GitHub, de um monitoramento ou de um script.</div>'; return; }
    box.innerHTML = list.map(h => '<div class="card" data-id="' + h.id + '"><div class="row"><div><div class="val" style="font-weight:700">' + esc(h.name) + '</div><div class="muted small">' +
      (h.lastUsedAt ? "último aviso " + esc(fmtDate(h.lastUsedAt)) : "ainda não usado") + " • " + (h.outgoingUrl ? "bot: comandos <code>" + esc(h.commandPrefix) + "…</code> → " + esc(h.outgoingUrl) : "sem bot (só recebe avisos)") + "</div></div></div>" +
      '<div style="display:flex;gap:6px;flex-wrap:wrap"><button class="btn sm" data-h="url">Gerar nova URL</button><button class="btn sm" data-h="test">Testar</button><button class="btn sm" data-h="edit">Editar</button><button class="btn sm danger" data-h="del">Excluir</button></div></div>').join("");
    $$("[data-h]", box).forEach(b => b.onclick = async () => {
      const h = list.find(x => x.id === +b.closest(".card").dataset.id);
      try {
        switch (b.dataset.h) {
          case "url":
            if (!await A().confirmBox("Gerar nova URL", "A URL atual para de funcionar na hora (use se ela vazou). Continuar?", "Gerar nova URL")) return;
            showUrl((await Api.patch("/api/webhooks/" + h.id, { regenerateToken: true })).url, false); break;
          case "test": await Api.post("/api/webhooks/" + h.id + "/test"); A().toast("Mensagem de teste enviada para o canal.", true); await loadHooks(back, c); break;
          case "edit": editHook(c, h, () => loadHooks(back, c)); break;
          case "del":
            if (!await A().confirmBox("Excluir " + h.name, "Os sistemas que usam esta URL vão parar de conseguir avisar o canal.", "Excluir", true)) return;
            await Api.del("/api/webhooks/" + h.id); await loadHooks(back, c); break;
        }
      } catch (e) { A().toast(e.message); }
    });
  }
  function showUrl(url, created) {
    if (!url) return;
    A().modal(created ? "Webhook criado" : "Nova URL do webhook", '<p>Copie e guarde: por segurança ela <b>não aparece de novo</b>.</p><div class="field"><label>URL do webhook (secreta)</label><input class="input" readonly value="' + esc(url) + '"></div>' +
      '<p class="muted small">Teste com: <code>curl -d "Olá do webhook" "' + esc(url) + '"</code></p>',
      [{ text: "Copiar URL", cls: "primary", onClick: async () => { await copy(url); return false; } }, { text: "Pronto" }]);
  }
  function editHook(c, h, after) {
    A().modal(h ? "Editar " + h.name : "Novo webhook",
      '<div class="field"><label>Nome (aparece nas mensagens)</label><input class="input" id="wn" maxlength="40" value="' + esc(h ? h.name : "") + '" placeholder="Ex.: GitHub, Monitor, Deploy"></div>' +
      '<div class="field"><label>Endereço do bot (opcional, https)</label><input class="input" id="wu" maxlength="500" value="' + esc(h ? h.outgoingUrl : "") + '" placeholder="https://meubot.exemplo.com/vyron"></div>' +
      '<p class="hint">Quando alguém escrever uma mensagem que começa com o prefixo, o VYRON envia um POST em JSON para este endereço.</p>' +
      '<div class="field"><label>Prefixo dos comandos</label><input class="input" id="wp" maxlength="5" value="' + esc(h ? h.commandPrefix : "!") + '"></div>' +
      (h && h.outgoingSecret ? '<div class="field"><label>Chave de assinatura (X-Vyron-Signature, HMAC-SHA256)</label><input class="input" readonly value="' + esc(h.outgoingSecret) + '"></div><label class="check"><input type="checkbox" id="wr"> Gerar uma nova chave de assinatura</label>' : "") +
      '<div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async b => {
        const name = $("#wn", b).value.trim(), url = $("#wu", b).value.trim(), prefix = $("#wp", b).value.trim() || "!";
        if (!name) throw new Error("Dê um nome ao webhook.");
        if (url && !/^https:\/\//i.test(url)) throw new Error("O endereço do bot precisa começar com https://");
        if (h) { await Api.patch("/api/webhooks/" + h.id, { name, outgoingUrl: url, commandPrefix: prefix, regenerateSecret: !!($("#wr", b) || {}).checked }); }
        else { const r = await Api.post("/api/channels/" + c.id + "/webhooks", { name, outgoingUrl: url, commandPrefix: prefix }); setTimeout(() => showUrl(r.url, true), 50); }
        const list = document.querySelector('.modal-back[data-cid="' + c.id + '"]'); if (list) await loadHooks(list, c);
        if (after) after();
      } }]);
  }

  // ── configurações do servidor ──────────────────────────────
  function openServerSettings(section) {
    const s = server(); if (!s) return;
    const S = A().S, me = S.members.find(z => z.userId === S.me.id);
    const secs = [["overview", "Visão geral"], ["roles", "Cargos"], ["members", "Membros"], ["emojis", "Emojis"], ["alerts", "Avisos e arquivos"]];   // v6.22
    if (me && (rank(me.role) >= 2 || can(P.ManageServer) || can(P.KickMembers) || can(P.BanMembers) || can(P.ManageRoles))) secs.push(["audit", "Registro de auditoria"]);
    if (can(P.ManageMessages)) secs.push(["reports", "⚑ Denúncias"], ["sanctions", "⏱ Punições"]);          // v6.3: moderação
    if (can(P.ManageServer)) secs.push(["filter", "🛡️ Filtro de palavras"]);
    if (window.VyShop && (can(P.ManageServer) || can(P.ManageMessages))) secs.push(["shop", "🛍️ Loja"]);   // v7.31
    if (s.role === "Owner" && S.billing && S.billing.serverTencent) secs.push(["tencent", "Tencent próprio"]);   // v6.0: só na web
    if (s.role === "Owner") secs.push(["delete", "Excluir servidor"]);
    const back = A().modal("Configurações do servidor", '<div class="settings"><nav>' + secs.map(([k, t]) => '<button data-sec="' + k + '"' + (k === "delete" ? ' style="color:var(--red)"' : "") + ">" + esc(t) + "</button>").join("") +
      '</nav><section id="ssSec"></section></div>', [], { wide: true, sub: s.name });
    const show = k => {
      $$("nav button", back).forEach(b => b.classList.toggle("active", b.dataset.sec === k));
      const box = $("#ssSec", back);
      ({ overview, roles, members, emojis, alerts, audit, tencent, reports, sanctions, filter, shop: b2 => window.VyShop.manage(b2, s.id), delete: del })[k](box, back);
    };
    A().sectionNav(back, show, secs.some(x => x[0] === section) ? section : null, "overview");   // v6.88: no celular, lista → página (como as Configurações)
  }

  // v6.22: aviso "alguém entrou numa sala de voz" (todas as salas ou só algumas) e prazo dos arquivos do servidor
  async function alerts(box) {
    const s = server(), ok = can(P.ManageServer), S = A().S;
    box.innerHTML = "<h3>Avisos e arquivos</h3>" + A().skelBlock(3) + "";
    let d;
    try { d = await Api.get("/api/servers/" + s.id + "/alerts"); } catch (e) { box.innerHTML = '<h3>Avisos e arquivos</h3><p class="error-text">' + esc(e.message) + "</p>"; return; }
    const voices = S.channels.filter(c => c.type === "Voice"), only = new Set(d.channelIds || []);
    const days = d.retentionChoices || [0, 1, 3, 7, 15, 30, 60, 90, 180, 365];
    const dl = n => n === 0 ? "Nunca apagar" : n === 1 ? "Apagar arquivos com mais de 1 dia" : "Apagar arquivos com mais de " + n + " dias";
    const dis = ok ? "" : " disabled";
    box.innerHTML = '<h3>Avisos e arquivos</h3>' +
      '<div class="card"><label class="check"><input type="checkbox" id="alOn"' + (d.enabled ? " checked" : "") + dis + "> <b>Avisar os membros quando alguém entrar numa sala de voz</b></label>" +
      '<p class="muted small">Cada pessoa escolhe no menu do servidor (⌄): quando a sala abrir (padrão), toda entrada, só amigos ou desligado. Chega no app (bandeja), na web e no celular com as notificações ligadas. Sem spam: no máximo um aviso por sala a cada 10 minutos.</p>' +
      (voices.length ? '<div class="muted small" style="margin:8px 0 4px">Salas com aviso (nenhuma marcada = todas):</div>' + voices.map(v => '<label class="check"><input type="checkbox" class="alCh" value="' + v.id + '"' + (only.has(v.id) ? " checked" : "") + dis + "> 🔊 " + esc(v.name) + "</label>").join("") : "") + "</div>" +
      '<div class="field"><label>Prazo dos arquivos</label><select class="input" id="flDays"' + dis + ">" + days.map(n => '<option value="' + n + '"' + (n === (d.retentionDays || 0) ? " selected" : "") + ">" + dl(n) + "</option>").join("") + "</select>" +
      '<small class="muted">Fotos, vídeos, áudios e arquivos mais velhos que isso são apagados de todos os canais (o texto fica). Quem envia também pode escolher um prazo menor ou "apagar depois que baixarem".</small></div>' +
      // v7.25: executáveis — sempre com aviso no chat; o dono pode bloquear o envio nos canais
      '<div class="field"><label class="check"><input type="checkbox" id="flExec"' + (d.blockExecutables ? " checked" : "") + dis + "> <b>Bloquear arquivos executáveis nos canais</b></label>" +
      '<small class="muted">.exe, .msi, .bat, .ps1, .apk e parecidos. Desligado, eles podem ser enviados, mas aparecem com o aviso "só abra se confiar em quem mandou". Não vale para mensagens diretas.</small></div>' +
      '<div class="error-text" id="alErr"></div>' + (ok ? '<button class="btn success" id="alSave">Salvar alterações</button>' : '<p class="muted">Você precisa da permissão Gerenciar servidor para mudar estas opções.</p>');
    if (!ok) return;
    $("#alSave", box).onclick = async () => {
      const err = $("#alErr", box); err.textContent = "";
      try {
        const ids = $$(".alCh", box).filter(x => x.checked).map(x => +x.value);
        await Api.put("/api/servers/" + s.id + "/alerts", { enabled: $("#alOn", box).checked, channelIds: ids });
        const nd = +$("#flDays", box).value;
        const nx = $("#flExec", box).checked;
        if (nd !== (d.retentionDays || 0) || nx !== !!d.blockExecutables) await Api.put("/api/servers/" + s.id + "/files", { retentionDays: nd, blockExecutables: nx });
        d.retentionDays = nd; d.blockExecutables = nx;
        await A().loadServers(); A().toast("Alterações salvas.", true);
      } catch (e) { err.textContent = e.message; }
    };
  }

  // v6.0: servidor com o Tencent do dono (salas 100% Tencent, pagas por ele). A chave fica cifrada no servidor.
  async function tencent(box) {
    const s = server();
    box.innerHTML = "<h3>Tencent próprio</h3>" + A().skelBlock(3) + "";
    let t; try { t = await Api.get("/api/servers/" + s.id + "/tencent"); } catch (e) { box.innerHTML = '<h3>Tencent próprio</h3><p class="error-text">' + esc(e.message) + "</p>"; return; }
    const tier = t.tier || {};
    box.innerHTML = "<h3>Tencent próprio</h3>" +
      '<p class="muted">Use a sua conta do Tencent Cloud (TRTC): todas as salas de voz deste servidor passam a rodar 100% no Tencent, com o seu aplicativo — você paga os minutos direto para a Tencent. Funciona em todos os apps do VYRON (a versão web não entra em salas do Tencent).</p>' +
      (t.requiresPremium && !t.ownerPremium ? '<div class="note warn">Ligar o Tencent próprio é do <b>Premium</b>. <a id="tcPrem">Ver planos</a></div>' : "") +
      '<div class="card"><label class="check"><input type="checkbox" id="tcOn"' + (t.enabled ? " checked" : "") + "> Usar o meu Tencent nas salas deste servidor</label>" +
      '<div class="field"><label>SDKAppID</label><input class="input" id="tcApp" inputmode="numeric" placeholder="ex.: 20012345" value="' + (t.appId || "") + '"></div>' +
      '<div class="field"><label>Chave secreta (SDKSecretKey)</label><input class="input" id="tcKey" type="password" autocomplete="off" placeholder="' + (t.hasKey ? "•••••••• (guardada — deixe vazio para manter)" : "cole a chave do console do TRTC") + '"></div>' +
      '<p class="muted small">Onde achar: console.trtc.io → Applications → Manage → Basic Information → SDKAppID e SDKSecretKey. <a href="/ajuda/#tencent" target="_blank" rel="noopener">Passo a passo completo</a>. A chave fica guardada cifrada e nunca é mostrada de novo.</p>' +
      '<label class="check"><input type="checkbox" id="tcStrict"' + (t.strict ? " checked" : "") + "> Permissões protegidas (controle avançado de permissões ligado no meu console)</label>" +
      '<p class="muted small">Marcado, cada entrada leva um passe dizendo o que a pessoa pode enviar — o próprio Tencent recusa câmera/tela fora do que está liberado. Marque e salve <b>antes</b> de ligar no console (Recursos avançados → Controle avançado de permissões); para desligar, desligue no console primeiro. Apps anteriores à 6.1 não entram com isto marcado.</p>' +
      '<div class="error-text" id="tcErr"></div><div style="display:flex;gap:8px;flex-wrap:wrap"><button class="btn success" id="tcSave">Salvar</button>' + (t.hasKey ? '<button class="btn danger" id="tcDel">Remover</button>' : "") + "</div></div>" +
      '<div class="card"><b>Neste mês:</b> ' + (t.monthMinutes || 0).toLocaleString("pt-BR") + ' minutos de pessoas nas salas (contagem do VYRON; o valor oficial está no console da Tencent).' +
      '<p class="muted small" style="margin:8px 0 0">Nas salas deste servidor, os membros podem: ' + [tier.camera && "câmera", tier.screen && "tela até " + tier.maxQuality, tier.watchHQ && "assistir em HD"].filter(Boolean).join(", ") + ".</p></div>";
    const p = $("#tcPrem", box); if (p) p.onclick = () => { A().openPremium && A().openPremium(); };
    $("#tcSave", box).onclick = async () => {
      const err = $("#tcErr", box); err.textContent = "";
      const appId = $("#tcApp", box).value.trim(), key = $("#tcKey", box).value.trim();
      try {
        await Api.put("/api/servers/" + s.id + "/tencent", { enabled: $("#tcOn", box).checked, appId: appId ? +appId : null, secretKey: key || null, strict: $("#tcStrict", box).checked });
        A().toast("Tencent próprio salvo. As salas com gente reconectam sozinhas.", true); tencent(box);
      } catch (e) { err.textContent = e.message; }
    };
    const d = $("#tcDel", box); if (d) d.onclick = async () => {
      if (!(await A().confirmBox("Tencent próprio", "Remover o SDKAppID e a chave? As salas voltam a usar o servidor de voz do VYRON.", "Remover", true))) return;
      try { await Api.del("/api/servers/" + s.id + "/tencent"); tencent(box); } catch (e) { A().toast(e.message); }
    };
  }

  /** v6.11: quanto o servidor já usa do espaço de arquivos (o limite é do plano do dono). */
  async function storageInfo(id, el) {
    if (!el) return;
    try {
      const r = await Api.get("/api/servers/" + id + "/storage");
      const gb = b => b >= 1073741824 ? (b / 1073741824).toFixed(1).replace(".", ",") + " GB" : Math.round(b / 1048576) + " MB";
      if (r.limitBytes == null) { el.textContent = gb(r.usedBytes) + " usados (sem limite)."; return; }
      const pct = Math.min(100, Math.round(r.usedBytes / r.limitBytes * 100));
      el.innerHTML = '<div class="meter"><i style="width:' + pct + '%;background:' + (pct >= 90 ? "var(--red)" : pct >= 75 ? "#f0b232" : "var(--accent)") + '"></i></div>' +
        esc(gb(r.usedBytes) + " de " + gb(r.limitBytes) + " (" + pct + "%)") + (pct >= 75 ? " — apague arquivos antigos" + (A().S.billing && A().S.billing.plansOn ? " ou assine o 💎 Premium para ter mais espaço" : "") + "." : "");
    } catch (e) { el.textContent = "—"; }
  }

  function overview(box, back) {
    const s = server(), S = A().S, ok = can(P.ManageServer);
    const voices = S.channels.filter(c => c.type === "Voice");
    const times = [[1, "1 minuto"], [5, "5 minutos"], [10, "10 minutos"], [15, "15 minutos"], [30, "30 minutos"], [60, "1 hora"], [0, "Nunca mover sozinho"]];
    const icon = mediaUrl(s.iconUrl);
    box.innerHTML = '<h3>Visão geral</h3><div class="card" style="display:flex;gap:16px;align-items:center"><div class="av" style="width:80px;height:80px;border-radius:24px;font-size:28px;background:var(--accent)">' + (icon ? '<img src="' + esc(icon) + '" alt="">' : esc(A().initials(s.name))) + "</div>" +
      (ok ? '<div style="display:flex;gap:8px;flex-wrap:wrap"><button class="btn primary sm" id="icUp">Trocar ícone</button>' + (icon ? '<button class="btn sm" id="icDel">Remover</button>' : "") + "</div>" : "") + "</div>" +
      '<div class="field"><label>Nome do servidor</label><input class="input" id="svName" maxlength="100" value="' + esc(s.name) + '"' + (ok ? "" : " disabled") + "></div>" +
      '<div class="field"><label>Sala Ausente</label><select class="input" id="afkCh"' + (ok ? "" : " disabled") + '><option value="">Nenhuma</option>' + voices.map(v => '<option value="' + v.id + '"' + (s.afkChannelId === v.id ? " selected" : "") + ">🔊 " + esc(v.name) + "</option>").join("") + "</select></div>" +
      '<div class="field"><label>Mover para a Ausente depois de</label><select class="input" id="afkT"' + (ok ? "" : " disabled") + ">" + times.map(([m, t]) => '<option value="' + m + '"' + ((s.afkTimeoutMinutes ?? 10) === m ? " selected" : "") + ">" + t + "</option>").join("") + "</select></div>" +
      '<div class="field"><label>Espaço de arquivos</label><div id="svStore" class="muted small">Carregando...</div></div>' +   // v6.11
      '<div class="error-text" id="ovErr"></div>' + (ok ? '<button class="btn success" id="ovSave">Salvar alterações</button>' : '<p class="muted">Você precisa da permissão Gerenciar servidor para mudar estas opções.</p>');
    storageInfo(s.id, $("#svStore", box));
    if (!ok) return;
    $("#icUp", box).onclick = async () => {
      const f = await pickImage(A().S.limits.maxImageMB * 1048576); if (!f) return;
      const form = new FormData(); form.append("file", f, f.name);
      try { const r = await Api.upload("/api/servers/" + s.id + "/icon", form); s.iconUrl = (r && r.iconUrl) || s.iconUrl; await A().loadServers(); overview(box, back); A().toast("Ícone atualizado.", true); } catch (e) { A().toast(e.message); }
    };
    const d = $("#icDel", box); if (d) d.onclick = async () => { try { await Api.del("/api/servers/" + s.id + "/icon"); s.iconUrl = ""; await A().loadServers(); overview(box, back); } catch (e) { A().toast(e.message); } };
    $("#ovSave", box).onclick = async () => {
      const err = $("#ovErr", box); err.textContent = "";
      try {
        const name = $("#svName", box).value.trim(); if (!name) throw new Error("Dê um nome ao servidor.");
        if (name !== s.name) { await Api.patch("/api/servers/" + s.id, { name }); s.name = name; }
        const afk = $("#afkCh", box).value ? +$("#afkCh", box).value : null, mins = +$("#afkT", box).value;
        if (voices.length && (afk !== (s.afkChannelId ?? null) || mins !== (s.afkTimeoutMinutes ?? 10))) { await Api.put("/api/servers/" + s.id + "/afk", { channelId: afk, timeoutMinutes: mins }); s.afkChannelId = afk; s.afkTimeoutMinutes = mins; }
        await A().loadServers(); A().toast("Alterações salvas.", true);
        const head = document.querySelector("#sideHead span"); if (head) head.textContent = name;
      } catch (e) { err.textContent = e.message; }
    };
  }

  async function roles(box) {
    const ok = can(P.ManageRoles), S = A().S;
    box.innerHTML = '<h3>Cargos</h3><p class="muted">Cargos dão cor ao nome e permissões extras. Os de cima mandam nos de baixo.</p>' + (ok ? '<button class="btn primary sm" id="rNew" style="margin-bottom:12px">Criar cargo</button>' : "") + '<div id="rList">' + A().skelBlock(3) + '</div>';
    let list;
    try { list = await Api.get("/api/servers/" + sid() + "/roles"); } catch (e) { $("#rList", box).innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    const me = S.members.find(z => z.userId === S.me.id), admin = me && rank(me.role) >= 3;
    $("#rList", box).innerHTML = list.length ? list.map((r, i) => '<div class="card" data-id="' + r.id + '" style="display:flex;align-items:center;gap:10px;padding:10px 14px"><span style="width:14px;height:14px;border-radius:50%;background:' + esc(r.color || "#80848e") + ';flex:none"></span>' +
      '<div style="flex:1;min-width:0"><b style="color:' + esc(r.color || "var(--text)") + '">' + esc(r.name) + '</b><div class="muted small">' + r.members + (r.members === 1 ? " membro" : " membros") + (r.hoist ? " • aparece separado" : "") + "</div></div>" +
      (admin ? '<button class="btn sm" data-r="up"' + (i === 0 ? " disabled" : "") + ">▲</button><button class=\"btn sm\" data-r=\"down\"" + (i === list.length - 1 ? " disabled" : "") + ">▼</button>" : "") +
      (ok ? '<button class="btn sm" data-r="edit">Editar</button><button class="btn sm danger" data-r="del">Excluir</button>' : "") + "</div>").join("")
      : '<div class="empty">Nenhum cargo personalizado ainda.</div>';
    if (ok) $("#rNew", box).onclick = () => roleEditor(null, () => roles(box));
    $$("[data-r]", box).forEach(b => b.onclick = async () => {
      const id = +b.closest(".card").dataset.id, r = list.find(x => x.id === id);
      try {
        if (b.dataset.r === "edit") roleEditor(r, () => roles(box));
        else if (b.dataset.r === "del") { if (!await A().confirmBox("Excluir cargo", "Excluir o cargo " + r.name + "? Quem tem o cargo perde as permissões dele.", "Excluir", true)) return; await Api.del("/api/servers/" + sid() + "/roles/" + id); roles(box); }
        else {
          const ids = list.map(x => x.id), i = ids.indexOf(id), j = b.dataset.r === "up" ? i - 1 : i + 1;
          [ids[i], ids[j]] = [ids[j], ids[i]];
          await Api.put("/api/servers/" + sid() + "/roles/order", { roleIds: ids }); roles(box);
        }
        A().loadMembers();
      } catch (e) { A().toast(e.message); }
    });
  }
  function roleEditor(r, after) {
    const perms = r ? r.permissions : 0;
    A().modal(r ? "Editar cargo" : "Criar cargo",
      '<div class="field"><label>Nome</label><input class="input" id="rn" maxlength="100" value="' + esc(r ? r.name : "novo cargo") + '"></div>' +
      '<div class="field"><label>Cor</label><div style="display:flex;gap:10px;align-items:center"><input type="color" id="rc" value="' + esc(r && r.color ? r.color : "#e5222e") + '" style="width:48px;height:36px;border:0;background:none;padding:0">' +
      '<label class="check"><input type="checkbox" id="rnc"' + (r && !r.color ? " checked" : "") + "> Sem cor</label></div></div>" +
      '<label class="check" style="margin-bottom:12px"><input type="checkbox" id="rh"' + (r && r.hoist ? " checked" : "") + "> Mostrar separado na lista de membros</label>" +
      '<div class="field"><label>Permissões</label>' + PERM_INFO.map(([v, t, d]) => '<label class="check" style="margin:6px 0;align-items:flex-start"><input type="checkbox" value="' + v + '"' + ((perms & v) === v ? " checked" : "") + ' style="margin-top:4px"> <span><b style="color:var(--text)">' + t + '</b><br><small class="muted">' + d + "</small></span></label>").join("") + "</div>" +
      '<div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async b => {
        const body = { name: $("#rn", b).value.trim() || "novo cargo", color: $("#rnc", b).checked ? "" : $("#rc", b).value.toUpperCase(), hoist: $("#rh", b).checked,
          permissions: $$(".field input[type=checkbox][value]", b).filter(x => x.checked).reduce((a, x) => a | +x.value, 0) };
        if (r) await Api.patch("/api/servers/" + sid() + "/roles/" + r.id, body); else await Api.post("/api/servers/" + sid() + "/roles", body);
        if (after) after();
      } }]);
  }

  async function members(box) {
    await A().loadMembers();
    const S = A().S, me = S.members.find(z => z.userId === S.me.id);
    let roleList = [];
    try { roleList = await Api.get("/api/servers/" + sid() + "/roles"); } catch (e) {}
    const roleName = id => (roleList.find(r => r.id === id) || {}).name;
    box.innerHTML = '<h3>Membros — ' + S.members.length + '</h3><div class="field"><input class="input" id="mq" placeholder="Filtrar pelo nome"></div><div id="mList"></div>';
    const render = () => {
      const q = ($("#mq", box).value || "").toLowerCase();
      $("#mList", box).innerHTML = S.members.filter(m => !q || m.displayName.toLowerCase().includes(q) || m.username.toLowerCase().includes(q)).map(m =>
        '<div class="card" data-uid="' + m.userId + '" style="display:flex;align-items:center;gap:10px;padding:10px 14px">' + A().avatar(m.userId, m.displayName, m.avatarUrl) +
        '<div style="flex:1;min-width:0"><b style="color:var(--text)">' + esc(m.displayName) + '</b> <span class="muted small">@' + esc(m.username) + '</span><div class="muted small">' + esc(ROLE_NAMES[m.role] || m.role) +
        (m.roleIds && m.roleIds.length ? " • " + m.roleIds.map(roleName).filter(Boolean).map(esc).join(", ") : "") + "</div></div>" +
        (m.userId !== S.me.id && m.role !== "Owner" ? '<button class="btn sm" data-m="menu">Ações ▾</button>' : "") + "</div>").join("") || '<p class="muted">Ninguém com esse nome.</p>';
      $$("[data-m=menu]", box).forEach(b => b.onclick = () => { const r = b.getBoundingClientRect(); memberMenu(+b.closest(".card").dataset.uid, r.left - 120, r.bottom + 4); });
    };
    $("#mq", box).oninput = render;
    render();
    void me;
  }

  async function emojis(box) {
    const ok = can(P.ManageServer);
    box.innerHTML = '<h3>Emojis</h3><p class="muted">Use escrevendo <code>:nome:</code> nas mensagens e nas reações. PNG, JPG, GIF ou WEBP de até ' + A().S.limits.maxEmojiKB + ' KB (ideal 128×128). Até 50 por servidor.</p>' +
      (ok ? '<div style="display:flex;gap:8px;align-items:flex-end;margin-bottom:12px"><div class="field" style="flex:1;margin:0"><label>Nome do emoji</label><input class="input" id="en" maxlength="32" placeholder="festa_boa"></div><button class="btn primary" id="eUp">Escolher imagem e enviar</button></div><div class="error-text" id="eErr"></div>' : "") +
      '<div id="eList">' + A().skelBlock(3) + '</div>';
    const load = async () => {
      try {
        const list = await Api.get("/api/servers/" + sid() + "/emojis");
        $("#eList", box).innerHTML = '<p class="muted small">' + list.length + " de 50</p>" + (list.length ? list.map(e => '<div class="card" style="display:flex;align-items:center;gap:12px;padding:8px 14px"><img src="' + esc(mediaUrl(e.url)) + '" alt="" style="width:32px;height:32px;object-fit:contain">' +
          '<b style="flex:1;color:var(--text)">:' + esc(e.name) + ":</b>" + (ok ? '<button class="btn sm danger" data-e="' + e.id + '">Remover</button>' : "") + "</div>").join("") : '<div class="empty">Nenhum emoji ainda.</div>');
        $$("[data-e]", box).forEach(b => b.onclick = async () => {
          if (!await A().confirmBox("Remover emoji", "As reações com ele também somem.", "Remover", true)) return;
          try { await Api.del("/api/servers/" + sid() + "/emojis/" + b.dataset.e); await load(); A().loadEmojis(); } catch (e) { A().toast(e.message); }
        });
      } catch (e) { $("#eList", box).innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; }
    };
    if (ok) $("#eUp", box).onclick = async () => {
      const err = $("#eErr", box); err.textContent = "";
      const name = ($("#en", box).value || "").trim().replace(/^:|:$/g, "").toLowerCase().replace(/[\s-]+/g, "_");
      if (!/^[a-z0-9_]{2,32}$/.test(name)) { err.textContent = "Nome: 2 a 32 letras minúsculas, números ou _ (ex.: festa_boa)."; return; }
      const f = await pickImage(A().S.limits.maxEmojiKB * 1024); if (!f) return;
      const form = new FormData(); form.append("name", name); form.append("file", f, f.name);
      try { await Api.upload("/api/servers/" + sid() + "/emojis", form); $("#en", box).value = ""; await load(); A().loadEmojis(); A().toast("Emoji :" + name + ": adicionado.", true); } catch (e) { err.textContent = e.message; }
    };
    await load();
  }

  // ── v6.3: denúncias do servidor ──
  async function reports(box, back, status) {
    status = status || "open";
    box.innerHTML = '<h3>Denúncias</h3><p class="muted">O que os membros denunciaram neste servidor e o que o filtro automático marcou. Motivos graves (ameaça, risco à vida, menores, dados pessoais) e mensagens diretas vão direto para a equipe do VYRON.</p>' +
      '<div class="tabs" style="margin-bottom:10px"><button class="btn sm' + (status === "open" ? " primary" : "") + '" data-st="open">Abertas</button> <button class="btn sm' + (status === "all" ? " primary" : "") + '" data-st="all">Todas</button></div><div id="rpList">' + A().skelBlock(3) + '</div>';
    $$("[data-st]", box).forEach(b => b.onclick = () => reports(box, back, b.dataset.st));
    let d; try { d = await Api.get("/api/servers/" + sid() + "/reports?status=" + status); } catch (e) { $("#rpList", box).innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    const list = $("#rpList", box);
    if (d.sentToVyron) list.insertAdjacentHTML("beforebegin", '<p class="muted small">' + d.sentToVyron + " denúncia(s) deste servidor estão com a equipe do VYRON.</p>");
    window.VyMod.renderReports(list, d.reports, {
      actions: d.actions, can: d.can, confirm: A().confirmBox, toast: A().toast,
      onResolve: async (r, action, note, minutes) => { await Api.post("/api/servers/" + sid() + "/reports/" + r.id + "/resolve", { action, note, minutes }); A().toast("Pronto.", true); reports(box, back, status); },
      onRecord: r => showRecord(r.targetId, r.target)
    });
  }

  // ── v6.3 passo 3: ficha, silenciar e punição automática ──
  async function showRecord(uid, name) {
    try { const d = await Api.get("/api/servers/" + sid() + "/members/" + uid + "/record"); A().modal("Ficha de " + name + " neste servidor", window.VyMod.recordHtml(d), [{ text: "Fechar" }], { wide: true }); }
    catch (e) { A().toast(e.message); }
  }
  function timeoutMember(m) {
    A().modal("Silenciar " + m.displayName, '<p class="muted" style="margin-top:0">Enquanto estiver silenciado, @' + esc(m.username) + " lê os canais mas não escreve, não reage, não envia arquivos e não entra na voz deste servidor.</p>" +
      '<div class="field"><label>Por quanto tempo</label>' + window.VyMod.durSelect("tmDur", 60) + '</div><div class="field"><label>Motivo (a pessoa vê)</label><input class="input" id="tmWhy" maxlength="300"></div><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Silenciar", cls: "danger", onClick: async b => { await Api.post("/api/servers/" + sid() + "/members/" + m.userId + "/timeout", { minutes: +$(".tmDur", b).value, reason: $("#tmWhy", b).value.trim() }); A().toast(m.displayName + " silenciado.", true); } }]);
  }
  async function sanctions(box) {
    box.innerHTML = "<h3>Punições</h3><p class='muted'>Quem está silenciado agora e a punição automática por pontos.</p><div id='snBox'>" + A().skelBlock(3) + "</div>";
    let d; try { d = await Api.get("/api/servers/" + sid() + "/moderation"); } catch (e) { $("#snBox", box).innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    const pts = Object.entries(d.points || {}).filter(([, v]) => v > 0).map(([k, v]) => esc(k) + " " + v).join(" • ");
    $("#snBox", box).innerHTML =
      "<h4>Silenciados agora</h4>" + (d.active.length ? '<div class="card">' + d.active.map(s => '<div class="flt-row"><span class="t">' + esc(s.user) + '</span><span class="muted small">até ' + esc(window.Vy.fmtDate(s.until)) + (s.automatic ? " • automático" : "") + " — " + esc(s.reason) + "</span>" +
        (d.can.timeout ? '<button class="btn sm" data-lift="' + s.id + '">Tirar</button>' : "") + "</div>").join("") + "</div>" : '<p class="muted">Ninguém.</p>') +
      '<h4 style="margin-top:18px">Punição automática</h4><p class="muted small">Cada infração vale pontos (' + pts + ") e os pontos vencem em " + d.ttlDays + " dias. Ao chegar num degrau, a punição acontece sozinha. Dono e admins nunca são expulsos automaticamente.</p>" +
      (d.can.configure ? '<label class="check"><input type="checkbox" id="apOn"' + (d.settings.autoPunish ? " checked" : "") + "> Punição automática ligada</label><div id='ladBox'></div><div class='error-text' id='apErr'></div><button class='btn success' id='apSave' style='margin-top:10px'>Salvar</button> <a class='small' id='apDef'>voltar ao padrão</a>"
        : '<div class="card">' + (d.settings.autoPunish ? d.settings.ladder.map(x => x.points + " pontos → " + (x.action === "kick" ? "expulsar" : "silenciar " + x.minutes + " min")).join("<br>") : "Desligada.") + "</div>");
    $$("[data-lift]", box).forEach(b => b.onclick = async () => { try { await Api.del("/api/servers/" + sid() + "/sanctions/" + b.dataset.lift); A().toast("Silêncio retirado.", true); sanctions(box); } catch (e) { A().toast(e.message); } });
    if (d.can.configure) {
      let ed = window.VyMod.ladderEditor($("#ladBox", box), d.settings.ladder, [["timeout", "Silenciar"], ["kick", "Expulsar"]]);
      $("#apDef", box).onclick = () => { ed = window.VyMod.ladderEditor($("#ladBox", box), d.defaults, [["timeout", "Silenciar"], ["kick", "Expulsar"]]); };
      $("#apSave", box).onclick = async () => {
        try { await Api.put("/api/servers/" + sid() + "/moderation", { autoPunish: $("#apOn", box).checked, ladder: ed.read() }); A().toast("Punição automática salva.", true); sanctions(box); }
        catch (e) { $("#apErr", box).textContent = e.message; }
      };
    }
  }

  // ── v6.3: filtro de palavras do servidor ──
  async function filter(box) {
    box.innerHTML = '<h3>Filtro de palavras</h3><p class="muted">Termos proibidos <b>só neste servidor</b>. A lista do VYRON (ofensas graves, ódio, ameaças) vale sempre, além desta. "Esconde + avisa" deixa a mensagem como spoiler e manda para as Denúncias.</p><div id="flBox">' + A().skelBlock(3) + '</div>';
    let d; try { d = await Api.get("/api/servers/" + sid() + "/filter"); } catch (e) { $("#flBox", box).innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    $("#flBox", box).insertAdjacentHTML("beforebegin", '<p class="muted small">Lista do VYRON: ' + d.globalCount + " termos (sempre ligada).</p>");
    window.VyMod.renderFilter($("#flBox", box), d, {
      allowRegex: false,
      onAdd: async rule => { await Api.post("/api/servers/" + sid() + "/filter", rule); A().toast("Termo adicionado.", true); filter(box); },
      onDelete: async id => { await Api.del("/api/servers/" + sid() + "/filter/" + id); filter(box); },
      onTest: text => Api.post("/api/servers/" + sid() + "/filter/test", { text })
    });
  }

  async function audit(box) {
    box.innerHTML = '<h3>Registro de auditoria</h3><div id="aList">' + A().skelBlock(3) + '</div>';
    try {
      const list = await Api.get("/api/servers/" + sid() + "/audit");
      $("#aList", box).innerHTML = list.length ? list.map(a => '<div class="card" style="padding:10px 14px"><b style="color:var(--text)">' + esc(a.actor) + "</b> " + esc(String(a.action).toLowerCase()) +
        (a.target ? " <b style=\"color:var(--text)\">" + esc(a.target) + "</b>" : "") + (a.detail ? ' <span class="muted">— ' + esc(a.detail) + "</span>" : "") + '<div class="muted small">' + esc(fmtDate(a.createdAt)) + "</div></div>").join("")
        : '<div class="empty">Nada registrado ainda.</div>';
    } catch (e) { $("#aList", box).innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; }
  }

  function del(box, back) {
    const s = server();
    box.innerHTML = '<h3 style="color:var(--red)">Excluir servidor</h3><div class="card"><p style="margin-top:0">Isso apaga <b>' + esc(s.name) + '</b> para todo mundo: canais, mensagens, arquivos, cargos e emojis. Não dá para desfazer.</p>' +
      '<div class="field"><label>Digite o nome do servidor para confirmar</label><input class="input" id="dn"></div><div class="error-text" id="dErr"></div><button class="btn danger" id="dGo">Excluir servidor</button></div>';
    $("#dGo", box).onclick = async () => {
      if ($("#dn", box).value !== s.name) { $("#dErr", box).textContent = "O nome digitado não confere."; return; }
      try { await Api.del("/api/servers/" + s.id); back.remove(); A().S.servers = A().S.servers.filter(x => x.id !== s.id); A().openHome(); A().toast("Servidor excluído.", true); }
      catch (e) { $("#dErr", box).textContent = e.message; }
    };
  }

  window.VyManage = { openServerSettings, newCategory, channelMenu, categoryMenu, memberMenu, memberModItems, outranks, webhooks };
})();
