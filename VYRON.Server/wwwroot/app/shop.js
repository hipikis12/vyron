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
    if (c.pix && c.pix.code) {   // v7.33: Pix da própria loja (QR do Mercado Pago, quando houver, e o "copia e cola")
      if (/^data:image\/png;base64,[A-Za-z0-9+/=]+$/.test(c.pix.qr || "")) h += '<img class="vc-qr" src="' + c.pix.qr + '" alt="QR Code Pix">';
      h += '<div class="vc-code">' + esc(c.pix.code) + "</div>";
    }
    if (Array.isArray(c.fields) && c.fields.length) h += '<div class="vc-fields">' + c.fields.slice(0, 10).map(f => '<div><small>' + esc(f[0]) + "</small><b>" + esc(f[1]) + "</b></div>").join("") + "</div>";
    const btns = (Array.isArray(c.buttons) ? c.buttons : []).filter(b => b && (!b.staff || staff)).slice(0, 5);
    if (btns.length) h += '<div class="vc-btns">' + btns.map(b => '<button class="vbtn ' + (STYLES[b.style] ? b.style : "secondary") + '" data-act="cardBtn" data-mid="' + (+m.id) + '" data-a="' + esc(String(b.a || "")) + '"' + (b.a === "copypix" && c.pix ? ' data-code="' + esc(c.pix.code || "") + '"' : "") + (b.disabled ? " disabled" : "") + ">" + esc(b.label || "") + "</button>").join("") + "</div>";
    if (c.footer) h += '<div class="vc-foot">' + esc(c.footer) + "</div>";
    h += "</div>";
    const img = mediaUrl(c.image);
    if (img) h += '<img class="vc-img" src="' + esc(img) + '" alt="" loading="lazy">';
    return h + "</div>";
  }

  async function cardClick(btn) {
    const mid = +btn.dataset.mid, a = btn.dataset.a;
    if (!mid || !a) return;
    if (a === "copypix") { copyText(btn.dataset.code || ""); btn.textContent = "Copiado!"; setTimeout(() => btn.textContent = "Copiar código Pix", 1500); return; }   // v7.33
    if (a === "ref") {   // v7.34: convite de indicação desta loja
      try { const r = await Api.post("/api/messages/" + mid + "/card/ref", {}); referralModal(r); } catch (e) { A().toast(e.message); }
      return;
    }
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
      if (a === "reveal") { showDelivery(r); return; }   // v7.33
      if (a === "watch") { A().toast(r && r.watching ? "Pronto! Você recebe um aviso quando voltar ao estoque ou baixar de preço." : "Aviso desligado.", true); return; }
      if (a === "pix") { A().toast("Pix gerado logo abaixo.", true); return; }
      if (r && r.openChannelId) {
        await A().openServer(r.serverId, r.openChannelId);
        if (a === "call") A().toast("Sala de atendimento aberta: só você e a equipe. Dá para compartilhar a tela.", true);   // v7.34
        else if (a !== "join" && !r.existing) A().toast("Ticket aberto! A equipe da loja responde por aqui.", true);
        return;
      }
      if (a === "sold") A().toast("Venda marcada. O cliente já pode avaliar.", true);
      if (a === "close") A().toast("Ticket fechado.", true);
    } catch (e) { A().toast(e.message); }
    finally { btn.disabled = false; }
  }

  function copyText(t) {
    try { navigator.clipboard.writeText(t); }
    catch (e) { const ta = document.createElement("textarea"); ta.value = t; document.body.appendChild(ta); ta.select(); try { document.execCommand("copy"); } catch (x) {} ta.remove(); }
  }
  // v7.33: entrega (só o comprador vê)
  function showDelivery(r) {
    const back = A().modal("Sua entrega" + (r && r.product ? " — " + r.product : ""), '<div class="vc-code" style="white-space:pre-wrap">' + esc(r && r.text) + '</div><p class="muted small">Fica guardada em Minhas compras. Não mostre para ninguém.</p>',
      [{ text: "Copiar", cls: "", onClick: () => { copyText(r.text || ""); A().toast("Copiado.", true); return false; } }, { text: "Fechar", cls: "primary" }]);
    return back;
  }
  async function openDelivery(id) { try { showDelivery(await Api.get("/api/shop/tickets/" + id + "/delivery")); } catch (e) { A().toast(e.message); } }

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
        (t.delivered ? '<button class="btn sm primary" data-b="dl">Ver entrega</button>' : "") +   // v7.33
        (t.canReview ? '<button class="btn sm success" data-b="rv">Avaliar</button>' : "") + "</div></div>").join("") + "</div>"
        : '<div class="empty">Você ainda não comprou em nenhuma loja. Quando um servidor tiver loja, é só apertar "Comprar" no cartão do produto.</div>');
    $$(".buy [data-b]", box).forEach(b => b.onclick = () => {
      const t = rows.find(x => x.id === +b.closest(".buy").dataset.id); if (!t) return;
      if (b.dataset.b === "open") { const back = b.closest(".modal-back"); if (back) back.remove(); A().openServer(t.serverId, t.channelId); }
      else if (b.dataset.b === "tr") transcriptModal(t.id);
      else if (b.dataset.b === "dl") openDelivery(t.id);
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
    if (d.off) { box.innerHTML = '<h3>🛍️ Loja</h3><p class="muted">As lojas estão desligadas no VYRON agora. Os produtos e os pedidos continuam guardados.</p>'; return; }   // v7.35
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
      (d.enabled && ok ? payHtml(d) : "") +   // v7.33
      (d.enabled ? trustHtml(d) : "") +
      (d.enabled && ok ? growHtml(d) : "") +   // v7.34: atendimento automático, vitrine pública, live e painel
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
    const ps = $("#paySave", box);   // v7.33: Pix da própria loja
    const payErr = e => { const x = $("#payErr", box); if (x) x.textContent = e.message; };
    if (ps) ps.onclick = async () => {
      $("#payErr", box).textContent = "";
      try { await Api.put("/api/shop/" + serverId, Object.assign({}, curSettings(d), { pixKey: $("#payKey", box).value.trim(), pixName: $("#payName", box).value.trim(), pixCity: $("#payCity", box).value.trim() })); A().toast("Chave Pix salva.", true); manage(box, serverId); } catch (e) { payErr(e); }
    };
    // v7.35: Mercado Pago por autorização (abre o Mercado Pago; a volta mostra "conectado") e o sistema da própria loja
    const mon = $("#mpOn", box);
    if (mon) mon.onclick = async () => { try { const r = await Api.post("/api/shop/" + serverId + "/mp/connect", {}); window.open(r.url, "_blank", "noopener"); A().toast("Autorize no Mercado Pago e volte aqui.", true); } catch (e) { payErr(e); } };
    const moff = $("#mpOff", box);
    if (moff) moff.onclick = async () => {
      if (!(await A().confirmBox("Mercado Pago", "Desconectar o Mercado Pago desta loja? O Pix automático para de funcionar até conectar de novo.", "Desconectar", true))) return;
      try { await Api.post("/api/shop/" + serverId + "/mp/disconnect", {}); manage(box, serverId); } catch (e) { payErr(e); }
    };
    const xs = $("#extSave", box);
    if (xs) xs.onclick = async () => { try { await Api.put("/api/shop/" + serverId, Object.assign({}, curSettings(d), { extUrl: $("#extUrl", box).value.trim() })); A().toast("Endereço salvo.", true); manage(box, serverId); } catch (e) { payErr(e); } };
    const xk = $("#extSecret", box);
    if (xk) xk.onclick = async () => {
      if (d.payment && d.payment.extSecret && !(await A().confirmBox("Segredo novo", "O segredo antigo para de valer na hora: troque também no seu sistema. Continuar?", "Gerar novo", true))) return;
      try {
        const r = await Api.post("/api/shop/" + serverId + "/ext/secret", {});
        A().modal("Segredo do sistema da loja", '<p>Guarde agora no seu sistema — <b>ele não aparece de novo</b>.</p><div class="field"><label>Segredo</label><input class="input" readonly value="' + esc(r.secret) + '"></div><div class="field"><label>Endereço para avisar "pago"</label><input class="input" readonly value="' + esc(r.paidUrl) + '"></div>',
          [{ text: "Copiar segredo", cls: "primary", onClick: () => { copyText(r.secret); A().toast("Segredo copiado.", true); return false; } }, { text: "Fechar", cls: "link" }]);
        manage(box, serverId);
      } catch (e) { payErr(e); }
    };
    const vb = $("#vfSend", box);   // v7.32: pedir o selo de loja verificada
    if (vb) vb.onclick = async () => {
      $("#vfErr", box).textContent = "";
      try { await Api.post("/api/shop/" + serverId + "/verification", { docType: $("#vfT", box).value, doc: $("#vfD", box).value, legalName: $("#vfN", box).value.trim(), contact: $("#vfC", box).value.trim() }); A().toast("Pedido enviado. A equipe do VYRON vai analisar.", true); manage(box, serverId); }
      catch (e) { $("#vfErr", box).textContent = e.message; }
    };
    bindGrow(box, d, serverId);   // v7.34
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

  // ── v7.34: fase 4 — atendimento automático, vitrine pública, live de vendas e painel da loja ──
  function growHtml(d) {
    const a = d.assistant || {}, voices = (A().S.channels || []).filter(c => c.type === "Voice" && !c.isPrivate);
    let h = '<div class="card" style="margin-top:16px"><b>🤖 Atendimento automático</b><p class="muted small">Quando a loja está fechada, ou ninguém da equipe respondeu nos últimos 10 min, o cliente recebe uma resposta automática com base nas perguntas frequentes abaixo' +
      (a.ai ? " (com IA: ela responde só com o que está aqui e no produto; se não souber, diz que a equipe vai responder)." : ' (pela pergunta mais parecida — a resposta com IA aparece quando o VYRON tiver a chave configurada).') +
      ' Aparece como "resposta automática", nunca como uma pessoa. No máximo 10 por ticket.</p>' +
      '<label class="check"><input type="checkbox" id="asOn"' + (a.enabled ? " checked" : "") + "> Ligar o atendimento automático</label>" +
      '<textarea class="input" id="asFaq" rows="6" maxlength="8000" placeholder="P: Quanto tempo demora a entrega?&#10;R: Até 10 minutos depois do pagamento.&#10;&#10;P: Funciona no Brasil?&#10;R: Sim." style="margin-top:8px">' + esc(a.faq || "") + "</textarea>" +
      '<div class="error-text" id="asErr"></div><button class="btn primary sm" id="asSave">Salvar atendimento</button></div>';
    h += '<div class="card" style="margin-top:16px"><b>🌐 Vitrine pública na web</b><p class="muted small">Uma página da loja aberta para quem não tem conta e para o Google: produtos, nota e selo, com o botão "Entrar na loja e comprar". Não mostra nomes de clientes nem tickets.</p>' +
      '<label class="check"><input type="checkbox" id="pubOn"' + (d.publicPage ? " checked" : "") + "> Mostrar a vitrine pública</label>" +
      (d.publicUrl ? '<p class="small">Endereço: <a href="' + esc(d.publicUrl) + '" target="_blank" rel="noopener">' + esc(location.origin + d.publicUrl) + "</a></p>" : "") + "</div>";
    h += '<div class="card" style="margin-top:16px"><b>🔴 Live de vendas</b><p class="muted small">Apresente os produtos ao vivo numa sala de voz (com a tela compartilhada). Na vitrine aparece o cartão "AO VIVO" com "Entrar na live" e até 3 botões "Comprar".</p>' +
      (d.live ? '<p class="small">Live acontecendo agora.</p><button class="btn danger sm" id="lvStop">Encerrar live</button>'
        : voices.length ? '<div class="field"><label>Sala de voz</label><select class="input" id="lvCh">' + voices.map(v => '<option value="' + v.id + '">🔊 ' + esc(v.name) + "</option>").join("") + "</select></div>" +
          '<div class="field"><label>Produtos em destaque (até 3)</label>' + d.products.filter(p => p.active).map(p => '<label class="check"><input type="checkbox" class="lvP" value="' + p.id + '"> ' + esc(p.name) + " — " + esc(p.price) + "</label>").join("") + "</div>" +
          '<div class="error-text" id="lvErr"></div><button class="btn danger sm" id="lvGo">Começar a live</button>' : '<p class="muted small">Crie uma sala de voz aberta para fazer lives.</p>') + "</div>";
    h += '<div class="card" style="margin-top:16px"><b>📊 Painel da loja</b><p class="muted small">Tickets, vendas, conversão, tempo da primeira resposta, nota, horários de pico e os produtos que mais vendem.</p><button class="btn sm" id="stOpen">Abrir o painel</button></div>';
    return h;
  }

  function bindGrow(box, d, serverId) {
    const as = $("#asSave", box);
    if (as) as.onclick = async () => {
      $("#asErr", box).textContent = "";
      try { await Api.put("/api/shop/" + serverId, Object.assign({}, curSettings(d), { assistantEnabled: $("#asOn", box).checked, faqText: $("#asFaq", box).value })); A().toast("Atendimento salvo.", true); } catch (e) { $("#asErr", box).textContent = e.message; }
    };
    const po = $("#pubOn", box);
    if (po) po.onchange = async () => { try { await Api.put("/api/shop/" + serverId, Object.assign({}, curSettings(d), { publicPage: po.checked })); A().toast(po.checked ? "Vitrine pública ligada." : "Vitrine pública desligada.", true); manage(box, serverId); } catch (e) { A().toast(e.message); po.checked = !po.checked; } };
    const lg = $("#lvGo", box);
    if (lg) lg.onclick = async () => {
      const ids = $$(".lvP", box).filter(x => x.checked).map(x => +x.value);
      if (ids.length > 3) { $("#lvErr", box).textContent = "Escolha até 3 produtos."; return; }
      try { await Api.post("/api/shop/" + serverId + "/live", { channelId: +$("#lvCh", box).value, productIds: ids }); A().toast("Live começou! O cartão AO VIVO está na vitrine.", true); manage(box, serverId); } catch (e) { $("#lvErr", box).textContent = e.message; }
    };
    const ls = $("#lvStop", box);
    if (ls) ls.onclick = async () => { try { await Api.del("/api/shop/" + serverId + "/live"); A().toast("Live encerrada.", true); manage(box, serverId); } catch (e) { A().toast(e.message); } };
    const so = $("#stOpen", box);
    if (so) so.onclick = () => statsModal(serverId, 30);
  }

  async function statsModal(serverId, days) {
    let s;
    try { s = await Api.get("/api/shop/" + serverId + "/stats?days=" + days); } catch (e) { A().toast(e.message); return; }
    const max = Math.max(1, ...s.byHour);
    const bars = '<div class="st-hours">' + s.byHour.map((n, h) => '<div title="' + h + 'h: ' + n + ' ticket(s)"><i style="height:' + Math.round(100 * n / max) + '%"></i><small>' + (h % 3 === 0 ? h : "") + "</small></div>").join("") + "</div>";
    const card = (k, v, sub) => '<div class="st-c"><small>' + esc(k) + "</small><b>" + esc(v) + "</b>" + (sub ? "<small>" + esc(sub) + "</small>" : "") + "</div>";
    const back = A().modal("📊 Painel da loja", '<div class="st-range">' + [7, 30, 90].map(n => '<button class="btn sm' + (n === s.days ? " primary" : "") + '" data-d="' + n + '">' + n + " dias</button>").join("") + "</div>" +
      '<div class="st-grid">' + card("Tickets", String(s.tickets), s.open + " abertos") + card("Vendas", String(s.sold), s.conversion.toLocaleString("pt-BR") + "% de conversão") + card("Vendido", s.revenue, s.paidPix ? s.paidPix + " pelo Pix automático" : "") +
      card("1ª resposta", s.firstReplyMinutes == null ? "—" : (s.firstReplyMinutes < 1 ? "< 1 min" : s.firstReplyMinutes.toLocaleString("pt-BR") + " min"), "mediana") + card("Nota", s.rating == null ? "—" : s.rating.toLocaleString("pt-BR") + " ★", s.reviews + " avaliação(ões)") + "</div>" +
      "<h3>Tickets por hora (Brasília)</h3>" + bars +
      (s.top.length ? '<h3>Mais vendidos</h3><table class="grid"><thead><tr><th>Produto</th><th>Tickets</th><th>Vendas</th></tr></thead><tbody>' + s.top.map(t => "<tr><td>" + esc(t.product) + "</td><td>" + t.tickets + "</td><td>" + t.sold + "</td></tr>").join("") + "</tbody></table>" : '<p class="muted">Sem tickets no período.</p>'),
      [{ text: "Fechar", cls: "primary" }], { wide: true });
    $$("[data-d]", back).forEach(b => b.onclick = () => { back.remove(); statsModal(serverId, +b.dataset.d); });
  }

  function referralModal(r) {
    const link = location.origin + "/app/#/entrar/" + encodeURIComponent(r.code);
    A().modal("📣 Indicar esta loja", '<p>Mande o seu link para os amigos. Quando alguém entrar por ele e fizer a <b>primeira compra</b> nesta loja, você ganha <b>' + (+r.pearls) + " pérolas</b> (até 10 indicações por mês).</p>" +
      '<div class="field"><label>Seu link</label><input class="input" readonly value="' + esc(link) + '"></div><div class="field"><label>Ou o código do convite</label><input class="input" readonly value="' + esc(r.code) + '"></div>' +
      '<p class="muted small">Entraram pelo seu link: <b>' + (+r.joined) + "</b> • compraram: <b>" + (+r.rewarded) + "</b></p>",
      [{ text: "Copiar link", cls: "primary", onClick: () => { copyText(link); A().toast("Link copiado.", true); } }]);
  }

  function referralReward(d) { if (d) A().toast("📣 Indicação: alguém que você indicou comprou em " + (d.server || "uma loja") + " — +" + (d.pearls || 0) + " pérolas!", true); }

  // v7.33: o que já está salvo (para salvar só o pagamento sem mexer no resto)
  function curSettings(d) { const s = d.settings || {}; return { enabled: d.enabled, name: s.name, about: s.about, hours: s.hours, isOpen: s.isOpen !== false, legalEnabled: !!s.legalEnabled, legalText: s.legalText || "" }; }
  // v7.35: os 3 jeitos de receber (cada um só aparece se o VYRON deixou ligado no painel)
  function payHtml(d) {
    const p = d.payment || {}, m = p.modes || { pix: true, oauth: false, ext: false };
    let h = '<div class="card" style="margin-top:16px"><b>💸 Como a loja recebe</b><p class="muted small">O dinheiro vai <b>direto para a loja</b>: o VYRON não recebe, não guarda e não cobra nada. ' +
      'No ticket aparece o botão "Pagar com Pix" com o valor do produto. Se a loja tiver mais de um jeito configurado, vale primeiro o sistema da loja, depois o Mercado Pago conectado, depois a chave Pix.</p>';
    if (m.pix) h += '<h4>1. Chave Pix (simples)</h4><div class="form-grid"><div class="field"><label>Chave Pix</label><input class="input" id="payKey" maxlength="77" value="' + esc(p.pixKey || "") + '" placeholder="e-mail, +55..., CPF/CNPJ ou aleatória"></div>' +
      '<div class="field"><label>Nome de quem recebe</label><input class="input" id="payName" maxlength="25" value="' + esc(p.pixName || "") + '"></div>' +
      '<div class="field"><label>Cidade</label><input class="input" id="payCity" maxlength="15" value="' + esc(p.pixCity || "") + '"></div></div>' +
      '<small class="muted">O cliente paga pelo "copia e cola" e a equipe confirma ("Marcar como vendido").</small><div><button class="btn primary sm" id="paySave">Salvar chave Pix</button></div>';
    if (m.oauth || p.mpMode) {
      h += '<h4 style="margin-top:14px">2. Mercado Pago (automático)</h4>';
      if (p.mpMode === "oauth") h += '<p class="small">✔ Conectado pela autorização do Mercado Pago' + (p.mpExpires ? " (renova sozinho; vence em " + esc(fmtDate(p.mpExpires, false)) + ")" : "") + '. Pix com QR Code e confirmação automática.</p><button class="btn sm danger" id="mpOff">Desconectar</button>';
      else if (p.mpMode === "legacy") h += '<p class="small error-text">Esta loja usa um Access Token colado (jeito antigo, menos seguro).' + (m.oauth ? ' Conecte pelo botão e depois tire o antigo.' : "") + '</p>' + (m.oauth ? '<button class="btn sm primary" id="mpOn">Conectar com Mercado Pago</button> ' : "") + '<button class="btn sm danger" id="mpOff">Tirar o token antigo</button>';
      else h += '<p class="muted small">Você entra na sua conta do Mercado Pago e autoriza o VYRON. Nenhuma senha ou chave é copiada; dá para desconectar a qualquer momento aqui ou no Mercado Pago. Só o dono do servidor conecta.</p><button class="btn sm primary" id="mpOn">Conectar com Mercado Pago</button>';
    }
    if (m.ext) {
      h += '<h4 style="margin-top:14px">3. Sistema da própria loja (as chaves ficam só com você)</h4><p class="muted small">Para quem não quer dar nenhum acesso ao VYRON: um sistema seu (n8n, Make, Cloudflare Worker, seu site) cria o Pix no seu Mercado Pago e avisa o VYRON quando for pago, com assinatura. ' +
        '<a href="/ajuda/conector-loja.js" target="_blank" rel="noopener">Baixe o conector pronto (Cloudflare Worker)</a> — as instruções estão no começo do arquivo.</p>' +
        '<div class="field"><label>Endereço do seu sistema (https)</label><input class="input" id="extUrl" maxlength="500" value="' + esc(p.extUrl || "") + '" placeholder="https://minha-loja.workers.dev/vyron"></div>' +
        (p.extPaidUrl ? '<small class="muted">Endereço para o seu sistema avisar "pago": <code>' + esc(p.extPaidUrl) + "</code></small>" : "") +
        '<div class="buy-a"><button class="btn sm primary" id="extSave">Salvar endereço</button>' + (p.extUrl ? '<button class="btn sm" id="extSecret">' + (p.extSecret ? "Gerar segredo novo" : "Gerar segredo") + "</button>" : "") + "</div>" +
        '<small class="muted">O segredo assina os avisos nos dois sentidos (X-Vyron-Signature, HMAC-SHA256). Ele aparece uma vez só — guarde no seu sistema.</small>';
    }
    return h + '<div class="error-text" id="payErr"></div></div>';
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
    const back = A().modal(p.id ? "Editar produto" : "Novo produto",
      '<div class="field"><label>Nome</label><input class="input" id="pmN" maxlength="100" value="' + esc(p.name) + '"></div>' +
      '<div class="field"><label>Descrição</label><textarea class="input" id="pmD" maxlength="2000" rows="4">' + esc(p.description || "") + "</textarea></div>" +
      '<div class="form-grid"><div class="field"><label>Preço (R$)</label><input class="input" id="pmP" inputmode="decimal" value="' + ((p.priceCents || 0) / 100).toFixed(2).replace(".", ",") + '"></div>' +
      '<div class="field"><label>Estoque</label><input class="input" id="pmS" type="number" min="0" placeholder="vazio = sem controle" value="' + (p.stock ?? "") + '"></div></div>' +
      '<label class="check"><input type="checkbox" id="pmA"' + (p.active ? " checked" : "") + "> Disponível na vitrine</label>" +
      '<label class="check"><input type="checkbox" id="pmSteam"' + (p.requireSteam ? " checked" : "") + '> Só para quem conectou a Steam <small class="muted">(a equipe vê nível e jogos do comprador no ticket — bom para chaves e itens de jogos)</small></label>' +   // v7.34
      // v7.33: entrega automática quando a venda é confirmada
      '<div class="card" style="margin-top:10px"><b>📦 Entrega automática</b> <small class="muted">' + (p.hasDelivery ? "configurada" + (p.deliveryMode === "each" ? " • " + p.deliveryLeft + " restando" : "") : "nenhuma") + '</small>' +
      '<div class="field"><label>O que entregar (só o comprador vê; fica cifrado)</label><textarea class="input" id="pmDel" rows="3" maxlength="50000" placeholder="' + (p.hasDelivery ? "deixe vazio para manter o que já está salvo" : "chave, link, instruções...") + '"></textarea></div>' +
      '<div class="form-grid"><div class="field"><label>Modo</label><select class="input" id="pmDm"><option value="same"' + (p.deliveryMode !== "each" ? " selected" : "") + '>O mesmo texto para todos</option><option value="each"' + (p.deliveryMode === "each" ? " selected" : "") + ">Uma linha por venda (lista de chaves)</option></select></div>" +
      '<div class="field"><label>Cargo dado ao comprador</label><select class="input" id="pmRole"><option value="">nenhum</option></select></div></div>' +
      (p.hasDelivery ? '<label class="check"><input type="checkbox" id="pmDelClear"> Apagar a entrega salva</label>' : "") + "</div>" +
      '<p class="muted small">O preço é só para exibir: o pagamento é combinado no ticket, direto com a loja. O estoque baixa sozinho quando a equipe marca "vendido".</p><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async back => {
        const price = Math.round(parseFloat(($("#pmP", back).value || "0").replace(/\./g, "").replace(",", ".")) * 100);
        if (!(price >= 0)) throw new Error("Preço inválido.");
        const stockV = $("#pmS", back).value.trim();
        const body = { name: $("#pmN", back).value.trim(), description: $("#pmD", back).value.trim(), priceCents: price, stock: stockV === "" ? null : Math.max(0, +stockV), active: $("#pmA", back).checked, position: p.position || 0,
          requireSteam: $("#pmSteam", back).checked };   // v7.34
        const dv = $("#pmDel", back).value, clr = $("#pmDelClear", back);   // v7.33
        if (clr && clr.checked) body.delivery = ""; else if (dv.trim()) body.delivery = dv;
        body.deliveryMode = $("#pmDm", back).value;
        const rv = $("#pmRole", back).value; if (rv) body.deliveryRoleId = +rv; else body.clearDeliveryRole = true;
        if (p.id) await Api.put("/api/shop/" + serverId + "/products/" + p.id, body); else await Api.post("/api/shop/" + serverId + "/products", body);
        A().toast("Produto salvo.", true); if (after) after();
      } }]);
    // v7.33: cargos sem permissões (ex.: "Cliente") para a entrega automática
    Api.get("/api/servers/" + serverId + "/roles").then(roles => {
      const sel = $("#pmRole", back); if (!sel) return;
      (roles || []).filter(r => !+r.permissions && r.name !== "@everyone").forEach(r => { const o = document.createElement("option"); o.value = r.id; o.textContent = r.name; if (r.id === p.deliveryRoleId) o.selected = true; sel.appendChild(o); });
    }).catch(() => {});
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

  // v7.33
  function delivered(d) { if (d) A().toast("📦 Sua entrega de " + (d.product || "compra") + " chegou" + (d.role ? " (cargo " + d.role + " liberado)" : "") + ". Veja no ticket ou em Minhas compras.", true); }
  function restock(d) { if (d) A().toast("🔔 " + (d.name || "Produto") + " " + (d.reason || "") + " em " + (d.shop || "uma loja") + " — " + (d.price || ""), true); }

  window.VyShop = { referralReward, delivered, restock, cardHtml, cardClick, purchases, ticketClosed, manage, openTerms, reviewModal, money, scamWarning, scamAlert, disputeUpdated, verificationDecided };
})();
