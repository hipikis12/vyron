// VYRON — v6.1: visual Premium na versão web (mesma conta de cores do app para Windows: PremiumTheme.cs → ThemeTokens).
// As 9 cores escolhidas viram todas as variáveis de vyron.css; a fonte vai para a página inteira.
// O tema ativo fica guardado neste navegador só para não "piscar" ao abrir — quem manda é o servidor (/api/me/theme).
"use strict";
(function () {
  const KEY = "vyron.theme";
  const KEYS = ["bg", "panel", "rail", "input", "text", "textNormal", "muted", "accent", "link"];
  const LABELS = ["Fundo do chat", "Colunas (canais e membros)", "Barra de servidores", "Caixa de mensagem", "Títulos", "Texto", "Texto secundário", "Destaque (botões, seleção)", "Links"];
  const HEX = /^#[0-9a-f]{6}$/;
  const DEFAULT_FONT = '"gg sans","Segoe UI","Noto Sans",system-ui,-apple-system,Arial,sans-serif';

  const rgb = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16));
  const hex = a => "#" + a.map(v => Math.round(Math.max(0, Math.min(255, v))).toString(16).padStart(2, "0")).join("");
  const mix = (a, b, t) => { const A = rgb(a), B = rgb(b); return hex(A.map((v, i) => v + (B[i] - v) * t)); };
  const lum = h => { const [r, g, b] = rgb(h); return (r * 299 + g * 587 + b * 114) / 1000; };

  // contraste WCAG — as mesmas regras do servidor (ThemeCatalog.Validate)
  function contrast(a, b) {
    const ch = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
    const L = h => { const [r, g, bb] = rgb(h); return 0.2126 * ch(r) + 0.7152 * ch(g) + 0.0722 * ch(bb); };
    const la = L(a), lb = L(b);
    return (Math.max(la, lb) + 0.05) / (Math.min(la, lb) + 0.05);
  }
  function problem(c) {
    if (contrast(c.text, c.bg) < 4.5) return "Pouco contraste nos títulos.";
    if (contrast(c.textNormal, c.bg) < 4.5) return "Pouco contraste no texto.";
    if (contrast(c.textNormal, c.panel) < 3.5) return "Pouco contraste no texto das colunas.";
    if (contrast(c.textNormal, c.input) < 3.5) return "Pouco contraste na caixa de mensagem.";
    if (contrast(c.muted, c.bg) < 2.2) return "Pouco contraste no texto secundário.";
    return null;
  }

  function valid(t) {
    if (!t || !t.colors) return false;
    return KEYS.every(k => HEX.test(String(t.colors[k] || "").toLowerCase()));
  }

  /** Todas as variáveis de cor a partir das 9 escolhidas. */
  function vars(c) {
    const light = lum(c.bg) > 140, sec = mix(c.bg, c.text, 0.10);
    return {
      "--bg": c.bg, "--panel": c.panel, "--rail": c.rail, "--userbar": mix(c.panel, c.rail, 0.5), "--input": c.input, "--input-dark": mix(c.rail, c.bg, 0.2),
      "--hover": mix(c.bg, c.text, 0.05), "--selected": mix(c.bg, c.text, 0.08), "--msg-hover": mix(c.bg, c.text, 0.025),
      "--menu": light ? mix(c.input, c.rail, 0.3) : mix(c.rail, c.bg, 0.1), "--sep": mix(c.bg, c.text, 0.08), "--divider": mix(c.rail, "#000000", light ? 0.08 : 0.3),
      "--text": c.text, "--text-normal": c.textNormal, "--int": mix(c.muted, c.textNormal, 0.5), "--muted": c.muted, "--link": c.link,
      "--accent": c.accent, "--accent-hover": mix(c.accent, "#000000", 0.2), "--accent-light": light ? mix(c.accent, c.text, 0.25) : mix(c.accent, "#ffffff", 0.55),
      "--accent-soft": "rgba(" + rgb(c.accent).join(",") + ",.14)",
      "--secondary": sec, "--secondary-hover": mix(c.bg, c.text, 0.17), "--on-secondary": lum(sec) > 150 ? c.text : "#ffffff",
      "--accent-text": lum(c.accent) > 150 ? "#0c0d10" : "#ffffff"
    };
  }

  const NAMES = Object.keys(vars({ bg: "#000000", panel: "#000000", rail: "#000000", input: "#000000", text: "#ffffff", textNormal: "#ffffff", muted: "#888888", accent: "#ff0000", link: "#0000ff" }));
  let current = null;

  /** Aplica um tema na página (null = volta ao visual padrão do VYRON). */
  function apply(t) {
    const st = document.documentElement.style;
    NAMES.forEach(n => st.removeProperty(n));
    st.removeProperty("font-family"); st.removeProperty("color-scheme");
    current = valid(t) ? t : null;
    const meta = document.querySelector('meta[name="theme-color"]');
    if (!current) { if (meta) meta.content = (getComputedStyle(document.documentElement).getPropertyValue("--rail") || "#040a17").trim(); return; }
    const c = {}; KEYS.forEach(k => c[k] = String(current.colors[k]).toLowerCase());
    const v = vars(c);
    for (const n in v) st.setProperty(n, v[n]);
    if (current.font) st.setProperty("font-family", '"' + current.font.replace(/["\\]/g, "") + '",' + DEFAULT_FONT);
    st.setProperty("color-scheme", lum(c.bg) > 140 ? "light" : "dark");
    if (meta) meta.content = c.rail;
  }

  /** Guarda o tema ativo neste navegador (só para abrir já com ele) e aplica. */
  function use(t) {
    try { if (valid(t)) localStorage.setItem(KEY, JSON.stringify(t)); else localStorage.removeItem(KEY); } catch (e) {}
    apply(t);
  }

  // ── v7.03: tema base do VYRON (Mergulho Cósmico): Abismo (padrão), Recife, Superfície ou Clássico — vale neste aparelho ──
  const BKEY = "vyron.base";
  const BASES = [
    { id: "abismo", name: "Abismo", sub: "o padrão: azul profundo e luz ciano", c: ["#040a17", "#08162a", "#0b1c33", "#22e4d6", "#7c5cf6"] },
    { id: "recife", name: "Recife", sub: "colorido: coral e turquesa", c: ["#0b1230", "#131b45", "#18225a", "#ff7a59", "#14b8a6"] },
    { id: "superficie", name: "Superfície", sub: "claro: azul-céu e areia", c: ["#cfe6f5", "#e4f2fb", "#f6fbff", "#0a7a8f", "#6d4ae0"] },
    { id: "classico", name: "Clássico", sub: "o visual de antes (vermelho)", c: ["#0a0b0e", "#111216", "#15161b", "#e5222e", "#e5222e"] }
  ];
  function base() { try { const b = localStorage.getItem(BKEY); return BASES.some(x => x.id === b) ? b : "abismo"; } catch (e) { return "abismo"; } }
  function applyBase(b) {
    const el = document.documentElement;
    if (!b || b === "abismo") el.removeAttribute("data-base"); else el.setAttribute("data-base", b);
    if (!current) { const meta = document.querySelector('meta[name="theme-color"]'); if (meta) meta.content = (getComputedStyle(el).getPropertyValue("--rail") || "#040a17").trim(); }
  }
  function setBase(b) { if (!BASES.some(x => x.id === b)) b = "abismo"; try { localStorage.setItem(BKEY, b); } catch (e) {} applyBase(b); }
  applyBase(base());

  // abre já com o último visual usado (o servidor confirma depois de entrar)
  try { const saved = JSON.parse(localStorage.getItem(KEY) || "null"); if (saved) apply(saved); } catch (e) {}

  window.VyTheme = { KEYS, LABELS, vars, apply, use, problem, valid, contrast, get current() { return current; }, BASES, base, setBase };
})();
