// VYRON v6.42 — Dicas (tooltips) desenhadas DENTRO da página, no lugar da dica nativa do navegador (atributo title).
// A dica nativa do WebView2 é uma janela do Windows por cima de tudo: quando a página some (trocou de canal, minimizou a
// sala) ela podia ficar presa no canto da tela, por cima de outros programas — e aparecia até na transmissão de tela.
// Aqui: ao passar o mouse, o "title" vira "data-vytip" (o navegador não mostra mais a dele) e a dica é um elemento da
// própria página, que nunca sai da janela e some ao sair, rolar, clicar, trocar de janela ou esconder a página.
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
  /** Tira o title (o navegador não mostra a dica dele) e guarda o texto. */
  function take(el) {
    const t = el.getAttribute("title");
    if (t !== null) { el.setAttribute("data-vytip", t); el.removeAttribute("title"); }
    return el.getAttribute("data-vytip") || "";
  }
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
    const el = e.target && e.target.closest ? e.target.closest("[title],[data-vytip]") : null;
    if (!el || el === document.documentElement || el === document.body) { hide(); return; }
    const t = take(el);
    if (el === cur) return;
    hide();
    if (!t) return;
    cur = el; lastEv = e;
    timer = setTimeout(() => show(el), 400);
  }, true);
  document.addEventListener("mousemove", e => { lastEv = e; place(e); }, true);
  document.addEventListener("mouseout", e => { if (cur && (!e.relatedTarget || !cur.contains(e.relatedTarget))) hide(); }, true);
  for (const ev of ["mousedown", "wheel", "keydown", "scroll", "blur"]) window.addEventListener(ev, hide, true);
  document.addEventListener("visibilitychange", hide);
  document.addEventListener("mouseleave", hide);
})();
