// VYRON v7.37 — "Tirar do microfone o som do PC" (anti-vazamento / crosstalk).
//
// O app manda para a página o som que está tocando no PC (tudo menos o próprio VYRON: jogo, música, vídeo).
// Este processador usa esse som como referência e tira do microfone a cópia dele que vazou (pelo cabo do fone,
// pela placa de som ou pelo alto-falante). É um cancelador de eco adaptativo — a "inversão de fase feita direito":
//  • filtro adaptativo no domínio da frequência em blocos (PBFDAF, 8 × 128 amostras = 21 ms de "eco" a 48 kHz);
//  • dois filtros (como o MDF do Speex): um aprende o tempo todo, o outro é o que sai e só copia o primeiro quando ele
//    está comprovadamente melhor — falar junto com o som do PC (fala dupla) não estraga o filtro de saída;
//  • o atraso entre o som do PC e o microfone (dezenas a centenas de ms, diferente em cada PC) é medido pela página
//    (correlação cruzada normalizada, fora da thread de áudio) e mandado para cá; se o som do PC chegar depois do
//    microfone, o microfone espera um pouco (até 80 ms).
// Sem referência (nada tocando) ou sem atraso medido, o som do microfone passa sem mudança.

const N = 128, M = 256, P = 8, LOG2M = 8;
const RING = 1 << 17;               // ~2,7 s de som do PC guardado
const MIC_RING = 1 << 16;           // ~1,4 s de microfone (para medir o atraso e esperar a referência)

// ── FFT complexa (raiz 2, in-place) ──
function makeFft(n, log2n) {
  const rev = new Uint32Array(n);
  for (let i = 0; i < n; i++) { let r = 0; for (let b = 0; b < log2n; b++) r |= ((i >> b) & 1) << (log2n - 1 - b); rev[i] = r; }
  const cos = new Float64Array(n / 2), sin = new Float64Array(n / 2);
  for (let i = 0; i < n / 2; i++) { cos[i] = Math.cos(-2 * Math.PI * i / n); sin[i] = Math.sin(-2 * Math.PI * i / n); }
  return function fft(re, im, inverse) {
    for (let i = 0; i < n; i++) { const j = rev[i]; if (j > i) { let t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
    for (let size = 2; size <= n; size <<= 1) {
      const half = size >> 1, step = n / size;
      for (let s = 0; s < n; s += size) {
        for (let k = 0; k < half; k++) {
          const wr = cos[k * step], wi = inverse ? -sin[k * step] : sin[k * step];
          const a = s + k, b = a + half;
          const xr = re[b] * wr - im[b] * wi, xi = re[b] * wi + im[b] * wr;
          re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
        }
      }
    }
    if (inverse) for (let i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
  };
}

class PcEcho {
  constructor() {
    this.fft = makeFft(M, LOG2M);
    this.Xr = []; this.Xi = []; this.Wbr = []; this.Wbi = []; this.Wfr = []; this.Wfi = [];
    for (let k = 0; k < P; k++) { this.Xr.push(new Float64Array(M)); this.Xi.push(new Float64Array(M)); this.Wbr.push(new Float64Array(M)); this.Wbi.push(new Float64Array(M)); this.Wfr.push(new Float64Array(M)); this.Wfi.push(new Float64Array(M)); }
    this.xPrev = new Float64Array(N);
    this.pow = new Float64Array(M).fill(1e-6);
    this.tr = new Float64Array(M); this.ti = new Float64Array(M); this.er = new Float64Array(M); this.ei = new Float64Array(M);
    this.Sb = 1e-9; this.Sf = 1e-9; this.Sd = 1e-9;
    this.mu = 0.35; this.turn = 0;
  }
  reset() { for (let k = 0; k < P; k++) { this.Wbr[k].fill(0); this.Wbi[k].fill(0); this.Wfr[k].fill(0); this.Wfi[k].fill(0); this.Xr[k].fill(0); this.Xi[k].fill(0); } this.xPrev.fill(0); this.pow.fill(1e-6); this.Sb = this.Sf = this.Sd = 1e-9; }
  /** x: referência (N), d: microfone (N) → devolve o microfone sem o eco (N) em out */
  block(x, d, out) {
    const { fft, tr, ti } = this;
    // espectro do bloco novo da referência ([anterior, atual])
    const lr = this.Xr.pop(), li = this.Xi.pop();
    for (let i = 0; i < N; i++) { lr[i] = this.xPrev[i]; lr[N + i] = x[i]; li[i] = 0; li[N + i] = 0; this.xPrev[i] = x[i]; }
    fft(lr, li, false);
    this.Xr.unshift(lr); this.Xi.unshift(li);
    let xp = 0; for (let i = 0; i < N; i++) xp += x[i] * x[i];
    // potência da referência por frequência (normalização do passo)
    for (let f = 0; f < M; f++) { let s = 0; for (let k = 0; k < P; k++) s += this.Xr[k][f] * this.Xr[k][f] + this.Xi[k][f] * this.Xi[k][f]; this.pow[f] = 0.8 * this.pow[f] + 0.2 * s; }
    // saídas dos dois filtros
    const eb = this.filterOut(this.Wbr, this.Wbi, d, tr, ti);
    const ebCopy = this.ebCopy || (this.ebCopy = new Float64Array(N)); ebCopy.set(eb);
    const ef = this.filterOut(this.Wfr, this.Wfi, d, tr, ti);
    let pb = 0, pf = 0, pd = 0;
    for (let i = 0; i < N; i++) { pb += ebCopy[i] * ebCopy[i]; pf += ef[i] * ef[i]; pd += d[i] * d[i]; }
    this.Sb = 0.85 * this.Sb + 0.15 * pb; this.Sf = 0.85 * this.Sf + 0.15 * pf; this.Sd = 0.85 * this.Sd + 0.15 * pd;
    const active = xp > 1e-7 * N;   // tem som do PC tocando
    if (active) {
      // atualiza o filtro que aprende (NLMS no domínio da frequência, com a restrição de gradiente)
      const Er = this.er, Ei = this.ei;
      for (let i = 0; i < N; i++) { Er[i] = 0; Ei[i] = 0; Er[N + i] = ebCopy[i]; Ei[N + i] = 0; }
      fft(Er, Ei, false);
      for (let k = 0; k < P; k++) {
        const Xr = this.Xr[k], Xi = this.Xi[k];
        for (let f = 0; f < M; f++) {
          const g = this.mu / (this.pow[f] + 1e-4);
          tr[f] = g * (Xr[f] * Er[f] + Xi[f] * Ei[f]);   // conj(X)·E
          ti[f] = g * (Xr[f] * Ei[f] - Xi[f] * Er[f]);
        }
        // restrição do gradiente (zera a parte "circular"): uma partição por bloco, em rodízio, como no MDF do Speex —
        // o resultado é praticamente o mesmo e gasta 7× menos FFTs
        if (k === this.turn) {
          fft(tr, ti, true);
          for (let i = N; i < M; i++) { tr[i] = 0; ti[i] = 0; }
          fft(tr, ti, false);
        }
        const Wr = this.Wbr[k], Wi = this.Wbi[k];
        for (let f = 0; f < M; f++) { Wr[f] += tr[f]; Wi[f] += ti[f]; }
      }
      this.turn = (this.turn + 1) % P;
      // decide qual filtro sai (o que aprende só vira o de saída quando está claramente melhor)
      if (this.Sb < 0.7 * this.Sf && this.Sb < this.Sd) this.copy(this.Wbr, this.Wbi, this.Wfr, this.Wfi);
      else if (this.Sb > 4 * this.Sf + 1e-9 || this.Sb > 2 * this.Sd + 1e-9) this.copy(this.Wfr, this.Wfi, this.Wbr, this.Wbi);   // o que aprende desandou: volta
    }
    // segurança: o filtro de saída nunca pode deixar o som mais alto que o microfone original
    const use = pf <= pd * 1.05 ? ef : d;
    for (let i = 0; i < N; i++) out[i] = use[i];
    this.lastErle = this.Sd / Math.max(1e-12, this.Sf);
  }
  filterOut(Wr, Wi, d, tr, ti) {
    tr.fill(0); ti.fill(0);
    for (let k = 0; k < P; k++) {
      const Xr = this.Xr[k], Xi = this.Xi[k], wr = Wr[k], wi = Wi[k];
      for (let f = 0; f < M; f++) { tr[f] += wr[f] * Xr[f] - wi[f] * Xi[f]; ti[f] += wr[f] * Xi[f] + wi[f] * Xr[f]; }
    }
    this.fft(tr, ti, true);
    const e = this.eOut || (this.eOut = new Float64Array(N));
    for (let i = 0; i < N; i++) e[i] = d[i] - tr[N + i];
    return e;
  }
  copy(ar, ai, br, bi) { for (let k = 0; k < P; k++) { br[k].set(ar[k]); bi[k].set(ai[k]); } }
}

class PcEchoProcessor extends AudioWorkletProcessor {
  constructor() {
    super();
    this.aec = new PcEcho();
    this.ref = new Float32Array(RING); this.refTotal = 0; this.refRate = 48000; this.refFrac = 0; this.refLast = 0;
    this.mic = new Float32Array(MIC_RING); this.micTotal = 0;
    this.offset = null;      // índice da referência = índice do microfone + offset
    this.delay = 0;          // espera do microfone (amostras) quando a referência chega depois
    this.enabled = true; this.lastRefAt = -1e9; this.miss = 0; this.missRun = 0; this.evalN = 0; this.evalSum = 0;
    this.x = new Float64Array(N); this.d = new Float64Array(N); this.o = new Float64Array(N);
    this.snapEvery = Math.round(sampleRate * 1.5); this.snapAt = this.snapEvery; this.statsAt = 0;
    this.port.onmessage = e => {
      const m = e.data || {};
      if (m.ref) this.pushRef(m.ref, m.rate || 48000, m.channels || 2);
      else if (typeof m.offset === "number") this.setOffset(m.offset);
      else if (typeof m.enabled === "boolean") { this.enabled = m.enabled; if (!m.enabled) this.aec.reset(); }
      else if (m.reset) { this.offset = null; this.delay = 0; this.aec.reset(); this.refTotal = 0; this.micTotal = 0; this.lastRefAt = -1e9; this.snapAt = this.snapEvery; this.evalN = this.evalSum = this.missRun = 0; }
    };
  }
  /** som do PC (Int16 intercalado) → mono na taxa da página (48 kHz), guardado no anel */
  pushRef(pcm, rate, ch) {
    const frames = Math.floor(pcm.length / ch);
    const step = rate / sampleRate;
    if (Math.abs(step - 1) < 1e-6) {
      for (let i = 0; i < frames; i++) { let s = 0; for (let c = 0; c < ch; c++) s += pcm[i * ch + c]; this.ref[(this.refTotal++) & (RING - 1)] = s / ch / 32768; }
    } else if (frames > 0) {   // 44,1 kHz → 48 kHz (interpolação linear; a posição -1 é a última amostra do bloco anterior)
      const at = i => { if (i < 0) return this.refLast; let s = 0; for (let c = 0; c < ch; c++) s += pcm[i * ch + c]; return s / ch / 32768; };
      let pos = this.refFrac;
      while (pos < frames - 1) {
        const i = Math.floor(pos), f = pos - i, a = at(i), b = at(i + 1);
        this.ref[(this.refTotal++) & (RING - 1)] = a + (b - a) * f;
        pos += step;
      }
      this.refFrac = pos - frames; this.refLast = at(frames - 1);
    }
    this.lastRefAt = this.micTotal;
  }
  setOffset(off) {
    // o filtro cobre 0–21 ms depois do ponto medido; muda de lugar só se a diferença for grande (senão ele se ajusta sozinho)
    const target = Math.round(off) + 96;   // o eco cai ~2 ms depois do começo do filtro (parte causal)
    // pequena diferença (relógios do som do PC e do microfone andando um pouco diferente): só move, o filtro se reajusta
    if (this.offset === null || Math.abs(target - this.offset) > 48) { this.offset = target; this.aec.reset(); this.evalN = 0; this.evalSum = 0; }
    else if (Math.abs(target - this.offset) > 8) this.offset = target;
    this.fitDelay();
  }
  /**
   * A referência precisa chegar antes de o microfone daquele instante sair. Folga desejada: ~21 ms (a referência chega
   * em blocos de 10 ms e com variação). Sem folga, o microfone espera mais (até 80 ms); com folga sobrando, espera menos.
   */
  fitDelay() {
    if (this.offset === null) return;
    const margin = this.refTotal - this.micTotal + this.delay - N - this.offset;   // amostras de referência sobrando
    const want = 1024, max = Math.round(sampleRate * 0.06);
    if (margin < want / 2) this.delay = Math.min(max, this.delay + (want - margin));
    else if (margin > 3 * want && this.delay > 0) this.delay = Math.max(0, this.delay - Math.min(this.delay, margin - want, N));
  }
  process(inputs, outputs) {
    let inp = inputs[0] && inputs[0][0];
    const out = outputs[0] && outputs[0][0];
    if (!out) return true;
    if (!inp) inp = this.zero || (this.zero = new Float32Array(out.length));   // microfone desligado da cadeia: conta como silêncio (os relógios continuam juntos)
    const n = inp.length;
    for (let i = 0; i < n; i++) this.mic[(this.micTotal + i) & (MIC_RING - 1)] = inp[i];
    this.micTotal += n;
    // o bloco processado agora é o de "delay" amostras atrás (espera pela referência)
    const start = this.micTotal - n - this.delay;
    for (let i = 0; i < n; i++) this.d[i] = start + i >= 0 ? this.mic[(start + i) & (MIC_RING - 1)] : 0;
    const refFresh = this.micTotal - this.lastRefAt < sampleRate * 0.5;
    if (!this.enabled || this.offset === null || !refFresh || n !== N) { for (let i = 0; i < n; i++) out[i] = this.d[i]; }
    else {
      let have = true;
      for (let i = 0; i < N; i++) {
        const r = start + i + this.offset;
        if (r < 0 || r >= this.refTotal || this.refTotal - r > RING) { have = false; this.x[i] = 0; } else this.x[i] = this.ref[r & (RING - 1)];
      }
      if (!have) {
        for (let i = 0; i < n; i++) out[i] = this.d[i];
        if (++this.miss % 8 === 0) this.fitDelay();   // referência atrasou: espera mais
        // atraso medido que pede referência do "futuro" além do que dá para esperar: medida errada
        if (++this.missRun >= 1500) { this.missRun = 0; this.port.postMessage({ rejected: this.offset - 96 }); this.offset = null; this.delay = 0; this.aec.reset(); }
      }
      else {
        this.missRun = 0;
        this.aec.block(this.x, this.d, this.o); for (let i = 0; i < n; i++) out[i] = this.o[i];
        // confere se o atraso medido funciona: ~4 s com som do PC e o eco não caiu nem 3 dB → era uma medida errada
        // (música com tons repetidos engana); desiste dele, volta a espera do microfone para zero e avisa a página
        if (this.aec.Sd > 1e-6) { this.evalN++; this.evalSum += Math.min(30, 10 * Math.log10(Math.max(1, this.aec.lastErle))); }
        if (this.evalN >= 1500) {
          const db = this.evalSum / this.evalN; this.evalN = 0; this.evalSum = 0;
          if (db < 3) { this.port.postMessage({ rejected: this.offset - 96 }); this.offset = null; this.delay = 0; this.aec.reset(); }
        }
      }
    }
    // a cada 1,5 s com som do PC tocando: manda um retrato para a página medir o atraso (fora da thread de áudio)
    if (this.micTotal >= this.snapAt) {
      this.snapAt = this.micTotal + this.snapEvery;
      if (refFresh && this.enabled) {
        // janela do microfone de 200 ms atrás: dá tempo de a referência (que pode chegar atrasada) já estar aqui
        const W = 16384, L = 12000, back = Math.round(sampleRate * 0.2);
        const m0 = this.micTotal - W - back;
        if (m0 > 0 && this.refTotal > W + 2 * L) {
          const mic = new Float32Array(W); for (let i = 0; i < W; i++) mic[i] = this.mic[(m0 + i) & (MIC_RING - 1)];
          // janela da referência em volta do alinhamento "agora" (o mesmo instante nos dois relógios)
          const base = this.refTotal - this.micTotal;           // diferença de contagem neste momento
          const r0 = m0 + base - L, len = W + 2 * L;
          if (r0 >= 0 && this.refTotal - r0 <= RING) {
            const valid = Math.min(len, this.refTotal - r0);   // o que já chegou (o resto vai como zero e não entra na busca)
            const ref = new Float32Array(len); for (let i = 0; i < valid; i++) ref[i] = this.ref[(r0 + i) & (RING - 1)];
            this.port.postMessage({ snap: true, mic, ref, base, L, valid }, [mic.buffer, ref.buffer]);
          }
        }
      }
      this.port.postMessage({ stats: true, active: this.offset !== null && refFresh, erle: this.aec.lastErle || 1, delayMs: Math.round(this.delay / sampleRate * 1000), offset: this.offset });
    }
    return true;
  }
}
registerProcessor("vyron-pcecho", PcEchoProcessor);
