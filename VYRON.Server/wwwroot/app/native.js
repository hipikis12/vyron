// VYRON v6.81 — ponte com o app Android (Capacitor, pasta VYRON.Mobile). No navegador comum não faz nada.
//  • VyNative.isApp — true só dentro do app Android
//  • VyNative.saveBlob(blob, nome) — salva em Downloads/VYRON (o WebView não baixa blob: sozinho). Os bytes vão em
//    pedaços para o app; a sessão (cookie HttpOnly) nunca sai do WebView e o anexo é baixado do servidor uma vez só.
//  • botão Voltar do Android: fecha a janela aberta, sai da tela cheia, mostra a lista de canais e, por último,
//    minimiza o app (em vez de fechar no meio de uma sala de voz).
// Nenhuma chave nem segredo passa por aqui.
"use strict";
(function () {
  const cap = window.Capacitor;
  let isApp = false;
  try { isApp = !!(cap && cap.isNativePlatform && cap.isNativePlatform() && cap.getPlatform() === "android"); } catch (e) { isApp = false; }

  function plugin(name) {
    if (!isApp) return null;
    try { return cap.registerPlugin ? cap.registerPlugin(name) : (cap.Plugins && cap.Plugins[name]) || null; } catch (e) { return (cap.Plugins && cap.Plugins[name]) || null; }
  }
  const Native = plugin("VyronNative"), App = plugin("App");

  const CHUNK = 768 * 1024;   // múltiplo de 3: cada pedaço vira base64 sem "=" no meio
  function b64(buf) {
    const bytes = new Uint8Array(buf); let s = "";
    for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
    return btoa(s);
  }

  /** Salva o blob em Downloads/VYRON. Devolve { name, folder }. onProgress(0–100) opcional. */
  async function saveBlob(blob, name, onProgress) {
    if (!Native) throw new Error("Salvar no aparelho só funciona no app do VYRON.");
    const st = await Native.saveStart({ name: String(name || "arquivo"), mime: blob.type || "application/octet-stream", size: blob.size });
    try {
      for (let off = 0; off < blob.size; off += CHUNK) {
        const part = await blob.slice(off, Math.min(blob.size, off + CHUNK)).arrayBuffer();
        await Native.saveChunk({ id: st.id, data: b64(part) });
        if (onProgress) onProgress(Math.round(Math.min(blob.size, off + CHUNK) * 100 / blob.size));
      }
      return await Native.saveFinish({ id: st.id });
    } catch (e) {
      try { await Native.saveAbort({ id: st.id }); } catch (x) {}
      throw e;
    }
  }

  // ── botão Voltar ──
  function back() {
    const modals = document.querySelectorAll(".modal-back");
    if (modals.length) {   // a janela de cima fecha pelo próprio ✕ (mesma coisa que tocar nele)
      const x = modals[modals.length - 1].querySelector("[data-x]");
      if (x) x.click(); else modals[modals.length - 1].remove();
      return;
    }
    if (document.fullscreenElement && document.exitFullscreen) { document.exitFullscreen().catch(() => {}); return; }
    // menu do botão direito e seletor de emoji: o app já fecha os dois com Esc
    if (document.querySelector(".ctx, .picker")) { document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true })); return; }
    // tópico (thread) e painel lateral (busca, fixadas...): o próprio ✕ deles
    for (const b of document.querySelectorAll('[data-act="closeThread"], [data-act="closeSidePanel"]')) {
      if (b.offsetParent !== null) { b.click(); return; }
    }
    // celular: da conversa volta para a lista de canais (a gaveta da esquerda)
    const app = document.getElementById("app");
    if (app && !app.classList.contains("show-side") && window.matchMedia("(max-width:640px)").matches) { app.classList.add("show-side"); return; }
    if (App && App.minimizeApp) App.minimizeApp().catch(() => {});
  }
  if (App && App.addListener) { try { App.addListener("backButton", back); } catch (e) {} }

  window.VyNative = Object.freeze({ isApp, platform: isApp ? "android" : "web", canSave: !!Native, saveBlob });
  if (isApp) document.documentElement.classList.add("vy-android");
})();
