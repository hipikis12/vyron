/* VYRON v7.53 — aviso de cookies e armazenamento (site e versão web).
 * Duas escolhas: "Aceitar tudo" ou "Só o essencial".
 *  - Essencial (sempre): o cookie de login (HttpOnly) e o que o app precisa para funcionar. Não pede aceite.
 *  - Opcional (só com aceite): lembrar preferências no aparelho (localStorage: tema, sons, rascunhos...) e guardar
 *    scripts/estilos/imagens em cache (service worker) para abrir mais rápido.
 * Com "Só o essencial", o localStorage vira armazenamento da aba (sessionStorage): funciona, mas some ao fechar.
 * Não há análise, publicidade nem rastreio de terceiros. A escolha fica em localStorage "vyron.consent". */
(function () {
  "use strict";
  var KEY = "vyron.consent", PFX = "ls:", VER = 1;
  var ls = null, ss = null, rawSet = null, rawRemove = null;
  try { ls = window.localStorage; } catch (e) {}
  try { ss = window.sessionStorage; } catch (e) {}

  function read() {
    try {
      var o = JSON.parse(ls.getItem(KEY));
      if (o && o.v === VER && (o.c === "all" || o.c === "essential")) return o.c;
    } catch (e) {}
    return null;
  }
  // O app Android instalado não é "site": o aviso vale só para o navegador (as regras do app ficam na loja de aplicativos).
  var inApp = false;
  try { var cap = window.Capacitor; inApp = !!(cap && cap.isNativePlatform && cap.isNativePlatform()); } catch (e) {}
  var choice = inApp ? "all" : read();

  // Sem aceite, o localStorage das páginas passa a viver só na aba (sessionStorage com prefixo).
  if (ls && ss && window.Storage) {
    var P = Storage.prototype, g = P.getItem, s = P.setItem, r = P.removeItem;
    rawSet = s; rawRemove = r;
    var redirect = function (self, k) { return self === ls && choice !== "all" && k !== KEY; };
    P.getItem = function (k) { return redirect(this, k) ? g.call(ss, PFX + k) : g.call(this, k); };
    P.setItem = function (k, v) { return redirect(this, k) ? s.call(ss, PFX + k, v) : s.call(this, k, v); };
    P.removeItem = function (k) { return redirect(this, k) ? r.call(ss, PFX + k) : r.call(this, k); };
  }

  function tellSw() {
    try {
      if (!("serviceWorker" in navigator)) return;
      navigator.serviceWorker.getRegistration("/app/").then(function (reg) {
        var w = reg && (reg.active || reg.waiting || reg.installing);
        if (w) w.postMessage({ type: "vyron-consent", all: choice === "all" });
      }).catch(function () {});
    } catch (e) {}
  }

  function wipeOptional() {
    try { if (window.caches) caches.delete("vyron-static-v1"); } catch (e) {}
    try {
      if (!ls) return;
      var del = [];
      for (var i = 0; i < ls.length; i++) { var k = ls.key(i); if (k && k !== KEY) del.push(k); }
      del.forEach(function (k) { (rawRemove || Storage.prototype.removeItem).call(ls, k); });
    } catch (e) {}
  }

  var api = window.VyronConsent = {
    /** "all", "essential" ou null (ainda não escolheu). */
    get: function () { return choice; },
    /** true só se a pessoa aceitou o armazenamento opcional. */
    allowed: function () { return choice === "all"; },
    set: function (c) {
      if (c !== "all" && c !== "essential") return;
      var before = choice;
      choice = c;
      try { (rawSet || Storage.prototype.setItem).call(ls, KEY, JSON.stringify({ v: VER, c: c, t: Date.now() })); } catch (e) {}
      if (c === "essential" && before !== "essential") wipeOptional();
      tellSw();
      hide();
      try { window.dispatchEvent(new CustomEvent("vyron-consent", { detail: { choice: c } })); } catch (e) {}
    },
    /** Reabre o aviso (link "Cookies e armazenamento" no rodapé). */
    open: function () { show(); }
  };

  var box = null;
  function el(tag, cls, text) { var n = document.createElement(tag); if (cls) n.className = cls; if (text) n.textContent = text; return n; }
  function hide() { if (box && box.parentNode) box.parentNode.removeChild(box); box = null; }
  function show() {
    if (box || !document.body) return;
    box = el("div", "vy-consent");
    box.setAttribute("role", "dialog");
    box.setAttribute("aria-live", "polite");
    box.setAttribute("aria-label", "Cookies e armazenamento");
    var t = el("div", "vy-consent-txt");
    t.appendChild(el("b", "", "Cookies e armazenamento"));
    t.appendChild(el("p", "", "Usamos o essencial para você entrar e usar o VYRON. Com o seu aceite, também lembramos suas preferências neste aparelho e guardamos arquivos em cache para abrir mais rápido. Não usamos anúncios nem análise de terceiros."));
    var a = el("a", "", "Saiba mais"); a.href = "/cookies/"; t.appendChild(a);
    var b = el("div", "vy-consent-btns");
    var no = el("button", "vy-consent-no", "Só o essencial"); no.type = "button";
    var ok = el("button", "vy-consent-ok", "Aceitar tudo"); ok.type = "button";
    no.addEventListener("click", function () { api.set("essential"); });
    ok.addEventListener("click", function () { api.set("all"); });
    b.appendChild(no); b.appendChild(ok);
    box.appendChild(t); box.appendChild(b);
    document.body.appendChild(box);
  }

  function init() {
    if (choice === null) show();
    // qualquer link/botão com data-consent-open reabre o aviso
    document.addEventListener("click", function (e) {
      var n = e.target && e.target.closest ? e.target.closest("[data-consent-open]") : null;
      if (n) { e.preventDefault(); show(); }
    });
    if (choice !== null) tellSw();
  }
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", init); else init();
})();
