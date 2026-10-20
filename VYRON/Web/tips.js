// VYRON v6.42 — Dicas (tooltips) desenhadas DENTRO da página, no lugar da dica nativa do navegador (atributo title).
// A dica nativa do WebView2 é uma janela do Windows por cima de tudo: quando a página some (trocou de canal, minimizou a
// sala) ela podia ficar presa no canto da tela, por cima de outros programas — e aparecia até na transmissão de tela.
// v6.43: na v6.42 o "title" só era trocado quando o mouse chegava no elemento — tarde demais: o navegador já tinha lido o
// texto e às vezes mostrava a dica dele (e ela ficava presa no canto, com o nome de quem reagiu, por exemplo). Agora um
// observador troca TODO "title" por "data-vytip" no mesmo instante em que ele aparece na página (antes de qualquer
// movimento do mouse), então o navegador nunca tem uma dica para mostrar.
"use strict";
(function () {
  if (window.__vyTips) return;
  window.__vyTips = true;
  let tip = null, cur = null, timer = 0, lastEv = null;

  function ensure() {
    if (tip || !document.body) return tip;
    tip = document.createElement("div");
    tip.setAttribute("role", "tooltip");
    tip.style.cssText = "position:fixed;z-index:2147483647;pointer-events:none;display:none;max-width:320px;white-space:pre-line;" +
      "background:#111214;color:#dbdee1;font:12px/1.35 'Segoe UI',system-ui,sans-serif;padding:5px 8px;border-radius:6px;" +
      "box-shadow:0 4px 14px rgba(0,0,0,.45);border:1px solid rgba(255,255,255,.08)";
    document.body.appendChild(tip);
    return tip;
  }
  /** Tira o title (o navegador não tem dica para mostrar) e guarda o texto em data-vytip. */
  function strip(el) {
    if (!el || el.nodeType !== 1) return;
    const t = el.getAttribute("title");
    if (t === null) return;
    el.setAttribute("data-vytip", t);
    el.removeAttribute("title");
    if (el === cur && tip && tip.style.display !== "none") { if (t) { tip.textContent = t; place(lastEv); } else hide(); }
  }
  function scan(node) {
    if (!node || node.nodeType !== 1) return;
    strip(node);
    const list = node.querySelectorAll("[title]");
    for (let i = 0; i < list.length; i++) strip(list[i]);
  }
  scan(document.documentElement);
  new MutationObserver(recs => {
    for (const r of recs) {
      if (r.type === "attributes") strip(r.target);
      else for (const n of r.addedNodes) scan(n);
    }
  }).observe(document.documentElement, { subtree: true, childList: true, attributes: true, attributeFilter: ["title"] });

  function place(e) {
    if (!tip || tip.style.display === "none" || !e) return;
    const w = tip.offsetWidth, h = tip.offsetHeight, vw = window.innerWidth, vh = window.innerHeight;
    let x = e.clientX + 12, y = e.clientY + 18;
    if (x + w > vw - 4) x = Math.max(4, vw - w - 4);
    if (y + h > vh - 4) y = Math.max(4, e.clientY - h - 10);
    tip.style.left = x + "px"; tip.style.top = y + "px";
  }
  function hide() { clearTimeout(timer); cur = null; if (tip) tip.style.display = "none"; }
  function show(el) {
    if (cur !== el || !el.isConnected) return;
    const t = el.getAttribute("data-vytip");
    if (!t || !ensure()) return;
    tip.textContent = t; tip.style.display = "block"; place(lastEv);
  }

  document.addEventListener("mouseover", e => {
    const el = e.target && e.target.closest ? e.target.closest("[data-vytip],[title]") : null;
    if (!el || el === document.documentElement || el === document.body) { hide(); return; }
    strip(el);
    if (el === cur) return;
    hide();
    if (!el.getAttribute("data-vytip")) return;
    cur = el; lastEv = e;
    timer = setTimeout(() => show(el), 400);
  }, true);
  document.addEventListener("mousemove", e => { lastEv = e; place(e); }, true);
  document.addEventListener("mouseout", e => { if (cur && (!e.relatedTarget || !cur.contains(e.relatedTarget))) hide(); }, true);
  for (const ev of ["mousedown", "wheel", "keydown", "scroll", "blur"]) window.addEventListener(ev, hide, true);
  document.addEventListener("visibilitychange", hide);
  document.addEventListener("mouseleave", hide);
})();
