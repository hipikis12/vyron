// VYRON web — v7.31: lojas nos servidores (fase 1).
// Cartões com botões nas mensagens (produto, ticket, avaliação), "Minhas compras", avaliação, termos da loja e a parte da loja
// nas Configurações do servidor. O servidor confere todas as permissões; aqui só mostramos. O VYRON não cobra nada.
"use strict";
(function () {
  const { Api, esc, fmtDate, mediaUrl } = window.Vy;
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => [...(r || document).querySelectorAll(s)];
  const A = () => window.VyApp;
  const STYLES = { success: 1, danger: 1, primary: 1, secondary: 1 };
  const txt = s => esc(s || "").replace(/\n/g, "<br>");
  const embed = () => document.body.classList.contains("embed");   // dentro do app para Windows (sem a lista de servidores)
  const money = c => ((+c || 0) / 100).toLocaleString("pt-BR", { style: "currency", currency: "BRL" });

  // ── cartão dentro da mensagem ──────────────────────────────
  /** staff = a pessoa pode gerenciar mensagens neste servidor (vê "Marcar como vendido"). */
  function cardHtml(m, staff) {
    const c = m.card; if (!c || typeof c !== "object") return "";
    const kind = String(c.kind || "").replace(/[^a-z]/g, "");
    let h = '<div class="vcard k-' + kind + '"><div class="vc-main">';
    if (c.title) h += '<div class="vc-title' + (kind === "review" ? " stars" : "") + '">' + esc(c.title) + "</div>";
    if (c.price) h += '<div class="vc-price">' + esc(c.price) + (c.stock ? ' <small>' + esc(c.stock) + "</small>" : "") + "</div>";
    if (c.text) h += '<div class="vc-text">' + txt(c.text) + "</div>";
    if (Array.isArray(c.fields) && c.fields.length) h += '<div class="vc-fields">' + c.fields.slice(0, 10).map(f => '<div><small>' + esc(f[0]) + "</small><b>" + esc(f[1]) + "</b></div>").join("") + "</div>";
    const btns = (Array.isArray(c.buttons) ? c.buttons : []).filter(b => b && (!b.staff || staff)).slice(0, 5);
    if (btns.length) h += '<div class="vc-btns">' + btns.map(b => '<button class="vbtn ' + (STYLES[b.style] ? b.style : "secondary") + '" data-act="cardBtn" data-mid="' + (+m.id) + '" data-a="' + esc(String(b.a || "")) + '"' + (b.disabled ? " disabled" : "") + ">" + esc(b.label || "") + "</button>").join("") + "</div>";
    if (c.footer) h += '<div class="vc-foot">' + esc(c.footer) + "</div>";
    h += "</div>";
    const img = mediaUrl(c.image);
    if (img) h += '<img class="vc-img" src="' + esc(img) + '" alt="" loading="lazy">';
    return h + "</div>";
  }

  async function cardClick(btn) {
    const mid = +btn.dataset.mid, a = btn.dataset.a;
    if (!mid || !a) return;
    if (a === "close" && !(await A().confirmBox("Fechar ticket", "A conversa fica guardada em \"Minhas compras\" e o canal do ticket some. Fechar?", "Fechar ticket", true))) return;
    let body = {};
    if (a === "dispute") {   // v7.32: a conversa fica congelada como prova e a equipe do VYRON é avisada
      const reason = await new Promise(res => A().modal("Abrir disputa", '<p>A conversa deste ticket fica <b>guardada como prova</b> e a equipe do VYRON é avisada para mediar. Use quando houver golpe, cobrança indevida ou produto não entregue.</p><div class="field"><label>O que aconteceu?</label><textarea class="input" id="dsR" rows="3" maxlength="1000"></textarea></div>',
        [{ text: "Cancelar", cls: "link", onClick: () => res(null) }, { text: "Abrir disputa", cls: "danger", onClick: b => res($("#dsR", b).value.trim()) }]));
      if (reason === null) return;
      body = { reason };
    }
    btn.disabled = true;
    try {
      const r = await Api.post("/api/messages/" + mid + "/card/" + encodeURIComponent(a), body);
      if (a === "dispute") { A().toast("Disputa aberta. A equipe do VYRON vai analisar a conversa.", true); return; }
      if (a === "terms") { showTerms(r); return; }
      if (r && r.openChannelId) { await A().openServer(r.serverId, r.openChannelId); if (!r.existing) A().toast("Ticket aberto! A equipe da loja responde por aqui.", true); return; }
      if (a === "sold") A().toast("Venda marcada. O cliente já pode avaliar.", true);
      if (a === "close") A().toast("Ticket fechado.", true);
    } catch (e) { A().toast(e.message); }
    finally { btn.disabled = false; }
  }

  function showTerms(r) {
    A().modal("Termos da loja", '<div class="terms-text">' + txt(r && r.text) + '</div><p class="muted small">Texto publicado pela loja. O VYRON não vende nem cobra pelos produtos das lojas.</p>', [{ text: "Fechar", cls: "primary" }], { wide: true, sub: r && r.name });
  }
  async function openTerms(serverId) { try { showTerms(await Api.get("/api/shop/" + serverId + "/terms")); } catch (e) { A().toast(e.message); } }

  // ── avaliação ─────────────────────────────────────────────
  function reviewModal(t, after) {
    let stars = 5;
    const back = A().modal("Avaliar a compra", '<p class="muted">' + esc(t.product || "Compra") + " • " + esc(t.shop || t.server || "") + '</p><div class="star-pick">' +
      [1, 2, 3, 4, 5].map(n => '<button type="button" data-s="' + n + '">★</button>').join("") + '</div><div class="field"><label>Comentário (opcional)</label><textarea class="input" id="rvC" maxlength="1000" rows="3" placeholder="Como foi o atendimento e a entrega?"></textarea></div><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Publicar avaliação", cls: "primary", onClick: async b => {
        await Api.post("/api/shop/tickets/" + t.id + "/review", { stars, comment: $("#rvC", b).value.trim() });
        A().toast("Obrigado! A avaliação foi publicada no canal de avaliações da loja.", true); if (after) after();
      } }]);
    const paint = () => $$(".star-pick button", back).forEach(b => b.classList.toggle("on", +b.dataset.s <= stars));
    $$(".star-pick button", back).forEach(b => b.onclick = () => { stars = +b.dataset.s; paint(); });
    paint();
  }

  async function transcriptModal(id) {
    let rows;
    try { rows = await Api.get("/api/shop/tickets/" + id + "/transcript"); } catch (e) { A().toast(e.message); return; }
    A().modal("Conversa do ticket", '<div class="transcript">' + (rows.length ? rows.map(r => '<div class="tr"><small>' + esc(fmtDate(r.at, true)) + "</small><b>" + esc(r.user) + "</b><div>" + txt(r.text) + (r.file ? '<div class="muted small">📎 ' + esc(r.file) + "</div>" : "") + "</div></div>").join("") : '<p class="muted">Sem mensagens.</p>') + "</div>",
      [{ text: "Fechar", cls: "primary" }], { wide: true });
  }

  // ── Minhas compras ─────────────────────────────────────────
  async function purchases(box) {
    box.innerHTML = "<h3>🛍️ Minhas compras</h3>" + A().skelBlock(3);
    let rows;
    try { rows = await Api.get("/api/shop/me/purchases"); } catch (e) { box.innerHTML = '<h3>🛍️ Minhas compras</h3><p class="error-text">' + esc(e.message) + "</p>"; return; }
    const st = t => t.status === "open" ? (t.sold ? '<span class="tag good">vendido</span> <span class="tag">em atendimento</span>' : '<span class="tag">em atendimento</span>') : t.sold ? '<span class="tag good">concluída</span>' : '<span class="tag off">fechado sem venda</span>';
    box.innerHTML = '<h3>🛍️ Minhas compras</h3><p class="muted">Tudo o que você pediu nas lojas dos servidores — com a conversa do ticket guardada. O pagamento é sempre combinado direto com a loja: o VYRON não cobra nem recebe nada.</p>' +
      (rows.length ? '<div class="buy-list">' + rows.map(t => '<div class="buy" data-id="' + t.id + '"><div class="buy-h"><b>' + esc(t.productName || "Pedido") + "</b>" + (t.amount ? " <span>" + esc(t.amount) + "</span>" : "") + "</div>" +
        '<div class="muted small">' + esc(t.shop || t.server) + " • ticket nº " + String(t.number).padStart(4, "0") + " • " + esc(fmtDate(t.createdAt, true)) + "</div><div>" + st(t) +
        (t.review ? ' <span class="tag">' + "★".repeat(t.review.stars) + "</span>" : "") + '</div><div class="buy-a">' +
        (t.status === "open" && t.channelId ? (embed() ? '<span class="muted small">Ticket aberto: canal #ticket-' + String(t.number).padStart(4, "0") + " no servidor</span>" : '<button class="btn sm primary" data-b="open">Abrir ticket</button>') : "") +
        (t.hasTranscript ? '<button class="btn sm" data-b="tr">Ver conversa</button>' : "") +
        (t.canReview ? '<button class="btn sm success" data-b="rv">Avaliar</button>' : "") + "</div></div>").join("") + "</div>"
        : '<div class="empty">Você ainda não comprou em nenhuma loja. Quando um servidor tiver loja, é só apertar "Comprar" no cartão do produto.</div>');
    $$(".buy [data-b]", box).forEach(b => b.onclick = () => {
      const t = rows.find(x => x.id === +b.closest(".buy").dataset.id); if (!t) return;
      if (b.dataset.b === "open") { const back = b.closest(".modal-back"); if (back) back.remove(); A().openServer(t.serverId, t.channelId); }
      else if (b.dataset.b === "tr") transcriptModal(t.id);
      else reviewModal(t, () => purchases(box));
    });
  }

  /** Aviso de ticket fechado (tempo real): vendido → convite para avaliar. */
  function ticketClosed(d) {
    if (!d) return;
    if (!d.sold) { A().toast("O seu ticket nº " + String(d.number).padStart(4, "0") + " em " + (d.serverName || "uma loja") + " foi fechado. A conversa fica em Minhas compras.", true); return; }
    A().modal("Como foi a compra?", "<p>O seu pedido <b>" + esc(d.product || "") + "</b> em <b>" + esc(d.serverName || "") + "</b> foi concluído. Quer deixar uma avaliação para a loja? Ela ajuda outras pessoas a comprarem com segurança.</p>",
      [{ text: "Agora não", cls: "link" }, { text: "Avaliar", cls: "primary", onClick: () => { reviewModal({ id: d.ticketId, product: d.product, server: d.serverName }); } }]);
  }

  // ── Configurações do servidor › Loja ────────────────────────
  async function manage(box, serverId) {
    box.innerHTML = "<h3>🛍️ Loja</h3>" + A().skelBlock(4);
    let d;
    try { d = await Api.get("/api/shop/" + serverId); } catch (e) { box.innerHTML = '<h3>🛍️ Loja</h3><p class="error-text">' + esc(e.message) + "</p>"; return; }
    const s = d.settings || { name: "", about: "", hours: "", isOpen: true, legalEnabled: false };
    const ok = d.manager, dis = ok ? "" : " disabled";
    const texts = (A().S.channels || []).filter(c => c.type === "Text");
    box.innerHTML = '<h3>🛍️ Loja</h3><p class="muted">Vitrine com cartões e o botão <b>Comprar</b>, que abre um ticket privado com a equipe (moderadores e quem gerencia mensagens). ' +
      'Depois da venda, o cliente avalia no canal de avaliações. <b>O VYRON não cobra nem recebe nada</b>: o pagamento é combinado direto com a loja.</p>' +
      '<label class="check"><input type="checkbox" id="shOn"' + (d.enabled ? " checked" : "") + dis + "> <b>Ligar a loja neste servidor</b></label>" +
      '<div class="form-grid"><div class="field"><label>Nome da loja</label><input class="input" id="shName" maxlength="80" value="' + esc(s.name || "") + '"' + dis + "></div>" +
      '<div class="field"><label>Horário de atendimento</label><input class="input" id="shHours" maxlength="120" placeholder="ex.: seg a sex, 9h–18h" value="' + esc(s.hours || "") + '"' + dis + "></div></div>" +
      '<div class="field"><label>Sobre a loja</label><textarea class="input" id="shAbout" maxlength="1000" rows="2"' + dis + ">" + esc(s.about || "") + "</textarea></div>" +
      '<label class="check"><input type="checkbox" id="shOpen"' + (s.isOpen !== false ? " checked" : "") + dis + "> Aberta agora (fechada: os tickets avisam que a resposta pode demorar)</label>" +
      '<div class="card"><label class="check"><input type="checkbox" id="shLegal"' + (s.legalEnabled ? " checked" : "") + dis + "> <b>Publicar termos de venda</b> (opcional)</label>" +
      '<small class="muted">Modelo com o direito de arrependimento de 7 dias (Código de Defesa do Consumidor, art. 49) e a privacidade dos dados (LGPD). Aparece no botão "Termos da loja" dos cartões. Edite à vontade — não é aconselhamento jurídico.</small>' +
      '<textarea class="input" id="shLegalText" rows="8" maxlength="20000" style="margin-top:8px' + (s.legalEnabled ? "" : ";display:none") + '"' + dis + ">" + esc(s.legalText || d.legalDefault || "") + "</textarea></div>" +
      '<div class="error-text" id="shErr"></div>' + (ok ? '<button class="btn success" id="shSave">Salvar loja</button>' : '<p class="muted">Você precisa da permissão Gerenciar servidor para mudar a loja.</p>') +
      (d.enabled ? trustHtml(d) : "") +
      (d.enabled ? '<h3 style="margin-top:22px">Produtos</h3>' + (ok ? '<button class="btn primary sm" id="pNew">+ Novo produto</button>' : "") + '<div id="pList" class="prod-list"></div>' +
        '<p class="muted small">Avaliações: <b>' + (d.reviews.count ? d.reviews.average.toLocaleString("pt-BR") + " ★ (" + d.reviews.count + ")" : "nenhuma ainda") + "</b>" + (d.staff ? ' • <a href="#" id="tkList">Tickets abertos</a>' : "") + "</p>" : "");
    if (ok) {
      $("#shLegal", box).onchange = e => { $("#shLegalText", box).style.display = e.target.checked ? "" : "none"; };
      $("#shSave", box).onclick = async () => {
        $("#shErr", box).textContent = "";
        try {
          await Api.put("/api/shop/" + serverId, { enabled: $("#shOn", box).checked, name: $("#shName", box).value.trim(), hours: $("#shHours", box).value.trim(), about: $("#shAbout", box).value.trim(),
            isOpen: $("#shOpen", box).checked, legalEnabled: $("#shLegal", box).checked, legalText: $("#shLegalText", box).value.trim() });
          A().toast("Loja salva.", true); manage(box, serverId);
        } catch (e) { $("#shErr", box).textContent = e.message; }
      };
    }
    const tl = $("#tkList", box); if (tl) tl.onclick = e => { e.preventDefault(); ticketList(serverId); };
    const vb = $("#vfSend", box);   // v7.32: pedir o selo de loja verificada
    if (vb) vb.onclick = async () => {
      $("#vfErr", box).textContent = "";
      try { await Api.post("/api/shop/" + serverId + "/verification", { docType: $("#vfT", box).value, doc: $("#vfD", box).value, legalName: $("#vfN", box).value.trim(), contact: $("#vfC", box).value.trim() }); A().toast("Pedido enviado. A equipe do VYRON vai analisar.", true); manage(box, serverId); }
      catch (e) { $("#vfErr", box).textContent = e.message; }
    };
    if (!d.enabled) return;
    const list = $("#pList", box);
    list.innerHTML = d.products.length ? d.products.map(p => '<div class="prod" data-id="' + p.id + '">' + (p.imageUrl ? '<img src="' + esc(mediaUrl(p.imageUrl)) + '" alt="">' : '<div class="prod-ph">🛒</div>') +
      '<div class="prod-i"><b>' + esc(p.name) + "</b> <span>" + esc(p.price) + "</span>" + (p.active ? "" : ' <span class="tag off">oculto</span>') + (p.stock === 0 ? ' <span class="tag off">esgotado</span>' : p.stock != null ? ' <span class="tag">' + p.stock + " em estoque</span>" : "") +
      '<div class="muted small">' + esc((p.description || "").slice(0, 120)) + "</div></div>" +
      (ok ? '<div class="prod-a"><button class="btn sm primary" data-p="pub">Publicar</button><button class="btn sm" data-p="edit">Editar</button><button class="btn sm" data-p="img">Imagem</button><button class="btn sm danger" data-p="del">Excluir</button></div>' : "") + "</div>").join("")
      : '<p class="muted">Nenhum produto ainda.</p>';
    const reload = () => manage(box, serverId);
    if (ok) $("#pNew", box).onclick = () => productModal(serverId, null, reload);
    $$(".prod [data-p]", list).forEach(b => b.onclick = async () => {
      const p = d.products.find(x => x.id === +b.closest(".prod").dataset.id); if (!p) return;
      const act = b.dataset.p;
      if (act === "edit") productModal(serverId, p, reload);
      else if (act === "del") { if (await A().confirmBox("Excluir produto", "Excluir \"" + p.name + "\"? Os cartões já publicados viram \"Indisponível\".", "Excluir", true)) { try { await Api.del("/api/shop/" + serverId + "/products/" + p.id); reload(); } catch (e) { A().toast(e.message); } } }
      else if (act === "img") {
        const inp = document.createElement("input"); inp.type = "file"; inp.accept = "image/png,image/jpeg,image/gif,image/webp";
        inp.onchange = async () => { const f = inp.files[0]; if (!f) return; const form = new FormData(); form.append("file", f, f.name); try { await Api.upload("/api/shop/" + serverId + "/products/" + p.id + "/image", form); A().toast("Imagem atualizada.", true); reload(); } catch (e) { A().toast(e.message); } };
        inp.click();
      }
      else if (act === "pub") {
        if (!texts.length) { A().toast("Este servidor não tem canal de texto."); return; }
        const def = (d.settings && d.settings.showcaseChannelId) || texts[0].id;
        A().modal("Publicar " + p.name, '<p class="muted">O cartão do produto (com o botão Comprar) vai para o canal escolhido e se atualiza sozinho quando você mudar preço, estoque ou imagem.</p><div class="field"><label>Canal</label><select class="input" id="pubCh">' +
          texts.map(c => '<option value="' + c.id + '"' + (c.id === def ? " selected" : "") + ">#" + esc(c.name) + "</option>").join("") + '</select></div><div class="error-text"></div>',
          [{ text: "Cancelar", cls: "link" }, { text: "Publicar", cls: "primary", onClick: async back => { await Api.post("/api/shop/" + serverId + "/products/" + p.id + "/publish", { channelId: +$("#pubCh", back).value }); A().toast("Produto publicado.", true); } }]);
      }
    });
  }

  // v7.32: selo, reputação do dono e o pedido de verificação
  function trustHtml(d) {
    const o = d.owner || {}, v = d.verification;
    let h = '<div class="card" style="margin-top:16px"><b>' + (d.suspended ? "⛔ Loja suspensa pela equipe do VYRON" : d.verified ? "✔ Loja verificada" : "Selo de loja verificada") + "</b>" +
      '<p class="muted small">Reputação do dono (todas as lojas dele): <b>' + (o.count ? o.average.toLocaleString("pt-BR") + " ★ em " + o.count + " avaliação(ões)" + (o.shops > 1 ? " de " + o.shops + " lojas" : "") : "sem avaliações ainda") + "</b>" +
      (o.since ? " • no VYRON desde " + esc(fmtDate(o.since, false)) : "") + ". Apagar o servidor e abrir outro não apaga esse histórico.</p>";
    if (!d.verified && d.isOwner) {
      if (v && v.status === "pending") h += '<p class="small">Pedido em análise (' + esc(v.docType.toUpperCase()) + " " + esc(v.docShown) + ").</p>";
      else if (v === null || v === undefined || v.status === "rejected") {
        if (v && v.status === "rejected") h += '<p class="small error-text">Pedido anterior recusado' + (v.note ? ": " + esc(v.note) : ".") + "</p>";
        h += '<p class="muted small">O selo mostra para os clientes que a equipe do VYRON conferiu quem está por trás da loja. O CPF não fica guardado (só os últimos dígitos); CNPJ fica, por ser dado público de empresa.</p>' +
          '<div class="form-grid"><div class="field"><label>Documento</label><select class="input" id="vfT"><option value="cpf">CPF</option><option value="cnpj">CNPJ</option></select></div>' +
          '<div class="field"><label>Número</label><input class="input" id="vfD" inputmode="numeric" maxlength="18"></div></div>' +
          '<div class="form-grid"><div class="field"><label>Nome completo / razão social</label><input class="input" id="vfN" maxlength="150"></div>' +
          '<div class="field"><label>Contato para a equipe do VYRON</label><input class="input" id="vfC" maxlength="150" placeholder="e-mail ou telefone"></div></div>' +
          '<div class="error-text" id="vfErr"></div><button class="btn primary sm" id="vfSend">Pedir o selo</button>';
      }
    }
    return h + "</div>";
  }

  function productModal(serverId, p, after) {
    p = p || { name: "", description: "", priceCents: 0, stock: null, active: true, position: 0 };
    A().modal(p.id ? "Editar produto" : "Novo produto",
      '<div class="field"><label>Nome</label><input class="input" id="pmN" maxlength="100" value="' + esc(p.name) + '"></div>' +
      '<div class="field"><label>Descrição</label><textarea class="input" id="pmD" maxlength="2000" rows="4">' + esc(p.description || "") + "</textarea></div>" +
      '<div class="form-grid"><div class="field"><label>Preço (R$)</label><input class="input" id="pmP" inputmode="decimal" value="' + ((p.priceCents || 0) / 100).toFixed(2).replace(".", ",") + '"></div>' +
      '<div class="field"><label>Estoque</label><input class="input" id="pmS" type="number" min="0" placeholder="vazio = sem controle" value="' + (p.stock ?? "") + '"></div></div>' +
      '<label class="check"><input type="checkbox" id="pmA"' + (p.active ? " checked" : "") + "> Disponível na vitrine</label>" +
      '<p class="muted small">O preço é só para exibir: o pagamento é combinado no ticket, direto com a loja. O estoque baixa sozinho quando a equipe marca "vendido".</p><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async back => {
        const price = Math.round(parseFloat(($("#pmP", back).value || "0").replace(/\./g, "").replace(",", ".")) * 100);
        if (!(price >= 0)) throw new Error("Preço inválido.");
        const stockV = $("#pmS", back).value.trim();
        const body = { name: $("#pmN", back).value.trim(), description: $("#pmD", back).value.trim(), priceCents: price, stock: stockV === "" ? null : Math.max(0, +stockV), active: $("#pmA", back).checked, position: p.position || 0 };
        if (p.id) await Api.put("/api/shop/" + serverId + "/products/" + p.id, body); else await Api.post("/api/shop/" + serverId + "/products", body);
        A().toast("Produto salvo.", true); if (after) after();
      } }]);
  }

  async function ticketList(serverId) {
    let rows;
    try { rows = await Api.get("/api/shop/" + serverId + "/tickets?status=open"); } catch (e) { A().toast(e.message); return; }
    const back = A().modal("Tickets abertos", rows.length ? '<table class="grid"><thead><tr><th>Nº</th><th>Cliente</th><th>Produto</th><th>Situação</th><th></th></tr></thead><tbody>' + rows.map(t => '<tr data-id="' + t.id + '"><td>' + String(t.number).padStart(4, "0") + "</td><td>" + esc(t.customer) + "</td><td>" + esc(t.productName) + " " + esc(t.amount) + "</td><td>" + (t.sold ? "vendido" : "em atendimento") + '</td><td>' + (embed() ? "#ticket-" + String(t.number).padStart(4, "0") : '<button class="btn sm" data-o>Abrir</button>') + "</td></tr>").join("") + "</tbody></table>" : '<p class="muted">Nenhum ticket aberto.</p>', [{ text: "Fechar", cls: "primary" }], { wide: true });
    $$("[data-o]", back).forEach(b => b.onclick = () => { const t = rows.find(x => x.id === +b.closest("tr").dataset.id); back.remove(); document.querySelectorAll(".modal-back").forEach(x => x.remove()); A().openServer(serverId, t.channelId); });
  }

  // v7.32: avisos de confiança (tempo real)
  function scamWarning(d) { if (d && d.text) A().modal("Cuidado", "<p>" + esc(d.text) + "</p>", [{ text: "Entendi", cls: "primary" }]); }
  function scamAlert(d) { if (d && d.text) A().modal("Alerta da equipe do VYRON", "<p>" + esc(d.text) + "</p>", [{ text: "Entendi", cls: "primary" }]); }
  function disputeUpdated(d) { if (d) A().modal("Disputa resolvida", "<p>A equipe do VYRON resolveu a disputa" + (d.ticket ? " do ticket nº " + String(d.ticket).padStart(4, "0") : "") + ":</p><p><b>" + esc(d.resolution || "") + "</b></p>", [{ text: "Fechar", cls: "primary" }]); }
  function verificationDecided(d) { if (d) A().toast(d.approved ? "Sua loja agora é verificada ✔" : "O pedido de selo da sua loja foi recusado" + (d.note ? ": " + d.note : "."), !!d.approved); }

  window.VyShop = { cardHtml, cardClick, purchases, ticketClosed, manage, openTerms, reviewModal, money, scamWarning, scamAlert, disputeUpdated, verificationDecided };
})();
