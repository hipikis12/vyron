// VYRON web v7.39 — chamada em grupo (web e app Android).
// Uma chamada a dois vira em grupo quando alguém aperta ➕ e chama mais pessoas: a central de chamadas do servidor
// passa a chamada para uma sala privada numa VPS de voz (LiveKit) e quem atende entra direto nela.
// v7.44: no app Android a voz e a câmera vão pela voz NATIVA (o mesmo motor das salas: som estável com a tela desligada,
// fone Bluetooth, sem o navegador interno); a página só assiste escondida (vídeo) e desenha a tela. A chamada a dois com o
// app Android também passa por aqui (a central de chamadas manda para a sala quando o app atende/liga com voz nativa).
// Só entra quem foi chamado e atendeu (o servidor só dá o passe da sala para essas pessoas); a sala some quando a chamada acaba.
"use strict";
(function () {
  const { Api, esc } = window.Vy;
  const $ = (s, r) => (r || document).querySelector(s);
  const A = () => window.VyApp;
  const M = () => window.VyMedia;

  const G = {
    callId: "", room: null, members: [], max: 4, leaving: false, mini: false, retries: 0,
    audios: new Map(), cams: new Map(), screens: new Map(), speaking: new Set(), muted: false, camOn: false, screenOn: false, ent: null,
    nv: null, facing: "user", ringOut: false   // v7.44: voz nativa do app Android ({ identity }) • câmera da frente/traseira • "chamando"
  };
  const canNative = () => !!(window.VyNative && VyNative.isApp && VyNative.canNativeVoice && VyNative.nativeVoice.enabled);   // v7.52: painel + este celular
  const active = () => !!G.callId;
  const hubMsg = e => String((e && e.message) || e || "").replace(/^.*HubException:\s*/, "");
  function inv(name, ...args) { const rt = A().rt; return rt ? rt.invoke(name, ...args) : Promise.reject(new Error("Sem conexão com o servidor.")); }
  const uidOf = identity => { const m = /^u(\d+)_/.exec(identity || ""); return m ? +m[1] : 0; };
  const me = () => A().S.me;

  function loadLib() {
    if (window.LivekitClient) return Promise.resolve(window.LivekitClient);
    return new Promise((res, rej) => {
      const s = document.createElement("script"); s.src = "/vendor/livekit-client.umd.js";
      s.onload = () => window.LivekitClient ? res(window.LivekitClient) : rej(new Error("A biblioteca de voz não carregou."));
      s.onerror = () => rej(new Error("A biblioteca de voz não carregou."));
      document.head.appendChild(s);
    });
  }

  /** Entra na sala da chamada em grupo (atendeu, ou a chamada a dois virou grupo). */
  async function join(d, video) {
    if (!d || !d.callId) return;
    if (G.callId === d.callId && G.room) { onUpdate(d); return; }
    if (active()) await leave("trocou de chamada");
    if (window.VyVoice && window.VyVoice.channelId) { await window.VyVoice.leave(true); A().toast("Você saiu da sala de voz para a chamada."); }
    G.callId = d.callId; G.members = d.members || []; G.max = d.maxPeople || 4; G.leaving = false; G.mini = false;
    G.conv = d.conversationId || 0;
    if (window.VyNative && VyNative.calls && G.conv) VyNative.calls.state(G.conv, "active");   // v7.42
    G.muted = false; G.camOn = false; G.screenOn = false;
    buildUi(); status("Entrando na chamada em grupo...");
    M().keepAwake("groupcall", true, "📞 Chamada em grupo");
    try { await connect(!!video); }
    catch (e) { A().toast(hubMsg(e) || "Não foi possível entrar na chamada em grupo."); await leave("não conectou: " + hubMsg(e)); }
  }

  async function connect(video) {
    let pass = await inv(canNative() ? "CallRoomNative" : "CallRoom", G.callId);
    G.ent = pass.ent || { camera: true, screen: true };
    const LK = await loadLib();
    if (!active()) return;
    // v7.44: app Android — voz e câmera pelo app; se a voz nativa não conectar, segue pelo navegador interno (como antes)
    G.nv = null;
    if (pass.viewer && pass.viewer.token) {
      let ice = []; try { ice = (await Api.get("/api/rtc/ice")).iceServers || []; } catch (e) {}
      try {
        await VyNative.nativeVoice.start({ url: pass.url, token: pass.token, ice, mic: !G.muted });
        G.nv = { identity: pass.identity };
        if (video && G.ent.camera) { try { await VyNative.nativeVoice.camera(true, G.facing); G.camOn = true; } catch (e) {} }
        note("voz nativa do Android");
      } catch (e) {
        VyNative.nativeVoice.stop();
        note("voz nativa não conectou: " + ((e && e.message) || "erro") + " — usando o navegador interno");
        pass = await inv("CallRoom", G.callId);
      }
    }
    const room = G.room = new LK.Room({ adaptiveStream: false, dynacast: true, disconnectOnPageLeave: true,
      audioCaptureDefaults: { echoCancellation: true, noiseSuppression: true, autoGainControl: true },
      publishDefaults: { dtx: true, red: true, audioPreset: { maxBitrate: 40000 } } });
    const E = LK.RoomEvent, S = LK.Track.Source;
    room.on(E.ParticipantConnected, () => render())
      .on(E.ParticipantDisconnected, p => {
        const el = G.audios.get(p.identity); if (el) { el.remove(); G.audios.delete(p.identity); }
        G.cams.delete(p.identity); G.screens.delete(p.identity); render();
      })
      .on(E.TrackPublished, pub => { if (G.nv) { try { pub.setSubscribed(pub.kind === "video" && !G.noPageVideo); } catch (e) {} } })   // v7.44: a voz toca no app (v7.61: o vídeo, na tela nativa)
      .on(E.TrackSubscribed, (track, pub, p) => {
        if (G.nv && track.kind === "audio") { try { pub.setSubscribed(false); } catch (e) {} return; }
        if (track.kind === "video") { (pub.source === S.ScreenShare ? G.screens : G.cams).set(p.identity, track); render(); return; }
        if (track.kind !== "audio") return;
        const el = track.attach(); el.autoplay = true; el.dataset.gc = p.identity + ":" + pub.source;
        document.body.appendChild(el);
        if (window.VyAudio && VyAudio.applyOut) { try { VyAudio.applyOut(el, 1); } catch (e) {} }
        const key = p.identity + ":" + pub.source;
        const old = G.audios.get(key); if (old && old !== el) old.remove();
        G.audios.set(key, el);
      })
      .on(E.TrackUnsubscribed, (track, pub, p) => {
        if (track.kind === "video") { (pub.source === S.ScreenShare ? G.screens : G.cams).delete(p.identity); render(); return; }
        const key = p.identity + ":" + pub.source; const el = G.audios.get(key); if (el) { el.remove(); G.audios.delete(key); }
      })
      .on(E.TrackMuted, () => render()).on(E.TrackUnmuted, () => render())
      .on(E.LocalTrackPublished, () => render()).on(E.LocalTrackUnpublished, () => render())
      .on(E.ActiveSpeakersChanged, list => { G.speaking = new Set(list.map(p => p.identity)); paintSpeaking(); })
      .on(E.Reconnecting, () => { status("Conexão instável, reconectando..."); note("sala: reconectando"); })
      .on(E.Reconnected, () => { status(""); note("sala: reconectou"); render(); })
      .on(E.Disconnected, () => { if (!G.leaving && active()) dropped(); });
    await room.connect(pass.url, G.nv ? pass.viewer.token : pass.token, G.nv ? { autoSubscribe: false } : undefined);
    if (G.nv) for (const p of room.remoteParticipants.values()) for (const pub of p.trackPublications.values()) { try { pub.setSubscribed(pub.kind === "video"); } catch (e) {} }
    G.retries = 0;
    note("entrou na sala da chamada");
    if (!G.nv) {
      try { await room.localParticipant.setMicrophoneEnabled(!G.muted); }
      catch (e) { G.muted = true; A().toast("Sem acesso ao microfone: você entra só ouvindo."); }
      if (video && G.ent.camera) await setCam(true);
    }
    status(""); render();
    if (window.VyNative) VyNative.haptic("confirm");
  }

  /** a sala caiu (internet): tenta voltar sozinho algumas vezes */
  async function dropped() {
    note("sala: caiu");
    if (G.retries >= 3) { A().toast("📞 A chamada em grupo caiu e não foi possível voltar."); await leave("caiu (sem voltar)"); return; }
    G.retries++;
    status("A chamada caiu, voltando...");
    G.audios.forEach(el => el.remove()); G.audios.clear(); G.cams.clear(); G.screens.clear();
    if (G.nv) { VyNative.nativeVoice.stop(); G.nv = null; }
    try { if (G.room) await G.room.disconnect(); } catch (e) {}
    G.room = null;
    await new Promise(r => setTimeout(r, 2000 * G.retries));
    if (!active()) return;
    try { await connect(G.camOn); } catch (e) { dropped(); }
  }

  function note(what) { if (G.callId) inv("CallNote", G.callId, what).catch(() => {}); }

  async function leave(reason, ended) {
    if (!active()) return;
    const id = G.callId; G.leaving = true; G.callId = "";
    if (window.VyNative && VyNative.calls && G.conv) VyNative.calls.state(G.conv, "ended");
    if (!ended) inv("CallHangup", id, reason || "desligou").catch(() => {});
    try { if (G.room) await G.room.disconnect(); } catch (e) {}
    G.room = null;
    if (G.nv) { VyNative.nativeVoice.stop(); G.nv = null; }   // v7.44
    ringOut(false);
    G.audios.forEach(el => el.remove()); G.audios.clear(); G.cams.clear(); G.screens.clear(); G.speaking.clear();
    M().keepAwake("groupcall", false);
    if (window.VyNative && VyNative.isApp) VyNative.lockScreen(false);
    const v = $("#gcView"); if (v) v.remove();
    if (window.VyNative) VyNative.haptic("reject");
  }

  // ── mídia local ─────────────────────────────────────────────
  async function setMic(on) {
    if (G.nv) { try { await VyNative.nativeVoice.mic(on); G.muted = !on; } catch (e) { A().toast("Sem acesso ao microfone."); } render(); return; }   // v7.44
    if (!G.room) return;
    try { await G.room.localParticipant.setMicrophoneEnabled(on); G.muted = !on; } catch (e) { A().toast("Sem acesso ao microfone."); }
    render();
  }
  async function setCam(on) {
    if (on && G.ent && !G.ent.camera) { A().toast("Câmera não liberada no seu plano."); return; }
    if (G.nv) { try { await VyNative.nativeVoice.camera(on, G.facing); G.camOn = on; } catch (e) { A().toast((e && e.message) || "A câmera não abriu."); G.camOn = false; } render(); return; }   // v7.44
    if (!G.room) return;
    // v7.54: câmera no máximo do aparelho (antes 640×480 fixo) e envio pelo tamanho que abriu, com 3 camadas (simulcast)
    const lp = G.room.localParticipant;
    try {
      if (!on) {
        for (const pub of [...lp.videoTrackPublications.values()]) if (pub.source === "camera" && pub.track) await lp.unpublishTrack(pub.track, true);
        G.camOn = false;
      } else {
        const mst = await M().openCamera({ facingMode: G.facing });
        const LK = window.LivekitClient;
        await lp.publishTrack(mst, { source: LK.Track.Source.Camera, name: "camera", simulcast: true,
          videoEncoding: { maxBitrate: M().cameraKbps(mst) * 1000, maxFramerate: 30 },
          videoSimulcastLayers: [LK.VideoPresets.h180, LK.VideoPresets.h360] });
        G.camOn = true;
        try { const st = mst.getSettings(); note("câmera: " + st.width + "×" + st.height + " " + Math.round(st.frameRate || 0) + " qps, até " + M().cameraKbps(mst) + " kbps"); } catch (e) {}
      }
    } catch (e) { A().toast(e.name === "NotAllowedError" ? "Sem permissão para usar a câmera." : (e.message || "A câmera não abriu.")); G.camOn = false; }
    render();
  }
  async function flipCam() {
    if (G.nv) { G.facing = G.facing === "environment" ? "user" : "environment"; VyNative.nativeVoice.switchCamera(G.facing); return; }   // v7.44
    G.facing = G.facing === "environment" ? "user" : "environment";
    const pub = G.room && [...G.room.localParticipant.videoTrackPublications.values()].find(p => p.source === "camera");
    const t = pub && pub.track; if (!t || !t.restartTrack) return;
    const prof = M().cameraProfile();
    try { await t.restartTrack({ facingMode: G.facing, resolution: { width: prof.width, height: prof.height, frameRate: 30 } }); render(); return; } catch (e) {}
    const cur = (t.mediaStreamTrack.getSettings && t.mediaStreamTrack.getSettings().facingMode) || "user";
    try { await t.restartTrack({ facingMode: cur === "environment" ? "user" : "environment" }); } catch (e) { A().toast("Não foi possível trocar a câmera."); }
    render();
  }
  async function setScreen(on) {
    if (!G.room) return;
    if (on && G.ent && !G.ent.screen) { A().toast("Compartilhar a tela não está liberado no seu plano."); return; }
    try { await G.room.localParticipant.setScreenShareEnabled(on, { audio: true, resolution: { width: 1920, height: 1080, frameRate: 30 } }); G.screenOn = on; }
    catch (e) { if (e.name !== "NotAllowedError") A().toast("Não foi possível compartilhar a tela: " + e.message); G.screenOn = false; }
    render();
  }

  // ── tela ────────────────────────────────────────────────────
  function status(t) { G.status = t; const el = $("#gcStatus"); if (el) el.textContent = t || ""; }

  function buildUi() {
    const old = $("#gcView"); if (old) old.remove();
    const v = document.createElement("div");
    v.id = "gcView"; v.className = "call-view gc-view";
    const touch = M().touch();
    v.innerHTML =
      '<div class="c-top"><button class="c-ib" id="gcMin" title="Minimizar (continua na chamada)">⌄</button><div class="c-who"><b id="gcTitle">📞 Chamada</b><span id="gcStatus"></span></div><span class="gc-count" id="gcCount"></span></div>' +
      '<div class="gc-grid" id="gcGrid"></div>' +
      '<div class="c-bar">' +
      '<button class="vbtn" id="gcMic" title="Silenciar">🎙️</button>' +
      '<button class="vbtn" id="gcCam" title="Câmera">📷</button>' +
      '<button class="vbtn" id="gcFlip" title="Trocar câmera" hidden>🔄</button>' +
      (window.VyNative && VyNative.canAudioRoute ? '<button class="vbtn" id="gcOut" title="Saída do som">🔈</button>' : "") +
      (navigator.mediaDevices && navigator.mediaDevices.getDisplayMedia && !touch ? '<button class="vbtn" id="gcScr" title="Compartilhar a tela">🖥️</button>' : "") +
      '<button class="vbtn" id="gcAdd" title="Adicionar pessoa">➕</button>' +
      '<button class="vbtn hang" id="gcHang" title="Sair da chamada">📞</button></div>';
    document.body.appendChild(v);
    $("#gcMic").onclick = () => setMic(G.muted);
    $("#gcCam").onclick = () => setCam(!G.camOn);
    $("#gcFlip").onclick = flipCam;
    if ($("#gcOut")) $("#gcOut").onclick = () => M().audioOutDialog();
    if ($("#gcScr")) $("#gcScr").onclick = () => setScreen(!G.screenOn);
    $("#gcAdd").onclick = () => pickPeople(G.callId, G.members.map(m => m.userId));
    $("#gcHang").onclick = () => leave("botão sair");
    $("#gcMin").onclick = e => { e.stopPropagation(); G.mini = true; render(); };
    v.addEventListener("click", e => { if (G.mini && !e.target.closest("button")) { G.mini = false; render(); } });
  }

  function trackOf(map, identity) { return map.get(identity) || null; }

  function ringOut(on) {
    if (on === G.ringOut || !window.VySound) return;
    G.ringOut = on;
    if (on) VySound.play("ringOut", { loop: true, force: true }); else VySound.stop("ringOut");
  }

  function render() {
    const v = $("#gcView"); if (!v) return;
    const others = G.members.filter(m => m.userId !== me().id && (m.state === "joined" || m.state === "ringing"));
    const t = $("#gcTitle"); if (t) t.textContent = G.members.length > 2 ? "📞 Chamada em grupo" : "📞 " + (others[0] ? others[0].name : "Chamada");
    v.classList.toggle("mini", G.mini);
    const grid = $("#gcGrid");
    const room = G.room;
    const people = new Map();   // userId → { name, avatar, state, identity }
    for (const m of G.members) if (m.state === "joined" || m.state === "ringing") people.set(m.userId, { name: m.name, avatar: m.avatar, state: m.state, identity: "" });
    if (room) {
      for (const p of room.remoteParticipants.values()) {
        const id = uidOf(p.identity); const cur = people.get(id) || { name: p.name || "Alguém", avatar: "", state: "joined" };
        cur.identity = p.identity; cur.state = "joined"; cur.live = true; cur.micOff = !p.isMicrophoneEnabled; people.set(id, cur);
      }
      const lp = room.localParticipant;
      const mine = people.get(me().id) || { name: me().displayName || me().username, avatar: me().avatarUrl, state: "joined" };
      if (!G.nv) mine.identity = lp.identity;   // v7.44: com a voz nativa, "você" é o participante do app (a página só assiste)
      mine.self = true; mine.live = true; mine.micOff = G.muted; people.set(me().id, mine);
      // ninguém além de você na sala e alguém sendo chamado: toca "chamando"
      ringOut(room.remoteParticipants.size - (G.nv ? 1 : 0) <= 0 && G.members.some(m => m.state === "ringing"));
    }
    const list = [...people.entries()].filter(([, x]) => x.state === "joined" || x.state === "ringing");
    $("#gcCount").textContent = list.filter(([, x]) => x.state === "joined").length + " / " + G.max;
    // reaproveita os quadros (o vídeo não pisca a cada atualização)
    const keep = new Set();
    for (const [uid, x] of list) {
      const key = "gc" + uid; keep.add(key);
      let tile = grid.querySelector('[data-k="' + key + '"]');
      if (!tile) { tile = document.createElement("div"); tile.className = "gc-tile"; tile.dataset.k = key; tile.innerHTML = '<video autoplay playsinline muted></video><div class="gc-av"></div><div class="gc-name"></div>'; grid.appendChild(tile); }
      tile.dataset.identity = x.identity || "";
      let vt = null;
      if (x.self && room && !G.nv) {
        const pubs = [...room.localParticipant.videoTrackPublications.values()];
        const sp = pubs.find(p => p.source === "screen_share" && p.track), cp = pubs.find(p => p.source === "camera" && p.track && !p.isMuted);
        vt = (sp || cp) ? (sp || cp).track : null;
        tile.classList.toggle("mirror", !!cp && !sp);
      } else if (x.identity) { vt = trackOf(G.screens, x.identity) || trackOf(G.cams, x.identity); tile.classList.remove("mirror"); }
      const vid = tile.querySelector("video");
      if (vt) { if (vid._t !== vt) { vid._t = vt; vt.attach(vid); } vid.style.display = ""; }
      else { if (vid._t) { try { vid._t.detach(vid); } catch (e) {} vid._t = null; } vid.style.display = "none"; }
      tile.classList.toggle("has-video", !!vt);
      tile.classList.toggle("is-screen", !!(x.identity && trackOf(G.screens, x.identity)));
      const av = tile.querySelector(".gc-av");
      if (av.dataset.uid !== String(uid)) { av.dataset.uid = String(uid); av.innerHTML = A().avatar(uid, x.name, x.avatar || ""); }
      tile.querySelector(".gc-name").textContent = (x.self ? "Você" : x.name) + (x.state === "ringing" ? " · chamando..." : x.micOff ? " 🔇" : "");
      tile.classList.toggle("ringing", x.state === "ringing");
    }
    grid.querySelectorAll(".gc-tile").forEach(t => { if (!keep.has(t.dataset.k)) t.remove(); });
    grid.dataset.n = String(Math.min(list.length, 9));
    $("#gcMic").classList.toggle("off", G.muted); $("#gcMic").textContent = G.muted ? "🔇" : "🎙️";
    $("#gcCam").classList.toggle("on", G.camOn);
    $("#gcFlip").hidden = !(G.camOn && M().touch());
    if ($("#gcScr")) $("#gcScr").classList.toggle("on", G.screenOn);
    paintSpeaking();
    status(G.status);
  }

  function paintSpeaking() {
    document.querySelectorAll("#gcGrid .gc-tile").forEach(t => t.classList.toggle("speaking", !!t.dataset.identity && G.speaking.has(t.dataset.identity)));
  }

  // ── avisos da central de chamadas ───────────────────────────
  function onUpdate(d) {
    if (!d || d.callId !== G.callId) return;
    G.members = d.members || G.members; G.max = d.maxPeople || G.max;
    render();
  }
  function onEnded(e) {
    if (!e || e.callId !== G.callId || /-here$/.test(e.reason)) return;
    A().toast(e.reason === "offline" ? "📞 A chamada em grupo caiu." : "📞 A chamada em grupo acabou.", true);
    leave("", true);
  }

  // ── ➕ chamar mais pessoas ──────────────────────────────────
  async function pickPeople(callId, exclude) {
    if (!callId) return;
    let friends;
    try { friends = await Api.get("/api/social/friends"); } catch (e) { A().toast(e.message); return; }
    const skip = new Set(exclude || []);
    const list = friends.filter(f => !skip.has(f.id));
    const body = list.length
      ? '<p class="muted small" style="margin:0 0 10px">Só amigos podem ser chamados. Com 3 pessoas ou mais a chamada passa para a sala de voz do VYRON.</p><div class="gc-pick">' +
        list.map(f => '<label class="gc-pick-row"><input type="checkbox" value="' + f.id + '">' + A().avatar(f.id, f.displayName, f.avatarUrl || "") + "<span>" + esc(f.displayName) +
          (f.status && f.status !== "Offline" ? ' <small class="muted">· online</small>' : "") + "</span></label>").join("") + '</div><p class="error-text"></p>'
      : '<p class="muted">Todos os seus amigos já estão na chamada (ou você ainda não tem amigos no VYRON).</p>';
    const back = A().modal("➕ Adicionar à chamada", body, list.length ? [{ text: "Cancelar", cls: "link" }, { text: "Chamar", cls: "primary", onClick: async b => {
      const ids = [...b.querySelectorAll("input[type=checkbox]:checked")].map(x => +x.value);
      if (!ids.length) throw new Error("Escolha pelo menos uma pessoa.");
      let r; try { r = await inv("CallInvite", callId, ids); } catch (e) { throw new Error(hubMsg(e)); }
      if (r.added && r.added.length) A().toast("📞 Chamando " + r.added.join(", ") + "...", true);
      if (r.skipped && r.skipped.length) A().toast("Não chamados: " + r.skipped.join(", "));
    } }] : []);
    back.style.zIndex = "120";
  }

  // v7.44: a voz nativa caiu (internet, Android fechou a sala) → volta sozinha como a sala do navegador
  if (canNative() && VyNative.nativeVoice.on) VyNative.nativeVoice.on(d => {
    if (!G.nv || !active() || G.leaving) return;
    if (d.state === "reconnecting") { status("Conexão instável, reconectando..."); return; }
    if (d.state === "connected") { status(""); return; }
    if (d.state === "disconnected") dropped();
  });
  /** v7.44: atendeu uma ligação do chip — silencia o microfone */
  function mute() { if (active() && !G.muted) { setMic(false); A().toast("🔇 Microfone silenciado: você atendeu outra ligação."); } }

  // ── v7.61: telas nativas do Android ──
  function nativeState() {
    if (!G.callId) return null;
    const room = G.room, my = me(), people = new Map();
    for (const m of G.members) if (m.state === "joined" || m.state === "ringing") people.set(m.userId, { name: m.name, avatar: m.avatar || "", state: m.state, identity: "" });
    if (room) {
      for (const p of room.remoteParticipants.values()) {
        const id = uidOf(p.identity); if (G.nv && p.identity === G.nv.identity) continue;
        const cur = people.get(id) || { name: p.name || "Alguém", avatar: "", state: "joined" };
        cur.identity = p.identity; cur.state = "joined"; cur.micOff = !p.isMicrophoneEnabled; people.set(id, cur);
      }
    }
    const mine = people.get(my.id) || { name: my.displayName || my.username, avatar: my.avatarUrl, state: "joined" };
    mine.identity = G.nv ? G.nv.identity : room ? room.localParticipant.identity : ""; mine.self = true; mine.micOff = G.muted; people.set(my.id, mine);
    const others = [...people.entries()].filter(([uid]) => uid !== my.id);
    return { kind: "call", group: G.members.length > 2, callId: G.callId, title: G.members.length > 2 ? "Chamada em grupo" : (others[0] ? others[0][1].name : "Chamada"),
      sub: G.members.length > 2 ? others.length + 1 + " pessoas" : "", status: G.status || (others.some(([, x]) => x.state === "ringing") && others.every(([, x]) => x.state !== "joined") ? "Chamando…" : ""),
      connecting: !room, muted: !!G.muted, deaf: false, cam: !!G.camOn, camOk: true, canFlip: !!G.camOn && M().touch(), native: !!G.nv, me: mine.identity,
      people: [...people.entries()].map(([uid, x]) => ({ id: x.identity || "u" + uid, uid, name: x.self ? (my.displayName || my.username) : x.name, avatar: x.avatar || "", muted: !!x.micOff,
        speaking: !!x.identity && G.speaking.has(x.identity), cam: x.self ? !!G.camOn : !!(x.identity && G.cams.get(x.identity)), screen: !!(x.identity && G.screens.get(x.identity)),
        me: !!x.self, ringing: x.state === "ringing" })) };
  }
  function pageVideo(on) {
    G.noPageVideo = !on;
    if (!G.room || !G.nv) return;
    for (const p of G.room.remoteParticipants.values()) for (const pub of p.trackPublications.values()) if (pub.kind === "video") { try { pub.setSubscribed(on); } catch (e) {} }
  }
  function nativeCmd(a) {
    const click = id => { const b = $(id); if (b) b.click(); };
    if (a === "mute") return click("#gcMic");
    if (a === "cam") return click("#gcCam");
    if (a === "flip") return flipCam();
    if (a === "leave") return leave("botão sair (tela nativa)");
    if (a === "pageVideoOff") return pageVideo(false);
    if (a === "pageVideoOn") return pageVideo(true);
    if (a === "web") { G.mini = false; render(); }
  }

  window.VyGroupCall = { nativeState, nativeCmd, join, leave, onUpdate, onEnded, pickPeople, mute, get active() { return active(); }, get callId() { return G.callId; } };
})();
