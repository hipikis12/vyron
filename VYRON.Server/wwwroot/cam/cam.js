// VYRON v6.30 — câmera do celular para o app no PC (Estúdio; v6.31: também salas de voz e chamadas).
// O QR Code traz /cam/#id.chave: a chave fica depois do "#" (não vai para o servidor no endereço) e segue só no
// cabeçalho X-Cam-Key. O servidor só repassa a oferta e a resposta do WebRTC; a imagem vai direto para o PC.
"use strict";
(function () {
  const VERSION = "6.35.0-web";
  const $ = id => document.getElementById(id);
  const prev = $("prev");

  // pega o código do QR e tira do endereço (não fica à mostra numa captura de tela)
  let pair = null;
  const fromHash = /^#([A-Za-z0-9_-]{6,20})\.([A-Za-z0-9_-]{20,64})$/.exec(location.hash || "");
  if (fromHash) {
    pair = { id: fromHash[1], key: fromHash[2] };
    try { sessionStorage.setItem("vyron-cam", JSON.stringify(pair)); } catch (e) {}
    try { history.replaceState(null, "", location.pathname); } catch (e) {}
  } else {
    try { pair = JSON.parse(sessionStorage.getItem("vyron-cam") || "null"); } catch (e) { pair = null; }
  }

  let stream = null, track = null, pc = null, dc = null, sender = null, facing = "environment", torchOn = false;
  let quality = "720", stopped = false, seq = 0, ice = null, wake = null, retryT = 0, discT = 0, gen = 0;

  function setState(text, kind) {
    $("state").textContent = text;
    $("badge").className = kind || "";
  }
  function fail(text) { setState(text, "err"); }

  if (!pair) {
    $("introMsg").textContent = "Abra esta página pelo QR Code do VYRON no PC: no Estúdio (Câmera → Câmera do celular) ou, numa chamada, no botão do celular ao lado de Desconectar.";
    $("go").classList.add("hide");
    setState("Sem código", "err");
    return;
  }
  if (!navigator.mediaDevices || !window.RTCPeerConnection) {
    $("introMsg").textContent = "Este navegador não consegue mandar a câmera. Abra no Safari (iPhone) ou no Chrome (Android).";
    $("go").classList.add("hide");
    return;
  }

  async function api(method, path, body) {
    const headers = { "X-Cam-Key": pair.key, "X-Vyron-Version": VERSION };
    if (body) headers["Content-Type"] = "application/json";
    const r = await fetch("/api/cam/pairs/" + encodeURIComponent(pair.id) + path, { method, headers, body: body ? JSON.stringify(body) : undefined, cache: "no-store", credentials: "omit" });
    if (r.status === 404) { const e = new Error("expired"); e.expired = true; throw e; }
    return r;
  }

  function deviceName() {
    const ua = navigator.userAgent || "";
    if (/iPhone/.test(ua)) return "iPhone";
    if (/iPad/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1)) return "iPad";
    if (/Android/.test(ua)) return "Android";
    return "Celular";
  }

  function constraints() {
    const h = quality === "1080" ? 1080 : 720, w = quality === "1080" ? 1920 : 1280;
    return { video: { facingMode: { ideal: facing }, width: { ideal: w }, height: { ideal: h }, frameRate: { ideal: 30, max: 30 } }, audio: false };
  }

  async function openCamera() {
    const s = await navigator.mediaDevices.getUserMedia(constraints());
    const t = s.getVideoTracks()[0];
    try { t.contentHint = "motion"; } catch (e) {}
    const old = stream;
    stream = s; track = t; torchOn = false;
    prev.srcObject = s; prev.play().catch(() => {});
    const set = t.getSettings ? t.getSettings() : {};
    if (set.facingMode) facing = set.facingMode === "user" ? "user" : "environment";
    prev.classList.toggle("mirror", facing === "user");
    const caps = t.getCapabilities ? t.getCapabilities() : {};
    $("torch").classList.toggle("hide", !caps.torch);
    t.onended = () => { if (!stopped && track === t) setTimeout(reopen, 500); };
    if (sender) { try { await sender.replaceTrack(t); } catch (e) {} }
    if (old) old.getTracks().forEach(x => x.stop());
    tell();
  }
  async function reopen() {
    if (stopped) return;
    try { await openCamera(); } catch (e) { fail("A câmera parou: " + (e.message || e.name)); }
  }

  function tell() {
    if (dc && dc.readyState === "open") {
      const caps = track && track.getCapabilities ? track.getCapabilities() : {};
      const set = track && track.getSettings ? track.getSettings() : {};
      try { dc.send(JSON.stringify({ facing, torch: !!caps.torch, torchOn, w: set.width || 0, h: set.height || 0, device: deviceName() })); } catch (e) {}
    }
  }

  async function wakeLock() {
    try { if ("wakeLock" in navigator && !wake) { wake = await navigator.wakeLock.request("screen"); wake.addEventListener("release", () => { wake = null; }); } } catch (e) {}
  }

  function waitIce(p) {
    if (p.iceGatheringState === "complete") return Promise.resolve();
    return new Promise(res => {
      const t = setTimeout(res, 3500);
      p.addEventListener("icegatheringstatechange", () => { if (p.iceGatheringState === "complete") { clearTimeout(t); res(); } });
    });
  }

  async function setBitrate() {
    if (!sender) return;
    try {
      const p = sender.getParameters();
      if (!p.encodings || !p.encodings.length) p.encodings = [{}];
      p.encodings[0].maxBitrate = quality === "1080" ? 6000000 : 3500000;
      p.encodings[0].maxFramerate = 30;
      p.degradationPreference = "maintain-framerate";
      await sender.setParameters(p);
    } catch (e) {}
  }

  async function connect() {
    if (stopped) return;
    const my = ++gen;
    clearTimeout(retryT); clearTimeout(discT);
    if (pc) { try { pc.close(); } catch (e) {} pc = null; dc = null; sender = null; }
    setState("Conectando ao PC…", "wait");
    try {
      if (!ice) { const r = await api("GET", "/ice"); ice = (await r.json()).iceServers || []; }
      const p = new RTCPeerConnection({ iceServers: ice, bundlePolicy: "max-bundle" });
      pc = p;
      sender = p.addTrack(track, stream);
      dc = p.createDataChannel("ctl");
      dc.onopen = tell;
      dc.onmessage = e => { let m = {}; try { m = JSON.parse(e.data); } catch (err) {} command(m); };
      p.onconnectionstatechange = () => {
        if (my !== gen) return;
        const s = p.connectionState;
        if (s === "connected") { clearTimeout(discT); setState("Conectado ao PC", "on"); setBitrate(); }
        else if (s === "failed") { setState("A conexão caiu. Tentando de novo…", "wait"); retryT = setTimeout(connect, 1500); }
        else if (s === "disconnected") { setState("Sinal fraco…", "wait"); clearTimeout(discT); discT = setTimeout(() => { if (my === gen && p.connectionState !== "connected") connect(); }, 6000); }
      };
      await p.setLocalDescription(await p.createOffer());
      await waitIce(p);
      if (my !== gen) return;
      const r = await api("POST", "/offer", { sdp: p.localDescription.sdp, device: deviceName() });
      if (!r.ok) throw new Error("HTTP " + r.status);
      seq = (await r.json()).seq;
      setState("Esperando o PC aceitar…", "wait");
      const until = Date.now() + 120000;
      while (my === gen && Date.now() < until) {
        await new Promise(res => setTimeout(res, 1000));
        if (my !== gen) return;
        const a = await api("GET", "/answer?seq=" + seq);
        if (a.status === 409) return;   // outra tentativa assumiu
        if (a.status === 200) { const j = await a.json(); await p.setRemoteDescription({ type: "answer", sdp: j.sdp }); return; }
      }
      if (my === gen) { setState("O VYRON no PC não respondeu. Ele está aberto?", "err"); retryT = setTimeout(connect, 5000); }
    } catch (e) {
      if (my !== gen) return;
      if (e.expired) { fail("Este código venceu. Gere outro QR Code no VYRON."); stopAll(true); return; }
      setState("Sem conexão. Tentando de novo…", "wait");
      retryT = setTimeout(connect, 4000);
    }
  }

  async function command(m) {
    if (m.cmd === "flip") flip();
    else if (m.cmd === "torch") torch(!!m.on);
    else if (m.cmd === "quality" && (m.q === "720" || m.q === "1080")) { $("quality").value = m.q; setQuality(m.q); }
    else if (m.cmd === "bye") { stopAll(false); setState("O PC desligou a câmera do celular", ""); }
  }

  async function flip() {
    facing = facing === "user" ? "environment" : "user";
    try { await openCamera(); } catch (e) { facing = facing === "user" ? "environment" : "user"; fail("Não deu para trocar de câmera."); }
  }
  async function torch(on) {
    if (!track) return;
    try { await track.applyConstraints({ advanced: [{ torch: on }] }); torchOn = on; } catch (e) { torchOn = false; }
    $("torch").textContent = torchOn ? "🔦 Apagar" : "🔦 Lanterna";
    tell();
  }
  async function setQuality(q) {
    quality = q;
    try { await openCamera(); await setBitrate(); } catch (e) {}
  }

  function stopAll(expired) {
    stopped = true; gen++;
    clearTimeout(retryT); clearTimeout(discT);
    if (pc) { try { pc.close(); } catch (e) {} pc = null; }
    if (stream) stream.getTracks().forEach(t => t.stop());
    stream = null; track = null; prev.srcObject = null;
    if (wake) { try { wake.release(); } catch (e) {} wake = null; }
    $("bar").classList.add("hide");
    $("intro").classList.remove("hide");
    $("go").textContent = "Ligar de novo";
    $("go").classList.toggle("hide", !!expired);
    if (expired) { try { sessionStorage.removeItem("vyron-cam"); } catch (e) {} $("introMsg").textContent = "Este código venceu. No VYRON, clique em \"Novo QR Code\" para gerar outro."; }
  }

  $("go").onclick = async () => {
    $("go").disabled = true;
    try {
      stopped = false;
      await openCamera();
      $("intro").classList.add("hide");
      $("bar").classList.remove("hide");
      wakeLock();
      connect();
    } catch (e) {
      $("introMsg").textContent = e && e.name === "NotAllowedError"
        ? "O navegador não deixou usar a câmera. Libere a câmera para este site nas configurações e toque em Ligar de novo."
        : "A câmera não abriu: " + ((e && e.message) || e);
    } finally { $("go").disabled = false; }
  };
  $("flip").onclick = flip;
  $("torch").onclick = () => torch(!torchOn);
  $("quality").onchange = e => setQuality(e.target.value);
  $("stop").onclick = () => { stopAll(false); setState("Parado", ""); };

  // voltou para a página (iPhone para a câmera quando a tela apaga ou troca de app)
  document.addEventListener("visibilitychange", () => {
    if (document.visibilityState !== "visible" || stopped || !stream) return;
    wakeLock();
    if (!track || track.readyState === "ended") reopen();
    if (pc && (pc.connectionState === "failed" || pc.connectionState === "closed")) connect();
  });
  window.addEventListener("pagehide", () => { if (stream) stream.getTracks().forEach(t => t.stop()); });
  setState("Toque em Ligar a câmera", "wait");
})();
