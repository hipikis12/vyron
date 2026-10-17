// VYRON v6.31 — recebe a câmera do celular (pareada pelo QR Code) nas páginas de chamada do app: sala no servidor
// próprio (room.html), chamada privada (call.html) e sala no Tencent (phonecam.html, que entrega os quadros ao app).
// O app repassa a oferta do celular ({type:"phoneOffer"}); aqui sai a resposta ({type:"phoneAnswer"}) e o estado.
// A página que usa liga PhoneCam.onTrack(track) e PhoneCam.onEnd(motivo).
"use strict";
(function () {
  const post = m => { try { chrome.webview.postMessage(m); } catch (e) {} };
  const S = { pc: null, dc: null, track: null, seq: 0, device: "", facing: "", torch: false, torchOn: false };
  const api = { onTrack: null, onEnd: null };

  function state(extra) {
    post(Object.assign({ type: "phoneState", connected: !!(S.pc && S.pc.connectionState === "connected"), device: S.device, facing: S.facing, torch: S.torch, torchOn: S.torchOn }, extra || {}));
  }
  function close(bye) {
    if (bye && S.dc) { try { S.dc.send(JSON.stringify({ cmd: "bye" })); } catch (e) {} }
    const pc = S.pc; S.pc = null; S.dc = null;
    if (pc) { try { pc.close(); } catch (e) {} }
    const had = S.track; S.track = null; S.facing = ""; S.torch = false; S.torchOn = false;
    return had;
  }
  function gather(pc) {
    if (pc.iceGatheringState === "complete") return Promise.resolve();
    return new Promise(res => { const t = setTimeout(res, 3500); pc.addEventListener("icegatheringstatechange", () => { if (pc.iceGatheringState === "complete") { clearTimeout(t); res(); } }); });
  }
  async function offer(m) {
    const had = close(false);
    S.seq = m.seq; S.device = String(m.device || "Celular").slice(0, 40);
    const pc = new RTCPeerConnection({ iceServers: Array.isArray(m.ice) ? m.ice : [], bundlePolicy: "max-bundle" });
    S.pc = pc;
    pc.ontrack = e => {
      if (S.pc !== pc || e.track.kind !== "video") return;
      S.track = e.track;
      try { api.onTrack && api.onTrack(e.track, !!had); } catch (err) { console.error(err); }
    };
    pc.ondatachannel = e => {
      const dc = e.channel; S.dc = dc;
      dc.onmessage = ev => {
        let s = {}; try { s = JSON.parse(ev.data); } catch (err) { return; }
        S.facing = s.facing === "user" ? "user" : s.facing === "environment" ? "environment" : "";
        S.torch = !!s.torch; S.torchOn = !!s.torchOn;
        if (s.device) S.device = String(s.device).slice(0, 40);
        state();
      };
    };
    pc.onconnectionstatechange = () => {
      if (S.pc !== pc) return;
      const s = pc.connectionState;
      if (s === "failed" || s === "closed") {
        const t = close(false);
        if (t) { try { api.onEnd && api.onEnd("lost"); } catch (err) {} }
        state({ lost: true });
      } else state();
    };
    try {
      await pc.setRemoteDescription({ type: "offer", sdp: m.sdp });
      await pc.setLocalDescription(await pc.createAnswer());
      await gather(pc);
      if (S.pc !== pc) return;
      post({ type: "phoneAnswer", seq: m.seq, sdp: pc.localDescription.sdp });
    } catch (e) { close(false); state({ lost: true, error: e.message }); }
  }

  window.PhoneCam = {
    get track() { return S.track; },
    get facing() { return S.facing; },
    set onTrack(f) { api.onTrack = f; },
    set onEnd(f) { api.onEnd = f; },
    /** Mensagens do app; devolve true se era da câmera do celular. */
    handle(m) {
      if (!m || typeof m.type !== "string" || m.type.indexOf("phone") !== 0) return false;
      if (m.type === "phoneOffer") offer(m);
      else if (m.type === "phoneCmd") { if (S.dc && S.dc.readyState === "open") { try { S.dc.send(JSON.stringify(m.cmd)); } catch (e) {} } }
      else if (m.type === "phoneEnd") { const t = close(true); if (t) { try { api.onEnd && api.onEnd("stopped"); } catch (e) {} } }
      else return false;
      return true;
    },
    /** A pessoa desligou a câmera pela página (botão da câmera): avisa o celular e o app. */
    stop() { close(true); post({ type: "phoneState", connected: false, stopped: true }); }
  };
})();
