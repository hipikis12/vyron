// VYRON web (v7.04) — Arsenal Abissal: loja de itens com pérolas, inventário (equipar), vitrine do perfil, certificado
// dos itens únicos e extrato. O servidor confere tudo de novo (dono do item, saldo, preço, idade para comprar pérolas).
"use strict";
(function () {
  const { Api, esc, fmtDate } = window.Vy;
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => [...(r || document).querySelectorAll(s)];
  const A = () => window.VyApp;
  const I = () => window.VyItems;
  const brl = v => (+v).toLocaleString("pt-BR", { style: "currency", currency: "BRL" });
  const PEARL = '<span class="pearl" aria-hidden="true"></span>';
  const REASON = { "login diário": "Entrada do dia", "voz": "Tempo em sala de voz", "mensagens": "Mensagens" };
  const st = { tab: "loja", slot: "frame", region: "", cat: null, me: null, ledger: null, busy: false };

  async function load() {
    const [cat, me, gi] = await Promise.all([st.cat ? Promise.resolve(st.cat) : Api.get("/api/items/catalog"), Api.get("/api/items/me"), Api.get("/api/items/gift-info").catch(() => null)]);
    st.cat = cat; st.me = me; st.gift = gi;   // v7.10: presentes e Premium com pérolas
  }
  const item = id => st.cat && st.cat.items.find(x => x.id === id);
  const owns = id => st.me && st.me.owned.some(o => o.itemId === id);
  const rar = r => (I().RAR[r] || I().RAR.comum);

  function pearlsChip() { return '<span class="ars-chip" title="Suas pérolas">' + PEARL + "<b>" + (st.me ? st.me.pearls.toLocaleString("pt-BR") : "…") + "</b></span>"; }

  /** Abre o Arsenal no lugar da conversa. tab: loja | inventario | extrato */
  async function open(main, tab) {
    if (tab) st.tab = tab;
    main.innerHTML = '<div class="main-head"><button class="icon-btn menu-toggle" data-act="toggleSide">☰</button><span class="ico">🔱</span><span class="t">Arsenal Abissal</span><span class="sp"></span><span id="arsChip">' + pearlsChip() + '</span><button class="btn primary small ars-topup" id="arsTopup" hidden>➕ Colocar saldo</button></div>' +
      '<div class="arsenal" id="ars">' + A().skel("list", 4) + "</div>";
    try { await load(); } catch (e) { $("#ars").innerHTML = '<div class="empty">' + esc(e.message) + "</div>"; return; }
    render();
  }
  function render() {
    const box = $("#ars"); if (!box || !st.me) return;
    const chip = $("#arsChip"); if (chip) chip.innerHTML = pearlsChip();
    const noBuy = !!(A().storeApp && A().storeApp());   // v7.22: app da Google Play — sem compra de pérolas com dinheiro
    const top = $("#arsTopup"); if (top) { top.hidden = noBuy || !(st.me.shop && st.me.shop.length); top.onclick = topUp; }   // v7.10
    if (!st.me.enabled) { box.innerHTML = '<div class="empty">O Arsenal está fechado no momento. Volte mais tarde 🌊</div>'; return; }
    const tabs = [["loja", "🛒 Loja"], ["inventario", "🎒 Inventário"], ["extrato", "📜 Extrato"]];
    box.innerHTML = earnHtml() +
      '<div class="ars-tabs" role="tablist">' + tabs.map(t => '<button role="tab" class="ars-tab' + (st.tab === t[0] ? " on" : "") + '" data-tab="' + t[0] + '">' + t[1] + "</button>").join("") + "</div>" +
      '<div id="arsBody"></div>';
    $$(".ars-tab", box).forEach(b => b.onclick = () => { st.tab = b.dataset.tab; render(); });
    const daily = $("#arsDaily", box); if (daily) daily.onclick = claimDaily;
    $$("[data-pack]", box).forEach(b => b.onclick = () => buyPack(b.dataset.pack, b));
    const pm = $("#arsPremMe", box); if (pm) pm.onclick = () => premium(false);
    const pg = $("#arsPremGift", box); if (pg) pg.onclick = () => premium(true);
    if (st.tab === "loja") renderShop(); else if (st.tab === "inventario") renderInventory(); else renderLedger();
  }
  function earnHtml() {
    const t = st.me.today || {};
    const bar = (v, cap) => '<span class="ars-bar"><i style="width:' + Math.min(100, cap ? Math.round(100 * v / cap) : 0) + '%"></i></span>';
    let h = '<div class="ars-earn"><div class="ars-earn-main"><div class="ars-big">' + PEARL + "<b>" + st.me.pearls.toLocaleString("pt-BR") + "</b> pérolas</div>" +
      '<p class="muted small">Ganhe pérolas usando o VYRON: entrando no dia, conversando em salas de voz e mandando mensagens (com limite por dia).</p></div>' +
      '<div class="ars-today"><button class="btn primary" id="arsDaily"' + (t.dailyTaken ? " disabled" : "") + ">" + (t.dailyTaken ? "✓ Pérolas do dia pegas" : "🎁 Pegar " + (t.daily || 0) + " pérolas do dia") + "</button>" +
      '<div class="ars-prog"><span>🎙️ Voz</span>' + bar(t.voice, t.voiceCap) + "<small>" + (t.voice || 0) + "/" + (t.voiceCap || 0) + "</small></div>" +
      '<div class="ars-prog"><span>💬 Mensagens</span>' + bar(t.msgs, t.msgsCap) + "<small>" + (t.msgs || 0) + "/" + (t.msgsCap || 0) + "</small></div></div></div>";
    if (st.me.shop && st.me.shop.length && !(A().storeApp && A().storeApp()))   // v7.22: no app da Google Play não aparece
      h += '<div class="ars-packs"><span class="muted small">➕ Colocar saldo (Mercado Pago: PIX, cartão ou boleto · maiores de 18 anos):</span>' +
        st.me.shop.map(p => '<button class="btn" data-pack="' + esc(p.id) + '">' + PEARL + " " + p.pearls.toLocaleString("pt-BR") + " · " + brl(p.price) + "</button>").join("") + "</div>";
    const g = st.gift;
    if (g && g.premiumPearls30 > 0)   // v7.10: Premium com o saldo
      h += '<div class="ars-prem"><span>💎 <b>Premium com pérolas</b> · ' + PEARL + " " + g.premiumPearls30.toLocaleString("pt-BR") + ' por mês</span><span><button class="btn small" id="arsPremMe">Para mim</button><button class="btn primary small" id="arsPremGift">🎁 Dar de presente</button></span></div>';
    return h;
  }
  async function claimDaily(e) {
    const b = e.currentTarget; b.disabled = true;
    try { const r = await Api.post("/api/items/daily"); st.me.pearls = r.pearls; st.me.today.dailyTaken = true; A().toast(r.got ? "🎁 +" + r.got + " pérolas!" : "Você já pegou as pérolas de hoje.", true); render(); }
    catch (ex) { A().toast(ex.message); b.disabled = false; }
  }
  /** v7.10: escolher um pacote de pérolas (Mercado Pago abre no navegador). */
  function topUp() {
    if (A().storeApp && A().storeApp()) return;   // v7.22
    const back = A().modal("Colocar saldo", '<p class="muted" style="margin-top:0">Escolha quantas pérolas. O pagamento é pelo Mercado Pago (PIX, cartão ou boleto) e as pérolas entram sozinhas quando for aprovado. Só para maiores de 18 anos.</p>' +
      '<div class="ars-packgrid">' + st.me.shop.map(p => '<button class="ars-pack" data-pk="' + esc(p.id) + '"><span class="pearl"></span><b>' + p.pearls.toLocaleString("pt-BR") + "</b><small>pérolas</small><em>" + brl(p.price) + "</em></button>").join("") + "</div>", [{ text: "Fechar", cls: "link" }]);
    $$("[data-pk]", back).forEach(b => b.onclick = async () => { await buyPack(b.dataset.pk, b); back.remove(); });
  }
  const giftsLeftTxt = () => st.gift ? " Você ainda pode mandar " + st.gift.giftsLeft + " presente(s) hoje." : "";
  /** v7.10: comprar um item da loja para outra pessoa. */
  function giftItem(id) {
    const it = item(id); if (!it) return;
    A().modal("🎁 Presentear: " + it.name, '<div class="ars-giftart">' + I().art(it.id, 96) + '</div><p class="muted" style="margin-top:0">Custa ' + PEARL + " " + it.price.toLocaleString("pt-BR") + " do seu saldo (você tem " + st.me.pearls.toLocaleString("pt-BR") + ")." + (it.limited ? " Edição limitada: vai com o próximo número livre." : "") + giftsLeftTxt() + "</p>" +
      '<div class="field"><label>Para quem (nome de usuário)</label><input class="input" id="gfTo" maxlength="40" placeholder="@usuario"></div><div class="field"><label>Recado (opcional)</label><input class="input" id="gfNote" maxlength="120" placeholder="Feliz aniversário! 🎉"></div><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "🎁 Presentear", cls: "primary", onClick: async b => {
        const to = $("#gfTo", b).value.trim(); if (!to) throw new Error("Diga para quem.");
        const r = await Api.post("/api/items/gift-buy", { itemId: id, toUsername: to, note: $("#gfNote", b).value.trim() });
        st.me.pearls = r.pearls; if (st.gift) st.gift.giftsLeft = Math.max(0, st.gift.giftsLeft - 1); if (r.serial) it.sold = (it.sold || 0) + 1;
        A().toast("🎁 " + it.name + " foi para @" + to.replace(/^@/, "") + "!", true); render();
      } }]);
  }
  /** v7.10: Premium com pérolas (para mim ou de presente). */
  function premium(gift) {
    const price = st.gift.premiumPearls30;
    const opts = [1, 3, 6, 12].map(m => '<option value="' + m + '">' + (m === 1 ? "1 mês" : m + " meses") + " — " + (price * m).toLocaleString("pt-BR") + " pérolas</option>").join("");
    A().modal(gift ? "🎁 Dar Premium de presente" : "💎 Premium com pérolas", '<p class="muted" style="margin-top:0">Sai do seu saldo (você tem ' + PEARL + " " + st.me.pearls.toLocaleString("pt-BR") + "). Se a pessoa já tem Premium, os dias se somam." + (gift ? giftsLeftTxt() : "") + "</p>" +
      '<div class="field"><label>Quanto tempo</label><select class="input" id="pmMonths">' + opts + "</select></div>" +
      (gift ? '<div class="field"><label>Para quem (nome de usuário)</label><input class="input" id="pmTo" maxlength="40" placeholder="@usuario"></div><div class="field"><label>Recado (opcional)</label><input class="input" id="pmNote" maxlength="120"></div>' : "") + '<div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: gift ? "🎁 Presentear" : "💎 Ativar", cls: "primary", onClick: async b => {
        const months = +$("#pmMonths", b).value || 1;
        const to = gift ? $("#pmTo", b).value.trim() : "";
        if (gift && !to) throw new Error("Diga para quem.");
        const r = await Api.post("/api/items/premium", { months, toUsername: to || null, note: gift ? $("#pmNote", b).value.trim() : "" });
        st.me.pearls = r.pearls; if (gift && st.gift) st.gift.giftsLeft = Math.max(0, st.gift.giftsLeft - 1);
        A().toast(gift ? "🎁 Premium enviado para @" + to.replace(/^@/, "") + "!" : "💎 Premium ativo até " + fmtDate(r.premiumUntil, false) + "!", true); render();
        if (!gift && A().loadBilling) A().loadBilling();
      } }]);
  }
  async function buyPack(id, b) {
    if (A().storeApp && A().storeApp()) return;   // v7.22: sem compra com dinheiro no app da Google Play
    b.disabled = true;
    try { const r = await Api.post("/api/billing/pearls/" + encodeURIComponent(id)); window.open(r.url, "_blank", "noopener"); A().toast("Abrimos o Mercado Pago em outra aba. As pérolas entram assim que o pagamento for aprovado.", true); }
    catch (ex) { A().toast(ex.message); }
    finally { b.disabled = false; }
  }

  // ── loja ──
  // v7.07: coleções (Mergulho Cósmico × Brasil, por região)
  const REGIONS = [["", "Tudo"], ["featured", "⭐ Destaques"], ["cosmo", "🌊 Mergulho Cósmico"], ["Brasil", "🇧🇷 Brasil"], ["Norte", "Norte"], ["Nordeste", "Nordeste"], ["Centro-Oeste", "Centro-Oeste"], ["Sudeste", "Sudeste"], ["Sul", "Sul"], ["limited", "⏳ Edição limitada"]];
  const inRegion = it => !st.region ? true : st.region === "cosmo" ? (!it.tag || it.tag === "Mergulho Cósmico") : st.region === "limited" ? it.limited : st.region === "featured" ? (it.featured || it.isNew) : st.region === "Brasil" ? (it.tag && it.tag !== "Mergulho Cósmico") : it.tag === st.region;
  function regionChips() {
    return '<div class="ars-regions">' + REGIONS.map(r => '<button class="ars-region' + ((st.region || "") === r[0] ? " on" : "") + '" data-region="' + esc(r[0]) + '">' + esc(r[1]) + "</button>").join("") + "</div>";
  }
  const mySerial = id => { const o = st.me && st.me.owned.find(x => x.itemId === id); return o ? o.serial : 0; };
  function slotTabs() {
    return '<div class="ars-slots">' + st.cat.slots.map(s => '<button class="ars-slot' + (st.slot === s.id ? " on" : "") + '" data-slot="' + esc(s.id) + '">' + esc(s.name) + "</button>").join("") + "</div>";
  }
  /** v7.12: preço com a promoção do painel (o de antes riscado) */
  function priceHtml(it) {
    return '<span class="ars-price">' + (it.basePrice > it.price ? '<s class="ars-old">' + it.basePrice.toLocaleString("pt-BR") + "</s> " : "") + PEARL + " " + it.price.toLocaleString("pt-BR") + "</span>";
  }
  function card(it, foot) {
    const r = rar(it.rarity);
    return '<div class="ars-card r-' + esc(it.rarity) + '" style="--rc:' + r.color + '"><div class="ars-art">' + I().art(it.id, 84) + "</div>" +
      (it.tag ? '<span class="ars-tag">' + esc(it.tag) + "</span>" : "") + (it.limited ? '<span class="ars-lim">⏳ ' + Math.max(0, it.maxCopies - (it.sold || 0)) + " de " + it.maxCopies + "</span>" : "") +
      (it.featured || it.isNew ? '<span class="ars-flag">' + (it.featured ? "⭐ DESTAQUE" : "✨ NOVO") + "</span>" : "") +
      '<div class="ars-name">' + esc(it.name) + '</div><div class="ars-rar">' + r.label + (it.unique ? " · 1 DE 1" : it.limited ? " · EDIÇÃO LIMITADA" : "") + "</div>" +
      '<p class="ars-desc">' + esc(it.desc) + "</p>" + foot + "</div>";
  }
  function renderShop() {
    const body = $("#arsBody");
    // v7.07: escolhendo uma coleção, mostra todos os espaços dela juntos
    const list = st.cat.items.filter(x => (st.region ? true : x.slot === st.slot) && inRegion(x))
      .sort((a, b) => (b.featured ? 2 : b.isNew ? 1 : 0) - (a.featured ? 2 : a.isNew ? 1 : 0));   // v7.12: destaques e novidades primeiro
    const sale = st.cat.sale;
    body.innerHTML = (sale ? '<div class="ars-sale">🏷️ <b>' + esc(sale.title || "Promoção") + "</b> · " + sale.percent + "% de desconto em toda a loja" + (sale.until ? " até " + esc(fmtDate(sale.until, true)) : "") + "</div>" : "") + regionChips() + (st.region ? "" : slotTabs()) + (list.length ? "" : '<div class="empty">Nada aqui ainda.</div>') + '<div class="ars-grid">' + list.map(it => {
      let foot;
      if (owns(it.id)) foot = '<div class="ars-foot"><span class="ars-own">✓ Você tem' + (mySerial(it.id) ? " Nº " + String(mySerial(it.id)).padStart(3, "0") : "") + '</span><span>' + (it.maxCopies ? '<button class="btn small link" data-cert="' + esc(it.id) + '" data-serial="' + mySerial(it.id) + '" title="Certificado">📜</button>' : "") + '<button class="btn small" data-equip="' + esc(it.id) + '">' + (st.me.equipped[it.slot] === it.id ? "Equipado" : "Equipar") + "</button></span></div>";
      else if (it.limited && it.shop && (it.sold || 0) >= it.maxCopies) foot = '<div class="ars-foot"><span class="muted small">Esgotado</span></div>';
      else if (it.limited && it.shop) foot = '<div class="ars-foot">' + priceHtml(it) + '<button class="btn primary small" data-buy="' + esc(it.id) + '"' + (st.me.pearls < it.price ? " disabled title=\"Pérolas insuficientes\"" : "") + ">Comprar</button></div>";
      else if (it.unique || it.maxCopies) {
        const o = it.owners && it.owners[0];
        foot = '<div class="ars-foot"><span class="muted small">' + (o ? "De " + esc(o.name) : "Ainda sem dono") + '</span><button class="btn small" data-cert="' + esc(it.id) + '">📜 Certificado</button></div>';
      } else if (!it.shop) foot = '<div class="ars-foot"><span class="muted small">Só em eventos</span></div>';
      else foot = '<div class="ars-foot">' + priceHtml(it) + '<button class="btn primary small" data-buy="' + esc(it.id) + '"' + (st.me.pearls < it.price ? " disabled title=\"Pérolas insuficientes\"" : "") + ">Comprar</button></div>";
      if (it.shop && it.price > 0 && !it.unique && !(it.limited && (it.sold || 0) >= it.maxCopies))   // v7.10: presentear (você tendo ou não)
        foot += '<button class="ars-giftbtn" data-gift="' + esc(it.id) + '" title="Comprar de presente para alguém">🎁 Presentear</button>';
      return card(it, foot);
    }).join("") + "</div>";
    $$(".ars-slot", body).forEach(b => b.onclick = () => { st.slot = b.dataset.slot; renderShop(); });
    $$(".ars-region", body).forEach(b => b.onclick = () => { st.region = b.dataset.region; renderShop(); });
    $$("[data-buy]", body).forEach(b => b.onclick = () => buy(b.dataset.buy, b));
    $$("[data-gift]", body).forEach(b => b.onclick = () => giftItem(b.dataset.gift));
    $$("[data-equip]", body).forEach(b => b.onclick = () => equip(item(b.dataset.equip).slot, st.me.equipped[item(b.dataset.equip).slot] === b.dataset.equip ? "" : b.dataset.equip));
    $$("[data-cert]", body).forEach(b => b.onclick = () => certificate(b.dataset.cert, +b.dataset.serial || 1));
  }
  async function buy(id, b) {
    const it = item(id); if (!it) return;
    if (!await A().confirmBox("Comprar " + it.name, "Custa " + it.price.toLocaleString("pt-BR") + " pérolas. Você fica com " + (st.me.pearls - it.price).toLocaleString("pt-BR") + "." + (it.limited ? " Edição limitada: você recebe o próximo número livre." : ""), "Comprar", false)) return;
    b.disabled = true;
    try {
      const r = await Api.post("/api/items/buy", { itemId: id });
      st.me.pearls = r.pearls; st.me.owned.push({ itemId: id, serial: r.serial || 0, source: "loja", acquiredAt: new Date().toISOString() });
      if (r.serial) it.sold = (it.sold || 0) + 1;
      A().toast("✨ " + it.name + (r.serial ? " Nº " + String(r.serial).padStart(3, "0") : "") + " é seu! Equipe no Inventário.", true); render();
    } catch (ex) { A().toast(ex.message); b.disabled = false; }
  }
  async function equip(slot, id) {
    try {
      const r = await Api.post("/api/items/equip", { slot, itemId: id || "" });
      st.me.equipped = r.equipped; render();
      applyMine();
    } catch (ex) { A().toast(ex.message); }
  }
  /** O que eu equipei aparece já na lista e no chat (o servidor avisa os outros com DecoChanged). */
  function applyMine() {
    const e = st.me.equipped || {}, S = A().S;
    const deco = { frame: e.frame || null, name: e.name || null, badge: e.badge || null, bubble: e.bubble || null, pet: e.pet || null, entry: e.entry || null };
    if (window.VyApp.decoChanged) window.VyApp.decoChanged(S.me.id, Object.values(deco).some(Boolean) ? deco : null);
  }

  // ── inventário ──
  function preview() {
    const e = st.me.equipped || {}, me = A().S.me, it = I();
    const name = me.displayName || me.username;
    return '<div class="ars-preview">' + (e.banner ? '<div class="ars-pv-banner">' + it.bannerSvg(e.banner) + "</div>" : '<div class="ars-pv-banner none"></div>') +
      '<div class="ars-pv-row">' + it.wrap(A().avatar(me.id, name, me.avatarUrl, "ars-pv-av"), e.frame, 64) +
      '<div class="ars-pv-who"><b class="' + it.nameClass(e.name) + '">' + esc(name) + "</b> " + it.badgeHtml(e.badge) + '<div class="muted small">@' + esc(me.username || "") + "</div></div>" +
      (e.pet ? it.petSvg(e.pet, 52) : "") + "</div>" +
      '<div class="ars-pv-msg"><span class="' + it.bubbleClass(e.bubble) + '">Olá, tripulação! 🚀🌊</span></div></div>';
  }
  function renderInventory() {
    const body = $("#arsBody");
    const mine = st.me.owned.map(o => Object.assign({}, item(o.itemId), { serial: o.serial })).filter(x => x.id);
    let h = '<div class="ars-inv"><div class="ars-inv-left">' + preview() +
      '<h4>Vitrine do perfil <small class="muted">(até 3 itens que aparecem no seu perfil)</small></h4><div class="ars-show">' +
      (mine.length ? mine.map(x => '<label class="check"><input type="checkbox" data-show="' + esc(x.id) + '"' + ((st.me.showcase || []).includes(x.id) ? " checked" : "") + "> " + esc(x.name) + "</label>").join("") : '<p class="muted small">Você ainda não tem itens.</p>') +
      '</div></div><div class="ars-inv-right">';
    for (const s of st.cat.slots) {
      const own = mine.filter(x => x.slot === s.id);
      const cur = st.me.equipped[s.id] || "";
      h += '<div class="ars-inv-slot"><div class="ars-inv-h"><b>' + esc(s.name) + "</b>" + (cur ? '<button class="btn link small" data-off="' + esc(s.id) + '">Tirar</button>' : "") + "</div>" +
        (own.length ? '<div class="ars-inv-items">' + own.map(x => '<button class="ars-pick' + (cur === x.id ? " on" : "") + '" data-slot="' + esc(s.id) + '" data-id="' + esc(x.id) + '" title="' + esc(x.name) + '" style="--rc:' + rar(x.rarity).color + '">' +
          I().art(x.id, 44) + "<small>" + esc(x.name) + (x.serial ? " #" + x.serial : "") + "</small></button>").join("") + "</div>"
          : '<p class="muted small">Nenhum. <a href="#" data-goshop="' + esc(s.id) + '">Ver na loja</a></p>') + "</div>";
    }
    h += "</div></div>";
    body.innerHTML = h;
    $$(".ars-pick", body).forEach(b => b.onclick = () => equip(b.dataset.slot, st.me.equipped[b.dataset.slot] === b.dataset.id ? "" : b.dataset.id));
    $$("[data-off]", body).forEach(b => b.onclick = () => equip(b.dataset.off, ""));
    $$("[data-goshop]", body).forEach(a => a.onclick = e => { e.preventDefault(); st.slot = a.dataset.goshop; st.tab = "loja"; render(); });
    $$("[data-show]", body).forEach(c => c.onchange = async () => {
      const ids = $$("[data-show]:checked", body).map(x => x.dataset.show);
      if (ids.length > 3) { c.checked = false; A().toast("A vitrine mostra até 3 itens."); return; }
      try { const r = await Api.post("/api/items/showcase", { ids }); st.me.showcase = r.showcase; } catch (ex) { A().toast(ex.message); }
    });
  }

  // ── extrato ──
  async function renderLedger() {
    const body = $("#arsBody");
    body.innerHTML = A().skel("list", 4);
    try { st.ledger = await Api.get("/api/items/ledger"); } catch (ex) { body.innerHTML = '<div class="empty">' + esc(ex.message) + "</div>"; return; }
    body.innerHTML = st.ledger.length ? '<table class="pays ars-ledger">' + st.ledger.map(l => "<tr><td>" + esc(fmtDate(l.at, true)) + "</td><td>" + esc(REASON[l.reason] || l.reason) + '</td><td class="' + (l.delta < 0 ? "neg" : "pos") + '">' + (l.delta > 0 ? "+" : "") + l.delta.toLocaleString("pt-BR") + "</td><td>" + PEARL + " " + l.balance.toLocaleString("pt-BR") + "</td></tr>").join("") + "</table>"
      : '<div class="empty">Nenhuma movimentação ainda. Pegue as pérolas do dia! 🎁</div>';
  }

  // ── certificado (itens únicos / tiragem limitada) ──
  const KIND = { forjado: "🔨 Forjado e entregue", entregue: "🎖️ Entregue", presente: "🎁 Presenteado", comprado: "🛒 Comprado na loja" };
  async function certificate(itemId, serial) {
    let c;
    try { c = await Api.get("/api/items/unique/" + encodeURIComponent(itemId) + "?serial=" + (+serial || 1)); } catch (ex) { A().toast(ex.message); return; }
    const it = c.item, r = rar(it.rarity);
    const html = '<div class="ars-cert" style="--rc:' + r.color + '"><div class="ars-cert-art">' + I().art(it.id, 120) + "</div>" +
      '<div class="ars-cert-main"><div class="ars-rar">' + r.label + " · " + (c.copies === 1 ? "1 DE 1" : "Nº " + c.serial + " de " + c.copies) + "</div><h3>" + esc(it.name) + "</h3><p>" + esc(it.desc) + "</p>" +
      (c.owner ? '<p>Pertence a <a href="#" data-owner="' + c.owner.id + '"><b>' + esc(c.owner.name) + "</b></a> <span class=\"muted\">@" + esc(c.owner.username) + "</span> desde " + esc(fmtDate(c.owner.since, false)) + (c.owner.how ? " · " + esc(c.owner.how) : "") + "</p>" : '<p class="muted">Ainda não tem dono. Só se conquista em eventos do VYRON — não se compra.</p>') +
      "</div></div>" +
      (c.events && c.events.length ? '<h4>História</h4><ol class="ars-hist">' + c.events.map(e => "<li><b>" + esc(KIND[e.kind] || e.kind) + "</b> " + (e.name && e.kind !== "forjado" ? "para @" + esc(e.name) : "") + ' <span class="muted small">' + esc(fmtDate(e.at, false)) + "</span>" + (e.note ? "<div class=\"muted small\">" + esc(e.note) + "</div>" : "") + "</li>").join("") + "</ol>" : "") +
      (c.mine ? '<h4>Presentear</h4><p class="muted small">Passe o item para outra pessoa (ele sai do seu inventário). Cada item pode ser presenteado uma vez a cada 7 dias.</p>' +
        '<div class="field"><label>Nome de usuário</label><input class="input" id="giftTo" maxlength="40" placeholder="@usuario"></div><div class="field"><label>Recado (opcional)</label><input class="input" id="giftNote" maxlength="120"></div><div class="error-text"></div>' : "");
    const back = A().modal("Certificado", html, c.mine ? [{ text: "Fechar", cls: "link" }, { text: "🎁 Presentear", cls: "primary", onClick: async b => {
      const to = $("#giftTo", b).value.trim(); if (!to) throw new Error("Diga para quem.");
      if (!await A().confirmBox("Presentear " + it.name, "O item vai para @" + to.replace(/^@/, "") + " e sai do seu inventário. Não dá para desfazer.", "Presentear", true)) return false;
      await Api.post("/api/items/gift", { itemId: it.id, toUsername: to, note: $("#giftNote", b).value.trim() });
      A().toast("🎁 Presente entregue!", true); st.me = null; try { await load(); render(); } catch (e) {}
    } }] : [{ text: "Fechar", cls: "primary" }], { wide: true });
    const ow = $("[data-owner]", back); if (ow) ow.onclick = e => { e.preventDefault(); back.remove(); A().showProfile(+ow.dataset.owner); };
  }

  /** Avisos do servidor (pérolas mudaram por compra/entrega; recebeu um item). */
  function pearlsChanged(n) { if (st.me && typeof n === "number") { st.me.pearls = n; if ($("#ars")) render(); } }
  async function itemReceived(x) {
    A().toast("🎁 Você recebeu " + (x && x.name ? x.name : "um item") + (x && x.from ? " de " + x.from : "") + (x && x.note ? ": “" + x.note + "”" : "") + "!" + (x && x.itemId === "premium" ? "" : " Veja no Arsenal › Inventário."), true);
    if ($("#ars")) { try { await load(); render(); } catch (e) {} }
  }
  window.VyArsenal = { open, certificate, pearlsChanged, itemReceived };
})();
