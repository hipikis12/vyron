// VYRON v7.37 — lado da página do anti-vazamento (ver pcecho-worklet.js).
// Liga o processador no microfone, recebe o som do PC que o app manda e mede o atraso entre os dois
// (correlação cruzada normalizada numa janela de ~0,34 s, a cada 1,5 s, fora da thread de áudio).
(function () {
  function makeFft(n) {
    let log2n = 0; while ((1 << log2n) < n) log2n++;
    const rev = new Uint32Array(n);
    for (let i = 0; i < n; i++) { let r = 0; for (let b = 0; b < log2n; b++) r |= ((i >> b) & 1) << (log2n - 1 - b); rev[i] = r; }
    const cos = new Float64Array(n / 2), sin = new Float64Array(n / 2);
    for (let i = 0; i < n / 2; i++) { cos[i] = Math.cos(-2 * Math.PI * i / n); sin[i] = Math.sin(-2 * Math.PI * i / n); }
    return (re, im, inverse) => {
      for (let i = 0; i < n; i++) { const j = rev[i]; if (j > i) { let t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
      for (let size = 2; size <= n; size <<= 1) {
        const half = size >> 1, step = n / size;
        for (let s = 0; s < n; s += size) for (let k = 0; k < half; k++) {
          const wr = cos[k * step], wi = inverse ? -sin[k * step] : sin[k * step], a = s + k, b = a + half;
          const xr = re[b] * wr - im[b] * wi, xi = re[b] * wi + im[b] * wr;
          re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
        }
      }
      if (inverse) for (let i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
    };
  }
  const ffts = new Map();
  const fftOf = n => ffts.get(n) || (ffts.set(n, makeFft(n)), ffts.get(n));

  /**
   * Atraso (índice da referência − índice do microfone) ou null se não deu para medir com segurança.
   * Correlação cruzada normalizada (Pearson) com pré-ênfase, pela FFT. O GCC-PHAT puro foi testado e erra com música real
   * (tons puros e as bordas da janela ganham o mesmo peso que o resto); aqui a medida só vale se o pico for claro:
   * correlação ≥ 0,35 (o vazamento domina o microfone nessa janela) e acima do segundo maior pico (sinal sem ambiguidade).
   */
  function estimate(s) {
    const { mic, ref, base, L } = s, W = mic.length;
    const tMax = Math.min(2 * L, (s.valid ?? ref.length) - W);   // só onde a referência inteira já tinha chegado
    if (tMax < 0) return null;
    let n = 1; while (n < mic.length + ref.length) n <<= 1;
    const fft = fftOf(n);
    const ar = new Float64Array(n), ai = new Float64Array(n), br = new Float64Array(n), bi = new Float64Array(n);
    for (let i = 1; i < W; i++) ar[i] = mic[i] - 0.95 * mic[i - 1];
    for (let i = 1; i < ref.length; i++) br[i] = ref[i] - 0.95 * ref[i - 1];
    let em = 0; for (let i = 0; i < W; i++) em += ar[i] * ar[i];
    const pre = new Float64Array(ref.length + 1); for (let i = 0; i < ref.length; i++) pre[i + 1] = pre[i] + br[i] * br[i];
    if (em < 1e-7 || pre[ref.length] < 1e-7) return null;   // silêncio: nada a medir
    fft(ar, ai, false); fft(br, bi, false);
    for (let f = 0; f < n; f++) { const r = ar[f] * br[f] + ai[f] * bi[f], i = ar[f] * bi[f] - ai[f] * br[f]; ar[f] = r; ai[f] = i; }   // conj(A)·B
    fft(ar, ai, true);
    const rho = t => ar[t] / Math.sqrt(em * (pre[t + W] - pre[t]) + 1e-12);
    let best = -1, bt = -1;
    for (let t = 0; t <= tMax; t++) { const v = rho(t); if (v > best) { best = v; bt = t; } }
    let second = -1;
    for (let t = 0; t <= tMax; t++) { if (Math.abs(t - bt) < 64) continue; const v = rho(t); if (v > second) second = v; }
    if (best < 0.35 || best - second < 0.005) return null;
    return { offset: base - L + bt, quality: best, margin: best - second };
  }

  /**
   * Votação das medidas: música com tons repetidos às vezes engana uma medida sozinha (acha o pico um "período" ao lado).
   * Guarda as últimas 6; vale o grupo com 2 ou mais medidas concordando (±32 amostras). Para trocar um atraso já em uso
   * por outro bem diferente, o grupo novo precisa de 3 votos.
   */
  function voter() {
    const hist = []; let cur = null;
    const banned = [];   // atrasos que não funcionaram (o processador conferiu): ignorados por 1 min
    const fn = r => {
      if (!r) return null;
      const now = Date.now();
      while (banned.length && now - banned[0].at > 60000) banned.shift();
      if (banned.some(b => Math.abs(b.offset - r.offset) <= 64)) return null;
      hist.push(r.offset); if (hist.length > 6) hist.shift();
      let bestGroup = null;
      for (const c of hist) {
        const g = hist.filter(x => Math.abs(x - c) <= 32);
        if (!bestGroup || g.length > bestGroup.length) bestGroup = g;
      }
      if (!bestGroup || bestGroup.length < 2) return null;
      const s = bestGroup.slice().sort((a, b) => a - b), med = s[s.length >> 1];
      if (cur != null && Math.abs(med - cur) > 48 && bestGroup.length < 3) return null;
      // o atraso em uso acompanha a medida mais nova do grupo (relógios andando diferente)
      cur = Math.abs(r.offset - med) <= 32 ? r.offset : med;
      return cur;
    };
    fn.reject = off => { banned.push({ offset: off, at: Date.now() }); for (let i = hist.length - 1; i >= 0; i--) if (Math.abs(hist[i] - off) <= 64) hist.splice(i, 1); if (cur != null && Math.abs(cur - off) <= 64) cur = null; };
    return fn;
  }

  /**
   * Cria o processador no AudioContext (48 kHz). Devolve { node, push(pcm, rate), enabled(on), stats() }.
   * O nó entra logo depois do microfone (antes da IA de ruído e do corte de sons de fundo).
   */
  async function create(ctx, base) {
    await ctx.audioWorklet.addModule((base || "") + "pcecho-worklet.js");
    const node = new AudioWorkletNode(ctx, "vyron-pcecho", { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [1], channelCount: 1, channelCountMode: "explicit" });
    let stats = null;
    let vote = voter();
    let idle = 0;   // v7.90: retratos seguidos com som do PC tocando e nenhum vazamento achado (fone de ouvido)
    node.port.onmessage = e => {
      const m = e.data || {};
      if (m.snap) { const off = vote(estimate(m)); if (off != null) { idle = 0; node.port.postMessage({ offset: off }); } else idle++; }
      else if (m.rejected != null) vote.reject(m.rejected);
      else if (m.stats) stats = m;
    };
    return {
      node,
      push(pcm, rate, channels) { node.port.postMessage({ ref: pcm, rate: rate || 48000, channels: channels || 2 }, [pcm.buffer]); },
      enabled(on) { node.port.postMessage({ enabled: !!on }); },
      /** o processamento de áudio dormiu (microfone mudo): os relógios se separaram — mede tudo de novo */
      reset() { vote = voter(); node.port.postMessage({ reset: true }); },
      stats: () => stats,
      idleSnaps: () => idle,   // v7.90
      resetIdle() { idle = 0; }
    };
  }

  window.VyPcEcho = { create, estimate, voter };
})();
