/* Futebol 3D — jogo do chat para live (versão do VYRON Estúdio, feita a partir do futebol.py).
 * Câmera de TV em perspectiva, jogadores 3D, bola com altura, estádio com torcida, 11 x 11 sempre (bots são trocados
 * por quem está na live). "jogar" (ou "jogar fla" / "jogar pal") vira jogador oficial; quem só comenta entra em campo
 * como espectador; presente: o jogador ganha a bola e chuta forte. Em pé (TikTok) a câmera fica atrás do gol. */
(() => {
  'use strict';
  const G = window.VyGame;
  const canvas = document.getElementById('gameCanvas');
  const ctx = canvas.getContext('2d');
  const rand = Math.random;
  const uniform = (a, b) => a + rand() * (b - a);
  const randint = (a, b) => a + Math.floor(rand() * (b - a + 1));
  const choice = l => l[Math.floor(rand() * l.length)];
  const gauss = (m, s) => { let u = 0, v = 0; while (u === 0) u = rand(); while (v === 0) v = rand(); return m + s * Math.sqrt(-2 * Math.log(u)) * Math.cos(2 * Math.PI * v); };
  const hypot = Math.hypot, TAU = Math.PI * 2;
  const rgb = (c, a) => a == null ? `rgb(${c[0]},${c[1]},${c[2]})` : `rgba(${c[0]},${c[1]},${c[2]},${a})`;

  // ── configuração ──
  const LOW_WIDTH = 480, LOW_HEIGHT = 270, FPS = 60;
  let W = 1440, H = 810, PS = 1.3333, ROT = false, FOCAL = 1000, CENTER_Y = 810 * .52;
  const WHITE = [255, 255, 255], GOLD = [255, 210, 60], RED_FLA = [205, 30, 40], GREEN_PAL = [20, 140, 70];
  const TEAM_COLORS = [RED_FLA, GREEN_PAL], TEAM_NAMES = ['FLAMENGO', 'PALMEIRAS'], TEAM_SHORT = ['FLA', 'PAL'];
  const SKINS = [[236, 188, 150], [214, 160, 120], [170, 118, 84], [120, 80, 56], [245, 205, 170]];
  const HAIRS = [[30, 20, 15], [80, 50, 25], [200, 160, 60], [150, 40, 30], [15, 15, 15], [120, 120, 120]];
  const NET = 8, GOAL_HEIGHT = 56, GOAL_BAR = 19.0;
  const FR = { left: 26, top: 30, width: LOW_WIDTH - 52, height: LOW_HEIGHT - 60 };
  FR.right = FR.left + FR.width; FR.bottom = FR.top + FR.height; FR.centerx = FR.left + FR.width / 2; FR.centery = FR.top + FR.height / 2;
  const SUBS_PER_BREAK = 3, SPEED = 0.55;
  let HALF_SECONDS = 120;
  const HALFTIME_SECONDS = 6, FULLTIME_SECONDS = 20, GOAL_PAUSE = 130, FRICTION = 0.97, GRAV = 0.08;
  const PASS_AVG = 4.2 * SPEED, SHOT_AVG = 8.5 * SPEED, SHOOT_RANGE = 105, TACKLE_RANGE = 11;
  const ATTACK_DIR = [1, -1], ROLE_PUSH = { GK: 0, DEF: .5, MID: .9, ATA: 1.2 };
  const WAITING = 'waiting', PLAY = 'play', GOAL = 'goal', HALFTIME = 'halftime', FULLTIME = 'fulltime';
  const MIN_STARTERS = 1, WAIT_SECONDS_AFTER_READY = 3;
  const FULL_FORMATION = [['GK', .03, .50], ['DEF', .15, .14], ['DEF', .15, .38], ['DEF', .15, .62], ['DEF', .15, .86],
    ['MID', .35, .22], ['MID', .35, .50], ['MID', .35, .78], ['ATA', .58, .20], ['ATA', .60, .50], ['ATA', .58, .80]];
  const SLOT_PRIORITY = [9, 6, 8, 10, 5, 7, 2, 3, 1, 4, 0];
  const STATS = {};
  const stat = k => { STATS[k] = (STATS[k] || 0) + 1; };

  function layout() {
    ROT = G.cfg.vertical !== false;
    if (ROT) { W = 810; H = 1440; PS = 1080 / 810; FOCAL = W * 1.08; CENTER_Y = H * .52; }
    else { W = 1440; H = 810; PS = 1920 / 1440; FOCAL = 1000; CENTER_Y = H * .52; }
    canvas.width = Math.round(W * PS); canvas.height = Math.round(H * PS);
    VIG = null; SKY = null;
  }

  // ── câmera 3D ──
  const CAM_FIXED = 'fixed', CAM_BROADCAST = 'broadcast', BASE_DIST = 300;
  const BROADCAST_ZOOM = 1.45, BROADCAST_ZOOM_FAST = 1.30, BROADCAST_PITCH = 47, FIXED_ZOOM = .80, FIXED_PITCH = 56;
  const GOAL_ZOOM_BOOST = 1.35, GOAL_PITCH = 36, BROADCAST_LEAD = 18, CAM_LERP = .10, ZOOM_LERP = .06, GOAL_ZOOM_LERP = .10;
  const GOAL_SHAKE_MAX = 26, SHOT_REACTION_TICKS = 24, SHOT_REACTION_ZOOM = 1.08, SHOT_REACTION_LEAD = 40;
  /** mundo → vista: deitado é igual; em pé o comprimento do campo vira a profundidade (câmera atrás do gol do time 1) */
  const view = (x, y) => ROT ? [y, FR.left + FR.right - x] : [x, y];
  const cam = {
    mode: CAM_BROADCAST, fx: 0, fy: 0, zoom: 1, pitch: BROADCAST_PITCH, goal_timer: 0, reaction_timer: 0, cx: 0, cy: 0, cz: 0, cp: 0, sp: 0, ox: 0, oy: 0,
    reset() { const [u, v] = view(FR.centerx, FR.centery); this.fx = u; this.fy = v; this.zoom = 1; this.pitch = BROADCAST_PITCH; },
    update(m) {
      const ball = m.ball;
      if (this.goal_timer > 0) this.goal_timer--;
      let tx, ty, tz, tp;
      if (this.mode === CAM_FIXED) { [tx, ty] = [FR.centerx, FR.centery]; tz = FIXED_ZOOM * (ROT ? .75 : 1); tp = FIXED_PITCH; }
      else if (this.goal_timer > 0) { [tx, ty] = goal_center(m.scorer_team); tz = BROADCAST_ZOOM * GOAL_ZOOM_BOOST; tp = GOAL_PITCH; }
      else {
        const speed = hypot(ball.vx, ball.vy);
        let lead = BROADCAST_LEAD;
        if (this.reaction_timer > 0) { this.reaction_timer--; lead = SHOT_REACTION_LEAD; }
        let lx = 0, ly = 0;
        if (speed > .5) { lx = ball.vx / speed * lead; ly = ball.vy / speed * lead; }
        tx = ball.x + lx; ty = ball.y + ly;
        if (ball.owner) { const [gx, gy] = goal_center(ball.owner.team); tx = tx * .75 + gx * .25; ty = ty * .75 + gy * .25; }
        tz = BROADCAST_ZOOM;
        if (m.state === HALFTIME || m.state === FULLTIME) tz = 1.10;
        else if (!ball.owner && speed > 6) tz = BROADCAST_ZOOM_FAST;
        if (this.reaction_timer > 0) tz *= SHOT_REACTION_ZOOM;
        tp = BROADCAST_PITCH;
      }
      let [u, v] = view(tx, ty);
      if (ROT) { u = FR.centery + (u - FR.centery) * .30; v = Math.max(FR.left - 12, Math.min(v, FR.right + 12)); }
      else { v = FR.centery + (v - FR.centery) * .62; u = Math.max(FR.left - 12, Math.min(u, FR.right + 12)); }
      this.fx += (u - this.fx) * CAM_LERP; this.fy += (v - this.fy) * CAM_LERP;
      this.zoom += (tz - this.zoom) * (this.goal_timer > 0 ? GOAL_ZOOM_LERP : ZOOM_LERP);
      this.pitch += (tp - this.pitch) * .05;
    },
    prepare(shake) {
      const D = BASE_DIST / this.zoom, p = this.pitch * Math.PI / 180;
      this.cp = Math.cos(p); this.sp = Math.sin(p);
      this.cx = this.fx; this.cy = this.fy + D * this.cp; this.cz = D * this.sp;
      if (shake > 0) { this.ox = uniform(-shake, shake) * .6; this.oy = uniform(-shake, shake) * .6; } else this.ox = this.oy = 0;
    },
    proj(x, y, z) {
      const [u, v] = view(x, y);
      const ry = v - this.cy, rz = (z || 0) - this.cz;
      let d = -ry * this.cp - rz * this.sp; if (d < 1) d = 1;
      const s = FOCAL / d;
      return [W / 2 + (u - this.cx) * s + this.ox, CENTER_Y - (-ry * this.sp + rz * this.cp) * s + this.oy, s];
    },
    depth(x, y) { const [, v] = view(x, y); return -(v - this.cy) * this.cp + this.cz * this.sp; }
  };
  function camera_on_goal(m) { cam.goal_timer = GOAL_PAUSE; m.shake = GOAL_SHAKE_MAX; }
  function camera_on_shot() { cam.reaction_timer = SHOT_REACTION_TICKS; }

  // ── som (gerado na hora, igual ao original) ──
  const SFX_VOLUMES = { kick: .55, pass: .30, whistle: .45, goal: .65, cheer: .40, save: .45, tackle: .35, final: .55, ambient: .10 };
  const SOUNDS = {}; let ambientSrc = null, soundsBuilt = false;
  const env = (t, dur, a, r) => Math.max(0, Math.min(a > 0 ? Math.min(1, t / a) : 1, r > 0 ? Math.min(1, (dur - t) / r) : 1));
  function noiseLp(coef) { let lp = 0; return () => (lp += (uniform(-1, 1) - lp) * coef); }
  function buildSounds() {
    if (soundsBuilt) return; soundsBuilt = true;
    const S = (n, d, f) => { const b = G.synth(d, f); if (b) SOUNDS[n] = b; };
    S('kick', .12, t => (Math.sin(6.283 * 140 * t) * Math.exp(-t * 30) + uniform(-1, 1) * Math.exp(-t * 90) * .4) * env(t, .12, .002, .08) * .7);
    S('pass', .08, t => (Math.sin(6.283 * 200 * t) * Math.exp(-t * 40) * .6 + uniform(-1, 1) * Math.exp(-t * 120) * .3) * env(t, .08, .001, .05) * .5);
    S('whistle', .35, t => ((t < .12 ? Math.sin(6.283 * 2400 * t) : 0) + (t >= .18 && t < .30 ? Math.sin(6.283 * 2600 * (t - .18)) : 0)) * .3 * (.8 + .2 * Math.sin(6.283 * 30 * t)));
    S('goal', 1.2, t => { const fr = 220 + 220 * Math.min(1, t / .5); return [1, 2, 3].reduce((s, h) => s + Math.sin(6.283 * fr * h * t) / h, 0) * .35 * (.85 + .15 * Math.sin(6.283 * 6 * t)) * env(t, 1.2, .02, .3); });
    { const nz = noiseLp(.12); S('cheer', 2.0, t => nz() * (t < .2 ? t / .2 : Math.max(0, 1 - (t - .2) / 1.6)) * .9); }
    { const nz = noiseLp(.06); S('ambient', 3.0, t => nz() * (.7 + .3 * Math.sin(6.283 * .5 * t)) * env(t, 3, .3, .3)); }
    S('save', .15, t => uniform(-1, 1) * Math.exp(-t * 50) * .6 + Math.sin(6.283 * 90 * t) * Math.exp(-t * 25) * .5);
    { const nz = noiseLp(.2); S('tackle', .18, t => (nz() * .4 + Math.sin(6.283 * 70 * t) * Math.exp(-t * 20) * .6) * Math.exp(-t * 10)); }
    S('final', 1.5, t => { const notes = [440, 440, 554], seg = .5, idx = Math.min(2, Math.floor(t / seg)), fr = notes[idx], e = Math.max(0, 1 - (t - idx * seg) / seg); return (Math.sin(6.283 * fr * t) + .5 * Math.sin(6.283 * fr * 2 * t) + .25 * Math.sin(6.283 * fr * 3 * t)) * e * .35; });
  }
  function play_sound(name, scale) {
    if (!G.soundOn()) return;
    buildSounds();
    G.play(SOUNDS[name], (SFX_VOLUMES[name] || .5) * (scale == null ? 1 : scale));
  }
  function ambient() {
    const want = G.soundOn();
    if (want && !ambientSrc) { buildSounds(); ambientSrc = G.play(SOUNDS.ambient, SFX_VOLUMES.ambient); if (ambientSrc) { ambientSrc.loop = true; } }
    else if (!want && ambientSrc) { try { ambientSrc.stop(); } catch (_) {} ambientSrc = null; }
  }

  // ── utilitários ──
  const goal_center = team => [team === 0 ? FR.right : FR.left, FR.centery];
  function launch_params(dist, avg) { const frames = Math.max(10, dist / avg); return [dist * (1 - FRICTION) / (1 - Math.pow(FRICTION, frames)), frames]; }
  function lane_blocked(ax, ay, bx, by, opps, thr) {
    thr = thr || 9; const vx = bx - ax, vy = by - ay, l2 = vx * vx + vy * vy || 1;
    for (const o of opps) { const t = Math.max(0, Math.min(1, ((o.x - ax) * vx + (o.y - ay) * vy) / l2)); if (hypot(o.x - (ax + vx * t), o.y - (ay + vy * t)) < thr) return true; }
    return false;
  }
  function clean(s, limit) { s = [...String(s)].filter(ch => ch.codePointAt(0) >= 32 && ch.codePointAt(0) < 0x2000).join('').trim(); if (!s) return '?'; return s.length <= limit ? s : s.slice(0, limit - 1) + '.'; }
  const wants_to_play = t => /(^|[^a-z])jogar([^a-z]|$)/.test(G.fold(t));
  function parse_team_choice(text) {
    const t = G.fold(text); if (!wants_to_play(t)) return null;
    if (/\b(fla|flamengo|mengao)\b/.test(t)) return 0;
    if (/\b(pal|palmeiras|porco|verdao)\b/.test(t)) return 1;
    return null;
  }
  const lerp2 = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t];
  const shade = (c, k) => [0, 1, 2].map(i => Math.max(0, Math.min(255, Math.floor(c[i] * k))));
  function font(px, bold) { return `${bold ? 'bold ' : ''}${px}px Arial, Helvetica, "Segoe UI", sans-serif`; }
  const FONTS = { banner: [78, 1], banner_small: [26, 1], score: [44, 1], hud: [18, 0], hud_b: [20, 1], name: [16, 1], bubble: [14, 0], big_letter: [56, 1], goal: [120, 1] };
  function textW(f, t) { ctx.font = font(FONTS[f][0], FONTS[f][1]); return ctx.measureText(t).width; }
  function draw_text(f, text, x, y, color, center, shadow, scale) {
    const px = FONTS[f][0] * (scale || 1);
    ctx.font = font(px, FONTS[f][1]); ctx.textBaseline = 'top';
    const w = ctx.measureText(text).width; if (center) x -= w / 2;
    ctx.textAlign = 'left';
    if (shadow !== false) { ctx.fillStyle = '#000'; ctx.fillText(text, x + 2, y + 2); }
    ctx.fillStyle = rgb(color || WHITE); ctx.fillText(text, x, y);
    return w;
  }
  function pill(x, y, w, h, col, a, r) { ctx.beginPath(); ctx.roundRect(x, y, w, h, r == null ? h / 2 : r); ctx.fillStyle = rgb(col, a); ctx.fill(); }
  function hashColor(name) { let h = 2166136261; for (const ch of String(name)) { h ^= ch.codePointAt(0); h = Math.imul(h, 16777619); } const r = n => 60 + ((h >>> n) & 0xff) % 141; return [r(0), r(8), r(16)]; }

  // ── partículas 3D ──
  let particles = [];
  function spawn_particles(x, y, colors, n, speed, life, z) {
    speed = speed == null ? 2 : speed; life = life == null ? 40 : life;
    for (let i = 0; i < n; i++) {
      const a = uniform(0, TAU), s = uniform(.3, speed);
      let zz, vz; if (z == null) { zz = .5; vz = uniform(.2, .2 + speed * .9); } else { zz = z; vz = uniform(-.4, .9); }
      particles.push([x, y, zz, Math.cos(a) * s * .8, Math.sin(a) * s * .8, vz, randint(life >> 1, life), choice(colors)]);
    }
    if (particles.length > 1500) particles.splice(0, particles.length - 1500);
  }
  function update_particles() {
    for (const p of particles) { p[0] += p[3]; p[1] += p[4]; p[2] += p[5]; p[5] -= .07; if (p[2] < 0) { p[2] = 0; p[5] *= -.4; p[3] *= .6; p[4] *= .6; } p[6]--; }
    particles = particles.filter(p => p[6] > 0);
  }
  function draw_particles(c) {
    for (const [x, y, z, , , , , col] of particles) { const [sx, sy, s] = c.proj(x, y, z), sz = Math.max(2, .9 * s); ctx.fillStyle = rgb(col); ctx.fillRect(sx, sy, sz, sz); }
  }

  // ── cenário 3D ──
  const STAND_ROWS = 9, PITCH_LINES = [], SPOTS = [], CROWD = [], TOWERS = [];
  function arc_pts(cx, cy, r, a0, a1, n) { n = n || 24; const o = []; for (let i = 0; i <= n; i++) o.push([cx + Math.cos(a0 + (a1 - a0) * i / n) * r, cy + Math.sin(a0 + (a1 - a0) * i / n) * r]); return o; }
  function seeded(seed) { let s = seed >>> 0; return () => { s = (s + 0x6D2B79F5) >>> 0; let t = s; t = Math.imul(t ^ (t >>> 15), t | 1); t ^= t + Math.imul(t ^ (t >>> 7), t | 61); return ((t ^ (t >>> 14)) >>> 0) / 4294967296; }; }
  function build_scene() {
    const cy = FR.centery;
    PITCH_LINES.push([[[FR.left, FR.top], [FR.right, FR.top], [FR.right, FR.bottom], [FR.left, FR.bottom]], true]);
    PITCH_LINES.push([[[FR.centerx, FR.top], [FR.centerx, FR.bottom]], false]);
    PITCH_LINES.push([arc_pts(FR.centerx, cy, 26, 0, TAU, 40), true]);
    SPOTS.push([FR.centerx, cy]);
    for (const side of [0, 1]) {
      let bx, spot, a0, a1, sgn;
      if (side === 0) { bx = FR.left; spot = FR.left + 32; a0 = -.8; a1 = .8; sgn = 1; } else { bx = FR.right; spot = FR.right - 32; a0 = Math.PI - .8; a1 = Math.PI + .8; sgn = -1; }
      PITCH_LINES.push([[[bx, cy - 65], [bx + sgn * 46, cy - 65], [bx + sgn * 46, cy + 65], [bx, cy + 65]], false]);
      PITCH_LINES.push([[[bx, cy - 40], [bx + sgn * 16, cy - 40], [bx + sgn * 16, cy + 40], [bx, cy + 40]], false]);
      PITCH_LINES.push([arc_pts(spot, cy, 20, a0, a1, 16), false]);
      SPOTS.push([spot, cy]);
    }
    const r = seeded(11), u = (a, b) => a + r() * (b - a);
    const pal = [[200, 50, 50], [40, 160, 90], [230, 230, 230], [240, 200, 60], [60, 90, 200], [150, 60, 170], [220, 120, 40], [90, 90, 100]];
    const col = k => { const c = pal[Math.floor(r() * pal.length)], f = .55 + .05 * k; return rgb([c[0] * f | 0, c[1] * f | 0, c[2] * f | 0]); };
    const yb = FR.top - 10, xl = FR.left - 90, xr = FR.right + 90;
    for (let k = 0; k < STAND_ROWS; k++) {
      const y = yb - 6 - k * 7 - 3.5, z = 2 + k * 6 + 3;
      for (let x = xl + u(0, 4); x < xr; x += 6 + u(-.5, .5)) CROWD.push([x, y, z, col(k), r() * 6.28]);
    }
    const ya = FR.top - 10, yb2 = FR.bottom + 10;
    for (const side of [0, 1]) for (let k = 0; k < STAND_ROWS - 1; k++) {
      const x = side === 0 ? FR.left - NET - 12 - k * 7 - 3.5 : FR.right + NET + 12 + k * 7 + 3.5, z = 2 + k * 6 + 3;
      for (let y = ya + u(0, 4); y < yb2; y += 6 + u(-.5, .5)) CROWD.push([x, y, z, col(k), r() * 6.28]);
    }
    TOWERS.push([FR.left - 60, FR.top - 85], [FR.right + 60, FR.top - 85]);
  }
  let SKY = null, VIG = null;
  function sky() {
    if (SKY) return SKY;
    const g = ctx.createLinearGradient(0, 0, 0, H); g.addColorStop(0, 'rgb(6,10,26)'); g.addColorStop(1, 'rgb(20,30,60)'); SKY = g; return g;
  }
  function vignette() {
    if (VIG) return VIG;
    const c = document.createElement('canvas'); c.width = 96; c.height = 54;
    const g = c.getContext('2d'), im = g.createImageData(96, 54);
    for (let yy = 0; yy < 54; yy++) for (let xx = 0; xx < 96; xx++) {
      const nx = xx / 95 * 2 - 1, ny = yy / 53 * 2 - 1, r = Math.sqrt(nx * nx * .8 + ny * ny);
      let a = Math.pow(Math.max(0, Math.min(1, (r - .55) / .75)), 1.6) * 190 + Math.max(0, .30 - yy / 53) * 90;
      const i = (yy * 96 + xx) * 4; im.data[i] = 0; im.data[i + 1] = 0; im.data[i + 2] = 10; im.data[i + 3] = Math.min(235, a);
    }
    g.putImageData(im, 0, 0); VIG = c; return c;
  }
  function quad(color, pts, c, width) {
    ctx.beginPath(); pts.forEach((p, i) => { const [x, y] = c.proj(p[0], p[1], p[2]); i ? ctx.lineTo(x, y) : ctx.moveTo(x, y); }); ctx.closePath();
    if (width) { ctx.lineWidth = width; ctx.strokeStyle = color; ctx.stroke(); } else { ctx.fillStyle = color; ctx.fill(); }
  }
  function seg(color, a, b, c, ww) {
    const pa = c.proj(a[0], a[1], a[2]), pb = c.proj(b[0], b[1], b[2]);
    ctx.beginPath(); ctx.moveTo(pa[0], pa[1]); ctx.lineTo(pb[0], pb[1]); ctx.lineWidth = Math.max(1, (ww == null ? .5 : ww) * pa[2]); ctx.strokeStyle = color; ctx.lineCap = 'butt'; ctx.stroke();
  }
  function draw_towers(c) {
    for (const [tx, ty] of TOWERS) {
      const [x0, y0] = c.proj(tx, ty, 0), [x1, y1, s1] = c.proj(tx, ty, 130);
      ctx.beginPath(); ctx.moveTo(x0, y0); ctx.lineTo(x1, y1); ctx.lineWidth = Math.max(2, 1.5 * s1); ctx.strokeStyle = 'rgb(50,55,70)'; ctx.stroke();
      const w = Math.max(20, 34 * s1), h = Math.max(8, 14 * s1);
      ctx.fillStyle = 'rgb(235,235,215)'; ctx.beginPath(); ctx.roundRect(x1 - w / 2, y1 - h / 2, w, h, 2); ctx.fill();
      const gr = Math.max(60, Math.min(420, 95 * s1)) / 2;
      ctx.save(); ctx.globalCompositeOperation = 'lighter';
      const g = ctx.createRadialGradient(x1, y1, 0, x1, y1, gr); g.addColorStop(0, 'rgba(255,245,200,1)'); g.addColorStop(.5, 'rgba(255,245,200,.22)'); g.addColorStop(1, 'rgba(255,245,200,0)');
      ctx.fillStyle = g; ctx.fillRect(x1 - gr, y1 - gr, gr * 2, gr * 2); ctx.restore();
    }
  }
  function draw_stands(c) {
    const yb = FR.top - 10, xl = FR.left - 90, xr = FR.right + 90;
    for (let k = 0; k < STAND_ROWS; k++) {
      const y0 = yb - 6 - k * 7, y1 = yb - 13 - k * 7, z0 = 2 + k * 6, z1 = 8 + k * 6, v = 34 + k * 3 + (k % 2 ? 4 : 0);
      quad(rgb([v, v + 2, v + 16]), [[xl, y0, z0], [xr, y0, z0], [xr, y1, z1], [xl, y1, z1]], c);
    }
    const ya = FR.top - 10, yb2 = FR.bottom + 10;
    for (const side of [0, 1]) for (let k = 0; k < STAND_ROWS - 1; k++) {
      const x0 = side === 0 ? FR.left - NET - 12 - k * 7 : FR.right + NET + 12 + k * 7, x1 = side === 0 ? x0 - 7 : x0 + 7;
      const z0 = 2 + k * 6, z1 = 8 + k * 6, v = 30 + k * 3 + (k % 2 ? 4 : 0);
      quad(rgb([v, v + 2, v + 14]), [[x0, ya, z0], [x0, yb2, z0], [x1, yb2, z1], [x1, ya, z1]], c);
    }
  }
  function draw_crowd(c, m) {
    const cheering = m.state === GOAL || m.state === FULLTIME, t = m.tick;
    for (const [x, y, z, col, ph] of CROWD) {
      const zz = z + (cheering ? Math.abs(Math.sin(t * .3 + ph)) * 2.5 : 0);
      const [u, v] = view(x, y), ry = v - c.cy, rz = zz - c.cz, d = -ry * c.cp - rz * c.sp;
      if (d < 5) continue;
      const s = FOCAL / d, sx = W / 2 + (u - c.cx) * s + c.ox;
      if (sx < -10 || sx > W + 10) continue;
      const sy = CENTER_Y - (-ry * c.sp + rz * c.cp) * s + c.oy;
      if (sy < -10 || sy > H + 10) continue;
      const sz = Math.floor(2.2 * s) + 1;
      ctx.fillStyle = col; ctx.fillRect(sx, sy, sz, sz + 1);
    }
  }
  const BOARD_COLS = [[200, 30, 40], [240, 240, 240], [20, 140, 70], [30, 40, 160], [240, 190, 40]];
  function draw_ground(c) {
    const x0 = FR.left - NET - 14, x1 = FR.right + NET + 14;
    quad('rgb(24,80,36)', [[x0, FR.top - 16, 0], [x1, FR.top - 16, 0], [x1, FR.bottom + 70, 0], [x0, FR.bottom + 70, 0]], c);
    if (ROT) quad('rgb(24,80,36)', [[x0 - 60, FR.top - 16, 0], [x0, FR.top - 16, 0], [x0, FR.bottom + 70, 0], [x0 - 60, FR.bottom + 70, 0]], c);
    const yb = FR.top - 10, bx0 = FR.left - NET - 12, bx1 = FR.right + NET + 12;
    for (let x = bx0, i = 0; x < bx1; i++) { const w = Math.min(36, bx1 - x); quad(rgb(BOARD_COLS[i % 5]), [[x, yb, 0], [x + w, yb, 0], [x + w, yb, 5], [x, yb, 5]], c); x += w; }
    const yend = FR.bottom + 10;
    for (let y = yb, i = 0; y < yend; i++) { const w = Math.min(36, yend - y); for (const bx of [bx0, bx1]) quad(rgb(BOARD_COLS[(i + 2) % 5]), [[bx, y, 0], [bx, y + w, 0], [bx, y + w, 5], [bx, y, 5]], c); y += w; }
  }
  function draw_pitch(c) {
    const n = 16, sw = FR.width / n;
    for (let i = 0; i < n; i++) { const x0 = FR.left + i * sw; quad(i % 2 === 0 ? 'rgb(36,116,44)' : 'rgb(45,133,52)', [[x0, FR.top, 0], [x0 + sw, FR.top, 0], [x0 + sw, FR.bottom, 0], [x0, FR.bottom, 0]], c); }
    const w = Math.max(1, c.proj(FR.centerx, FR.centery, 0)[2] * .45);
    ctx.lineWidth = w; ctx.strokeStyle = '#fff'; ctx.lineJoin = 'round';
    for (const [pts, closed] of PITCH_LINES) {
      ctx.beginPath(); pts.forEach(([x, y], i) => { const [px, py] = c.proj(x, y, 0); i ? ctx.lineTo(px, py) : ctx.moveTo(px, py); }); if (closed) ctx.closePath(); ctx.stroke();
    }
    for (const [sx, sy] of SPOTS) { const [px, py, s] = c.proj(sx, sy, 0); ctx.beginPath(); ctx.arc(px, py, Math.max(2, 1.2 * s), 0, TAU); ctx.fillStyle = '#fff'; ctx.fill(); }
    for (const [cx, cy] of [[FR.left, FR.top], [FR.right, FR.top], [FR.left, FR.bottom], [FR.right, FR.bottom]]) {
      seg('#fff', [cx, cy, 0], [cx, cy, 8], c, .5);
      const sgn = cx === FR.left ? 1 : -1;
      quad('rgb(250,210,50)', [[cx, cy, 8], [cx, cy, 5.5], [cx + sgn * 4, cy, 6.8]], c);
    }
  }
  function goal_geom(side) { const gy0 = FR.centery - GOAL_HEIGHT / 2, gy1 = gy0 + GOAL_HEIGHT; return side === 0 ? [FR.left, FR.left - NET, gy0, gy1] : [FR.right, FR.right + NET, gy0, gy1]; }
  function draw_goal_net(c, side) {
    const [xl, xb, gy0, gy1] = goal_geom(side), Hh = GOAL_BAR, Hb = GOAL_BAR * .8, col = 'rgb(175,180,190)';
    for (let k = 0; k < 11; k++) { const y = gy0 + k * GOAL_HEIGHT / 10; seg(col, [xb, y, 0], [xb, y, Hb], c, .12); seg(col, [xl, y, Hh], [xb, y, Hb], c, .12); }
    for (let k = 0; k < 5; k++) {
      const z = Hb * (k + 1) / 5; seg(col, [xb, gy0, z], [xb, gy1, z], c, .12);
      for (const y of [gy0, gy1]) seg(col, [xl, y, Hh * (k + 1) / 5], [xb, y, z * .99], c, .12);
    }
    for (const y of [gy0, gy1]) for (let k = 0; k < 4; k++) { const x = xl + (xb - xl) * (k + 1) / 5; seg(col, [x, y, 0], [x, y, Hh - (Hh - Hb) * (k + 1) / 5], c, .12); }
  }
  function draw_goal_frame(c, side) {
    const [xl, xb, gy0, gy1] = goal_geom(side), Hh = GOAL_BAR, Hb = GOAL_BAR * .8;
    for (const y of [gy0, gy1]) { seg('#fff', [xl, y, 0], [xl, y, Hh], c, 1.1); seg('rgb(200,200,205)', [xl, y, Hh], [xb, y, Hb], c, .5); seg('rgb(200,200,205)', [xb, y, 0], [xb, y, Hb], c, .5); }
    seg('#fff', [xl, gy0, Hh], [xl, gy1, Hh], c, 1.1); seg('rgb(200,200,205)', [xb, gy0, Hb], [xb, gy1, Hb], c, .5); seg(rgb(TEAM_COLORS[side]), [xb, gy0, 0], [xb, gy1, 0], c, .7);
  }

  // ── desenho "cartoon 3D" ──
  const OUT = 'rgb(22,22,28)';
  function blob(c, r, col, light, outline) {
    r = Math.max(2, r); const [x, y] = c;
    ctx.beginPath(); ctx.arc(x, y, r + 1, 0, TAU); ctx.fillStyle = outline || OUT; ctx.fill();
    ctx.beginPath(); ctx.arc(x, y, r, 0, TAU); ctx.fillStyle = rgb(shade(col, .74)); ctx.fill();
    ctx.beginPath(); ctx.arc(x - r / 5, y - r / 5, Math.max(1, r * .82), 0, TAU); ctx.fillStyle = rgb(col); ctx.fill();
    if (light !== false && r >= 5) { ctx.beginPath(); ctx.arc(x - r / 3, y - r / 3, Math.max(1, r * .28), 0, TAU); ctx.fillStyle = rgb(shade(col, 1.22)); ctx.fill(); }
  }
  function limb(a, b, w, col) {
    w = Math.max(2, w); ctx.lineCap = 'round';
    ctx.beginPath(); ctx.moveTo(a[0], a[1]); ctx.lineTo(b[0], b[1]); ctx.lineWidth = w + 2; ctx.strokeStyle = OUT; ctx.stroke();
    ctx.lineWidth = w; ctx.strokeStyle = rgb(col); ctx.stroke();
  }
  const JUMP_T = 14;

  class Player {
    constructor(name, team, slot, key, viewer, auto, is_bot) {
      this.name = name; this.key = key || name; this.team = team; this.viewer = !!viewer; this.auto = !!auto; this.is_bot = !!is_bot;
      this.joined = 0; this.badge = null; this.assign_slot(slot);
      this.skill = uniform(.75, 1); this.phase = rand() * 6.28; this.dir = [team === 0 ? 1 : -1, 0];
      this.speed_mult = 1; this.touch_cd = this.stun = this.tackle_cd = this.protect = 0; this.hold = 0; this.decide_at = 40; this.force_shoot = false;
      this.step = rand() * 10; this.moving = false; this.hop = 0; this.jump = 0; this.skin = choice(SKINS); this.hair = choice(HAIRS); this.bubble = ''; this.bubble_t = 0;
    }
    say(text) { this.bubble = clean(text, 30); this.bubble_t = 200; }
    lift() { return this.hop + (this.jump > 0 ? Math.sin(this.jump / JUMP_T * Math.PI) * 6 : 0); }
    assign_slot(slot) {
      const [role, fx, fy] = FULL_FORMATION[slot];
      this.slot = slot; this.role = role; this.fx = fx; this.fy = fy;
      const fxt = this.team === 0 ? fx : 1 - fx;
      this.home_x = FR.left + fxt * FR.width; this.home_y = FR.top + fy * FR.height;
      this.x = this.home_x; this.y = this.home_y; this.target_x = this.x; this.target_y = this.y;
      this.speed = { GK: 1.4, DEF: 1.5, MID: 1.8, ATA: 2.0 }[role] * SPEED;
    }
    reset_position() { this.x = this.home_x; this.y = this.home_y; this.hop = 0; this.jump = 0; this.moving = false; }
    update(m) {
      const ball = m.ball;
      for (const a of ['touch_cd', 'stun', 'tackle_cd', 'protect', 'jump']) if (this[a] > 0) this[a]--;
      this.speed_mult = 1;
      if (ball.owner === this) this.ai_owner(m); else if (this.role === 'GK') this.ai_keeper(m); else this.ai_field(m);
      const dx = this.target_x - this.x, dy = this.target_y - this.y, dist = hypot(dx, dy);
      const spd = this.speed * this.speed_mult * (this.stun > 0 ? .6 : 1);
      this.moving = dist > 1.5 && spd > 0;
      if (this.moving) {
        const ux = dx / dist, uy = dy / dist, run = Math.min(spd, dist);
        this.x += ux * run; this.y += uy * run; this.step += .22 * Math.max(.6, this.speed_mult);
        const nx = this.dir[0] * .75 + ux * .25, ny = this.dir[1] * .75 + uy * .25, n = hypot(nx, ny) || 1;
        this.dir = [nx / n, ny / n];
      }
      for (const o of m.players) {
        if (o === this) continue;
        const ddx = this.x - o.x, ddy = this.y - o.y, d = hypot(ddx, ddy);
        if (d > 0 && d < 7) { const p = (7 - d) * .15; this.x += ddx / d * p; this.y += ddy / d * p; }
      }
      this.x = Math.max(FR.left + 5, Math.min(this.x, FR.right - 5)); this.y = Math.max(FR.top + 5, Math.min(this.y, FR.bottom - 5));
    }
    formation_target(m, mode) {
      const ball = m.ball, d = ATTACK_DIR[this.team], shift = { neutral: 0, attack: 38, defend: -26 }[mode] * ROLE_PUSH[this.role];
      const wobble = Math.sin(m.tick * .03 + this.phase) * 7;
      let tx = this.home_x + d * shift + (ball.x - FR.centerx) * .25, ty = this.home_y + (ball.y - FR.centery) * .30 + wobble;
      if (mode === 'defend' && (this.role === 'DEF' || this.role === 'MID')) {
        let best = null, bd = 55;
        for (const o of m.players) { if (o.team === this.team || o.role === 'GK') continue; const dd = hypot(o.x - tx, o.y - ty); if (dd < bd) { best = o; bd = dd; } }
        if (best) { const mx = best.x - d * 6, my = best.y; tx = tx * .4 + mx * .6; ty = ty * .4 + my * .6; }
      }
      return [tx, ty];
    }
    ai_field(m) {
      const ball = m.ball, owner = ball.owner;
      if (ball.receiver === this) {
        const t = Math.min(20, hypot(ball.x - this.x, ball.y - this.y) / Math.max(.5, this.speed * 1.2));
        this.target_x = ball.x + ball.vx * t * .8; this.target_y = ball.y + ball.vy * t * .8; this.speed_mult = 1.25;
      } else if (m.hunter[this.team] === this) {
        if (owner) { this.target_x = owner.x + owner.dir[0] * 3; this.target_y = owner.y + owner.dir[1] * 3; }
        else { this.target_x = ball.x + ball.vx * 4; this.target_y = ball.y + ball.vy * 4; }
        this.speed_mult = 1.2;
      } else [this.target_x, this.target_y] = this.formation_target(m, m.modes[this.team]);
    }
    ai_keeper(m) {
      const ball = m.ball, d = ATTACK_DIR[this.team], goal_x = this.team === 0 ? FR.left : FR.right;
      const gt = FR.centery - GOAL_HEIGHT / 2, gb = FR.centery + GOAL_HEIGHT / 2, speed = hypot(ball.vx, ball.vy);
      const incoming = !ball.owner && speed > 2 && ball.vx * (goal_x - ball.x) > 0, dist_ball = hypot(ball.x - this.x, ball.y - this.y);
      if (incoming) {
        const t = Math.abs(goal_x - ball.x) / Math.max(Math.abs(ball.vx), .1) * 1.1, py = ball.y + ball.vy * t * .85;
        this.target_x = this.home_x + d * 4; this.target_y = Math.max(gt - 4, Math.min(py, gb + 4)); this.speed_mult = 2.6;
      } else if (!ball.owner && dist_ball < 50 && speed < 2 && Math.abs(ball.x - goal_x) < 70) { this.target_x = ball.x; this.target_y = ball.y; this.speed_mult = 1.3; }
      else {
        const adv = Math.abs(ball.x - goal_x) > 200 ? 10 : 0, lim = GOAL_HEIGHT * .45;
        this.target_x = this.home_x + d * adv; this.target_y = FR.centery + Math.max(-lim, Math.min((ball.y - FR.centery) * .4, lim));
      }
    }
    ai_owner(m) {
      this.hold++;
      const [gx, gy] = goal_center(this.team), to_goal = hypot(gx - this.x, gy - this.y), opp_d = m.nearest_opponent(this)[1];
      if (this.role === 'GK') { this.target_x = this.x; this.target_y = this.y; if (this.hold >= 40) this.do_goal_kick(m); return; }
      let vx = gx - this.x, vy = gy - this.y, n = hypot(vx, vy) || 1; vx /= n; vy /= n;
      for (const o of m.players) {
        if (o.team === this.team) continue;
        const ddx = this.x - o.x, ddy = this.y - o.y, dd = hypot(ddx, ddy);
        if (dd > 0 && dd < 30) { const w = (30 - dd) / 30 * 1.3; vx += ddx / dd * w; vy += ddy / dd * w; }
      }
      n = hypot(vx, vy) || 1;
      this.target_x = this.x + vx / n * 30; this.target_y = this.y + vy / n * 30; this.speed_mult = .9;
      if (this.force_shoot) { if (this.hold >= 20) this.do_shoot(m, 1.35); return; }
      if (to_goal < SHOOT_RANGE && this.hold >= 10) {
        const p_shot = .05 + (to_goal < 70 ? .10 : 0);
        if (to_goal < 38 || rand() < p_shot) { this.do_shoot(m); return; }
      }
      const pressed = opp_d < 16;
      if (this.hold >= this.decide_at || (pressed && this.hold >= 12 && rand() < .10)) if (!this.do_pass(m)) this.decide_at = this.hold + 20;
    }
    choose_pass(m) {
      const d = ATTACK_DIR[this.team], opps = m.players.filter(o => o.team !== this.team);
      let best = null, best_s = -1e9;
      for (const t of m.players) {
        if (t.team !== this.team || t === this) continue;
        const dist = hypot(t.x - this.x, t.y - this.y); if (dist < 28 || dist > 190) continue;
        const opp_d = Math.min(...opps.map(o => hypot(o.x - t.x, o.y - t.y)));
        let sc = (t.x - this.x) * d * .6 + Math.min(opp_d, 40) - dist * .25 + uniform(-15, 15);
        if (lane_blocked(this.x, this.y, t.x, t.y, opps)) sc -= 60;
        if (t.role === 'GK') sc -= 80;
        if (sc > best_s) { best = t; best_s = sc; }
      }
      return best_s > -45 ? best : null;
    }
    do_goal_kick(m) {
      m.ball.launch(this, FR.centerx + uniform(-25, 25), FR.centery + uniform(-70, 70), PASS_AVG * 1.8, null, .04, .7);
      stat('gk_kicks'); play_sound('kick', .9); spawn_particles(m.ball.x, m.ball.y, [WHITE, GOLD], 8, 2, 18);
    }
    do_pass(m) {
      const r = this.choose_pass(m); if (!r) return false;
      const dist = hypot(r.x - this.x, r.y - this.y), lead = r.moving ? Math.min(25, dist * .25) : 0;
      const tx = Math.max(FR.left + 4, Math.min(r.x + r.dir[0] * lead, FR.right - 4)), ty = Math.max(FR.top + 4, Math.min(r.y + r.dir[1] * lead, FR.bottom - 4));
      let loft = 0;
      if (dist > 115 && rand() < .5) loft = uniform(.55, .8);
      else if (dist > 55 && lane_blocked(this.x, this.y, tx, ty, m.players.filter(o => o.team !== this.team))) loft = uniform(.5, .7);
      m.ball.launch(this, tx, ty, PASS_AVG, r, .05 / this.skill, loft);
      stat('passes'); play_sound('pass', uniform(.7, 1)); return true;
    }
    do_shoot(m, power) {
      power = power || 1;
      const [gx, gy] = goal_center(this.team), dist = hypot(gx - this.x, gy - this.y);
      let sigma = (2 + dist * .05) / this.skill; const forced = this.force_shoot; if (forced) sigma *= .4;
      const ty = gy + uniform(-.9, .9) * GOAL_HEIGHT / 2 + gauss(0, sigma), tx = gx + ATTACK_DIR[this.team] * 6;
      const loft = forced ? uniform(.25, .7) : rand() < .07 ? uniform(2.6, 3.2) : uniform(.2, 1.0);
      m.ball.launch(this, tx, ty, SHOT_AVG * power, null, 0, loft);
      m.ball.super = power > 1; this.force_shoot = false;
      stat('shots'); play_sound('kick', power <= 1 ? 1 : 1.2); camera_on_shot();
    }
    draw_shadow(c) {
      const [sx, sy, s] = c.proj(this.x, this.y, 0);
      if (sx < -90 || sx > W + 90 || sy < -50 || sy > H + 90) return;
      const k = Math.max(.55, 1 - this.lift() * .05), w = Math.max(4, 10 * s * k), h = Math.max(2, w * c.sp * .9);
      ctx.beginPath(); ctx.ellipse(sx, sy, w / 2, h / 2, 0, 0, TAU); ctx.fillStyle = 'rgb(20,74,30)'; ctx.fill();
    }
    draw(c, mark) {
      const x = this.x, y = this.y, s0 = c.proj(x, y, 0), s = s0[2];
      if (s0[0] < -90 || s0[0] > W + 90 || s0[1] < -190 || s0[1] > H + 90) return;
      const pt = (wx, wy, wz) => { const p = c.proj(wx, wy, wz); return [p[0], p[1]]; };
      const lift = this.lift(), [dx, dy] = this.dir, lx = -dy, ly = dx, run = this.moving;
      const sw = run ? Math.sin(this.step) : 0, cs = run ? Math.cos(this.step) : 0, lean = run ? 1 : 0, gk = this.role === 'GK';
      const trim = WHITE;
      let shirt, shorts, sock;
      if (gk) { shirt = [40, 40, 48]; shorts = [30, 30, 36]; sock = [40, 40, 48]; }
      else if (this.team === 0) { shirt = RED_FLA; shorts = [40, 40, 48]; sock = RED_FLA; }
      else { shirt = GREEN_PAL; shorts = [240, 240, 240]; sock = GREEN_PAL; }
      const skin = this.skin, skin_d = shade(skin, .82), HZ = 6.4 + lift, BOOT = [28, 28, 34];
      const hl = [x + lx * 1.6, y + ly * 1.6], hr = [x - lx * 1.6, y - ly * 1.6];
      const fl = [hl[0] + dx * sw * 3.2, hl[1] + dy * sw * 3.2, lift + Math.max(0, cs) * 1.8], frr = [hr[0] - dx * sw * 3.2, hr[1] - dy * sw * 3.2, lift + Math.max(0, -cs) * 1.8];
      const legs = [[hl, fl], [hr, frr]].sort((a, b) => c.depth(b[1][0], b[1][1]) - c.depth(a[1][0], a[1][1]));
      const legw = 2.3 * s;
      for (const [hp, ft] of legs) {
        const hip = pt(hp[0], hp[1], HZ), foot = pt(ft[0], ft[1], ft[2] + 1);
        limb(lerp2(hip, foot, .35), lerp2(hip, foot, .62), legw, skin);
        limb(lerp2(hip, foot, .6), foot, legw * 1.08, sock);
        limb(lerp2(hip, foot, .6), lerp2(hip, foot, .68), legw * 1.12, trim);
        limb(hip, lerp2(hip, foot, .4), legw * 1.6, shorts);
        const heel = pt(ft[0] - dx * .6, ft[1] - dy * .6, ft[2] + .7), toe = pt(ft[0] + dx * 1.9, ft[1] + dy * 1.9, ft[2] + .6);
        limb(heel, toe, legw * 1.2, BOOT);
        if (s > 2.6) for (const t_ of [.45, .62, .78]) { const q = lerp2(heel, toe, t_); ctx.beginPath(); ctx.arc(q[0], q[1] - legw * .3, Math.max(1, .22 * s), 0, TAU); ctx.fillStyle = rgb(GOLD); ctx.fill(); }
      }
      limb(pt(x + lx * 1.8, y + ly * 1.8, HZ + .6), pt(x - lx * 1.8, y - ly * 1.8, HZ + .6), 3.6 * s, shorts);
      const hipL = pt(x + lx * 2.5, y + ly * 2.5, HZ + .2), hipR = pt(x - lx * 2.5, y - ly * 2.5, HZ + .2);
      const shL = pt(x + lx * 3.5 + dx * lean, y + ly * 3.5 + dy * lean, 12.6 + lift), shR = pt(x - lx * 3.5 + dx * lean, y - ly * 3.5 + dy * lean, 12.6 + lift);
      const band = (t0, t1, col) => {
        const a0 = lerp2(hipL, shL, t0), b0 = lerp2(hipR, shR, t0), a1 = lerp2(hipL, shL, t1), b1 = lerp2(hipR, shR, t1), m0 = lerp2(a0, b0, .62), m1 = lerp2(a1, b1, .62);
        ctx.beginPath(); ctx.moveTo(...a0); ctx.lineTo(...m0); ctx.lineTo(...m1); ctx.lineTo(...a1); ctx.closePath(); ctx.fillStyle = rgb(col); ctx.fill();
        ctx.beginPath(); ctx.moveTo(...m0); ctx.lineTo(...b0); ctx.lineTo(...b1); ctx.lineTo(...m1); ctx.closePath(); ctx.fillStyle = rgb(shade(col, .74)); ctx.fill();
      };
      if (this.team === 0 && !gk) for (let i = 0; i < 5; i++) band(i / 5, (i + 1) / 5, i % 2 === 0 ? RED_FLA : [30, 30, 34]);
      else band(0, 1, shirt);
      ctx.beginPath(); ctx.moveTo(...hipL); ctx.lineTo(...hipR); ctx.lineTo(...shR); ctx.lineTo(...shL); ctx.closePath(); ctx.lineWidth = 2; ctx.strokeStyle = OUT; ctx.lineJoin = 'round'; ctx.stroke();
      { const a = lerp2(shL, shR, .28), b = lerp2(shL, shR, .72); ctx.beginPath(); ctx.moveTo(...a); ctx.lineTo(...b); ctx.lineWidth = Math.max(1, .7 * s); ctx.strokeStyle = '#fff'; ctx.lineCap = 'butt'; ctx.stroke(); }
      const nsize = 4 * s;
      if (nsize >= 8) {
        const ctr = lerp2(lerp2(hipL, hipR, .5), lerp2(shL, shR, .5), .55);
        ctx.font = font(nsize, 1); ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.fillStyle = '#fff'; ctx.fillText(String(this.slot + 1), ctr[0], ctr[1]);
      }
      const arms = [];
      for (const [sh, sg] of [[shL, 1], [shR, -1]]) {
        let hand;
        if (gk && this.jump > 0) hand = pt(x + lx * 3 * sg, y + ly * 3 * sg, 18.5 + lift);
        else { const swing = sw * 2.4 * sg; hand = pt(x + lx * 5.2 * sg - dx * swing, y + ly * 5.2 * sg - dy * swing, 9 + lift + Math.abs(sw) * .8); }
        arms.push([sh, hand]);
      }
      for (const [sh, hand] of arms) {
        const mid = lerp2(sh, hand, .34);
        limb(mid, hand, 1.8 * s, skin); limb(sh, mid, 2.5 * s, shirt); limb(lerp2(sh, hand, .29), mid, 2.45 * s, trim);
        if (gk) blob(hand, 2 * s, [50, 50, 58]); else blob(hand, 1.2 * s, skin);
      }
      const hx = x + dx * lean * 1.2, hy = y + dy * lean * 1.2, hz = 16.2 + lift, rr = 3.2 * s;
      limb(lerp2(shL, shR, .5), pt(hx, hy, hz - 1.8), 1.8 * s, skin_d);
      const face_c = pt(hx + dx * .45, hy + dy * .45, hz - .3), hair_c = pt(hx - dx * .6, hy - dy * .6, hz + .7);
      for (const sg of [1, -1]) blob(pt(hx + lx * 3.1 * sg, hy + ly * 3.1 * sg, hz - .4), .9 * s, skin, false);
      // "de frente" = virado para a câmera (na vista em pé a câmera fica atrás do gol do time 1)
      const toward = ROT ? -dx : dy, ho = rgb(shade(this.hair, .45));
      if (toward >= -.15) {
        blob(hair_c, rr * 1.06, this.hair, true, ho); blob(face_c, rr * .96, skin);
        for (const k of [-1.7, -.85, 0, .85, 1.7]) blob(pt(hx + dx * 1.9 + lx * k, hy + dy * 1.9 + ly * k, hz + 2.2 - Math.abs(k) * .35), rr * .36, this.hair, false, ho);
        blob(pt(hx + dx * .6, hy + dy * .6, hz + 3.4), rr * .5, this.hair, true, ho);
        blob(pt(hx + lx * 1.5 + dx * .2, hy + ly * 1.5 + dy * .2, hz + 3.0), rr * .38, this.hair, false, ho);
        const eyes = toward > .1 ? [1, -1] : [0];
        for (const sg of eyes) {
          const [ex, ey] = pt(hx + dx * 2 + lx * 1.15 * sg, hy + dy * 2 + ly * 1.15 * sg, hz - .1);
          ctx.beginPath(); ctx.arc(ex, ey, Math.max(2, .78 * s), 0, TAU); ctx.fillStyle = '#fff'; ctx.fill();
          ctx.beginPath(); ctx.arc(ex, ey, Math.max(1, .5 * s), 0, TAU); ctx.fillStyle = OUT; ctx.fill();
          if (s > 3) { ctx.beginPath(); ctx.arc(ex - 1, ey - 1, Math.max(1, .18 * s), 0, TAU); ctx.fillStyle = '#fff'; ctx.fill(); }
        }
        if (toward > .1) { const mo = pt(hx + dx * 2.1, hy + dy * 2.1, hz - 1.5); ctx.beginPath(); ctx.ellipse(mo[0], mo[1], Math.max(1.5, .75 * s), Math.max(1, .4 * s), 0, 0, TAU); ctx.fillStyle = 'rgb(190,35,50)'; ctx.fill(); }
      } else {
        blob(face_c, rr * .96, skin); blob(hair_c, rr * 1.06, this.hair, true, ho);
        blob(pt(hx - dx * .2, hy - dy * .2, hz + 3.4), rr * .5, this.hair, true, ho);
        blob(pt(hx + lx * 1.4, hy + ly * 1.4, hz + 3.0), rr * .4, this.hair, false, ho);
      }
      if (mark === 'owner' && !(this.viewer || this.auto)) {
        const [ax, ay] = pt(x, y, 24.5 + lift);
        ctx.beginPath(); ctx.moveTo(ax - 4, ay - 7); ctx.lineTo(ax + 4, ay - 7); ctx.lineTo(ax, ay); ctx.closePath(); ctx.fillStyle = rgb(GOLD); ctx.fill();
      }
    }
    get_badge() {
      if (this.badge) return this.badge;
      const c = document.createElement('canvas'); c.width = c.height = 64; const g = c.getContext('2d');
      g.beginPath(); g.arc(32, 32, 32, 0, TAU); g.fillStyle = rgb(hashColor(this.name)); g.fill();
      g.font = font(36, 1); g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillStyle = '#fff';
      g.fillText([...clean(this.name, 2)][0].toUpperCase(), 32, 34);
      this.badge = c; return c;
    }
    draw_overlay(c, mark) {
      if (!(this.viewer || this.auto)) return;
      let [sx, sh, s] = c.proj(this.x, this.y, 23.5 + this.lift()); const fy = c.proj(this.x, this.y, 0)[1];
      if (sx < -80 || sx > W + 80 || sh < -120 || fy > H + 60) return;
      const bw = Math.max(26, Math.min(54, 6.2 * s)), by = sh - bw - 4;
      ctx.beginPath(); ctx.arc(sx + 1, by + bw / 2 + 2, bw / 2 + 2, 0, TAU); ctx.fillStyle = 'rgba(0,0,0,.47)'; ctx.fill();
      ctx.drawImage(this.get_badge(), sx - bw / 2, by, bw, bw);
      let ring = this.viewer ? GOLD : TEAM_COLORS[this.team], rw = this.viewer ? 3 : 2;
      if (mark) { ring = mark === 'owner' ? GOLD : WHITE; rw = 3; }
      ctx.beginPath(); ctx.arc(sx, by + bw / 2, bw / 2 + 2, 0, TAU); ctx.lineWidth = rw; ctx.strokeStyle = rgb(ring); ctx.stroke();
      const nm = clean(this.name, 12); ctx.font = font(16, 1); const tw = ctx.measureText(nm).width;
      pill(sx - (tw + 12) / 2, fy + 5, tw + 12, 20, TEAM_COLORS[this.team], .84);
      ctx.fillStyle = '#fff'; ctx.textAlign = 'left'; ctx.textBaseline = 'top'; ctx.fillText(nm, sx - tw / 2, fy + 7);
      if (this.bubble_t > 0) {
        ctx.font = font(14, 0); const w2 = ctx.measureText(this.bubble).width + 14, h2 = 24;
        let bx = sx - w2 / 2, byy = by - 6 - h2; bx = Math.max(0, Math.min(W - w2, bx)); byy = Math.max(0, byy);
        pill(bx, byy, w2, h2, [255, 255, 255], .92, 8);
        ctx.beginPath(); ctx.moveTo(sx - 5, byy + h2 - 1); ctx.lineTo(sx + 5, byy + h2 - 1); ctx.lineTo(sx, byy + h2 + 6); ctx.closePath(); ctx.fillStyle = '#fff'; ctx.fill();
        ctx.fillStyle = 'rgb(20,20,20)'; ctx.fillText(this.bubble, bx + 7, byy + 5);
      }
    }
  }

  class Ball {
    constructor() { this.radius = 3; this.trail = []; this.spin = 0; this.reset(); }
    reset() { this.x = LOW_WIDTH / 2; this.y = LOW_HEIGHT / 2; this.z = 0; this.vx = this.vy = this.vz = 0; this.owner = null; this.receiver = null; this.receiver_t = 0; this.last_touch = null; this.super = false; this.trail = []; }
    give(p) { this.owner = p; this.receiver = null; this.vx = this.vy = this.vz = 0; this.z = 0; this.last_touch = p; this.super = false; p.hold = 0; p.decide_at = randint(18, 55); }
    launch(p, tx, ty, avg, receiver, spread, loft) {
      const dist = hypot(tx - this.x, ty - this.y), ang = Math.atan2(ty - this.y, tx - this.x) + gauss(0, spread || 0);
      const [v, frames] = launch_params(dist, avg);
      this.vx = Math.cos(ang) * v; this.vy = Math.sin(ang) * v; this.vz = loft > 0 ? loft * GRAV * frames / 2 : 0;
      this.owner = null; this.receiver = receiver || null; this.receiver_t = 120; this.last_touch = p; p.touch_cd = 25; p.hold = 0;
      spawn_particles(this.x, this.y, [[210, 235, 200], WHITE], 5, 1.5, 14);
    }
    try_pickup(m) {
      const speed = hypot(this.vx, this.vy), order = m.players.slice();
      for (let i = order.length - 1; i > 0; i--) { const j = Math.floor(rand() * (i + 1)); [order[i], order[j]] = [order[j], order[i]]; }
      for (const p of order) {
        if (p.touch_cd > 0 || p.stun > 0) continue;
        const gk = p.role === 'GK';
        if (this.z > (gk ? 17 : 9)) continue;
        if (hypot(this.x - p.x, this.y - p.y) > (gk ? 12 : 8)) continue;
        p.touch_cd = 16;
        let prob;
        if (gk) prob = .9 * p.skill - speed * .09 - (this.super ? .35 : 0);
        else if (p === this.receiver) prob = .97 * p.skill - speed * .04;
        else if (!this.receiver) prob = .9 * p.skill - speed * .06;
        else prob = .5 * p.skill - speed * .06;
        prob = Math.max(.1, Math.min(.98, prob));
        const prev = this.last_touch;
        if (rand() < prob) {
          if (gk && speed > 2.5) { stat('saves'); p.jump = JUMP_T; play_sound('save', .9); m.toastSave(p); }
          if (prev && prev.team !== p.team) stat('steals');
          this.give(p);
        } else {
          const ang = choice([-1, 1]) * uniform(.8, 2), c = Math.cos(ang), sn = Math.sin(ang);
          [this.vx, this.vy] = [(this.vx * c - this.vy * sn) * .6, (this.vx * sn + this.vy * c) * .6];
          this.vz = Math.abs(this.vz) * .5 + .3; this.last_touch = p; this.receiver = null; this.super = false;
          if (gk) { stat('parries'); p.jump = JUMP_T; play_sound('save', .7); }
          spawn_particles(this.x, this.y, [WHITE, [210, 235, 200]], 4, 1.2, 12);
        }
        break;
      }
    }
    update(m) {
      const o = this.owner;
      if (o) {
        const off = 4.5 + 1.2 * Math.sin(o.step * 1.3);
        this.x += (o.x + o.dir[0] * off - this.x) * .5; this.y += (o.y + o.dir[1] * off - this.y) * .5;
        this.x = Math.max(FR.left + 2, Math.min(this.x, FR.right - 2)); this.y = Math.max(FR.top + 2, Math.min(this.y, FR.bottom - 2));
        this.vx = this.vy = this.vz = 0; this.z = 0; if (this.trail.length) this.trail.shift(); return -1;
      }
      this.x += this.vx; this.y += this.vy; this.vx *= FRICTION; this.vy *= FRICTION;
      if (this.z > 0 || this.vz > 0) { this.z += this.vz; this.vz -= GRAV; }
      if (this.z <= 0) { this.z = 0; if (this.vz < -.7) { if (this.vz < -1.2) play_sound('pass', .35); this.vz *= -.5; } else this.vz = 0; }
      const speed = hypot(this.vx, this.vy);
      this.spin += speed * .25;
      if (speed > 1) { this.trail.push([this.x, this.y, this.z]); if (this.trail.length > 9) this.trail.shift(); } else if (this.trail.length) this.trail.shift();
      if (this.super && speed > 2) spawn_particles(this.x, this.y, [[255, 150, 40], [255, 230, 90]], 1, .5, 16, this.z);
      if (this.receiver) { this.receiver_t--; if (this.receiver_t <= 0 || speed < .4) this.receiver = null; }
      if (this.y < FR.top - 1) return 20;
      if (this.y > FR.bottom + 1) return 21;
      const in_goal_y = FR.centery - GOAL_HEIGHT / 2 < this.y && this.y < FR.centery + GOAL_HEIGHT / 2, under = this.z < GOAL_BAR;
      if (this.x < FR.left + this.radius) return in_goal_y && under ? 1 : 10;
      if (this.x > FR.right - this.radius) return in_goal_y && under ? 0 : 11;
      this.try_pickup(m); return -1;
    }
    drift() {
      this.x += this.vx; this.y += this.vy; this.vx *= .9; this.vy *= .9;
      if (this.z > 0 || this.vz > 0) { this.z += this.vz; this.vz -= GRAV; }
      if (this.z <= 0) { this.z = 0; this.vz = 0; }
      this.x = Math.max(FR.left - NET + 4, Math.min(this.x, FR.right + NET - 4));
    }
    draw_shadow(c) {
      const [sx, sy, s] = c.proj(this.x, this.y, 0), k = Math.max(.4, 1 - this.z * .025), w = Math.max(4, 6.5 * s * k), h = Math.max(2, w * c.sp * .9);
      ctx.beginPath(); ctx.ellipse(sx, sy, w / 2, h / 2, 0, 0, TAU); ctx.fillStyle = 'rgb(18,66,26)'; ctx.fill();
    }
    draw(c) {
      this.trail.forEach(([tx, ty, tz], i) => {
        const [px, py, s] = c.proj(tx, ty, tz + 2.4), r = Math.max(1, (i < this.trail.length / 2 ? .7 : 1.2) * s * .7);
        ctx.beginPath(); ctx.arc(px, py, r, 0, TAU); ctx.fillStyle = this.super ? 'rgb(255,170,60)' : 'rgb(175,215,175)'; ctx.fill();
      });
      const [bx, by, s] = c.proj(this.x, this.y, this.z + 2.4), r = Math.max(3, 2.6 * s);
      if (this.super) { ctx.beginPath(); ctx.arc(bx, by, r * 3, 0, TAU); ctx.fillStyle = 'rgba(255,150,40,.35)'; ctx.fill(); }
      ctx.beginPath(); ctx.arc(bx, by, r, 0, TAU); ctx.fillStyle = 'rgb(170,170,175)'; ctx.fill();
      ctx.beginPath(); ctx.arc(bx - Math.max(1, r / 6), by - Math.max(1, r / 6), Math.max(1, r * .85), 0, TAU); ctx.fillStyle = '#fff'; ctx.fill();
      for (let k = 0; k < 3; k++) { const a = this.spin + k * 2.1; ctx.beginPath(); ctx.arc(bx + Math.cos(a) * r * .55, by + Math.sin(a) * r * .55, Math.max(1, r * .26), 0, TAU); ctx.fillStyle = 'rgb(40,40,45)'; ctx.fill(); }
      ctx.beginPath(); ctx.arc(bx - r / 3, by - r / 3, Math.max(1, r / 5), 0, TAU); ctx.fillStyle = '#fff'; ctx.fill();
    }
  }

  // ── partida ──
  const count = (m, f) => { const v = [0, 0]; for (const p of m.players) if (f(p)) v[p.team]++; return v; };
  class Match {
    constructor() {
      this.ball = new Ball(); this.players = []; this.slots = { 0: Array(11).fill(null), 1: Array(11).fill(null) };
      this.waiting_autos = []; this.seen_viewers = new Set(); this.reserves = []; this.toasts = []; this.tick = 0;
      this.hunter = [null, null]; this.modes = ['neutral', 'neutral']; this.shake = 0; this.goal_info = ['', '']; this.scorer_team = -1; this.winner = -1;
      this.event_text = ''; this.event_t = 0; this.state = WAITING; this.ready_timer = 0; this.idle = 0; this.stall_ref = [0, 0]; this.stall_t = 0;
      this.fill_bots(0); this.fill_bots(1); this.init_waiting_state();
    }
    fill_bots(team) { for (let i = 0; i < 11; i++) if (!this.slots[team][i]) { const b = new Player(`CPU${i + 1}`, team, i, `__bot_${team}_${i}`, false, false, true); this.slots[team][i] = b; this.players.push(b); } }
    find_slot(team, kind) {
      const sl = this.slots[team];
      for (const i of SLOT_PRIORITY) if (!sl[i] || sl[i].is_bot) return i;
      if (kind === 'official') for (const i of SLOT_PRIORITY) if (sl[i] && sl[i].auto) return i;
      return null;
    }
    unseat(p) { const i = this.players.indexOf(p); if (i >= 0) this.players.splice(i, 1); if (this.slots[p.team][p.slot] === p) this.slots[p.team][p.slot] = null; }
    transfer_refs(o, n) { const b = this.ball; if (b.owner === o) { b.owner = n; n.hold = o.hold; } if (b.receiver === o) b.receiver = n; if (b.last_touch === o) b.last_touch = n; }
    seat(p, team, i) {
      const old = this.slots[team][i]; let pos = null;
      if (old) { pos = [old.x, old.y]; this.unseat(old); if (old.auto) this.waiting_autos.push(old); }
      p.team = team; p.assign_slot(i);
      if (old) { this.transfer_refs(old, p); if (this.state === PLAY) [p.x, p.y] = pos; }
      this.slots[team][i] = p; if (!this.players.includes(p)) this.players.push(p);
    }
    balanced_team() { const h = count(this, p => p.viewer || p.auto); return h[0] !== h[1] ? (h[0] < h[1] ? 0 : 1) : (rand() < .5 ? 0 : 1); }
    init_waiting_state() {
      this.score = [0, 0]; this.scorers = {}; this.half = 0; this.t = 0; this.timer = 0; this.craque = null; this.ball.reset();
      for (const p of this.players) { p.reset_position(); p.touch_cd = p.stun = p.tackle_cd = p.protect = 0; p.hold = 0; p.force_shoot = false; }
    }
    new_match() { this.init_waiting_state(); this.state = WAITING; this.ready_timer = 0; this.idle = 0; this.winner = -1; cam.goal_timer = 0; cam.reaction_timer = 0; }
    start_match(force) {
      if (!force && this.players.filter(p => p.viewer).length < MIN_STARTERS) return;
      this.state = PLAY; this.score = [0, 0]; this.scorers = {}; this.half = 0; this.t = 0; this.timer = 0; this.winner = -1; this.craque = null; this.ready_timer = 0;
      this.kickoff(0); play_sound('whistle', 1);
    }
    kickoff(team) {
      for (const p of this.players) { p.reset_position(); p.touch_cd = p.stun = p.tackle_cd = p.protect = 0; p.hold = 0; p.force_shoot = false; }
      this.ball.reset();
      const cx = FR.centerx, cy = FR.centery;
      let cands = this.players.filter(p => p.team === team && (p.role === 'MID' || p.role === 'ATA'));
      if (!cands.length) cands = this.players.filter(p => p.team === team);
      if (cands.length) {
        const k = cands.reduce((a, b) => hypot(a.home_x - cx, a.home_y - cy) <= hypot(b.home_x - cx, b.home_y - cy) ? a : b);
        k.x = cx - ATTACK_DIR[team] * 3; k.y = cy; this.ball.give(k); k.decide_at = 25;
      }
      this.stall_ref = [this.ball.x, this.ball.y]; this.stall_t = 0;
    }
    clock_text() { const gs = Math.min(1, this.t / HALF_SECONDS) * 45 * 60 + this.half * 45 * 60; return `${String(Math.floor(gs / 60)).padStart(2, '0')}:${String(Math.floor(gs % 60)).padStart(2, '0')}`; }
    event(text) { this.event_text = text; this.event_t = 110; }
    end_half() {
      const b = this.ball; b.owner = null; b.receiver = null; b.vx = b.vy = b.vz = 0;
      for (const p of this.players) p.moving = false;
      play_sound('whistle', .9);
      if (this.half === 0) { this.state = HALFTIME; this.timer = HALFTIME_SECONDS * FPS; this.rotate_reserves(); }
      else {
        this.state = FULLTIME; this.timer = FULLTIME_SECONDS * FPS;
        const [a, bb] = this.score; this.winner = a === bb ? -1 : a > bb ? 0 : 1;
        const top = Object.values(this.scorers).sort((x, y) => y.goals - x.goals || x.name.toLowerCase().localeCompare(y.name.toLowerCase()));
        this.craque = top[0] || null;
        spawn_particles(FR.centerx, FR.centery, [WHITE, GOLD].concat(this.winner >= 0 ? [TEAM_COLORS[this.winner]] : []), 90, 3, 90, 45);
        play_sound('final', .9);
        window.dispatchEvent(new CustomEvent('vyron:futebol-final', { detail: { score: this.score.slice(), craque: this.craque } }));
      }
    }
    on_goal(gol) {
      this.score[gol]++; this.scorer_team = gol; this.state = GOAL; this.timer = GOAL_PAUSE;
      const b = this.ball, lt = b.last_touch; let who = '';
      if (lt && (lt.viewer || lt.auto) && lt.team === gol) {
        const sc = this.scorers[lt.key] || (this.scorers[lt.key] = { key: lt.key, name: lt.name, goals: 0, team: lt.team });
        sc.goals++; who = `${lt.name}  (gol nº ${sc.goals})`;
      }
      this.goal_info = [TEAM_NAMES[gol], who];
      b.owner = null; b.receiver = null; b.vx *= .3; b.vy *= .3; stat('goals');
      spawn_particles(b.x, b.y, [TEAM_COLORS[gol], WHITE, GOLD], 60, 3.5, 70, Math.max(2, b.z));
      play_sound('goal', 1); play_sound('cheer', 1); camera_on_goal(this);
    }
    toast(text, color) { this.toasts.push([text, color || WHITE, 300]); this.toasts = this.toasts.slice(-4); }
    toastSave(p) { if (p.viewer || p.auto) this.toast(`Defesaça de ${p.name}!`, TEAM_COLORS[p.team]); }
    find_reserve(key) { return this.reserves.find(r => r.key === key) || null; }
    find_anywhere(key) { return this.players.find(p => p.key === key) || this.find_reserve(key) || this.waiting_autos.find(a => a.key === key) || null; }
    add_auto_viewer(key, name) {
      if (this.seen_viewers.has(key)) return null;
      this.seen_viewers.add(key);
      const p = new Player(clean(name, 14), this.balanced_team(), 6, key, false, true); p.joined = this.tick;
      for (const t of [p.team, 1 - p.team]) { const i = this.find_slot(t, 'auto'); if (i != null) { this.seat(p, t, i); return p; } }
      this.waiting_autos.push(p); return p;
    }
    register(key, name, team_choice) {
      name = clean(name, 14);
      if (this.players.find(p => p.viewer && p.key === key) || this.find_reserve(key)) return [null, 'exists'];
      this.seen_viewers.add(key);
      let p = this.players.find(q => q.auto && q.key === key) || null; const on_field = !!p;
      if (!p) { p = this.waiting_autos.find(a => a.key === key) || null; if (p) this.waiting_autos.splice(this.waiting_autos.indexOf(p), 1); }
      if (p) {
        p.viewer = true; p.auto = false; p.joined = this.tick;
        if (on_field) {
          if ((team_choice === 0 || team_choice === 1) && p.team !== team_choice) {
            const i = this.find_slot(team_choice, 'official');
            if (i != null) { const ot = p.team; this.unseat(p); this.fill_bots(ot); this.seat(p, team_choice, i); this.toast(`${name} trocou para ${TEAM_NAMES[team_choice]}`, GOLD); return [p, 'field']; }
          }
          this.toast(`${name} virou jogador OFICIAL (${TEAM_SHORT[p.team]})!`, GOLD); play_sound('whistle', .4); return [p, 'field'];
        }
        return this.place_official(p, team_choice);
      }
      const n = new Player(name, 0, 6, key, true); n.joined = this.tick;
      return this.place_official(n, team_choice);
    }
    place_official(p, tc) {
      const teams = tc === 0 || tc === 1 ? [tc] : [this.balanced_team()];
      if (!(tc === 0 || tc === 1)) teams.push(1 - teams[0]);
      for (const t of teams) { const i = this.find_slot(t, 'official'); if (i != null) { this.seat(p, t, i); this.toast(`${p.name} entrou no ${TEAM_NAMES[t]} (JOGADOR)`, GOLD); play_sound('whistle', .3); return [p, 'field']; } }
      p.team = teams[0]; this.reserves.push(p); this.toast(`${p.name} foi para a RESERVA (${TEAM_SHORT[p.team]})`, GOLD); return [p, 'bench'];
    }
    rotate_reserves() {
      for (const team of [0, 1]) {
        const incoming = this.reserves.filter(r => r.team === team).slice(0, SUBS_PER_BREAK);
        const outs = this.players.filter(p => p.viewer && p.team === team).sort((a, b) => a.joined - b.joined);
        for (let k = 0; k < Math.min(incoming.length, outs.length); k++) {
          const r = incoming[k], o = outs[k], slot = o.slot;
          this.unseat(o); this.reserves.splice(this.reserves.indexOf(r), 1); this.seat(r, team, slot);
          r.joined = this.tick; o.joined = this.tick; o.moving = false; this.reserves.push(o);
          this.toast(`Substituição: ${r.name} entra, ${o.name} sai`, TEAM_COLORS[team]);
        }
      }
    }
    gift(p) {
      if (this.state !== PLAY || !this.players.includes(p)) return false;
      const b = this.ball; b.x = p.x + p.dir[0] * 4; b.y = p.y + p.dir[1] * 4; b.give(p); p.force_shoot = true;
      spawn_particles(b.x, b.y, [GOLD, WHITE], 24, 3, 30); play_sound('whistle', .4); return true;
    }
    restart_at(team, x, y, label, decide) {
      const cands = this.players.filter(p => p.team === team && p.role !== 'GK'); if (!cands.length) return;
      const tk = cands.reduce((a, b) => hypot(a.x - x, a.y - y) <= hypot(b.x - x, b.y - y) ? a : b);
      tk.x = x; tk.y = y; tk.touch_cd = tk.stun = 0;
      const b = this.ball; b.x = x; b.y = y; b.give(tk); tk.decide_at = decide || 30; tk.protect = 50;
      this.event(label); play_sound('whistle', .3);
    }
    throw_in(side) {
      const b = this.ball, last = b.last_touch, team = last ? 1 - last.team : (rand() < .5 ? 0 : 1);
      stat('throw_ins'); this.restart_at(team, Math.max(FR.left + 12, Math.min(b.x, FR.right - 12)), side === 0 ? FR.top + 2 : FR.bottom - 2, 'LATERAL', 28);
    }
    end_line_out(def_team) {
      const b = this.ball, last = b.last_touch;
      if (last && last.team === def_team) {
        stat('corners');
        this.restart_at(1 - def_team, def_team === 0 ? FR.left + 3 : FR.right - 3, b.y < FR.centery ? FR.top + 3 : FR.bottom - 3, 'ESCANTEIO', 40);
      } else { this.goal_kick(def_team); this.event('TIRO DE META'); }
    }
    goal_kick(team) {
      const gk = this.players.find(p => p.team === team && p.role === 'GK'); if (!gk) return;
      const b = this.ball; b.x = gk.x + gk.dir[0] * 4; b.y = gk.y + gk.dir[1] * 4; gk.touch_cd = gk.stun = 0; b.give(gk); stat('goal_kicks');
    }
    nearest_opponent(p) { let best = null, bd = 1e9; for (const o of this.players) { if (o.team === p.team) continue; const d = hypot(o.x - p.x, o.y - p.y); if (d < bd) { best = o; bd = d; } } return [best, bd]; }
    compute_roles() {
      const ball = this.ball, o = ball.owner; this.hunter = [null, null];
      for (const team of [0, 1]) {
        if (o && (o.team === team || o.role === 'GK')) continue;
        if (ball.receiver && ball.receiver.team === team) continue;
        const ref = o || ball; let best = null, bd = 1e9;
        for (const p of this.players) { if (p.team !== team || p.role === 'GK') continue; const d = hypot(ref.x - p.x, ref.y - p.y); if (d < bd) { best = p; bd = d; } }
        this.hunter[team] = best;
      }
      for (const team of [0, 1]) { const ref = o || ball.last_touch; this.modes[team] = !ref ? 'neutral' : ref.team === team ? 'attack' : 'defend'; }
    }
    handle_tackles() {
      const ball = this.ball, o = ball.owner;
      if (!o || o.role === 'GK' || o.protect > 0) return;
      for (const p of this.players) {
        if (p.team === o.team || p.role === 'GK' || p.tackle_cd > 0 || p.stun > 0) continue;
        if (hypot(p.x - o.x, p.y - o.y) > TACKLE_RANGE) continue;
        p.tackle_cd = 35;
        const chance = Math.max(.15, Math.min(.5, .32 * p.skill / (.6 + .4 * o.skill)));
        if (rand() < chance) {
          stat('tackles'); o.stun = 40; o.touch_cd = 40;
          if (rand() < .5) { ball.give(p); p.protect = 30; }
          else { const ang = uniform(0, TAU); ball.owner = null; ball.receiver = null; ball.last_touch = p; ball.vx = Math.cos(ang) * 1.8; ball.vy = Math.sin(ang) * 1.8; }
          spawn_particles(ball.x, ball.y, [[60, 130, 50], [230, 220, 150]], 8, 1.8, 16); play_sound('tackle', .8);
        }
        break;
      }
    }
    play_frame() {
      const ball = this.ball;
      this.compute_roles();
      for (const p of this.players.slice()) p.update(this);
      this.handle_tackles();
      const res = ball.update(this);
      this.t += 1 / FPS;
      if (++this.stall_t >= 420) {
        if (hypot(ball.x - this.stall_ref[0], ball.y - this.stall_ref[1]) < 30) {
          stat('stall_fix'); const o = ball.owner;
          if (o) { const d = ATTACK_DIR[o.team]; ball.launch(o, Math.max(FR.left + 6, Math.min(o.x + d * 130, FR.right - 6)), FR.centery + uniform(-40, 40), PASS_AVG * 1.4, null, 0, .5); }
          else if (this.players.length) { const pool = this.players.filter(q => q.role !== 'GK'); ball.give((pool.length ? pool : this.players).reduce((a, b) => hypot(a.x - ball.x, a.y - ball.y) <= hypot(b.x - ball.x, b.y - ball.y) ? a : b)); }
        }
        this.stall_ref = [ball.x, ball.y]; this.stall_t = 0;
      }
      if (res === 0 || res === 1) this.on_goal(res);
      else if (res === 10 || res === 11) this.end_line_out(res - 10);
      else if (res === 20 || res === 21) this.throw_in(res - 20);
      else if (this.t >= HALF_SECONDS) this.end_half();
    }
    update() {
      this.tick++;
      for (const p of this.players) if (p.bubble_t > 0) p.bubble_t--;
      update_particles();
      if (this.shake > 0) this.shake--;
      if (this.event_t > 0) this.event_t--;
      for (const t of this.toasts) t[2]--;
      this.toasts = this.toasts.filter(t => t[2] > 0);
      if (this.waiting_autos.length && this.tick % 20 === 0) {
        for (const p of this.waiting_autos.slice()) {
          const h = count(this, q => q.viewer || q.auto);
          for (const t of [0, 1].sort((a, b) => h[a] - h[b])) { const i = this.find_slot(t, 'auto'); if (i != null) { this.waiting_autos.splice(this.waiting_autos.indexOf(p), 1); this.seat(p, t, i); break; } }
        }
      }
      if (this.state === WAITING) {
        for (const p of this.players) { p.moving = false; p.hop = 0; }
        if (this.players.filter(p => p.viewer).length >= MIN_STARTERS) { if (++this.ready_timer >= WAIT_SECONDS_AFTER_READY * FPS) this.start_match(); }
        else {
          this.ready_timer = 0;
          // ninguém escreveu jogar: depois de um tempo a partida começa com os bots (o convite continua na tela)
          const wait = Number(G.cfg.botStart); if (G.cfg.botStart !== false && ++this.idle >= (Number.isFinite(wait) && wait > 0 ? wait : 15) * FPS) this.start_match(true);
        }
        return;
      }
      if (this.state === PLAY) { this.play_frame(); return; }
      this.timer--;
      if (this.state === GOAL) {
        this.ball.drift();
        for (const p of this.players) { p.moving = false; p.hop = p.team === this.scorer_team ? Math.abs(Math.sin(this.tick * .25 + p.step)) * 5 : 0; }
        if (this.timer % 6 === 0) spawn_particles(randint(FR.left, FR.right), FR.top, [TEAM_COLORS[this.scorer_team], WHITE, GOLD], 6, 1.5, 60, 40);
        if (this.timer <= 0) { this.state = PLAY; this.kickoff(1 - this.scorer_team); }
      } else {
        for (const p of this.players) p.hop = this.state === FULLTIME && p.team === this.winner ? Math.abs(Math.sin(this.tick * .25 + p.step)) * 5 : 0;
        if (this.timer <= 0) { if (this.state === HALFTIME) { this.half = 1; this.t = 0; this.state = PLAY; this.kickoff(1); } else this.new_match(); }
      }
    }
  }

  // ── desenho ──
  function mark_of(m, p) { return m.ball.owner === p ? 'owner' : m.ball.receiver === p ? 'receiver' : null; }
  function draw_world(m, c) {
    ctx.fillStyle = sky(); ctx.fillRect(0, 0, W, H);
    draw_towers(c); draw_stands(c); draw_crowd(c, m); draw_ground(c); draw_pitch(c);
    for (const side of [0, 1]) draw_goal_net(c, side);
    const ball = m.ball;
    for (const p of m.players) p.draw_shadow(c);
    ball.draw_shadow(c);
    const items = m.players.map(p => [c.depth(p.x, p.y), 0, p]); items.push([c.depth(ball.x, ball.y) - 2, 1, ball]);
    items.sort((a, b) => b[0] - a[0]);
    for (const [, kind, obj] of items) kind === 0 ? obj.draw(c, mark_of(m, obj)) : obj.draw(c);
    for (const side of [0, 1]) draw_goal_frame(c, side);
    draw_particles(c);
    ctx.drawImage(vignette(), 0, 0, W, H);
    for (const [, kind, obj] of items) if (kind === 0) obj.draw_overlay(c, mark_of(m, obj));
  }
  function draw_command_banner(m) {
    const t = m.tick, pulse = 1 + .04 * Math.sin(t * .15), col = Math.floor(t / 40) % 2 === 0 ? GOLD : WHITE;
    const txt = 'DIGITE  JOGAR FLA  ou  JOGAR PAL  PARA ENTRAR!';
    ctx.font = font(26 * pulse, 1); const tw = ctx.measureText(txt).width, th = 30 * pulse;
    const rw = tw + 40, rh = th + 14, rx = W / 2 - rw / 2, ry = H - 52 - rh;
    pill(rx, ry, rw, rh, [0, 0, 0], .86, 18);
    ctx.beginPath(); ctx.roundRect(rx, ry, rw, rh, 18); ctx.lineWidth = 4; ctx.strokeStyle = rgb(GOLD, (160 + 95 * (.5 + .5 * Math.sin(t * .2))) / 255); ctx.stroke();
    ctx.textAlign = 'left'; ctx.textBaseline = 'top'; ctx.fillStyle = '#000'; ctx.fillText(txt, rx + 23, ry + 10); ctx.fillStyle = rgb(col); ctx.fillText(txt, rx + 20, ry + 7);
    if (Math.floor(t / 20) % 2 === 0) { const ax = W / 2, ay = ry + rh + 4; ctx.beginPath(); ctx.moveTo(ax - 10, ay); ctx.lineTo(ax + 10, ay); ctx.lineTo(ax, ay + 12); ctx.closePath(); ctx.fillStyle = rgb(GOLD); ctx.fill(); }
  }
  function draw_waiting_screen(m) {
    ctx.fillStyle = 'rgba(0,0,0,.67)'; ctx.fillRect(0, 0, W, H);
    const cy = H / 2 - 60, pulse = 1 + .05 * Math.sin(m.tick * .15);
    draw_text('banner', 'AGUARDANDO JOGAR', W / 2, cy, GOLD, true, true, pulse * Math.min(1, (W - 40) / 780));
    const humans = count(m, p => p.viewer || p.auto), officials = count(m, p => p.viewer), y = cy + 130;
    const rw = Math.min(480, W - 40), rx = W / 2 - rw / 2;
    pill(rx, y - 35, rw, 70, [0, 0, 0], .78, 14);
    draw_text('score', TEAM_SHORT[0], rx + 30, y - 27, TEAM_COLORS[0], false, false);
    draw_text('hud_b', `${humans[0]} na live (${officials[0]} pro)`, rx + 30, y + 5, WHITE, false, false);
    draw_text('score', 'x', W / 2, y - 20, [150, 150, 150], true, false);
    const pw = textW('score', TEAM_SHORT[1]); draw_text('score', TEAM_SHORT[1], rx + rw - pw - 30, y - 27, TEAM_COLORS[1], false, false);
    const t2 = `${humans[1]} na live (${officials[1]} pro)`, t2w = textW('hud_b', t2); draw_text('hud_b', t2, rx + rw - t2w - 30, y + 5, WHITE, false, false);
    const by = y + 46; pill(rx, by, rw, 18, [30, 30, 40], .86, 9);
    let msg = 'O jogo começa quando alguém digitar JOGAR!', col = WHITE;
    if (m.ready_timer > 0) {
      const frac = m.ready_timer / (WAIT_SECONDS_AFTER_READY * FPS);
      pill(rx + 2, by + 2, Math.max(10, (rw - 4) * frac), 14, GOLD, 1, 7);
      msg = `PRONTO! COMEÇANDO EM ${Math.max(1, WAIT_SECONDS_AFTER_READY - Math.floor(m.ready_timer / FPS))}s`; col = GOLD;
    }
    draw_text('hud_b', msg, W / 2, by + 32, col, true, false);
    [['Digite  JOGAR FLA  para Flamengo', TEAM_COLORS[0], 'hud_b'], ['Digite  JOGAR PAL  para Palmeiras', TEAM_COLORS[1], 'hud_b'],
      ['(quem só comentar entra em campo como espectador)', [200, 200, 200], 'hud']].forEach(([t, c, f], i) => draw_text(f, t, W / 2, by + 68 + i * 26, c, true, false));
  }
  function draw_ranking(scorers) {
    const top = Object.values(scorers).sort((a, b) => b.goals - a.goals || a.name.toLowerCase().localeCompare(b.name.toLowerCase())).slice(0, 5);
    const row_h = 34, w = 250, h = 40 + Math.max(1, top.length) * row_h, px = W - w - 12, py = 48;
    pill(px, py, w, h, [10, 10, 20], .78, 14);
    draw_text('hud_b', 'ARTILHEIROS', px + w / 2, py + 8, GOLD, true);
    if (!top.length) { draw_text('hud', 'ninguém ainda...', px + 16, py + 44, [180, 180, 180]); return; }
    top.forEach((s, i) => {
      const yy = py + 42 + i * row_h;
      ctx.beginPath(); ctx.arc(px + 18, yy + 10, 10, 0, TAU); ctx.fillStyle = rgb(TEAM_COLORS[s.team]); ctx.fill();
      draw_text('hud_b', String(i + 1), px + 13, yy + 1, WHITE);
      draw_text('hud', clean(s.name, 14), px + 36, yy + 2, WHITE);
      draw_text('hud_b', String(s.goals), px + w - 22, yy + 2, GOLD, true);
    });
  }
  function draw_hud(m) {
    pill(0, 0, W, 38, [6, 6, 14], .78, 0);
    draw_text('score', TEAM_SHORT[0], 16, 0, TEAM_COLORS[0]);
    const tw0 = textW('score', TEAM_SHORT[0]), tw1 = textW('score', TEAM_SHORT[1]);
    draw_text('score', String(m.score[0]), 16 + tw0 + 36, 0, WHITE, true);
    draw_text('score', String(m.score[1]), W - 16 - tw1 - 36, 0, WHITE, true);
    draw_text('score', TEAM_SHORT[1], W - 16 - textW('score', TEAM_SHORT[1]), 0, TEAM_COLORS[1]);
    draw_text('hud_b', m.clock_text(), W / 2, 2, GOLD, true);
    draw_text('hud', `${m.half + 1}º TEMPO`, W / 2, 22, WHITE, true);
    if (m.event_t > 0 && m.event_text) {
      ctx.font = font(26, 1); const tw = ctx.measureText(m.event_text).width;
      pill(W / 2 - (tw + 30) / 2, 46, tw + 30, 42, [0, 0, 0], .78, 10);
      draw_text('banner_small', m.event_text, W / 2, 52, GOLD, true, false);
    }
    draw_ranking(m.scorers);
    [...m.toasts].reverse().forEach(([txt, col, life], i) => {
      ctx.font = font(20, 1); const tw = ctx.measureText(txt).width, rh = 34, by = H - 12 - (ROT ? 120 : 0) - i * (rh + 4) - rh;
      pill(12, by, tw + 20, rh, [0, 0, 0], Math.min(255, life * 3) / 255 * .8, 10);
      ctx.globalAlpha = Math.min(1, life / 40); draw_text('hud_b', txt, 22, by + 6, col, false, false); ctx.globalAlpha = 1;
    });
    if (m.state === PLAY) draw_command_banner(m);
  }
  function draw_goal_overlay(m) {
    if (m.state !== GOAL) return;
    const [team_name, who] = m.goal_info, cy = H / 2, pulse = 1 + .06 * Math.sin(m.tick * .4);
    draw_text('goal', 'G O L !', W / 2, cy - 90, GOLD, true, true, pulse);
    const sc = Math.min(1, (W - 40) / 760);
    if (who) draw_text('banner', who, W / 2, cy + 20, WHITE, true, true, sc * .8);
    draw_text('banner', team_name, W / 2, cy + 90, TEAM_COLORS[m.scorer_team], true, true, sc);
  }
  function draw_fulltime_overlay(m) {
    if (m.state !== FULLTIME) return;
    ctx.fillStyle = 'rgba(0,0,0,.67)'; ctx.fillRect(0, 0, W, H);
    const cy = H / 2 - 100, sc = Math.min(1, (W - 40) / 820);
    draw_text('banner', 'FIM DE JOGO', W / 2, cy, GOLD, true, true, sc);
    draw_text('banner', m.winner < 0 ? 'EMPATE!' : `${TEAM_NAMES[m.winner]} VENCE!`, W / 2, cy + 70, m.winner < 0 ? WHITE : TEAM_COLORS[m.winner], true, true, sc);
    draw_text('score', `${m.score[0]}  x  ${m.score[1]}`, W / 2, cy + 150, WHITE, true);
    if (m.craque) draw_text('hud_b', `Artilheiro: ${clean(m.craque.name, 16)} (${m.craque.goals} gols)`, W / 2, cy + 240, GOLD, true);
    draw_text('hud', 'nova partida em instantes...', W / 2, cy + 300, [200, 200, 200], true);
  }

  // ── principal ──
  layout(); build_scene(); cam.reset();
  let m = new Match();
  const inStudio = new URLSearchParams(location.search).has('w');
  if (!inStudio) { m.register('__demo_fla', 'FLA-Bot', 0); m.register('__demo_pal', 'PAL-Bot', 1); }
  function applyCfg(c, before) {
    const half = Number(c.roundSeconds) ? Math.max(60, Math.min(600, Math.round(c.roundSeconds / 2))) : 120;
    HALF_SECONDS = half;
    if (!before || (before.vertical !== false) !== (c.vertical !== false)) { layout(); cam.reset(); }
    ambient();
  }
  applyCfg(G.cfg, null);
  /** chat/presente/seguir vindos do Estúdio. true = o jogo usou (a voz não lê). */
  function event(e) {
    const name = G.cleanName(e.name, 24); if (!name) return false;
    const key = (e.key || name).toLowerCase(), safe = e.safe !== false;
    if (e.kind === 'chat') {
      const text = String(e.text || '').slice(0, 200);
      if (wants_to_play(text)) { const [p] = m.register(key, name, parse_team_choice(text)); if (p && safe) p.say(text); return true; }
      const p = m.find_anywhere(key);
      if (p) { if (safe) p.say(text); } else m.add_auto_viewer(key, name);
      return false;
    }
    if (e.kind === 'gift') {
      if (G.cfg.gifts === false) return false;
      let p = m.find_anywhere(key);
      if (!p) { m.register(key, name, null); p = m.find_anywhere(key); }
      if (p && m.players.includes(p)) { if (m.gift(p)) p.say('presente!'); }
      return true;
    }
    if (e.kind === 'follow') { if (!m.find_anywhere(key)) m.add_auto_viewer(key, name); const p = m.find_anywhere(key); if (p) p.say('seguiu!'); return true; }
    return false;
  }
  window.addEventListener('keydown', e => {
    const k = e.key.toLowerCase();
    if (k === 'c') cam.mode = cam.mode === CAM_BROADCAST ? CAM_FIXED : CAM_BROADCAST;
    else if (k === '1') m.register('__test_fla', 'TesteFLA', 0);
    else if (k === '2') m.register('__test_pal', 'TestePAL', 1);
    else if (k === '3') m.add_auto_viewer(`__esp_${randint(0, 99999)}`, 'Espectador');
    else if (k === 'g' && m.ball.owner) m.gift(m.ball.owner);
  });
  const FAKE = ['Ana', 'Leo', 'Bia', 'Caio', 'Duda', 'Rafa', 'Juju', 'Pedro', 'Malu', 'Gui', 'Lari', 'Tiago', 'Nina', 'Davi', 'Isa', 'Enzo'];
  let demoN = 0, acc = 0;
  G.run({
    frame(dt) {
      acc = Math.min(acc + dt, 4 / FPS);
      while (acc >= 1 / FPS) { acc -= 1 / FPS; m.update(); cam.update(m); }
      cam.prepare(m.shake);
      ctx.setTransform(PS, 0, 0, PS, 0, 0);
      draw_world(m, cam);
      if (m.state === WAITING) draw_waiting_screen(m);
      else { draw_hud(m); draw_goal_overlay(m); draw_fulltime_overlay(m); }
    },
    event,
    onConfig: applyCfg,
    demo(n) {
      const c = Math.max(1, Math.min(22, Number(n) || 5));
      for (let i = 0; i < c; i++) setTimeout(() => {
        const nm = FAKE[demoN % FAKE.length] + (demoN >= FAKE.length ? ' ' + Math.floor(demoN / FAKE.length) : ''); demoN++;
        event({ kind: 'chat', name: nm, text: ['jogar', 'jogar fla', 'jogar pal', 'oi', 'bora time'][i % 5] });
      }, i * 700);
      return c;
    },
    nextRound() { if (m.state === PLAY || m.state === GOAL) { m.half = 1; m.t = HALF_SECONDS; if (m.state === GOAL) m.state = PLAY; m.end_half(); } else if (m.state === WAITING) m.start_match(true); },
    resetSeason() { m.scorers = {}; },
    statusText() {
      const st = { waiting: 'esperando alguém escrever jogar', play: 'em jogo', goal: 'GOL!', halftime: 'intervalo', fulltime: 'fim de jogo' }[m.state];
      return `Futebol 3D · ${TEAM_SHORT[0]} ${m.score[0]} x ${m.score[1]} ${TEAM_SHORT[1]} · ${m.clock_text()} · ${st} · ${m.players.filter(p => p.viewer || p.auto).length} da live em campo`;
    },
    status() {
      return { game: 'futebol', phase: m.state === PLAY || m.state === GOAL ? 'playing' : m.state === WAITING ? 'waiting' : 'stream-result', state: m.state, score: m.score.slice(), half: m.half,
        vertical: ROT, W, H, characters: m.players.map(p => ({ name: p.name, key: p.key, team: p.team, viewer: p.viewer, auto: p.auto, bot: p.is_bot, slot: p.slot })), reserves: m.reserves.map(r => r.name) };
    },
    state() { return { toasts: m.toasts.map(t => t[0]), stats: Object.assign({}, STATS) }; }
  });
})();
