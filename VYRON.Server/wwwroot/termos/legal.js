// VYRON — v6.2: preenche nos Termos quem é o controlador dos dados e o contato do encarregado (vem da configuração do servidor).
"use strict";
(function () {
  fetch("/api/legal", { headers: { "X-Vyron-Version": "6.8.0-web" } }).then(r => r.ok ? r.json() : null).then(j => {
    if (!j) return;
    document.querySelectorAll("[data-legal]").forEach(el => {
      const v = j[el.getAttribute("data-legal")];
      if (v === undefined || v === null || v === "") return;
      if (el.getAttribute("data-legal") === "contactEmail" && /^[^\s@<>"]+@[^\s@<>"]+$/.test(v)) {
        const a = document.createElement("a"); a.href = "mailto:" + v; a.textContent = v; el.replaceChildren(a);
      } else el.textContent = String(v);
    });
  }).catch(() => {});
})();
