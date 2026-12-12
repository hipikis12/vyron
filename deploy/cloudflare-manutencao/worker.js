// VYRON v7.86 — Página de manutenção na Cloudflare (Worker na frente de vyronbr.com.br).
//
// O que faz:
//  • Servidor no ar: só repassa (nada muda — inclusive o tempo real/WebSocket).
//  • Servidor fora do ar (túnel caído = erro 1033/530, 502, 504, 520–527, ou sem resposta): no lugar da tela de erro da
//    Cloudflare aparece a página "VYRON em manutenção", que confere sozinha a cada 20 s e volta quando o servidor voltar.
//  • API e tempo real: respondem igual à manutenção do próprio servidor (503 + X-Vyron-Maintenance + texto), então o app
//    Windows, a web e o Android mostram o aviso de manutenção deles; /api/status diz "maintenance: true".
//  • Manutenção programada: variável MANUTENCAO = "1" no painel da Cloudflare liga a página na hora (sem derrubar nada).
//    Com CHAVE_ADMIN configurada, quem abre https://vyronbr.com.br/?passe=CHAVE passa direto (para você testar antes de
//    desligar a manutenção). Mensagem e previsão: variáveis MENSAGEM e PREVISAO ("2026-12-12T03:00:00Z").
//
// Publicar: veja MANUTENCAO-CLOUDFLARE.md (nesta pasta). Testes: node --test deploy/cloudflare-manutencao

/** Respostas da Cloudflare/origem que significam "o VYRON não está respondendo". 503 fica de fora: é do próprio VYRON
 *  (manutenção dele, ou "tente de novo" de propósito, ex.: aviso do Mercado Pago) e já vem certo. */
const DOWN = new Set([502, 504, 520, 521, 522, 523, 524, 525, 526, 527, 530]);
const BYPASS_COOKIE = "vy_passe";
const LOGO = "data:image/svg+xml;base64," + btoa(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256"><defs><linearGradient id="r" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ff3a48"/><stop offset=".55" stop-color="#d8202d"/><stop offset="1" stop-color="#7a0f18"/></linearGradient><linearGradient id="s" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#e4e7ee"/><stop offset=".6" stop-color="#9da2ad"/><stop offset="1" stop-color="#484c56"/></linearGradient><radialGradient id="bg" cx=".5" cy=".42" r=".7"><stop offset="0" stop-color="#3a1216"/><stop offset=".5" stop-color="#18181c"/><stop offset="1" stop-color="#0e0f12"/></radialGradient><pattern id="grid" width="16" height="16" patternUnits="userSpaceOnUse"><path d="M16 0H0V16" fill="none" stroke="#ff2a3a" stroke-opacity=".07" stroke-width="1"/></pattern><filter id="glow" x="-40%" y="-40%" width="180%" height="180%"><feGaussianBlur stdDeviation="11" result="b"/><feColorMatrix in="b" type="matrix" values="1 0 0 0 0.2  0 0 0 0 0  0 0 0 0 0  0 0 0 1.4 0" result="c"/><feMerge><feMergeNode in="c"/><feMergeNode in="SourceGraphic"/></feMerge></filter></defs><rect width="256" height="256" rx="56" fill="url(#bg)"/><rect width="256" height="256" rx="56" fill="url(#grid)"/><polygon filter="url(#glow)" fill="url(#r)" points="30.00,46.90 90.76,70.10 128.00,150.42 165.24,70.10 226.00,46.90 186.80,95.09 136.82,214.67 119.18,214.67 69.20,95.09"/><polygon fill="url(#s)" points="76.06,87.95 97.62,93.30 128.00,161.13 158.38,93.30 179.94,87.95 132.90,193.25 123.10,193.25"/></svg>`);

function on(v) { return /^(1|sim|true|on|yes)$/i.test(String(v || "").trim()); }

/** Comparação de tamanho fixo (não revela a chave pelo tempo). */
function same(a, b) {
  a = String(a || ""); b = String(b || "");
  if (!a || !b || a.length !== b.length) return false;
  let d = 0; for (let i = 0; i < a.length; i++) d |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return d === 0;
}

function cookie(req, name) {
  const m = (req.headers.get("Cookie") || "").match(new RegExp("(?:^|;\\s*)" + name + "=([^;]+)"));
  return m ? decodeURIComponent(m[1]) : "";
}

function esc(s) { return String(s).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]); }

/** "12/12 às 00:00 (Brasília)" — igual ao servidor. */
export function local(iso) {
  const d = new Date(iso);
  if (isNaN(d)) return "";
  const f = new Intl.DateTimeFormat("pt-BR", { timeZone: "America/Sao_Paulo", day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit", hour12: false });
  const p = Object.fromEntries(f.formatToParts(d).map(x => [x.type, x.value]));
  return `${p.day}/${p.month} às ${p.hour}:${p.minute} (Brasília)`;
}

function info(env, planned) {
  const msg = String(env.MENSAGEM || "").trim() ||
    (planned ? "Estamos atualizando o VYRON. Volta em instantes." : "O servidor do VYRON está fora do ar no momento. Já estamos cuidando disso.");
  const until = String(env.PREVISAO || "").trim();
  const when = until && !isNaN(new Date(until)) ? local(until) : "";
  return { msg: msg.slice(0, 300), until: when ? new Date(until).toISOString() : null, when };
}

const NO_STORE = { "Cache-Control": "no-store", "X-Robots-Tag": "noindex" };

export function maintenanceResponse(req, env, planned) {
  const url = new URL(req.url);
  const p = url.pathname;
  const { msg, until, when } = info(env, planned);
  const text = "VYRON em manutenção: " + msg + (when ? " Previsão de volta: " + when + "." : "");
  // os apps conferem este endereço para saber quando voltar
  if (p === "/api/status") {
    return new Response(JSON.stringify({ maintenance: true, message: msg, until, announcements: [], offline: !planned }),
      { status: 200, headers: { ...NO_STORE, "Content-Type": "application/json; charset=utf-8", "X-Vyron-Maintenance": "1" } });
  }
  // API, tempo real e arquivos: o mesmo formato da manutenção do servidor (os apps já entendem)
  const wantsHtml = (req.method === "GET" || req.method === "HEAD") && !p.startsWith("/api/") && !p.startsWith("/hubs/") &&
    ((req.headers.get("Accept") || "").includes("text/html") || p === "/" || !/\.[a-z0-9]{1,8}$/i.test(p));
  if (!wantsHtml) {
    return new Response(req.method === "HEAD" ? null : text,
      { status: 503, headers: { ...NO_STORE, "Content-Type": "text/plain; charset=utf-8", "Retry-After": "30", "X-Vyron-Maintenance": "1" } });
  }
  return new Response(req.method === "HEAD" ? null : page(msg, when, planned), {
    status: 503,
    headers: {
      ...NO_STORE, "Content-Type": "text/html; charset=utf-8", "Retry-After": "30", "X-Vyron-Maintenance": "1",
      "Content-Security-Policy": "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
      "X-Content-Type-Options": "nosniff", "Referrer-Policy": "no-referrer",
    },
  });
}

export function page(msg, when, planned) {
  return `<!doctype html>
<html lang="pt-BR">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex">
<meta name="theme-color" content="#0a0b0e">
<title>VYRON em manutenção</title>
<link rel="icon" href="${LOGO}">
<style>
:root{--bg:#0a0b0e;--panel:#141519;--text:#f2f3f5;--muted:#9aa0ab;--accent:#ff3a48;--line:#26282f}
*{box-sizing:border-box}
html,body{margin:0;height:100%}
body{display:flex;align-items:center;justify-content:center;min-height:100vh;padding:24px 16px;color:var(--text);
  font:16px/1.5 system-ui,-apple-system,"Segoe UI",Roboto,Ubuntu,sans-serif;
  background:radial-gradient(900px 500px at 50% -10%,rgba(255,58,72,.18),transparent 60%),var(--bg)}
main{width:100%;max-width:460px;text-align:center}
.logo{width:84px;height:84px;border-radius:22px;box-shadow:0 10px 40px rgba(255,58,72,.25);margin-bottom:22px}
h1{font-size:24px;margin:0 0 10px;letter-spacing:-.01em}
p{color:var(--muted);margin:0 0 14px}
.card{background:var(--panel);border:1px solid var(--line);border-radius:14px;padding:16px 18px;margin:22px 0 0;text-align:left}
.row{display:flex;align-items:center;gap:10px;color:var(--muted);font-size:14px}
.dot{width:10px;height:10px;border-radius:50%;background:#f0b232;flex:none;animation:p 1.4s ease-in-out infinite}
.ok .dot{background:#23a55a;animation:none}
@keyframes p{50%{opacity:.35}}
.when{color:var(--text);font-weight:600}
button{margin-top:18px;background:var(--accent);color:#fff;border:0;border-radius:10px;padding:11px 18px;font:600 15px system-ui,sans-serif;cursor:pointer}
button:hover{filter:brightness(1.08)}
small{display:block;margin-top:22px;color:#6b7180;font-size:12px}
@media (prefers-reduced-motion:reduce){.dot{animation:none}}
</style>
</head>
<body>
<main>
  <img class="logo" src="${LOGO}" alt="VYRON">
  <h1>${planned ? "VYRON em manutenção" : "VYRON fora do ar"}</h1>
  <p>${esc(msg)}</p>
  ${when ? `<p>Previsão de volta: <span class="when">${esc(when)}</span></p>` : ""}
  <div class="card" id="st"><div class="row"><span class="dot"></span><span id="txt">Conferindo de novo em <b id="n">20</b> s…</span></div></div>
  <button id="again" type="button">Tentar agora</button>
  <small>Suas mensagens, servidores e arquivos estão guardados. Esta página volta sozinha para o VYRON assim que ele estiver no ar.</small>
</main>
<script>
(function () {
  var left = 20, busy = false, n = document.getElementById("n"), txt = document.getElementById("txt"), st = document.getElementById("st");
  function check() {
    if (busy) return; busy = true; txt.textContent = "Conferindo…";
    fetch("/api/version", { cache: "no-store", credentials: "omit" }).then(function (r) {
      if (r.ok && !r.headers.get("X-Vyron-Maintenance")) {
        st.className = "card ok"; txt.textContent = "O VYRON voltou! Abrindo…";
        setTimeout(function () { location.reload(); }, 600); return;
      }
      wait();
    }).catch(wait);
  }
  function wait() { busy = false; left = 20; txt.innerHTML = 'Conferindo de novo em <b id="n">20</b> s…'; n = document.getElementById("n"); }
  setInterval(function () { if (busy || document.hidden) return; left--; if (n) n.textContent = String(Math.max(left, 0)); if (left <= 0) check(); }, 1000);
  document.getElementById("again").onclick = check;
  document.addEventListener("visibilitychange", function () { if (!document.hidden) check(); });
})();
</script>
</body>
</html>`;
}

export default {
  async fetch(request, env, ctx) {
    env = env || {};
    const url = new URL(request.url);

    // passe do admin durante a manutenção programada: ?passe=CHAVE grava um cookie e volta para a mesma página
    if (env.CHAVE_ADMIN && url.searchParams.has("passe")) {
      if (same(url.searchParams.get("passe"), env.CHAVE_ADMIN)) {
        url.searchParams.delete("passe");
        return new Response(null, { status: 302, headers: { ...NO_STORE, Location: url.pathname + (url.search || ""),
          "Set-Cookie": `${BYPASS_COOKIE}=${encodeURIComponent(env.CHAVE_ADMIN)}; Path=/; Max-Age=43200; Secure; HttpOnly; SameSite=Lax` } });
      }
    }
    const bypass = env.CHAVE_ADMIN && same(cookie(request, BYPASS_COOKIE), env.CHAVE_ADMIN);
    if (on(env.MANUTENCAO) && !bypass) return maintenanceResponse(request, env, true);

    let res;
    try {
      res = await fetch(request);
    } catch (e) {
      return maintenanceResponse(request, env, false);   // sem resposta da origem
    }
    if (DOWN.has(res.status) && res.status !== 101) return maintenanceResponse(request, env, false);
    return res;
  },
};
