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
      r.screen.hz = hz; r.hw = { h264, vp9 }; r.upKbps = up;
      return (cache = r);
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
    // quem codifica: placa de vídeo aguenta tudo isso; o processador, pelo número de núcleos
    if (!hw) {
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
   * Durante a transmissão (a cada 3 s): st = estado guardado entre as chamadas, s = medida de agora
   * { reason: "cpu" | "bandwidth" | "none" | "other", fps, targetFps, availKbps, sentKbps }.
   * Devolve "down", "up" ou "" (e atualiza st). Desce com 3 medidas ruins seguidas (~9 s); sobe depois de 20 medidas
   * boas seguidas (~60 s) com folga de internet para o degrau de cima.
   */
  C.ladderStep = (st, s, nextUpKbps) => {
    const cpuBad = s.reason === "cpu" && s.fps < s.targetFps * 0.75;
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
