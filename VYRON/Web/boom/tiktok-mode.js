/* VYRON BOOM — edição TikTok (para o VYRON Estúdio).
 * Quem escreve "jogar" no chat da live vira um personagem com o próprio nome e joga sozinho (a IA dos bots) num mapa
 * gigante. Quando alguém novo entra, a câmera dá zoom onde a pessoa nasceu, mostra o nome e volta para o mapa inteiro.
 * Este arquivo cuida do chat, da câmera, dos nomes, do placar e dos anúncios; as regras ficam em game.js (tiktok).
 * Entradas: window.BoomTikTok.event({kind:'chat'|'gift'|'follow', name, text, gift, count, diamonds}).
 * Nada aqui pede presente: presente e seguir só dão um bônus ao personagem de quem mandou.
 */
(() => {
  'use strict';
  const DEFAULTS = Object.freeze({
    vertical: true, size: 'giant', roundSeconds: 300, bots: 6, maxPlayers: 40, respawnSeconds: 4, autoRespawn: false,
    resultSeconds: 12, chaos: true, intro: true, spotlight: true, commands: true, gifts: true, follows: true,
    keepPlayers: true, season: true, hud: true, sound: true, music: false, words: 'jogar, play, entrar, bora'
  });
  const CFG_KEY = 'vyron-boom-tiktok-cfg', SEASON_KEY = 'vyron-boom-tiktok-season';
  const clamp = (v, a, b, d) => { const n = Number(v); return Number.isFinite(n) ? Math.max(a, Math.min(b, n)) : d; };
  const fold = s => String(s || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
  const now = () => performance.now() / 1000;
  function sanitize(o) {
    const c = Object.assign({}, DEFAULTS, o || {});
    const out = {};
    for (const k of Object.keys(DEFAULTS)) out[k] = typeof DEFAULTS[k] === 'boolean' ? c[k] !== false && c[k] !== 'false' && c[k] !== '0' && c[k] !== 0 : c[k];
    out.size = c.size === 'mega' ? 'mega' : c.size === 'compact' ? 'compact' : 'giant';   // v7.53: compact = mapa pequeno
    out.roundSeconds = Math.round(clamp(c.roundSeconds, 60, 1800, 300));
    out.bots = Math.round(clamp(c.bots, 0, 12, 6));
    out.maxPlayers = Math.round(clamp(c.maxPlayers, 2, 80, 40));
    out.respawnSeconds = Math.round(clamp(c.respawnSeconds, 0, 60, 4));
    out.resultSeconds = Math.round(clamp(c.resultSeconds, 4, 30, 12));
    out.words = String(c.words || DEFAULTS.words).slice(0, 200);
    return out;
  }
  function loadCfg() {
    let saved = {};
    try { saved = JSON.parse(localStorage.getItem(CFG_KEY) || '{}') || {}; } catch (_) { saved = {}; }
    const q = new URLSearchParams(location.search), url = {};
    if (q.has('v')) url.vertical = q.get('v') !== '0';
    if (q.has('size')) url.size = q.get('size');
    if (q.has('round')) url.roundSeconds = q.get('round');
    if (q.has('bots')) url.bots = q.get('bots');
    return sanitize(Object.assign({}, saved, url));
  }
  let cfg = loadCfg();
  const game = () => window.BoomArenaGame?.tiktok || null;
  const status = () => { try { return game()?.status() || null; } catch (_) { return null; } };
  function joinWords() { return cfg.words.split(/[,;\n]+/).map(w => fold(w).trim()).filter(w => w.length > 0 && w.length <= 20); }
  function cleanName(n) {
    const s = String(n || '').replace(/[\u0000-\u001f\u007f‪-‮⁦-⁩]/g, '').replace(/\s+/g, ' ').trim().slice(0, 24);
    return s || null;
  }
  const keyOf = n => String(n || '').normalize('NFC').trim().toLowerCase().slice(0, 40);

  // ── ranking do dia (fica neste PC) ──
  function today() { const d = new Date(); return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0'); }
  function loadSeason() {
    try { const s = JSON.parse(localStorage.getItem(SEASON_KEY) || 'null'); if (s && s.day === today() && s.players && typeof s.players === 'object') return s; } catch (_) {}
    return { day: today(), players: {} };
  }
  let season = loadSeason();
  function saveSeason() { try { localStorage.setItem(SEASON_KEY, JSON.stringify(season)); } catch (_) {} }
  function seasonOf(name) {
    if (season.day !== today()) season = { day: today(), players: {} };
    const k = keyOf(name); if (!k) return null;
    const p = season.players[k] || (season.players[k] = { name, kills: 0, wins: 0, rounds: 0 });
    p.name = name;
    const keys = Object.keys(season.players);
    if (keys.length > 500) { keys.sort((a, b) => (season.players[a].kills + season.players[a].wins * 5) - (season.players[b].kills + season.players[b].wins * 5)); for (const x of keys.slice(0, 100)) delete season.players[x]; }
    return p;
  }
  function seasonTop(n) { return Object.values(season.players).sort((a, b) => b.wins * 5 + b.kills - (a.wins * 5 + a.kills)).slice(0, n); }

  // ── estado da apresentação ──
  const S = {
    intros: [], intro: null, spot: null, spotNext: now() + 20, focus: null, feed: [], banners: [], known: new Set(),
    revenge: new Map(), streak: new Map(), firstBlood: false, milestones: new Set(), pending: new Map(), lastFullMsg: 0,
    result: null, resultAt: 0, round: 0, mapLabel: '', roundAt: 0, tipAt: 0
  };
  function feed(text, color) { S.feed.push({ text, color: color || '#ffffff', at: now() }); if (S.feed.length > 6) S.feed.shift(); }
  function banner(text, sub, ms, color) { S.banners.push({ text, sub: sub || '', until: now() + (ms || 2600) / 1000, at: now(), color: color || '#ffd75e' }); if (S.banners.length > 4) S.banners.shift(); }
  function queueIntro(id, name, kind) {
    if (!cfg.intro) return;
    if (S.intros.some(i => i.id === id) || S.intro?.id === id) return;
    S.intros.push({ id, name, kind: kind || 'new' });
  }
  function milestone(n) {
    for (const m of [5, 10, 20, 30, 50, 75]) if (n >= m && !S.milestones.has(m)) { S.milestones.add(m); banner(`🎉 ${m} JOGADORES NA ARENA!`, 'Escreva jogar no chat e entre também', 3000, '#7dffcf'); }
  }

  // ── chat ──
  function isJoin(t) {
    const words = joinWords();
    const clean = t.replace(/[!\/#.?¿¡]+/g, ' ').replace(/\s+/g, ' ').trim();
    if (!clean) return false;
    if (words.includes(clean)) return true;
    return clean.split(' ').length <= 4 && words.some(w => w.length >= 4 && (' ' + clean + ' ').includes(' ' + w + ' '));
  }
  const DIRS = { cima: 'up', sobe: 'up', subir: 'up', up: 'up', w: 'up', '⬆': 'up', '⬆️': 'up', baixo: 'down', desce: 'down', descer: 'down', down: 'down', s: 'down', '⬇': 'down', '⬇️': 'down',
    esquerda: 'left', esq: 'left', left: 'left', a: 'left', '⬅': 'left', '⬅️': 'left', direita: 'right', dir: 'right', right: 'right', d: 'right', '➡': 'right', '➡️': 'right' };
  function command(name, t) {
    const g = game(); if (!g) return false;
    const clean = t.replace(/^[!\/]\s*/, '').trim(), parts = clean.split(/\s+/), w = parts[0] || '';
    if (['b', 'bomba', 'bomb', 'boom', '💣', 'explode'].includes(w)) return g.order(name, 'bomb') !== false;
    if (DIRS[w] && parts.length <= 2) return g.order(name, DIRS[w]) !== false;
    if (['cacar', 'caca', 'atacar', 'ataca', 'ataque', 'hunt', 'pega'].includes(w)) {
      const r = g.order(name, 'hunt', parts.slice(1).join(' ').replace(/^@/, ''));
      if (typeof r === 'string') feed(`🎯 ${name} está caçando ${r}`, '#ff9e7a');
      return r !== false;
    }
    if (['vinganca', 'revanche'].includes(w)) { const k = S.revenge.get(keyOf(name)); if (k) { g.order(name, 'hunt', k); feed(`⚔️ ${name} quer vingança contra ${k}!`, '#ff7a7a'); return true; } return false; }
    if (['onde', 'cade', 'cadeeu', 'eu?', 'ondeeu'].includes(w.replace(/\?$/, '')) || clean === 'cade eu' || clean === 'onde estou') {
      const me = status()?.characters.find(c => c.key === keyOf(name) && c.alive);
      if (me) { S.focus = { id: me.id, until: now() + 2.8, name }; return true; }
    }
    return false;
  }
  function join(name, opts) {
    const g = game(); if (!g) return false;
    const r = g.join(name, opts || {}), k = keyOf(name);
    if (r.status === 'joined') {
      const first = !S.known.has(k); S.known.add(k);
      feed(`🎮 ${name} entrou na arena`, '#7dffcf');
      if (first) queueIntro(r.id, name, 'new');
      if (cfg.season) { const p = seasonOf(name); if (p) { p.rounds++; saveSeason(); } }
      milestone((status()?.characters || []).filter(c => c.key && c.alive).length);
    } else if (r.status === 'revived') {
      feed(`🔄 ${name} voltou para a briga`, '#a6d8ff');
      const enemy = S.revenge.get(k);
      if (enemy && cfg.commands) { const t = g.order(name, 'hunt', enemy); if (typeof t === 'string') { banner(`⚔️ ${name} QUER VINGANÇA`, `contra ${t}`, 2400, '#ff8a7a'); } }
      if (S.intros.length < 3) queueIntro(r.id, name, 'back');
    } else if (r.status === 'full') {
      if (now() - S.lastFullMsg > 20) { S.lastFullMsg = now(); banner('ARENA CHEIA', `Máximo de ${r.max} jogadores — espere alguém cair`, 2600, '#ffb36b'); }
    } else if (r.status === 'wait') {
      S.pending.set(k, name);
    }
    return true;
  }
  /** Comentário, presente ou seguidor vindo do Estúdio. true = foi usado pelo jogo (a voz não precisa ler). */
  function event(ev) {
    if (!ev || typeof ev !== 'object') return false;
    const name = cleanName(ev.name); if (!name) return false;
    const kind = String(ev.kind || '');
    if (kind === 'chat') {
      const t = fold(ev.text).trim().slice(0, 120); if (!t) return false;
      if (isJoin(t)) return join(name);
      if (cfg.commands && command(name, t)) return true;
      return false;
    }
    const g = game(); if (!g) return false;
    if (kind === 'gift' && cfg.gifts) {
      const r = g.perk(name, 'star');
      if (r) { g.autoBack(name, 90); S.known.add(keyOf(name)); banner(`🎁 ${name}`, 'ganhou escudo + fogo + bomba extra', 2800, '#ffd75e'); S.intros.unshift({ id: r.id, name, kind: 'gift' }); }
      return !!r;
    }
    if (kind === 'follow' && cfg.follows) {
      const r = g.perk(name, 'shield');
      if (r) { g.autoBack(name, 9999); S.known.add(keyOf(name)); feed(`⭐ ${name} seguiu: escudo e volta sozinho nesta rodada`, '#ffe28a'); queueIntro(r.id, name, 'follow'); }
      return !!r;
    }
    return false;
  }

  // ── acontecimentos do jogo ──
  window.addEventListener('vyron:tiktok-death', e => {
    const d = e.detail || {};
    if (d.killer && !d.self) {
      feed(`💥 ${d.killer.name} eliminou ${d.name}`, d.killer.key ? '#ffd27a' : '#d9dde8');
      if (d.key) S.revenge.set(d.key, d.killer.name);
      const st = (S.streak.get(d.killer.id) || 0) + 1; S.streak.set(d.killer.id, st);
      if (!S.firstBlood) { S.firstBlood = true; banner('🩸 PRIMEIRO ELIMINADO!', `${d.killer.name} abriu o placar`, 2400, '#ff7a7a'); }
      if (st === 3) { banner(`🔥 ${d.killer.name}`, '3 seguidas — está imparável!', 2600, '#ffae5e'); S.spot = { id: d.killer.id, until: now() + 3.2 }; }
      if (st === 5) { banner(`👑 ${d.killer.name}`, '5 seguidas — LENDÁRIO!', 3000, '#ffd75e'); S.spot = { id: d.killer.id, until: now() + 3.5 }; }
      if (st >= 7 && st % 2 === 1) banner(`☄️ ${d.killer.name}`, `${st} seguidas — alguém para essa pessoa!`, 2600, '#ff8ad8');
      if (cfg.season && d.killer.key) { const p = seasonOf(d.killer.name); if (p) { p.kills++; saveSeason(); } }
    } else feed(`💥 ${d.name} caiu sozinho`, '#c9cfdc');
    S.streak.delete(d.id);
    if (d.key && !cfg.autoRespawn) feed(`↩ ${d.name}: escreva jogar para voltar`, '#9fb4c9');
  });
  window.addEventListener('vyron:tiktok-back', e => { const d = e.detail || {}; feed(`🔄 ${d.name} voltou sozinho`, '#a6d8ff'); });
  window.addEventListener('vyron:tiktok-round', e => {
    const d = e.detail || {};
    S.round = d.round; S.mapLabel = d.label || ''; S.roundAt = now(); S.result = null; S.streak.clear(); S.firstBlood = false; S.milestones.clear();
    S.intros = []; S.intro = null; S.spot = null; S.spotNext = now() + 22; S.revenge.clear();
    banner(`🗺️ RODADA ${d.round}`, `${d.label || ''} · escreva jogar no chat`, 3200, '#7dd8ff');
    // quem jogou a rodada passada volta sozinho (sem zoom); quem pediu durante o placar entra com zoom
    setTimeout(() => {
      const prev = cfg.keepPlayers ? (S.lastPlayers || []) : [];
      for (const p of prev) { const r = game()?.join(p.name, { key: p.key }); if (r?.status === 'joined') S.known.add(p.key); }
      for (const [, n] of S.pending) join(n);
      S.pending.clear();
    }, 600);
  });
  window.addEventListener('vyron:tiktok-result', e => {
    const d = e.detail || {}; S.result = d; S.resultAt = now(); S.lastPlayers = (d.players || []).filter(p => p.key).map(p => ({ name: p.name, key: p.key }));
    if (cfg.season && d.top?.[0] && !d.top[0].bot && d.top[0].kills > 0) { const p = seasonOf(d.top[0].name); if (p) { p.wins++; saveSeason(); } }
  });

  // ── câmera ──
  function charById(st, id) { return st?.characters.find(c => c.id === id) || null; }
  function view(o) {
    const st = status(); if (!st) return { zoom: 1 };
    const T = o.T, t = now();
    const at = (c, zoom, speed) => ({ zoom, x: (c.x + .5) * T, y: (c.y + .5) * T, speed: speed || 3 });
    if (st.phase === 'stream-result') {
      const champ = st.result?.top?.[0] && charById(st, st.result.top[0].id);
      return champ && t - S.resultAt < 3.5 ? at(champ, 2.2, 2.2) : { zoom: 1, speed: 2 };
    }
    if (S.intro && t >= S.intro.until) S.intro = null;
    if (!S.intro && S.intros.length) {
      while (S.intros.length) {
        const next = S.intros.shift(), c = charById(st, next.id);
        if (c && c.alive) { const quick = S.intros.length >= 3; S.intro = Object.assign(next, { at: t, until: t + (quick ? 1.5 : 2.8) }); break; }
      }
    }
    if (S.intro) {
      const c = charById(st, S.intro.id);
      if (c && c.alive) return at(c, Math.min(3.4, Math.max(2.2, st.cols / 11)), 3.6);
      S.intro = null;
    }
    if (S.focus) { const c = charById(st, S.focus.id); if (c && c.alive && t < S.focus.until) return at(c, 2.6, 3.4); S.focus = null; }
    if (cfg.spotlight) {
      if (S.spot) { const c = charById(st, S.spot.id); if (c && c.alive && t < S.spot.until) return at(c, 2.3, 2.6); S.spot = null; S.spotNext = t + 18 + Math.random() * 8; }
      else if (t >= S.spotNext && st.phase === 'playing') {
        const alive = st.characters.filter(c => c.alive);
        const humans = alive.filter(c => c.key);
        const pick = (humans.length ? humans : alive).slice().sort((a, b) => b.kills - a.kills)[Math.random() < .6 ? 0 : Math.floor(Math.random() * Math.min(4, (humans.length || alive.length)))];
        if (pick) S.spot = { id: pick.id, until: t + 3.4 }; else S.spotNext = t + 10;
      }
    }
    return { zoom: 1, speed: 2.4 };
  }

  // ── desenho (por cima do jogo) ──
  function rr(ctx, x, y, w, h, r) { ctx.beginPath(); ctx.roundRect(x, y, w, h, r); }
  function pill(ctx, text, x, y, size, bg, fg, align, weight) {
    ctx.font = `${weight || 800} ${size}px system-ui, "Segoe UI", "Segoe UI Emoji", sans-serif`;
    const w = ctx.measureText(text).width + size * 1.1, h = size * 1.6;
    const left = align === 'left' ? x : align === 'right' ? x - w : x - w / 2;
    ctx.fillStyle = bg; rr(ctx, left, y - h / 2, w, h, h / 2); ctx.fill();
    ctx.fillStyle = fg; ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.fillText(text, left + w / 2, y + size * .04);
    return w;
  }
  function fit(ctx, text, max) { if (ctx.measureText(text).width <= max) return text; let s = text; while (s.length > 1 && ctx.measureText(s + '…').width > max) s = s.slice(0, -1); return s + '…'; }
  const clock = s => Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0');
  function draw(ctx, o) {
    const st = status(); if (!st || !cfg.hud) return;
    const { W, H } = o, u = Math.min(W, H) / 100, t = now(), vert = H > W;
    const ranked = st.characters.slice().sort((a, b) => b.kills - a.kills || Number(b.alive) - Number(a.alive));
    const leader = ranked[0] && ranked[0].kills > 0 ? ranked[0] : null;
    ctx.save();
    // nomes em cima dos personagens (tamanho fixo na tela)
    const zoomed = o.camera.zoom > 1.4, ns = u * (zoomed ? 2.7 : 2.05);
    for (const c of st.characters) {
      if (!c.alive) continue;
      const [sx, sy] = o.toScreen(c.x, c.y);
      if (sx < -50 || sy < -50 || sx > W + 50 || sy > H + 50) continue;
      const lift = o.T * o.camera.zoom * .78;
      const label = (leader && c.id === leader.id ? '👑 ' : '') + (c.shield ? '🛡 ' : '') + c.name;
      if (c.bot) { ctx.globalAlpha = .7; pill(ctx, label, sx, sy - lift, ns * .82, 'rgba(20,28,40,.62)', '#cfd6e2', 'center', 700); ctx.globalAlpha = 1; }
      else pill(ctx, label, sx, sy - lift, ns, leader && c.id === leader.id ? 'rgba(120,80,0,.88)' : 'rgba(12,40,36,.86)', leader && c.id === leader.id ? '#ffe69a' : '#9dffd9');
    }
    // zoom de quem entrou: nome grande
    if (S.intro) {
      const c = charById(st, S.intro.id);
      if (c && c.alive) {
        const [sx, sy] = o.toScreen(c.x, c.y), k = Math.min(1, (t - S.intro.at) / .35);
        const title = S.intro.kind === 'gift' ? '🎁 SUPERPODER' : S.intro.kind === 'follow' ? '⭐ SEGUIU E ENTROU' : S.intro.kind === 'back' ? '🔄 VOLTOU' : '🎮 ENTROU NA ARENA';
        ctx.globalAlpha = k;
        const ring = o.T * o.camera.zoom * (.9 + .15 * Math.sin(t * 6));
        ctx.strokeStyle = '#7dffcf'; ctx.lineWidth = u * .5; ctx.beginPath(); ctx.arc(sx, sy, ring, 0, Math.PI * 2); ctx.stroke();
        const by = Math.max(u * 18, sy - o.T * o.camera.zoom * 2.3);
        pill(ctx, title, W / 2, by - u * 6.2, u * 2.6, 'rgba(0,0,0,.6)', '#7dffcf');
        ctx.font = `900 ${u * 7}px system-ui, "Segoe UI", "Segoe UI Emoji", sans-serif`;
        const name = fit(ctx, c.name, W * .9);
        ctx.lineWidth = u * 1.1; ctx.strokeStyle = 'rgba(0,0,0,.75)'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        ctx.strokeText(name, W / 2, by); ctx.fillStyle = '#ffffff'; ctx.fillText(name, W / 2, by);
        ctx.globalAlpha = 1;
      }
    }
    // topo: rodada, tempo e quantos jogam
    const humans = st.characters.filter(c => c.key && c.alive).length;
    const topY = vert ? u * 5 : u * 4;
    if (st.phase !== 'stream-result') {
      const left = st.remaining;
      pill(ctx, `🗺️ RODADA ${st.round} · ${st.mapLabel}`, u * 2.5, topY, u * 2.3, 'rgba(8,14,24,.78)', '#cfe6ff', 'left');
      pill(ctx, `⏱ ${clock(left)}`, W - u * 2.5, topY, u * 2.8, left <= 30 ? 'rgba(160,30,30,.9)' : 'rgba(8,14,24,.78)', '#ffffff', 'right', 900);
      pill(ctx, `👥 ${humans} no chat`, W - u * 2.5, topY + u * 4.6, u * 2.2, 'rgba(8,14,24,.7)', '#9dffd9', 'right');
      if (st.storm) pill(ctx, '⚠ A ARENA ESTÁ FECHANDO', W / 2, topY + u * 9.5, u * 2.4, 'rgba(150,40,20,.85)', '#ffe2c8');
      // TOP 5 da rodada
      const top = ranked.filter(c => c.kills > 0).slice(0, 5);
      if (top.length) {
        const x = u * 2.5, y0 = topY + u * 4.2, rowH = u * 3.6, w = vert ? W * .46 : W * .24;
        ctx.fillStyle = 'rgba(8,14,24,.72)'; rr(ctx, x, y0, w, rowH * (top.length + 1) + u, u * 1.4); ctx.fill();
        ctx.font = `900 ${u * 2.1}px system-ui, "Segoe UI", sans-serif`; ctx.fillStyle = '#ffd75e'; ctx.textAlign = 'left'; ctx.textBaseline = 'middle';
        ctx.fillText('🏆 MAIS ELIMINAÇÕES', x + u * 1.4, y0 + rowH * .6);
        top.forEach((c, i) => {
          const y = y0 + rowH * (i + 1.6);
          ctx.font = `${i === 0 ? 900 : 700} ${u * 2.15}px system-ui, "Segoe UI", "Segoe UI Emoji", sans-serif`;
          ctx.fillStyle = c.bot ? '#b8c1d1' : '#ffffff'; ctx.textAlign = 'left';
          ctx.fillText(fit(ctx, `${['🥇', '🥈', '🥉', '4.', '5.'][i]} ${c.name}`, w - u * 9), x + u * 1.4, y);
          ctx.textAlign = 'right'; ctx.fillStyle = '#ffd75e'; ctx.fillText(`${c.kills} 💥`, x + w - u * 1.4, y);
        });
      }
      // feed de eliminações (direita)
      const fy0 = topY + u * 9.5 + (st.storm ? u * 4 : 0);
      S.feed = S.feed.filter(f => t - f.at < 8);
      S.feed.slice(-5).forEach((f, i) => {
        ctx.globalAlpha = Math.min(1, (8 - (t - f.at)) / 1.2);
        ctx.font = `700 ${u * 1.95}px system-ui, "Segoe UI", "Segoe UI Emoji", sans-serif`;
        const txt = fit(ctx, f.text, vert ? W * .5 : W * .3);
        pill(ctx, txt, W - u * 2.5, fy0 + i * u * 4, u * 1.95, 'rgba(8,14,24,.72)', f.color, 'right', 700);
      });
      ctx.globalAlpha = 1;
      // chamada no rodapé (alterna com as dicas)
      const tips = ['💬 ESCREVA  jogar  NO CHAT PARA ENTRAR', '💣 b = bomba  ·  cima / baixo / esquerda / direita', '🎯 caçar @nome  ·  vingança  ·  cadê eu?', '🔄 Caiu? Escreva jogar de novo para voltar'];
      const tip = tips[Math.floor(t / 6) % tips.length], by = H - (vert ? u * 6 : u * 4.5);
      pill(ctx, tip, W / 2, by, u * (vert ? 2.6 : 2.3), 'rgba(255,215,94,.94)', '#1b1300', 'center', 900);
    }
    // anúncios grandes
    S.banners = S.banners.filter(b => t < b.until);
    const b = S.banners[0];
    if (b && st.phase !== 'stream-result' && !S.intro) {
      const k = Math.min(1, (t - b.at) / .25, (b.until - t) / .35), cy = H * (vert ? .3 : .26);
      ctx.globalAlpha = Math.max(0, k);
      ctx.font = `900 ${u * 5.2}px system-ui, "Segoe UI", "Segoe UI Emoji", sans-serif`; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
      const txt = fit(ctx, b.text, W * .92);
      ctx.lineWidth = u * 1; ctx.strokeStyle = 'rgba(0,0,0,.8)'; ctx.strokeText(txt, W / 2, cy); ctx.fillStyle = b.color; ctx.fillText(txt, W / 2, cy);
      if (b.sub) pill(ctx, b.sub, W / 2, cy + u * 5.5, u * 2.4, 'rgba(0,0,0,.65)', '#ffffff', 'center', 700);
      ctx.globalAlpha = 1;
    }
    // placar da rodada
    if (st.phase === 'stream-result' && st.result) drawResult(ctx, st, W, H, u, t);
    ctx.restore();
  }
  function drawResult(ctx, st, W, H, u, t) {
    const r = st.result, k = Math.min(1, (t - S.resultAt) / .5);
    ctx.globalAlpha = k;
    ctx.fillStyle = 'rgba(4,8,16,.78)'; ctx.fillRect(0, 0, W, H);
    const cx = W / 2; let y = H * .14;
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    ctx.font = `800 ${u * 2.6}px system-ui, "Segoe UI", sans-serif`; ctx.fillStyle = '#9fb4c9'; ctx.fillText(`FIM DA RODADA ${r.round} · ${r.map}`, cx, y);
    y += u * 8; ctx.font = `${u * 9}px "Segoe UI Emoji", sans-serif`; ctx.fillText('🏆', cx, y);
    y += u * 8; ctx.font = `900 ${u * 6.4}px system-ui, "Segoe UI", sans-serif`; ctx.fillStyle = '#ffd75e';
    ctx.fillText(fit(ctx, r.champion, W * .9), cx, y);
    y += u * 5; ctx.font = `700 ${u * 2.6}px system-ui, "Segoe UI", sans-serif`; ctx.fillStyle = '#ffffff';
    ctx.fillText(r.kills > 0 ? `CAMPEÃO DA RODADA · ${r.kills} eliminações` : 'CAMPEÃO DA RODADA', cx, y);
    y += u * 6;
    const w = Math.min(W * .86, u * 70), x = cx - w / 2, rowH = u * 4.3;
    (r.top || []).slice(1, 5).forEach((p, i) => {
      ctx.fillStyle = 'rgba(255,255,255,.07)'; rr(ctx, x, y + i * rowH, w, rowH - u * .6, u); ctx.fill();
      ctx.font = `700 ${u * 2.4}px system-ui, "Segoe UI", "Segoe UI Emoji", sans-serif`; ctx.textAlign = 'left'; ctx.fillStyle = p.bot ? '#b8c1d1' : '#ffffff';
      ctx.fillText(fit(ctx, `${['🥈', '🥉', '4.', '5.'][i]}  ${p.name}`, w - u * 12), x + u * 1.6, y + i * rowH + rowH / 2 - u * .3);
      ctx.textAlign = 'right'; ctx.fillStyle = '#ffd75e'; ctx.fillText(`${p.kills} 💥`, x + w - u * 1.6, y + i * rowH + rowH / 2 - u * .3);
    });
    y += rowH * Math.max(1, Math.min(4, (r.top || []).length - 1)) + u * 4;
    if (cfg.season) {
      const top = seasonTop(5);
      if (top.length) {
        ctx.textAlign = 'center'; ctx.font = `900 ${u * 2.6}px system-ui, "Segoe UI", sans-serif`; ctx.fillStyle = '#7dd8ff'; ctx.fillText('📅 RANKING DO DIA', cx, y); y += u * 4.2;
        top.forEach((p, i) => {
          ctx.font = `700 ${u * 2.2}px system-ui, "Segoe UI", "Segoe UI Emoji", sans-serif`; ctx.fillStyle = '#e8eef8'; ctx.textAlign = 'left';
          ctx.fillText(fit(ctx, `${i + 1}. ${p.name}`, w - u * 22), x + u * 1.6, y);
          ctx.textAlign = 'right'; ctx.fillStyle = '#ffd75e'; ctx.fillText(`🏆 ${p.wins}  ·  💥 ${p.kills}`, x + w - u * 1.6, y); y += u * 3.6;
        });
      }
    }
    ctx.textAlign = 'center'; ctx.font = `800 ${u * 2.6}px system-ui, "Segoe UI", sans-serif`; ctx.fillStyle = '#9dffd9';
    ctx.fillText(`Próximo mapa em ${st.secondsToNext}s · escreva jogar para entrar`, cx, H * .9);
    ctx.globalAlpha = 1;
  }

  // ── simulação (testar sem live) ──
  const FAKE = ['Ana', 'Leo_gamer', 'Bia', 'Caio', 'Duda', 'Rafa.ofc', 'Juju', 'Pedrinho', 'Malu', 'Gui', 'Lari', 'Tiago', 'Nina', 'Davi', 'Isa', 'Enzo', 'Lua', 'Theo', 'Mel', 'Joca'];
  let demoN = 0;
  function demo(n) {
    const count = Math.max(1, Math.min(40, Number(n) || 5));
    for (let i = 0; i < count; i++) setTimeout(() => {
      const name = FAKE[demoN % FAKE.length] + (demoN >= FAKE.length ? ' ' + Math.floor(demoN / FAKE.length) : ''); demoN++;
      event({ kind: 'chat', name, text: ['jogar', 'JOGAR!!', 'quero jogar', '!jogar', 'bora'][i % 5] });
      setTimeout(() => event({ kind: 'chat', name, text: ['b', 'cima', 'caçar', 'esquerda', 'bomba'][Math.floor(Math.random() * 5)] }), 3000 + Math.random() * 4000);
    }, i * 900);
    return count;
  }

  function setConfig(o) {
    const before = cfg;
    cfg = sanitize(Object.assign({}, cfg, o || {}));
    try { localStorage.setItem(CFG_KEY, JSON.stringify(cfg)); } catch (_) {}
    applySound();
    return { cfg, needsNewRound: before.vertical !== cfg.vertical || before.size !== cfg.size };
  }
  function applySound() {
    const s = window.BoomArenaGame?.stream; if (!s) return;
    try {
      if (cfg.sound) { s.startAudio(); s.setAudioMix('music', cfg.music ? .18 : 0); s.setAudioMix('sfx', .9); }
      else { s.setAudioMix('music', 0); s.setAudioMix('sfx', 0); }
    } catch (_) {}
  }
  window.BoomTikTok = Object.freeze({
    config: () => cfg, setConfig, event, view, draw, demo, applySound,
    resetSeason() { season = { day: today(), players: {} }; saveSeason(); },
    season: () => seasonTop(10),
    state: () => ({ intro: S.intro ? { id: S.intro.id, name: S.intro.name, kind: S.intro.kind } : null, queued: S.intros.length, feed: S.feed.map(f => f.text), banners: S.banners.map(b => b.text), pending: S.pending.size, round: S.round })
  });
  // o som entra junto (no Estúdio vai para a mistura da live)
  window.addEventListener('load', () => setTimeout(applySound, 300));
  if (new URLSearchParams(location.search).get('demo') === '1') window.addEventListener('load', () => setTimeout(() => demo(12), 1500));
})();
