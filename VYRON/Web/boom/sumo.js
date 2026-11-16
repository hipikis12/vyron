/* Sumô de Slimes — jogo do chat para live (versão do VYRON Estúdio, feita a partir do sumo_slimes.py).
 * O chat comenta 1 ou 2 para empurrar o time; comentários seguidos viram TAP TAP (empurra mais forte);
 * presentes dão poderes (escudo, gelo, foguete, gigante, raio). Quem é jogado na lava perde a rodada. */
(() => {
  'use strict';
  const G = window.VyGame;
  const W = 540, H = 960, SC = 2;
  const K = '#2a0a4a';
  const COL = [['#ff8fb1', '#b0155a', '#ff5d8f'], ['#8ff5e3', '#0b7c8c', '#37e6c8']];
  const NAMES = ['Ju', 'Biel', 'Maria', 'Lipe', 'Dani', 'Kaká', 'Thai', 'Rafa', 'Nanda', 'Gui', 'Bia', 'Leo', 'Pri', 'Caio', 'Lari', 'Duda'];
  const POWERS = ['escudo', 'gelo', 'foguete', 'gigante', 'raio'];
  const BANNER = { escudo: 'Escudo ativado!', gelo: 'Rival congelado!', foguete: 'Foguetão!', gigante: 'Modo gigante!', raio: 'Raio!' };
  const GP = [['escudo', /rosa|rose|tiktok|\bgg\b|sorvete|ice cream/], ['gelo', /dedo|finger|perfume/], ['foguete', /rosquinha|doughnut|donut/],
    ['gigante', /mao|hand|corgi/], ['raio', /galaxia|galaxy|leao|lion|universo|universe|cisne|swan|pistola|money|rainha|queen|carro|car/]];
  const rnd = Math.random;
  const canvas = document.getElementById('gameCanvas');
  canvas.width = W * SC; canvas.height = H * SC;
  const ctx = canvas.getContext('2d');

  // ── som ──
  const sndCache = new Map();
  function sfx(freq, dur, vol) {
    dur = dur == null ? .08 : dur; vol = vol == null ? .22 : vol;
    if (!G.soundOn()) return;
    const key = Math.floor(freq / 10) + ':' + Math.floor(dur * 100) + ':' + Math.floor(vol * 100);
    let b = sndCache.get(key);
    if (!b) { b = G.synth(dur, (t, i, n) => vol * Math.sin(2 * Math.PI * freq * t) * (1 - i / n)); if (!b) return; sndCache.set(key, b); }
    G.play(b, 1);
  }
  const NOTES = [0, 3, 5, 7, 10, 12, 10, 7, 5, 3];
  let mStep = 0, mTimer = 0;
  const hz = (s, base) => base * Math.pow(2, s / 12);
  function musicTick(dt, intensity) {
    if (!G.musicOn() || !G.soundOn()) return;
    mTimer -= dt; if (mTimer > 0) return;
    mTimer = 60 / (112 + Math.floor(intensity * 40)) / 2;
    const step = mStep; mStep = (step + 1) % (NOTES.length * 4);
    if (step % 2 === 0) sfx(hz(NOTES[(step / 2 | 0) % NOTES.length] + 12, 220), .10, .06);
    if (step % 4 === 0) sfx(hz(NOTES[(step / 4 | 0) % 4] - 12, 110), .18, .08);
    if (step % 4 === 2) sfx(6000 + Math.floor(intensity * 2000), .02, .03);
    if (step === 0) for (const k of [0, 4, 7]) sfx(hz(k, 330), .12, .04);
  }

  // ── texto com contorno ──
  function text(s, x, y, sz, col, al, heavy, alpha) {
    if (alpha != null && alpha <= 0) return;
    ctx.save();
    if (alpha != null) ctx.globalAlpha = Math.max(0, Math.min(1, alpha / 255));
    ctx.font = heavy ? `900 ${sz}px "Arial Black", Impact, Arial, sans-serif` : `bold ${sz}px Arial, "Segoe UI", "Segoe UI Emoji", sans-serif`;
    ctx.textAlign = al === 'left' ? 'left' : al === 'right' ? 'right' : 'center'; ctx.textBaseline = 'middle';
    const o = Math.max(2, Math.floor(sz / 9));
    ctx.lineJoin = 'round'; ctx.lineWidth = o * 2; ctx.strokeStyle = K;
    ctx.strokeText(s, x, y - sz * .05); ctx.fillStyle = col || '#fff'; ctx.fillText(s, x, y - sz * .05);
    ctx.restore();
  }

  // ── personagem cartoon (de frente para a direita; origem = chão sob o centro) ──
  function ell(col, cx, cy, rx, ry, ow) {
    ctx.beginPath(); ctx.ellipse(cx, cy, Math.max(1, rx), Math.max(1, ry), 0, 0, Math.PI * 2);
    ctx.fillStyle = col; ctx.fill();
    if (ow) { ctx.lineWidth = ow; ctx.strokeStyle = K; ctx.stroke(); }
  }
  function poly(pts, col, ow) {
    ctx.beginPath(); pts.forEach(([x, y], i) => i ? ctx.lineTo(x, y) : ctx.moveTo(x, y)); ctx.closePath();
    if (col) { ctx.fillStyle = col; ctx.fill(); }
    if (ow) { ctx.lineWidth = ow; ctx.strokeStyle = K; ctx.lineJoin = 'round'; ctx.stroke(); }
  }
  function line(a, b, w, col) { ctx.beginPath(); ctx.moveTo(a[0], a[1]); ctx.lineTo(b[0], b[1]); ctx.lineWidth = w; ctx.lineCap = 'round'; ctx.strokeStyle = col; ctx.stroke(); }
  function rrect(x, y, w, h, r, col, ow) { ctx.beginPath(); ctx.roundRect(x, y, w, h, r); if (col) { ctx.fillStyle = col; ctx.fill(); } if (ow) { ctx.lineWidth = ow; ctx.strokeStyle = K; ctx.stroke(); } }
  function hero(t, r, face, push, clk) {
    const u = r / 58, c = COL[t], O = Math.max(1, u * 4);
    const win = face === 'happy', lose = face === 'sad';
    const bob = Math.sin(clk * 5 + t * 2) * u * 2.5;
    const hy = -r * 1.9 + bob, ty = -r * 1.0;
    const reach = push ? u * 10 + Math.sin(clk * 28) * u * 8 : u * 3;
    const arm = (sx, sy, hx, hy2) => {
      line([sx, sy], [hx, hy2], u * 23, K); line([sx, sy], [hx, hy2], u * 14, c[2]);
      ell('#fff', hx, hy2, u * 15, u * 15, O);
    };
    ell('rgba(20,5,40,.43)', 0, 0, r * 1.05, r * .15);
    if (win) arm(-r * .55, ty - r * .3, -r * .85, -r * 2.0 + Math.sin(clk * 9) * u * 8);
    else if (lose) arm(-r * .55, ty - r * .3, -r * .55 + Math.cos(clk * 18) * r * .5, ty - r * .3 + Math.sin(clk * 18) * r * .5);
    else arm(-r * .55, ty - r * .3, -r * .85, ty + r * .3);
    const st = push ? Math.sin(clk * 26) * u * 7 : 0;
    for (const lx of [-.3, .3]) {
      const ox = lx * r + (lx > 0 ? st : -st);
      rrect(ox - u * 11, -u * 38, u * 22, u * 30, u * 9, c[1], O);
      ell('#fff', ox + u * 6, -u * 8, u * 19, u * 10, O);
    }
    ell(c[1], 0, ty, r * .72, r * .64, O);
    ell(c[2], -r * .04, ty - r * .04, r * .66, r * .58);
    ell(c[0], 0, ty + r * .08, r * .38, r * .33);
    poly([[-r * .676, ty + r * .22], [r * .676, ty + r * .22], [r * .544, ty + r * .42], [-r * .544, ty + r * .42]], '#ffd23f', Math.max(1, O / 2));
    ctx.beginPath(); ctx.ellipse(0, ty, r * .72, r * .64, 0, 0, Math.PI * 2); ctx.lineWidth = O; ctx.strokeStyle = K; ctx.stroke();
    for (const e of [-1, 1]) {
      if (t === 0) {
        poly([[e * r * .62, hy - r * .1], [e * r * .55, hy - r * .95], [e * r * .08, hy - r * .62]], c[2], O);
        poly([[e * r * .5, hy - r * .3], [e * r * .48, hy - r * .75], [e * r * .2, hy - r * .57]], c[0]);
      } else { ell(c[2], e * r * .58, hy - r * .5, r * .27, r * .27, O); ell(c[0], e * r * .58, hy - r * .5, r * .14, r * .14); }
    }
    ell(c[1], 0, hy, r * .8, r * .72, O);
    ell(c[2], -r * .03, hy - r * .04, r * .75, r * .66);
    ell(c[0], -r * .38, hy - r * .45, r * .2, r * .1);
    ctx.beginPath(); ctx.ellipse(0, hy, r * .8, r * .72, 0, 0, Math.PI * 2); ctx.lineWidth = O; ctx.strokeStyle = K; ctx.stroke();
    for (const e of [-1, 1]) {
      const ex = e * r * .29;
      ell('#fff', ex, hy - r * .04, r * .2, r * .25, Math.max(1, O / 2 + .5));
      ell(K, ex + r * .06, hy - r * .02, r * .11, r * .11);
      ell('#fff', ex + r * .09, hy - r * .07, r * .04, r * .04);
      let a, b;
      if (lose) { a = [ex - e * r * .18, hy - r * .38]; b = [ex + e * r * .18, hy - r * .28]; }
      else if (win) { a = [ex - r * .18, hy - r * .34]; b = [ex + r * .18, hy - r * .34]; }
      else { a = [ex + e * r * .2, hy - r * .38]; b = [ex - e * r * .2, hy - r * .26]; }
      line(a, b, u * 5, K);
      ell('#ff82a5', e * r * .5, hy + r * .2, r * .1, r * .06);
    }
    const my = hy + r * .32, lw = Math.max(1, u * 4);
    if (push || win) {
      const o = push ? r * .17 + Math.abs(Math.sin(clk * 20)) * r * .05 : r * .2;
      ell('#5a0f3a', 0, my, r * .2, o, Math.max(1, O / 2 + .5));
      ell('#ff7aa0', 0, my + o * .5, r * .12, o * .4);
    } else if (lose) {
      ctx.beginPath(); ctx.ellipse(0, my + r * .12, r * .15, r * .15, 0, -2.88, -0.28); ctx.lineWidth = lw; ctx.strokeStyle = K; ctx.lineCap = 'round'; ctx.stroke();
    } else {
      ctx.beginPath();
      for (let i = 0; i <= 6; i++) { const x = -r * .18 + r * .36 * i / 6, y = my + Math.sin(i / 6 * Math.PI) * r * .05; i ? ctx.lineTo(x, y) : ctx.moveTo(x, y); }
      ctx.lineWidth = lw; ctx.strokeStyle = K; ctx.lineCap = 'round'; ctx.stroke();
    }
    if (win) arm(r * .55, ty - r * .3, r * .85, -r * 2.0 + Math.sin(clk * 9 + 2) * u * 8);
    else if (lose) arm(r * .55, ty - r * .3, r * .55 + Math.cos(clk * 18 + 2) * r * .5, ty - r * .3 + Math.sin(clk * 18 + 2) * r * .5);
    else arm(r * .55, ty - r * .35, r * .98 + reach, ty - r * .2 + bob);
  }
  function blitHero(cx, ground, r, t, face, push, clk, sqv) {
    ctx.save(); ctx.translate(cx, ground); ctx.scale((t ? -1 : 1) * (1 + sqv * .7), 1 - sqv * .7);
    hero(t, r, face, push, clk); ctx.restore();
  }
  function blitFlying(cx, cy, r, t, clk, ang) {
    ctx.save(); ctx.translate(cx, cy); ctx.rotate(ang); ctx.translate(0, r * 1.2); hero(t, r, 'sad', false, clk); ctx.restore();
  }

  // ── cenário ──
  function makeBg() {
    const c = document.createElement('canvas'); c.width = W; c.height = H;
    const g = c.getContext('2d'), gr = g.createLinearGradient(0, 0, 0, H);
    gr.addColorStop(0, '#1a0f2e'); gr.addColorStop(.5, '#5a2377'); gr.addColorStop(.82, '#ff7a5c'); gr.addColorStop(1, '#ffb14d');
    g.fillStyle = gr; g.fillRect(0, 0, W, H);
    for (let i = 0; i < 3; i++) { g.beginPath(); g.arc(100 + i * 200, 430 + i * 30, 90 + i * 20, 0, Math.PI * 2); g.fillStyle = 'rgba(255,255,255,.07)'; g.fill(); }
    const m = [[0, 790], [0, 735], [60, 700], [120, 740], [200, 650], [245, 600], [295, 600], [340, 650], [400, 725], [470, 690], [540, 740], [540, 790]];
    g.beginPath(); m.forEach(([x, y], i) => i ? g.lineTo(x, y) : g.moveTo(x, y)); g.closePath();
    g.fillStyle = '#4a1a68'; g.fill(); g.lineWidth = 4; g.strokeStyle = K; g.stroke();
    g.beginPath(); g.ellipse(271, 602, 24, 6, 0, 0, Math.PI * 2); g.fillStyle = '#ffa046'; g.fill();
    return c;
  }
  function makePlatform() {
    const c = document.createElement('canvas'); c.width = 476; c.height = 102;
    const g = c.getContext('2d');
    g.beginPath(); g.roundRect(8, 8, 460, 86, 28); g.fillStyle = '#7a4fb0'; g.fill();
    g.beginPath(); g.roundRect(8, 8, 460, 56, 28); g.fillStyle = '#f5e6ff'; g.fill();
    g.beginPath(); g.roundRect(8, 8, 20, 86, [28, 0, 0, 28]); g.fillStyle = COL[0][2]; g.fill();
    g.beginPath(); g.roundRect(448, 8, 20, 86, [0, 28, 28, 0]); g.fillStyle = COL[1][2]; g.fill();
    g.fillStyle = '#fff'; g.fillRect(234, 8, 8, 86);
    g.beginPath(); g.roundRect(8, 8, 460, 86, 28); g.lineWidth = 4; g.strokeStyle = K; g.stroke();
    return c;
  }
  const BG = makeBg(), PLAT = makePlatform();
  const STARS = Array.from({ length: 45 }, () => [rnd() * W, rnd() * 600, rnd() * 1.6 + .6, rnd() * 6]);

  // ── jogo ──
  const g = {
    p: 0, dp: 0, round: 1, wins: [0, 0], state: 'play', st: 0, shake: 0, msgs: [], parts: [], rank: {}, last: -1, combo: 0,
    boost: 1, boostEnd: 0, nextBoost: 25, pw: [0, 0], sq: [0, 0], win: -1, lv: {}, clock: 0, flash: 0,
    frz: [0, 0], shd: [0, 0], gnt: [0, 0], banner: [0, '', 0], bolt: 0, teamOf: {}, bots: false, botsUntil: 0, bias: .5, biasT: 0, botT: 0,
    status: '', tapWin: .9, tapLast: [-9, -9], tapCount: [0, 0], tapCharge: [0, 0], tapFlash: [0, 0], tapUsers: [{}, {}]
  };
  function emit(x, y, n, c, sp) {
    for (let i = 0; i < n; i++) { const a = rnd() * 6.28, v = rnd() * sp; g.parts.push({ x, y, vx: Math.cos(a) * v, vy: Math.sin(a) * v - sp * .4, l: 1, c, s: rnd() * 5 + 2 }); }
  }
  function push(team, power, user) {
    if (g.state !== 'play' || g.frz[team] > g.clock) return;
    power *= g.boost;
    if (g.shd[1 - team] > g.clock) power *= .15;
    if (g.gnt[team] > g.clock) power *= 2.5;
    g.combo = g.last === team ? g.combo + 1 : 1; g.last = team;
    const m = 1 + Math.min(g.combo, 20) * .05;
    g.p = Math.max(-1.02, Math.min(1.02, g.p + (team ? -1 : 1) * power * .011 * m));
    g.pw[team] = Math.min(g.pw[team] + .5 * power, 22); g.sq[team] = .25;
    g.rank[user] = (g.rank[user] || 0) + power;
    const big = power > 5;
    g.msgs = g.msgs.concat([{ u: user, t: team, g: big, k: null, life: 5 }]).slice(-6);
    emit(270 + g.dp * 190, 560, big ? 26 : 5, COL[team][2], big ? 9 : 4);
    if (big) { g.shake = 14; g.flash = 1; } else g.shake = Math.max(g.shake, 3);
    sfx(big ? 220 : 300 + Math.min(g.combo, 20) * 14, .08);
  }
  function tap(team, user, power) {
    if (g.state !== 'play') return;
    const now = g.clock, last = g.tapUsers[team][user] ?? -9;
    if (now - last < .12) return;
    g.tapUsers[team][user] = now;
    if (Object.keys(g.tapUsers[team]).length > 2000) g.tapUsers[team] = {};
    if (now - g.tapLast[team] > g.tapWin) g.tapCount[team] = 0;
    g.tapLast[team] = now; g.tapCount[team]++;
    g.tapCharge[team] = Math.min(1, g.tapCharge[team] + .12); g.tapFlash[team] = .25;
    const boost = 1 + Math.min(g.tapCount[team], 12) * .12;
    push(team, .6 * power * boost, user);
    sfx(180 + Math.min(g.tapCount[team], 12) * 30, .05, .16);
    if ([5, 10, 15].includes(g.tapCount[team])) g.banner = [1.2, `TAP TAP x${g.tapCount[team]}!`, team];
  }
  function usePower(team, kind, user) {
    if (g.state !== 'play') return;
    const o = 1 - team;
    g.rank[user] = (g.rank[user] || 0) + 20;
    g.msgs = g.msgs.concat([{ u: user, t: team, g: true, k: kind, life: 5 }]).slice(-6);
    g.banner = [2.2, BANNER[kind], team];
    if (kind === 'escudo') g.shd[team] = g.clock + 6;
    else if (kind === 'gelo') g.frz[o] = g.clock + 4;
    else if (kind === 'foguete') { g.p += (team ? -1 : 1) * .3; g.pw[team] = 22; }
    else if (kind === 'gigante') g.gnt[team] = g.clock + 8;
    else if (kind === 'raio') { g.p += (team ? -1 : 1) * .15; g.frz[o] = g.clock + 2; g.bolt = .5; }
    g.p = Math.max(-1.02, Math.min(1.02, g.p));
    g.shake = 22; g.flash = 1;
    emit(270 + g.dp * 190, 560, 50, COL[team][2], 12);
    sfx(kind === 'gelo' ? 900 : kind === 'raio' ? 150 : 400, .25);
  }
  function teamOfText(t) {
    const s = G.fold(t).trim();
    if (/^(1|um|time ?1|rosa|gato)\b/.test(s) || s.startsWith('1')) return 0;
    if (/^(2|dois|time ?2|azul|verde|urso)\b/.test(s) || s.startsWith('2')) return 1;
    return -1;
  }
  /** chat → empurra; presente → poder; seguir → empurrão extra. true = usado pelo jogo (a voz não lê). */
  function event(e) {
    const user = G.cleanName(e.name, 18); if (!user) return false;
    if (e.kind === 'chat') {
      const t = teamOfText(e.text);
      if (t < 0) return false;
      g.teamOf[user] = t; tap(t, user, 1); push(t, 1, user);
      return true;
    }
    if (e.kind === 'gift') {
      if (G.cfg.gifts === false) return false;
      const team = g.teamOf[user] ?? (rnd() < .5 ? 0 : 1);
      const n = G.fold(e.gift), v = Math.max(1, (e.diamonds | 0) || 1);
      const kind = (GP.find(([, rx]) => rx.test(n)) || [])[0] || (v < 5 ? 'escudo' : v < 30 ? 'gelo' : v < 100 ? 'foguete' : v < 500 ? 'gigante' : 'raio');
      usePower(team, kind, user);
      return true;
    }
    if (e.kind === 'follow') {
      const t = g.teamOf[user];
      if (t != null) { push(t, 3, user); return true; }
    }
    return false;
  }
  function runBots(dt) {
    if (!g.bots) return;
    if (g.botsUntil && g.clock > g.botsUntil) { g.bots = false; g.botsUntil = 0; return; }
    g.biasT -= dt; if (g.biasT <= 0) { g.bias = rnd(); g.biasT = 12; }
    g.botT -= dt;
    if (g.botT <= 0) {
      g.botT = .12 + rnd() * .25;
      const t = rnd() < g.bias ? 0 : 1, name = NAMES[Math.floor(rnd() * NAMES.length)] + Math.floor(rnd() * 90);
      if (rnd() < .012) usePower(t, POWERS[Math.floor(rnd() * POWERS.length)], name);
      else push(t, rnd() < .3 ? 1.5 : 1, name);
    }
  }
  function finish() {
    g.win = g.p > 0 ? 0 : 1; g.state = 'end'; g.st = 0; g.shake = 24;
    const l = 1 - g.win, bx = 270 + g.dp * 190 + (l ? 60 : -60);
    g.lv = { x: bx, y: 540, vx: l ? 320 : -320, vy: -760, r: 0, sp: false };
    emit(bx, 540, 60, COL[g.win][2], 12); sfx(110, .5); sfx(660, .2);
  }
  function nextRound() {
    g.wins[g.win]++; g.round++; g.p = g.dp = 0;
    g.state = 'play'; g.win = -1; g.combo = 0; g.pw = [0, 0]; g.parts = [];
  }
  function update(dt) {
    g.clock += dt; g.st += dt;
    if (g.clock > g.nextBoost && g.boost === 1) { g.boost = 2; g.boostEnd = g.clock + 8; g.nextBoost = g.clock + 35; sfx(520, .3); }
    if (g.boost === 2 && g.clock > g.boostEnd) g.boost = 1;
    if (g.state === 'play') {
      runBots(dt);
      g.p -= g.p * .045 * dt;
      if (Math.abs(g.p) >= 1) finish();
    } else {
      const lv = g.lv;
      lv.vy += 1500 * dt; lv.x += lv.vx * dt; lv.y += lv.vy * dt; lv.r += dt * 6 * (lv.vx > 0 ? 1 : -1);
      if (lv.y > 780 && !lv.sp) { lv.sp = true; g.shake = 18; emit(lv.x, 790, 70, '#ffb14d', 14); }
      if (rnd() < .4) emit(rnd() * W, H * rnd(), 1, COL[g.win][rnd() < .5 ? 0 : 2], 6);
      if (g.st > 4.5) nextRound();
    }
    g.dp += (g.p - g.dp) * Math.min(1, dt * 10);
    for (const i of [0, 1]) {
      g.pw[i] *= Math.pow(.6, dt); g.sq[i] *= Math.pow(.0008, dt);
      g.tapCharge[i] = Math.max(0, g.tapCharge[i] - dt * .35); g.tapFlash[i] = Math.max(0, g.tapFlash[i] - dt);
      if (g.clock - g.tapLast[i] > g.tapWin) g.tapCount[i] = 0;
    }
    g.shake *= Math.pow(.01, dt); g.flash *= Math.pow(.02, dt);
    for (const q of g.parts) { q.x += q.vx * dt * 60; q.y += q.vy * dt * 60; q.vy += .35 * dt * 60; q.l -= dt * .9; }
    g.parts = g.parts.filter(q => q.l > 0).slice(-500);
    for (const m of g.msgs) m.life -= dt;
    g.msgs = g.msgs.filter(m => m.life > 0);
    if (g.banner[0] > 0) g.banner[0] -= dt;
    if (g.bolt > 0) g.bolt -= dt * 1.8;
  }

  // ── desenho ──
  function draw() {
    const clk = g.clock;
    ctx.setTransform(SC, 0, 0, SC, 0, 0);
    ctx.fillStyle = '#1a0f2e'; ctx.fillRect(0, 0, W, H);
    ctx.save();
    if (g.shake > .5) ctx.translate((rnd() * 2 - 1) * g.shake, (rnd() * 2 - 1) * g.shake);
    ctx.drawImage(BG, 0, 0);
    for (const [x, y, r, ph] of STARS) {
      const a = .4 + .6 * Math.abs(Math.sin(clk * 1.5 + ph));
      ctx.fillStyle = `rgb(${26 + (229) * a | 0},${15 + 240 * a | 0},${46 + 209 * a | 0})`;
      ctx.beginPath(); ctx.arc(x, y, Math.max(1, r), 0, Math.PI * 2); ctx.fill();
    }
    for (const [col, dy] of [['#ffcf5c', 0], ['#ff6e3c', 18], ['#c82d50', 80]]) {
      ctx.beginPath(); ctx.moveTo(0, H);
      for (let i = 0; i <= W; i += 12) ctx.lineTo(i, 770 + dy + Math.sin(i * .03 + clk * 2) * 9 + Math.sin(i * .07 - clk * 3) * 4);
      ctx.lineTo(W, H); ctx.closePath(); ctx.fillStyle = col; ctx.fill();
    }
    ctx.save(); ctx.translate(270, 643); ctx.rotate(g.dp * .05); ctx.drawImage(PLAT, -238, -51); ctx.restore();
    const rA = (58 + g.pw[0] * .9) * (g.gnt[0] > clk ? 1.45 : 1), rB = (58 + g.pw[1] * .9) * (g.gnt[1] > clk ? 1.45 : 1);
    const mid = 270 + g.dp * 190, ended = g.state === 'end';
    const fa = ended ? (g.win === 0 ? 'happy' : 'sad') : 'angry', fb = ended ? (g.win === 1 ? 'happy' : 'sad') : 'angry';
    const pa = fa === 'angry' && (g.pw[0] > 1.5 || g.sq[0] > .04), pb = fb === 'angry' && (g.pw[1] > 1.5 || g.sq[1] > .04);
    if (!(ended && g.win === 1)) blitHero(mid - rA * .95, 600, rA, 0, fa, pa, clk, g.sq[0]);
    if (!(ended && g.win === 0)) blitHero(mid + rB * .95, 600, rB, 1, fb, pb, clk, g.sq[1]);
    if (ended) blitFlying(g.lv.x, g.lv.y, 58, 1 - g.win, clk, g.lv.r);
    if (g.state === 'play') {
      [[rA, mid - rA * .95], [rB, mid + rB * .95]].forEach(([r, px], i) => {
        const py = 600 - r * .58;
        if (g.shd[i] > clk) {
          ctx.beginPath(); ctx.arc(px, py - r * .9, r * 1.7, 0, Math.PI * 2); ctx.fillStyle = 'rgba(120,200,255,.24)'; ctx.fill();
          ctx.lineWidth = 5; ctx.strokeStyle = 'rgba(255,255,255,.86)'; ctx.stroke();
        }
        if (g.frz[i] > clk) {
          ctx.beginPath(); ctx.roundRect(px - r, py - r * 2, r * 2, r * 2.65, 18); ctx.fillStyle = 'rgba(170,230,255,.59)'; ctx.fill();
          ctx.lineWidth = 3; ctx.strokeStyle = 'rgba(255,255,255,.9)'; ctx.stroke();
        }
      });
    }
    const hit = Math.max(g.sq[0], g.sq[1]);
    if (hit > .06 && g.state === 'play') {
      const pts = [];
      for (let k = 0; k < 16; k++) { const a = k * Math.PI / 8 + clk * 3, rr = k % 2 ? 20 : 42 + hit * 60; pts.push([mid + Math.cos(a) * rr, 540 + Math.sin(a) * rr]); }
      poly(pts, '#fff3a0', 4);
    }
    if (g.bolt > 0) {
      let bx = mid, by = 0; ctx.beginPath(); ctx.moveTo(mid, 0);
      while (by < 580) { bx += (rnd() - .5) * 60; by += 60; ctx.lineTo(bx, by); }
      ctx.lineWidth = 8; ctx.strokeStyle = '#fff04d'; ctx.lineCap = 'round'; ctx.lineJoin = 'round'; ctx.stroke();
    }
    for (const q of g.parts) { ctx.fillStyle = q.c; ctx.beginPath(); ctx.arc(q.x, q.y, Math.max(1, q.s * q.l), 0, Math.PI * 2); ctx.fill(); }
    ctx.restore();
    hud();
  }
  function hud() {
    if (g.status) text(g.status, 270, 16, 15, '#ffe9a8');
    text('Sumô de Slimes', 270, 62, 44, '#fff', 'center', true);
    text('Comente 1 ou 2 e jogue o outro na lava', 270, 92, 19, '#ffe9a8');
    ctx.beginPath(); ctx.roundRect(40, 120, 460, 26, 13); ctx.fillStyle = '#1e0837'; ctx.fill();
    const fill = Math.max(14, Math.min(446, Math.floor(460 * (g.dp + 1) / 2)));
    ctx.beginPath(); ctx.roundRect(40, 120, fill, 26, [13, 0, 0, 13]); ctx.fillStyle = COL[0][2]; ctx.fill();
    ctx.beginPath(); ctx.roundRect(40 + fill, 120, 460 - fill, 26, [0, 13, 13, 0]); ctx.fillStyle = COL[1][2]; ctx.fill();
    ctx.fillStyle = '#fff'; ctx.fillRect(40 + fill - 3, 118, 6, 30);
    ctx.beginPath(); ctx.roundRect(40, 120, 460, 26, 13); ctx.lineWidth = 3; ctx.strokeStyle = K; ctx.stroke();
    text(`Time 1  ${g.wins[0]}`, 60, 194, 24, COL[0][2], 'left');
    text(`${g.wins[1]}  Time 2`, 480, 194, 24, COL[1][2], 'right');
    text(`Rodada ${g.round}`, 270, 194, 22);
    if (g.combo >= 5 && g.state === 'play') text(`Combo x${g.combo} Time ${g.last + 1}`, 270, 226, 24, COL[g.last][2]);
    [30, W - 30 - 180].forEach((bx, i) => {
      const by = 152;
      ctx.beginPath(); ctx.roundRect(bx, by, 180, 10, 5); ctx.fillStyle = '#1e0837'; ctx.fill();
      const cw = Math.floor(180 * g.tapCharge[i]);
      if (cw > 0) { ctx.beginPath(); ctx.roundRect(bx, by, cw, 10, [5, 0, 0, 5]); ctx.fillStyle = g.tapFlash[i] > 0 ? '#fff' : COL[i][2]; ctx.fill(); }
      ctx.beginPath(); ctx.roundRect(bx, by, 180, 10, 5); ctx.lineWidth = 2; ctx.strokeStyle = K; ctx.stroke();
      text(g.tapCount[i] > 0 ? `TAP TAP T${i + 1} x${g.tapCount[i]}` : `tap T${i + 1}`, bx + 90, by + 20, 12, COL[i][0]);
    });
    text('Top apoiadores', 60, 260, 16, '#ffe9a8', 'left');
    Object.entries(g.rank).sort((a, b) => b[1] - a[1]).slice(0, 3).forEach(([n, v], i) => text(`${i + 1}. ${n} ${Math.round(v)}`, 60, 284 + i * 22, 17, '#fff', 'left'));
    if (G.cfg.giftTable !== false && G.cfg.gifts !== false) {
      text('Presentes dão poderes', 480, 260, 16, '#ffe9a8', 'right');
      ['Escudo (Rosa)', 'Gelo (Dedo coração)', 'Foguete (Rosquinha)', 'Gigante (Corgi)', 'Raio (Galáxia)'].forEach((l, i) => text(l, 480, 284 + i * 22, 16, '#fff', 'right'));
    }
    g.msgs.forEach((m, i) => {
      const msg = m.k ? `${m.u} usou ${m.k}!` : m.g ? `${m.u} mandou um presente!` : `${m.u} empurrou o Time ${m.t + 1}`;
      text(msg, 30, 930 + (i - g.msgs.length + 1) * 26, 19, COL[m.t][0], 'left', false, 255 * Math.min(1, m.life));
    });
    if (g.state === 'end') g.banner[0] = 0;
    if (g.banner[0] > 0) text(g.banner[1], 270, 425, 44, COL[g.banner[2]][0], 'center', true, 255 * Math.min(1, g.banner[0]));
    if (g.boost === 2) text('Força x2! Comente agora!', 270, 372, 36, '#ffe14d', 'center', true, 255 * (.7 + .3 * Math.sin(g.clock * 12)));
    if (g.state === 'end') {
      text(`Time ${g.win + 1} venceu!`, 270, 420, 52, COL[g.win][0], 'center', true);
      text(`Próxima rodada em ${Math.max(0, Math.ceil(4.5 - g.st))}...`, 270, 462, 22);
    }
    if (g.flash > .05) { ctx.fillStyle = `rgba(255,255,255,${g.flash * 64 / 255})`; ctx.fillRect(0, 0, W, H); }
  }

  // ── teclado (fora do Estúdio, para testar) ──
  const KT1 = { z: 'escudo', x: 'gelo', c: 'foguete', v: 'gigante', b: 'raio' }, KT2 = { y: 'escudo', u: 'gelo', i: 'foguete', o: 'gigante', p: 'raio' };
  window.addEventListener('keydown', e => {
    const k = e.key.toLowerCase();
    if (k === '1') { push(0, 1, 'Você'); tap(0, 'Você', .8); }
    else if (k === '2') { push(1, 1, 'Você'); tap(1, 'Você', .8); }
    else if (KT1[k]) usePower(0, KT1[k], 'Você');
    else if (KT2[k]) usePower(1, KT2[k], 'Você');
    else if (k === 't') { g.bots = !g.bots; g.botsUntil = 0; }
  });
  canvas.addEventListener('pointerdown', e => {
    const r = canvas.getBoundingClientRect(), sx = (e.clientX - r.left) / r.width * W, sy = (e.clientY - r.top) / r.height * H;
    if (sy > 480 && sy < 720) tap(sx < W / 2 ? 0 : 1, 'Streamer', 1.2);
  });

  const inStudio = new URLSearchParams(location.search).has('w');
  if (!inStudio) { g.bots = true; g.status = 'Modo teste: público simulado (T liga/desliga)'; }
  G.run({
    frame(dt) { update(dt); musicTick(dt, Math.abs(g.dp)); draw(); },
    event,
    demo(n) { g.bots = true; g.botsUntil = g.clock + 6 * Math.max(1, Math.min(10, Number(n) || 5)); return n; },
    nextRound() { if (g.state === 'play') { g.p = g.p >= 0 ? 1.02 : -1.02; finish(); } },
    resetSeason() { g.rank = {}; g.wins = [0, 0]; g.round = 1; },
    statusText() { return `Sumô de Slimes · rodada ${g.round} · Time 1 ${g.wins[0]} x ${g.wins[1]} Time 2 · ${Object.keys(g.teamOf).length} no chat jogando`; },
    status() { return { game: 'sumo', phase: g.state === 'play' ? 'playing' : 'stream-result', round: g.round, wins: g.wins.slice(), p: g.p, teams: Object.assign({}, g.teamOf), rank: Object.assign({}, g.rank), characters: [] }; },
    state() { return { msgs: g.msgs.map(m => m.u), banner: g.banner[1], boost: g.boost }; }
  });
})();
