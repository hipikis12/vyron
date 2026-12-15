// VYRON web (v5.9) — salas de voz pelo navegador (no servidor de voz próprio do VYRON / LiveKit).
// v5.10: com "tudo no servidor próprio" no painel de administração, câmera e transmissão de tela funcionam aqui também
// (cada um clica em "Assistir" para ver uma tela). No modo automático, câmera/tela levam a sala para o Tencent (só no app).
"use strict";
(function () {
  const { Api, esc } = window.Vy;
  const MY_VER = (document.currentScript && (String(document.currentScript.src).split("?v=")[1] || "")) || "";   // v6.18: mesma versão para o módulo do Tencent
  const $ = (s, r) => (r || document).querySelector(s);
  const A = () => window.VyApp;
  const V = { inq: new Map(), inPrev: new Map(), recvAdj: new Map(), channel: null, serverId: 0, room: null, LK: null, muted: false, deaf: false, joining: false, leaving: false, speaking: new Set(), audios: new Map(), volumes: new Map(), viewing: false,
    video: false, camPub: null, screenPub: null, screenAudioPub: null, cams: new Map(), screens: new Map(), screenAudios: new Map(), watching: new Set(), focus: null, framed: new Set(), solo: false, screenStarting: false,   // v5.10 • v7.03: telas que já mostraram imagem, tela cheia de quem assiste, preparando a sua
    screenVol: new Map(), quality: "720p30", shareAudio: true, viewers: new Map(),   // v5.11 (v7.38: quem assiste cada tela)
    facing: "user", fill: false, camCount: 0,   // v6.8: câmera da frente/traseira, vídeo preenchendo a tela
    mode: "text", screenPaused: false };         // v6.9: tipo da transmissão (texto nítido / jogo fluido) e sua tela sem imagem nova
  const QUALITIES = [   // v5.11: igual às opções do app • v6.20: tetos de envio maiores (o navegador baixa sozinho se a internet não aguentar)
    { id: "540p30", label: "540p • 30 fps", hint: "internet fraca", w: 960, h: 540, fps: 30, kbps: 1500 },
    { id: "720p30", label: "720p • 30 fps", hint: "padrão", w: 1280, h: 720, fps: 30, kbps: 3500 },
    { id: "1080p15", label: "1080p • 15 fps", hint: "texto e código nítidos", w: 1920, h: 1080, fps: 15, kbps: 4000 },
    { id: "1080p30", label: "1080p • 30 fps", hint: "jogos e vídeos (internet boa)", w: 1920, h: 1080, fps: 30, kbps: 7000 },
    { id: "720p60", label: "720p • 60 fps", hint: "jogos rápidos bem fluidos", w: 1280, h: 720, fps: 60, kbps: 6000 },          // v6.9: 60 fps (Premium)
    { id: "1080p60", label: "1080p • 60 fps", hint: "jogos em Full HD bem fluidos (internet muito boa)", w: 1920, h: 1080, fps: 60, kbps: 11000 }];
  // v6.79: na web a qualidade é automática (a escolhida antes não vale mais)
  try { const p = JSON.parse(localStorage.getItem("vyron.screenPrefs") || "{}"); if (p.shareAudio === false) V.shareAudio = false; if (p.mode === "game") V.mode = "game";
        const sv = JSON.parse(localStorage.getItem("vyron.screenVol") || "{}"); for (const k in sv) V.screenVol.set(k, sv[k]); } catch (e) {}
  function savePrefs() { try { localStorage.setItem("vyron.screenPrefs", JSON.stringify({ shareAudio: V.shareAudio, mode: V.mode })); localStorage.setItem("vyron.screenVol", JSON.stringify(Object.fromEntries(V.screenVol))); } catch (e) {} }
  const qOf = id => QUALITIES.find(q => q.id === id) || QUALITIES[1];
  /** v6.10: acima do que o plano libera (o menu da sua tela durante a transmissão mostrava todas). */
  const qLocked = q => { const mi = V.ent ? QUALITIES.findIndex(x => x.id === V.ent.maxQuality) : -1; return mi >= 0 && QUALITIES.indexOf(q) > mi; };
  // v7.37: barra do volume na curva do ouvido (ver volGain). Volumes guardados na escala antiga viram a posição nova com o mesmo som.
  const volGain = pct => { pct = +pct || 0; return pct <= 0 ? 0 : pct <= 100 ? Math.pow(pct / 100, 3) : 1 + (Math.min(pct, 200) - 100) / 100; };
  try {
    let raw = localStorage.getItem("vyron.voiceVolumes2"), v;
    if (raw == null) { const old = JSON.parse(localStorage.getItem("vyron.voiceVolumes") || "{}"); v = {}; for (const k in old) { const o = +old[k]; v[k] = o > 0 && o < 100 ? Math.max(1, Math.round(100 * Math.cbrt(o / 100))) : o; } }
    else v = JSON.parse(raw || "{}");
    for (const k in v) V.volumes.set(k, +v[k]);
  } catch (e) {}

  function loadLib() {
    if (window.LivekitClient) return Promise.resolve(window.LivekitClient);
    return new Promise((res, rej) => {
      const s = document.createElement("script"); s.src = "/vendor/livekit-client.umd.js";
      s.onload = () => window.LivekitClient ? res(window.LivekitClient) : rej(new Error("A biblioteca de voz não carregou."));
      s.onerror = () => rej(new Error("O servidor de voz deste VYRON não está configurado (biblioteca de voz indisponível)."));
      document.head.appendChild(s);
    });
  }

  /** clicou num canal de voz: entra (se ainda não está) e mostra a sala */
  async function open(c) {
    if (!V.channel && V.retry && V.retry.ch.id !== c.id) stopRetry();   // v7.37: escolheu outra sala
    if (V.channel && V.channel.id === c.id) { show(); return; }
    if (V.joining) return;
    if (V.channel) await leave(true);
    await join(c);
  }

  // ── v7.37: sem nenhuma VPS de voz no ar (ou a conexão caiu), a sala tenta de novo sozinha a cada poucos segundos ──
  function stopRetry() { if (V.retry) { clearTimeout(V.retry.timer); V.retry = null; } }
  function scheduleRejoin(ch, why) {
    if (!ch) return;
    const r = V.retry && V.retry.ch.id === ch.id ? V.retry : (V.retry = { ch, n: 0, timer: 0 });
    r.n++;
    clearTimeout(r.timer);
    const wait = [2000, 3000, 5000, 8000][r.n - 1] || 10000;
    if (r.n === 1) A().toast((why ? why + " " : "") + "Tentando reconectar à sala sozinho…");
    else if (r.n % 6 === 0) A().toast("Ainda tentando voltar para " + ch.name + "…");
    r.timer = setTimeout(() => { if (V.retry === r && !V.channel && !V.joining) join(ch); }, wait);
  }

  async function join(c) {
    const app = A();
    V.joining = true; V.channel = c; V.serverId = app.S.serverId; V.leaving = false;
    show("Conectando...");
    try {
      if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) throw new Error("Este navegador não libera o microfone (use um navegador atualizado e o endereço com https).");
      V.modMute = V.modDeaf = false;   // v6.16: o servidor manda de novo ao entrar, se houver
      { const afkId = ((app.S.servers || []).find(x => x.id === V.serverId) || {}).afkChannelId; V.afk = !!afkId && afkId === c.id; }
      // na Ausente ninguém fala: entra no mudo; saindo dela, o microfone volta como estava
      if (V.afkForced && !V.afk) V.muted = false;
      V.afkForced = false;
      if (V.afk && !V.muted) { V.muted = true; V.afkForced = true; }
      const wantNv = !V.noNvOnce && !!(window.VyNative && VyNative.canNativeVoice && VyNative.nativeVoice.enabled);   // v6.96: voz nativa (teste)
      V.noNvOnce = false;
      // v7.68: sem a voz nativa, mas com as telas nativas: o app assiste (câmeras e telas) por um passe escondido — não pula mais para estas telas
      // v7.74: a sala de voz voltou a ser só desta página (como era antes) — o app não assiste mais escondido para as telas nativas.
      // O passe de "só assistir" ainda é pedido no app Android: é ele que leva a transmissão para a TV (📺 Ver na TV).
      const wantNw = false;
      const wantTv = !wantNv && !!(window.VyNative && VyNative.tv && VyNative.tv.can && VyNative.nativeVoice && VyNative.nativeVoice.canWatch);
      const info = await Api.get("/api/voice/channels/" + c.id + "/connect" + (wantNv ? "?native=true" : wantTv ? "?watch=1" : ""));
      V.tvInfo = info.viewer && info.viewer.token ? { url: info.url, token: info.viewer.token } : null;
      // v6.16: sala no modo vídeo (Tencent) também entra pela web
      if (info.mode === "trtc" && info.trtc) { await joinTrtc(c, info); return; }
      if (!info.url || !info.token) throw new Error("O servidor de voz não respondeu direito. Tente de novo em instantes.");
      if (!app.rt) throw new Error("Sem conexão de tempo real. Espere reconectar e tente de novo.");
      // v7.71: biblioteca, servidores de conexão (TURN) e o registro na sala ao mesmo tempo (antes, um depois do outro)
      const [LK0, ice0] = await Promise.all([loadLib(), Api.get("/api/rtc/ice").then(r => (r && r.iceServers) || [], () => []), app.rt.invoke("VoiceJoin", c.id)]);   // o servidor só deixa ficar na sala de voz quem está registrado nela
      const LK = V.LK = LK0; const ice = ice0;
      if (V.tvInfo) V.tvInfo.ice = ice;
      V.video = !!info.video;   // v5.10: câmera e tela no servidor próprio
      V.ent = info.ent || { camera: true, screen: true, maxQuality: "1080p30", watchHQ: true };   // v6.0: o que o plano libera
      { const mi = QUALITIES.findIndex(q => q.id === V.ent.maxQuality); if (mi >= 0 && QUALITIES.findIndex(q => q.id === V.quality) > mi) V.quality = QUALITIES[mi].id; }
      // v6.9: sem adaptiveStream — ele PAUSAVA o vídeo com a aba escondida/coberta; a qualidade é escolhida em syncVideoQuality()
      const room = V.room = new LK.Room({ adaptiveStream: false, dynacast: V.video, disconnectOnPageLeave: true,
        audioCaptureDefaults: { echoCancellation: true, noiseSuppression: true, autoGainControl: true },
        publishDefaults: { dtx: true, red: true, audioPreset: { maxBitrate: 40000 } } });
      const E = LK.RoomEvent;
      room.on(E.ParticipantConnected, () => render())
        .on(E.ParticipantDisconnected, p => {
          if (isNativeScreen(p.identity)) {   // v6.55: só a tela nativa saiu (a pessoa continua)
            const sid = baseOf(p.identity);
            if (!screenPubOf(sid)) { V.screens.delete(sid); if (V.watching.delete(sid)) notifyWatch(sid, false); if (V.focus === "s:" + sid) V.focus = null; }
            render(); return;
          }
          const el = V.audios.get(p.identity); if (el) { el.remove(); V.audios.delete(p.identity); }
          V.cams.delete(p.identity); V.screens.delete(p.identity); if (V.watching.delete(p.identity)) notifyWatch(p.identity, false);   // v7.75: saiu transmitindo → para de assistir de verdade
          if (V.focus === "s:" + p.identity) V.focus = null;
          const sa = V.screenAudios.get(p.identity); if (sa) { sa.el.remove(); V.screenAudios.delete(p.identity); }
          render();
        })
        .on(E.TrackPublished, (pub, p) => { if (V.video || V.nv) onRemotePub(pub, p); })
        .on(E.TrackUnpublished, (pub, p) => {
          const S = LK.Track.Source;
          if (pub.source === S.ScreenShare) { const sid = baseOf(p.identity); V.screens.delete(sid); if (V.watching.delete(sid)) notifyWatch(sid, false); if (V.focus === "s:" + sid) V.focus = null; }
          if (pub.source === S.Camera) V.cams.delete(p.identity);
          render();
        })
        .on(E.TrackSubscribed, (track, pub, p) => {
          const S = LK.Track.Source;
          if (track.kind === "video") {
            vq.delete(pub);   // v6.9: assinatura nova → manda a qualidade de novo
            if (pub.source === S.ScreenShare) { const sid = baseOf(p.identity); V.screens.set(sid, track); if (isNativeScreen(p.identity)) { layerStats.delete(sid); setTimeout(() => applyLayer(sid), 0); } } else V.cams.set(p.identity, track);
            render(); return;
          }
          if (track.kind !== "audio") return;
          if (pub.source === S.ScreenShareAudio) {
            const el = track.attach(); el.autoplay = true; document.body.appendChild(el);
            V.screenAudios.set(p.identity, { el, track }); applyPlayback(); render(); return;
          }
          const el = track.attach(); el.autoplay = true; el.dataset.id = p.identity;
          document.body.appendChild(el);
          if (pub.source === S.Microphone) talkWatch(p.identity, track.mediaStreamTrack);   // v7.02: anel de fala na hora
          const old = V.audios.get(p.identity); if (old && old !== el) old.remove();
          V.audios.set(p.identity, el); applyPlayback(); render();
        })
        .on(E.TrackUnsubscribed, (track, pub, p) => {
          const S = LK.Track.Source;
          if (track.kind === "video") { VVID.els.delete(track); track.detach().forEach(x => x.remove()); if (pub.source === S.ScreenShare) { const sid = baseOf(p.identity); if (V.screens.get(sid) === track) V.screens.set(sid, null); } else V.cams.delete(p.identity); render(); return; }
          if (pub.source === S.ScreenShareAudio) { track.detach().forEach(x => x.remove()); V.screenAudios.delete(p.identity); return; }
          if (track.kind === "audio") { track.detach().forEach(x => x.remove()); V.audios.delete(p.identity); if (pub.source === S.Microphone) talkUnwatch(p.identity); }
        })
        // v7.02: o seu próprio anel também sai do som que você envia (já com o corte de fundo e o mudo)
        .on(E.LocalTrackPublished, pub => { if (pub.source === LK.Track.Source.Microphone && pub.track) talkWatch(myId(), pub.track.mediaStreamTrack); })
        .on(E.LocalTrackUnpublished, pub => { if (pub.source === LK.Track.Source.Microphone) talkUnwatch(myId()); })
        .on(E.TrackMuted, () => render()).on(E.TrackUnmuted, () => render())
        .on(E.ActiveSpeakersChanged, sp => { TALK.server = new Set(sp.map(x => x.identity)); talkTick(); })   // v7.02: o do servidor só vale para quem não dá para medir aqui
        .on(E.Reconnecting, () => status("Reconectando..."))
        .on(E.Reconnected, () => { status(""); render(); })
        .on(E.Disconnected, async reason => {
          if (V.leaving || V.room !== room) return;
          const kicked = reason === LK.DisconnectReason.PARTICIPANT_REMOVED;
          // v6.18: motivo 2 = a mesma conta entrou nesta sala em outro aparelho (app, outra aba): sai sem voltar sozinho
          if (reason === 2 || (LK.DisconnectReason.DUPLICATE_IDENTITY !== undefined && reason === LK.DisconnectReason.DUPLICATE_IDENTITY)) { await elsewhere(); return; }
          // v6.5: caiu (ex.: a VPS de voz da sala parou) → entra de novo sozinho; o servidor manda para outra VPS
          // v7.37: tenta quantas vezes precisar (2 s, 3 s, 5 s, 8 s, depois a cada 10 s) até voltar ou você sair
          if (kicked) A().toast("Você foi desconectado da sala por um moderador.");
          const ch = V.channel;
          await cleanup(true);
          if (!kicked && ch) scheduleRejoin(ch, "A conexão de voz caiu.");
        });
      // v6.96: voz nativa — o app entra com o seu nome (microfone, som, câmera); a página assiste escondida
      // v7.71: a voz nativa (app) e a página entram AO MESMO TEMPO (antes a página esperava o app terminar)
      V.nv = null;
      const nvP = wantNv && info.viewer && info.viewer.token ? startNativeVoice(info, ice).then(r => { if (r && V.room !== room) { VyNative.nativeVoice.stop(); return null; } return r; }) : null;   // saiu antes de terminar: o app sai também
      if (nvP) V.nv = { identity: info.identity };   // conta que vai dar certo; se não der, entra de novo sem a voz nativa
      const opts = { autoSubscribe: !V.video && !V.nv, peerConnectionTimeout: 20000, websocketTimeout: 20000 };   // v5.10: com vídeo, tela só para quem assiste
      if (ice.length) opts.rtcConfig = { iceServers: ice };
      await room.connect(info.url, V.nv ? info.viewer.token : info.token, opts);
      try { await room.startAudio(); } catch (e) {}
      if (nvP && !(await nvP)) {   // a voz nativa não entrou: sai quieto e entra do jeito de antes (com o microfone da página)
        V.leaving = true; try { await room.disconnect(); } catch (e) {} V.leaving = false; V.room = null; V.nv = null; V.noNvOnce = true;
        return join(c);
      }
      V.nw = false;
      if (wantNw && !V.nv && info.viewer && info.viewer.token) {   // v7.68 • v7.71: sem esperar (o app assiste assim que conseguir)
        VyNative.nativeVoice.watch({ url: info.url, token: info.viewer.token, ice }).then(() => { if (V.room !== room) { VyNative.nativeVoice.stop(); return; } V.nw = true; if (V.deaf) VyNative.nativeVoice.deaf(true); pushState(); }, () => {});
      }
      if (V.video || V.nv) for (const p of room.remoteParticipants.values()) for (const pub of p.trackPublications.values()) onRemotePub(pub, p);
      if (!V.nv) {
        // v7.0: microfone com o tratamento do VYRON (IA de ruído, sensibilidade, volume, aperte para falar — Configurações › Voz e áudio)
        if (window.VyAudio && VyAudio.supported) {
          try {
            V.micTrack = await VyAudio.acquire();
            V.micPub = await room.localParticipant.publishTrack(V.micTrack, { source: LK.Track.Source.Microphone, name: "microphone", dtx: true, red: true, audioPreset: { maxBitrate: 40000 } });
            await syncVyMic();
          } catch (e) { if (V.micTrack) { VyAudio.release(V.micTrack); V.micTrack = null; } V.micPub = null; }
        }
        if (!V.micPub) {
          try { await room.localParticipant.setMicrophoneEnabled(!V.muted && !V.deaf); }
          catch (e) { V.muted = true; A().toast("Não foi possível usar o microfone: " + (e.message || e) + ". Você entrou só ouvindo."); }
        }
      }
      await pushState();
      V.joining = false;
      if (V.retry) { if (V.retry.n > 1) A().toast("De volta à sala " + c.name + ".", true); stopRetry(); }   // v7.37
      saveResume();   // v6.14: lembra a sala (recarregou a página ou a internet caiu → oferece voltar)
      if (window.VyNative) VyNative.haptic("confirm");   // v6.88: entrou na sala
      if (window.VyMedia && VyMedia.reapplyAudioOut) VyMedia.reapplyAudioOut();   // v6.94: a saída de som escolhida
      if (window.VyMedia) VyMedia.keepAwake("voice", true, "🔊 Sala de voz: " + (V.channel ? V.channel.name : ""));   // v6.8: a tela do celular não apaga na sala (v6.83: nem o som com a tela desligada)
      status(""); render(); dock();
    } catch (e) {
      V.joining = false;
      // v7.37: servidor de voz fora do ar / sem internet → tenta de novo sozinho (não desiste da sala)
      const again = e && (e.status === 503 || e.status === 502 || e.status === 504 || e instanceof TypeError || /network|fetch|timeout|websocket|signal/i.test(e.message || ""));
      if (!again) A().toast(e.message || String(e));
      await cleanup(true);
      if (again) scheduleRejoin(c, "Servidor de voz indisponível agora."); else stopRetry();
    }
  }

  // ── v6.16: sala no modo vídeo (Tencent) ─────────────────────
  const cspSeen = new Set();
  document.addEventListener("securitypolicyviolation", e => {
    if (!V.trtc || !/^(connect|script|worker|media)-src/.test(e.effectiveDirective || e.violatedDirective || "")) return;
    let host = ""; try { host = new URL(e.blockedURI).host; } catch (x) { host = String(e.blockedURI || ""); }
    console.warn("VYRON: o navegador bloqueou", e.violatedDirective, e.blockedURI);
    if (host && !cspSeen.has(host)) { cspSeen.add(host); A().toast("O navegador bloqueou um endereço do Tencent (" + host + "). Avise o administrador do VYRON."); }
  });
  /** v6.18: o código das salas do Tencent só é baixado quando alguém entra numa (abrir a web fica mais leve). */
  function loadTrtcModule() {
    if (window.VyTrtc) return Promise.resolve(window.VyTrtc);
    return new Promise((res, rej) => {
      const s = document.createElement("script"); s.src = "/app/voice-trtc.js" + (MY_VER ? "?v=" + MY_VER : "");
      s.onload = () => window.VyTrtc ? res(window.VyTrtc) : rej(new Error("O módulo de vídeo não carregou."));
      s.onerror = () => rej(new Error("Não foi possível carregar o módulo de vídeo. Confira a internet e tente de novo."));
      document.head.appendChild(s);
    });
  }
  async function joinTrtc(c, info) {
    const app = A();
    await loadTrtcModule();
    const TRTC = await VyTrtc.load();
    if (TRTC.isSupported) {
      let ok = true; try { const r = await TRTC.isSupported(); ok = !(r && r.result === false); } catch (e) {}
      if (!ok) throw new Error("Este navegador não funciona nas salas com vídeo (Tencent). Use o Chrome, Edge, Firefox ou Safari atualizados — ou o app para Windows.");
    }
    if (!app.rt) throw new Error("Sem conexão de tempo real. Espere reconectar e tente de novo.");
    await app.rt.invoke("VoiceJoin", c.id);
    V.video = true;
    V.ent = info.ent || { camera: true, screen: true, maxQuality: "1080p30", watchHQ: true, canUseVyronTencent: true };
    V.ownTencent = !!info.ownTencent;
    { const mi = QUALITIES.findIndex(q => q.id === V.ent.maxQuality); if (mi >= 0 && QUALITIES.findIndex(q => q.id === V.quality) > mi) V.quality = QUALITIES[mi].id; }
    let T = null;
    T = V.trtc = VyTrtc.create(TRTC, info.trtc, {
      users: () => { if (V.trtc === T) { applyPlayback(); render(); } },
      audio: () => { if (V.trtc === T) { applyPlayback(); render(); } },
      video: (id, t, on) => {
        if (V.trtc !== T) return;
        if (t === "sub") {
          if (on) { if (!V.screens.has(id)) V.screens.set(id, null); if (V.watching.has(id)) watchTrtcScreen(id); }
          else { V.screens.delete(id); if (V.watching.delete(id)) { notifyWatch(id, false); if (V.sa) V.sa.watch(id, false); } if (V.focus === "s:" + id) V.focus = null; }
        } else if (!on) V.cams.delete(id);
        render();
      },
      volume: list => {
        if (V.trtc !== T) return;
        const me = T.identity;
        V.speaking = new Set(list.filter(x => x.volume >= 8 && !(x.id === me && (V.muted || V.deaf))).map(x => x.id));
        paintSpeaking();
      },
      state: async (s, reconnecting) => {
        if (V.trtc !== T || T.left) return;
        if (s === "CONNECTING" && reconnecting) status("Reconectando...");
        else if (s === "CONNECTED") { status(""); render(); }
        else if (s === "DISCONNECTED" && !V.joining && !V.leaving) await dropped(false);
      },
      kicked: async reason => {
        if (V.trtc !== T || V.leaving) return;
        if (reason === "kick" || reason === "banned") { clearResume(); A().toast("Você foi desconectado da sala."); V.leaving = true; await cleanup(true); return; }
        await dropped(false);
      },
      error: msg => { if (V.trtc === T) A().toast("Vídeo (Tencent): " + msg); },
      autoplay: () => { if (V.trtc === T && !V.autoplayWarned) { V.autoplayWarned = true; A().toast("Clique em qualquer lugar da página para ouvir a sala (o navegador pediu)."); } },
      screenStopped: () => { if (V.trtc !== T || !V.screenPub) return; stopScreen(); notice("A transmissão da sua tela parou.", "Transmitir de novo", toggleScreen); }
    });
    async function dropped(kicked) {   // caiu: entra de novo uma vez sozinho (como no servidor próprio)
      const retry = !kicked && Date.now() - (V.lastAutoRejoin || 0) > 60000;
      A().toast(retry ? "A conexão de vídeo caiu. Entrando de novo..." : "A conexão de vídeo caiu.");
      const ch = V.channel;
      await cleanup(true);
      if (retry && ch) { V.lastAutoRejoin = Date.now(); setTimeout(() => { if (!V.channel && !V.joining) join(ch); }, 1500); }
    }
    await T.enter();
    if (V.trtc !== T) return;
    if (!V.muted && !V.deaf) {
      try { await T.setMic(true); }
      catch (e) { V.muted = true; A().toast("Não foi possível usar o microfone: " + (e.message || e) + ". Você entrou só ouvindo."); }
    }
    applyPlayback();
    startScreenAudio(T, c);   // som das telas: sala paralela (não segura a entrada)
    await pushState();
    V.joining = false;
    saveResume();
    if (window.VyNative) VyNative.haptic("confirm");   // v6.88: entrou na sala
    if (window.VyMedia && VyMedia.reapplyAudioOut) VyMedia.reapplyAudioOut();   // v6.94
    if (window.VyMedia) VyMedia.keepAwake("voice", true, "🔊 Sala de voz: " + (V.channel ? V.channel.name : ""));
    if (V.viewing) show(); else render();   // a barra da sala é refeita: câmera e tela liberadas no modo vídeo
    status(""); dock();
  }
  /** Som das telas nas salas do Tencent: igual ao app (sala paralela no servidor de voz próprio). Sem ela, o som vai pelo Tencent. */
  async function startScreenAudio(T, ch) {
    try {
      const LK = await loadLib();
      const sa = await VyTrtc.screenAudio(LK, ch.id, Api, {
        changed: () => { if (V.sa !== sa) return; V.screenAudios = new Map(sa.tracks); applyPlayback(); render(); },
        lost: () => { if (V.sa !== sa) return; V.sa = null; V.screenAudios = new Map(); render(); setTimeout(() => { if (V.trtc === T && !V.sa) startScreenAudio(T, ch); }, 5000); }
      });
      if (V.trtc !== T) { sa.close(); return; }
      V.sa = sa;
      for (const id of V.watching) sa.watch(id, true);
    } catch (e) {
      if (e && e.status === 503 && V.trtc === T) setTimeout(() => { if (V.trtc === T && !V.sa) startScreenAudio(T, ch); }, 30000);
    }
  }
  async function watchTrtcScreen(id) {
    const T = V.trtc; if (!T) return;
    try {
      const t = await T.watch(id, "sub", true, false);
      if (V.trtc === T && V.watching.has(id)) { V.screens.set(id, t); render(); }
    } catch (e) { A().toast("Não foi possível abrir a tela: " + (e.message || e)); V.watching.delete(id); notifyWatch(id, false); render(); }
  }
  /** Câmeras recebidas: só enquanto a sala está na tela e a aba visível (igual ao modo do servidor próprio). */
  function syncTrtcVideo() {
    const T = V.trtc; if (!T) return;
    const want = V.viewing && document.visibilityState !== "hidden";
    const small = V.ent && V.ent.watchHQ === false;
    for (const [id, u] of T.users) {
      const on = want && u.main, playing = T.isPlaying(id, "main");
      if (on && !playing) T.watch(id, "main", true, small).then(t => { if (V.trtc === T && t && T.isPlaying(id, "main")) { V.cams.set(id, t); render(); } }).catch(() => {});
      else if (!on && playing) { T.watch(id, "main", false); if (V.cams.delete(id)) render(); }
      else if (!u.main && V.cams.has(id)) V.cams.delete(id);
    }
  }
  /** Câmera e tela no Tencent: o que o plano e a sala liberam (o Tencent recusaria do mesmo jeito). */
  function trtcMediaOk(kind) {
    const e = V.ent || {};
    const why = V.afk ? (kind === "camera" ? "Na sala Ausente não dá para ligar a câmera." : "Na sala Ausente não dá para compartilhar a tela.")
      : kind === "camera" && e.camera === false ? "A câmera não está liberada no seu plano."
      : kind === "screen" && e.screen === false ? "Transmitir a tela não está liberado no seu plano."
      : !V.ownTencent && e.canUseVyronTencent === false ? "Câmera e tela nesta sala usam o Tencent do VYRON, que é do Premium. No servidor do VYRON elas funcionam quando houver capacidade."
      : "";
    if (!why) return true;
    A().toast(why);
    if (e.plansOn && !V.afk && A().openPremium) setTimeout(() => A().openPremium(), 600);
    return false;
  }
  function setMic(on) { return V.trtc ? V.trtc.setMic(on) : V.nv ? VyNative.nativeVoice.mic(on) : V.micPub ? syncVyMic() : V.room.localParticipant.setMicrophoneEnabled(on); }   // v6.96
  /** v7.0: o microfone tratado (VyAudio): fala = não está mudo/surdo e (sem "aperte para falar" ou com a tecla segurada) */
  async function syncVyMic() {
    const want = !V.muted && !V.deaf;
    if (window.VyAudio) VyAudio.setTransmit(want);
    const pub = V.micPub; if (!pub) return;
    const send = want && (!window.VyAudio || VyAudio.sending());
    try { if (send && pub.isMuted) await pub.unmute(); else if (!send && !pub.isMuted) await pub.mute(); } catch (e) {}
    const b = document.getElementById("vPtt"); if (b) b.classList.toggle("on", send);
  }
  if (window.VyAudio) {
    VyAudio.on("send", () => { if (V.micPub || V.trtc) syncVyMic(); });
    VyAudio.on("out", () => applyPlayback());
    VyAudio.on("notice", t => A().toast(t));   // v7.37: ex.: a IA forte pesou e voltou para a normal
  }
  /** v6.96: quem é você na sala — com a voz nativa, o app (a página é a espectadora escondida "….app") */
  const myId = () => V.nv ? V.nv.identity : V.room ? V.room.localParticipant.identity : "";
  /**
   * v6.96: liga a voz nativa (o app entra na sala com o passe de sempre). Devolve { identity } ou null (a página faz a voz,
   * como antes). O microfone é liberado pelo WebView primeiro (a mesma pergunta do Android de sempre).
   */
  async function startNativeVoice(info, ice) {
    let mic = !V.muted && !V.deaf;
    // v7.71: o app confere a permissão do microfone sozinho — só pergunta pela página quando ainda não foi liberada (antes perguntava sempre: mais lento)
    const tryStart = m => VyNative.nativeVoice.start({ url: info.url, token: info.token, ice: ice || [], mic: m });
    try {
      try { await tryStart(mic); }
      catch (e) {
        if (!(mic && e && e.code === "PERMISSION")) throw e;
        try { const st = await navigator.mediaDevices.getUserMedia({ audio: true }); st.getTracks().forEach(t => t.stop()); }
        catch (x) { mic = false; V.muted = true; A().toast("Não foi possível usar o microfone: " + (x.message || x) + ". Você entrou só ouvindo."); }
        await tryStart(mic);
      }
      if (V.deaf) VyNative.nativeVoice.deaf(true);
      for (const [id, v] of V.volumes) VyNative.nativeVoice.volume(id, Math.round(Math.min(1, volGain(v)) * 100));   // v7.37
      return { identity: info.identity };
    } catch (e) {
      VyNative.nativeVoice.stop();
      A().toast("A voz nativa não conectou (" + ((e && e.message) || "erro") + "). Usando a voz do app de antes.");
      return null;
    }
  }
  if (window.VyNative && VyNative.canNativeVoice) {
    VyNative.nativeVoice.on(async d => {
      if (!V.nv || !V.channel || V.leaving) return;
      if (d.state === "reconnecting") { status("Reconectando a voz..."); return; }
      if (d.state === "connected") { status(""); return; }
      if (d.state !== "disconnected") return;
      if (d.reason === "DUPLICATE_IDENTITY") { await elsewhere(); return; }
      const kicked = d.reason === "PARTICIPANT_REMOVED";
      const retry = !kicked && Date.now() - (V.lastAutoRejoin || 0) > 60000;
      A().toast(kicked ? "Você foi desconectado da sala por um moderador." : retry ? "A conexão de voz caiu. Entrando de novo..." : "A conexão de voz caiu.");
      const ch = V.channel;
      await leave(true);
      if (retry && ch) { V.lastAutoRejoin = Date.now(); setTimeout(() => { if (!V.channel && !V.joining) join(ch); }, 1500); }
    });
  }
  /** v6.16: o plano mudou no meio da sala do Tencent → passe novo; se câmera/tela mudaram, entra de novo (1–2 s). */
  async function planChanged() {
    if (!V.trtc || !V.channel || V.joining) return;
    const ch = V.channel;
    let r = null; try { r = await Api.get("/api/voice/channels/" + ch.id + "/trtc-key"); } catch (e) { return; }
    if (!r || !r.ent || V.channel !== ch || !V.trtc) return;
    const old = V.ent || {};
    const changed = r.ent.camera !== old.camera || r.ent.screen !== old.screen || r.ent.canUseVyronTencent !== old.canUseVyronTencent;
    V.ent = r.ent;
    if (changed) { A().toast("Seu plano mudou: atualizando a sala...", true); await leave(true); await join(ch); }
  }

  async function leave(silent) {
    if (!silent) { clearResume(); stopRetry(); }   // v6.14: saiu de propósito (v7.37: e para de tentar voltar)
    V.leaving = true;
    try { if (V.room) await V.room.disconnect(); } catch (e) {}
    await cleanup(true);
    if (!silent) { A().toast("Você saiu da sala de voz.", true); if (window.VyNative) VyNative.haptic("reject"); }   // v6.88
  }

  // v7.38: "👁 3" no canto da tela transmitida (passe o mouse: quem são)
  function uidOf(identity) { const m = /^u(\d+)_/.exec(identity || ""); return m ? +m[1] : 0; }
  function viewersBadge(uid, mine) {
    const names = V.viewers.get(uid) || [];
    if (!names.length) return mine ? '<span class="vviewers none" title="Ninguém assistindo ainda">👁 0</span>' : "";
    return '<span class="vviewers" title="Assistindo: ' + esc(names.join(", ")) + '">👁 ' + names.length + "</span>";
  }

  async function cleanup(notifyServer) {
    const wasIn = !!V.channel;
    V.viewers.clear();   // v7.38
    // v6.16: sala do Tencent e a sala do som das telas
    const T = V.trtc, sa = V.sa; V.trtc = null; V.sa = null; V.ownTencent = false; V.autoplayWarned = false;
    if (sa) { try { await sa.close(); } catch (e) {} }
    if (T) { try { await T.leave(); } catch (e) {} }
    try { if (V.camPub && V.camPub.track) V.camPub.track.stop(); if (V.screenPub && V.screenPub.track) V.screenPub.track.stop(); if (V.screenAudioPub && V.screenAudioPub.track) V.screenAudioPub.track.stop(); } catch (e) {}
    for (const sa of V.screenAudios.values()) sa.el.remove();
    removePip(); closeNativePip(); PIP.closed = false;   // v6.6
    if (window.VyMedia) VyMedia.keepAwake("voice", false);   // v6.8
    if (idle) { idle.stop(); idle = null; }
    if (V.screenPub && V.screenPub.native && window.VyNative && VyNative.liveScreen) VyNative.liveScreen.stop();   // v6.94: a tela nativa sai junto
    V.liveScreenOff = false;
    if (window.VyNative && VyNative.pip) VyNative.pip.want("voice", false);   // v7.24: sem sala, sem janelinha
    if (V.nv) { VyNative.nativeVoice.stop(); V.nv = null; }   // v6.96: o app sai da sala junto
    if (V.nw) { VyNative.nativeVoice.stop(); V.nw = false; }   // v7.68: parou de assistir junto
    if (V.tvOn && window.VyNative && VyNative.tv) VyNative.tv.stop();   // v7.74: a TV para junto
    if (V.tvw && !V.nv) VyNative.nativeVoice.stop();
    V.tvOn = false; V.tvw = false; V.tvInfo = null;
    for (const t of [...VVID.els.keys()]) vidDrop(t); VVID.last.clear();   // v7.84: os vídeos guardados saem junto
    V.camPub = V.screenPub = V.screenAudioPub = null; V.cams.clear(); V.screens.clear(); V.screenAudios.clear(); V.watching.clear(); V.focus = null; V.video = false; V.framed.clear(); V.screenStarting = false; if (V.solo) setSolo(null, true);
    try { if (V.room) V.room.disconnect(); } catch (e) {}
    for (const el of V.audios.values()) el.remove();
    V.audios.clear(); V.room = null; V.speaking.clear(); talkReset(); paintSidebarTalk();
    if (V.micTrack && window.VyAudio) VyAudio.release(V.micTrack);   // v7.0
    V.micTrack = null; V.micPub = null;
    if (notifyServer && wasIn && A().rt) { try { await A().rt.invoke("VoiceLeave"); } catch (e) {} }
    V.channel = null; V.joining = false;
    dock();
    if (V.viewing) { V.viewing = false; const S = A().S; const first = S.channels.find(c => c.type !== "Voice"); if (first && S.serverId) A().openChannel(first.id); }
    A().loadVoice && A().loadVoice();
  }

  function pushState() {
    if (!A().rt || !V.channel) return Promise.resolve();
    return A().rt.invoke("VoiceUpdate", V.muted || V.deaf, V.deaf, !!V.camPub, !!V.screenPub).catch(() => {});
  }

  async function toggleMute() {
    if (!V.room && !V.trtc) return;
    if (V.muted && (V.afk || V.modMute)) { A().toast(V.afk ? "Na sala Ausente ninguém fala." : "Um moderador silenciou você nesta sala."); return; }   // v6.16
    if (V.deaf) { if (V.modDeaf) { A().toast("Um moderador ensurdeceu você nesta sala."); return; } V.deaf = false; applyPlayback(); }
    V.muted = !V.muted;
    if (window.VyNative) VyNative.haptic("tap");   // v6.88
    try { await setMic(!V.muted); } catch (e) { A().toast("Microfone: " + (e.message || e)); V.muted = true; }
    await pushState(); render(); dock();
  }
  async function toggleDeaf() {
    if (!V.room && !V.trtc) return;
    if (V.deaf && V.modDeaf) { A().toast("Um moderador ensurdeceu você nesta sala."); return; }   // v6.16
    V.deaf = !V.deaf;
    if (window.VyNative) VyNative.haptic("tap");   // v6.88
    applyPlayback();
    try { await setMic(!V.deaf && !V.muted); } catch (e) {}
    await pushState(); render(); dock();
  }
  function applyPlayback() {
    // v7.37: todos os caminhos usam a curva do ouvido (volGain): app Android, Tencent e o navegador
    if (V.nw) VyNative.nativeVoice.deaf(V.deaf);   // v7.68: o som da tela transmitida (pelo app) também fica mudo
    if (V.nv) { VyNative.nativeVoice.deaf(V.deaf); for (const [id, v] of V.volumes) VyNative.nativeVoice.volume(id, Math.round(Math.min(1, volGain(v)) * 100)); }   // v6.96: o som está no app
    if (V.trtc) for (const id of V.trtc.users.keys()) V.trtc.setVolume(id, V.deaf ? 0 : Math.round(Math.min(1, volGain(V.volumes.get(id) ?? 100)) * 100));   // v6.16
    const out = (el, v) => { if (window.VyAudio) VyAudio.applyOut(el, v); else el.volume = Math.max(0, Math.min(1, v)); };   // v7.0: saída e volume do som escolhidos
    for (const [id, el] of V.audios) { el.muted = V.deaf; out(el, volGain(V.volumes.get(id) ?? 100)); }
    for (const [id, sa] of V.screenAudios) { const s = V.screenVol.get(id) || { muted: false, v: 100 }; sa.el.muted = V.deaf || s.muted; out(sa.el, volGain(s.v)); }   // v5.11
  }

  // ── v6.55: tela nativa do app ("u12_ana.tela" = a tela da Ana, transmitida pela placa de vídeo) ──
  const isNativeScreen = id => /\.tela$/.test(id || "");
  const baseOf = id => isNativeScreen(id) ? id.slice(0, -5) : id;
  function screenPubOf(sid) {
    const S = V.LK && V.LK.Track.Source; if (!V.room || !S) return null;
    for (const id of [sid, sid + ".tela"]) { const rp = V.room.remoteParticipants.get(id), pub = rp && rp.getTrackPublication ? rp.getTrackPublication(S.ScreenShare) : null; if (pub) return pub; }
    return null;
  }

  // ── v6.58: camada leve da tela nativa ("tela-leve") para quem assiste com PC ou internet fraca (igual ao app) ──
  const LOW_NAME = "tela-leve";
  const layerAutoLow = new Set(), layerStats = new Map(), layerBack = new Map();
  let layerPref = "auto";
  try { layerPref = localStorage.getItem("vyScreenLayer") || "auto"; } catch (e) {}
  function nativeLayers(sid) {
    const S = V.LK && V.LK.Track.Source, p = V.room && V.room.remoteParticipants.get(sid + ".tela"); if (!p || !S) return null;
    let main = null, low = null;
    for (const pub of p.trackPublications.values()) if (pub.source === S.ScreenShare) { if (pub.trackName === LOW_NAME) low = pub; else main = pub; }
    return { main, low };
  }
  function applyLayer(sid) {
    const L = nativeLayers(sid); if (!L) return;
    const wantLow = layerPref === "low" || (layerPref === "auto" && layerAutoLow.has(sid));
    const target = V.watching.has(sid) ? (wantLow && L.low ? L.low : L.main || L.low) : null;
    if (target && !target.isSubscribed) { try { target.setSubscribed(true); } catch (e) {} }
    // v7.84: a camada antiga só sai depois que a nova JÁ MOSTROU imagem (antes: sumia na hora → tela cinza até o 1º quadro)
    const ready = !target || (!!target.track && VVID.shown.has(target.track));
    for (const pub of [L.main, L.low]) if (pub && pub !== target && pub.isSubscribed && ready) { try { pub.setSubscribed(false); } catch (e) {} }
  }
  function layerBtn(id) {
    const L = nativeLayers(id); if (!L || !L.low) return "";
    const cur = L.low.isSubscribed ? "leve" : "normal";
    const txt = layerPref === "auto" ? "Automática (" + cur + ")" : layerPref === "low" ? "Leve" : "Normal";
    return '<button data-layer="' + esc(id) + '" title="Qualidade que você recebe: automática (pelo seu aparelho e internet) → normal → leve">' + txt + "</button>";
  }
  function cycleLayerPref() {
    layerPref = layerPref === "auto" ? "high" : layerPref === "high" ? "low" : "auto";
    try { localStorage.setItem("vyScreenLayer", layerPref); } catch (e) {}
    for (const id of V.watching) applyLayer(id);
    render();
  }
  async function sampleLayer(sid) {
    const L = nativeLayers(sid); if (!L || !L.low) return;
    const cur = L.low.isSubscribed && L.low.track ? L.low : L.main && L.main.isSubscribed && L.main.track ? L.main : null;
    if (!cur) return;
    const grid = $("#vGrid"), v = grid && grid.querySelector('.vtile[data-screen="' + CSS.escape(sid) + '"] video');
    let dropped = 0, total = 0, decoded = 0, received = 0, freezes = 0, lost = 0, pk = 0;
    try { const q = v && v.getVideoPlaybackQuality ? v.getVideoPlaybackQuality() : null; if (q) { dropped = q.droppedVideoFrames; total = q.totalVideoFrames; } } catch (e) {}
    try { const rc = cur.track.receiver; if (rc && rc.getStats) (await rc.getStats()).forEach(r => { if (r.type === "inbound-rtp" && r.kind === "video") { decoded = r.framesDecoded || 0; received = r.framesReceived || 0; freezes = r.freezeCount || 0; lost = r.packetsLost || 0; pk = r.packetsReceived || 0; } }); } catch (e) {}
    const now = { layer: cur === L.low ? "low" : "main", dropped, total, decoded, received, freezes, lost, pk };
    const prev = layerStats.get(sid);
    layerStats.set(sid, Object.assign(now, { bad: prev && prev.layer === now.layer ? prev.bad : 0, good: prev && prev.layer === now.layer ? prev.good : 0 }));
    if (!prev || prev.layer !== now.layer) return;
    const dT = total - prev.total, dDrop = dropped - prev.dropped, dRecv = received - prev.received, dDec = decoded - prev.decoded, dLost = lost - prev.lost, dPk = pk - prev.pk;
    const bad = (dT > 10 && dDrop / dT > 0.15) || (dRecv > 10 && dDec < dRecv * 0.8) || freezes > prev.freezes || (dPk + dLost > 50 && dLost / (dPk + dLost) > 0.05);
    const st = layerStats.get(sid);
    if (bad) { st.bad++; st.good = 0; } else { st.good++; st.bad = 0; }
    if (layerPref !== "auto") return;
    const back = layerBack.get(sid) || { wait: 60, since: 0 };
    if (now.layer === "main" && st.bad >= 3) {
      layerAutoLow.add(sid);
      if (back.since && Date.now() - back.since < 30000) back.wait = Math.min(600, back.wait * 2);
      back.since = Date.now(); layerBack.set(sid, back);
      A().toast("Recebendo a tela em qualidade leve — o seu aparelho ou a internet não estava aguentando a normal.");
      applyLayer(sid); render();
    } else if (now.layer === "low" && layerAutoLow.has(sid) && st.good * 2 >= 30 && Date.now() - back.since >= back.wait * 1000) {
      layerAutoLow.delete(sid); back.since = Date.now(); layerBack.set(sid, back);
      applyLayer(sid); render();
    }
  }
  setInterval(() => { if (!V.room || V.trtc || !V.watching.size) return; for (const id of V.watching) sampleLayer(id); }, 2000);

  // ── v5.10: câmera e tela no servidor próprio ────────────────
  function onRemotePub(pub, p) {
    const S = V.LK.Track.Source;
    if (isNativeScreen(p.identity) && V.room && baseOf(p.identity) === myId()) return;   // v6.94: a sua tela nativa (app Android) — você não assiste a si mesmo
    if (pub.source === S.ScreenShare) {
      const sid = baseOf(p.identity); if (!V.screens.has(sid)) V.screens.set(sid, null);
      if (V.noPageVideo) { try { pub.setSubscribed(false); } catch (e) {} render(); return; }   // v7.66: a tela nativa da sala mostra
      if (isNativeScreen(p.identity)) applyLayer(sid); else { try { pub.setSubscribed(V.watching.has(sid)); } catch (e) {} }   // v6.58: camada normal ou leve
      render();
    }
    else if (pub.source === S.ScreenShareAudio) { try { pub.setSubscribed(!V.noPageVideo && V.watching.has(p.identity)); } catch (e) {} }
    else if (V.nv && pub.kind === "audio") { try { pub.setSubscribed(false); } catch (e) {} }   // v6.96: a voz toca no app, não aqui
    else if (V.nv && p.identity === myId() && pub.source === S.Camera) { try { pub.setSubscribed(true); } catch (e) {} }   // v6.96: a sua câmera (do app) aparece aqui
    else if (V.nv && pub.source === S.Camera && !V.video) { try { pub.setSubscribed(false); } catch (e) {} }
    else if (V.noPageVideo && pub.source === S.Camera) { try { pub.setSubscribed(false); } catch (e) {} }   // v7.61: a tela nativa mostra
    else { try { if (!pub.isSubscribed) pub.setSubscribed(true); } catch (e) {} }
  }
  function notifyWatch(identity, on) {
    const m = /^u(\d+)_/.exec(identity); if (!m || !A().rt) return;
    A().rt.invoke("WatchScreen", +m[1], on).catch(() => {});
  }
  function setWatching(identity, on) {
    if (on) V.watching.add(identity); else { V.watching.delete(identity); V.framed.delete(identity); if (V.focus === "s:" + identity) { V.focus = null; if (V.solo) setSolo(null, true); } }
    if (V.trtc) {   // v6.16: tela pelo Tencent; o som dela pela sala do som das telas
      if (V.sa) V.sa.watch(identity, on);
      if (on) watchTrtcScreen(identity);
      else { V.trtc.watch(identity, "sub", false); if (V.screens.has(identity)) V.screens.set(identity, null); }
      notifyWatch(identity, on); render(); return;
    }
    const S = V.LK.Track.Source;
    {   // a tela do navegador e o som da tela vêm da própria pessoa
      const p = V.room && V.room.remoteParticipants.get(identity);
      if (p) for (const pub of p.trackPublications.values()) if (pub.source === S.ScreenShare || pub.source === S.ScreenShareAudio) { try { pub.setSubscribed(on); } catch (e) {} }
    }
    applyLayer(identity);   // v6.58: a tela nativa ("….tela"), na camada certa
    if (!on && V.screens.has(identity)) V.screens.set(identity, null);
    notifyWatch(identity, on); render();
  }
  async function toggleCamera() {
    if (V.trtc) return toggleTrtcCamera();   // v6.16
    if (V.nv) return toggleNativeCamera();   // v6.96
    const LK = V.LK; if (!V.room) return;
    if (V.camPub) { const t = V.camPub.track; V.camPub = null; try { await V.room.localParticipant.unpublishTrack(t, true); } catch (e) {} }
    else {
      if (!(await videoOk("camera"))) return;
      let mst = null;
      try {
        mst = await VyMedia.openCamera({ facingMode: V.facing });   // v6.92: com tentativas (antes: "Could not start video source" no celular)
        V.facing = VyMedia.facingOf(mst) || V.facing;
        V.camCount = (await VyMedia.cameras()).length;
        V.camPub = await V.room.localParticipant.publishTrack(mst, { source: LK.Track.Source.Camera, name: "camera", simulcast: true,
          videoEncoding: { maxBitrate: VyMedia.cameraKbps(mst) * 1000, maxFramerate: 30 },   // v7.54: pelo tamanho que a câmera abriu
          videoSimulcastLayers: [LK.VideoPresets.h180, LK.VideoPresets.h360] });
      } catch (e) { VyMedia.releaseCamera(mst); V.camPub = null; if (e && e.name !== "NotAllowedError") A().toast(e.message || "A câmera não abriu."); }
    }
    await pushState(); render();
  }
  /** v6.96: câmera pela voz nativa (o app captura e envia; a página mostra a sua imagem vinda da sala) */
  async function toggleNativeCamera() {
    if (V.camPub) { V.camPub = null; try { await VyNative.nativeVoice.camera(false); } catch (e) {} }
    else {
      if (!(await videoOk("camera"))) return;
      try { const st = await navigator.mediaDevices.getUserMedia({ video: true }); st.getTracks().forEach(t => t.stop()); }   // a pergunta do Android
      catch (e) { if (e && e.name !== "NotAllowedError") A().toast("A câmera não abriu: " + (e.message || e)); return; }
      try { await VyNative.nativeVoice.camera(true, V.facing || "user"); V.camPub = { native: true }; V.camCount = 2; }
      catch (e) { V.camPub = null; A().toast(e.message || "A câmera não abriu."); }
    }
    await pushState(); render();
  }
  /** v6.16: câmera no Tencent — a captura é nossa (720p, frente/traseira; v6.92: VyMedia.openCamera), o Tencent envia. */
  async function toggleTrtcCamera() {
    const T = V.trtc;
    if (V.camPub) { V.camPub = null; await T.stopCamera(); }
    else {
      if (!trtcMediaOk("camera")) return;
      let mst = null;
      try {
        mst = await VyMedia.openCamera({ facingMode: V.facing });   // v6.92
        V.facing = VyMedia.facingOf(mst) || V.facing;
        V.camCount = (await VyMedia.cameras()).length;
        const track = await T.startCamera(mst);
        if (V.trtc !== T) { mst.stop(); return; }
        V.camPub = { track };
      } catch (e) { VyMedia.releaseCamera(mst); V.camPub = null; if (e && e.name !== "NotAllowedError") A().toast(e.message || "A câmera não abriu."); }
    }
    await pushState(); render();
  }
  /** v6.8: troca a câmera (frente ↔ traseira no celular; a próxima webcam no PC) sem sair da sala. */
  async function switchCamera() {
    if (V.nv && V.camPub) {   // v6.96
      V.facing = V.facing === "environment" ? "user" : "environment";
      VyNative.nativeVoice.switchCamera(V.facing);
      A().toast(V.facing === "environment" ? "Câmera traseira" : "Câmera da frente", true); render(); return;
    }
    const t = V.camPub && V.camPub.track; if (!t) return;
    if (V.trtc) {   // v6.16
      try {
        const cams = await VyMedia.cameras(), old = t.mediaStreamTrack;
        let extra;
        if (VyMedia.touch() || cams.length < 2) extra = { facingMode: V.facing === "environment" ? "user" : "environment" };
        else { const cur = old.getSettings().deviceId; const i = cams.findIndex(c => c.deviceId === cur); extra = { deviceId: { exact: cams[(i + 1) % cams.length].deviceId } }; }
        old.stop();   // no celular, duas câmeras ao mesmo tempo costumam falhar
        const mst = await VyMedia.openCamera(extra.deviceId ? { deviceId: extra.deviceId.exact } : { facingMode: extra.facingMode });   // v6.92
        V.camPub = { track: await V.trtc.replaceCamera(mst) };
        V.facing = VyMedia.facingOf(mst) || (extra.facingMode || "user");
        A().toast(V.facing === "environment" ? "Câmera traseira" : "Câmera da frente", true);
      } catch (e) {
        A().toast("Não foi possível trocar a câmera: " + (e.message || e));
        if (V.trtc && t.mediaStreamTrack.readyState === "ended") { V.camPub = null; await V.trtc.stopCamera(); await pushState(); }
      }
      render(); return;
    }
    const res = V.LK.VideoPresets.h720.resolution;
    try {
      const cams = await VyMedia.cameras();
      // v6.92: solta a câmera atual ANTES de abrir a outra (o Android só abre uma) e abre com tentativas
      const old = t.mediaStreamTrack;
      if (VyMedia.touch() || cams.length < 2) {
        const next = V.facing === "environment" ? "user" : "environment";
        try { old.stop(); } catch (e) {}
        await t.replaceTrack(await VyMedia.openCamera({ facingMode: next, width: res.width, height: res.height }));
        V.facing = VyMedia.facingOf(t.mediaStreamTrack) || next;
      } else {
        const cur = old.getSettings().deviceId;
        const i = cams.findIndex(c => c.deviceId === cur);
        try { old.stop(); } catch (e) {}
        await t.replaceTrack(await VyMedia.openCamera({ deviceId: cams[(i + 1) % cams.length].deviceId, width: res.width, height: res.height }));
        V.facing = VyMedia.facingOf(t.mediaStreamTrack) || "user";
      }
      A().toast(V.facing === "environment" ? "Câmera traseira" : "Câmera da frente", true);
    } catch (e) {
      A().toast(e.message || "Não foi possível trocar a câmera.");
      // v6.92: a câmera antiga já foi solta e a nova não abriu → desliga a câmera (em vez de ficar uma imagem parada)
      if (V.camPub && V.camPub.track && V.camPub.track.mediaStreamTrack.readyState === "ended") {
        const tr = V.camPub.track; V.camPub = null;
        try { await V.room.localParticipant.unpublishTrack(tr, true); } catch (x) {}
        await pushState();
      }
    }
    render();
  }
  async function toggleScreen() {
    const LK = V.LK; if (!V.room && !V.trtc) return;
    if (V.screenPub) { await stopScreen(); return; }
    if (V.room && !V.trtc && window.VyNative && VyNative.canLiveScreen && !V.liveScreenOff) { notice(null); if (await startLiveScreen()) return; }   // v6.94
    if (!navigator.mediaDevices.getDisplayMedia) { A().toast("Este navegador não transmite a tela."); return; }
    notice(null);
    if (V.trtc && !trtcMediaOk("screen")) return;   // v6.16
    const rep = await shareDialog();   // v5.11: som e tipo antes de começar • v6.79: devolve o que o PC/internet aguentam (ou null)
    if (rep === false) return;
    if (!V.trtc && !(await videoOk("screen"))) return;
    // v6.79: qualidade automática — começa na melhor que este PC e esta internet aguentam e pode subir até o teto do plano
    const smode = V.mode === "game" ? "game" : "text";
    V.quality = ceilingQ(smode, rep).id;
    const q = startQ(smode, rep);
    let media;
    try { media = await navigator.mediaDevices.getDisplayMedia({ video: { width: { ideal: q.w, max: q.w }, height: { ideal: q.h, max: q.h }, frameRate: { ideal: q.fps, max: q.fps } }, audio: V.shareAudio, selfBrowserSurface: "exclude", surfaceSwitching: "include" }); }
    catch (e) { if (e && e.name !== "NotAllowedError") A().toast("Não foi possível compartilhar a tela: " + e.message); return; }
    const vt = media.getVideoTracks()[0], at = media.getAudioTracks()[0];
    V.screenStarting = true; render();   // v7.03: "Preparando a sua transmissão…" até entrar no ar
    const game = V.mode === "game";   // v6.9: jogo = fluido; texto = nítido
    // v6.77: sempre "motion". Com "detail" o navegador entra no modo de tela e SEGURA os quadros (VP9 caía para 5–16 por
    // segundo mesmo com PC e internet sobrando — medido no Chromium); a nitidez do texto vem de "manter a resolução".
    const hint = "motion";
    try { vt.contentHint = hint; } catch (e) {}
    if (V.trtc) return startTrtcScreen(media, vt, at, q, game);   // v6.16
    const sp =LK.ScreenSharePresets && LK.ScreenSharePresets.h720fps15;   // v6.0: camada menor para quem não tem "assistir em HD"
    const base = { source: LK.Track.Source.ScreenShare, name: "screen", videoEncoding: { maxBitrate: q.kbps * 1000, maxFramerate: q.fps },
                   degradationPreference: game ? "balanced" : "maintain-resolution" };   // v6.77: jogo equilibra (quadros e resolução); texto segura a resolução
    const simul = { simulcast: !!sp, screenShareSimulcastLayers: sp ? [sp] : undefined };
    const vp8 = Object.assign({}, base, simul, { videoCodec: "vp8" });
    const h264 = Object.assign({}, base, simul, { videoCodec: "h264" });   // v6.10: jogo em H.264 quando a placa de vídeo codifica
    const vp9 = Object.assign({}, base, { videoCodec: "vp9", scalabilityMode: "L1T3", backupCodec: { codec: "vp8" } });   // v6.9: texto em VP9; sem VP9 → cópia em VP8 • v6.77: L1T3 (uma resolução, 3 camadas de quadros)
    // texto: VP9 (nítido); a placa de vídeo é usada sozinha quando codifica VP9
    // v6.85: no celular nunca VP9 (o WebView codifica VP9 no processador — esquentava e travava): H.264 do chip ou VP8
    const tries = inApp() ? ((await hwH264(q)) ? [h264, vp8] : [vp8]) : game ? ((await hwH264(q)) ? [h264, vp8] : [vp8]) : [vp9, vp8];
    V.capsSt = {};   // v6.76: escada (desce/sobe) começa do zero
    try {
      V.screenPub = null; V.screenCodec = "";
      let err = null;
      for (const o of tries) { try { V.screenPub = await V.room.localParticipant.publishTrack(vt, o); V.screenCodec = o.videoCodec; break; } catch (e) { err = e; } }
      if (!V.screenPub) throw err || new Error("codec indisponível");
      V.liveQ = q.id;
      try { vt.contentHint = hint; } catch (e) {}   // v6.77: continua "motion" (antes voltava para "detail" e os quadros caíam)
      // som da aba/janela/tela (o navegador pergunta "compartilhar áudio")
      if (at) V.screenAudioPub = await V.room.localParticipant.publishTrack(at, { source: LK.Track.Source.ScreenShareAudio, name: "screen-audio", dtx: false, red: false, forceStereo: true, audioPreset: { maxBitrate: 96000 } });
    } catch (e) { media.getTracks().forEach(t => t.stop()); V.screenPub = null; V.screenStarting = false; A().toast("Não foi possível transmitir a tela: " + e.message); await pushState(); render(); return; }
    V.screenStarting = false;
    const pub = V.screenPub;
    V.screenPaused = false;
    // v6.9: a captura acabou sem você clicar em "Parar" (janela fechada, aba fechada...) → oferece transmitir de novo
    vt.onended = () => { const was = V.screenPub === pub; stopScreen(); if (was) notice("A transmissão da sua tela parou.", "Transmitir de novo", toggleScreen); };
    watchStall(vt, pub);
    watchLoad(pub);   // v6.10
    let surface = ""; try { surface = vt.getSettings().displaySurface || ""; } catch (e) {}
    if (surface === "window") A().toast("Dica: se minimizar a janela transmitida, a imagem pausa para todos. Para nunca pausar, transmita a tela inteira ou uma aba.");
    if (A().streamTip) A().streamTip(true);   // v7.87: de vez em quando, a dica do app (Windows/Android)
    await pushState(); render();
  }
  // ── v6.94: tela nativa do app Android ──
  // O celular entra na sala como "….tela" (igual ao app do Windows) e codifica no chip de vídeo (H.264). A página só
  // pede ao servidor o endereço da sala e um passe que só publica a tela (1 h) e entrega ao app — nenhum segredo aqui.
  // Quem assiste já entende "….tela" desde a v6.55. Salas no Tencent e APKs antigos seguem o caminho da v6.84.
  function nativeQ(mode) {   // o chip aguenta mais que o WebView: até 1080p, no máximo 30 quadros (celular e internet móvel)
    const ok = QUALITIES.filter(x => x.fps <= 30 && !qLocked(x));
    const pref = mode === "game" ? ["1080p30", "720p30", "540p30"] : ["1080p15", "720p30", "540p30"];
    for (const id of pref) { const q = ok.find(x => x.id === id); if (q) return q; }
    return ok[0] || QUALITIES[0];
  }
  /** true = resolvido aqui (transmitindo, cancelado ou recusado com motivo); false = usar o caminho antigo */
  function liveShareDialog() {
    if (V.skipShareAsk) return Promise.resolve(true);   // v7.64: a tela nativa da sala já perguntou (tipo de transmissão e o aviso)
    return new Promise(res => {
      const html = '<p class="muted">O Android pergunta em seguida. Todos na sala veem o que aparecer no celular — inclusive avisos e mensagens. A qualidade é automática.</p>' +
        '<div class="smode"><label><input type="radio" name="smode" value="text"' + (V.mode !== "game" ? " checked" : "") + '><span><b>Texto e apps</b><small>imagem sempre nítida</small></span></label>' +
        '<label><input type="radio" name="smode" value="game"' + (V.mode === "game" ? " checked" : "") + '><span><b>Jogo e vídeo</b><small>movimento mais fluido</small></span></label></div>';
      let done = false; const fin = v => { if (!done) { done = true; res(v); } };
      const back = A().modal("Transmitir a tela do celular", html, [{ text: "Cancelar", cls: "link", onClick: () => fin(false) },
        { text: "Transmitir", cls: "primary", onClick: b => { const m = b.querySelector("input[name=smode]:checked"); if (m) V.mode = m.value; savePrefs(); fin(true); } }]);
      new MutationObserver((_, o) => { if (!back.isConnected) { o.disconnect(); fin(false); } }).observe(document.body, { childList: true });
    });
  }
  async function startLiveScreen() {
    if (!(await liveShareDialog())) return true;
    if (!(await videoOk("screen"))) return true;
    const ch = V.channel; if (!ch) return true;
    let pass;
    try { pass = await Api.get("/api/voice/channels/" + ch.id + "/native-screen"); }
    catch (e) {
      // plano, silenciado, sala Ausente: o caminho antigo daria o mesmo "não" — avisa e para
      if (e && e.status === 403 && !/desligada/.test(e.message || "")) { A().toast(e.message || "Transmitir a tela não está liberado agora."); return true; }
      return false;   // tela nativa desligada no servidor ou sala ainda não está no servidor próprio → caminho antigo
    }
    if (!pass || !pass.url || !pass.token || V.channel !== ch || V.screenPub) return true;
    const q = nativeQ(V.mode === "game" ? "game" : "text");
    V.screenPub = { native: true, starting: true }; V.screenAudioPub = null; V.screenPaused = false; V.liveQ = q.id; V.screenCodec = "";
    render();
    try {
      const r = await VyNative.liveScreen.start({ url: pass.url, token: pass.token, maxLong: q.w, fps: q.fps, kbps: Math.min(q.kbps, 5000) });
      if (V.channel !== ch || !V.screenPub || !V.screenPub.native) { VyNative.liveScreen.stop(); return true; }   // saiu da sala enquanto o Android perguntava
      V.screenPub = { native: true }; V.screenCodec = (r && r.codec) || "";
      if (window.VyNative) VyNative.haptic("confirm");
    } catch (e) {
      if (V.screenPub && V.screenPub.native) V.screenPub = null;
      V.liveQ = null; render();
      if (e && e.code === "DENIED") return true;   // tocou em "Cancelar" na pergunta do Android
      if (e && e.code === "BUSY") { A().toast(e.message); return true; }
      A().toast("A tela nativa não começou (" + ((e && e.message) || "erro") + "). Usando o modo antigo.");
      V.liveScreenOff = true;   // até sair da sala: o modo antigo (v6.84)
      return false;
    }
    await pushState(); render();
    return true;
  }
  if (window.VyNative && VyNative.canLiveScreen) {
    VyNative.liveScreen.on(d => {
      if (!V.screenPub || !V.screenPub.native || V.screenPub.starting) return;
      if (d.state === "reconnecting") { V.screenPub.recon = true; render(); return; }
      if (d.state === "live") { V.screenPub.recon = false; render(); return; }
      if (d.state === "stopped") {
        V.screenPub = null; V.liveQ = null; pushState(); render();
        if (d.reason === "user") A().toast("Você parou a transmissão da tela.", true);
        else notice("A transmissão da sua tela parou.", "Transmitir de novo", toggleScreen);
      }
    });
  }
  /** v6.16: sua tela no Tencent (como a "segunda imagem", igual ao app); o som vai pela sala do som das telas. */
  async function startTrtcScreen(media, vt, at, q, game) {
    const T = V.trtc;
    try {
      const track = await T.startScreen(vt, q, game, at && !V.sa ? at : null);
      if (V.trtc !== T) { media.getTracks().forEach(t => t.stop()); return; }
      V.screenPub = { track }; V.screenAudioPub = null; V.liveQ = q.id; V.screenCodec = "";
      if (at && V.sa) {
        try { V.screenAudioPub = await V.sa.publish(at); }
        catch (e) { A().toast("O som da tela não pôde ser enviado: " + (e.message || e)); }
      } else if (at) {
        // sem a sala do som das telas: o som foi junto pelo Tencent (liga/desliga pelo próprio Tencent)
        const st = { isMuted: false, track: { stop: () => at.stop() } };
        st.mute = async () => { await T.trtc.updateScreenShare({ muteSystemAudio: true }); st.isMuted = true; };
        st.unmute = async () => { await T.trtc.updateScreenShare({ muteSystemAudio: false }); st.isMuted = false; };
        V.screenAudioPub = st;
      }
    } catch (e) { media.getTracks().forEach(t => t.stop()); V.screenPub = null; A().toast("Não foi possível transmitir a tela: " + (e.message || e)); await pushState(); render(); return; }
    const pub = V.screenPub;
    V.screenPaused = false;
    vt.onended = () => { const was = V.screenPub === pub; stopScreen(); if (was) notice("A transmissão da sua tela parou.", "Transmitir de novo", toggleScreen); };
    let surface = ""; try { surface = vt.getSettings().displaySurface || ""; } catch (e) {}
    if (surface === "window") A().toast("Dica: se minimizar a janela transmitida, a imagem pausa para todos. Para nunca pausar, transmita a tela inteira ou uma aba.");
    await pushState(); render();
  }
  /** v6.10: a placa de vídeo codifica H.264 nesse tamanho? ("powerEfficient" = hardware: NVENC, AMF, Quick Sync). Na dúvida, não. */
  async function hwH264(q) {
    if (window.VyCaps) return VyCaps.hwEncode("h264", q.w, q.h, q.fps, q.kbps);   // v6.76
    try {
      const caps = window.RTCRtpSender && RTCRtpSender.getCapabilities && RTCRtpSender.getCapabilities("video");
      if (!caps || !caps.codecs.some(c => /h264/i.test(c.mimeType))) return false;
      if (!navigator.mediaCapabilities || !navigator.mediaCapabilities.encodingInfo) return false;
      const r = await navigator.mediaCapabilities.encodingInfo({ type: "webrtc", video: { contentType: "video/H264", width: q.w, height: q.h, bitrate: q.kbps * 1000, framerate: q.fps } });
      return !!(r && r.supported && r.powerEfficient);
    } catch (e) { return false; }
  }
  /**
   * v6.10: o PC não dá conta de codificar ("limitado pelo processador" e os quadros caem) por ~9 s seguidos:
   * em 60 fps desce para 30 fps sozinho (só nesta transmissão) e avisa; em 30 fps só avisa uma vez.
   */
  /** v6.15: o que está saindo de verdade (resolução e quadros medidos), com o motivo quando algo segura. */
  /** v6.77: detalhes do que sai (para descobrir por que os quadros caem): codificador, camadas e o motivo. */
  function outTip(top) {
    const r = top.qualityLimitationReason || "none", d = top.qualityLimitationDurations || {};
    return "O que está saindo de verdade" + "\nCodec: " + (V.screenCodec || "?").toUpperCase() + (top.scalabilityMode ? " • " + top.scalabilityMode : "") +
      "\nCodificador: " + (top.encoderImplementation || "?") + (top.powerEfficientEncoder ? " (placa de vídeo)" : top.powerEfficientEncoder === false ? " (processador)" : "") +
      "\nLimite agora: " + (r === "cpu" ? "processador" : r === "bandwidth" ? "internet" : r === "none" ? "nenhum" : r) +
      (d.cpu || d.bandwidth ? "\nTempo limitado: processador " + Math.round(d.cpu || 0) + " s • internet " + Math.round(d.bandwidth || 0) + " s" : "") +
      (top.targetBitrate ? "\nAlvo: " + Math.round(top.targetBitrate / 1000) + " kbit/s" : "");
  }
  function outText(top) {
    if (!top || !top.frameWidth) return "";
    const why = top.qualityLimitationReason === "bandwidth" ? " • limitado pela internet" : top.qualityLimitationReason === "cpu" ? " • limitado pelo PC" : "";
    return "Saindo: " + top.frameWidth + "×" + top.frameHeight + " • " + Math.round(top.framesPerSecond || 0) + " fps" + why;
  }
  /**
   * v6.76: escada de qualidade durante a transmissão (a cada 3 s, pelo que o navegador mede de verdade):
   *  • o PC não dá conta (quadros caindo, "limitado pelo processador") ou a internet não aguenta → desce um degrau;
   *  • depois de ~1 min sem limite e com folga de internet → sobe um degrau, até a qualidade que você escolheu.
   */
  /**
   * v6.79 (web): ninguém escolhe qualidade. Teto = a melhor que o plano libera (na ordem do tipo: texto quer resolução,
   * jogo quer quadros) sem passar do que a tela mostra; começo = a melhor que o teste deste PC e desta internet aprovou.
   * Durante a transmissão a escada desce quando não dá conta e sobe sozinha até o teto quando sobra folga.
   */
  const pxr = q => q.w * q.h * q.fps;
  // v6.85: no app Android a tela do celular vai no máximo em 720p • 30 fps (mais que isso pesa no celular e a internet móvel não leva)
  const inApp = () => !!(window.VyNative && VyNative.isApp);
  function appCap(q) {
    if (!inApp() || !q || (q.h <= 720 && q.fps <= 30)) return q;
    return QUALITIES.filter(x => x.h <= 720 && x.fps <= 30 && pxr(x) <= pxr(q) && !qLocked(x)).sort((a, b) => pxr(b) - pxr(a))[0] || QUALITIES[0];
  }
  function ceilingQ(mode, rep) { const VC = window.VyCaps; return appCap(VC ? VC.ceiling(QUALITIES, mode, rep, qLocked) : (QUALITIES.filter(q => !qLocked(q)).pop() || QUALITIES[0])); }
  function startQ(mode, rep) { const VC = window.VyCaps; return appCap(VC ? VC.start(QUALITIES, mode, rep, qLocked, extraKbps) : ceilingQ(mode, rep)); }
  function ladderOf(mode) { const VC = window.VyCaps; return VC ? VC.preference(mode, QUALITIES).filter(q => !qLocked(q)) : QUALITIES; }
  function stepDown(cur, mode) {   // o próximo mais leve (menos pixels por segundo) na ordem do modo
    const pr = q => q.w * q.h * q.fps;
    return ladderOf(mode).filter(q => pr(q) < pr(cur) * 0.9 && q.kbps <= cur.kbps).sort((a, b) => pr(b) - pr(a))[0] || null;
  }
  function stepUp(cur, chosen, mode) { return window.VyCaps ? VyCaps.stepUp(QUALITIES, cur, chosen, mode, qLocked) : null; }   // v6.79: em caps.js (testado)
  function watchLoad(pub) {
    const VC = window.VyCaps; let warned = false;
    const iv = setInterval(async () => {
      if (V.screenPub !== pub) { clearInterval(iv); return; }
      const s = pub.track && pub.track.sender; if (!s || V.screenPaused) return;
      let top = null, avail = 0;
      try { (await s.getStats()).forEach(r => {
        if (r.type === "outbound-rtp" && (r.kind === "video" || r.mediaType === "video") && (!top || (r.frameWidth || 0) > (top.frameWidth || 0))) top = r;
        else if (r.type === "candidate-pair" && r.nominated && r.state === "succeeded" && r.availableOutgoingBitrate) avail = Math.round(r.availableOutgoingBitrate / 1000);
      }); } catch (e) { return; }
      if (!top) return;
      V.outDiag = outText(top) + " | " + outTip(top).replace(/\n/g, " | ");   // v6.79: não aparece na tela (só para diagnóstico no console: VyVoice.diag())
      const mode = V.mode === "game" ? "game" : "text", fps = top.framesPerSecond || 0;
      if (!VC) return;   // caps.js não carregou: fica na qualidade de começo
      // v6.79: o teto acompanha o plano (mudou no meio → desce na hora se passou)
      const chosen = ceilingQ(mode, VC.cached ? VC.cached() : null); V.quality = chosen.id;
      let cur = qOf(V.liveQ || V.quality);
      if (pxr(cur) > pxr(chosen) * 1.05 || qLocked(cur)) { await setQuality(chosen.id, true); return; }
      const up = cur.id !== chosen.id ? stepUp(cur, chosen, mode) : null;
      const st = V.capsSt || (V.capsSt = {});
      const act = VC.ladderStep(st, { reason: top.qualityLimitationReason || "none", fps, targetFps: cur.fps, targetKbps: cur.kbps, availKbps: avail }, up ? up.kbps + extraKbps(up) : 0);
      if (act === "down") {
        const d = stepDown(cur, mode);
        if (d) await setQuality(d.id, true);   // v6.79: ajuste silencioso (volta a subir sozinho quando melhorar)
        else if (!warned) { warned = true; A().toast((st.why === "net" ? "A sua internet" : "O seu PC") + " está no limite para transmitir. " + (st.why === "net" ? "Pause downloads e, se puder, use cabo." : "Feche programas pesados.")); }
      } else if (act === "up" && up) await setQuality(up.id, true);
    }, 3000);
  }
  /** v6.9: a captura parou de mandar imagem (janela minimizada, programa travado) → quem assiste vê "tela pausada". */
  function watchStall(vt, pub) {
    let timer = 0;
    vt.onmute = () => {
      clearTimeout(timer);
      timer = setTimeout(async () => {
        if (!vt.muted || V.screenPub !== pub) return;
        try { await pub.mute(); } catch (e) {}
        V.screenPaused = true; render();
      }, 1500);
    };
    vt.onunmute = async () => {
      clearTimeout(timer);
      if (V.screenPub !== pub || !V.screenPaused) return;
      try { await pub.unmute(); } catch (e) {}
      V.screenPaused = false; render();
    };
  }
  /** v6.9: aviso com botão no topo da sala (o clique libera escolher a tela de novo). null = esconde. */
  let noticeTimer = 0;
  function notice(text, btn, fn) {
    clearTimeout(noticeTimer);
    const el = $("#vStatus"); if (!el) return;
    if (!text) { if (el.querySelector(".vnotice")) el.textContent = ""; return; }
    el.innerHTML = '<span class="vnotice"><span>' + esc(text) + '</span><button>' + esc(btn) + '</button><button class="x" title="Fechar">✕</button></span>';
    el.querySelector(".vnotice button:not(.x)").onclick = () => { notice(null); fn(); };
    el.querySelector(".vnotice .x").onclick = () => notice(null);
    noticeTimer = setTimeout(() => notice(null), 20000);
  }
  /**
   * v6.9: qualidade de cada vídeo que você recebe. Tela: a melhor (a menor sem "assistir em HD").
   * Câmeras: a melhor em tela grande ou com poucas; média com muitas; baixa na miniatura.
   */
  const vq = new WeakMap();
  function syncVideoQuality(focusKey) {
    if (V.trtc) { syncTrtcVideo(); return; }   // v6.16
    if (!V.room || !V.video || !V.LK.VideoQuality) return;
    const VQ = V.LK.VideoQuality, S = V.LK.Track.Source, vids = [];
    for (const p of V.room.remoteParticipants.values()) for (const pub of (p.videoTrackPublications ? p.videoTrackPublications.values() : [])) if (pub.isSubscribed) vids.push([p, pub]);
    const cams = vids.filter(([, pub]) => pub.source !== S.ScreenShare).length;
    const mini = !V.viewing;
    for (const [p, pub] of vids) {
      const screen = pub.source === S.ScreenShare;
      let q = VQ.HIGH;
      const svc = screen && isVp9(pub), free = !!(V.ent && V.ent.watchHQ === false);
      if (free) q = svc ? VQ.HIGH : VQ.LOW;   // v6.20: VP9 (modo Texto) — ver isVp9()
      const ra = screen && V.recvAdj ? V.recvAdj.get(p.identity) : null;   // v6.76: o seu PC/internet pediu a camada leve
      if (ra && ra.low) { q = VQ.LOW; if (svc && typeof pub.setVideoFPS === "function" && vfps.get(pub) !== 15) { vfps.set(pub, 15); try { pub.setVideoFPS(15); } catch (e) {} } }
      else if (!screen && mini) q = VQ.LOW;
      if (svc && typeof pub.setVideoFPS === "function" && vfps.get(pub) !== (free ? 15 : 60)) { vfps.set(pub, free ? 15 : 60); try { pub.setVideoFPS(free ? 15 : 60); } catch (e) {} }
      else if (!screen && focusKey !== "p:" + p.identity && cams > 4) q = VQ.MEDIUM;   // v7.54: até 4 câmeras todas na melhor
      // v6.10: câmera que não aparece (sala em miniatura, aba escondida) não é recebida nem desenhada — continua assinada e volta na hora.
      // A tela que você assiste nunca para por isso.
      if (!screen && pub.setEnabled) { const on = !mini && document.visibilityState !== "hidden"; if (pub.isEnabled !== on) { try { pub.setEnabled(on); } catch (e) {} } }
      // v7.17.1: aba escondida há mais de 10 s (você foi jogar ou trocou de aba) → a imagem da tela também para; o SOM da tela e a voz continuam
      if (screen && pub.setEnabled) { const on = !V.bgPaused; if (pub.isEnabled !== on) { try { pub.setEnabled(on); } catch (e) {} } }
      if (vq.get(pub) === q) continue;
      vq.set(pub, q);
      try { pub.setVideoQuality(q); } catch (e) {}
    }
  }
  let bgTimer = 0;
  document.addEventListener("visibilitychange", () => {
    clearTimeout(bgTimer);
    if (document.visibilityState === "hidden") bgTimer = setTimeout(() => { V.bgPaused = true; V.inPrev && V.inPrev.clear(); syncVideoQuality(V.focus === "grid" ? "" : V.focus || ""); }, 10000);   // v7.17.1
    else if (V.bgPaused) { V.bgPaused = false; V.inPrev && V.inPrev.clear(); if (V.recvAdj) V.recvAdj.clear(); }
    syncVideoQuality(V.focus === "grid" ? "" : V.focus || "");
  });
  const vfps = new WeakMap();
  /**
   * v6.20: a tela em VP9 (modo "Texto e código") vai em camadas de resolução inteira, 1/2 e 1/4 — sem "assistir em alta",
   * a camada baixa de uma tela 1080p chegava em ~270p (ilegível). Agora vem a resolução inteira limitada a 15 quadros por
   * segundo (o mesmo combinado da camada baixa das outras telas: 720p a 15 fps).
   */
  function isVp9(pub) { const m = String((pub && (pub.mimeType || (pub.trackInfo && pub.trackInfo.mimeType))) || "").toLowerCase(); return m.includes("vp9") || m.includes("av1"); }

  // ── v6.20: o que está chegando de verdade de cada tela que você assiste (a cada 2 s), com o motivo quando piora ──
  const nf = n => n.toFixed(1).replace(".", ",");
  function inqHtml(id) {
    const i = V.inq.get(id) || { text: "", tip: "", bad: false };
    return '<span class="inq' + (i.bad ? " bad" : "") + '" title="' + esc(i.tip) + '">' + esc(i.text) + "</span>";
  }
  function inqText(w, h, fps, mbps, why) { return "Chegando: " + w + "×" + h + " • " + fps + " fps • " + nf(Math.max(0, mbps)) + " Mbps" + (why ? " • " + why : ""); }
  function inqHint(why) {
    return why.startsWith("a sua") ? "\n\nUse cabo no lugar do Wi-Fi e pause downloads em outros aparelhos."
      : why.startsWith("reduzido") ? "\n\nO servidor mandou uma qualidade menor porque a sua internet (ou a de quem transmite) não aguentou a maior." : "";
  }
  async function recvLk(id) {
    const pub = screenPubOf(id);   // v6.55: também a tela nativa
    const rc = pub && pub.track && pub.track.receiver;
    if (!rc || typeof rc.getStats !== "function") return null;
    let r = null; const codecs = new Map();
    try { (await rc.getStats()).forEach(x => { if (x.type === "inbound-rtp" && (x.kind === "video" || x.mediaType === "video")) r = x; else if (x.type === "codec") codecs.set(x.id, x); }); } catch (e) { return null; }
    if (!r || !r.frameWidth) return null;
    const now = performance.now(), last = V.inPrev.get(id);
    V.inPrev.set(id, { t: now, b: r.bytesReceived || 0, lost: r.packetsLost || 0, got: r.packetsReceived || 0 });
    if (!last || now <= last.t) return null;
    const mbps = ((r.bytesReceived || 0) - last.b) * 8 / ((now - last.t) * 1000);
    const dl = Math.max(0, (r.packetsLost || 0) - last.lost), dg = Math.max(0, (r.packetsReceived || 0) - last.got);
    const loss = dl + dg > 0 ? dl * 100 / (dl + dg) : 0;
    const dim = pub.dimensions || {}, sentW = dim.width || 0, sentH = dim.height || 0;
    const free = !!(V.ent && V.ent.watchHQ === false), smaller = sentW > 0 && r.frameWidth < sentW * 0.9;
    const why = loss >= 3 ? "a sua internet está perdendo " + Math.round(loss) + "% dos pacotes"
      : free && (smaller || isVp9(pub)) ? "plano grátis (💎 Premium assiste em alta)"
      : smaller ? "reduzido para caber na internet (a sua ou a de quem transmite)" : "";
    const c = codecs.get(r.codecId), codec = c && c.mimeType ? c.mimeType.split("/")[1] : "";
    // v6.76: o seu PC não está conseguindo mostrar (descarta/congela) ou a internet perde pacotes → camada leve por um tempo
    let adj = "";
    const dp = V.room.remoteParticipants.get(id), native = !(dp && dp.getTrackPublication && dp.getTrackPublication(V.LK.Track.Source.ScreenShare) === pub);   // a tela nativa já tem a camada leve dela (v6.58)
    if (window.VyCaps && !native && !V.bgPaused && !(V.ent && V.ent.watchHQ === false)) {   // v7.17.1: pausada de propósito não conta
      const ra = V.recvAdj.get(id) || {}; V.recvAdj.set(id, ra);
      const act = VyCaps.recvStep(ra, { decoded: r.framesDecoded || 0, dropped: r.framesDropped || 0, freezes: r.freezeCount || 0, loss }, performance.now());
      if (act) { vq.delete(pub); syncVideoQuality(V.focus === "grid" ? "" : V.focus || ""); }   // v6.79: ajuste silencioso
      if (ra.low) adj = ra.why === "pc" ? "mais leve para o seu PC não travar" : "mais leve: a sua internet está perdendo pacotes";
    }
    const why2 = adj || why;
    return { text: inqText(r.frameWidth, r.frameHeight, Math.round(r.framesPerSecond || 0), mbps, why2), bad: !!why2,
      tip: (why ? "⚠ " + why[0].toUpperCase() + why.slice(1) + "\n\n" : "") + "O que está chegando de verdade para você" + (sentW ? "\nEnviado: " + sentW + "×" + sentH : "") + (codec ? " • " + codec.toUpperCase() : "") +
        "\nPerda: " + nf(loss) + "% • variação: " + Math.round((r.jitter || 0) * 1000) + " ms" +
        "\nDecodificador: " + (r.decoderImplementation || "?") + (r.powerEfficientDecoder ? " (placa de vídeo)" : "") + " • quadros descartados: " + (r.framesDropped || 0) + " • congelou: " + (r.freezeCount || 0) + "×" + inqHint(why) };
  }
  function recvTrtc(id) {
    const st = V.trtc && V.trtc.recvStats ? V.trtc.recvStats(id) : null;
    if (!st) return null;
    const why = st.downLoss >= 5 ? "a sua internet está perdendo " + Math.round(st.downLoss) + "% dos pacotes" : "";
    return { text: inqText(st.w, st.h, st.fps, st.kbps / 1000, why), bad: !!why, tip: (why ? "⚠ " + why[0].toUpperCase() + why.slice(1) + "\n\n" : "") + "O que está chegando de verdade para você (Tencent)\nPerda: " + st.downLoss + "%" + inqHint(why) };
  }
  setInterval(async () => {
    if ((!V.room && !V.trtc) || !V.watching.size) { if (V.inq.size) { V.inq.clear(); V.inPrev.clear(); V.recvAdj.clear(); } return; }
    for (const id of [...V.inq.keys()]) if (!V.watching.has(id)) { V.inq.delete(id); V.inPrev.delete(id); V.recvAdj.delete(id); }
    for (const id of V.watching) {
      // v6.79: na web o que chega não aparece mais na tela; a medida continua para ajustar sozinho (VyVoice.diag() mostra)
      const info = V.trtc ? recvTrtc(id) : await recvLk(id);
      if (info) V.inq.set(id, info);
    }
  }, 2000);
  /** v5.11: VPS no limite → câmera e tela não rodam no servidor próprio agora (no app, a sala vai para o Tencent). */
  async function videoOk(kind) {
    try {
      const r = await Api.get("/api/voice/channels/" + V.channel.id + "/video-ok" + (kind ? "?kind=" + kind : ""));
      if (r && r.ok === false) {
        A().toast((r.reason || "O servidor de vídeo está cheio agora") + (r.upgrade ? ". Com o 💎 Premium dá para transmitir mesmo assim (pelo app)." : ". Tente de novo em alguns minutos ou use o app para Windows."));
        if (r.upgrade && A().openPremium) setTimeout(() => A().openPremium(), 600);
        return false;
      }
    } catch (e) {}
    return true;
  }
  /**
   * v6.76: antes de transmitir, o navegador mede o que este PC e esta internet aguentam de verdade (placa de vídeo,
   * processador, tela e upload enviando dados para o servidor) e cada qualidade ganha um selo; a melhor que aguenta vem
   * marcada. Dá para escolher outra (com o aviso do que pode acontecer).
   */
  const extraKbps = q => 120 + (q.h > 720 || q.fps > 30 ? 1500 : 0);   // som + a camada menor (720p 15) para quem não assiste em HD
  function capsMeasure(force, mode) {
    const VC = window.VyCaps; if (!VC) return Promise.resolve(null);
    const tok = window.Vy && Vy.Session && Vy.Session.token;
    return VC.measure({ force, mode, upload: { url: "/api/net/up", headers: Object.assign({ "X-Vyron-Version": "6.79.0-web" }, tok ? { Authorization: "Bearer " + tok } : {}) } }).catch(() => null);
  }
  function capsSummary(r) {
    if (!r) return "";
    const VC = window.VyCaps, hw = r.hw.h264 || r.hw.vp9;
    return "Seu PC: " + (hw ? "placa de vídeo codifica " + [r.hw.h264 ? "H.264" : "", r.hw.vp9 ? "VP9" : ""].filter(Boolean).join(" e ") + " ✓" : "sem codificação pela placa de vídeo (usa o processador)") +
      " • " + r.cores + " núcleos • tela " + r.screen.w + "×" + r.screen.h + " " + r.screen.hz + " Hz • " +
      (r.upKbps ? "internet envia ~" + VC.fmtM(r.upKbps) + " Mbps (medido agora)" : "não deu para medir a internet") +
      Object.entries(r.probe || {}).filter(([, p]) => p).map(([c, p]) => " • teste " + c.toUpperCase() + ": " + p.fps + " quadros/s em 1080p" + (p.hw ? " (placa de vídeo)" : "")).join("");
  }
  /**
   * v6.79: só o tipo (texto/jogo) e o som. A medição do PC e da internet (v6.76/6.77) roda escondida enquanto a janela
   * está aberta; "Transmitir" espera ela terminar (no máximo ~8 s). Devolve false (cancelou) ou a medida (ou null).
   */
  function shareDialog() {
    return new Promise(res => {
      const VC = window.VyCaps;
      const html = '<p class="muted">Depois o navegador pergunta qual tela, janela ou aba. A qualidade é automática: a melhor que o seu PC, a sua internet e o seu plano aguentam.</p>' +
        '<div class="smode"><label><input type="radio" name="smode" value="text"' + (V.mode !== "game" ? " checked" : "") + '><span><b>Texto e código</b><small>imagem sempre nítida</small></span></label>' +
        '<label><input type="radio" name="smode" value="game"' + (V.mode === "game" ? " checked" : "") + '><span><b>Jogo e vídeo</b><small>movimento mais fluido</small></span></label></div>' +
        '<label class="check" style="margin-top:10px"><input type="checkbox" id="sqAudio"' + (V.shareAudio ? " checked" : "") + '> Transmitir o som (o navegador mostra a opção "compartilhar áudio")</label>';
      const measuring = VC ? capsMeasure(false, V.mode === "game" ? "game" : "text") : Promise.resolve(null);
      const within = (p, ms) => Promise.race([p.catch(() => null), new Promise(r => setTimeout(() => r(null), ms))]);
      A().modal("Transmitir a tela", html, [{ text: "Cancelar", cls: "link", onClick: () => res(false) },
        { text: "Transmitir", cls: "primary", onClick: async b => {
          V.shareAudio = b.querySelector("#sqAudio").checked;
          const m = b.querySelector("input[name=smode]:checked"); if (m) V.mode = m.value;
          savePrefs();
          const btn = [...b.querySelectorAll("button")].find(x => x.textContent === "Transmitir"); if (btn) btn.textContent = "Preparando…";
          let rep = await within(measuring, 8000);
          // o teste de codificação é do codec do tipo: trocou o tipo → testa o outro (rápido, uma vez)
          if (rep && VC) { const codec = VC.codecFor(V.mode === "game" ? "game" : "text", rep); if (rep.probe && rep.probe[codec] === undefined) { await within(VC.probeFor(codec), 5000); rep = VC.cached() || rep; } }
          res(rep || null);
        } }]);
    });
  }
  /** v6.10: limite de envio e de quadros na camada mais alta; as menores só não passam dos quadros escolhidos. */
  async function setTopEncoding(sender, q) {
    if (!sender) return;
    const p = sender.getParameters(); const e = p.encodings || [];
    if (!e.length) return;
    e[e.length - 1].maxBitrate = q.kbps * 1000;
    e.forEach((x, i) => { x.maxFramerate = i === e.length - 1 ? q.fps : Math.min(x.maxFramerate || q.fps, q.fps); });
    await sender.setParameters(p);
  }
  async function setQuality(id, temp) {   // v6.10: temp = só nesta transmissão • v6.79: na web é sempre automático (temp)
    if (!temp) V.quality = id;
    V.liveQ = id;
    const q = qOf(id), pub = V.screenPub;
    if (!pub || !pub.track) return;
    try { await pub.track.mediaStreamTrack.applyConstraints({ width: { ideal: q.w, max: q.w }, height: { ideal: q.h, max: q.h }, frameRate: { ideal: q.fps, max: q.fps } }); } catch (e) {}
    try { await setTopEncoding(pub.track.sender, q); } catch (e) {}   // v6.10: com várias camadas, a [0] é a MENOR — o limite vai na maior
    if (V.trtc) await V.trtc.updateScreen(q);   // v6.16
  }
  async function toggleMyScreenAudio() {
    const pub = V.screenAudioPub;
    if (!pub) { A().toast("Para mandar o som, pare e transmita de novo marcando \"compartilhar áudio\" no navegador."); return; }
    try { if (pub.isMuted) await pub.unmute(); else await pub.mute(); } catch (e) {}
    render();
  }

  async function stopScreen() {
    if (A().streamTip) A().streamTip(false);   // v7.87
    const pub = V.screenPub, apub = V.screenAudioPub; V.screenPub = V.screenAudioPub = null; V.screenPaused = false; V.liveQ = null; V.outDiag = "";
    try { if (pub && pub.track) { const m = pub.track.mediaStreamTrack; m.onended = m.onmute = m.onunmute = null; } } catch (e) {}
    if (V.focus === "me") V.focus = null;
    if (pub && pub.native) { if (window.VyNative && VyNative.liveScreen) await VyNative.liveScreen.stop(); await pushState(); render(); return; }   // v6.94
    if (V.trtc) {   // v6.16
      if (V.sa && apub && V.sa.pub === apub) await V.sa.unpublish();
      try { if (apub && apub.track) apub.track.stop(); } catch (e) {}
      await V.trtc.stopScreen();
      await pushState(); render(); return;
    }
    try { if (pub && pub.track) await V.room.localParticipant.unpublishTrack(pub.track, true); } catch (e) {}
    try { if (apub && apub.track) await V.room.localParticipant.unpublishTrack(apub.track, true); } catch (e) {}
    await pushState(); render();
  }

  // ── tela da sala ───────────────────────────────────────────
  function show(msg) {
    const app = A(), main = $("#main"); if (!main || !V.channel) return;
    V.viewing = true; removePip();   // v6.6
    if (app.S.channelId && app.rt) app.rt.invoke("LeaveChannel", app.S.channelId).catch(() => {});
    app.S.channelId = null; app.renderSidebar();
    const vid = V.video || A().S.limits.videoOnOwnServer;
    const lean = !!(window.VyMedia && VyMedia.touch && VyMedia.touch());   // v7.74: celular — Mic, Câmera, Tela, ⋯ e Sair
    main.innerHTML = '<div class="main-head"><button class="icon-btn menu-toggle" data-act="toggleSide">☰</button><span class="ico">🔊</span><span class="t">' + esc(V.channel.name) + '</span><span class="sp"></span><span class="muted small">' + (V.trtc ? "Voz e vídeo (Tencent)" : vid ? "Voz e vídeo" : "Sala só de áudio") + '</span></div>' +
      '<div class="voice-view" id="vView"><div class="voice-status" id="vStatus">' + esc(msg || "") + '</div><div class="voice-grid" id="vGrid"></div><button class="vback" id="vBack" title="Sair da tela cheia (Esc)">&#8592; Voltar</button><button class="vback vfit" id="vFit" title="Esticar a imagem até as bordas ou ver na proporção original"></button><div class="voice-bar">' +
      '<button class="vbtn" id="vMic" title="Silenciar">🎙️</button>' + (lean ? "" : '<button class="vbtn" id="vDeaf" title="Ensurdecer">🎧</button>') +
      (window.VyAudio && VyAudio.prefs.ptt ? '<button class="vbtn ptt" id="vPtt" title="Segure para falar (ou a tecla ' + esc(VyAudio.keyName(VyAudio.prefs.pttKey)) + ')">🗣️</button>' : "") +   // v7.0
      (vid ? '<button class="vbtn" id="vCam" title="Ligar câmera"' + (V.ent && V.ent.camera === false ? ' disabled title="Câmera no Premium 💎"' : "") + '>📷</button>' +
             (navigator.mediaDevices && navigator.mediaDevices.getDisplayMedia && (!VyMedia.touch() || (window.VyNative && VyNative.canShareScreen)) ? '<button class="vbtn" id="vScr" title="Compartilhar tela"' + (V.ent && V.ent.screen === false ? ' disabled title="Tela no Premium 💎"' : "") + '>🖥️</button>' : "")   // v6.8: celular não transmite a tela
           : '<button class="vbtn" disabled title="Câmera e tela: use o app para Windows">📷</button><button class="vbtn" disabled title="Câmera e tela: use o app para Windows">🖥️</button>') +
      (lean ? '<button class="vbtn" id="vMore" title="Mais opções" aria-expanded="false">⋯</button><div class="vmore" id="vMoreBox" hidden>' +
        '<button class="vbtn" id="vDeaf" title="Ensurdecer">🎧</button>' : "") +   // v7.74: no celular, o resto fica no ⋯ (barra mais enxuta)
      (window.VyNative && VyNative.tv && VyNative.tv.can ? '<button class="vbtn" id="vTv" title="Ver na TV">📺</button>' : "") +   // v7.74
      (window.VyNative && VyNative.pip && VyNative.pip.can ? '<button class="vbtn" id="vPip" title="Janelinha (continua vendo em outro app)">⧉</button>' : "") +   // v7.24
      (window.VyNative && VyNative.canAudioRoute ? '<button class="vbtn" id="vOut" title="Saída do som (alto-falante, fone, Bluetooth)">🔈</button>' : "") +   // v6.94
      '<button class="vbtn" id="vFlip" title="Trocar câmera (frente/traseira)" hidden>🔄</button>' +
      '<button class="vbtn" id="vGridBtn" title="Ver todos (grade)" hidden>⊞</button>' +
      '<button class="vbtn" id="vGames" title="Jogar com a sala">🕹️</button>' +   // v7.43 • v7.85: o módulo de jogos baixa quando abre
      (VyMedia.canFullscreen() ? '<button class="vbtn" id="vFull" title="Tela cheia">⛶</button>' : "") +
      (lean ? "</div>" : "") +
      '<button class="vbtn hang" id="vLeave" title="Sair da sala">📞</button></div></div>';
    $("#vMic").onclick = toggleMute; $("#vDeaf").onclick = toggleDeaf; $("#vLeave").onclick = () => leave(false);
    if ($("#vMore")) {   // v7.74: ⋯ abre/fecha as outras opções; tocar numa delas fecha
      const box = $("#vMoreBox"), btn = $("#vMore");
      const set = on => { box.hidden = !on; btn.setAttribute("aria-expanded", on ? "true" : "false"); btn.classList.toggle("on", on); if (idle && on) idle.poke(); };
      btn.onclick = e => { e.stopPropagation(); set(box.hidden); };
      box.addEventListener("click", e => { if (e.target.closest(".vbtn")) setTimeout(() => set(false), 0); });
      $("#vView").addEventListener("pointerdown", e => { if (!box.hidden && !e.target.closest("#vMoreBox,#vMore")) set(false); });
    }
    if ($("#vTv")) $("#vTv").onclick = tvCast;
    { const b = $("#vPtt"); if (b) {   // v7.0: aperte para falar segurando o botão (celular ou sem teclado)
      const down = e => { e.preventDefault(); try { b.setPointerCapture(e.pointerId); } catch (x) {} VyAudio.ptt(true); };
      const up = () => VyAudio.ptt(false);
      b.onpointerdown = down; b.onpointerup = up; b.onpointercancel = up; b.onlostpointercapture = up; b.oncontextmenu = e => e.preventDefault();
    } }
    if ($("#vGames")) $("#vGames").onclick = () => { const app = A(); if (app && app.openGames && V.channel) app.openGames(null, V.channel.id); };   // v7.43: a voz continua; o jogo abre no meio
    if ($("#vCam")) $("#vCam").onclick = toggleCamera;
    if ($("#vScr")) $("#vScr").onclick = toggleScreen;
    if ($("#vOut")) $("#vOut").onclick = () => VyMedia.audioOutDialog();
    if ($("#vPip")) $("#vPip").onclick = () => { syncPip(); VyNative.pip.enter(); };   // v7.24   // v6.94
    // v6.8: trocar câmera, voltar à grade, tela cheia e controles que somem sozinhos no celular
    $("#vFlip").onclick = switchCamera;
    $("#vGridBtn").onclick = () => { V.focus = "grid"; V.fill = false; render(); };
    if ($("#vBack")) $("#vBack").onclick = () => setSolo(null);   // v7.03
    if ($("#vFit")) {   // v7.10: tela cheia esticada até as bordas (padrão) ou na proporção original
      let fill = true; try { fill = localStorage.getItem("vyron.fullfit") !== "contain"; } catch (e) {}
      const paint = () => { $("#vView").classList.toggle("fill", fill); $("#vFit").textContent = fill ? "▭ Original" : "⤢ Esticar"; };
      $("#vFit").onclick = () => { fill = !fill; try { localStorage.setItem("vyron.fullfit", fill ? "fill" : "contain"); } catch (e) {} paint(); };
      paint();
    }
    if ($("#vFull")) $("#vFull").onclick = async () => { const on = await VyMedia.toggleFullscreen($("#vView")); $("#vFull").classList.toggle("on", on); };
    idle = VyMedia.autoHide($("#vView"), 3500);
    $("#vView").addEventListener("pointerdown", e => { if ($("#vView").classList.contains("immersive") && !e.target.closest(".vmain")) idle.poke(); });
    $("#vView").addEventListener("pointermove", e => { if (e.pointerType === "mouse" && $("#vView").classList.contains("immersive")) idle.poke(); });
    render();
  }
  function status(t) { const el = $("#vStatus"); if (el) el.textContent = t || ""; }
  /**
   * v7.74: 📺 Ver na TV. TV ligada como segunda tela do celular (Miracast/"Transmitir tela", HDMI): a TV mostra SÓ a
   * transmissão (ou a câmera em destaque) em tela cheia e o celular continua com a sala. Sem segunda tela: abre a escolha de
   * TV do Android (espelha a tela). A imagem vai do celular para a TV — nada passa pelo servidor do VYRON.
   */
  function tvTarget() {
    const f = V.focus || "";
    if (f.startsWith("s:")) return { identity: f.slice(2), screen: true };
    if (f.startsWith("c:")) return { identity: f.slice(2), screen: false };
    for (const id of V.watching) if (V.screens.has(id)) return { identity: id, screen: true };
    const first = V.screens.keys().next(); if (!first.done) return { identity: first.value, screen: true };
    return null;
  }
  async function tvCast() {
    const N = window.VyNative; if (!N || !N.tv) return;
    if (V.tvOn) { N.tv.stop(); V.tvOn = false; paintTv(); A().toast("A TV parou de mostrar a sala.", true); return; }
    const st = await N.tv.state();
    if (!st.display) { try { await N.tv.show({ identity: "", screen: true, name: "" }); } catch (e) {} A().toast("Escolha a TV na lista do Android (\"Transmitir tela\" / \"Smart View\"). Depois toque em 📺 de novo para a TV mostrar só a transmissão.", true); return; }
    const t = tvTarget();
    if (!t) { A().toast("Ninguém está transmitindo agora. Quando alguém compartilhar a tela, toque em 📺 de novo."); return; }
    const who = (peopleRaw().find(p => baseOf(p.id) === t.identity) || {}).name || "";
    if (!V.nv && !V.tvw) {   // a TV recebe a imagem pelo próprio app (passe de só assistir, sem som e sem aparecer na sala)
      if (!V.tvInfo) { A().toast("Entre na sala de novo para usar a TV."); return; }
      try { await N.nativeVoice.watch(V.tvInfo); V.tvw = true; } catch (e) { A().toast("Não deu para mandar para a TV: " + ((e && e.message) || e)); return; }
    }
    try { await N.tv.show({ identity: t.identity, screen: t.screen, name: who }); V.tvOn = true; paintTv(); A().toast("📺 A TV está mostrando " + (t.screen ? "a tela" : "a câmera") + (who ? " de " + who.replace(/ \(você\)$/, "") : "") + ".", true); }
    catch (e) { A().toast("A TV não aceitou a imagem: " + ((e && e.message) || e)); }
  }
  function paintTv() { const b = $("#vTv"); if (b) { b.classList.toggle("on", !!V.tvOn); b.title = V.tvOn ? "Parar de mostrar na TV" : "Ver na TV"; } }
  // v7.04: itens de cada pessoa na sala (moldura no bloco e efeito de entrada). Guarda o último visto: a lista de membros
  // some quando você sai do servidor, mas a sala continua.
  const decoCache = new Map();
  function decoFor(uid) {
    const a = A(); if (!uid || !a || !a.decoOf) return null;
    const mem = a.S.members.find(x => x.userId === uid);
    if (mem) decoCache.set(uid, mem.deco || null);
    return a.decoOf(uid, decoCache.get(uid));
  }
  const seen = { room: null, ids: new Set() };
  /** v7.37: os blocos da sala na ordem de entrada (a mesma da lista ao lado), não na ordem em que cada um reconectou. */
  function people() { return sortByJoin(peopleRaw()); }
  function sortByJoin(list) {
    const S = A().S, at = new Map((S.voice || []).filter(v => V.channel && v.channelId === V.channel.id).map(v => [v.userId, Date.parse(v.joinedAt || 0) || 0]));
    const t = p => at.has(p.uid) ? at.get(p.uid) : Number.MAX_SAFE_INTEGER;
    return list.map((p, i) => ({ p, i })).sort((a, b) => t(a.p) - t(b.p) || a.i - b.i).map(x => x.p);
  }
  function peopleRaw() {
    const list = [];
    const me = A().S.me;
    if (V.trtc) {   // v6.16: quem está na sala do Tencent (identidade "u{id}_nome", igual no app)
      list.push({ id: V.trtc.identity, name: me.displayName + " (você)", uid: me.id, avatar: me.avatarUrl, muted: V.muted || V.deaf, local: true });
      for (const [id, u] of V.trtc.users) {
        const m = /^u(\d+)_(.*)$/.exec(id); if (!m) continue;   // gravação/robôs do Tencent não aparecem
        const uid = +m[1], mem = A().S.members.find(x => x.userId === uid);
        list.push({ id, name: (mem && mem.displayName) || m[2] || id, uid, avatar: mem ? mem.avatarUrl : "", muted: !u.audio, local: false });
      }
      return list;
    }
    if (!V.room) return list;
    list.push({ id: myId(), name: me.displayName + " (você)", uid: me.id, avatar: me.avatarUrl, muted: V.muted || V.deaf, local: true });
    for (const p of V.room.remoteParticipants.values()) {
      if (isNativeScreen(p.identity)) continue;   // v6.55: a tela nativa não é uma pessoa
      if (V.nv && p.identity === myId()) continue;   // v6.96: você (pelo app) já está na lista
      const m = /^u(\d+)_/.exec(p.identity); const uid = m ? +m[1] : 0;
      const mem = A().S.members.find(x => x.userId === uid);
      let muted = true;
      for (const pub of p.audioTrackPublications.values()) if (!pub.isMuted) muted = false;
      list.push({ id: p.identity, name: p.name || (mem && mem.displayName) || p.identity, uid, avatar: mem ? mem.avatarUrl : "", muted, local: false });
    }
    return list;
  }
  function decoAv(html, d) { return d && d.frame && window.VyItems ? '<span class="vdeco">' + VyItems.wrap(html, d.frame, 72) + "</span>" : html; }   // v7.04
  /**
   * v7.24: janelinha do app Android — ligada quando há vídeo de outra pessoa na tela (a tela que você assiste ou uma
   * câmera em destaque). A proporção vem do próprio vídeo.
   */
  function syncPip() {
    const N = window.VyNative; if (!N || !N.pip || !N.pip.can) return;
    const v = V.channel && document.querySelector('#vView .vmain .vtile video, #vView .vtile[data-screen]:not([data-screen="me"]) video');
    if (!v) { N.pip.want("voice", false); return; }
    let w = v.videoWidth, h = v.videoHeight;
    if (!w || !h) { const t = v.srcObject && v.srcObject.getVideoTracks && v.srcObject.getVideoTracks()[0], st = t && t.getSettings ? t.getSettings() : {}; w = st.width || 16; h = st.height || 9; }
    N.pip.want("voice", true, w, h);
    if (!v._vyPip) { v._vyPip = 1; v.addEventListener("resize", () => syncPip()); }
  }
  /*
   * v7.84: os vídeos da sala NÃO são mais recriados a cada redesenho. Antes, cada render() (alguém mutou, entrou, começou a
   * assistir, trocou a qualidade…) soltava todos os vídeos e criava elementos novos: o vídeo ficava sem imagem até chegar o
   * próximo quadro-chave — no Android aparecia o quadro cinza padrão do WebView e dava um "tranco".
   * Agora: cada trilha tem UM elemento de vídeo, guardado aqui; no redesenho ele vai para um cantinho escondido (continua
   * tocando, sem perder o quadro) e volta para o bloco novo. Na troca de resolução/camada (outra trilha), a imagem antiga fica
   * por cima até a nova mostrar o 1º quadro, e só então a camada antiga é solta.
   */
  const VVID = { els: new Map(), shown: new WeakSet(), last: new Map(), park: null };
  function vidPark() {
    if (!VVID.park || !VVID.park.isConnected) {
      const d = document.createElement("div"); d.id = "vPark"; d.setAttribute("aria-hidden", "true"); d.className = "vpark";
      document.body.appendChild(d); VVID.park = d;
    }
    return VVID.park;
  }
  function vidFor(track) {
    let el = VVID.els.get(track);
    if (el && !el.srcObject) { VVID.els.delete(track); el.remove(); el = null; }   // a trilha foi solta (TrackUnsubscribed)
    if (!el) { el = track.attach(); el.muted = true; el.playsInline = true; el.autoplay = true; el.disablePictureInPicture = false; VVID.els.set(track, el); }
    return el;
  }
  function vidDrop(track) { const el = VVID.els.get(track); VVID.els.delete(track); if (el) { try { track.detach(el); } catch (e) {} el.remove(); } }

  function render() {
    setTimeout(syncPip, 300);   // v7.24: depois que os vídeos foram colocados
    const grid = $("#vGrid");
    const mic = $("#vMic"), deaf = $("#vDeaf");
    if (mic) { mic.classList.toggle("off", V.muted || V.deaf); mic.title = V.muted ? "Ativar microfone" : "Silenciar"; }
    if (deaf) { deaf.classList.toggle("off", V.deaf); deaf.title = V.deaf ? "Voltar a ouvir" : "Ensurdecer"; }
    const cam = $("#vCam"), scr = $("#vScr");
    if (cam) { cam.classList.toggle("on", !!V.camPub); cam.title = V.camPub ? "Desligar câmera" : "Ligar câmera"; }
    if (scr) { scr.classList.toggle("on", !!V.screenPub); scr.title = V.screenPub ? "Parar transmissão" : "Compartilhar tela"; }
    updatePip();   // v6.6: miniatura da tela quando você não está olhando a sala
    if (!grid) { syncVideoQuality(""); return; }
    // v7.84: os vídeos da grade vão para o cantinho escondido (continuam tocando) e voltam no desenho novo — ver VVID
    const park = vidPark();
    grid.querySelectorAll("video").forEach(v => { v.classList.remove("vhold"); park.appendChild(v); });
    const usedEls = new Set();
    const list = people();
    const nameOf = id => { const x = list.find(p => p.id === id); return x ? x.name : id; };
    // v6.8: cada bloco tem uma chave ("me", "s:ID" tela, "p:ID" pessoa) — o que está em foco ocupa a tela, o resto vira uma faixa
    const tiles = [];
    if (V.screenPub) {
      const aon = V.screenAudioPub && !V.screenAudioPub.isMuted;
      tiles.push({ key: "me", video: true, remote: false, html: '<div class="vtile screen" data-screen="me"><span class="live">AO VIVO</span>' + viewersBadge(A().S.me.id, true) + '<span class="vn">Sua tela</span><button class="vx" data-stop="1">Parar transmissão</button>' +
        (V.screenPub.native ? '<div class="watch"><span>' + (V.screenPub.starting ? "Começando a transmissão…" : V.screenPub.recon ? "Reconectando a transmissão…" : "📱 A tela do celular está indo direto para a sala" + (V.screenCodec ? " (" + esc(V.screenCodec.toUpperCase()) + " do chip)" : "")) + "</span></div>" : "") +   // v6.94
        (V.screenPaused ? '<div class="paused"><b>⏸ Tela pausada</b><small>Ninguém está vendo imagem nova: a janela transmitida foi minimizada ou parou de desenhar.</small></div>' : "") +
        (V.screenPub.native ? "</div>" : '<div class="vctl"><button class="' + (aon ? "" : "off") + '" data-myaudio="1" title="' + (aon ? "Parar de mandar o som" : "Mandar o som") + '">' + (V.screenAudioPub ? (aon ? "🔊 Som ligado" : "🔇 Som desligado") : "🔇 Sem som") + "</button></div></div>") });   // v6.79: sem escolher qualidade (automática)
    }
    const S = V.LK && V.LK.Track.Source;
    for (const [id, track] of V.screens) {
      const w = V.watching.has(id);
      const spub = S ? screenPubOf(id) : null;   // v6.55
      const paused = w && spub && spub.isMuted ? '<div class="paused"><b>⏸ Tela pausada</b><small>' + esc(nameOf(id)) + ' minimizou a janela transmitida ou ela parou de desenhar. A imagem volta sozinha.</small></div>' : "";
      tiles.push({ key: "s:" + id, video: w && !!track, remote: true, screen: true, html: '<div class="vtile screen" data-screen="' + esc(id) + '"><span class="live">AO VIVO</span>' + viewersBadge(uidOf(id), false) + '<span class="vn">Tela de ' + esc(nameOf(id)) + '</span>' +
        (w ? paused + (V.framed.has(id) ? "" : '<div class="vload"><span class="spin"></span><span>' + (track ? "Recebendo a imagem…" : "Carregando a tela…") + "</span></div>") +   // v7.03
             '<button class="vx" data-unwatch="' + esc(id) + '">Parar de assistir</button>' + screenCtl(id) : '<div class="watch"><span>' + esc(nameOf(id)) + ' está transmitindo</span><button class="btn primary" data-watch="' + esc(id) + '">Assistir</button></div>') + "</div>" });
    }
    // v6.56: quem está transmitindo: o bloco de voz dele dá lugar ao da transmissão (os outros continuam)
    if (V.screenStarting && !V.screenPub) tiles.push({ key: "me", video: false, remote: false, html: '<div class="vtile screen" data-screen="me"><span class="live">AO VIVO</span><span class="vn">Sua tela</span><div class="vload"><span class="spin"></span><span>Preparando a sua transmissão…</span></div></div>' });   // v7.03
    for (const p of list) {
      if ((p.local ? !!V.screenPub : V.screens.has(p.id)) && V.focus !== "p:" + p.id) continue;
      const hasVid = p.local ? !!(V.camPub && V.camPub.track) || !!(V.nv && V.cams.get(p.id)) : !!V.cams.get(p.id);   // v6.96
      tiles.push({ key: "p:" + p.id, video: hasVid, remote: !p.local, html: '<div class="vtile' + (V.speaking.has(p.id) ? " speaking" : "") + '" data-id="' + esc(p.id) + '"' + (p.uid > 0 ? ' data-uid="' + p.uid + '"' : "") + '>' + decoAv(A().avatar(p.uid, p.name, p.avatar), decoFor(p.uid)) +
        '<span class="vn">' + esc(p.name) + '</span>' + (p.uid > 0 ? '<button class="vopt" data-vopt="' + p.uid + '" title="Opções de ' + esc(p.name) + '">⋯</button>' : "") +   // v7.36: menu da pessoa
 (p.muted ? '<span class="vm" title="Microfone desligado">🔇</span>' : "") +
        (p.local ? "" : '<input type="range" min="0" max="100" value="' + (V.volumes.get(p.id) ?? 100) + '" title="Volume de ' + esc(p.name) + '">') + "</div>" });
    }
    const mobile = VyMedia.mobile();
    let fk = V.focus === "grid" ? null : V.focus;
    if (fk && !tiles.some(t => t.key === fk)) { fk = null; if (V.focus !== "grid") V.focus = null; }
    // no celular, o primeiro vídeo de outra pessoa (tela antes de câmera) ocupa a tela sozinho
    if (!fk && mobile && V.focus !== "grid") { const auto = tiles.find(t => t.video && t.remote && t.screen) || tiles.find(t => t.video && t.remote); if (auto) fk = auto.key; }
    const mark = (t, focused) => t.html.replace('<div class="vtile', '<div data-key="' + esc(t.key) + '" class="vtile' + (focused ? " focused" + (V.fill ? " fill" : "") : ""));
    const html = fk ? '<div class="vmain">' + mark(tiles.find(t => t.key === fk), true) + '</div><div class="vstrip">' + tiles.filter(t => t.key !== fk).map(t => mark(t, false)).join("") + "</div>"
                    : tiles.map(t => mark(t, false)).join("");
    if (V.trtc) V.trtc.park();   // v6.16: os quadros do Tencent não somem com o desenho
    grid.innerHTML = html;
    const vv = $("#vView");
    if (vv) {
      vv.classList.toggle("focus", !!fk);
      const imm = !!fk && mobile;
      if (imm && !vv.classList.contains("immersive") && idle) idle.poke();
      if (!imm && idle) idle.stop();
      vv.classList.toggle("immersive", imm);
      vv.classList.toggle("solo", V.solo && !!fk);   // v7.03
    }
    syncVideoQuality(fk);   // v6.9
    // v7.04: quem acabou de entrar na sala ganha o efeito de entrada (se tiver um equipado); na primeira vez, ninguém
    const roomKey = V.channel ? V.channel.id : null;
    if (seen.room !== roomKey) { seen.room = roomKey; seen.ids = new Set(list.map(p => p.id)); }
    else for (const p of list) if (!seen.ids.has(p.id)) {
      seen.ids.add(p.id);
      const d = decoFor(p.uid), t = grid.querySelector('.vtile[data-id="' + CSS.escape(p.id) + '"]');
      if (d && d.entry && t && window.VyItems) VyItems.entry(t, d.entry);
    }
    const flip = $("#vFlip"); if (flip) flip.hidden = !(V.camPub && (V.camCount > 1 || VyMedia.touch()));
    const gb = $("#vGridBtn"); if (gb) gb.hidden = !fk;
    const putVideo = (tile, track, mirror) => {
      if (!tile || !track) return;
      const key = tile.dataset.screen ? "s:" + tile.dataset.screen : "p:" + (tile.dataset.id || "");
      const el = vidFor(track);
      el.style.transform = mirror ? "scaleX(-1)" : "";
      tile.insertBefore(el, tile.firstChild); tile.classList.add("has-video"); usedEls.add(el);
      if (el.paused) el.play().catch(() => {});
      const prev = VVID.last.get(key);
      if (!VVID.shown.has(track)) {
        // troca de trilha no mesmo bloco (camada leve ↔ normal, nova resolução): segura a imagem anterior por cima
        const old = prev && prev.track !== track && VVID.els.get(prev.track);
        if (old && VVID.shown.has(prev.track)) { old.classList.add("vhold"); tile.appendChild(old); usedEls.add(old); if (old.paused) old.play().catch(() => {}); }
        const done = () => {
          if (VVID.shown.has(track)) return;
          VVID.shown.add(track);
          if (old) { old.classList.remove("vhold"); if (old.parentNode === tile) park.appendChild(old); }
          if (key.startsWith("s:")) applyLayer(key.slice(2));   // agora sim solta a camada antiga
        };
        firstFrame(el, done); setTimeout(done, 6000);   // se o 1º quadro não vier, não segura para sempre
      }
      VVID.last.set(key, { track });
    };
    const me = V.trtc ? V.trtc.identity : V.room && myId();
    if (V.camPub && V.camPub.track) putVideo(grid.querySelector('.vtile[data-id="' + CSS.escape(me) + '"]'), V.camPub.track, V.facing !== "environment");   // v6.8: traseira não espelha
    for (const [id, t] of V.cams) putVideo(grid.querySelector('.vtile[data-id="' + CSS.escape(id) + '"]'), t);
    if (V.screenPub && V.screenPub.track) putVideo(grid.querySelector('.vtile[data-screen="me"]'), V.screenPub.track);
    for (const [id, t] of V.screens) if (V.watching.has(id)) {
      const tile = grid.querySelector('.vtile[data-screen="' + CSS.escape(id) + '"]');
      putVideo(tile, t);
      const v = tile && tile.querySelector("video");
      if (v && !V.framed.has(id)) firstFrame(v, () => { V.framed.add(id); const l = tile.querySelector(".vload"); if (l) l.remove(); });   // v7.03: só sai com imagem de verdade
    }
    // v7.84: vídeos que não voltaram para a grade (parou de assistir, saiu, desligou a câmera…) são soltos de verdade
    for (const [t, el] of [...VVID.els]) if (!usedEls.has(el) && el.parentNode === park) vidDrop(t);
    grid.querySelectorAll("[data-sz]").forEach(b => b.onclick = e => { e.stopPropagation(); setSize(b.dataset.sid, b.dataset.sz); });   // v7.12
    grid.querySelectorAll("[data-vopt]").forEach(b => { b.onpointerdown = e => e.stopPropagation(); b.onclick = e => { e.stopPropagation(); const r = b.getBoundingClientRect(); A().userMenu(+b.dataset.vopt, r.left, r.bottom + 4); }; });   // v7.36
    grid.querySelectorAll("[data-watch]").forEach(b => b.onclick = e => { e.stopPropagation(); setWatching(b.dataset.watch, true); });
    grid.querySelectorAll("[data-npip]").forEach(b => b.onclick = e => { e.stopPropagation(); nativePip(b.dataset.npip); });   // v6.6
    grid.querySelectorAll("[data-layer]").forEach(b => b.onclick = e => { e.stopPropagation(); cycleLayerPref(); });   // v6.58
    grid.querySelectorAll("[data-unwatch]").forEach(b => b.onclick = e => { e.stopPropagation(); setWatching(b.dataset.unwatch, false); });
    grid.querySelectorAll("[data-stop]").forEach(b => b.onclick = e => { e.stopPropagation(); stopScreen(); });
    // v5.11: som e qualidade da sua tela; silenciar/volume do som da tela de quem você assiste
    grid.querySelectorAll("[data-myaudio]").forEach(b => b.onclick = e => { e.stopPropagation(); toggleMyScreenAudio(); });
    grid.querySelectorAll("[data-samute]").forEach(b => b.onclick = e => { e.stopPropagation(); const id = b.dataset.samute; const s = V.screenVol.get(id) || { muted: false, v: 100 }; s.muted = !s.muted; V.screenVol.set(id, s); savePrefs(); applyPlayback(); render(); });
    grid.querySelectorAll("[data-savol]").forEach(r => { r.ondblclick = e => e.stopPropagation(); r.oninput = () => { const id = r.dataset.savol; const s = V.screenVol.get(id) || { muted: false, v: 100 }; s.v = +r.value; s.muted = false; V.screenVol.set(id, s); savePrefs(); applyPlayback(); const b = r.parentNode.querySelector("[data-samute]"); if (b) { b.textContent = "🔊 " + s.v + "%"; b.classList.remove("off"); } }; });
    // v6.8: toque num bloco da faixa = ele vai para a tela grande; no grande: toque mostra/esconde os controles (celular),
    // dois toques = preencher a tela ↔ ver inteiro (celular) ou voltar para a grade (PC)
    grid.querySelectorAll(".vtile[data-key]").forEach(t => {
      const key = t.dataset.key, focused = t.classList.contains("focused");
      if (!focused && !t.classList.contains("has-video") && !t.dataset.screen) return;   // sem vídeo: nada para ampliar
      VyMedia.onTaps(t,
        e => { if (!focused) { V.focus = key; V.fill = false; render(); } else if (idle && $("#vView").classList.contains("immersive")) { if (e.pointerType === "mouse") idle.poke(); else idle.toggle(); } },
        () => { if (!focused) { V.focus = key; V.fill = false; render(); return; }
                if (VyMedia.mobile()) { V.fill = !V.fill; render(); } else { V.focus = "grid"; render(); } });
    });
    grid.querySelectorAll("input[type=range]").forEach(r => r.oninput = () => {
      const id = r.closest(".vtile").dataset.id; V.volumes.set(id, +r.value); applyPlayback();
      try { localStorage.setItem("vyron.voiceVolumes2", JSON.stringify(Object.fromEntries(V.volumes))); } catch (e) {}
    });
  }
  // ── v7.03: "carregando" até o primeiro quadro e tela cheia para quem assiste ──
  function firstFrame(el, done) {
    let fired = false; const go = () => { if (!fired) { fired = true; done(); } };
    try { if (el.requestVideoFrameCallback) { el.requestVideoFrameCallback(go); return; } } catch (e) {}
    el.addEventListener("loadeddata", go, { once: true }); el.addEventListener("playing", go, { once: true });
  }
  /** A tela assistida sozinha, em tela cheia (o monitor todo; sem permissão do navegador, cobre a página), com "Voltar" à vista. */
  // v7.12: três tamanhos para a tela assistida — pequena (no meio das outras), média (ocupa a sala) e tela cheia
  function sizeOf(id) { return V.solo && V.focus === "s:" + id ? "full" : V.focus === "s:" + id ? "medium" : "small"; }
  function sizeBtns(id) {
    const cur = sizeOf(id), b = (sz, label, title) => '<button data-sz="' + sz + '" data-sid="' + esc(id) + '" class="' + (cur === sz ? "on" : "") + '" title="' + title + '">' + label + "</button>";
    return '<span class="vsizes">' + b("small", "▫ Pequena", "No meio das outras") + b("medium", "▣ Média", "Ocupa a sala toda") + b("full", "⛶ Tela cheia", "O monitor inteiro (Esc volta)") + "</span>";
  }
  async function setSize(id, sz) {
    const cur = sizeOf(id);
    if (sz === cur) return;
    if (sz === "full") { await setSolo(id); return; }
    if (cur === "full") await setSolo(null, true);
    V.focus = sz === "medium" ? "s:" + id : "grid";
    render();
  }
  async function setSolo(id, quiet) {
    if (id) {
      V.focus = "s:" + id; V.solo = true; render();
      if (VyMedia.canFullscreen() && !VyMedia.isFullscreen() && $("#vView")) await VyMedia.toggleFullscreen($("#vView"));   // v7.06: tela cheia de verdade (o monitor todo)
    } else {
      V.solo = false;
      if (VyMedia.isFullscreen()) { try { await (document.exitFullscreen || document.webkitExitFullscreen).call(document); } catch (e) {} }
      if (!quiet) render();   // v7.12: sai da tela cheia para a média (a tela continua ocupando a sala)
    }
    const fb = $("#vFull"); if (fb) fb.classList.toggle("on", VyMedia.isFullscreen());
  }
  document.addEventListener("fullscreenchange", () => { if (!VyMedia.isFullscreen() && V.solo) setSolo(null); });
  document.addEventListener("webkitfullscreenchange", () => { if (!VyMedia.isFullscreen() && V.solo) setSolo(null); });
  document.addEventListener("keydown", e => { if (e.key === "Escape" && V.solo) setSolo(null); });

  function screenCtl(id) {
    const s = V.screenVol.get(id) || { muted: false, v: 100 }, has = V.screenAudios.has(id);
    return '<div class="vctl"><button class="' + (has && s.muted ? "off" : "") + '" data-samute="' + esc(id) + '"' + (has ? "" : " disabled") + ' title="Silenciar o som da tela (só para você)">' + (!has ? "Sem som" : s.muted ? "🔇 Mudo" : "🔊 " + s.v + "%") + "</button>" +
      '<input type="range" min="0" max="100" step="5" value="' + s.v + '" data-savol="' + esc(id) + '"' + (has ? "" : " disabled") + ' title="Volume do som da tela">' +
      (nativePipOk() ? '<button data-npip="' + esc(id) + '" title="Janela flutuante: a tela fica por cima de tudo, até de outros programas">⧉ Flutuante</button>' : "") + layerBtn(id) +
      sizeBtns(id) + "</div>";   // v7.12: pequena / média / tela cheia
  }

  // ── v6.6: miniatura (foi para outro canal assistindo uma tela) e janela flutuante do navegador ──
  let idle = null;   // v6.8: controles que somem sozinhos (celular, vídeo em tela cheia)
  const PIP = { id: null, el: null, track: null, closed: false, native: null, nativeEl: null, nativeTrack: null };
  function nativePipOk() { return !!(document.pictureInPictureEnabled && HTMLVideoElement.prototype.requestPictureInPicture); }
  /** Tela que a miniatura mostra: a que está em tela grande, senão a primeira que você assiste e já chegou. */
  function pipTarget() {
    const f = V.focus && V.focus.startsWith("s:") ? V.focus.slice(2) : null;
    if (f && V.watching.has(f) && V.screens.get(f)) return f;
    for (const id of V.watching) if (V.screens.get(id)) return id;
    return null;
  }
  function removePip() {
    const box = $("#vpip"); if (box) box.remove();
    if (PIP.el && PIP.track) { try { PIP.track.detach(PIP.el); } catch (e) {} }
    PIP.id = null; PIP.el = null; PIP.track = null;
  }
  function updatePip() {
    // janela flutuante do navegador: some se a tela parou ou você parou de assistir
    if (PIP.native && (!V.channel || !V.watching.has(PIP.native) || V.screens.get(PIP.native) !== PIP.nativeTrack)) closeNativePip();
    if (V.viewing || !V.channel) PIP.closed = false;
    const id = !V.viewing && V.channel && !PIP.closed && !PIP.native ? pipTarget() : null;
    if (!id) { removePip(); return; }
    let box = $("#vpip");
    if (box && PIP.id === id && PIP.track === V.screens.get(id)) return;
    removePip();
    const track = V.screens.get(id);
    box = document.createElement("div"); box.id = "vpip"; box.className = "vpip";
    const nameOf = () => { const p = people().find(x => x.id === id); return p ? p.name : id; };
    box.innerHTML = '<div class="vpip-bar" title="Arraste para mover • 2 cliques: voltar para a sala"><span>🔴 Tela de ' + esc(nameOf()) + '</span>' +
      (nativePipOk() ? '<button data-p="native" title="Janela flutuante (por cima de tudo)">⧉</button>' : "") +
      '<button data-p="back" title="Voltar para a sala">⤢</button><button data-p="x" title="Fechar a miniatura (continua assistindo na sala)">✕</button></div>';
    const el = track.attach(); el.muted = true; el.playsInline = true; el.autoplay = true;
    box.appendChild(el);
    document.body.appendChild(box);
    PIP.id = id; PIP.el = el; PIP.track = track;
    try { const p = JSON.parse(localStorage.getItem("vyron.pipPos") || "null"); if (p) { box.style.right = Math.max(0, p.r) + "px"; box.style.bottom = Math.max(0, p.b) + "px"; } } catch (e) {}
    const back = () => { if (A().S.serverId !== V.serverId) A().openServer(V.serverId).then(show); else show(); };
    box.querySelector('[data-p="back"]').onclick = back;
    box.querySelector('[data-p="x"]').onclick = () => { PIP.closed = true; removePip(); };
    const nb = box.querySelector('[data-p="native"]'); if (nb) nb.onclick = () => nativePip(id);
    el.ondblclick = back;
    const bar = box.querySelector(".vpip-bar");
    bar.ondblclick = e => { if (!e.target.closest("button")) back(); };
    bar.onpointerdown = e => {   // arrastar pela barrinha
      if (e.button !== 0 || e.target.closest("button")) return;
      e.preventDefault(); bar.setPointerCapture(e.pointerId);
      const r0 = box.getBoundingClientRect(), x0 = e.clientX, y0 = e.clientY;
      bar.onpointermove = ev => {
        const left = Math.min(Math.max(0, r0.left + ev.clientX - x0), innerWidth - r0.width), top = Math.min(Math.max(0, r0.top + ev.clientY - y0), innerHeight - r0.height);
        box.style.right = (innerWidth - left - r0.width) + "px"; box.style.bottom = (innerHeight - top - r0.height) + "px";
      };
      bar.onpointerup = () => { bar.onpointermove = null; bar.onpointerup = null;
        try { localStorage.setItem("vyron.pipPos", JSON.stringify({ r: parseFloat(box.style.right) || 16, b: parseFloat(box.style.bottom) || 16 })); } catch (e) {} };
    };
  }
  /** Janela flutuante do navegador (Picture-in-Picture): fica por cima de tudo, até fora do navegador. */
  async function nativePip(id) {
    const track = V.screens.get(id);
    if (!track) { A().toast("A tela ainda está carregando."); return; }
    if (PIP.native === id) { closeNativePip(); return; }
    closeNativePip();
    // um vídeo só dela (fora da página): redesenhar a sala não fecha a janela flutuante
    const el = track.attach(); el.muted = true; el.playsInline = true; el.autoplay = true;
    el.style.cssText = "position:fixed;left:-10000px;top:0;width:320px;height:180px";
    document.body.appendChild(el);
    PIP.native = id; PIP.nativeEl = el; PIP.nativeTrack = track;
    el.addEventListener("leavepictureinpicture", () => { if (PIP.nativeEl === el) { PIP.native = null; PIP.nativeTrack = null; try { track.detach(el); } catch (e) {} el.remove(); PIP.nativeEl = null; updatePip(); } });
    try {
      if (el.readyState < 1) await new Promise(r => { el.onloadedmetadata = r; setTimeout(r, 3000); });
      await el.requestPictureInPicture();
      removePip();
    } catch (e) { A().toast("Não deu para abrir a janela flutuante: " + (e.message || e)); PIP.native = null; PIP.nativeTrack = null; try { track.detach(el); } catch (x) {} el.remove(); PIP.nativeEl = null; }
  }
  function closeNativePip() {
    const el = PIP.nativeEl, t = PIP.nativeTrack;
    PIP.native = null; PIP.nativeEl = null; PIP.nativeTrack = null;
    if (!el) return;
    try { if (document.pictureInPictureElement === el) document.exitPictureInPicture().catch(() => {}); } catch (e) {}
    try { if (t) t.detach(el); } catch (e) {}
    el.remove();
  }
  function paintSpeaking() { document.querySelectorAll(".vtile").forEach(t => t.classList.toggle("speaking", V.speaking.has(t.dataset.id))); paintSidebarTalk(); }
  /** v7.02: o anel verde também na lista de canais (quem está na sua sala) */
  function paintSidebarTalk() {
    const uids = new Set();
    for (const id of V.speaking) { const m = /^u(\d+)_/.exec(id); if (m) uids.add(m[1]); }
    const ch = V.channel ? String(V.channel.id) : "";
    document.querySelectorAll(".voice-user[data-uid]").forEach(el => el.classList.toggle("speaking", !!ch && el.dataset.from === ch && uids.has(el.dataset.uid)));
  }

  // ── v7.02: quem está falando, NA HORA ─────────────────────────
  // Antes o anel esperava o aviso do servidor de voz (LiveKit), que chega com meio segundo a um segundo de atraso.
  // Agora o som de cada pessoa (o que você recebe) e o seu (o que você envia) é medido aqui mesmo, 16 vezes por segundo.
  // O aviso do servidor continua valendo só para quem não dá para medir (ex.: voz nativa do app Android).
  const TALK = { ctx: null, an: new Map(), last: new Map(), server: new Set(), timer: 0, tick: 0 };
  function talkCtx() {
    if (!TALK.ctx) { try { TALK.ctx = new (window.AudioContext || window.webkitAudioContext)(); } catch (e) { return null; } }
    if (TALK.ctx.state === "suspended") TALK.ctx.resume().catch(() => {});
    return TALK.ctx;
  }
  function talkWatch(id, mst) {
    talkUnwatch(id);
    if (!id || !mst || mst.readyState === "ended") return;
    const ctx = talkCtx(); if (!ctx) return;
    try {
      const src = ctx.createMediaStreamSource(new MediaStream([mst]));
      const an = ctx.createAnalyser(); an.fftSize = 1024; an.smoothingTimeConstant = 0;
      src.connect(an);   // só mede: não vai para a saída de som (quem toca é o elemento de áudio de sempre)
      TALK.an.set(id, { src, an, buf: new Float32Array(an.fftSize), alive: false });
    } catch (e) { return; }
    if (!TALK.timer) TALK.timer = setInterval(talkTick, VyMedia.touch() ? 100 : 60);   // v7.84: no celular 10×/s basta para o anel de fala (era 16×/s)
  }
  function talkUnwatch(id) { const a = TALK.an.get(id); if (a) { try { a.src.disconnect(); } catch (e) {} TALK.an.delete(id); } TALK.last.delete(id); }
  function talkReset() { for (const id of [...TALK.an.keys()]) talkUnwatch(id); TALK.server = new Set(); TALK.last.clear(); clearInterval(TALK.timer); TALK.timer = 0; }
  function talkTick() {
    if (V.trtc) return;   // sala do Tencent: o volume vem dele (já é rápido)
    const now = performance.now();
    for (const [id, a] of TALK.an) {
      a.an.getFloatTimeDomainData(a.buf);
      let sum = 0; for (let i = 0; i < a.buf.length; i++) sum += a.buf[i] * a.buf[i];
      const rms = Math.sqrt(sum / a.buf.length);
      if (rms > 0.0005) a.alive = true;
      if (rms > 0.012) TALK.last.set(id, now);   // ~ -38 dB: voz; o fundo já chega cortado (IA + corte de fundo de quem fala)
    }
    const next = new Set();
    for (const [id, t] of TALK.last) if (now - t < 300) next.add(id);
    for (const id of TALK.server) { const a = TALK.an.get(id); if (!a || !a.alive) next.add(id); }
    if (V.muted || V.deaf) next.delete(myId());
    const changed = next.size !== V.speaking.size || [...next].some(x => !V.speaking.has(x));
    if (changed) { V.speaking = next; paintSpeaking(); }
    else if (++TALK.tick % 8 === 0) paintSidebarTalk();   // a lista de canais é redesenhada às vezes: repinta
  }

  // painel "Voz conectada" acima do usuário
  function dock() {
    let d = $("#voiceDock");
    if (!V.channel || (!V.room && !V.trtc)) { if (d) d.remove(); return; }
    if (!d) { d = document.createElement("div"); d.id = "voiceDock"; d.className = "voice-dock"; const ub = $("#userbar"); if (!ub) return; ub.parentNode.insertBefore(d, ub); }
    d.innerHTML = '<div class="row"><div class="sp"><div class="vt">● Voz conectada</div><div class="vs" id="vdGo" title="Abrir a sala">🔊 ' + esc(V.channel.name) + '</div></div>' +
      '<button class="icon-btn" id="vdMic" title="' + (V.muted ? "Ativar microfone" : "Silenciar") + '">' + (V.muted || V.deaf ? "🔇" : "🎙️") + '</button>' +
      '<button class="icon-btn" id="vdDeaf" title="' + (V.deaf ? "Voltar a ouvir" : "Ensurdecer") + '">' + (V.deaf ? "🔕" : "🎧") + '</button>' +
      '<button class="icon-btn" id="vdLeave" title="Sair da sala">📞</button></div>';
    $("#vdGo").onclick = () => { if (A().S.serverId !== V.serverId) A().openServer(V.serverId).then(show); else show(); };
    $("#vdMic").onclick = toggleMute; $("#vdDeaf").onclick = toggleDeaf; $("#vdLeave").onclick = () => leave(false);
  }

  // ── avisos do servidor ─────────────────────────────────────
  async function hubEvent(name, args) {
    if (!V.channel) return;
    switch (name) {
      case "ScreenViewers": {   // v7.38: quem está assistindo cada tela (o app do Windows já mostrava)
        const [cid, sharer, names] = args;
        if (!V.channel || cid !== V.channel.id) break;
        V.viewers.set(+sharer, Array.isArray(names) ? names.slice(0, 50).map(String) : []);
        render(); break;
      }
      case "VoiceModeChanged": {
        const [cid, mode] = args;
        // v6.16: a web também entra no modo vídeo (Tencent) — troca de sala sozinha, como o app
        const cur = V.trtc ? "trtc" : "livekit";
        if (cid === V.channel.id && mode && mode !== cur && !V.joining) {
          const ch = V.channel;
          A().toast(mode === "trtc" ? "A sala passou para o modo vídeo (Tencent). Reconectando..." : "A sala voltou para o servidor do VYRON. Reconectando...", true);
          await leave(true); await join(ch);
        }
        break;
      }
      case "VoiceRefresh": {   // v6.5: a sala mudou de VPS de voz (a anterior caiu): reconecta na nova
        const [cid] = args;
        if (cid === V.channel.id && !V.joining) { const ch = V.channel; A().toast("Reconectando a sala de voz em outro servidor..."); await leave(true); await join(ch); }
        break;
      }
      case "VoiceElsewhere": { const [cid] = args; if (cid === V.channel.id && !V.joining) await elsewhere(); break; }   // v6.18
      case "VoiceKicked": { const [cid, by] = args; if (cid === V.channel.id) { clearResume(); A().toast("Você foi desconectado da sala por " + (by || "um moderador") + "."); V.leaving = true; await cleanup(false); } break; }
      case "VoiceMoveTo": {   // (servidor, canal, nome do canal, quem moveu)
        const [, cid, cname, by] = args;
        if (cid === V.channel.id) break;
        const c = A().S.channels.find(x => x.id === cid) || { id: cid, name: cname || "sala", type: "Voice" };
        A().toast("Você foi movido para 🔊 " + c.name + (by ? " por " + by : "") + ".");
        await leave(true); await join(c);
        break;
      }
      case "VoiceModerated": {
        const [sid, mute, deaf, by] = args;
        if (sid && sid !== V.serverId) break;
        if ((mute && !V.modMute) || (deaf && !V.modDeaf)) A().toast("Um moderador " + (deaf ? "ensurdeceu" : "silenciou") + " você" + (by ? " (" + by + ")" : "") + ".");
        // v6.16: no Tencent quem segura é o próprio VYRON (no servidor próprio o servidor de voz também segura)
        V.modMute = !!mute; V.modDeaf = !!deaf;
        if ((mute && !V.muted) || (deaf && !V.deaf)) {
          if (mute) V.muted = true;
          if (deaf) { V.deaf = true; applyPlayback(); }
          try { if (V.room || V.trtc) await setMic(false); } catch (e) {}
          await pushState(); render(); dock();
        }
        break;
      }
      case "VoiceMediaDenied": {   // v6.16: o servidor recusou câmera/tela (fora do plano) → desliga
        const [cid] = args;
        if (cid !== V.channel.id) break;
        if (V.camPub) await toggleCamera();
        if (V.screenPub) await stopScreen();
        break;
      }
    }
  }
  /** v6.18: a conta entrou numa sala em outro aparelho (app, outra aba, outro PC): aqui sai — sem tentar voltar. */
  async function elsewhere() {
    if (!V.channel || V.leaving) return;
    clearResume();
    V.leaving = true;
    A().toast("Você entrou numa sala de voz com esta conta em outro lugar (no app ou em outra aba). Aqui a voz foi desligada.");
    await cleanup(false);
  }
  async function onReconnected() {
    if (V.channel && A().rt) { try { await A().rt.invoke("VoiceJoin", V.channel.id); await pushState(); } catch (e) {} return; }
    // v6.14: a sala caiu enquanto a internet estava fora → entra de novo sozinho (nesta página você já tinha clicado: o som é liberado)
    const r = !V.joining && navigator.userActivation && navigator.userActivation.hasBeenActive ? readResume() : null;
    if (r && r.serverId === A().S.serverId) {
      const c = (A().S.channels || []).find(x => x.id === r.channelId);
      if (c) { A().toast("Voltando para " + c.name + "...", true); try { await open(c); } catch (e) {} return; }
    }
    offerResume();
  }

  window.addEventListener("beforeunload", () => { try { if (V.room) V.room.disconnect(); if (V.trtc) V.trtc.leave(); if (V.sa) V.sa.close(); } catch (e) {} });
  // saiu da tela da sala (abriu outro canal): a sala continua tocando
  document.addEventListener("click", e => { if (e.target.closest('[data-act="channel"],[data-act="dm"],[data-act="friends"],[data-act="home"],[data-act="server"],[data-act="inbox"],[data-act="feedback"]')) { V.viewing = false; setTimeout(() => { updatePip(); syncVideoQuality(""); }, 0); } }, true);

  // ── v6.14: voltar para a sala depois de recarregar a página ou de uma queda ──
  const RESUME_KEY = "vyron.voiceResume", RESUME_MS = 15 * 60 * 1000;
  let resumeTimer = 0;
  function saveResume() {
    if (!V.channel || !A().S.me) return;
    const put = () => { if (!V.channel) return; try { localStorage.setItem(RESUME_KEY, JSON.stringify({ uid: A().S.me.id, serverId: V.serverId, channelId: V.channel.id, name: V.channel.name, at: Date.now() })); } catch (e) {} };
    put(); clearInterval(resumeTimer); resumeTimer = setInterval(put, 60000);
  }
  function clearResume() { clearInterval(resumeTimer); resumeTimer = 0; try { localStorage.removeItem(RESUME_KEY); } catch (e) {} }
  function readResume() {
    try {
      const r = JSON.parse(localStorage.getItem(RESUME_KEY) || "null");
      if (!r || !A().S.me || r.uid !== A().S.me.id || Date.now() - r.at > RESUME_MS) { if (r) clearResume(); return null; }
      return r;
    } catch (e) { return null; }
  }
  /** Ao abrir/recarregar: estava numa sala há pouco → aviso com "Voltar para a sala" (o navegador exige um clique para liberar o som). */
  function offerResume() {
    if (V.channel || V.joining || document.getElementById("vResume")) return;
    const r = readResume(); if (!r) return;
    const srv = (A().S.servers || []).find(x => x.id === r.serverId);
    if (!srv) { clearResume(); return; }
    const el = document.createElement("div"); el.id = "vResume"; el.className = "vresume";
    el.innerHTML = '<span>Você estava em <b>🔊 ' + esc(r.name) + "</b> (" + esc(srv.name) + ')</span><button class="btn primary sm">Voltar para a sala</button><button class="icon-btn" title="Não voltar">✕</button>';
    el.querySelector(".btn").onclick = async () => {
      el.remove();
      try {
        if (A().S.serverId !== r.serverId) await A().openServer(r.serverId);
        const c = (A().S.channels || []).find(x => x.id === r.channelId) || { id: r.channelId, name: r.name, type: "Voice" };
        await open(c);
      } catch (e) { A().toast(e.message || String(e)); }
    };
    el.querySelector(".icon-btn").onclick = () => { clearResume(); el.remove(); };
    document.body.appendChild(el);
    setTimeout(() => { if (el.isConnected) el.remove(); }, RESUME_MS);
  }

  // v6.79: o que sai e o que chega não aparece mais na web; para o suporte: VyVoice.diag() no console (F12)
  const diag = () => ({ saindo: V.outDiag || "", agora: V.liveQ || "", teto: V.screenPub ? V.quality : "", chegando: Object.fromEntries([...V.inq].map(([k, v]) => [k, v.text + (v.tip ? " | " + v.tip.replace(/\n/g, " | ") : "")])) });
  // ── v7.36: o que o menu da pessoa (app.js › userMenu) usa: volume e silenciar só para você ──
  function peerOf(uid) { if (!V.channel || !uid) return null; const p = people().find(x => !x.local && x.uid === uid); return p ? p.id : null; }
  function saveVolumes() { try { localStorage.setItem("vyron.voiceVolumes2", JSON.stringify(Object.fromEntries(V.volumes))); } catch (e) {} }
  const prevVol = new Map();
  const peer = {
    has: uid => !!peerOf(uid),
    volume: uid => { const id = peerOf(uid); return id ? (V.volumes.get(id) ?? 100) : 100; },
    setVolume(uid, v) { const id = peerOf(uid); if (!id) return; V.volumes.set(id, Math.max(0, Math.min(100, +v || 0))); applyPlayback(); saveVolumes(); if ($("#vGrid")) { const r = $("#vGrid").querySelector('.vtile[data-id="' + CSS.escape(id) + '"] input[type=range]'); if (r) r.value = V.volumes.get(id); } },
    mutedForMe: uid => { const id = peerOf(uid); return !!id && (V.volumes.get(id) ?? 100) === 0; },
    setMutedForMe(uid, on) { const id = peerOf(uid); if (!id) return; if (on) { const cur = V.volumes.get(id) ?? 100; if (cur > 0) prevVol.set(id, cur); peer.setVolume(uid, 0); } else peer.setVolume(uid, prevVol.get(id) || 100); }
  };
  // ── v7.61: telas nativas do Android — o estado da sala para a tela nativa e os comandos que vêm dela ──
  function nativeState() {
    if (!V.channel) return null;
    const app = A(), srv = (app.S.servers || []).find(x => x.id === V.serverId), list = (V.room || V.trtc) ? people() : [];
    return { kind: "voice", serverId: V.serverId, channelId: V.channel.id, title: V.channel.name, sub: srv ? srv.name : "", status: V.joining ? "Conectando…" : "",
      connecting: !!V.joining || (!V.room && !V.trtc), muted: !!(V.muted || V.deaf), deaf: !!V.deaf, cam: !!V.camPub, camOk: !!(V.video || V.nv), canFlip: !!V.camPub && VyMedia.touch(),
      native: !!(V.nv || V.nw), me: myId(),
      screenOk: !!(V.room && !V.trtc && window.VyNative && VyNative.canLiveScreen && !V.liveScreenOff), sharing: !!V.screenPub, screenStarting: !!(V.screenPub && V.screenPub.starting),   // v7.64
      people: list.map(p => ({ id: p.id, uid: p.uid || 0, name: String(p.name || "").replace(/ \(você\)$/, ""), avatar: p.avatar || "", muted: !!p.muted, speaking: V.speaking.has(p.id),
        cam: p.local ? !!V.camPub : !!V.cams.get(p.id), screen: p.local ? !!V.screenPub : V.screens.has(p.id), me: !!p.local })) };
  }
  /** a tela nativa mostra as câmeras pelo app: a página para de baixar as mesmas câmeras (não gasta internet em dobro) */
  function pageVideo(on) {
    V.noPageVideo = !on;
    if (!V.room || !V.LK) return;
    const S = V.LK.Track.Source;
    for (const p of V.room.remoteParticipants.values()) for (const pub of p.trackPublications.values()) {
      if (p.identity === myId()) continue;
      if (pub.source === S.ScreenShare || pub.source === S.ScreenShareAudio) {   // v7.66: a tela nativa mostra a transmissão — a página não baixa a mesma em dobro
        if (on) onRemotePub(pub, p); else { try { pub.setSubscribed(false); } catch (e) {} }
        continue;
      }
      if (pub.source !== S.Camera) continue;
      if (on) onRemotePub(pub, p); else { try { pub.setSubscribed(false); } catch (e) {} }
    }
  }
  /** v7.64: "Transmitir tela" da tela nativa da sala (o tipo — texto ou jogo — vem de lá) */
  async function nativeScreen(mode) {
    if (V.screenPub) return stopScreen();
    if (!(V.room && !V.trtc && window.VyNative && VyNative.canLiveScreen && !V.liveScreenOff)) { A().toast("Para transmitir a tela nesta sala, use a Versão completa."); return; }
    if (mode === "game" || mode === "text") { V.mode = mode; savePrefs(); }
    V.skipShareAsk = true;
    try { if (!(await startLiveScreen())) A().toast("A transmissão nativa não começou — tente pela Versão completa."); }
    finally { V.skipShareAsk = false; }
  }
  function nativeCmd(a, d) {
    if (a === "screen") return nativeScreen(d && d.mode);   // v7.64
    if (a === "mute") return toggleMute();
    if (a === "deaf") return toggleDeaf();
    if (a === "cam") return toggleCamera();
    if (a === "flip") return switchCamera();
    if (a === "leave") return leave();
    if (a === "pageVideoOff") return pageVideo(false);
    if (a === "pageVideoOn") return pageVideo(true);
    if (a === "web") return show();
  }

  window.VyVoice = { nativeState, nativeCmd, diag, peer, toggleMute, toggleDeaf, get muted() { return V.muted; }, get deaf() { return V.deaf; }, open, leave, offerResume, hubEvent, onReconnected, planChanged, decoChanged: (uid, d) => { decoCache.set(uid, d || null); if (V.channel && $("#vGrid")) render(); }, show: () => { if (V.channel) show(); }, get channelId() { return V.channel ? V.channel.id : 0; }, get serverId() { return V.channel ? V.serverId : 0; } };
})();
