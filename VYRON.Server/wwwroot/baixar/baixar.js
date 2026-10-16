// VYRON — v6.4: página de download (versão, tamanho, data e SHA-256 do instalador oficial).
"use strict";
(function () {
  const $ = id => document.getElementById(id);
  const mb = n => (n / 1048576).toLocaleString("pt-BR", { maximumFractionDigits: 1 }) + " MB";
  fetch("/api/download/info", { headers: { "X-Vyron-Version": "6.8.0-web" }, cache: "no-store" })
    .then(r => r.ok ? r.json() : null)
    .then(d => {
      if (!d || !d.available) {
        $("dlMeta").textContent = "O instalador ainda não foi publicado. Enquanto isso, use a versão web.";
        $("dlBtn").classList.add("off"); $("dlBtn").removeAttribute("href");
        return;
      }
      $("dlMeta").textContent = (d.version ? "Versão " + d.version + " • " : "") + mb(d.size) + " • publicado em " + new Date(d.date).toLocaleDateString("pt-BR");
      $("sha").textContent = String(d.sha256 || "").toLowerCase();
      if (d.signed) $("signLine").textContent = "✔ Instalador com assinatura digital" + (d.publisher ? " de " + d.publisher : "") + " (clique com o botão direito › Propriedades › Assinaturas Digitais).";
    })
    .catch(() => { $("dlMeta").textContent = "Não foi possível carregar as informações agora — o download continua funcionando."; });
  // v6.7: destaca o aparelho de quem está vendo (no celular, ele vai para o topo)
  const ua = navigator.userAgent;
  const os = /Android/i.test(ua) ? "android" : /iPhone|iPad|iPod/.test(ua) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1) ? "ios"
    : /Mac OS X/.test(ua) ? "mac" : /Linux/.test(ua) ? "linux" : "windows";
  const card = document.querySelector('.plat[data-os="' + os + '"]');
  if (card) {
    card.classList.add("me");
    if (os === "android" || os === "ios") {   // no celular: o passo a passo dele vem primeiro
      const hero = document.querySelector(".hero"), plats = $("plats");
      plats.querySelector("h2").textContent = "Instalar neste " + (os === "ios" ? "iPhone/iPad" : "celular");
      plats.querySelector(".grid4").insertBefore(card, plats.querySelector(".grid4").firstChild);
      hero.parentNode.insertBefore(plats, hero);
    }
  }
  $("copySha").onclick = async () => {
    try { await navigator.clipboard.writeText($("sha").textContent); $("copySha").textContent = "Copiado!"; setTimeout(() => $("copySha").textContent = "Copiar", 1500); } catch (e) {}
  };
})();
