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
    "badge.campeao": { label: "Campeão", bg: "rgba(255,110,199,.18)", fg: "#ff9ad6" },
    // v7.07: gírias de cada região do Brasil
    "badge.arretado": { label: "Arretado", bg: "rgba(250,176,5,.18)", fg: "#ffd43b" },
    "badge.egua": { label: "Égua!", bg: "rgba(64,192,87,.18)", fg: "#8ce99a" },
    "badge.bah": { label: "Bah, tchê", bg: "rgba(224,49,49,.16)", fg: "#ffa8a8" },
    "badge.uai": { label: "Uai, sô", bg: "rgba(76,110,245,.18)", fg: "#a5b4fc" },
    "badge.pequi": { label: "Pequi", bg: "rgba(130,201,30,.18)", fg: "#c0eb75" }
  };
  const has = (o, k) => Object.prototype.hasOwnProperty.call(o, k);

  // ── molduras: SVG por cima do avatar (150% do tamanho dele; o avatar ocupa o círculo de raio 50 no centro) ──
  const FRAMES = {
    "frame.vitoriaregia": "<circle cx=\"75\" cy=\"75\" r=\"59\" stroke=\"#2b8a3e\" stroke-width=\"13\"/><circle cx=\"75\" cy=\"75\" r=\"66\" stroke=\"#a9e34b\" stroke-width=\"2.5\"/><path d=\"M129 75L139 75\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M121.8 102L130.4 107\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M102 121.8L107 130.4\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M75 129L75 139\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M48 121.8L43 130.4\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M28.2 102L19.6 107\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M21 75L11 75\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M28.2 48L19.6 43\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M48 28.2L43 19.6\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M75 21L75 11\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M102 28.2L107 19.6\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M121.8 48L130.4 43\" stroke=\"#1b5e20\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><path d=\"M118 112l14 14\" stroke=\"#0b1c33\" stroke-width=\"5\" stroke-linecap=\"round\"/><g transform=\"translate(122 28)\"><ellipse cx=\"0\" cy=\"-9\" rx=\"5\" ry=\"10\" fill=\"#ffc2d9\" transform=\"rotate(0)\"/><ellipse cx=\"0\" cy=\"-9\" rx=\"5\" ry=\"10\" fill=\"#ff8fb8\" transform=\"rotate(45)\"/><ellipse cx=\"0\" cy=\"-9\" rx=\"5\" ry=\"10\" fill=\"#ffc2d9\" transform=\"rotate(90)\"/><ellipse cx=\"0\" cy=\"-9\" rx=\"5\" ry=\"10\" fill=\"#ff8fb8\" transform=\"rotate(135)\"/><ellipse cx=\"0\" cy=\"-9\" rx=\"5\" ry=\"10\" fill=\"#ffc2d9\" transform=\"rotate(180)\"/><ellipse cx=\"0\" cy=\"-9\" rx=\"5\" ry=\"10\" fill=\"#ff8fb8\" transform=\"rotate(225)\"/><ellipse cx=\"0\" cy=\"-9\" rx=\"5\" ry=\"10\" fill=\"#ffc2d9\" transform=\"rotate(270)\"/><ellipse cx=\"0\" cy=\"-9\" rx=\"5\" ry=\"10\" fill=\"#ff8fb8\" transform=\"rotate(315)\"/><circle r=\"5\" fill=\"#ffd43b\"/></g>",
    "frame.fitinhas": "<circle cx=\"75\" cy=\"75\" r=\"55\" stroke=\"#ffffff\" stroke-width=\"1.5\" opacity=\".35\"/><circle cx=\"75\" cy=\"75\" r=\"55\" stroke=\"#e03131\" stroke-width=\"7\" stroke-dasharray=\"52.6 293\" stroke-dashoffset=\"-0\"/><circle cx=\"75\" cy=\"75\" r=\"55\" stroke=\"#fab005\" stroke-width=\"7\" stroke-dasharray=\"52.6 293\" stroke-dashoffset=\"-57.6\"/><circle cx=\"75\" cy=\"75\" r=\"55\" stroke=\"#2f9e44\" stroke-width=\"7\" stroke-dasharray=\"52.6 293\" stroke-dashoffset=\"-115.2\"/><circle cx=\"75\" cy=\"75\" r=\"55\" stroke=\"#1c7ed6\" stroke-width=\"7\" stroke-dasharray=\"52.6 293\" stroke-dashoffset=\"-172.8\"/><circle cx=\"75\" cy=\"75\" r=\"55\" stroke=\"#ae3ec9\" stroke-width=\"7\" stroke-dasharray=\"52.6 293\" stroke-dashoffset=\"-230.4\"/><circle cx=\"75\" cy=\"75\" r=\"55\" stroke=\"#f8f9fa\" stroke-width=\"7\" stroke-dasharray=\"52.6 293\" stroke-dashoffset=\"-288\"/><path d=\"M64 128c-4 8-3 14 2 20\" stroke=\"#e03131\" stroke-width=\"4\" stroke-linecap=\"round\"/><path d=\"M75 130c0 8 2 13 0 18\" stroke=\"#fab005\" stroke-width=\"4\" stroke-linecap=\"round\"/><path d=\"M86 128c4 8 3 14-2 20\" stroke=\"#1c7ed6\" stroke-width=\"4\" stroke-linecap=\"round\"/><circle cx=\"75\" cy=\"128\" r=\"4\" fill=\"#f8f9fa\"/>",
    "frame.renda": "<circle cx=\"75\" cy=\"75\" r=\"55\" stroke=\"#f8f9fa\" stroke-width=\"3\"/><circle cx=\"75\" cy=\"75\" r=\"51\" stroke=\"#f8f9fa\" stroke-width=\"1\" stroke-dasharray=\"2 4\" opacity=\".8\"/><circle cx=\"137\" cy=\"75\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"137\" cy=\"75\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"134.9\" cy=\"91\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"134.9\" cy=\"91\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"128.7\" cy=\"106\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"128.7\" cy=\"106\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"118.8\" cy=\"118.8\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"118.8\" cy=\"118.8\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"106\" cy=\"128.7\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"106\" cy=\"128.7\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"91\" cy=\"134.9\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"91\" cy=\"134.9\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"75\" cy=\"137\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"75\" cy=\"137\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"59\" cy=\"134.9\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"59\" cy=\"134.9\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"44\" cy=\"128.7\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"44\" cy=\"128.7\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"31.2\" cy=\"118.8\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"31.2\" cy=\"118.8\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"21.3\" cy=\"106\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"21.3\" cy=\"106\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"15.1\" cy=\"91\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"15.1\" cy=\"91\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"13\" cy=\"75\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"13\" cy=\"75\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"15.1\" cy=\"59\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"15.1\" cy=\"59\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"21.3\" cy=\"44\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"21.3\" cy=\"44\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"31.2\" cy=\"31.2\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"31.2\" cy=\"31.2\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"44\" cy=\"21.3\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"44\" cy=\"21.3\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"59\" cy=\"15.1\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"59\" cy=\"15.1\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"75\" cy=\"13\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"75\" cy=\"13\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"91\" cy=\"15.1\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"91\" cy=\"15.1\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"106\" cy=\"21.3\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"106\" cy=\"21.3\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"118.8\" cy=\"31.2\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"118.8\" cy=\"31.2\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"128.7\" cy=\"44\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"128.7\" cy=\"44\" r=\"1.4\" fill=\"#f8f9fa\"/><circle cx=\"134.9\" cy=\"59\" r=\"5.2\" stroke=\"#f8f9fa\" stroke-width=\"1.6\"/><circle cx=\"134.9\" cy=\"59\" r=\"1.4\" fill=\"#f8f9fa\"/>",
    "frame.ipe": "<circle cx=\"75\" cy=\"75\" r=\"55\" stroke=\"#7a5230\" stroke-width=\"4\"/><g transform=\"translate(103.5 25.6)\"><circle cx=\"5\" cy=\"0\" r=\"4.2\" fill=\"#fcc419\"/><circle cx=\"1.5\" cy=\"4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"-2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"1.5\" cy=\"-4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle r=\"2.4\" fill=\"#e67700\"/></g><g transform=\"translate(128.6 55.5)\"><circle cx=\"5\" cy=\"0\" r=\"4.2\" fill=\"#fcc419\"/><circle cx=\"1.5\" cy=\"4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"-2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"1.5\" cy=\"-4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle r=\"2.4\" fill=\"#e67700\"/></g><g transform=\"translate(130.1 89.8)\"><circle cx=\"5\" cy=\"0\" r=\"4.2\" fill=\"#fcc419\"/><circle cx=\"1.5\" cy=\"4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"-2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"1.5\" cy=\"-4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle r=\"2.4\" fill=\"#e67700\"/></g><g transform=\"translate(111.6 118.7)\"><circle cx=\"5\" cy=\"0\" r=\"4.2\" fill=\"#fcc419\"/><circle cx=\"1.5\" cy=\"4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"-2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"1.5\" cy=\"-4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle r=\"2.4\" fill=\"#e67700\"/></g><g transform=\"translate(65.1 131.1)\"><circle cx=\"5\" cy=\"0\" r=\"4.2\" fill=\"#fcc419\"/><circle cx=\"1.5\" cy=\"4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"-2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"1.5\" cy=\"-4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle r=\"2.4\" fill=\"#e67700\"/></g><g transform=\"translate(25.6 103.5)\"><circle cx=\"5\" cy=\"0\" r=\"4.2\" fill=\"#fcc419\"/><circle cx=\"1.5\" cy=\"4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"-2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"1.5\" cy=\"-4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle r=\"2.4\" fill=\"#e67700\"/></g><g transform=\"translate(21.4 55.5)\"><circle cx=\"5\" cy=\"0\" r=\"4.2\" fill=\"#fcc419\"/><circle cx=\"1.5\" cy=\"4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"-2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"1.5\" cy=\"-4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle r=\"2.4\" fill=\"#e67700\"/></g><g transform=\"translate(55.5 21.4)\"><circle cx=\"5\" cy=\"0\" r=\"4.2\" fill=\"#fcc419\"/><circle cx=\"1.5\" cy=\"4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"-4\" cy=\"-2.9\" r=\"4.2\" fill=\"#ffd43b\"/><circle cx=\"1.5\" cy=\"-4.8\" r=\"4.2\" fill=\"#ffd43b\"/><circle r=\"2.4\" fill=\"#e67700\"/></g>",
    "frame.carnaval": "<path d=\"M20 60c10-30 40-48 70-44M130 92c-6 30-34 50-64 48\" stroke=\"#ff6ec7\" stroke-width=\"3\" stroke-linecap=\"round\" stroke-dasharray=\"1 0\"/><path d=\"M14 92c6 8 14 6 12-2s6-10 12-2\" stroke=\"#22e4d6\" stroke-width=\"3\" stroke-linecap=\"round\"/><path d=\"M118 22c8 2 10 10 4 12s-2 10 6 10\" stroke=\"#ffd43b\" stroke-width=\"3\" stroke-linecap=\"round\"/><rect x=\"132.5\" y=\"80.4\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#ff6ec7\" transform=\"rotate(0 135.5 82.4)\"/><rect x=\"126.4\" y=\"100.7\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#22e4d6\" transform=\"rotate(37 129.4 102.7)\"/><rect x=\"113.6\" y=\"117.6\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#ffd43b\" transform=\"rotate(74 116.6 119.6)\"/><rect x=\"95.8\" y=\"129.2\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#7c5cf6\" transform=\"rotate(111 98.8 131.2)\"/><rect x=\"75.2\" y=\"133.9\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#3dffa2\" transform=\"rotate(148 78.2 135.9)\"/><rect x=\"54.2\" y=\"131.3\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#ff922b\" transform=\"rotate(185 57.2 133.3)\"/><rect x=\"35.3\" y=\"121.7\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#ff6ec7\" transform=\"rotate(222 38.3 123.7)\"/><rect x=\"20.8\" y=\"106.2\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#22e4d6\" transform=\"rotate(259 23.8 108.2)\"/><rect x=\"12.6\" y=\"86.7\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#ffd43b\" transform=\"rotate(296 15.6 88.7)\"/><rect x=\"11.5\" y=\"65.6\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#7c5cf6\" transform=\"rotate(333 14.5 67.6)\"/><rect x=\"17.6\" y=\"45.3\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#3dffa2\" transform=\"rotate(370 20.6 47.3)\"/><rect x=\"30.4\" y=\"28.4\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#ff922b\" transform=\"rotate(407 33.4 30.4)\"/><rect x=\"48.2\" y=\"16.8\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#ff6ec7\" transform=\"rotate(444 51.2 18.8)\"/><rect x=\"68.8\" y=\"12.1\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#22e4d6\" transform=\"rotate(481 71.8 14.1)\"/><rect x=\"89.8\" y=\"14.7\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#ffd43b\" transform=\"rotate(518 92.8 16.7)\"/><rect x=\"108.7\" y=\"24.3\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#7c5cf6\" transform=\"rotate(555 111.7 26.3)\"/><rect x=\"123.2\" y=\"39.8\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#3dffa2\" transform=\"rotate(592 126.2 41.8)\"/><rect x=\"131.4\" y=\"59.3\" width=\"6\" height=\"4\" rx=\"1\" fill=\"#ff922b\" transform=\"rotate(629 134.4 61.3)\"/><circle cx=\"75\" cy=\"75\" r=\"54\" stroke=\"#ffd43b\" stroke-width=\"3\" opacity=\".9\"/>",
    "frame.cuia": "<circle cx=\"75\" cy=\"75\" r=\"56\" stroke=\"#8a5a2b\" stroke-width=\"9\"/><circle cx=\"75\" cy=\"75\" r=\"51\" stroke=\"#5c940d\" stroke-width=\"2.5\"/><path d=\"M42 31c8-6 20-10 33-10\" stroke=\"#c08a4a\" stroke-width=\"2\" stroke-linecap=\"round\" opacity=\".8\"/><path d=\"M104 47L131 8\" stroke=\"#ced4da\" stroke-width=\"4\" stroke-linecap=\"round\"/><path d=\"M131 8l5 3\" stroke=\"#ced4da\" stroke-width=\"5\" stroke-linecap=\"round\"/><ellipse cx=\"103\" cy=\"49\" rx=\"4\" ry=\"3\" fill=\"#adb5bd\"/>",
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
    "pet.boto": "<path d=\"M10 58c6-18 26-28 48-24 8-8 16-10 22-8-4 4-6 8-6 12 8 2 16 6 20 10-6 2-14 2-20 0-8 14-30 22-48 16-8-2-14-4-16-6z\" fill=\"#ff9ec7\"/><path d=\"M48 36c2-8 8-14 14-16-2 6-2 10 0 14\" fill=\"#f783ac\"/><path d=\"M88 46l8-2\" stroke=\"#f783ac\" stroke-width=\"4\" stroke-linecap=\"round\"/><circle cx=\"74\" cy=\"44\" r=\"2.8\" fill=\"#0b1c33\"/><path d=\"M22 66c10 4 22 4 34 0\" stroke=\"#ffd6e7\" stroke-width=\"2.5\" stroke-linecap=\"round\"/><path d=\"M8 58l-6-8M8 58l-6 6\" stroke=\"#f783ac\" stroke-width=\"5\" stroke-linecap=\"round\"/>",
    "pet.tartaruga": "<ellipse cx=\"50\" cy=\"54\" rx=\"30\" ry=\"22\" fill=\"#2b8a3e\"/><path d=\"M50 34v40M28 46l44 16M28 62l44-16\" stroke=\"#69db7c\" stroke-width=\"2\" opacity=\".7\"/><ellipse cx=\"50\" cy=\"54\" rx=\"30\" ry=\"22\" stroke=\"#1b5e20\" stroke-width=\"3\"/><ellipse cx=\"86\" cy=\"48\" rx=\"10\" ry=\"8\" fill=\"#94d82d\"/><circle cx=\"89\" cy=\"46\" r=\"2\" fill=\"#0b1c33\"/><path d=\"M30 34l-12-10M70 34l10-12M30 74l-12 10M70 74l10 10\" stroke=\"#94d82d\" stroke-width=\"8\" stroke-linecap=\"round\"/>",
    "pet.peixeboi": "<ellipse cx=\"46\" cy=\"54\" rx=\"34\" ry=\"22\" fill=\"#8c9aa8\"/><circle cx=\"80\" cy=\"50\" r=\"15\" fill=\"#9aa7b4\"/><circle cx=\"84\" cy=\"46\" r=\"2.4\" fill=\"#0b1c33\"/><ellipse cx=\"90\" cy=\"55\" rx=\"6\" ry=\"4\" fill=\"#b0bcc8\"/><circle cx=\"88\" cy=\"54\" r=\".9\" fill=\"#495057\"/><circle cx=\"92\" cy=\"54\" r=\".9\" fill=\"#495057\"/><path d=\"M12 54c-10-10-12-2-8 6 4 8 0 14 8 6z\" fill=\"#7b8a99\"/><path d=\"M52 72c-2 8-8 12-14 12\" stroke=\"#7b8a99\" stroke-width=\"6\" stroke-linecap=\"round\"/><path d=\"M30 46c8-6 20-8 30-6\" stroke=\"#c5ced6\" stroke-width=\"2.5\" stroke-linecap=\"round\"/>",
    "pet.capivara": "<rect x=\"14\" y=\"40\" width=\"62\" height=\"38\" rx=\"19\" fill=\"#a0673a\"/><rect x=\"58\" y=\"34\" width=\"32\" height=\"30\" rx=\"14\" fill=\"#b07445\"/><rect x=\"80\" y=\"44\" width=\"12\" height=\"16\" rx=\"6\" fill=\"#8a5530\"/><circle cx=\"72\" cy=\"44\" r=\"2.6\" fill=\"#0b1c33\"/><path d=\"M64 34c-2-6 2-8 6-6\" stroke=\"#8a5530\" stroke-width=\"4\" stroke-linecap=\"round\"/><path d=\"M22 76v10M36 78v8M58 78v8M68 76v10\" stroke=\"#8a5530\" stroke-width=\"6\" stroke-linecap=\"round\"/><circle cx=\"72\" cy=\"24\" r=\"8\" fill=\"#fd7e14\"/><path d=\"M72 16c2-4 6-5 8-4\" stroke=\"#2b8a3e\" stroke-width=\"2.5\" stroke-linecap=\"round\"/><path d=\"M84 52c-2 2-4 2-6 0\" stroke=\"#5a3a1e\" stroke-width=\"1.6\" stroke-linecap=\"round\"/>",
    "pet.tucano": "<path d=\"M30 30c14-10 30-6 34 10 4 16-2 36-14 44-10 6-24 2-28-10-4-12-4-32 8-44z\" fill=\"#212529\"/><path d=\"M40 40c6-4 14-2 16 6 2 8-4 14-12 14s-10-12-4-20z\" fill=\"#f8f9fa\"/><path d=\"M58 34c14-6 30-4 38 4-8 6-24 10-38 8z\" fill=\"#fd7e14\"/><path d=\"M58 34c14-6 30-4 38 4-12 0-26 2-38 2z\" fill=\"#ffd43b\"/><path d=\"M92 37l4 1\" stroke=\"#e03131\" stroke-width=\"3\" stroke-linecap=\"round\"/><circle cx=\"52\" cy=\"36\" r=\"5\" fill=\"#4dabf7\"/><circle cx=\"52\" cy=\"36\" r=\"2.2\" fill=\"#0b1c33\"/><path d=\"M34 82l-6 12M44 84l2 12\" stroke=\"#212529\" stroke-width=\"4\" stroke-linecap=\"round\"/><path d=\"M40 70c4 2 8 2 12 0\" stroke=\"#e03131\" stroke-width=\"3\" stroke-linecap=\"round\"/>",
    "pet.arara": "<path d=\"M44 20c16-6 30 6 28 22-2 14-12 24-20 28l-6 26-6-2 2-24c-10-6-16-20-12-34 2-8 6-14 14-16z\" fill=\"#1c7ed6\"/><path d=\"M48 56l-6 40M54 58l2 38\" stroke=\"#1971c2\" stroke-width=\"5\" stroke-linecap=\"round\"/><ellipse cx=\"58\" cy=\"30\" rx=\"8\" ry=\"7\" fill=\"#ffd43b\"/><circle cx=\"58\" cy=\"30\" r=\"2.6\" fill=\"#0b1c33\"/><path d=\"M66 34c10 0 14 8 10 14-2-4-6-6-10-6z\" fill=\"#212529\"/><path d=\"M68 44c2 4 6 4 8 2\" stroke=\"#ffd43b\" stroke-width=\"2.5\" stroke-linecap=\"round\"/><path d=\"M34 40c-6 10-4 22 4 28\" stroke=\"#4dabf7\" stroke-width=\"4\" stroke-linecap=\"round\" opacity=\".8\"/>",
    "pet.mico": "<circle cx=\"50\" cy=\"40\" r=\"26\" fill=\"#f08c00\"/><circle cx=\"50\" cy=\"40\" r=\"20\" fill=\"#fd7e14\"/><ellipse cx=\"50\" cy=\"44\" rx=\"11\" ry=\"13\" fill=\"#5c3b1e\"/><circle cx=\"45\" cy=\"40\" r=\"2.4\" fill=\"#ffd8a8\"/><circle cx=\"55\" cy=\"40\" r=\"2.4\" fill=\"#ffd8a8\"/><circle cx=\"45\" cy=\"40\" r=\"1.1\" fill=\"#0b1c33\"/><circle cx=\"55\" cy=\"40\" r=\"1.1\" fill=\"#0b1c33\"/><path d=\"M47 50c2 1 4 1 6 0\" stroke=\"#ffd8a8\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><ellipse cx=\"50\" cy=\"74\" rx=\"16\" ry=\"14\" fill=\"#f59f00\"/><path d=\"M64 80c14 4 22 0 24-10\" stroke=\"#f08c00\" stroke-width=\"6\" stroke-linecap=\"round\"/><path d=\"M40 86v8M60 86v8\" stroke=\"#e67700\" stroke-width=\"5\" stroke-linecap=\"round\"/>",
    "pet.vyzinho": "<circle cx=\"50\" cy=\"38\" r=\"26\" fill=\"#e6f1ff\" stroke=\"#22e4d6\" stroke-width=\"3\"/><path d=\"M30 38a20 16 0 0 1 40 0v4a20 14 0 0 1-40 0z\" fill=\"#0b1c33\"/><path d=\"M36 34c4-6 12-8 18-6\" stroke=\"#22e4d6\" stroke-width=\"3\" stroke-linecap=\"round\" opacity=\".9\"/><circle cx=\"43\" cy=\"41\" r=\"3\" fill=\"#5eead4\"/><circle cx=\"57\" cy=\"41\" r=\"3\" fill=\"#5eead4\"/><path d=\"M46 49c3 2 5 2 8 0\" stroke=\"#5eead4\" stroke-width=\"2\" stroke-linecap=\"round\"/><rect x=\"32\" y=\"62\" width=\"36\" height=\"26\" rx=\"12\" fill=\"#e6f1ff\"/><path d=\"M44 70l6 10 6-10\" stroke=\"#7c5cf6\" stroke-width=\"3.2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/><rect x=\"66\" y=\"60\" width=\"10\" height=\"20\" rx=\"4\" fill=\"#ffc857\"/><path d=\"M50 12v-6\" stroke=\"#22e4d6\" stroke-width=\"3\" stroke-linecap=\"round\"/><circle cx=\"50\" cy=\"5\" r=\"3\" fill=\"#ff6ec7\"/><circle cx=\"16\" cy=\"24\" r=\"3\" stroke=\"#93c5fd\" stroke-width=\"1.6\"/><circle cx=\"84\" cy=\"18\" r=\"2\" stroke=\"#93c5fd\" stroke-width=\"1.4\"/>",
    "pet.cavalomarinho": "<path d=\"M56 12c12 2 18 12 14 22l10 4-12 4c-2 10-12 14-12 26 0 10 8 12 8 18 0 6-8 8-12 4-4-4 2-8 0-12-6-10-10-20-4-34-8-2-12-10-8-18 4-8 10-14 16-14z\" fill=\"#a78bfa\"/><path d=\"M50 14l-8-6M46 22l-10-2M46 32l-10 2\" stroke=\"#7c5cf6\" stroke-width=\"3\" stroke-linecap=\"round\"/><circle cx=\"60\" cy=\"24\" r=\"2.6\" fill=\"#0b1c33\"/><path d=\"M58 52h8M56 60h8M56 68h8\" stroke=\"#c4b5fd\" stroke-width=\"2\" stroke-linecap=\"round\"/><path d=\"M24 22l1.6 3.4 3.6.4-2.6 2.4.8 3.6-3.4-1.8-3.2 1.8.6-3.6-2.6-2.4 3.6-.4z\" fill=\"#ffc857\"/><path d=\"M84 66l1.2 2.6 2.8.3-2 1.9.6 2.8-2.6-1.4-2.6 1.4.6-2.8-2-1.9 2.8-.3z\" fill=\"#ffc857\"/>",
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
    "banner.encontro": "<defs><linearGradient id=\"vyb4\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#ffd8a8\"/><stop offset=\"1\" stop-color=\"#ffa94d\"/></linearGradient></defs><rect width=\"440\" height=\"60\" fill=\"url(#vyb4)\"/><path d=\"M0 60h440v90H0z\" fill=\"#c08a4a\"/><path d=\"M0 60h210c-10 20 12 34-2 50s6 30-6 40H0z\" fill=\"#2b1d0e\"/><path d=\"M200 60c-6 18 14 32 0 50s8 28-4 40\" stroke=\"#8a5a2b\" stroke-width=\"3\" opacity=\".6\"/><path d=\"M0 60c40-12 70-6 100-12s60 8 90 0 60-10 90-2 70 6 100-2 40 4 60 6v10H0z\" fill=\"#2f6b2f\"/><path d=\"M300 108h44l-6 8h-32z\" fill=\"#f8f9fa\"/><path d=\"M318 108v-14l12 10z\" fill=\"#e03131\"/><circle cx=\"360\" cy=\"24\" r=\"12\" fill=\"#fff4e6\"/>",
    "banner.lencois": "<defs><linearGradient id=\"vyb5\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#74c0fc\"/><stop offset=\"1\" stop-color=\"#d0ebff\"/></linearGradient></defs><rect width=\"440\" height=\"150\" fill=\"url(#vyb5)\"/><path d=\"M0 70c40-22 90-26 130-6s80 18 120 0 100-24 190 0v86H0z\" fill=\"#f8f9fa\"/><path d=\"M0 104c50-20 100-18 150 0s110 16 160 0 90-10 130 2v44H0z\" fill=\"#fff9db\"/><ellipse cx=\"120\" cy=\"96\" rx=\"44\" ry=\"8\" fill=\"#1c7ed6\"/><ellipse cx=\"300\" cy=\"84\" rx=\"56\" ry=\"9\" fill=\"#22b8cf\"/><ellipse cx=\"220\" cy=\"128\" rx=\"40\" ry=\"7\" fill=\"#15aabf\"/><path d=\"M30 120c40-10 70-8 100 4\" stroke=\"#e9ecef\" stroke-width=\"3\"/>",
    "banner.paodeacucar": "<defs><linearGradient id=\"vyb6\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#5f3dc4\"/><stop offset=\".55\" stop-color=\"#f76707\"/><stop offset=\"1\" stop-color=\"#ffd43b\"/></linearGradient></defs><rect width=\"440\" height=\"150\" fill=\"url(#vyb6)\"/><circle cx=\"110\" cy=\"92\" r=\"20\" fill=\"#fff3bf\"/><path d=\"M0 112h440v38H0z\" fill=\"#1864ab\"/><path d=\"M230 112c8-46 30-74 52-74s40 30 46 74z\" fill=\"#212529\"/><path d=\"M150 112c6-24 20-38 36-38s28 16 32 38z\" fill=\"#343a40\"/><path d=\"M186 76L270 42\" stroke=\"#212529\" stroke-width=\"1.5\"/><rect x=\"224\" y=\"56\" width=\"10\" height=\"7\" rx=\"2\" fill=\"#f8f9fa\"/><path d=\"M0 120h440\" stroke=\"#4dabf7\" stroke-width=\"2\" opacity=\".5\"/>",
    "banner.pantanal": "<defs><linearGradient id=\"vyb7\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#c92a2a\"/><stop offset=\".6\" stop-color=\"#ff922b\"/><stop offset=\"1\" stop-color=\"#ffe066\"/></linearGradient></defs><rect width=\"440\" height=\"96\" fill=\"url(#vyb7)\"/><circle cx=\"220\" cy=\"92\" r=\"26\" fill=\"#fff3bf\"/><rect y=\"96\" width=\"440\" height=\"54\" fill=\"#5c2b12\"/><path d=\"M0 96h440v6H0z\" fill=\"#e8590c\" opacity=\".6\"/><path d=\"M190 110h60M200 120h40\" stroke=\"#ffd8a8\" stroke-width=\"3\" opacity=\".6\"/><path d=\"M40 96V60M30 70l10-10 10 10M26 82l14-12 14 12\" stroke=\"#2b1d0e\" stroke-width=\"4\" stroke-linecap=\"round\"/><path d=\"M380 96V54M366 66l14-12 14 12M362 80l18-14 18 14\" stroke=\"#2b1d0e\" stroke-width=\"4\" stroke-linecap=\"round\"/><path d=\"M110 40l8 5 8-5M140 30l6 4 6-4M300 36l8 5 8-5\" stroke=\"#212529\" stroke-width=\"2.5\" stroke-linecap=\"round\"/>",
    "banner.noronha": "<defs><linearGradient id=\"vyb8\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#4dabf7\"/><stop offset=\"1\" stop-color=\"#d0ebff\"/></linearGradient></defs><rect width=\"440\" height=\"90\" fill=\"url(#vyb8)\"/><rect y=\"90\" width=\"440\" height=\"60\" fill=\"#1971c2\"/><path d=\"M0 90h440v14H0z\" fill=\"#3bc9db\"/><path d=\"M180 94c4-30 12-56 22-58s14 30 16 58z\" fill=\"#2b8a3e\"/><path d=\"M222 94c4-26 10-48 18-48s12 24 14 48z\" fill=\"#2f9e44\"/><path d=\"M60 94c30-14 70-18 110-8\" stroke=\"#ffe8cc\" stroke-width=\"5\" stroke-linecap=\"round\"/><path d=\"M90 120c10-4 20-4 30 0M300 128c10-4 20-4 30 0\" stroke=\"#a5d8ff\" stroke-width=\"2\" stroke-linecap=\"round\"/><path d=\"M340 112c8-8 20-8 26 0-8 2-16 6-26 0z\" fill=\"#e6f1ff\" opacity=\".8\"/><circle cx=\"380\" cy=\"26\" r=\"12\" fill=\"#fff9db\"/>",
    "banner.parintins": "<rect width=\"220\" height=\"150\" fill=\"#c92a2a\"/><rect x=\"220\" width=\"220\" height=\"150\" fill=\"#1864ab\"/><path d=\"M0 118c80-20 160-24 220-24s140 4 220 24v32H0z\" fill=\"#212529\" opacity=\".55\"/><path d=\"M110 46c-8-14-30-10-30 6 0 14 30 30 30 30s30-16 30-30c0-16-22-20-30-6z\" fill=\"#fff5f5\"/><path d=\"M330 34l9 19 21 3-15 15 4 21-19-10-19 10 4-21-15-15 21-3z\" fill=\"#e7f5ff\"/><circle cx=\"14\" cy=\"12\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"40\" cy=\"26\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"66\" cy=\"16\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"92\" cy=\"30\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"118\" cy=\"20\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"144\" cy=\"10\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"170\" cy=\"24\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"196\" cy=\"14\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"222\" cy=\"28\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"248\" cy=\"18\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"274\" cy=\"32\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"300\" cy=\"22\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"326\" cy=\"12\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"352\" cy=\"26\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"378\" cy=\"16\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"404\" cy=\"30\" r=\"2\" fill=\"#ffe066\"/><circle cx=\"430\" cy=\"20\" r=\"2\" fill=\"#ffe066\"/>",
    "banner.araucarias": "<defs><linearGradient id=\"vyb9\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#a5b4c8\"/><stop offset=\"1\" stop-color=\"#e9ecef\"/></linearGradient></defs><rect width=\"440\" height=\"150\" fill=\"url(#vyb9)\"/><path d=\"M0 120c60-16 140-20 220-8s160 10 220-4v42H0z\" fill=\"#5c7a5c\"/><path d=\"M60 130V58\" stroke=\"#3b2f2f\" stroke-width=\"4\"/><path d=\"M38 64c14-10 30-10 44 0M42 54c12-8 24-8 36 0M48 46c8-6 16-6 24 0\" stroke=\"#2f4f2f\" stroke-width=\"7\" stroke-linecap=\"round\"/><path d=\"M140 130V44\" stroke=\"#3b2f2f\" stroke-width=\"4\"/><path d=\"M118 50c14-10 30-10 44 0M122 40c12-8 24-8 36 0M128 32c8-6 16-6 24 0\" stroke=\"#2f4f2f\" stroke-width=\"7\" stroke-linecap=\"round\"/><path d=\"M250 130V60\" stroke=\"#3b2f2f\" stroke-width=\"4\"/><path d=\"M228 66c14-10 30-10 44 0M232 56c12-8 24-8 36 0M238 48c8-6 16-6 24 0\" stroke=\"#2f4f2f\" stroke-width=\"7\" stroke-linecap=\"round\"/><path d=\"M330 130V40\" stroke=\"#3b2f2f\" stroke-width=\"4\"/><path d=\"M308 46c14-10 30-10 44 0M312 36c12-8 24-8 36 0M318 28c8-6 16-6 24 0\" stroke=\"#2f4f2f\" stroke-width=\"7\" stroke-linecap=\"round\"/><path d=\"M400 130V66\" stroke=\"#3b2f2f\" stroke-width=\"4\"/><path d=\"M378 72c14-10 30-10 44 0M382 62c12-8 24-8 36 0M388 54c8-6 16-6 24 0\" stroke=\"#2f4f2f\" stroke-width=\"7\" stroke-linecap=\"round\"/><rect width=\"440\" height=\"150\" fill=\"#ffffff\" opacity=\".12\"/>",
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
  const NAMES = { "name.bioluz": "vyn-bioluz", "name.coral": "vyn-coral", "name.mare": "vyn-mare", "name.canarinho": "vyn-canarinho", "name.frevo": "vyn-frevo", "name.boto": "vyn-boto" };
  const BUBBLES = { "bubble.aquario": "vyu-aquario", "bubble.nebulosa": "vyu-nebulosa", "bubble.chita": "vyu-chita", "bubble.azulejo": "vyu-azulejo", "bubble.marajoara": "vyu-marajoara" };
  const ENTRIES = ["entry.splash", "entry.foguete", "entry.fogos", "entry.bandeirinhas"];
  const nameClass = id => has(NAMES, id) ? NAMES[id] : "";
  const bubbleClass = id => has(BUBBLES, id) ? BUBBLES[id] : "";
  function badgeHtml(id) {
    if (!has(BADGES, id)) return "";
    const b = BADGES[id];
    return '<span class="vyb" style="background:' + b.bg + ";color:" + b.fg + '">' + b.label + "</span>";
  }

  // ── entrada na cápsula (animação no bloco de quem entrou) ──
  function entry(el, id) {
    if (!el || ENTRIES.indexOf(id) < 0) return;
    try { if (window.matchMedia && matchMedia("(prefers-reduced-motion: reduce)").matches) return; } catch (e) {}
    if (document.documentElement.hasAttribute("data-calm")) return;   // v7.91: Reduzir animações (app Windows)
    const box = document.createElement("span"); box.className = "vye vye-" + id.slice(6); box.setAttribute("aria-hidden", "true");
    if (id === "entry.splash") {
      let h = '<i class="ring"></i>';
      for (let i = 0; i < 9; i++) h += '<i class="b" style="--a:' + (i * 40) + "deg;--d:" + (40 + (i % 3) * 14) + 'px"></i>';
      box.innerHTML = h;
    } else if (id === "entry.fogos") {   // v7.07: fogos de Réveillon
      const cs = ["#ffd43b", "#ff6ec7", "#22e4d6", "#f8f9fa", "#ff922b"]; let h = "";
      [[30, 35], [70, 30], [50, 60]].forEach((p, k) => { for (let i = 0; i < 10; i++) h += '<i class="f" style="left:' + p[0] + "%;top:" + p[1] + "%;--a:" + (i * 36) + "deg;--c:" + cs[(i + k) % 5] + ";animation-delay:" + (k * .25) + 's"></i>'; });
      box.innerHTML = h;
    } else if (id === "entry.bandeirinhas") {   // v7.07: arraiá
      const cs = ["#e03131", "#fab005", "#2f9e44", "#1c7ed6", "#ae3ec9", "#fd7e14"]; let h = '<span class="corda">';
      for (let i = 0; i < 9; i++) h += '<i style="border-top-color:' + cs[i % 6] + ";animation-delay:" + (i * .06) + 's"></i>';
      box.innerHTML = h + "</span>";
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
    if (id === "entry.fogos") return '<svg width="' + size + '" height="' + size + '" viewBox="0 0 100 100" fill="none" aria-hidden="true"><g stroke-linecap="round" stroke-width="3">' +
      [0, 45, 90, 135, 180, 225, 270, 315].map((a, i) => { const r = a * Math.PI / 180; return '<path d="M' + (40 + 10 * Math.cos(r)).toFixed(1) + " " + (40 + 10 * Math.sin(r)).toFixed(1) + "L" + (40 + 24 * Math.cos(r)).toFixed(1) + " " + (40 + 24 * Math.sin(r)).toFixed(1) + '" stroke="' + ["#ffd43b", "#ff6ec7", "#22e4d6", "#ff922b"][i % 4] + '"/>'; }).join("") +
      '</g><circle cx="74" cy="72" r="3" fill="#ffd43b"/><circle cx="82" cy="62" r="2" fill="#ff6ec7"/><circle cx="66" cy="82" r="2" fill="#22e4d6"/><path d="M40 98V68" stroke="#e6f1ff" stroke-width="2" stroke-dasharray="3 4"/></svg>';
    if (id === "entry.bandeirinhas") return '<svg width="' + size + '" height="' + size + '" viewBox="0 0 100 100" fill="none" aria-hidden="true"><path d="M4 26q46 26 92 0" stroke="#e9ecef" stroke-width="1.6"/>' +
      ["#e03131", "#fab005", "#2f9e44", "#1c7ed6", "#ae3ec9", "#fd7e14", "#e03131"].map((c, i) => { const x = 8 + i * 13, y = 26 + Math.sin((i + .5) / 7 * Math.PI) * 12; return '<path d="M' + x + " " + y + "h10l-5 12z" + '" fill="' + c + '"/>'; }).join("") +
      '<path d="M4 60q46 26 92 0" stroke="#e9ecef" stroke-width="1.6"/>' + ["#1c7ed6", "#fab005", "#e03131", "#2f9e44", "#fd7e14", "#ae3ec9", "#1c7ed6"].map((c, i) => { const x = 8 + i * 13, y = 60 + Math.sin((i + .5) / 7 * Math.PI) * 12; return '<path d="M' + x + " " + y + "h10l-5 12z" + '" fill="' + c + '"/>'; }).join("") + "</svg>";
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
.vyn-mare{background:linear-gradient(90deg,#22e4d6,#7c5cf6,#ff6ec7,#22e4d6);background-size:300% 100%;-webkit-background-clip:text;background-clip:text;color:transparent!important;animation:vymare 6s steps(72) infinite;will-change:transform}
@keyframes vymare{to{background-position:300% 0}}
/* v7.92: a cor anda em 12 passos por segundo (antes a cada quadro da tela: ~25% de um núcleo num chat com esses nomes) */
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
/* v7.07: Brasil */
.vyn-canarinho{background:linear-gradient(90deg,#2fbf4a,#ffdf00 55%,#2fbf4a);-webkit-background-clip:text;background-clip:text;color:transparent!important;font-weight:800}
.vyn-frevo{background:linear-gradient(90deg,#e03131,#fab005,#2f9e44,#1c7ed6,#ae3ec9,#e03131);background-size:300% 100%;-webkit-background-clip:text;background-clip:text;color:transparent!important;animation:vymare 3.5s steps(42) infinite;will-change:transform}
.vyn-boto{color:#ffc9de!important;text-shadow:0 0 6px rgba(247,131,172,.9),0 0 14px rgba(247,131,172,.45)}
.vyu-chita,.vyu-azulejo,.vyu-marajoara{display:inline-block;max-width:100%;box-sizing:border-box;padding:6px 12px;border-radius:4px 14px 14px 14px}
.vyu-chita{background:radial-gradient(circle at 10px 10px,rgba(255,212,59,.28) 3px,transparent 4px),radial-gradient(circle at 26px 22px,rgba(255,255,255,.18) 4px,transparent 5px),radial-gradient(circle at 18px 30px,rgba(47,158,68,.22) 2px,transparent 3px),rgba(201,42,42,.22);background-size:34px 34px;border:1px solid rgba(240,62,62,.6)}
.vyu-azulejo{background:linear-gradient(45deg,rgba(28,126,214,.16) 25%,transparent 25%,transparent 75%,rgba(28,126,214,.16) 75%),linear-gradient(45deg,rgba(28,126,214,.16) 25%,transparent 25%,transparent 75%,rgba(28,126,214,.16) 75%),rgba(231,245,255,.06);background-size:16px 16px;background-position:0 0,8px 8px;border:2px solid rgba(77,171,247,.7);border-radius:6px}
.vyu-marajoara{background:repeating-linear-gradient(90deg,transparent 0 10px,rgba(180,83,9,.16) 10px 12px),rgba(180,83,9,.14);border:2px solid #b45309;box-shadow:inset 0 0 0 3px rgba(0,0,0,.15),inset 0 0 0 4px rgba(245,159,0,.5)}
.vye-fogos .f{width:4px;height:14px;margin:-7px 0 0 -2px;border-radius:2px;background:var(--c);opacity:0;animation:vyfogo 1.2s ease-out forwards}
@keyframes vyfogo{0%{transform:rotate(var(--a)) translateY(0) scaleY(.4);opacity:1}100%{transform:rotate(var(--a)) translateY(-46px) scaleY(1);opacity:0}}
.vye-bandeirinhas .corda{position:absolute;left:0;right:0;top:0;display:flex;justify-content:space-around;animation:vycorda 1.6s ease-out forwards}
.vye-bandeirinhas .corda i{position:static;width:0;height:0;border-left:9px solid transparent;border-right:9px solid transparent;border-top:16px solid}
@keyframes vycorda{0%{transform:translateY(-30px);opacity:0}25%{transform:translateY(6px);opacity:1}80%{opacity:1}100%{transform:translateY(0);opacity:0}}
@media (prefers-reduced-motion:reduce){.vyn-mare,.vyn-frevo{animation:none}}
html[data-calm] .vyn-mare,html[data-calm] .vyn-frevo{animation:none}
html.vyn-js .vyn-mare,html.vyn-js .vyn-frevo{animation:none}
html[data-calm] .vyn-mare,html[data-calm] .vyn-frevo{background-position:0 0!important}
/* v7.92: Reduzir animações para TUDO nas páginas — nenhuma animação ou transição em CSS (o carregando, os pontinhos de
   "digitando", o destaque de mensagem e os efeitos de passar o mouse mudam na hora) e a rolagem pula em vez de deslizar */
html[data-calm] *,html[data-calm] *::before,html[data-calm] *::after{animation:none!important;transition:none!important;scroll-behavior:auto!important}
canvas.vy-still{object-fit:cover}
`;
  (function inject() {
    try { const sh = new CSSStyleSheet(); sh.replaceSync(CSS); document.adoptedStyleSheets = [...document.adoptedStyleSheets, sh]; return; } catch (e) {}
    const st = document.createElement("style"); st.textContent = CSS; (document.head || document.documentElement).appendChild(st);
  })();

  // v7.92: nome que anda só anda na tela, e por um relógio só. Fora da área visível (mensagens lá em cima, lista rolada) a
  // cor para; na tela, um relógio de 12 passos por segundo (o mesmo ritmo da animação em CSS) anda a cor de todos os nomes
  // visíveis juntos, e para quando nenhum está na tela. Medido no chat geral com um nome na tela: a animação em CSS pedia
  // ~36 quadros/s à página para mudar a cor 12×/s (27,6% de um núcleo); o relógio pede só os 12 (22,8%). Sem
  // IntersectionObserver, fica a animação em CSS de antes.
  (function walker() {
    if (!("IntersectionObserver" in window) || !("MutationObserver" in window)) return;
    const SEL = ".vyn-mare,.vyn-frevo";
    const STEPS = { "vyn-mare": 72, "vyn-frevo": 42 };   // passos de uma volta (6 s e 3,5 s a 12 passos/s, como no CSS)
    const root = document.documentElement;
    const reduce = window.matchMedia ? matchMedia("(prefers-reduced-motion: reduce)") : { matches: false };
    const shown = new Set();
    let timer = 0, k = 0;
    const still = () => document.hidden || reduce.matches || root.hasAttribute("data-calm") || root.classList.contains("vy-eco");
    const paint = e => { const n = e.classList.contains("vyn-frevo") ? STEPS["vyn-frevo"] : STEPS["vyn-mare"]; e.style.backgroundPosition = (k % n) * 300 / n + "% 0"; };
    const tick = () => { if (still()) return; k = (k + 1) % 504; for (const e of shown) paint(e); };   // 504 = 72 × 7 = 42 × 12
    const sync = () => {
      if (shown.size && !timer) timer = setInterval(tick, 1000 / 12);
      else if (!shown.size && timer) { clearInterval(timer); timer = 0; }
    };
    const io = new IntersectionObserver(es => {
      for (const e of es) { if (e.isIntersecting) { shown.add(e.target); paint(e.target); } else shown.delete(e.target); }
      sync();
    });
    const each = (n, f) => { if (n.nodeType !== 1) return; if (n.matches(SEL)) f(n); for (const x of n.querySelectorAll(SEL)) f(x); };
    const start = () => {
      root.classList.add("vyn-js");   // a animação em CSS sai; o relógio assume
      each(document.body, x => io.observe(x));
      new MutationObserver(ms => {
        for (const m of ms) {
          for (const n of m.removedNodes) each(n, x => { io.unobserve(x); shown.delete(x); });
          for (const n of m.addedNodes) each(n, x => io.observe(x));
        }
        sync();
      }).observe(document.body, { childList: true, subtree: true });
    };
    if (document.body) start(); else document.addEventListener("DOMContentLoaded", start);
  })();

  // v7.92: Reduzir animações para tudo — GIF/WebP animados (avatares, emojis, figurinhas, GIFs das mensagens) ficam parados
  // no quadro em que estavam: a imagem sai da página (imagem fora da página não anima nem é desenhada) e no lugar entra um
  // desenho dela do mesmo tamanho, com as mesmas classes e dados (clicar abre igual). Desligou: as imagens voltam e animam.
  // Liga e desliga na hora (VyItems.calm), sem reabrir a página.
  const calmImgs = (function () {
    const root = document.documentElement;
    const MAYBE = /\.(gif|webp|apng)(\?|#|$)|^data:image\/(gif|webp)|\/sticker\/|\/emoji/i;
    const SKIP = { src: 1, srcset: 1, onerror: 1, onload: 1, width: 1, height: 1, decoding: 1, loading: 1 };
    let mo = null;
    const cand = img => !img.classList.contains("mv") && !img.classList.contains("vy-keep")
      && (img.classList.contains("cemoji") || !!img.closest(".avatar") || MAYBE.test(img.currentSrc || img.src || ""));
    function freeze(img) {
      if (!img.isConnected || !cand(img)) return;
      if (!img.complete || !img.naturalWidth) { img.addEventListener("load", () => { if (root.hasAttribute("data-calm")) freeze(img); }, { once: true }); return; }
      const w = img.offsetWidth, h = img.offsetHeight;
      if (!w || !h) return;   // escondida: não é desenhada, então não anima
      const cs = getComputedStyle(img), dpr = window.devicePixelRatio || 1;
      const c = document.createElement("canvas");
      c.width = Math.max(1, Math.round(w * dpr)); c.height = Math.max(1, Math.round(h * dpr));
      try {
        const g = c.getContext("2d"), iw = img.naturalWidth, ih = img.naturalHeight;
        if (cs.objectFit === "cover") { const k = Math.max(c.width / iw, c.height / ih), dw = iw * k, dh = ih * k; g.drawImage(img, (c.width - dw) / 2, (c.height - dh) / 2, dw, dh); }
        else if (cs.objectFit === "contain") { const k = Math.min(c.width / iw, c.height / ih), dw = iw * k, dh = ih * k; g.drawImage(img, (c.width - dw) / 2, (c.height - dh) / 2, dw, dh); }
        else g.drawImage(img, 0, 0, c.width, c.height);
      } catch (e) { return; }
      for (const a of img.attributes) if (!SKIP[a.name]) c.setAttribute(a.name, a.value);
      if (img.alt) { c.setAttribute("role", "img"); c.setAttribute("aria-label", img.alt); }
      c.classList.add("vy-still");
      const st = c.style;
      st.width = w + "px"; st.height = h + "px";
      st.display = cs.display === "inline" ? "inline-block" : cs.display;
      st.verticalAlign = cs.verticalAlign; st.borderRadius = cs.borderRadius; st.margin = cs.margin;
      if (cs.position === "absolute" || cs.position === "fixed") { st.position = cs.position; st.left = cs.left; st.top = cs.top; }
      c._vyImg = img;
      img.replaceWith(c);
    }
    function scan(n) {
      if (n.nodeType !== 1) return;
      if (n.tagName === "IMG") freeze(n); else for (const x of n.querySelectorAll("img")) freeze(x);
    }
    function set(on) {
      root.toggleAttribute("data-calm", !!on);
      if (on) {
        if (!document.body) return;
        scan(document.body);
        if (!mo) { mo = new MutationObserver(ms => { for (const m of ms) for (const n of m.addedNodes) scan(n); }); mo.observe(document.body, { childList: true, subtree: true }); }
      } else {
        if (mo) { mo.disconnect(); mo = null; }
        for (const c of document.querySelectorAll("canvas.vy-still")) if (c._vyImg) c.replaceWith(c._vyImg);
      }
    }
    const boot = () => { if (root.hasAttribute("data-calm")) set(true); };
    if (document.body) boot(); else document.addEventListener("DOMContentLoaded", boot);
    return set;
  })();

  window.VyItems = { calm: calmImgs, RAR, BADGES, frameSvg, wrap, petSvg, bannerSvg, nameClass, bubbleClass, badgeHtml, entry, art, hasFrame: id => has(FRAMES, id) };
})();
