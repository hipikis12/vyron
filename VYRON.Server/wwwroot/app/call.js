// VYRON web (v6.8) — chamadas de voz e vídeo por mensagem direta (DM), pelo navegador e no celular.
// Mesmo jeito do app para Windows (Web/call.html): P2P (WebRTC) entre os dois, os sinais passam pelo servidor
// ("CallSignal": hello, hello-ack, offer, answer, ice, state, bye) e o toque por "RingDirect". Funciona web ↔ web e web ↔ app.
// Ordem fixa das trilhas (igual ao app): 0 voz • 1 câmera • 2 tela • 3 som da tela. Só o lado com o menor número de usuário faz ofertas.
// No celular: vídeo de quem está do outro lado em tela cheia, sua câmera num canto (arrasta), trocar câmera frente/traseira,
// controles que somem sozinhos, tela sempre acesa e botão de tela cheia. Dá para minimizar e continuar navegando.
"use strict";
(function () {
  const { Api, esc } = window.Vy;
  const $ = (s, r) => (r || document).querySelector(s);
  const A = () => window.VyApp;
  const M = () => window.VyMedia;

  const C = {
    conv: 0, peer: null, me: null, offerer: false, relayOnly: false, ice: [],
    pc: null, sid: "", makingOffer: false, pendingIce: [], connected: false, everConnected: false,
    tA: null, tC: null, tS: null, tSA: null,
    mic: null, cam: null, screen: null, screenAudio: null, facing: "user",
    muted: false, peerState: { muted: false, deaf: false, cam: false, screen: false, screenAudio: false },
    remoteCam: null, remoteScreen: null, remoteAudio: null, remoteScreenAudio: null, screenMuted: true,
    ringing: false, ringTimer: 0, mini: false, fill: true, swap: false, idle: null, incoming: null, ringTone: null
  };
  const active = () => !!C.conv;

  function newSid() { return Math.random().toString(36).slice(2) + Date.now().toString(36); }
  function signal(kind, data) {
    if (!C.conv || !A().rt) return;
    A().rt.invoke("CallSignal", C.conv, kind, JSON.stringify(Object.assign({ sid: C.sid }, data || {}))).catch(() => {});
  }
  function sendState() { signal("state", { muted: C.muted, deaf: false, cam: !!C.cam, screen: !!C.screen, screenAudio: !!C.screenAudio }); }

  // ── começar / atender ───────────────────────────────────────
  /** Liga para a DM aberta (video = já começa com a câmera ligada). */
  async function start(dm, video) {
    if (!dm) return;
    if (active()) { if (C.conv === dm.id) expand(); else A().toast("Você já está numa chamada. Desligue antes de ligar para outra pessoa."); return; }
    await open(dm.id, { id: dm.otherUserId, name: dm.displayName || dm.username, avatar: dm.avatarUrl }, video, true);
  }

  async function open(conv, peer, video, ring) {
    if (window.VyVoice && window.VyVoice.channelId) { await window.VyVoice.leave(true); A().toast("Você saiu da sala de voz para a chamada."); }
    const S = A().S;
    C.conv = conv; C.peer = peer; C.me = { id: S.me.id, name: S.me.displayName || S.me.username, avatar: S.me.avatarUrl };
    C.offerer = C.me.id < C.peer.id;
    C.connected = C.everConnected = false; C.muted = false; C.mini = false; C.swap = false; C.fill = true;
    C.peerState = { muted: false, deaf: false, cam: false, screen: false, screenAudio: false };
    buildUi();
    status("Preparando...");
    // servidores de conexão e IP oculto (quem não é amigo, ou "ocultar meu IP" do plano) — o servidor também confere
    try { C.ice = (await Api.get("/api/rtc/ice")).iceServers || []; } catch (e) { C.ice = [{ urls: ["stun:stun.l.google.com:19302"] }]; }
    let hide = false;
    try { const pv = await Api.get("/api/me/privacy"); hide = !!pv.hideIp; } catch (e) {}
    if (!hide) { try { const fr = await Api.get("/api/social/friends"); hide = !fr.some(f => f.id === peer.id); } catch (e) { hide = true; } }
    C.relayOnly = hide && C.ice.some(s => [].concat(s.urls || []).some(u => /^turns?:/i.test(u)));
    try {
      // v7.0: o microfone tratado pelo VYRON (Configurações › Voz e áudio); sem ele, o do navegador
      C.vyMic = false;
      if (window.VyAudio && VyAudio.supported) { try { C.mic = await VyAudio.acquire(); C.vyMic = true; } catch (e) { C.mic = null; } }
      if (!C.mic) C.mic = (await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true } })).getAudioTracks()[0];
    } catch (e) { C.mic = null; C.muted = true; A().toast("Sem acesso ao microfone: você entra só ouvindo."); }
    if (video) await setCamera(true, true);
    newPc();
    M().keepAwake("call", true, "📞 Chamada com " + peer.name);
    if (window.VyNative) VyNative.haptic("confirm");   // v6.88: ligou ou atendeu
    if (window.VyMedia && VyMedia.reapplyAudioOut) VyMedia.reapplyAudioOut();   // v6.94: a saída de som escolhida
    signal("hello", {});
    status(ring ? "Chamando " + peer.name + "..." : "Conectando com " + peer.name + "...");
    if (ring && A().rt) {
      C.ringing = true;
      if (window.VySound) window.VySound.play("ringOut", { loop: true, force: true });   // v6.22: "chamando" até atenderem
      A().rt.invoke("RingDirect", conv, true).catch(() => {});
      clearTimeout(C.ringTimer);
      C.ringTimer = setTimeout(() => { if (active() && !C.everConnected) { stopRinging(); status(peer.name + " não atendeu."); } }, 35000);
    }
    paint();
  }

  function stopRinging() {
    clearTimeout(C.ringTimer);
    if (window.VySound) window.VySound.stop("ringOut");   // v6.22
    if (C.ringing && A().rt && C.conv) A().rt.invoke("RingDirect", C.conv, false).catch(() => {});
    C.ringing = false;
  }

  /** Desliga e limpa tudo. */
  function hangup(silent) {
    if (!active()) return;
    try { signal("bye", {}); } catch (e) {}
    stopRinging();
    closePc();
    if (C.mic && C.vyMic && window.VyAudio) { VyAudio.release(C.mic); C.mic = null; }   // v7.0
    [C.mic, C.cam, C.screen, C.screenAudio].forEach(t => { try { t && t.stop(); } catch (e) {} });
    C.mic = C.cam = C.screen = C.screenAudio = null;
    C.remoteCam = C.remoteScreen = C.remoteAudio = C.remoteScreenAudio = null;
    if (window.VyNative && VyNative.pip) VyNative.pip.want("call", false);   // v7.24
    M().keepAwake("call", false);
    if (window.VyNative && VyNative.isApp) VyNative.lockScreen(false);   // v6.83: chamada acabou → não aparece mais por cima da tela bloqueada
    if (C.idle) { C.idle.stop(); C.idle = null; }
    if (M().isFullscreen()) M().toggleFullscreen($("#callView"));
    const v = $("#callView"); if (v) v.remove();
    C.conv = 0; C.peer = null;
    if (!silent) A().toast("Chamada encerrada.", true);
    if (window.VyNative) VyNative.haptic("reject");   // v6.88
  }

  // ── conexão (igual ao app) ──────────────────────────────────
  function closePc() {
    if (!C.pc) return;
    C.pc.onicecandidate = C.pc.ontrack = C.pc.onconnectionstatechange = null;
    try { C.pc.close(); } catch (e) {}
    C.pc = null; C.tA = C.tC = C.tS = C.tSA = null; C.pendingIce = [];
  }

  function newPc() {
    closePc();
    const pc = C.pc = new RTCPeerConnection({ iceServers: C.ice, bundlePolicy: "max-bundle", iceTransportPolicy: C.relayOnly ? "relay" : "all" });
    if (C.offerer) {
      C.sid = newSid();
      C.tA = pc.addTransceiver(C.mic || "audio", { direction: "sendrecv" });
      C.tC = pc.addTransceiver(C.cam || "video", { direction: "sendrecv" });
      C.tS = pc.addTransceiver(C.screen || "video", { direction: "sendrecv" });
      C.tSA = pc.addTransceiver(C.screenAudio || "audio", { direction: "sendrecv" });
    }
    pc.onicecandidate = e => { if (e.candidate) signal("ice", { candidate: e.candidate.toJSON() }); };
    pc.ontrack = e => onRemoteTrack(e);
    pc.onconnectionstatechange = () => onConnState();
    applyMute();
  }

  async function makeOffer(restart) {
    if (!C.pc || C.makingOffer) return;
    try {
      C.makingOffer = true;
      const offer = await C.pc.createOffer(restart ? { iceRestart: true } : undefined);
      await C.pc.setLocalDescription(offer);
      signal("offer", { sdp: C.pc.localDescription.sdp });
    } catch (e) { A().toast("Falha ao iniciar a conexão: " + e.message); }
    finally { C.makingOffer = false; }
  }

  async function onOffer(d) {
    if (C.offerer) return;
    if (!C.pc || (d.sid !== C.sid && C.pc.remoteDescription)) newPc();
    C.sid = d.sid;
    try {
      await C.pc.setRemoteDescription({ type: "offer", sdp: d.sdp });
      const trs = C.pc.getTransceivers();
      C.tA = trs[0]; C.tC = trs[1]; C.tS = trs[2]; C.tSA = trs[3] || null;
      for (const [tr, track] of [[C.tA, C.mic], [C.tC, C.cam], [C.tS, C.screen], [C.tSA, C.screenAudio]]) {
        if (!tr) continue; tr.direction = "sendrecv"; await tr.sender.replaceTrack(track);
      }
      applyMute();
      const answer = await C.pc.createAnswer();
      await C.pc.setLocalDescription(answer);
      signal("answer", { sdp: C.pc.localDescription.sdp });
      flushIce(); tuneSenders();
    } catch (e) { A().toast("Falha na conexão: " + e.message); }
  }

  async function onAnswer(d) {
    if (!C.offerer || !C.pc || d.sid !== C.sid || C.pc.signalingState !== "have-local-offer") return;
    try { await C.pc.setRemoteDescription({ type: "answer", sdp: d.sdp }); flushIce(); tuneSenders(); } catch (e) {}
  }
  async function onIce(d) {
    if (!C.pc || d.sid !== C.sid || !d.candidate) return;
    if (!C.pc.remoteDescription) { C.pendingIce.push(d.candidate); return; }
    try { await C.pc.addIceCandidate(d.candidate); } catch (e) {}
  }
  async function flushIce() { const l = C.pendingIce; C.pendingIce = []; for (const c of l) { try { await C.pc.addIceCandidate(c); } catch (e) {} } }
  async function tuneSenders() {
    for (const [tr, max] of [[C.tC, 1200000], [C.tS, 2500000]]) {
      if (!tr) continue;
      try { const p = tr.sender.getParameters(); if (!p.encodings || !p.encodings.length) p.encodings = [{}]; p.encodings[0].maxBitrate = max; await tr.sender.setParameters(p); } catch (e) {}
    }
  }

  function onRemoteTrack(e) {
    const i = C.pc.getTransceivers().indexOf(e.transceiver);
    const stream = new MediaStream([e.track]);
    if (i === 0) { C.remoteAudio = stream; const a = $("#cAudio"); if (a) { if (window.VyAudio) VyAudio.applyOut(a, 1); a.srcObject = stream; a.play().catch(() => {}); } }   // v7.0: saída escolhida
    else if (i === 1) C.remoteCam = stream;
    else if (i === 2) C.remoteScreen = stream;
    else if (i === 3) { C.remoteScreenAudio = stream; const a = $("#cScreenAudio"); if (a) { a.srcObject = stream; a.muted = C.screenMuted; a.play().catch(() => {}); } }
    paint();
  }

  async function onConnState() {
    if (!C.pc) return;
    const st = C.pc.connectionState;
    if (st === "connected") {
      C.connected = true;
      if (!C.everConnected) { C.everConnected = true; stopRinging(); }
      status("Conectado" + (C.relayOnly ? " • IP oculto" : ""));
      sendState(); tuneSenders();
    } else if (st === "disconnected") { C.connected = false; status("Conexão instável, reconectando..."); }
    else if (st === "failed") { C.connected = false; status("A conexão caiu, tentando de novo..."); if (C.offerer) { try { C.pc.restartIce(); } catch (e) {} makeOffer(true); } }
    paint();
  }

  /** Sinais vindos do outro lado (pelo servidor). */
  async function onSignal(conv, fromUser, kind, payload) {
    if (!active() || conv !== C.conv || !C.peer || fromUser !== C.peer.id) return;
    let d = {}; try { d = JSON.parse(payload || "{}"); } catch (e) {}
    switch (kind) {
      case "hello": newPc(); signal("hello-ack", {}); status("Conectando com " + C.peer.name + "..."); if (C.offerer) makeOffer(false); break;
      case "hello-ack": status("Conectando com " + C.peer.name + "..."); if (C.offerer && C.pc && C.pc.signalingState === "stable" && !C.pc.remoteDescription && !C.makingOffer) makeOffer(false); break;
      case "offer": await onOffer(d); break;
      case "answer": await onAnswer(d); break;
      case "ice": await onIce(d); break;
      case "state": {
        const started = !!d.screen && !C.peerState.screen;
        C.peerState = { muted: !!d.muted, deaf: !!d.deaf, cam: !!d.cam, screen: !!d.screen, screenAudio: !!d.screenAudio };
        if (started) { C.screenMuted = true; const a = $("#cScreenAudio"); if (a) a.muted = true; A().toast(C.peer.name + " está transmitindo a tela (som desligado — toque em 🔈 para ouvir)."); }
        paint(); break;
      }
      case "bye":
        C.peerState = { muted: false, deaf: false, cam: false, screen: false, screenAudio: false };
        C.remoteCam = C.remoteScreen = C.remoteAudio = C.remoteScreenAudio = null;
        closePc(); newPc(); C.connected = false;
        status(C.everConnected ? C.peer.name + " saiu da chamada" : C.peer.name + " recusou a chamada");
        paint();
        if (!C.everConnected) setTimeout(() => { if (active() && !C.connected) hangup(true); }, 2500);
        break;
    }
  }

  // ── mídia local ─────────────────────────────────────────────
  function applyMute() { if (C.mic) C.mic.enabled = !C.muted; if (C.vyMic && window.VyAudio) VyAudio.setTransmit(!C.muted); }   // v7.0: microfone fechado = a IA de ruído descansa

  async function setCamera(on, quiet) {
    if (on) {
      try {
        C.cam = await M().openCamera({ facingMode: C.facing });   // v6.92: com tentativas
        C.facing = M().facingOf(C.cam) || C.facing;
      } catch (e) { C.cam = null; if (!quiet || e.name !== "NotAllowedError") A().toast(e.name === "NotAllowedError" ? "Sem permissão para usar a câmera." : (e.message || "A câmera não abriu.")); }
    } else { if (C.cam) C.cam.stop(); C.cam = null; }
    if (C.tC) { try { await C.tC.sender.replaceTrack(C.cam); } catch (e) {} }
    sendState(); paint();
  }

  async function switchCamera() {
    if (!C.cam) return;
    const cams = await M().cameras();
    let constraints;
    if (M().touch() || cams.length < 2) { C.facing = C.facing === "environment" ? "user" : "environment"; constraints = { facingMode: { ideal: C.facing } }; }
    else { const cur = C.cam.getSettings().deviceId; const i = cams.findIndex(c => c.deviceId === cur); constraints = { deviceId: { exact: cams[(i + 1) % cams.length].deviceId } }; }
    try {
      C.cam.stop();   // no celular, duas câmeras abertas juntas costuma falhar: solta a atual antes
      C.cam = await M().openCamera(constraints.deviceId ? { deviceId: constraints.deviceId.exact } : { facingMode: C.facing });   // v6.92
      C.facing = M().facingOf(C.cam) || C.facing;
      if (C.tC) await C.tC.sender.replaceTrack(C.cam);
      A().toast(C.facing === "environment" ? "Câmera traseira" : "Câmera da frente", true);
    } catch (e) { A().toast(e.message || "Não foi possível trocar a câmera."); C.cam = null; if (C.tC) C.tC.sender.replaceTrack(null).catch(() => {}); sendState(); }
    paint();
  }

  async function toggleScreen() {
    if (C.screen) { [C.screen, C.screenAudio].forEach(t => t && t.stop()); C.screen = C.screenAudio = null; }
    else {
      try {
        const st = await navigator.mediaDevices.getDisplayMedia({ video: { width: { ideal: 1920, max: 1920 }, height: { ideal: 1080, max: 1080 }, frameRate: { ideal: 30, max: 30 } }, audio: true });
        C.screen = st.getVideoTracks()[0]; C.screenAudio = st.getAudioTracks()[0] || null;
        try { C.screen.contentHint = "detail"; } catch (e) {}
        C.screen.onended = () => { if (C.screen) toggleScreen(); };
      } catch (e) { if (e.name !== "NotAllowedError") A().toast("Não foi possível compartilhar a tela: " + e.message); return; }
    }
    if (C.tS) { try { await C.tS.sender.replaceTrack(C.screen); } catch (e) {} }
    if (C.tSA) { try { await C.tSA.sender.replaceTrack(C.screenAudio); } catch (e) {} }
    sendState(); paint();
  }

  // ── tela ────────────────────────────────────────────────────
  function status(t) { C.status = t; const el = $("#cStatus"); if (el) el.textContent = t || ""; }

  function buildUi() {
    const old = $("#callView"); if (old) old.remove();
    const v = document.createElement("div");
    v.id = "callView"; v.className = "call-view";
    v.innerHTML =
      '<audio id="cAudio" autoplay></audio><audio id="cScreenAudio" autoplay muted></audio>' +
      '<div class="c-stage" id="cStage"><video id="cMain" autoplay playsinline muted></video><div class="c-peer" id="cPeer"></div></div>' +
      '<div class="c-self" id="cSelf"><video id="cSelfVid" autoplay playsinline muted></video><button class="c-mini-btn" id="cSwap" title="Trocar de lugar">⇄</button></div>' +
      '<div class="c-top"><button class="c-ib" id="cMin" title="Minimizar (continua na chamada)">⌄</button><div class="c-who"><b id="cName"></b><span id="cStatus"></span></div>' +
      '<button class="c-ib" id="cSa" title="Som da tela" hidden>🔈</button></div>' +
      '<div class="c-bar">' +
      '<button class="vbtn" id="cMic" title="Silenciar">🎙️</button>' +
      '<button class="vbtn" id="cCam" title="Câmera">📷</button>' +
      '<button class="vbtn" id="cFlip" title="Trocar câmera (frente/traseira)" hidden>🔄</button>' +
      (window.VyNative && VyNative.canAudioRoute ? '<button class="vbtn" id="cOut" title="Saída do som (alto-falante, fone, Bluetooth)">🔈</button>' : "") +   // v6.94
      (navigator.mediaDevices && navigator.mediaDevices.getDisplayMedia && (!M().touch() || (window.VyNative && VyNative.canShareScreen)) ? '<button class="vbtn" id="cScr" title="Compartilhar a tela">🖥️</button>' : "") +
      (M().canFullscreen() ? '<button class="vbtn" id="cFull" title="Tela cheia">⛶</button>' : "") +
      '<button class="vbtn hang" id="cHang" title="Desligar">📞</button></div>';
    document.body.appendChild(v);
    $("#cName").textContent = C.peer.name;
    $("#cMic").onclick = () => { C.muted = !C.muted; applyMute(); sendState(); paint(); };
    $("#cCam").onclick = () => setCamera(!C.cam);
    $("#cFlip").onclick = switchCamera;
    if ($("#cOut")) $("#cOut").onclick = () => M().audioOutDialog();   // v6.94
    if ($("#cScr")) $("#cScr").onclick = toggleScreen;
    if ($("#cFull")) $("#cFull").onclick = async () => { $("#cFull").classList.toggle("on", await M().toggleFullscreen(v)); };
    $("#cHang").onclick = () => hangup(false);
    $("#cMin").onclick = () => { C.mini = true; paint(); };
    $("#cSwap").onclick = e => { e.stopPropagation(); C.swap = !C.swap; paint(); };
    $("#cSa").onclick = () => { C.screenMuted = !C.screenMuted; const a = $("#cScreenAudio"); a.muted = C.screenMuted; if (!C.screenMuted) a.play().catch(() => {}); paint(); };
    M().draggable($("#cSelf"), "vyron.callSelfPos");
    C.idle = M().autoHide(v, 4000);
    const stage = $("#cStage");
    M().onTaps(stage, e => { if (C.mini) { expand(); return; } if (e.pointerType === "mouse") C.idle.poke(); else C.idle.toggle(); }, () => { if (C.mini) return; C.fill = !C.fill; paint(); });
    $("#cSelf").addEventListener("click", () => { if ($("#cSelf").dataset.dragged) return; if (C.mini) expand(); });
    v.addEventListener("pointerdown", e => { if (!C.mini && !e.target.closest("#cStage")) C.idle.poke(); });
    v.addEventListener("pointermove", e => { if (e.pointerType === "mouse" && !C.mini && C.idle) C.idle.poke(); });   // no PC: mexer o mouse mostra os controles
    C.idle.poke();
  }

  function expand() { C.mini = false; paint(); if (C.idle) C.idle.poke(); }

  function setVideo(el, stream) { if (el.srcObject !== stream) { el.srcObject = stream; if (stream) el.play().catch(() => {}); } }

  /** Redesenha a chamada: o que vai grande, sua câmera no canto, botões. */
  function paint() {
    const v = $("#callView"); if (!v || !C.peer) return;
    v.classList.toggle("mini", C.mini);
    const peerVideo = C.peerState.screen && C.remoteScreen ? C.remoteScreen : C.peerState.cam && C.remoteCam ? C.remoteCam : null;
    const selfStream = C.cam ? new MediaStream([C.cam]) : null;
    // "trocar de lugar": sua câmera grande e a da outra pessoa no canto
    const main = C.swap && selfStream ? selfStream : peerVideo;
    const corner = C.swap && selfStream ? peerVideo : selfStream;
    const mainEl = $("#cMain"), selfEl = $("#cSelfVid");
    if (!v._streams) v._streams = {};
    if (v._streams.main !== (main && main.getTracks()[0])) { v._streams.main = main && main.getTracks()[0]; setVideo(mainEl, main); }
    if (v._streams.corner !== (corner && corner.getTracks()[0])) { v._streams.corner = corner && corner.getTracks()[0]; setVideo(selfEl, corner); }
    const mainIsSelf = main && main === selfStream, cornerIsSelf = corner && corner === selfStream;
    mainEl.classList.toggle("mirror", !!mainIsSelf && C.facing !== "environment");
    selfEl.classList.toggle("mirror", !!cornerIsSelf && C.facing !== "environment");
    mainEl.style.display = main ? "" : "none";
    // v7.24: janelinha do app Android quando há vídeo da outra pessoa
    if (window.VyNative && VyNative.pip && VyNative.pip.can) {
      const t = peerVideo && peerVideo.getVideoTracks()[0], st = t && t.getSettings ? t.getSettings() : {};
      VyNative.pip.want("call", !!peerVideo, mainEl.videoWidth || st.width || 16, mainEl.videoHeight || st.height || 9);
    }
    mainEl.style.objectFit = C.peerState.screen && main === peerVideo ? "contain" : (C.fill ? "cover" : "contain");
    $("#cSelf").style.display = corner ? "" : "none";
    $("#cSwap").hidden = !(selfStream && peerVideo);
    // sem vídeo grande: avatar de quem está do outro lado
    const pe = $("#cPeer");
    pe.style.display = main ? "none" : "";
    if (!main) pe.innerHTML = A().avatar(C.peer.id, C.peer.name, C.peer.avatar).replace('class="av', 'class="av c-av') +
      '<div class="c-pn">' + esc(C.peer.name) + (C.peerState.muted ? " 🔇" : "") + "</div>";
    $("#cMic").classList.toggle("off", C.muted); $("#cMic").textContent = C.muted ? "🔇" : "🎙️"; $("#cMic").title = C.muted ? "Ativar microfone" : "Silenciar";
    $("#cCam").classList.toggle("on", !!C.cam); $("#cCam").title = C.cam ? "Desligar câmera" : "Ligar câmera";
    $("#cFlip").hidden = !C.cam;
    if ($("#cScr")) { $("#cScr").classList.toggle("on", !!C.screen); $("#cScr").title = C.screen ? "Parar de compartilhar" : "Compartilhar a tela"; }
    const sa = $("#cSa"); sa.hidden = !(C.peerState.screen && C.peerState.screenAudio); sa.textContent = C.screenMuted ? "🔈" : "🔊";
    v.classList.toggle("has-video", !!main);
    status(C.status);
  }

  // ── chamada recebida ───────────────────────────────────────
  function ringTone(on) {
    // v6.22: toque escolhido no painel (/admin › Sons); sem ele, o bipe de antes
    if (window.VySound) { if (on) window.VySound.play("ringIn", { loop: true, force: true }); else window.VySound.stop("ringIn"); }
    if (!on) { if (C.ringTone) { clearInterval(C.ringTone.t); try { C.ringTone.ctx.close(); } catch (e) {} C.ringTone = null; } return; }
    if (C.ringTone) return;
    if (!window.VySound) try {
      const ctx = new (window.AudioContext || window.webkitAudioContext)();
      const beep = () => { const o = ctx.createOscillator(), g = ctx.createGain(); o.frequency.value = 660; g.gain.setValueAtTime(0.0001, ctx.currentTime);
        g.gain.exponentialRampToValueAtTime(0.15, ctx.currentTime + 0.02); g.gain.exponentialRampToValueAtTime(0.0001, ctx.currentTime + 0.6);
        o.connect(g).connect(ctx.destination); o.start(); o.stop(ctx.currentTime + 0.65); };
      beep(); C.ringTone = { ctx, t: setInterval(beep, 1800) };
    } catch (e) {}
    try { navigator.vibrate && navigator.vibrate([300, 200, 300]); } catch (e) {}
  }

  function onRing(conv, fromUser, fromName, ringing) {
    if (!ringing) { if (C.incoming && C.incoming.conv === conv) closeIncoming(); return; }
    if (active() || C.incoming) return;   // ocupado
    const dm = (A().S.dms || []).find(d => d.id === conv) || {};
    const box = document.createElement("div");
    box.className = "call-incoming";
    box.innerHTML = '<div class="ci-card">' + A().avatar(fromUser, fromName, dm.avatarUrl || "").replace('class="av', 'class="av ci-av') +
      '<b>' + esc(fromName) + '</b><span>está te ligando...</span><div class="ci-btns">' +
      '<button class="vbtn hang" data-ci="no" title="Recusar">📞</button><button class="vbtn ci-ok" data-ci="audio" title="Atender">🎙️</button><button class="vbtn ci-ok" data-ci="video" title="Atender com vídeo">📷</button></div></div>';
    document.body.appendChild(box);
    C.incoming = { conv, fromUser, fromName, box, avatar: dm.avatarUrl || "", timer: setTimeout(closeIncoming, 35000) };
    ringTone(true);
    if (window.VyNative && VyNative.isApp) VyNative.callDismiss(conv);   // v6.83: a página já toca — o aviso do Android para
    if (document.hidden && "Notification" in window && Notification.permission === "granted") { try { new Notification(fromName + " está te ligando", { body: "Abra o VYRON para atender." }); } catch (e) {} }
    box.querySelectorAll("[data-ci]").forEach(b => b.onclick = async () => {
      const inc = C.incoming; const kind = b.dataset.ci;
      closeIncoming(kind !== "no");
      if (!inc) return;
      if (kind === "no") {   // recusar: avisa quem ligou
        if (A().rt) A().rt.invoke("CallSignal", inc.conv, "bye", JSON.stringify({ sid: "" })).catch(() => {});
        return;
      }
      await open(inc.conv, { id: inc.fromUser, name: inc.fromName, avatar: inc.avatar }, kind === "video", false);
    });
  }
  function closeIncoming(answered) {
    ringTone(false);
    if (!C.incoming) return;
    if (answered !== true && window.VyNative && VyNative.isApp) VyNative.lockScreen(false);   // v6.83
    clearTimeout(C.incoming.timer); C.incoming.box.remove(); C.incoming = null;
  }

  window.addEventListener("beforeunload", () => { if (active()) hangup(true); });

  /** v6.83: Atender pelo aviso do Android (o app pode ter acabado de abrir). */
  async function answer(conv, peer, video) {
    if (active()) { if (C.conv === conv) expand(); return; }
    closeIncoming(true);
    await open(conv, peer, !!video, false);
  }
  /** v6.83: Recusar pelo aviso do Android com a página viva — avisa quem ligou. */
  function decline(conv) {
    if (C.incoming && C.incoming.conv === conv) closeIncoming();
    if (A().rt) A().rt.invoke("CallSignal", conv, "bye", JSON.stringify({ sid: "" })).catch(() => {});
  }

  window.VyCall = { start, hangup, onRing, onSignal, expand, answer, decline, get active() { return active(); }, get conv() { return C.conv; } };
})();
