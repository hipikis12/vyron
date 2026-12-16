// VYRON web (v6.76) — o que este PC e esta internet aguentam DE VERDADE, medido no navegador, antes e durante a transmissão.
//  • Antes de escolher a qualidade: placa de vídeo (codifica H.264/VP9 por hardware?), processador (núcleos), tela
//    (tamanho e Hz) e o upload medido mandando dados de verdade para o servidor. Cada qualidade ganha um selo:
//    ✓ aguenta / ⚠ pode travar / ✕ não aguenta — e a melhor que aguenta vem marcada.
//  • Durante a transmissão: desce um degrau quando o PC ou a internet não dão conta e SOBE de volta (até a escolhida)
//    quando sobra folga — a melhor qualidade possível em cada momento.
//  • Para quem assiste: se o PC não está conseguindo mostrar os quadros (descarta/congela) ou a internet está perdendo
//    pacotes, recebe a camada mais leve por um tempo e tenta a melhor de novo depois.
// As decisões são funções puras (testadas em tools/page-tests/test_caps.py); a medição usa só APIs do navegador.
"use strict";
(function () {
  const C = {};
  let cache = null, running = null;

  /** Taxa de atualização da tela (Hz), medida com quadros de animação (aba visível); na dúvida, 60. */
  function measureHz() {
    return new Promise(res => {
      if (document.visibilityState !== "visible" || typeof requestAnimationFrame !== "function") { res(60); return; }
      const ts = []; let done = false;
      const end = () => { if (done) return; done = true;
        if (ts.length < 8) { res(60); return; }
        const d = []; for (let i = 1; i < ts.length; i++) d.push(ts[i] - ts[i - 1]);
        d.sort((a, b) => a - b); const med = d[Math.floor(d.length / 2)];
        const hz = 1000 / med; res([30, 50, 60, 75, 90, 100, 120, 144, 165, 240].reduce((b, x) => Math.abs(x - hz) < Math.abs(b - hz) ? x : b, 60)); };
      const step = t => { ts.push(t); if (ts.length >= 40) end(); else requestAnimationFrame(step); };
      requestAnimationFrame(step); setTimeout(end, 1200);
    });
  }

  /** A placa de vídeo codifica este formato nesse tamanho? ("powerEfficient" = hardware). Na dúvida, não. */
  async function hwEncode(codec, w, h, fps, kbps) {
    try {
      if (codec === "h264") {
        const caps = window.RTCRtpSender && RTCRtpSender.getCapabilities && RTCRtpSender.getCapabilities("video");
        if (!caps || !caps.codecs.some(c => /h264/i.test(c.mimeType))) return false;
      }
      if (!navigator.mediaCapabilities || !navigator.mediaCapabilities.encodingInfo) return false;
      const r = await navigator.mediaCapabilities.encodingInfo({ type: "webrtc", video: { contentType: "video/" + (codec === "h264" ? "H264" : codec.toUpperCase()), width: w, height: h, bitrate: kbps * 1000, framerate: fps } });
      return !!(r && r.supported && r.powerEfficient);
    } catch (e) { return false; }
  }
  C.hwEncode = hwEncode;

  /** Este PC mostra este formato sem engasgar? (para quem assiste) */
  C.decodeOk = async (codec, w, h, fps) => {
    try {
      if (!navigator.mediaCapabilities || !navigator.mediaCapabilities.decodingInfo) return true;
      const r = await navigator.mediaCapabilities.decodingInfo({ type: "webrtc", video: { contentType: "video/" + (codec === "h264" ? "H264" : String(codec || "vp8").toUpperCase()), width: w, height: h, bitrate: 4e6, framerate: fps } });
      return !r || !r.supported ? true : !!r.smooth;
    } catch (e) { return true; }
  };

  /**
   * Upload de verdade: manda dados aleatórios para o servidor e mede do começo do envio até a resposta (o servidor só
   * responde depois de receber tudo, então o "buffer" do PC não engana a medida). Primeiro 256 KB; se foi rápido, um
   * pacote maior (~3 s de envio, até 6 MB) para medir direito. Devolve kbit/s ou null (não deu para medir).
   */
  function postTimed(url, headers, bytes, maxMs) {
    return new Promise(res => {
      let buf; try { buf = new Uint8Array(bytes); for (let i = 0; i < bytes; i += 65536) crypto.getRandomValues(buf.subarray(i, Math.min(bytes, i + 65536))); } catch (e) { res(null); return; }
      const x = new XMLHttpRequest(); let t0 = 0, done = false;
      const end = v => { if (done) return; done = true; clearTimeout(timer); res(v); };
      const timer = setTimeout(() => { try { x.abort(); } catch (e) {} end(null); }, maxMs);
      x.onload = () => end(x.status >= 200 && x.status < 300 && t0 ? performance.now() - t0 : null);
      x.onerror = x.onabort = () => end(null);
      try {
        x.open("POST", url, true);
        for (const k in (headers || {})) x.setRequestHeader(k, headers[k]);
        x.setRequestHeader("Content-Type", "application/octet-stream");
        t0 = performance.now(); x.send(buf);
      } catch (e) { end(null); }
    });
  }
  C.measureUpload = async (url, headers, opts) => {
    opts = opts || {};
    const first = 256 * 1024, maxMs = opts.maxMs || 7000;
    const t1 = await postTimed(url, headers, first, maxMs);
    if (!t1) return null;
    const k1 = first * 8 / t1;   // kbit/s (bytes/ms × 8)
    if (t1 > 2500) return Math.round(k1);   // internet lenta: já deu para saber
    const big = Math.max(1024 * 1024, Math.min(opts.maxBytes || 6 * 1024 * 1024, Math.round(k1 / 8 * 3000)));
    const t2 = await postTimed(url, headers, big, maxMs);
    return Math.round(t2 ? Math.max(k1, big * 8 / t2) : k1);
  };

  /**
   * v6.77: teste de codificação de verdade — codifica por ~3 s uma imagem 1080p mexendo, pedindo 60 quadros por segundo,
   * com o mesmo codec e o mesmo jeito da transmissão (sem internet: tudo dentro do navegador). Devolve quantos quadros por
   * segundo este PC conseguiu codificar ({ fps, lim, impl, hw }) ou null.
   */
  C.encodeProbe = async (codec, ms) => {
    ms = ms || 3000;
    if (!window.RTCPeerConnection || !RTCRtpSender.getCapabilities) return null;
    const caps = (RTCRtpSender.getCapabilities("video") || { codecs: [] }).codecs.filter(x => x.mimeType.toLowerCase() === "video/" + codec);
    if (!caps.length) return null;
    const W = 1920, H = 1080, cv = document.createElement("canvas"); cv.width = W; cv.height = H;
    const g = cv.getContext("2d"); let n = 0;
    // uma "cena" com bastante detalhe (formas, degradês e texto) andando na diagonal, como um jogo ou um vídeo:
    // imagem lisa seria fácil demais e enganaria o teste
    const tex = document.createElement("canvas"); tex.width = W + 256; tex.height = H + 144;
    { const t = tex.getContext("2d"); let sd = 7; const R = () => (sd = (sd * 16807) % 2147483647) / 2147483647;
      const gr = t.createLinearGradient(0, 0, tex.width, tex.height); gr.addColorStop(0, "#1b3a5a"); gr.addColorStop(1, "#5a2a1b"); t.fillStyle = gr; t.fillRect(0, 0, tex.width, tex.height);
      for (let i = 0; i < 900; i++) { t.fillStyle = "hsl(" + Math.floor(R() * 360) + "," + (40 + Math.floor(R() * 50)) + "%," + (20 + Math.floor(R() * 60)) + "%)";
        const x = R() * tex.width, y = R() * tex.height, r = 4 + R() * 60;
        if (i % 3) t.fillRect(x, y, r * 1.6, r); else { t.beginPath(); t.arc(x, y, r, 0, 6.283); t.fill(); } }
      t.font = "22px monospace"; t.fillStyle = "rgba(255,255,255,.85)"; for (let y = 30; y < tex.height; y += 34) t.fillText("function frame(" + y + ") { return draw(scene, camera, " + (y * 7 % 997) + "); }", 20 + (y * 13) % 300, y); }
    const paint = () => { n++; g.drawImage(tex, -((n * 9) % 256), -((n * 5) % 144)); g.fillStyle = "#fff"; g.fillRect((n * 31) % W, (n * 17) % H, 120, 120); };
    paint(); const timer = setInterval(paint, 1000 / 60);
    let track = null, a = null, b = null;
    try {
      track = cv.captureStream(60).getVideoTracks()[0]; try { track.contentHint = "motion"; } catch (e) {}
      a = new RTCPeerConnection(); b = new RTCPeerConnection();
      a.onicecandidate = e => e.candidate && b.addIceCandidate(e.candidate).catch(() => {});
      b.onicecandidate = e => e.candidate && a.addIceCandidate(e.candidate).catch(() => {});
      const enc = Object.assign({ maxBitrate: 20000000, maxFramerate: 60 }, codec === "vp9" ? { scalabilityMode: "L1T3" } : {});
      const tr = a.addTransceiver(track, { direction: "sendonly", sendEncodings: [enc] });
      tr.setCodecPreferences(caps);
      // sem internet no meio, mas o controle de banda do navegador começa devagar: aqui ele já começa em 12 Mbps
      // (senão o teste mediria a "subida" da banda, não o PC)
      const fast = sdp => sdp.replace(/a=fmtp:(\d+) (.*)/g, (m, pt, rest) => "a=fmtp:" + pt + " " + rest + ";x-google-min-bitrate=8000;x-google-start-bitrate=12000;x-google-max-bitrate=20000");
      await a.setLocalDescription(); await b.setRemoteDescription({ type: "offer", sdp: fast(a.localDescription.sdp) });
      await b.setLocalDescription(); await a.setRemoteDescription({ type: "answer", sdp: fast(b.localDescription.sdp) });
      try { const p = tr.sender.getParameters(); p.degradationPreference = "maintain-resolution"; await tr.sender.setParameters(p); } catch (e) {}
      const read = async () => { let o = null, src = 0; (await tr.sender.getStats()).forEach(r => { if (r.type === "outbound-rtp" && (r.kind === "video" || r.mediaType === "video")) o = r; else if (r.type === "media-source" && r.kind === "video") src = r.framesPerSecond || 0; }); if (o) o._src = src; return o; };
      await new Promise(r => setTimeout(r, 1500));   // aquecer (o codificador começa devagar)
      const s0 = await read(), t0 = performance.now();
      await new Promise(r => setTimeout(r, ms));
      const s1 = await read(), t1 = performance.now();
      if (!s0 || !s1) return null;
      const got = (s1.framesEncoded - s0.framesEncoded) * 1000 / (t1 - t0), src = s1._src || 60;
      if (!(got > 0) || src < 30) return null;   // nada saiu, ou a imagem de teste nem chegou a 30 por segundo: não dá para concluir nada
      // a imagem de teste pode não chegar a 60 (PC lento para desenhar): conta a proporção que o codificador deu conta
      const fps = Math.round(Math.min(60, src >= 20 ? got * 60 / Math.max(got, src) : got));
      return { fps: Math.max(0, fps), enc: Math.round(got), src: Math.round(src), w: s1.frameWidth || 0, lim: s1.qualityLimitationReason || "", impl: s1.encoderImplementation || "", hw: !!s1.powerEfficientEncoder };
    } catch (e) { return null; }
    finally { clearInterval(timer); try { a && a.close(); b && b.close(); } catch (e) {} try { track && track.stop(); } catch (e) {} }
  };
  /** O teste de codificação do codec do modo (guardado junto com a medida). */
  C.probeFor = async codec => {
    if (!cache) return null;
    cache.probe = cache.probe || {};
    if (cache.probe[codec] === undefined) cache.probe[codec] = await C.encodeProbe(codec);
    return cache.probe[codec];
  };

  /** Mede tudo (guardado por 10 min; force = medir de novo). */
  C.measure = async (opts) => {
    opts = opts || {};
    if (!opts.force && cache && Date.now() - cache.at < 10 * 60 * 1000) return cache;
    if (running) return running;
    running = (async () => {
      const dpr = window.devicePixelRatio || 1;
      const r = { at: Date.now(), cores: navigator.hardwareConcurrency || 4, mem: navigator.deviceMemory || 0,
        screen: { w: Math.round((screen.width || 1920) * dpr), h: Math.round((screen.height || 1080) * dpr), hz: 60 }, hw: {}, upKbps: null };
      const [hz, h264, vp9, up] = await Promise.all([
        measureHz(), hwEncode("h264", 1920, 1080, 30, 6000), hwEncode("vp9", 1920, 1080, 30, 6000),
        opts.upload ? C.measureUpload(opts.upload.url, opts.upload.headers) : Promise.resolve(null),
      ]);
      r.screen.hz = hz; r.hw = { h264, vp9 }; r.upKbps = up; r.probe = {};
      cache = r;
      if (opts.mode) await C.probeFor(C.codecFor(opts.mode, r));   // v6.77: o teste de codificação do modo escolhido
      return r;
    })();
    try { return await running; } finally { running = null; }
  };
  C.cached = () => cache;
  C.forget = () => { cache = null; };

  /** O que o processador codifica sozinho (pixels por segundo), pelo número de núcleos. */
  function cpuBudget(cores, codec) {
    const px = cores >= 12 ? 1920 * 1080 * 45 : cores >= 8 ? 1920 * 1080 * 30 : cores >= 6 ? 1280 * 720 * 45 : cores >= 4 ? 1280 * 720 * 30 : 960 * 540 * 30;
    return codec === "vp9" ? px * 0.75 : px;   // VP9 sem placa pesa mais
  }
  C.cpuBudget = cpuBudget;
  /** O codec que a transmissão vai usar com esse modo e esse PC (igual ao que o voice.js tenta primeiro). */
  C.codecFor = (mode, rep) => mode === "game" ? (rep.hw.h264 ? "h264" : "vp8") : (rep.hw.vp9 ? "vp9" : "vp9");

  /**
   * Selo de uma qualidade para este PC: { level: "ok" | "risk" | "no", why, hw }.
   * extraKbps = camadas extras (simulcast) e o som.
   */
  C.judge = (q, rep, mode, extraKbps) => {
    const codec = C.codecFor(mode, rep), hw = codec === "h264" ? !!rep.hw.h264 : codec === "vp9" ? !!rep.hw.vp9 : false;
    const out = { level: "ok", why: "", hw, codec };
    const worse = (lv, why) => { const rank = { ok: 0, risk: 1, no: 2 }; if (rank[lv] > rank[out.level]) { out.level = lv; out.why = why; } else if (rank[lv] === rank[out.level] && lv !== "ok" && !out.why) out.why = why; };
    // tela: quadros acima do que a tela mostra não aparecem; resolução acima da tela não ganha nada
    if (q.fps > (rep.screen.hz || 60) + 2) worse("no", "sua tela vai só até " + rep.screen.hz + " Hz");
    if (q.h > rep.screen.h * 1.1) worse("risk", "maior que a sua tela (" + rep.screen.w + "×" + rep.screen.h + "): não fica mais nítido");
    // v6.77: com o teste de codificação de verdade, vale o que este PC conseguiu (1080p pedindo 60 quadros)
    const pb = rep.probe && rep.probe[codec];
    if (pb && pb.fps > 0) {
      const cap = 1920 * 1080 * Math.min(60, pb.fps) * (pb.fps >= 55 ? 1.5 : 1), need = q.w * q.h * q.fps;
      out.probeFps = pb.fps;
      if (need > cap * 1.15) worse("no", "no teste este PC codificou só " + pb.fps + " quadros por segundo em 1080p");
      else if (need > cap * 0.85) worse("risk", "no limite do que este PC codificou no teste (" + pb.fps + " quadros/s em 1080p)");
    }
    // sem o teste: placa de vídeo aguenta tudo isso; o processador, pelo número de núcleos
    else if (!hw) {
      const need = q.w * q.h * q.fps, can = cpuBudget(rep.cores, codec);
      if (need > can * 1.5) worse("no", "pesado demais para o processador (" + rep.cores + " núcleos, sem a placa de vídeo)");
      else if (need > can) worse("risk", "o processador pode não dar conta (" + rep.cores + " núcleos)");
    }
    // internet: o que essa qualidade manda (mais as camadas extras e o som) contra o upload medido
    if (rep.upKbps) {
      const need = q.kbps * 1.15 + (extraKbps || 0);
      if (need > rep.upKbps * 0.95) worse("no", "precisa ~" + fmtM(need) + " Mbps e a sua internet envia ~" + fmtM(rep.upKbps));
      else if (need > rep.upKbps * 0.7) worse("risk", "a internet fica no limite (~" + fmtM(rep.upKbps) + " Mbps de envio)");
    }
    return out;
  };
  function fmtM(k) { return (k / 1000).toFixed(1).replace(".", ","); }
  C.fmtM = fmtM;

  /** A ordem de preferência: jogo quer quadros; texto quer resolução. */
  C.preference = (mode, qualities) => {
    const by = id => qualities.find(q => q.id === id);
    const ids = mode === "game" ? ["1080p60", "720p60", "1080p30", "720p30", "1080p15", "540p30"] : ["1080p30", "1080p15", "720p30", "1080p60", "720p60", "540p30"];
    return ids.map(by).filter(Boolean).concat(qualities.filter(q => !ids.includes(q.id)));
  };
  /** A melhor qualidade que este PC aguenta (entre as liberadas): a primeira "ok"; sem nenhuma, a primeira "risk"; senão a menor. */
  C.recommend = (qualities, rep, mode, locked, extra) => {
    const list = C.preference(mode, qualities).filter(q => !locked(q));
    return list.find(q => C.judge(q, rep, mode, extra(q)).level === "ok") || list.find(q => C.judge(q, rep, mode, extra(q)).level === "risk") || list[list.length - 1] || qualities[0];
  };

  /**
   * v6.79 (web, qualidade automática): o teto = a melhor que o plano libera, na ordem do tipo, sem passar do que a tela
   * mostra (quadros acima dos Hz e resolução acima da tela não aparecem para ninguém). Sem medida, só o plano.
   */
  const pxr = q => q.w * q.h * q.fps;
  C.ceiling = (qualities, mode, rep, locked) => {
    const list = C.preference(mode, qualities).filter(q => !locked(q)), scr = rep && rep.screen;
    const fit = scr ? list.filter(q => q.fps <= (scr.hz || 60) + 2 && q.h <= (scr.h || 1080) * 1.1) : list;
    return fit[0] || list[list.length - 1] || qualities[0];
  };
  /** v6.79: onde a transmissão começa: a melhor aprovada pelo teste (sem passar do teto); sem teste, 720p30 (ou o teto, se menor). */
  C.start = (qualities, mode, rep, locked, extra) => {
    const ceil = C.ceiling(qualities, mode, rep, locked);
    const notAbove = q => locked(q) || pxr(q) > pxr(ceil) || q.kbps > ceil.kbps;
    if (rep) { const r = C.recommend(qualities, rep, mode, notAbove, extra); return r && !notAbove(r) ? r : ceil; }
    const safe = qualities.find(q => q.id === "720p30");
    if (!safe || pxr(ceil) <= pxr(safe)) return ceil;
    return C.preference(mode, qualities).filter(q => !notAbove(q) && pxr(q) <= pxr(safe))[0] || ceil;
  };
  /** v6.79: o próximo degrau acima (mais pesado, sem passar do teto) que o tipo prefere — jogo não troca 60 por 30 quadros. */
  C.stepUp = (qualities, cur, ceil, mode, locked) => {
    const L = C.preference(mode, qualities).filter(q => !locked(q)), ci = L.findIndex(q => q.id === cur.id);
    return L.filter((q, i) => (ci < 0 || i < ci) && pxr(q) > pxr(cur) * 1.1 && pxr(q) <= pxr(ceil) && q.kbps <= ceil.kbps).sort((a, b) => pxr(a) - pxr(b))[0] || null;
  };

  /**
   * Durante a transmissão (a cada 3 s): st = estado guardado entre as chamadas, s = medida de agora
   * { reason: "cpu" | "bandwidth" | "none" | "other", fps, targetFps, availKbps, sentKbps }.
   * Devolve "down", "up" ou "" (e atualiza st). Desce com 3 medidas ruins seguidas (~9 s); sobe depois de 20 medidas
   * boas seguidas (~60 s) com folga de internet para o degrau de cima.
   */
  C.ladderStep = (st, s, nextUpKbps) => {
    const cpuBad = s.reason === "cpu" && s.fps < s.targetFps * 0.75;   // v7.89: pelo sintoma (o navegador diz), desce em silêncio
    const netBad = s.reason === "bandwidth" && s.availKbps > 0 && s.availKbps < s.targetKbps * 0.6;
    if (cpuBad || netBad) { st.bad = (st.bad || 0) + 1; st.good = 0; st.why = cpuBad ? "cpu" : "net"; }
    else { st.bad = Math.max(0, (st.bad || 0) - 1); }
    if (st.bad >= 3) { st.bad = 0; st.good = 0; return "down"; }
    const fine = (s.reason === "none" || !s.reason) && s.fps >= s.targetFps * 0.9;
    st.good = fine ? (st.good || 0) + 1 : 0;
    if (nextUpKbps && st.good >= 20 && (!s.availKbps || s.availKbps >= nextUpKbps * 1.2)) { st.good = 0; return "up"; }
    return "";
  };

  /**
   * Quem assiste (a cada 2 s): st = estado da tela assistida, s = { decoded, dropped, freezes, loss (%), fps, sentFps }.
   * Devolve "low" (receber a camada leve), "high" (tentar a melhor de novo) ou "". Baixa com 3 medidas ruins seguidas
   * (~6 s): mais de 15% dos quadros descartados, congelando, ou perda de pacotes ≥ 5%. Tenta de novo depois de 90 s.
   */
  C.recvStep = (st, s, now) => {
    const dDec = Math.max(0, s.decoded - (st.dec || 0)), dDrop = Math.max(0, s.dropped - (st.drop || 0)), dFrz = Math.max(0, s.freezes - (st.frz || 0));
    const first = st.dec == null;
    st.dec = s.decoded; st.drop = s.dropped; st.frz = s.freezes;
    if (first) return "";
    const pcBad = (dDec + dDrop > 10 && dDrop / (dDec + dDrop) > 0.15) || dFrz > 0;
    const netBad = s.loss >= 5;
    if (st.low) {
      if (now >= st.retryAt && !pcBad && !netBad) { st.low = false; st.bad = 0; return "high"; }
      return "";
    }
    st.bad = pcBad || netBad ? (st.bad || 0) + 1 : 0;
    if (st.bad >= 3) { st.low = true; st.why = pcBad ? "pc" : "net"; st.retryAt = now + 90000; st.bad = 0; return "low"; }
    return "";
  };

  window.VyCaps = C;
})();
