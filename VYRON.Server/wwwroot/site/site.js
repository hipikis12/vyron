// VYRON — página inicial (v7.11): desenha os mascotes do Arsenal (mesmo items.js do app) e, se você já entrou nesta
// máquina, troca "Entrar" por "Abrir o VYRON". Nada daqui é necessário para ler a página (buscadores e IAs leem o HTML).
"use strict";
(function () {
  function pets() {
    if (!window.VyItems) return;
    document.querySelectorAll("[data-pet]").forEach(el => { el.innerHTML = VyItems.petSvg(el.getAttribute("data-pet"), 120); });
  }
  function session() {
    let on = false;
    try { on = !!(localStorage.getItem("vyron.session") || sessionStorage.getItem("vyron.session")); } catch (e) {}
    if (!on) return;
    const t = document.querySelector(".top .btn-cta"); if (t) t.textContent = "Abrir o VYRON";
  }
  const y = document.getElementById("yr"); if (y) y.textContent = String(new Date().getFullYear());
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", () => { pets(); session(); }); else { pets(); session(); }
})();
