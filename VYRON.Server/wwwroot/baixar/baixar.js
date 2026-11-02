// VYRON — v6.4: página de download (versão, tamanho, data e SHA-256 do instalador oficial).
"use strict";
(function () {
  const $ = id => document.getElementById(id);
  const mb = n => (n / 1048576).toLocaleString("pt-BR", { maximumFractionDigits: 1 }) + " MB";
  fetch("/api/download/info", { headers: { "X-Vyron-Version": "6.8.0-web" }, cache: "no-store" })
    .then(r => r.ok ? r.json() : null)
    .then(d => {
      if (d && d.desktop) desktop(d.desktop);   // v7.09: Linux e macOS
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
  // ── v7.09: app próprio para Linux e macOS ──
  function desktop(info) {
    const label = { appimage: "AppImage", deb: ".deb", dmg: "Baixar para Mac" };
    let any = false;
    for (const box of document.querySelectorAll("[data-native]")) {
      const files = (info.files || []).filter(f => f.os === box.dataset.native);
      if (!files.length) continue;
      any = true;
      box.hidden = false; box.nextElementSibling.hidden = false;
      for (const f of files) {
        const a = document.createElement("a");
        a.className = "btn primary sm"; a.href = f.url; a.rel = "nofollow";
        a.textContent = "⬇ " + (f.os === "linux" ? "Baixar " + label[f.kind] : label[f.kind]);
        const meta = document.createElement("div"); meta.className = "small muted";
        meta.textContent = mb(f.size) + (info.version ? " • versão " + info.version : "") + " • " + f.requirements;
        const sha = document.createElement("code"); sha.className = "sha-line"; sha.textContent = "SHA-256: " + String(f.sha256 || "").toLowerCase();
        const row = document.createElement("div"); row.className = "native-row"; row.append(a, meta, sha);
        box.append(row);
      }
    }
    if (any) { $("nativeNote").hidden = false; $("nativeSteps").hidden = false; }
  }
  $("copySha").onclick = async () => {
    try { await navigator.clipboard.writeText($("sha").textContent); $("copySha").textContent = "Copiado!"; setTimeout(() => $("copySha").textContent = "Copiar", 1500); } catch (e) {}
  };
})();
