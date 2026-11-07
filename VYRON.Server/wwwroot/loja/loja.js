// VYRON — v7.34: vitrine pública das lojas (sem conta). Só lojas que ligaram "Vitrine pública"; tudo escapado.
"use strict";
(function () {
  const main = document.getElementById("main");
  const esc = s => String(s ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
  const img = u => /^\/media\/[a-z]+\/[a-f0-9]{32}\.(png|jpg|gif|webp)$/.test(u || "") ? u : "";
  const stars = (avg, n) => n ? '<span class="stars">★ ' + Number(avg).toLocaleString("pt-BR") + "</span> <small>(" + n + (n === 1 ? " avaliação" : " avaliações") + ")</small>" : "<small>sem avaliações ainda</small>";
  async function get(path) { const r = await fetch(path, { credentials: "omit" }); if (!r.ok) throw new Error(r.status === 404 ? (await r.text()) || "Não encontrada." : "Não foi possível carregar agora."); return r.json(); }

  async function list() {
    let rows;
    try { rows = await get("/api/public/shops"); } catch (e) { main.innerHTML = '<p class="muted">' + esc(e.message) + "</p>"; return; }
    main.innerHTML = "<h1>Lojas no VYRON</h1><p class=\"lead\">Lojas dos servidores, com avaliações de compras verificadas. Compre pelo ticket, direto com a loja.</p>" +
      (rows.length ? '<div class="shop-grid">' + rows.map(s => '<a class="shop-c" href="/loja/?s=' + (+s.serverId) + '">' + (img(s.icon) ? '<img src="' + esc(img(s.icon)) + '" alt="">' : '<div class="shop-ic">🛍️</div>') +
        "<div><b>" + esc(s.name) + (s.verified ? '<span class="badge-v">✔ verificada</span>' : "") + "</b><small>" + (+s.products) + (s.products === 1 ? " produto" : " produtos") + "</small><div>" + stars(s.rating, s.reviews) + "</div>" +
        (s.about ? "<small>" + esc(s.about) + "</small>" : "") + "</div></a>").join("") + "</div>" : '<p class="muted">Nenhuma loja com vitrine pública ainda.</p>');
  }

  async function shop(id) {
    let s;
    try { s = await get("/api/public/shops/" + id); } catch (e) { main.innerHTML = '<p><a href="/loja/">‹ Todas as lojas</a></p><p class="muted">' + esc(e.message) + "</p>"; return; }
    document.title = s.name + " — loja no VYRON";
    const md = document.querySelector('meta[name="description"]'); if (md) md.setAttribute("content", (s.about || ("Produtos da loja " + s.name + " no VYRON.")).slice(0, 160));
    const join = s.invite ? "/app/#/entrar/" + encodeURIComponent(s.invite) : "/app/";
    main.innerHTML = '<p><a href="/loja/">‹ Todas as lojas</a></p><div class="shop-head">' + (img(s.icon) ? '<img src="' + esc(img(s.icon)) + '" alt="">' : "") +
      "<div><h1>" + esc(s.name) + (s.verified ? '<span class="badge-v">✔ loja verificada</span>' : "") + '</h1><div class="shop-meta">' + stars(s.owner.average, s.owner.count) + " do dono" +
      (s.owner.since ? " • no VYRON desde " + new Date(s.owner.since).getFullYear() : "") + (s.hours ? " • atendimento: " + esc(s.hours) : "") + (s.isOpen ? "" : " • fechada agora") + "</div></div></div>" +
      (s.about ? "<p>" + esc(s.about).replace(/\n/g, "<br>") + "</p>" : "") +
      '<div class="cta-row"><a class="btn primary" href="' + esc(join) + '">Entrar na loja e comprar</a><a class="btn" href="/baixar/">Baixar o VYRON</a></div>' +
      (s.products.length ? '<div class="prod-grid">' + s.products.map(p => '<div class="pcard">' + (img(p.imageUrl) ? '<img src="' + esc(img(p.imageUrl)) + '" alt="" loading="lazy">' : '<div class="ph">🛒</div>') +
        '<div class="in"><b>' + esc(p.name) + '</b><span class="pr">' + esc(p.price) + "</span>" + (p.soldOut ? '<span class="sold">Esgotado</span>' : "") + (p.description ? "<p>" + esc(p.description.slice(0, 220)) + "</p>" : "") + "</div></div>").join("") + "</div>" : '<p class="muted">Sem produtos na vitrine agora.</p>') +
      (s.reviews.length ? "<h2>Avaliações recentes</h2><div class=\"revs\">" + s.reviews.map(r => '<div class="rev"><span class="stars">' + "★".repeat(r.stars) + "☆".repeat(5 - r.stars) + "</span> <small>compra verificada • " + new Date(r.createdAt).toLocaleDateString("pt-BR") + "</small>" + (r.comment ? "<div>" + esc(r.comment) + "</div>" : "") + "</div>").join("") + "</div>" : "") +
      (s.legal ? '<p class="muted small">Esta loja publicou termos de venda (arrependimento em 7 dias e privacidade) — veja no botão "Termos da loja" dentro do VYRON.</p>' : "");
  }

  const id = +(new URLSearchParams(location.search).get("s") || 0);
  if (id > 0) shop(id); else list();
})();
