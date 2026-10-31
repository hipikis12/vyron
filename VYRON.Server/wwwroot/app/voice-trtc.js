// VYRON web (v6.16) — salas no modo vídeo (Tencent / TRTC) pelo navegador.
// Antes a web só entrava nas salas do servidor próprio (LiveKit); quando a sala ia para o Tencent (câmera ou tela de alguém
// no app, sala cheia, "tudo no Tencent", servidor com Tencent próprio) aparecia "entre pelo app". Agora a web entra também.
//  • voz, câmera e tela pelo SDK Web do Tencent (TRTC v5, servido pelo próprio VYRON em /vendor/trtc.js);
//  • o som das telas vai como no app: por uma sala paralela no servidor de voz próprio (só quem assiste recebe);
//  • voice.js cuida da tela da sala; este arquivo só fala com o Tencent.
"use strict";
(function () {
  const STREAM_MAIN = "main", STREAM_SUB = "sub";

  function load() {
    if (window.TRTC) return Promise.resolve(window.TRTC);
    return new Promise((res, rej) => {
      const s = document.createElement("script"); s.src = "/vendor/trtc.js";
      s.onload = () => window.TRTC ? res(window.TRTC) : rej(new Error("A biblioteca de vídeo (Tencent) não carregou."));
      s.onerror = () => rej(new Error("A biblioteca de vídeo (Tencent) ainda não está neste servidor. Peça ao administrador para rodar a atualização do servidor de novo."));
      document.head.appendChild(s);
    });
  }

  /** Lugar escondido (mas "visível" para o navegador) onde o Tencent desenha os vídeos recebidos. */
  function parkBox() {
    let p = document.getElementById("vtrtcPark");
    if (!p) { p = document.createElement("div"); p.id = "vtrtcPark"; p.setAttribute("aria-hidden", "true"); p.className = "vtrtc-park"; document.body.appendChild(p); }
    return p;
  }

  /** Vídeo local (câmera/tela capturadas por nós): mesmo jeito do LiveKit — attach() cria um <video>. */
  function localTrack(mst) {
    return {
      mediaStreamTrack: mst,
      stop() { try { mst.stop(); } catch (e) {} },
      attach() { const v = document.createElement("video"); v.dataset.vy = "1"; v.srcObject = new MediaStream([mst]); v.autoplay = true; v.muted = true; v.playsInline = true; v.play().catch(() => {}); return v; },
      detach(el) { if (el && el.dataset && el.dataset.vy === "1" && el.srcObject && el.srcObject.getTracks().includes(mst)) el.srcObject = null; return el ? [el] : []; }
    };
  }

  /**
   * Vídeo recebido: o Tencent toca num quadro escondido; para a sala, um <video> com a mesma imagem (getVideoTrack).
   * Se o SDK não entregar a imagem, o próprio quadro do Tencent vai para a sala (e volta para o esconderijo a cada desenho).
   */
  function remoteTrack(trtc, userId, type, host) {
    const mst = () => { try { const t = trtc.getVideoTrack && trtc.getVideoTrack({ userId, streamType: type }); return t && t.readyState !== "ended" ? t : null; } catch (e) { return null; } };
    return {
      userId, type, host,
      get mediaStreamTrack() { return mst(); },
      attach() {
        const t = mst();
        if (t) { const v = document.createElement("video"); v.dataset.vy = "1"; v.srcObject = new MediaStream([t]); v.autoplay = true; v.muted = true; v.playsInline = true; v.play().catch(() => {}); return v; }
        host.classList.add("inline"); return host;
      },
      detach(el) {
        if (!el) return [];
        if (el === host) { host.classList.remove("inline"); parkBox().appendChild(host); }
        else if (el.dataset && el.dataset.vy === "1") { const t = mst(); if (!t || (el.srcObject && el.srcObject.getTracks().includes(t))) el.srcObject = null; }
        return [el];
      }
    };
  }

  /**
   * Uma sala do Tencent. hooks: users(), video(userId, type, on), audio(userId, on), volume(list), state(s, reconnecting),
   * kicked(reason), error(msg), autoplay(), screenStopped().
   */
  function create(TRTC, info, hooks) {
    const trtc = TRTC.create();
    const E = TRTC.EVENT;
    const S = {
      trtc, identity: info.userId,
      users: new Map(),          // userId → { audio, main, sub }
      hosts: new Map(),          // "userId|tipo" → quadro do Tencent
      playing: new Set(),        // "userId|tipo" que estamos recebendo
      vol: new Map(),            // userId → volume aplicado (0–100)
      micOn: false, cam: null, screen: null, left: false
    };
    const user = id => { let u = S.users.get(id); if (!u) { u = { audio: false, main: false, sub: false }; S.users.set(id, u); } return u; };
    const key = (id, t) => id + "|" + t;
    trtc.on(E.REMOTE_USER_ENTER, e => { user(e.userId); hooks.users(); });
    trtc.on(E.REMOTE_USER_EXIT, e => {
      const id = e.userId;
      for (const t of [STREAM_MAIN, STREAM_SUB]) { const k = key(id, t); S.playing.delete(k); const h = S.hosts.get(k); if (h) { h.remove(); S.hosts.delete(k); } }
      S.users.delete(id); S.vol.delete(id); hooks.users();
    });
    trtc.on(E.REMOTE_AUDIO_AVAILABLE, e => { user(e.userId).audio = true; S.vol.delete(e.userId); hooks.audio(e.userId, true); });
    trtc.on(E.REMOTE_AUDIO_UNAVAILABLE, e => { user(e.userId).audio = false; hooks.audio(e.userId, false); });
    trtc.on(E.REMOTE_VIDEO_AVAILABLE, e => { const t = e.streamType === STREAM_SUB ? "sub" : "main"; user(e.userId)[t] = true; hooks.video(e.userId, t, true); });
    trtc.on(E.REMOTE_VIDEO_UNAVAILABLE, e => {
      const t = e.streamType === STREAM_SUB ? "sub" : "main"; user(e.userId)[t] = false;
      S.playing.delete(key(e.userId, t));   // o SDK já parou de tocar sozinho
      hooks.video(e.userId, t, false);
    });
    trtc.on(E.AUDIO_VOLUME, e => hooks.volume((e.result || []).map(r => ({ id: r.userId === "" ? S.identity : r.userId, volume: r.volume || 0 }))));
    trtc.on(E.CONNECTION_STATE_CHANGED, e => hooks.state(e.state, !!e.isReconnecting));
    trtc.on(E.KICKED_OUT, e => { if (!S.left) hooks.kicked(e && e.reason); });
    trtc.on(E.AUTOPLAY_FAILED, e => hooks.autoplay(e));
    trtc.on(E.SCREEN_SHARE_STOPPED, () => hooks.screenStopped());
    // v6.20: estatísticas a cada 2 s (o que chega de cada tela que você assiste)
    if (E.STATISTICS) trtc.on(E.STATISTICS, e => { S.stats = e; S.statsAt = Date.now(); });
    trtc.on(E.ERROR, err => { if (!S.left) hooks.error(err && (err.message || err.code) ? String(err.message || err.code) : "erro do Tencent"); });

    S.enter = async function () {
      const p = { sdkAppId: info.sdkAppId, userId: info.userId, userSig: info.userSig, roomId: info.roomId, scene: TRTC.TYPE && TRTC.TYPE.SCENE_RTC || "rtc", autoReceiveAudio: true, autoReceiveVideo: false };
      if (info.privateMapKey) p.privateMapKey = info.privateMapKey;
      await trtc.enterRoom(p);
      try { trtc.enableAudioVolumeEvaluation(300); } catch (e) {}
    };
    /** Microfone: na primeira vez liga a captura; depois só tira/põe no mudo (o processamento continua pronto). */
    S.setMic = async function (on) {
      if (on && !S.micOn) {
        const opt = { profile: TRTC.TYPE && TRTC.TYPE.AUDIO_PROFILE_STANDARD || "standard" };
        // v7.0: o microfone já tratado pelo VYRON (IA de ruído, sensibilidade, volume, aperte para falar); sem ele, o do Tencent
        if (window.VyAudio && VyAudio.supported) { try { S.vyTrack = await VyAudio.acquire(); opt.audioTrack = S.vyTrack; } catch (e) { S.vyTrack = null; } }
        try { await trtc.startLocalAudio({ mute: false, option: opt }); }
        catch (e) {
          if (!S.vyTrack) throw e;
          VyAudio.release(S.vyTrack); S.vyTrack = null; delete opt.audioTrack;
          await trtc.startLocalAudio({ mute: false, option: opt });
        }
        S.micOn = true; S.micMuted = false; return;
      }
      if (!S.micOn) return;
      await trtc.updateLocalAudio({ mute: !on });
      S.micMuted = !on;
    };
    /** Volume de cada pessoa (0–100; 0 = não ouvir). Só chama o SDK quando muda. */
    S.setVolume = function (userId, v) {
      v = Math.max(0, Math.min(100, Math.round(v)));
      const prev = S.vol.get(userId);
      if (prev === v) return;
      S.vol.set(userId, v);
      // 0 = não tocar (o iPhone ignora o volume: por isso também o "mudo" do Tencent)
      try { if (v === 0) trtc.muteRemoteAudio(userId, true); else if (prev === 0 || prev === undefined) trtc.muteRemoteAudio(userId, false); } catch (e) {}
      try { trtc.setRemoteAudioVolume(userId, v); } catch (e) {}
    };
    /** Começa/para de receber um vídeo. Devolve o "track" para a sala desenhar (ou null). */
    S.watch = async function (userId, t, on, small) {
      const k = key(userId, t);
      if (!on) {
        if (!S.playing.delete(k)) return null;
        try { await trtc.stopRemoteVideo({ userId, streamType: t === "sub" ? STREAM_SUB : STREAM_MAIN }); } catch (e) {}
        return null;
      }
      let host = S.hosts.get(k);
      if (!host) { host = document.createElement("div"); host.className = "vtrtc"; S.hosts.set(k, host); parkBox().appendChild(host); }
      if (!S.playing.has(k)) {
        S.playing.add(k);
        try { await trtc.startRemoteVideo({ userId, streamType: t === "sub" ? STREAM_SUB : STREAM_MAIN, view: host, option: { fillMode: t === "sub" ? "contain" : "cover", small: !!small } }); }
        catch (e) { S.playing.delete(k); throw e; }
      }
      return remoteTrack(trtc, userId, t === "sub" ? STREAM_SUB : STREAM_MAIN, host);
    };
    S.isPlaying = (userId, t) => S.playing.has(key(userId, t));
    /** v6.20: o que está chegando da tela de alguém { w, h, fps, kbps, downLoss } (null = sem dado ainda). */
    S.recvStats = function (userId) {
      const st = S.stats; if (!st || Date.now() - (S.statsAt || 0) > 6000) return null;
      const r = (st.remoteStatistics || []).find(x => x.userId === userId); if (!r) return null;
      const v = (r.video || []).find(x => x.videoType === "sub" || x.streamType === "sub"); if (!v || !v.frameWidth) return null;
      return { w: v.frameWidth, h: v.frameHeight, fps: Math.round(v.frameRate || 0), kbps: v.bitrate || 0, downLoss: st.downLoss || 0 };
    };
    /** Câmera: a captura é nossa (dá para trocar frente/traseira); o Tencent só envia. */
    S.startCamera = async function (mst) {
      await trtc.startLocalVideo({ view: null, publish: true, option: { videoTrack: mst, profile: "720p" } });
      S.cam = localTrack(mst); return S.cam;
    };
    S.replaceCamera = async function (mst) {
      await trtc.updateLocalVideo({ option: { videoTrack: mst } });
      S.cam = localTrack(mst); return S.cam;
    };
    S.stopCamera = async function () {
      const c = S.cam; S.cam = null;
      try { await trtc.stopLocalVideo(); } catch (e) {}
      try { if (c) c.mediaStreamTrack.stop(); } catch (e) {}
    };
    /** Tela: a captura é nossa (mesmo diálogo de qualidade da web); vai como a "segunda imagem" (sub), igual ao app. */
    S.startScreen = async function (vt, q, game, audioTrack) {
      const QOS = TRTC.TYPE || {};
      const base = { videoTrack: vt, qosPreference: game ? (QOS.QOS_PREFERENCE_SMOOTH || "smooth") : (QOS.QOS_PREFERENCE_CLEAR || "clear") };
      if (audioTrack) base.audioTrack = audioTrack;   // sem a sala do som das telas: o som vai pelo Tencent
      try { await trtc.startScreenShare({ view: null, publish: true, option: Object.assign({ profile: { width: q.w, height: q.h, frameRate: q.fps, bitrate: q.kbps } }, base) }); }
      catch (e) {
        // versão do SDK que não aceita o perfil "livre": o perfil pronto mais perto
        await trtc.startScreenShare({ view: null, publish: true, option: Object.assign({ profile: q.h >= 1080 ? "1080p" : "720p" }, base) });
      }
      S.screen = localTrack(vt); return S.screen;
    };
    S.updateScreen = async function (q) {
      try { await trtc.updateScreenShare({ option: { profile: { width: q.w, height: q.h, frameRate: q.fps, bitrate: q.kbps } } }); } catch (e) {}
    };
    S.stopScreen = async function () {
      const s = S.screen; S.screen = null;
      try { await trtc.stopScreenShare(); } catch (e) {}
      try { if (s) s.mediaStreamTrack.stop(); } catch (e) {}
    };
    S.leave = async function () {
      if (S.left) return; S.left = true;
      try { if (S.cam) S.cam.mediaStreamTrack.stop(); if (S.screen) S.screen.mediaStreamTrack.stop(); } catch (e) {}
      try { await trtc.exitRoom(); } catch (e) {}
      try { await trtc.stopLocalAudio(); } catch (e) {}
      if (S.vyTrack && window.VyAudio) { VyAudio.release(S.vyTrack); S.vyTrack = null; }   // v7.0
      try { await trtc.stopLocalVideo(); } catch (e) {}
      try { trtc.destroy(); } catch (e) {}
      for (const h of S.hosts.values()) h.remove();
      S.hosts.clear(); S.playing.clear(); S.users.clear();
    };
    /** Antes de redesenhar a sala: os quadros do Tencent voltam para o esconderijo (não somem com o desenho). */
    S.park = function () { const p = parkBox(); for (const h of S.hosts.values()) if (h.parentNode !== p) { h.classList.remove("inline"); p.appendChild(h); } };
    return S;
  }

  /**
   * Sala paralela só com o som das telas (no servidor de voz próprio), igual à do app (screenaudio.html):
   * recebe só o som das telas que você assiste; manda o som da sua tela. hooks: changed().
   */
  async function screenAudio(LK, channelId, Api, hooks) {
    const info = await Api.get("/api/voice/channels/" + channelId + "/screen-audio");
    const room = new LK.Room({ adaptiveStream: false, dynacast: false, disconnectOnPageLeave: true, stopLocalTrackOnUnpublish: false });
    const SRC = LK.Track.Source.ScreenShareAudio, E = LK.RoomEvent;
    const A = { room, watching: new Set(), tracks: new Map(), pub: null, closed: false };
    const pubs = p => [...p.trackPublications.values()].filter(x => x.source === SRC);
    A.apply = id => { const p = room.remoteParticipants.get(id); if (p) for (const pub of pubs(p)) { try { pub.setSubscribed(A.watching.has(id)); } catch (e) {} } };
    room.on(E.TrackPublished, (pub, p) => { if (pub.source === SRC) A.apply(p.identity); })
      .on(E.TrackSubscribed, (track, pub, p) => {
        if (track.kind !== "audio" || pub.source !== SRC) return;
        const el = track.attach(); el.autoplay = true; document.body.appendChild(el);
        const old = A.tracks.get(p.identity); if (old && old.el !== el) old.el.remove();
        A.tracks.set(p.identity, { el, track }); hooks.changed();
      })
      .on(E.TrackUnsubscribed, (track, pub, p) => { if (pub.source !== SRC) return; try { track.detach().forEach(x => x.remove()); } catch (e) {} A.tracks.delete(p.identity); hooks.changed(); })
      .on(E.ParticipantDisconnected, p => { const t = A.tracks.get(p.identity); if (t) { t.el.remove(); A.tracks.delete(p.identity); hooks.changed(); } })
      .on(E.Disconnected, () => { if (!A.closed) hooks.lost && hooks.lost(); });
    await room.connect(info.url, info.token, { autoSubscribe: false });
    try { await room.startAudio(); } catch (e) {}
    A.watch = (id, on) => { if (on) A.watching.add(id); else A.watching.delete(id); A.apply(id); };
    A.publish = async mst => {
      A.pub = await room.localParticipant.publishTrack(mst, { source: SRC, name: "screen-audio", dtx: false, red: false, forceStereo: true, audioPreset: { maxBitrate: 128000 } });
      return A.pub;
    };
    A.unpublish = async () => { const p = A.pub; A.pub = null; try { if (p && p.track) await room.localParticipant.unpublishTrack(p.track, true); } catch (e) {} };
    A.close = async () => { A.closed = true; for (const t of A.tracks.values()) t.el.remove(); A.tracks.clear(); try { await room.disconnect(); } catch (e) {} };
    return A;
  }

  window.VyTrtc = { load, create, screenAudio };
})();
