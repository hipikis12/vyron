// VYRON web (v6.8) — ajudas de vídeo para o celular, usadas pelas salas (voice.js) e pelas chamadas de DM (call.js):
// tela sempre acesa durante a chamada, tela cheia, lista de câmeras, toque/duplo toque e arrastar.
"use strict";
(function () {
  const M = {};

  /** Celular/tablet (tela estreita ou dedo em vez de mouse). */
  M.mobile = () => matchMedia("(max-width: 760px)").matches || matchMedia("(pointer: coarse)").matches;
  M.touch = () => matchMedia("(pointer: coarse)").matches;

  // ── tela acesa (Wake Lock) enquanto houver chamada ──
  const holders = new Set();
  let lock = null;
  async function acquire() {
    if (lock || !holders.size || !("wakeLock" in navigator) || document.visibilityState !== "visible") return;
    try { lock = await navigator.wakeLock.request("screen"); lock.addEventListener("release", () => { lock = null; }); } catch (e) { lock = null; }
  }
  M.keepAwake = (who, on, label) => {
    if (on) holders.add(who); else holders.delete(who);
    // v6.83: no app Android, o som continua com a tela desligada (aviso fixo "Na sala de voz" com "Sair")
    if (window.VyNative && VyNative.isApp) VyNative.session(who, on, label);
    if (holders.size) acquire();
    else if (lock) { const l = lock; lock = null; l.release().catch(() => {}); }
  };
  document.addEventListener("visibilitychange", () => { if (document.visibilityState === "visible") acquire(); });   // o sistema solta ao trocar de app

  // ── tela cheia ──
  M.canFullscreen = () => !!(document.fullscreenEnabled || document.webkitFullscreenEnabled);
  M.isFullscreen = () => !!(document.fullscreenElement || document.webkitFullscreenElement);
  M.toggleFullscreen = async el => {
    try {
      if (M.isFullscreen()) { await (document.exitFullscreen || document.webkitExitFullscreen).call(document); return false; }
      await (el.requestFullscreen || el.webkitRequestFullscreen).call(el, { navigationUI: "hide" });
      try { if (screen.orientation && screen.orientation.unlock) screen.orientation.unlock(); } catch (e) {}
      return true;
    } catch (e) { return M.isFullscreen(); }
  };

  // ── câmeras ──
  M.cameras = async () => {
    try { return (await navigator.mediaDevices.enumerateDevices()).filter(d => d.kind === "videoinput"); } catch (e) { return []; }
  };
  /**
   * v6.92: abre a câmera com tentativas (no celular o erro "Could not start video source" era comum).
   *  • o Android só deixa UMA câmera aberta: antes de abrir, fecha qualquer câmera nossa que ficou aberta;
   *  • alguns celulares demoram para soltar a câmera (trocar frente/traseira, ligar logo depois de desligar):
   *    espera um pouco e tenta de novo;
   *  • tenta do jeito pedido (720p, 30 fps) → só frente/traseira → a câmera certa pela lista → qualquer câmera.
   * want: { facingMode: "user" | "environment", deviceId, width, height, fps }. Devolve a MediaStreamTrack.
   * Erro final com mensagem em português (câmera em uso por outro app, sem câmera, sem permissão).
   */
  const camOpen = new Set();
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  function camError(e) {
    const n = e && e.name;
    if (n === "NotAllowedError" || n === "SecurityError") return e;   // sem permissão: quem chamou já trata em silêncio
    const msg = n === "NotReadableError" || n === "AbortError" || n === "TrackStartError"
      ? "A câmera não abriu. Ela pode estar sendo usada por outro app (câmera, videochamada, Instagram…): feche o outro app e tente de novo."
      : n === "NotFoundError" || n === "DevicesNotFoundError" || n === "OverconstrainedError" ? "Nenhuma câmera encontrada neste aparelho."
      : (e && e.message) || "A câmera não abriu.";
    const out = new Error(msg); out.name = n || "Error"; out.cause = e; return out;
  }
  /**
   * v7.54: o máximo de câmera que ESTE aparelho aguenta (processador, memória e a rede que ele diz ter):
   * forte → 1080p 30 (4 Mbps) • médio → 720p 30 (2,5 Mbps) • simples ou rede fraca/economia de dados → 540p 30 (1,3 Mbps).
   * A câmera abre no tamanho mais perto que tiver; o envio segue o tamanho que abriu de verdade (cameraKbps).
   */
  M.cameraProfile = () => {
    const cores = navigator.hardwareConcurrency || 4, mem = navigator.deviceMemory || 4, mobile = M.touch();
    const c = navigator.connection || {};
    const slow = !!c.saveData || /(^|-)2g|3g/.test(c.effectiveType || "");
    if (slow) return { width: 960, height: 540, fps: 30 };
    if ((!mobile && cores >= 4) || (cores >= 8 && mem >= 6)) return { width: 1920, height: 1080, fps: 30 };
    if (!mobile || (cores >= 6 && mem >= 3)) return { width: 1280, height: 720, fps: 30 };
    return { width: 960, height: 540, fps: 30 };
  };
  /** v7.54: kbps de envio pela imagem que a câmera abriu de verdade */
  M.cameraKbps = t => {
    let h = 720; try { h = (t && t.getSettings && t.getSettings().height) || 720; } catch (e) {}
    return h >= 1000 ? 4000 : h >= 700 ? 2500 : h >= 500 ? 1300 : 800;
  };
  M.openCamera = async want => {
    want = Object.assign({}, M.cameraProfile(), want || {});   // v7.54: perfil do aparelho (quem chama pode pedir outro)
    for (const t of camOpen) { try { if (t.readyState === "live") t.stop(); } catch (e) {} }   // câmera esquecida aberta
    camOpen.clear();
    const size = { width: { ideal: want.width || 1280 }, height: { ideal: want.height || 720 }, frameRate: { ideal: want.fps || 30 } };
    const face = want.facingMode ? { facingMode: { ideal: want.facingMode } } : {};
    const tries = want.deviceId
      ? [Object.assign({ deviceId: { exact: want.deviceId } }, size), { deviceId: { exact: want.deviceId } }]
      : [Object.assign({}, size, face), Object.assign({}, face)];
    tries.push("pick", true);   // a câmera certa pela lista; qualquer câmera
    let last = null;
    for (let i = 0; i < tries.length; i++) {
      let v = tries[i];
      if (v === "pick") {   // celulares com várias câmeras traseiras confundem o facingMode: escolhe pelo nome
        const cams = await M.cameras();
        const back = /back|rear|traseira|environment/i, front = /front|frontal|user|selfie/i;
        const c = want.facingMode ? cams.find(x => (want.facingMode === "environment" ? back : front).test(x.label || "")) : null;
        if (!c || !c.deviceId) continue;
        v = { deviceId: { exact: c.deviceId } };
      }
      try {
        const st = await navigator.mediaDevices.getUserMedia({ video: v });
        const t = st.getVideoTracks()[0];
        st.getAudioTracks().forEach(a => a.stop());
        try { t.contentHint = "motion"; } catch (e) {}   // v7.54: câmera = movimento (o navegador escolhe melhor o que sacrificar)
        camOpen.add(t);
        t.addEventListener("ended", () => camOpen.delete(t));
        return t;
      } catch (e) {
        last = e;
        if (e && (e.name === "NotAllowedError" || e.name === "SecurityError")) break;   // sem permissão: não insiste
        if (e && (e.name === "NotReadableError" || e.name === "AbortError" || e.name === "TrackStartError")) await sleep(i === 0 ? 400 : 250);   // câmera ainda presa
      }
    }
    throw camError(last);
  };
  /** v6.92: não é mais nossa (fechada por quem usava) */
  M.releaseCamera = t => { try { if (t) { camOpen.delete(t); t.stop(); } } catch (e) {} };

  /** Frente ("user") ou traseira ("environment") — o que o navegador disser da trilha. */
  M.facingOf = track => { try { return (track && track.getSettings && track.getSettings().facingMode) || ""; } catch (e) { return ""; } };

  /**
   * Toque e duplo toque no mesmo elemento (funciona com dedo e com mouse; o iPhone não manda "dblclick").
   * Ignora toques em botões, campos e quando o dedo arrastou.
   */
  M.onTaps = (el, single, double) => {
    let last = 0, timer = 0, sx = 0, sy = 0, moved = false;
    el.addEventListener("pointerdown", e => { sx = e.clientX; sy = e.clientY; moved = false; });
    el.addEventListener("pointermove", e => { if (Math.abs(e.clientX - sx) + Math.abs(e.clientY - sy) > 12) moved = true; });
    el.addEventListener("pointerup", e => {
      if (moved || e.button > 0 || e.target.closest("button,input,select,a,.vctl,.watch")) return;
      const now = Date.now();
      if (now - last < 300) { clearTimeout(timer); last = 0; if (double) double(e); return; }
      last = now;
      clearTimeout(timer);
      timer = setTimeout(() => { if (single) single(e); }, double ? 300 : 0);
    });
    el.addEventListener("dblclick", e => e.preventDefault());
  };

  /** Arrastar um elemento fixo pela tela (a sua câmera no canto). Lembra o canto escolhido. */
  M.draggable = (el, key) => {
    const put = (r, b) => { el.style.right = Math.max(6, r) + "px"; el.style.bottom = Math.max(6, b) + "px"; el.style.left = "auto"; el.style.top = "auto"; };
    try { const p = JSON.parse(localStorage.getItem(key) || "null"); if (p) put(p.r, p.b); } catch (e) {}
    el.style.touchAction = "none";
    el.addEventListener("pointerdown", e => {
      if (e.button > 0 || e.target.closest("button")) return;
      const box = el.parentElement.getBoundingClientRect(), r0 = el.getBoundingClientRect(), x0 = e.clientX, y0 = e.clientY;
      let moved = false;
      el.setPointerCapture(e.pointerId);
      el.onpointermove = ev => {
        if (Math.abs(ev.clientX - x0) + Math.abs(ev.clientY - y0) > 6) moved = true;
        const left = Math.min(Math.max(box.left, r0.left + ev.clientX - x0), box.right - r0.width);
        const top = Math.min(Math.max(box.top, r0.top + ev.clientY - y0), box.bottom - r0.height);
        put(box.right - left - r0.width, box.bottom - top - r0.height);
      };
      el.onpointerup = () => {
        el.onpointermove = el.onpointerup = null;
        if (moved) { el.dataset.dragged = "1"; setTimeout(() => delete el.dataset.dragged, 50); try { localStorage.setItem(key, JSON.stringify({ r: parseFloat(el.style.right), b: parseFloat(el.style.bottom) })); } catch (e) {} }
      };
    });
  };

  /** Esconde os controles depois de alguns segundos sem tocar (classe "idle" no elemento). */
  M.autoHide = (el, ms) => {
    let t = 0;
    const api = {
      poke() { el.classList.remove("idle"); clearTimeout(t); t = setTimeout(() => el.classList.add("idle"), ms || 3500); },
      toggle() { if (el.classList.contains("idle")) api.poke(); else { clearTimeout(t); el.classList.add("idle"); } },
      stop() { clearTimeout(t); el.classList.remove("idle"); }
    };
    return api;
  };

  // ── v6.94: saída do som no app Android (alto-falante, fone do celular, fone com fio, Bluetooth) ──
  // A escolha vale para a sala e para a chamada (é o mesmo som "de conversa" do Android) e é lembrada neste aparelho.
  const OUT_KEY = "vyron.audioOut";
  const outIcon = k => ({ speaker: "🔊", earpiece: "📱", wired: "🎧", bluetooth: "🎧", hearing: "🦻" })[k] || "🔈";
  const escH = t => String(t == null ? "" : t).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
  /** a escolha guardada: { kind, name } (o id do aparelho muda entre conexões — guardamos o tipo) */
  function savedOut() { try { return JSON.parse(localStorage.getItem(OUT_KEY) || "null"); } catch (e) { return null; } }
  M.audioOutDialog = async () => {
    const N = window.VyNative, A = window.VyApp;
    if (!N || !N.canAudioRoute || !A) return;
    let r;
    try { r = await N.audio.routes(); } catch (e) { A.toast("Não deu para ver as saídas de som: " + (e.message || e)); return; }
    const list = (r && r.routes) || [];
    const auto = !r || r.chosen === "auto";
    const html = '<div class="aout">' +
      '<button data-r="auto" class="' + (auto ? "on" : "") + '"><span>🔁</span><b>Automático<small>o Android escolhe (fone conectado primeiro)</small></b></button>' +
      list.map(x => '<button data-r="' + escH(x.id) + '" data-k="' + escH(x.kind) + '" data-n="' + escH(x.name) + '" class="' + (!auto && x.id === r.chosen ? "on" : "") + '"><span>' + outIcon(x.kind) + "</span><b>" + escH(x.name) +
        (x.active ? "<small>tocando agora</small>" : "") + "</b></button>").join("") + "</div>" +
      (list.length ? "" : '<p class="muted small">Entre na sala ou na chamada para ver as saídas.</p>');
    const back = A.modal("Saída do som", html, [{ text: "Fechar", cls: "link" }]);
    back.querySelectorAll("[data-r]").forEach(b => b.onclick = async () => {
      try {
        await N.audio.route(b.dataset.r);
        try { localStorage.setItem(OUT_KEY, JSON.stringify(b.dataset.r === "auto" ? null : { kind: b.dataset.k, name: b.dataset.n })); } catch (e) {}
        A.toast(b.dataset.r === "auto" ? "Saída do som: automática" : "Som saindo por: " + b.dataset.n, true);
        N.haptic("tap");
        const x = back.querySelector("[data-x]"); if (x) x.click();
      } catch (e) { A.toast(e.message || "Essa saída não está disponível agora."); }
    });
  };
  /** ao entrar na sala/chamada: volta para a saída escolhida (o mesmo tipo; o Bluetooth com o mesmo nome primeiro) */
  M.reapplyAudioOut = () => {
    const N = window.VyNative, want = savedOut();
    if (!N || !N.canAudioRoute || !want) return;
    setTimeout(async () => {   // depois que o WebView liga o som de conversa (ele escolhe o dele primeiro)
      try {
        const r = await N.audio.routes(), list = (r && r.routes) || [];
        const hit = list.find(x => x.kind === want.kind && x.name === want.name) || list.find(x => x.kind === want.kind);
        if (hit && !hit.active) await N.audio.route(hit.id);
      } catch (e) {}
    }, 1200);
  };
  if (window.VyNative && VyNative.canAudioRoute) {
    VyNative.audio.on(d => {   // a saída escolhida sumiu (desligou o Bluetooth, tirou o fone)
      const want = savedOut();
      if (want && d && d.chosen === "auto" && document.querySelector(".voice-view,.call-view") && window.VyApp)
        VyApp.toast("A saída de som mudou (" + want.name + " saiu).", true);
    });
  }

  /**
   * v7.54: foto antes de enviar (web e PC pelo navegador) — até 2560 px no lado maior, de pé (orientação da câmera) e sem
   * os dados escondidos (localização GPS, modelo do celular): o canvas grava só os pixels. JPEG 0,85; PNG continua PNG.
   * GIF, vídeo, arquivo e formato que o navegador não abre (HEIC no Chrome) vão como estão. Qualquer falha: o original.
   */
  M.prepareImage = async file => {
    const t = String(file && file.type || "").toLowerCase();
    if (!/^image\/(jpeg|jpg|png|webp)$/.test(t) || typeof createImageBitmap !== "function" || file.size > 80 * 1048576) return file;
    let bmp;
    try { bmp = await createImageBitmap(file, { imageOrientation: "from-image" }); } catch (e) { return file; }
    try {
      const k = Math.min(1, 2560 / Math.max(bmp.width, bmp.height, 1));
      const png = t === "image/png";
      if (png && k >= 1 && file.size < 2.5 * 1048576) return file;   // PNG pequeno: sem GPS e já leve
      const w = Math.max(1, Math.round(bmp.width * k)), h = Math.max(1, Math.round(bmp.height * k));
      const cv = document.createElement("canvas"); cv.width = w; cv.height = h;
      const g = cv.getContext("2d");
      if (!png) { g.fillStyle = "#fff"; g.fillRect(0, 0, w, h); }
      g.imageSmoothingEnabled = true; g.imageSmoothingQuality = "high";
      g.drawImage(bmp, 0, 0, w, h);
      const blob = await new Promise(r => cv.toBlob(r, png ? "image/png" : "image/jpeg", 0.85));
      if (!blob) return file;
      if (png && blob.size >= file.size) return file;
      const base = String(file.name || "foto").replace(/\.[^.]{1,8}$/, "");
      return new File([blob], base + (png ? ".png" : ".jpg"), { type: png ? "image/png" : "image/jpeg", lastModified: Date.now() });
    } catch (e) { return file; }
    finally { try { bmp.close(); } catch (e) {} }
  };
  M.isPhoto = f => /^image\/(jpeg|jpg|png|webp|heic|heif)$/i.test(String(f && f.type || "")) || /\.(heic|heif)$/i.test(String(f && f.name || ""));

  window.VyMedia = M;
})();
