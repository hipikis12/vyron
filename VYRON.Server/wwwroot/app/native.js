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
//  • v6.84: transmitir a tela do celular — o WebView não tem getDisplayMedia; aqui ele ganha um: o Android captura a tela
//    (pergunta toda vez), manda quadros JPEG pelo objeto "VyronScreen" (só nas páginas do VYRON) e a página desenha num
//    canvas → canvas.captureStream(). A sala (LiveKit ou Tencent) recebe uma faixa de vídeo como a do PC.
//  • v6.94: tela nativa (liveScreen: o Android entra na sala como "….tela" com um passe só de tela e codifica no chip;
//    as salas do Tencent continuam pelo caminho da v6.84) e saída do som (audio.routes/route: alto-falante, fone, Bluetooth).
//  • v7.24: janelinha (pip.want/enter; html.vy-pip enquanto o vídeo está na janelinha).
//  • v7.42: chamadas com o app fechado/tela bloqueada — calls.setup() diz o que falta (avisos, tela cheia no Android 14+,
//    economia de bateria), calls.open("fullscreen"|"battery"|"autostart"|"channel"|"notifications") abre o ajuste certo e
//    calls.state(conversa, "active"|"rejected"|"ended") mantém o sistema de chamadas do Android em dia (Bluetooth, espera).
//  • v6.96: voz nativa (nativeVoice, teste): o app entra na sala com o seu nome (microfone, som, câmera) e a página
//    assiste escondida ("….app"); liga em Configurações › Notificações e som.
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
  /**
   * v6.91: a web publicada no servidor é sempre mais nova que o APK de alguém. Comando nativo que o APK instalado não
   * tem (ex.: vibração da v6.88 num APK da v6.84) não pode quebrar a página: vira uma promessa recusada ("atualize o
   * app") e o recurso some da tela (VyNative.has). Antes: "Native.haptic is not a function".
   */
  function safe(raw, name) {
    if (!raw) return null;
    return new Proxy({}, {
      get(_, m) {
        if (m === "has") return k => typeof raw[k] === "function";
        if (m === "then") return undefined;   // não é uma promessa
        const f = raw[m];
        if (typeof f === "function") return (...a) => {
          try { const r = f.apply(raw, a); return r && typeof r.then === "function" ? r : Promise.resolve(r); }
          catch (e) { return Promise.reject(e); }
        };
        return () => { const e = new Error("Atualize o app do VYRON para usar isto."); e.code = "OLD_APP"; e.missing = name + "." + String(m); return Promise.reject(e); };
      }
    });
  }
  const Native = safe(plugin("VyronNative"), "VyronNative"), App = safe(plugin("App"), "App"), Push = safe(plugin("PushNotifications"), "PushNotifications");
  /** o APK instalado tem este comando? (ex.: has("haptic")) */
  const has = name => !!(Native && Native.has(name));
  const appVersion = (navigator.userAgent.match(/VYRON-Android\/([\d.]+)/) || [])[1] || "";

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

  /** v7.58.2: salva uma resposta de rede em Downloads aos poucos (sem juntar o arquivo inteiro na memória do WebView) */
  async function saveStream(resp, name, onProgress) {
    if (!Native) throw new Error("Salvar no aparelho só funciona no app do VYRON.");
    const total = +resp.headers.get("content-length") || 0;
    const st = await Native.saveStart({ name: String(name || "arquivo"), mime: (resp.headers.get("content-type") || "").split(";")[0] || "application/octet-stream", size: total });
    try {
      const rd = resp.body.getReader();
      let buf = new Uint8Array(0), got = 0;
      const push = async bytes => { await Native.saveChunk({ id: st.id, data: b64(bytes) }); got += bytes.length; if (onProgress && total) onProgress(Math.min(100, Math.round(got * 100 / total))); };
      for (;;) {
        const { done, value } = await rd.read();
        if (value && value.length) { const m = new Uint8Array(buf.length + value.length); m.set(buf); m.set(value, buf.length); buf = m; }
        while (buf.length >= CHUNK) { await push(buf.subarray(0, CHUNK)); buf = buf.slice(CHUNK); }
        if (done) break;
      }
      if (buf.length) await push(buf);
      return await Native.saveFinish({ id: st.id });
    } catch (e) {
      try { await Native.saveAbort({ id: st.id }); } catch (x) {}
      throw e;
    }
  }

  // ── botão Voltar ──
  function back() {
    // v6.86: dentro de uma página das Configurações, Voltar volta para a lista (não fecha tudo)
    const sp = document.querySelector(".settings.m-page .set-back");
    if (sp && sp.offsetParent !== null) { sp.click(); return; }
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
    // v7.59: com as telas nativas ligadas, Voltar da página volta para elas (a página fica viva por baixo)
    if (nuOn && Native.has("openNative")) { Native.openNative({}).catch(() => { if (App && App.minimizeApp) App.minimizeApp().catch(() => {}); }); return; }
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

  // ── v6.86: avisos do próprio app (sala de voz, DM, menção) com o VYRON aberto em segundo plano ──
  // O WebView não fica "escondido" para a página quando o app vai para trás (o Capacitor não pausa), então quem diz se
  // o VYRON está na tela é o Android (appState).
  let foreground = true;
  const fgCbs = [];   // v7.63: quem quer saber quando a página voltou para a frente
  if (Native && Native.addListener) {
    try {
      Native.addListener("appState", d => { foreground = !!(d && d.foreground); if (foreground) for (const f of fgCbs) { try { f(); } catch (e) {} } });   // v7.63: avisa quem espera a página aparecer
      Native.addListener("notifAction", d => { const x = d || {}; if (actionCb) actionCb(x); else pendingActions.push(x); });   // tocar abre igual ao aviso do Firebase
      if (has("isForeground")) Native.isForeground().then(r => { foreground = !!(r && r.foreground); }).catch(() => {});
    } catch (e) {}
  }
  /** Aviso do Android (canal "mensagens" ou "salas"); data = o que abrir ao tocar ({ kind, serverId, channelId, conversationId, messageId }). */
  function alert(channel, tag, title, body, data) {
    if (!Native) return Promise.resolve(false);
    return Native.showAlert({ channel, tag, title: String(title || "VYRON"), body: String(body || ""), data: data || {} }).then(r => !!(r && r.shown)).catch(() => false);
  }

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
    if (!has("sessionStart")) return;   // v6.91: APK antes da v6.83
    if (on) sessions.set(who, label || (who === "call" ? "Em chamada" : "Na sala de voz")); else sessions.delete(who);
    if (sessions.size) {
      const title = sessions.get("call") || sessions.get("voice");
      Native.sessionStart({ title, text: "O som continua com a tela desligada. Toque para voltar." }).then(() => { sessionOn = true; })
        .catch(e => { if (sessionHandlers.error) sessionHandlers.error(e); });
    } else if (sessionOn) { sessionOn = false; Native.sessionStop().catch(() => {}); }
    // v6.94: na sala/chamada os botões de volume mexem no volume da conversa (não no da campainha)
    if (has("voiceVolumeKeys")) Native.voiceVolumeKeys({ on: sessions.size > 0 }).catch(() => {});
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
  // v7.42: chamadas com o app fechado (app antigo sem estes métodos: setup() devolve null e o resto não faz nada)
  const calls = Object.freeze({
    can: isApp && has("callSetup"),
    async setup() { if (!isApp || !has("callSetup")) return null; try { return await Native.callSetup(); } catch (e) { return null; } },
    async open(what) { if (!isApp || !has("openCallSettings")) return false; try { return !!(await Native.openCallSettings({ what })).opened; } catch (e) { return false; } },
    state(conversationId, state) { if (isApp && has("callState")) Native.callState({ conversationId: +conversationId || 0, state }).catch(() => {}); }
  });

  // ── v6.84: tela do celular ──
  const Screen = isApp && Native && typeof window.VyronScreen === "object" ? window.VyronScreen : null;
  const canShareScreen = !!Screen && has("screenStart") && !!(navigator.mediaDevices) && typeof HTMLCanvasElement !== "undefined" && !!HTMLCanvasElement.prototype.captureStream;
  let screenLive = null;
  const pick = (v, d) => { if (typeof v === "number") return v; if (v && typeof v === "object") return v.max || v.ideal || v.exact || d; return d; };
  function screenError(msg, name) { let e; try { e = new DOMException(msg, name); } catch (x) { e = new Error(msg); e.name = name; } return e; }

  /**
   * getDisplayMedia do app: devolve um MediaStream com a tela do celular (sem som — o Android não junta o som aqui).
   * v6.85: os quadros entram por um MediaStreamTrackGenerator (WebView 94+). O canvas.captureStream() da v6.84 só solta
   * quadro quando a página é PINTADA — com o VYRON em segundo plano (mostrando outro app) nada era pintado e a
   * transmissão congelava. O canvas fica só de reserva para WebView muito antigo.
   */
  async function nativeDisplayMedia(constraints) {
    if (!canShareScreen) throw screenError("Este celular não transmite a tela.", "NotSupportedError");
    try { if (!(await Native.screenAvailable()).available) throw 0; } catch (e) { throw screenError("Transmitir a tela precisa do Android 10 ou mais novo.", "NotSupportedError"); }
    if (screenLive) throw screenError("A tela já está sendo transmitida.", "InvalidStateError");
    const v = (constraints && constraints.video) || {};
    // v7.66: celular simples (até 4 núcleos ou até 3 GB) vai a 960 px e 10 quadros; os outros até 1280 px e 15 quadros.
    // Cada quadro é foto (JPEG) no Android + decodificar + codificar de novo aqui: acima disso o celular inteiro travava.
    const weak = (navigator.hardwareConcurrency || 4) <= 4 || (navigator.deviceMemory || 4) <= 3;
    const fps = Math.max(1, Math.min(weak ? 10 : 15, Math.round(pick(v.frameRate, 12))));
    const cap = weak ? 960 : 1280;
    let maxW = Math.round(pick(v.width, 1280)), maxH = Math.round(pick(v.height, 720));
    if (Math.max(maxW, maxH) > cap) { const k = cap / Math.max(maxW, maxH); maxW = Math.round(maxW * k); maxH = Math.round(maxH * k); }
    const Gen = typeof window.MediaStreamTrackGenerator === "function" && typeof window.VideoFrame === "function" ? window.MediaStreamTrackGenerator : null;
    let gen = null, writer = null, canvas = null, ctx = null;
    if (Gen) { try { gen = new Gen({ kind: "video" }); writer = gen.writable.getWriter(); } catch (e) { gen = null; writer = null; } }
    if (!gen) { canvas = document.createElement("canvas"); canvas.width = 2; canvas.height = 2; ctx = canvas.getContext("2d", { alpha: false }); }
    const live = screenLive = { done: false, track: null, mode: gen ? "generator" : "canvas", frames: 0, w: 0, h: 0 };
    let gotFirst; const firstFrame = new Promise(r => { gotFirst = r; });
    let drawing = false, origStop = null;
    const end = fromNative => {
      if (live.done) return; live.done = true;
      if (screenLive === live) screenLive = null;
      Screen.onmessage = null;
      if (!fromNative) Native.screenStop().catch(() => {});
      if (writer) { try { writer.close().catch(() => {}); } catch (e) {} }
      const t = live.track;
      if (t) { try { origStop(); } catch (e) {} if (fromNative) { try { t.dispatchEvent(new Event("ended")); } catch (e) {} try { if (typeof t.onended === "function") t.onended(new Event("ended")); } catch (e) {} } }
      gotFirst(false);
    };
    Screen.onmessage = async ev => {
      const d = ev.data;
      if (typeof d === "string" && d.startsWith("c:")) {
        if (d === "c:ended" || d.startsWith("c:error")) end(true);
        return;
      }
      if (drawing || live.done) { try { Screen.postMessage("ack"); } catch (e) {} return; }
      drawing = true;
      try {
        let blob;
        if (typeof d === "string" && d.startsWith("f:")) { const bin = atob(d.slice(2)), a = new Uint8Array(bin.length); for (let i = 0; i < bin.length; i++) a[i] = bin.charCodeAt(i); blob = new Blob([a], { type: "image/jpeg" }); }
        else blob = new Blob([d], { type: "image/jpeg" });
        const bmp = await createImageBitmap(blob);
        live.w = bmp.width; live.h = bmp.height; live.frames++;
        if (writer) {
          // sem esperar: o quadro passa a ser do gerador; se ele estiver cheio (codificador atrasado), este quadro cai
          // em vez de criar fila (atraso) — o próximo chega em seguida
          if (writer.desiredSize === null || writer.desiredSize > 0) {
            const vf = new VideoFrame(bmp, { timestamp: Math.round(performance.now() * 1000) });
            writer.write(vf).catch(() => { try { vf.close(); } catch (e) {} });
          }
        } else {
          if (canvas.width !== bmp.width || canvas.height !== bmp.height) { canvas.width = bmp.width; canvas.height = bmp.height; }
          ctx.drawImage(bmp, 0, 0);
        }
        if (bmp.close) bmp.close();
        gotFirst(true);
      } catch (e) {}
      drawing = false;
      try { Screen.postMessage("ack"); } catch (e) {}
    };
    try { Screen.postMessage("hello"); } catch (e) {}
    try { await Native.screenStart({ maxWidth: Math.max(maxW, maxH), maxHeight: Math.min(maxW, maxH), fps, quality: weak ? 55 : 65 }); }
    catch (e) { end(true); throw screenError((e && e.message) || "Você não liberou a transmissão.", "NotAllowedError"); }
    const ok = await Promise.race([firstFrame, new Promise(r => setTimeout(() => r(false), 8000))]);
    if (!ok) { end(false); throw screenError("A tela do celular não chegou. Tente de novo.", "AbortError"); }
    const track = live.track = gen ? gen : canvas.captureStream(fps).getVideoTracks()[0];
    origStop = track.stop.bind(track);
    track.stop = () => { if (!live.done) end(false); else try { origStop(); } catch (e) {} };
    // a escada de qualidade da sala chama applyConstraints: a captura do Android acompanha (menos trabalho no celular)
    track.applyConstraints = async c => {
      c = c || {};
      const w = Math.min(cap, Math.round(pick(c.width, maxW))), h = Math.min(cap, Math.round(pick(c.height, maxH))), f = Math.max(1, Math.min(fps, Math.round(pick(c.frameRate, fps))));   // v7.66: nunca acima do teto
      try { await Native.screenConfig({ maxWidth: Math.max(w, h), maxHeight: Math.min(w, h), fps: f }); } catch (e) {}
    };
    return new MediaStream([track]);
  }
  /** v6.85: para o diagnóstico (VyNative.screenStats()) */
  function screenStats() { const l = screenLive; return l ? { mode: l.mode, frames: l.frames, width: l.w, height: l.h } : null; }
  if (canShareScreen && !navigator.mediaDevices.getDisplayMedia) {
    try { navigator.mediaDevices.getDisplayMedia = nativeDisplayMedia; } catch (e) {}
  }

  // ── v6.88: vibração leve ao tocar (a do próprio Android; desliga em Configurações › Notificações do app) ──
  const HKEY = "vyron.haptics";
  let lastHaptic = 0;
  function hapticsOn() { try { return localStorage.getItem(HKEY) !== "0"; } catch (e) { return true; } }
  function setHaptics(on) { try { localStorage.setItem(HKEY, on ? "1" : "0"); } catch (e) {} }
  /** kind: "tap" (botão), "confirm" (entrou/atendeu), "reject" (desligou), "long" (menu de toque longo) */
  function haptic(kind) {
    if (!has("haptic") || !hapticsOn()) return;   // v6.91: APK sem vibração (antes da v6.88): nada
    const now = Date.now(); if (now - lastHaptic < 60) return; lastHaptic = now;   // dois toques juntos = uma vibração só
    Native.haptic({ kind: kind || "tap" }).catch(() => {});
  }

  // ── v6.90: bloqueio do app e telas sensíveis ──
  const secureReasons = new Set();
  /** tela sensível ligada/desligada (login, senha, pagamento): sem prints nem miniatura nos recentes enquanto houver alguma */
  function secure(on, reason) {
    if (!has("setSecure")) return;   // v6.91: APK antes da v6.90
    const before = secureReasons.size > 0;
    if (on) secureReasons.add(reason || "x"); else secureReasons.delete(reason || "x");
    const now = secureReasons.size > 0;
    if (before !== now) Native.setSecure({ on: now }).catch(() => {});
  }
  const lockStatus = () => Native ? Native.lockStatus() : Promise.resolve({ available: false });
  const lockSet = o => Native ? Native.lockSet(o) : Promise.reject(new Error("Só no app."));

  // ── v6.94: tela nativa (o Android manda a tela direto para a sala, H.264 do chip) ──
  // A página pega no servidor só o endereço da sala e um passe de tela (1 h) e entrega ao app; nada de segredo aqui.
  const canLiveScreen = isApp && has("liveScreenStart");
  let liveCb = null;
  if (canLiveScreen && Native.addListener) { try { Native.addListener("liveScreen", d => { if (liveCb) liveCb(d || {}); }); } catch (e) {} }
  const liveScreen = Object.freeze({
    start: o => Native.liveScreenStart(o),   // { url, token, maxLong, fps, kbps } → { codec }
    stop: () => Native.liveScreenStop().catch(() => {}),
    info: () => has("liveScreenAvailable") ? Native.liveScreenAvailable() : Promise.resolve({ available: false }),
    on: cb => { liveCb = cb; }   // { state: "live" | "reconnecting" | "stopped", reason }
  });

  // ── v6.94: saída do som (alto-falante, fone, Bluetooth) ──
  const canAudioRoute = isApp && has("audioRoutes");
  let routesCb = null;
  if (canAudioRoute && Native.addListener) { try { Native.addListener("audioRoutes", d => { if (routesCb) routesCb(d || {}); }); } catch (e) {} }
  const audio = Object.freeze({
    routes: () => Native.audioRoutes(),   // → { routes: [{ id, kind, name, active }], active, chosen }
    route: id => Native.audioRoute({ id: String(id || "auto") }),
    on: cb => { routesCb = cb; }
  });

  // ── v6.96: voz nativa (teste) — o app entra na sala com o seu nome; a página assiste escondida ──
  const canNativeVoice = isApp && has("nativeVoiceStart");
  const NV_KEY = "vyron.nativeVoice";
  const nvCbs = [];   // v7.44: a sala e a chamada escutam (antes só um)
  if (canNativeVoice && Native.addListener) { try { Native.addListener("nativeVoice", d => { for (const f of nvCbs) { try { f(d || {}); } catch (e) {} } }); } catch (e) {} }
  // a página recarregou com a voz nativa ligada (sobrou do carregamento anterior): solta — a sala oferece voltar
  if (canNativeVoice) { Native.nativeVoiceStop().catch(() => {}); }
  if (isApp && has("liveScreenStop")) Native.liveScreenStop().catch(() => {});
  // v7.52: a voz nativa só liga com ela ligada no painel do VYRON (servidor) e neste celular (padrão: ligada; dá para
  // desligar em Configurações). Proteção: se o app FECHAR enquanto ela liga (marca "tentando" sobrou da última vez),
  // este celular desliga a voz nativa sozinho e volta para o navegador interno — um erro dela não deixa as chamadas inúteis.
  const NV_TRY = "vyron.nativeVoice.trying", NV_CRASH = "vyron.nativeVoice.crashed";
  let nvServer = false, nvCrashedNow = false;
  try {
    if (canNativeVoice && localStorage.getItem(NV_TRY)) { localStorage.removeItem(NV_TRY); localStorage.setItem(NV_KEY, "0"); localStorage.setItem(NV_CRASH, String(Date.now())); nvCrashedNow = true; }
  } catch (e) {}
  const nvTried = () => { try { localStorage.removeItem(NV_TRY); } catch (e) {} };
  nvCbs.push(d => { if (d && (d.state === "connected" || d.state === "disconnected")) nvTried(); });
  let prefsCb = null; const prefsWaiting = [];   // v7.67: pedidos das configurações nativas
  if (isApp && Native && Native.addListener) { try { Native.addListener("pageCmd", d => { if (prefsCb) prefsCb(d || {}); else prefsWaiting.push(d || {}); }); } catch (e) {} }
  const nativeVoice = Object.freeze({
    /** vale usar agora? (app com a voz nativa + ligada no painel + não desligada neste celular) */
    get enabled() { try { return canNativeVoice && nvServer && localStorage.getItem(NV_KEY) !== "0"; } catch (e) { return false; } },
    /** a escolha deste celular (a caixinha das configurações) */
    get chosen() { try { return localStorage.getItem(NV_KEY) !== "0"; } catch (e) { return false; } },
    get server() { return nvServer; },
    get crashedAt() { try { return +(localStorage.getItem(NV_CRASH) || 0); } catch (e) { return 0; } },
    get crashedNow() { return nvCrashedNow; },
    setServer: on => { nvServer = !!on; },
    setEnabled: on => { try { localStorage.setItem(NV_KEY, on ? "1" : "0"); if (on) localStorage.removeItem(NV_CRASH); } catch (e) {} },
    /** v7.68: só assistir — o app mostra câmeras e telas nas telas nativas com um passe que não publica (a voz fica com a página) */
    canWatch: has("nativeVoiceWatch"),
    watch: o => Native.nativeVoiceStart({ url: o.url, token: o.token, ice: o.ice || [], mic: false, watch: true }),
    start: async o => {   // { url, token, ice, mic }
      try { localStorage.setItem(NV_TRY, String(Date.now())); } catch (e) {}
      try { const r = await Native.nativeVoiceStart(o); setTimeout(nvTried, 8000); return r; } catch (e) { nvTried(); throw e; }   // 8 s depois de conectar: passou do ponto de risco
    },
    stop: () => { nvTried(); return Native.nativeVoiceStop().catch(() => {}); },
    mic: on => Native.nativeVoiceMic({ on: !!on }),
    deaf: on => Native.nativeVoiceDeaf({ on: !!on }).catch(() => {}),
    volume: (identity, volume) => Native.nativeVoiceVolume({ identity: String(identity), volume: Math.round(volume) }).catch(() => {}),
    camera: (on, facing) => Native.nativeVoiceCamera({ on: !!on, facing: facing || "user" }),
    switchCamera: facing => Native.nativeVoiceSwitchCamera({ facing: facing || "user" }).catch(() => {}),
    on: cb => { if (typeof cb === "function") nvCbs.push(cb); }   // { state: connected | reconnecting | disconnected, reason }
  });

  // ── v7.24: janelinha (picture-in-picture) — a sala e a chamada dizem quando há vídeo para assistir ──
  const canPip = isApp && has("pip");
  const pipWants = new Map();   // quem pediu ("voice", "call") → { w, h }
  let pipSent = "";
  function pipWant(who, on, w, h) {
    if (!canPip) return;
    if (on) pipWants.set(who, { w: w || 16, h: h || 9 }); else pipWants.delete(who);
    const cur = pipWants.get("call") || pipWants.get("voice");   // a chamada tem a vez
    const key = cur ? cur.w + "x" + cur.h : "";
    if (key === pipSent) return;
    pipSent = key;
    Native.pip({ on: !!cur, width: cur ? Math.round(cur.w) : 16, height: cur ? Math.round(cur.h) : 9 }).catch(() => {});
  }
  if (canPip && Native.addListener) {
    try {
      Native.addListener("pipMode", d => {
        const on = !!(d && d.on);
        document.documentElement.classList.toggle("vy-pip", on);   // app.css: só o vídeo aparece na janelinha
        window.dispatchEvent(new CustomEvent("vy-pip", { detail: { on } }));
      });
    } catch (e) {}
  }
  const pip = Object.freeze({ can: canPip, want: pipWant, enter: () => canPip ? Native.pipEnter().catch(() => {}) : Promise.resolve(),
    get active() { return document.documentElement.classList.contains("vy-pip"); } });

  // ── v7.54: envio pelo Android (continua em segundo plano, aviso com %, tenta de novo sozinho; foto vira JPEG ≤ 2560 px
  //    sem GPS — HEIC também). Os bytes passam em pedaços para o app, igual ao salvar; a sessão nunca sai do WebView. ──
  const canUpload = isApp && has("upStart");
  const upCbs = [];
  if (canUpload && Native.addListener) { try { Native.addListener("upload", d => { for (const f of upCbs) { try { f(d || {}); } catch (e) {} } }); } catch (e) {} }
  const UP_MAX = 90 * 1048576;   // maior que isso: a página manda em partes (o Android manda num pedido só)
  async function upStart(path, file, fields, prepare, onStage) {
    let mime = String(file.type || "").toLowerCase();
    if (!mime && /\.(heic|heif)$/i.test(file.name || "")) mime = "image/heic";
    const st = await Native.upStart({ path, name: String(file.name || "arquivo"), mime: mime || "application/octet-stream", size: file.size, fields: fields || {}, prepare: prepare !== false });
    try {
      for (let off = 0; off < file.size; off += CHUNK) {
        const part = await file.slice(off, Math.min(file.size, off + CHUNK)).arrayBuffer();
        await Native.upChunk({ id: st.id, data: b64(part) });
        if (onStage) onStage(Math.round(Math.min(file.size, off + CHUNK) * 100 / Math.max(1, file.size)));
      }
      await Native.upGo({ id: st.id });
      return st.id;
    } catch (e) { Native.upCancel({ id: st.id }).catch(() => {}); throw e; }
  }
  const uploads = Object.freeze({
    can: canUpload, max: UP_MAX,
    fits: file => canUpload && !!file && file.size <= UP_MAX,
    start: upStart,
    retry: id => Native.upRetry({ id }),
    cancel: id => Native.upCancel({ id }).catch(() => {}),
    list: () => canUpload ? Native.upList().then(r => (r && r.items) || [], () => []) : Promise.resolve([]),
    on: cb => { if (typeof cb === "function") upCbs.push(cb); }   // { id, state: queued|preparing|sending|waiting|failed|done, pct, error, name, path }
  });

  // ── v7.54: o VYRON no "Compartilhar" do Android (ShareActivity) e conversas recentes no Compartilhar (Direct Share) ──
  const canShareIn = isApp && has("shareTake");
  let shareCb = null, shareWaiting = false;
  if (canShareIn && Native.addListener) { try { Native.addListener("share", () => { if (shareCb) shareCb(); else shareWaiting = true; }); } catch (e) {} }
  const shareIn = Object.freeze({
    can: canShareIn,
    take: () => canShareIn ? Native.shareTake().then(r => r || {}, () => ({})) : Promise.resolve({}),
    send: (key, path, name, mime, fields, prepare) => Native.shareSend({ key, path, name, mime, fields: fields || {}, prepare: prepare !== false }).then(r => r && r.id),
    sticker: has("shareSticker") ? (key => Native.shareSticker({ key })) : null,   // v7.64: figurinha do WhatsApp compartilhada → minhas figurinhas
    discard: () => canShareIn ? Native.shareDiscard().catch(() => {}) : Promise.resolve(),
    targets: items => has("shareTargets") ? Native.shareTargets({ items: items || [] }).catch(() => {}) : Promise.resolve(),
    on: cb => { shareCb = cb; if (shareWaiting) { shareWaiting = false; setTimeout(cb, 0); } }
  });

  // ── v7.59: telas nativas (login, servidores, canais e chat em Kotlin/Compose). A página fica viva por baixo: chamadas,
  //    salas de voz e tudo que ainda não é nativo. A tela nativa pede uma tela daqui pelo evento "navigate" (#/…). ──
  const canNativeUi = isApp && has("nativeUi");
  let nuOn = false, nuCrashed = false, navCb = null, navWaiting = null;
  if (canNativeUi) {
    // v7.78: as telas nativas foram aposentadas — o app usa só esta página (GIFs animadas, um carregamento só, mais leve).
    // Desliga também nos apps já instalados (7.59 a 7.77): da próxima vez que abrirem, já entram direto por aqui.
    Native.nativeUi().then(r => { if (r && (r.on || r.wanted)) Native.nativeUiSet({ on: false }).catch(() => {}); }, () => {});
    if (Native.addListener) {
      try {
        Native.addListener("navigate", d => {
          const h = String((d && d.hash) || "");
          // v7.63: ligar — conecta aqui e volta para a tela nativa • v7.74: SALA DE VOZ fica aqui na página (como era antes)
          if (d && d.room && /^#\/dm\//.test(h)) { backToNative = Date.now(); joinCover(true); }
          if (navCb) navCb(h); else navWaiting = h;
        });
        Native.addListener("nativeSession", () => { location.reload(); });   // entrou/saiu pela tela nativa: a página acompanha
      } catch (e) {}
    }
  }
  // ── v7.61: sala de voz e chamada nas telas nativas — a página manda o estado (quem está, quem fala, mudo, câmera) e
  //    recebe os comandos (mudo, surdo, câmera, sair...). A conexão (servidor, LiveKit, Tencent, P2P) continua aqui. ──
  const canMedia = isApp && has("mediaState");
  let mediaLast = "", mediaWas = false, mediaCb = null;
  function mediaSnapshot() {
    for (const m of [window.VyGroupCall, window.VyCall, window.VyVoice]) { try { const st = m && m.nativeState && m.nativeState(); if (st) return st; } catch (e) {} }
    return null;
  }
  function mediaModule() {
    if (window.VyGroupCall && VyGroupCall.active) return VyGroupCall;
    if (window.VyCall && VyCall.active) return VyCall;
    if (window.VyVoice && VyVoice.channelId) return VyVoice;
    return null;
  }
  // v7.63: a conexão (microfone, som, permissões do WebView) é feita com a página NA FRENTE — escondida atrás das telas
  // nativas ela não conectava (v7.61/v7.62). Depois de conectada, volta para a tela nativa da sala/chamada.
  let backToNative = 0, mediaConnected = false;
  // v7.68: enquanto a página conecta na frente (alguns segundos), uma capa igual à tela nativa da sala — sem "pular" para as telas antigas
  let coverOn = false;
  function joinCover(on) {
    const old = document.getElementById("vyJoinCover");
    if (!on) { coverOn = false; if (old) old.remove(); return; }
    coverOn = true; if (old) return;
    const c = document.createElement("div"); c.id = "vyJoinCover"; c.className = "join-cover";
    c.innerHTML = '<div class="jc-spin"></div><b>Entrando na sala…</b><small>Conectando o microfone e o som</small><button type="button">Ver detalhes</button>';
    c.querySelector("button").onclick = () => joinCover(false);
    (document.body || document.documentElement).appendChild(c);
  }
  function mediaTick() {
    const st = mediaSnapshot(), j = st ? JSON.stringify(st) : "";
    if (j !== mediaLast) { mediaLast = j; Native.mediaState({ state: st }).catch(() => {}); }
    const now = Date.now();
    if (backToNative && now - backToNative > 60000) { backToNative = 0; joinCover(false); }   // não conectou em 1 min: fica na página (ela mostra o erro)
    const ready = !!st && !st.connecting;
    // v7.68: a capa sai se algo precisa da pessoa (janela aberta) ou se não está entrando em nada depois de 8 s (deu erro)
    if (coverOn && (document.querySelector(".modal-back") || (!st && now - backToNative > 8000) || !backToNative)) joinCover(false);
    // pedido das telas nativas, ou chamada atendida pela página (aviso do Android) que acabou de conectar
    if (ready && st.kind !== "voice" && foreground && nuOn && Native.has("openNative") && (backToNative || !mediaConnected)) {   // v7.74: sala de voz não volta para a tela nativa
      backToNative = 0;
      setTimeout(() => { if (foreground) Native.openNative({ media: true }).catch(() => {}); setTimeout(() => joinCover(false), 800); }, 250);   // v7.71: 250 ms (era 700) — deixa o áudio assentar
    }
    // v7.74: saiu da sala de voz (que fica aqui na página) → volta para as telas nativas
    if (mediaWas && !st && lastKind === "voice" && foreground && nuOn && Native.has("openNative") && !document.querySelector(".modal-back")) Native.openNative({}).catch(() => {});
    if (st) lastKind = st.kind;
    mediaConnected = ready;
    mediaWas = !!st;
    // v7.71: entrando numa sala pelas telas nativas, confere a cada 200 ms (e não 600) para voltar à tela nativa logo que conectar
    if (backToNative && !fastTick) fastTick = setTimeout(() => { fastTick = 0; mediaTick(); }, 200);
  }
  let fastTick = 0, lastKind = "";
  if (canMedia) {
    // v7.84: sem o relógio de 600 ms — ele mandava o estado da sala inteira (com quem fala) para as telas nativas, que foram
    // aposentadas na 7.79; era trabalho à toa o tempo todo (JSON + ponte com o Android a cada fala). Só os comandos ficam.
    if (Native.addListener) {
      try {
        Native.addListener("mediaCmd", d => {
          const a = String((d && d.action) || "");
          if (a === "join" || a === "call") { if (mediaCb) mediaCb(d); return; }
          const m = mediaModule(); if (m && m.nativeCmd) { try { Promise.resolve(m.nativeCmd(a, d || {})).finally(() => setTimeout(mediaTick, 150)); } catch (e) {} }
        });
      } catch (e) {}
    }
  }
  // ── v7.62: baixar direto para a pasta Downloads do Android (o app baixa do servidor, sem passar o arquivo pela página) ──
  const canDirectDownload = isApp && has("downloadFile");
  const downloadFile = o => Native.downloadFile({ id: o.id ? String(o.id) : "", path: o.path || "", name: String(o.name || "arquivo"), mime: o.mime || "" });

  // ── v7.78: "Entrar com Google" no app — abre o Google numa aba do Chrome; a volta chega pelo evento "googleBack" ──
  const google = Object.freeze({
    can: isApp && has("openAuth"),
    open: path => Native.openAuth({ path: String(path || "") }),   // só o começo do login do próprio VYRON (/api/auth/google/app?…)
    onBack: cb => { if (isApp && Native.addListener) try { Native.addListener("googleBack", d => cb({ r: String((d && d.r) || ""), code: String((d && d.code) || "") })); } catch (e) {} }
  });

  // ── v7.74: ver a sala na TV pela página (TV como segunda tela: mostra só a transmissão; senão, espelhar a tela) ──
  const tv = Object.freeze({
    can: isApp && has("tvShow"),
    state: () => Native.tvState().then(r => ({ display: !!(r && r.display) }), () => ({ display: false })),
    show: o => Native.tvShow({ identity: String(o.identity || ""), screen: !!o.screen, name: String(o.name || "").slice(0, 80) }),
    stop: () => Native.tvStop().catch(() => {})
  });

  const media = Object.freeze({ can: canMedia, onCommand: cb => { mediaCb = cb; }, tick: () => { if (canMedia) mediaTick(); } });

  const nativeUi = Object.freeze({
    can: false,   // v7.78: sem a opção de ligar as telas nativas
    get on() { return nuOn; },
    get crashedOff() { const v = nuCrashed; nuCrashed = false; return v; },
    set: on => { nuOn = !!on; return canNativeUi ? Native.nativeUiSet({ on: !!on }).catch(() => {}) : Promise.resolve(); },
    open: (serverId, channelId) => canNativeUi ? Native.openNative({ serverId: serverId || 0, channelId: channelId || 0 }) : Promise.reject(new Error("off")),
    /** v7.61: aviso da página quando quem está na frente são as telas nativas (a página está escondida por baixo) */
    /** a página está por trás das telas nativas (não precisa abrir canal nem baixar mensagens agora) */
    get behind() { return canNativeUi && nuOn && !foreground; },
    onForeground: cb => { if (typeof cb === "function") fgCbs.push(cb); },
    toast: text => { if (canNativeUi && nuOn && !foreground && Native.has("nativeToast")) Native.nativeToast({ text: String(text || "").slice(0, 300) }).catch(() => {}); },
    onNavigate: cb => { navCb = cb; if (navWaiting !== null) { const h = navWaiting; navWaiting = null; setTimeout(() => cb(h), 0); } },
    // v7.67: configurações nativas — a página conta as preferências dela (sons, vibração, voz nativa, mensagens temporárias,
    // tema, avisos) e recebe as mudanças feitas nas telas nativas
    canPrefs: canNativeUi && has("pagePrefs"),
    publish: o => { if (canNativeUi && has("pagePrefs")) Native.pagePrefs({ prefs: o || {} }).catch(() => {}); },
    onCmd: cb => { prefsCb = cb; if (prefsWaiting.length) { const l = prefsWaiting.splice(0); setTimeout(() => l.forEach(d => cb(d)), 0); } }
  });

  window.VyNative = Object.freeze({ isApp, platform: isApp ? "android" : "web", canSave: has("saveStart"), saveBlob, saveStream, canShareScreen, secure, lockStatus, lockSet,
    has, appVersion, canHaptic: has("haptic"), canLock: has("lockStatus"), canAlert: has("showAlert"),
    haptic, hapticsOn, setHaptics,
    pushAvailable, pushRegister, pushUnregister, onPushAction, clearNotifications, screenStats, alert,
    get foreground() { return foreground; },
    session, onSession, onCallAction, callDismiss, lockScreen, calls,
    canLiveScreen, liveScreen, canAudioRoute, audio, canNativeVoice, nativeVoice, pip, uploads, shareIn, nativeUi, media, canDirectDownload, downloadFile, tv, google });
  if (isApp) document.documentElement.classList.add("vy-android");
})();
