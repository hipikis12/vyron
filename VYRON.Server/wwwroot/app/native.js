// VYRON v6.81 — ponte com o app Android (Capacitor, pasta VYRON.Mobile). No navegador comum não faz nada.
//  • VyNative.isApp — true só dentro do app Android
//  • VyNative.saveBlob(blob, nome) — salva em Downloads/VYRON (o WebView não baixa blob: sozinho). Os bytes vão em
//    pedaços para o app; a sessão (cookie HttpOnly) nunca sai do WebView e o anexo é baixado do servidor uma vez só.
//  • botão Voltar do Android: fecha a janela aberta, sai da tela cheia, mostra a lista de canais e, por último,
//    minimiza o app (em vez de fechar no meio de uma sala de voz).
//  • v6.82: avisos com o app fechado (Firebase Cloud Messaging) — pushRegister/pushUnregister, tocar no aviso abre a
//    conversa/canal/sala (onPushAction) e o aviso some quando você abre a conversa (clearNotifications).
//  • v6.83: sala de voz/chamada viva com a tela desligada (session → aviso fixo com "Sair") e chamada recebida pelo
//    Android (onCallAction: ring/answer/decline/ended; callDismiss para o toque; lockScreen por cima da tela bloqueada).
// Nenhuma chave nem segredo passa por aqui: o identificador do aparelho não é secreto; quem manda avisos é o servidor.
"use strict";
(function () {
  const cap = window.Capacitor;
  let isApp = false;
  try { isApp = !!(cap && cap.isNativePlatform && cap.isNativePlatform() && cap.getPlatform() === "android"); } catch (e) { isApp = false; }

  function plugin(name) {
    if (!isApp) return null;
    try { return cap.registerPlugin ? cap.registerPlugin(name) : (cap.Plugins && cap.Plugins[name]) || null; } catch (e) { return (cap.Plugins && cap.Plugins[name]) || null; }
  }
  const Native = plugin("VyronNative"), App = plugin("App"), Push = plugin("PushNotifications");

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

  // ── v6.82: avisos (FCM) ──
  let pushAvail = null;
  async function pushAvailable() {
    if (!Native || !Push) return false;
    if (pushAvail === null) { try { pushAvail = !!(await Native.pushAvailable()).available; } catch (e) { pushAvail = false; } }
    return pushAvail;
  }
  /** Pede a permissão do Android (13+) e devolve o identificador deste aparelho para o servidor. */
  async function pushRegister(ask) {
    if (!await pushAvailable()) throw new Error("Esta versão do app foi gerada sem o Firebase: os avisos não estão disponíveis.");
    let p = await Push.checkPermissions();
    if (p.receive !== "granted" && ask !== false && p.receive !== "denied") p = await Push.requestPermissions();
    if (p.receive !== "granted") throw new Error("Os avisos do VYRON estão bloqueados. Libere em Configurações do Android › Apps › VYRON › Notificações.");
    return await new Promise((resolve, reject) => {
      let done = false; const handles = [];
      const finish = (fn, v) => { if (done) return; done = true; for (const h of handles) Promise.resolve(h).then(x => x && x.remove && x.remove()).catch(() => {}); fn(v); };
      handles.push(Push.addListener("registration", t => finish(resolve, t && t.value)));
      handles.push(Push.addListener("registrationError", e => finish(reject, new Error("O Android não liberou os avisos agora (" + (e && e.error || "erro") + "). Tente de novo."))));
      setTimeout(() => finish(reject, new Error("O Android demorou para responder. Confira a internet e tente de novo.")), 20000);
      Push.register().catch(e => finish(reject, e));
    });
  }
  async function pushUnregister() { if (Push) { try { await Push.unregister(); } catch (e) {} } }

  // tocou no aviso: guarda até o app terminar de abrir (o aviso pode ter aberto o app do zero)
  let actionCb = null; const pendingActions = [];
  if (Push && Push.addListener) {
    try {
      Push.addListener("pushNotificationActionPerformed", a => {
        const d = (a && a.notification && a.notification.data) || {};
        if (actionCb) actionCb(d); else pendingActions.push(d);
      });
    } catch (e) {}
  }
  function onPushAction(cb) { actionCb = cb; for (const d of pendingActions.splice(0)) cb(d); }

  /** Tira da barra de avisos os desta conversa/canal (ex.: "dm-12", "ch-5"). */
  async function clearNotifications(tag) {
    if (!Push || !Push.getDeliveredNotifications) return;
    try {
      const r = await Push.getDeliveredNotifications();
      const list = ((r && r.notifications) || []).filter(n => n.tag === tag);
      if (list.length) await Push.removeDeliveredNotifications({ notifications: list });
    } catch (e) {}
  }

  // ── v6.83: sala/chamada em segundo plano ──
  const sessions = new Map();   // "voice" | "call" → texto do aviso fixo
  let sessionOn = false, sessionHandlers = {};
  function session(who, on, label) {
    if (!Native) return;
    if (on) sessions.set(who, label || (who === "call" ? "Em chamada" : "Na sala de voz")); else sessions.delete(who);
    if (sessions.size) {
      const title = sessions.get("call") || sessions.get("voice");
      Native.sessionStart({ title, text: "O som continua com a tela desligada. Toque para voltar." }).then(() => { sessionOn = true; })
        .catch(e => { if (sessionHandlers.error) sessionHandlers.error(e); });
    } else if (sessionOn) { sessionOn = false; Native.sessionStop().catch(() => {}); }
  }
  /** h = { leave(), error(e) } — "Sair" no aviso fixo / o Android não deixou */
  function onSession(h) { sessionHandlers = h || {}; }

  // chamada recebida pelo aviso do Android (guarda até a página estar pronta)
  let callCb = null; const pendingCalls = [];
  if (Native && Native.addListener) {
    try {
      Native.addListener("callAction", d => { if (callCb) callCb(d || {}); else pendingCalls.push(d || {}); });
      Native.addListener("sessionAction", d => { if (d && d.action === "leave" && sessionHandlers.leave) sessionHandlers.leave(); });
      Native.addListener("sessionError", d => { if (sessionHandlers.error) sessionHandlers.error(new Error((d && d.error) || "")); });
    } catch (e) {}
  }
  function onCallAction(cb) { callCb = cb; for (const d of pendingCalls.splice(0)) cb(d); }
  function callDismiss(conversationId) { if (Native) Native.callDismiss({ conversationId: +conversationId || 0 }).catch(() => {}); }
  function lockScreen(on) { if (Native) Native.showOnLockScreen({ on: !!on }).catch(() => {}); }

  window.VyNative = Object.freeze({ isApp, platform: isApp ? "android" : "web", canSave: !!Native, saveBlob,
    pushAvailable, pushRegister, pushUnregister, onPushAction, clearNotifications,
    session, onSession, onCallAction, callDismiss, lockScreen });
  if (isApp) document.documentElement.classList.add("vy-android");
})();
