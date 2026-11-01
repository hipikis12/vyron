// VYRON — v7.04: desenho dos itens do tema Mergulho Cósmico (moldura, banner, efeito no nome, mascote, selo, entrada na
// cápsula e bolha de chat). O MESMO arquivo vai dentro das páginas do app para Windows (VYRON/Web/items.js — o CI confere
// que são iguais). Só desenha o que está no catálogo (ids conhecidos): nada vindo de fora vira HTML.
"use strict";
(function () {
  const RAR = {
    comum: { label: "COMUM", color: "#93a9c6" }, raro: { label: "RARO", color: "#60a5fa" }, epico: { label: "ÉPICO", color: "#a78bfa" },
    lendario: { label: "LENDÁRIO", color: "#ffc857" }, unico: { label: "ÚNICO", color: "#ff6ec7" }
  };
  const BADGES = {
    "badge.mergulhador": { label: "Mergulhador", bg: "rgba(34,228,214,.16)", fg: "#5eead4" },
    "badge.cosmonauta": { label: "Cosmonauta", bg: "rgba(167,139,250,.18)", fg: "#c4b5fd" },
    "badge.fundador": { label: "Fundador", bg: "rgba(255,200,87,.18)", fg: "#ffd98a" },
    "badge.campeao": { label: "Campeão", bg: "rgba(255,110,199,.18)", fg: "#ff9ad6" }
  };
  const has = (o, k) => Object.prototype.hasOwnProperty.call(o, k);

  // ── molduras: SVG por cima do avatar (150% do tamanho dele; o avatar ocupa o círculo de raio 50 no centro) ──
  const FRAMES = {
    "frame.escotilha": '<circle cx="75" cy="75" r="54" stroke="#93a9c6" stroke-width="9"/>' +
      [0, 45, 90, 135, 180, 225, 270, 315].map(a => { const r = a * Math.PI / 180; return '<circle cx="' + (75 + 54 * Math.cos(r)).toFixed(1) + '" cy="' + (75 + 54 * Math.sin(r)).toFixed(1) + '" r="2.8" fill="#050b1a"/>'; }).join(""),
    "frame.bolhas": '<circle cx="75" cy="75" r="54" stroke="#60a5fa" stroke-width="4"/><g stroke="#93c5fd" stroke-width="2.5"><circle cx="122" cy="40" r="8"/><circle cx="134" cy="62" r="4.5"/><circle cx="24" cy="108" r="7"/><circle cx="30" cy="130" r="4"/><circle cx="108" cy="16" r="3.5"/></g>',
    "frame.saturno": '<circle cx="75" cy="75" r="54" stroke="#a78bfa" stroke-width="2.5" opacity=".55"/><ellipse cx="75" cy="75" rx="73" ry="17" transform="rotate(-18 75 75)" stroke="#a78bfa" stroke-width="7"/><circle cx="132" cy="38" r="3" fill="#e6f1ff"/>',
    "frame.aguaviva": '<circle cx="75" cy="75" r="55" stroke="#ff6ec7" stroke-width="2.5" opacity=".5"/><path d="M19 72a56 56 0 0 1 112 0" stroke="#ff6ec7" stroke-width="8" stroke-linecap="round"/>' +
      '<path d="M40 120c-3 10-8 15-14 20M58 128c0 9-2 13-5 18M92 128c0 9 2 13 5 18M110 120c3 10 8 15 14 20" stroke="#ff6ec7" stroke-width="4" stroke-linecap="round"/><circle cx="44" cy="40" r="4" fill="#ffc6e8"/>',
    "frame.tritao": '<circle cx="75" cy="75" r="64" stroke="#22e4d6" stroke-width="1.8" opacity=".45"/><circle cx="75" cy="75" r="58" stroke="#ff6ec7" stroke-width="2.4" opacity=".55"/>' +
      '<circle cx="75" cy="75" r="53" stroke="#ffc857" stroke-width="6"/><path d="M47 30l8-21 10 15 10-20 10 20 10-15 8 21z" fill="#ffc857" stroke="#b8860b" stroke-width="1.2"/>' +
      '<circle cx="75" cy="12" r="4" fill="#ff6ec7"/><circle cx="56" cy="17" r="2.6" fill="#22e4d6"/><circle cx="94" cy="17" r="2.6" fill="#22e4d6"/><path d="M13 82c-7 5-9 12-7 19M137 82c7 5 9 12 7 19" stroke="#22e4d6" stroke-width="3" stroke-linecap="round"/>'
  };
  function frameSvg(id) {
    if (!has(FRAMES, id)) return "";
    return '<svg class="vyf-svg" viewBox="0 0 150 150" fill="none" aria-hidden="true">' + FRAMES[id] + "</svg>";
  }
  /** Avatar (HTML pronto) com a moldura por cima. size: px do avatar. */
  function wrap(avatarHtml, frameId, size) {
    if (!has(FRAMES, frameId)) return avatarHtml;
    return '<span class="vyf" style="--vyf:' + (+size || 40) + 'px">' + avatarHtml + frameSvg(frameId) + "</span>";
  }

  // ── mascotes ──
  const PETS = {
    "pet.polvo": '<circle cx="50" cy="44" r="30" fill="#0e3a5c" stroke="#e6f1ff" stroke-width="3" opacity=".95"/><circle cx="50" cy="46" r="17" fill="#ff8fb1"/><path d="M36 58c-3 9-7 13-11 16M44 62c-2 9-2 13-4 17M56 62c2 9 2 13 4 17M64 58c3 9 7 13 11 16" stroke="#ff8fb1" stroke-width="5.5" stroke-linecap="round"/><circle cx="44" cy="44" r="3.2" fill="#050b1a"/><circle cx="56" cy="44" r="3.2" fill="#050b1a"/><path d="M33 28a23 23 0 0 1 12-9" stroke="#e6f1ff" stroke-width="3.5" stroke-linecap="round" opacity=".6"/>',
    "pet.baleia": '<path d="M8 56c0-14 16-23 35-23s32 9 32 21c7-5 12-10 16-10-2 9-7 16-16 18-5 9-18 14-32 14-21 0-35-9-35-20z" fill="#60a5fa"/><path d="M18 65c9 5 23 7 39 3" stroke="#bfdbfe" stroke-width="2.6" stroke-linecap="round"/><circle cx="29" cy="51" r="3" fill="#050b1a"/><path d="M43 33c0-7 4-12 9-14" stroke="#22e4d6" stroke-width="2.6" stroke-linecap="round"/><path d="M54 11l2 4.4 4.4.9-3.5 2.6.9 4.4-3.8-2.6-3.8 2.6.9-4.4-3.5-2.6 4.4-.9z" fill="#ffc857"/>',
    "pet.lanterna": '<path d="M18 55c8-14 26-20 42-12l16-10v34l-16-10c-16 8-34 2-42-12z" fill="#1e3a5f"/><circle cx="34" cy="50" r="4" fill="#e6f1ff"/><path d="M26 42c-2-14 6-24 18-26" stroke="#93a9c6" stroke-width="2.5" stroke-linecap="round"/><circle cx="46" cy="15" r="6" fill="#ffc857"/><circle cx="46" cy="15" r="11" fill="#ffc857" opacity=".25"/><path d="M30 60l10 4-8 3" stroke="#5eead4" stroke-width="2.4" stroke-linecap="round"/>'
  };
  function petSvg(id, size) {
    if (!has(PETS, id)) return "";
    return '<svg class="vyp" width="' + (+size || 40) + '" height="' + (+size || 40) + '" viewBox="0 0 100 100" fill="none" role="img" aria-label="Mascote">' + PETS[id] + "</svg>";
  }

  // ── banners (topo do perfil) ──
  const BANNERS = {
    "banner.marianas": '<defs><linearGradient id="vyb1" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#0e3a5c"/><stop offset=".7" stop-color="#061a33"/><stop offset="1" stop-color="#020814"/></linearGradient></defs><rect width="440" height="150" fill="url(#vyb1)"/><path d="M0 122c70-18 140-22 220-6s150 18 220 0v34H0z" fill="#081f38"/><path d="M290 56c0-18 12-28 26-28s26 10 26 28z" fill="#22e4d6" opacity=".8"/><path d="M300 58v22M316 58v30M332 58v22" stroke="#a78bfa" stroke-width="3" stroke-linecap="round"/><g fill="#e6f1ff"><circle cx="40" cy="28" r="1.8"/><circle cx="120" cy="16" r="1.4"/><circle cx="400" cy="38" r="1.8"/><circle cx="380" cy="92" r="1.4"/><circle cx="200" cy="46" r="1.2"/></g>',
    "banner.aurora": '<defs><linearGradient id="vyb2" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#1b0b3a"/><stop offset="1" stop-color="#05203a"/></linearGradient></defs><rect width="440" height="150" fill="url(#vyb2)"/><path d="M0 60c80-40 160 30 240-6s140-30 200 4v20c-60-30-120-8-200 20S80 62 0 96z" fill="#22e4d6" opacity=".25"/><path d="M0 84c90-30 170 26 250-4s130-20 190 6v14c-60-24-110-4-190 22S90 84 0 110z" fill="#7c5cf6" opacity=".3"/><g fill="#e6f1ff"><circle cx="60" cy="24" r="1.6"/><circle cx="330" cy="18" r="1.6"/><circle cx="410" cy="60" r="1.2"/></g>',
    "banner.cardume": '<rect width="440" height="150" fill="#08223f"/><g fill="#5eead4">' +
      [[60, 40], [110, 70], [170, 34], [230, 90], [290, 50], [350, 80], [400, 30], [140, 110], [320, 118]].map(p => '<path d="M' + p[0] + " " + p[1] + 'l10-5v10z" opacity=".8"/><circle cx="' + (p[0] + 14) + '" cy="' + p[1] + '" r="5"/>').join("") + '</g><g fill="#e6f1ff"><circle cx="30" cy="20" r="1.5"/><circle cx="420" cy="130" r="1.5"/></g>'
  };
  function bannerSvg(id) {
    if (!has(BANNERS, id)) return "";
    return '<svg class="vybn" viewBox="0 0 440 150" preserveAspectRatio="xMidYMid slice" fill="none" aria-hidden="true">' + BANNERS[id] + "</svg>";
  }

  // ── efeito no nome, selo e bolha ──
  const NAMES = { "name.bioluz": "vyn-bioluz", "name.coral": "vyn-coral", "name.mare": "vyn-mare" };
  const BUBBLES = { "bubble.aquario": "vyu-aquario", "bubble.nebulosa": "vyu-nebulosa" };
  const nameClass = id => has(NAMES, id) ? NAMES[id] : "";
  const bubbleClass = id => has(BUBBLES, id) ? BUBBLES[id] : "";
  function badgeHtml(id) {
    if (!has(BADGES, id)) return "";
    const b = BADGES[id];
    return '<span class="vyb" style="background:' + b.bg + ";color:" + b.fg + '">' + b.label + "</span>";
  }

  // ── entrada na cápsula (animação no bloco de quem entrou) ──
  function entry(el, id) {
    if (!el || !(id === "entry.splash" || id === "entry.foguete")) return;
    try { if (window.matchMedia && matchMedia("(prefers-reduced-motion: reduce)").matches) return; } catch (e) {}
    const box = document.createElement("span"); box.className = "vye vye-" + id.slice(6); box.setAttribute("aria-hidden", "true");
    if (id === "entry.splash") {
      let h = '<i class="ring"></i>';
      for (let i = 0; i < 9; i++) h += '<i class="b" style="--a:' + (i * 40) + "deg;--d:" + (40 + (i % 3) * 14) + 'px"></i>';
      box.innerHTML = h;
    } else box.innerHTML = '<svg viewBox="0 0 40 70" width="34" height="60" fill="none"><path d="M20 2c10 10 13 24 10 40H10C7 26 10 12 20 2z" fill="#e6f1ff"/><circle cx="20" cy="22" r="5" fill="#22e4d6"/><path d="M10 42l-7 10 9-2M30 42l7 10-9-2" fill="#7c5cf6"/><path d="M14 46c2 10 4 14 6 20 2-6 4-10 6-20z" fill="#ffc857"/></svg>';
    if (getComputedStyle(el).position === "static") el.style.position = "relative";
    el.appendChild(box);
    setTimeout(() => box.remove(), 1800);
  }

  /** Arte do item para a loja/inventário (qualquer espaço). */
  function art(id, size) {
    size = +size || 96;
    if (has(FRAMES, id)) return '<span class="vyf" style="--vyf:' + Math.round(size * 0.6) + 'px"><span class="vyf-dummy"></span>' + frameSvg(id) + "</span>";
    if (has(PETS, id)) return petSvg(id, size);
    if (has(BANNERS, id)) return '<span class="vyart-banner">' + bannerSvg(id) + "</span>";
    if (has(NAMES, id)) return '<span class="vyart-name ' + NAMES[id] + '">Aa</span>';
    if (has(BADGES, id)) return badgeHtml(id);
    if (has(BUBBLES, id)) return '<span class="vyart-bubble ' + BUBBLES[id] + '">oi! 🌊</span>';
    if (id === "entry.splash") return '<svg width="' + size + '" height="' + size + '" viewBox="0 0 100 100" fill="none" aria-hidden="true"><circle cx="50" cy="52" r="18" fill="#1b3358"/><circle cx="50" cy="52" r="26" stroke="#22e4d6" stroke-width="2" opacity=".6"/><circle cx="50" cy="52" r="35" stroke="#22e4d6" stroke-width="1.5" opacity=".3"/><g stroke="#5eead4" stroke-width="2"><circle cx="16" cy="34" r="5"/><circle cx="84" cy="28" r="7"/><circle cx="88" cy="70" r="4"/><circle cx="14" cy="72" r="3.5"/><circle cx="48" cy="9" r="3.5"/></g></svg>';
    if (id === "entry.foguete") return '<svg width="' + size + '" height="' + size + '" viewBox="0 0 100 100" fill="none" aria-hidden="true"><path d="M50 10c12 12 16 30 12 50H38c-4-20 0-38 12-50z" fill="#e6f1ff"/><circle cx="50" cy="34" r="7" fill="#22e4d6"/><path d="M38 60l-9 12 11-2M62 60l9 12-11-2" fill="#7c5cf6"/><path d="M43 66c2 12 5 17 7 24 2-7 5-12 7-24z" fill="#ffc857"/></svg>';
    return "";
  }

  const CSS = `
.vyf{position:relative;display:inline-flex;flex:none;width:var(--vyf);height:var(--vyf);line-height:0}
.vyf>:first-child{width:100%!important;height:100%!important}
.vyf-svg{position:absolute;left:-25%;top:-25%;width:150%;height:150%;pointer-events:none;overflow:visible}
.vyf-dummy{display:block;border-radius:50%;background:#1b3358}
.vyp{flex:none;display:inline-block;vertical-align:middle}
.vybn{display:block;width:100%;height:100%}
.vyb{display:inline-flex;align-items:center;height:18px;padding:0 7px;border-radius:9px;font-size:11px;font-weight:700;letter-spacing:.02em;vertical-align:middle;white-space:nowrap;line-height:18px}
.vyn-bioluz{color:#cffbf6!important;text-shadow:0 0 6px #22e4d6,0 0 14px rgba(34,228,214,.6)}
.vyn-coral{color:#ff8a6b!important;text-shadow:0 0 6px rgba(255,122,89,.45)}
.vyn-mare{background:linear-gradient(90deg,#22e4d6,#7c5cf6,#ff6ec7,#22e4d6);background-size:300% 100%;-webkit-background-clip:text;background-clip:text;color:transparent!important;animation:vymare 6s linear infinite}
@keyframes vymare{to{background-position:300% 0}}
.vyu-aquario,.vyu-nebulosa{display:inline-block;max-width:100%;box-sizing:border-box;padding:6px 12px;border-radius:4px 14px 14px 14px}
.vyu-aquario{background:rgba(34,228,214,.08);border:1px solid rgba(34,228,214,.35)}
.vyu-nebulosa{background:radial-gradient(circle at 15% 0%,rgba(124,92,246,.38),transparent 60%),radial-gradient(circle at 95% 100%,rgba(255,110,199,.22),transparent 55%),rgba(16,38,74,.65);border:1px solid rgba(124,92,246,.45)}
.vyart-banner{display:block;width:150px;height:56px;border-radius:10px;overflow:hidden}
.vyart-name{font-family:var(--display,inherit);font-weight:700;font-size:28px}
.vyart-bubble{font-size:14px}
.vye{position:absolute;inset:0;pointer-events:none;z-index:5;display:flex;align-items:center;justify-content:center;overflow:visible}
.vye i{position:absolute;left:50%;top:50%;display:block}
.vye-splash .ring{width:20px;height:20px;margin:-10px 0 0 -10px;border-radius:50%;border:3px solid #22e4d6;animation:vyring 1s ease-out forwards}
.vye-splash .b{width:10px;height:10px;margin:-5px 0 0 -5px;border-radius:50%;border:2px solid #5eead4;animation:vybub 1.2s ease-out forwards}
@keyframes vyring{to{transform:scale(7);opacity:0}}
@keyframes vybub{0%{transform:rotate(var(--a)) translateX(0) scale(.6);opacity:1}100%{transform:rotate(var(--a)) translateX(var(--d)) scale(1.2);opacity:0}}
.vye-foguete svg{animation:vyrocket 1.4s ease-in forwards}
@keyframes vyrocket{0%{transform:translateY(80px);opacity:0}20%{opacity:1}100%{transform:translateY(-140px);opacity:0}}
@media (prefers-reduced-motion:reduce){.vyn-mare{animation:none}}
`;
  (function inject() {
    try { const sh = new CSSStyleSheet(); sh.replaceSync(CSS); document.adoptedStyleSheets = [...document.adoptedStyleSheets, sh]; return; } catch (e) {}
    const st = document.createElement("style"); st.textContent = CSS; (document.head || document.documentElement).appendChild(st);
  })();

  window.VyItems = { RAR, BADGES, frameSvg, wrap, petSvg, bannerSvg, nameClass, bubbleClass, badgeHtml, entry, art, hasFrame: id => has(FRAMES, id) };
})();
