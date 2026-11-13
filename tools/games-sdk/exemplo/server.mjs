// VYRON 7.43 — JOGO DE EXEMPLO (servidor). Node 20+, sem dependências: node server.mjs
// Variáveis: VYRON_URL=https://vyronbr.com.br  GAME_SLUG=exemplo  VYRON_GAME_KEY=vyg_exemplo_...  PORT=8080
// Rode atrás de HTTPS (Caddy/Cloudflare): o VYRON só abre jogos em https://.
import http from "node:http";
import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";

const VYRON = (process.env.VYRON_URL || "https://vyronbr.com.br").replace(/\/$/, "");
const SLUG = process.env.GAME_SLUG || "exemplo";
const KEY = process.env.VYRON_GAME_KEY || "";            // chave do jogo: SÓ aqui no servidor, nunca na página
const PORT = +(process.env.PORT || 8080);
const here = path.dirname(new URL(import.meta.url).pathname);
const sessions = new Map();                                // sessão do jogo → { pid, name, instance, exp }

// ── passe do VYRON (JWT ES256): confere assinatura, emissor, jogo e validade ──
let jwks = { at: 0, keys: [] };
async function publicKey(kid) {
  if (Date.now() - jwks.at > 3600_000 || !jwks.keys.some(k => k.kid === kid)) {
    const r = await fetch(VYRON + "/.well-known/vyron-games-jwks.json");
    jwks = { at: Date.now(), keys: (await r.json()).keys };
  }
  const jwk = jwks.keys.find(k => k.kid === kid);
  if (!jwk) throw new Error("chave desconhecida");
  return crypto.createPublicKey({ key: jwk, format: "jwk" });
}
const b64 = s => Buffer.from(s.replace(/-/g, "+").replace(/_/g, "/"), "base64");
async function verifyTicket(token) {
  const [h, p, s] = String(token).split(".");
  if (!h || !p || !s) throw new Error("passe inválido");
  const head = JSON.parse(b64(h)), body = JSON.parse(b64(p));
  if (head.alg !== "ES256") throw new Error("algoritmo inesperado");
  const ok = crypto.verify("sha256", Buffer.from(h + "." + p), { key: await publicKey(head.kid), dsaEncoding: "ieee-p1363" }, b64(s));
  const now = Date.now() / 1000;
  if (!ok || body.iss !== "vyron" || body.aud !== SLUG || body.exp < now || (body.nbf && body.nbf > now + 5)) throw new Error("passe recusado");
  return body;   // { sub: pid, name, avatar, instance, room? }
}

// ── API do VYRON para o servidor do jogo (pérolas) ──
async function vyron(method, url, body) {
  const r = await fetch(VYRON + "/api/game-server" + url, { method, headers: { Authorization: "Bearer " + KEY, "Content-Type": "application/json" }, body: body ? JSON.stringify(body) : undefined });
  const data = await r.json().catch(() => ({}));
  return { status: r.status, data };
}

function json(res, code, obj) { res.writeHead(code, { "Content-Type": "application/json", "Cache-Control": "no-store" }); res.end(JSON.stringify(obj)); }
async function readBody(req) { let s = ""; for await (const c of req) { s += c; if (s.length > 10000) break; } try { return JSON.parse(s || "{}"); } catch { return {}; } }

http.createServer(async (req, res) => {
  try {
    const u = new URL(req.url, "http://x");
    if (req.method === "GET" && (u.pathname === "/" || u.pathname === "/index.html")) { res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" }); return res.end(fs.readFileSync(path.join(here, "index.html"))); }
    if (req.method === "GET" && u.pathname === "/vyron-games.js") { res.writeHead(200, { "Content-Type": "text/javascript" }); return res.end(fs.readFileSync(path.join(here, "..", "vyron-games.js"))); }
    if (req.method !== "POST") return json(res, 404, {});
    const b = await readBody(req);
    if (u.pathname === "/api/session") {                // a página manda o passe; o servidor confere e cria a sessão
      const t = await verifyTicket(b.ticket);
      const sid = crypto.randomBytes(18).toString("base64url");
      sessions.set(sid, { pid: t.sub, name: t.name, instance: t.instance, exp: Date.now() + 6 * 3600_000 });
      const p = await vyron("GET", "/players/" + t.sub);
      return json(res, 200, { session: sid, name: t.name, balance: p.data.balance });
    }
    const s = sessions.get(b.session);
    if (!s || s.exp < Date.now()) return json(res, 401, { error: "sessão do jogo terminou" });
    if (u.pathname === "/api/play") {                   // rodada GRÁTIS; o SERVIDOR sorteia o prêmio (o navegador não decide nada)
      const ref = b.ref && /^[a-z0-9-]{8,60}$/.test(b.ref) ? b.ref : crypto.randomUUID();
      return json(res, 200, await rodada(s, ref));
    }
    if (u.pathname === "/api/hint") {                   // COMPRA de algo fixo (uma dica) por 5 pérolas — sem sorteio no que se paga
      const ref = b.ref && /^[a-z0-9-]{8,60}$/.test(b.ref) ? b.ref : crypto.randomUUID();
      const r = await vyron("POST", "/spend", { pid: s.pid, amount: 5, ref: "dica-" + ref, reason: "dica" });
      if (r.data.status === "needs_approval") return json(res, 200, { needsApproval: true, request: r.data.request, ref });
      if (r.data.status !== "ok") return json(res, 402, { error: r.data.title || "não deu para cobrar" });
      return json(res, 200, { hint: DICA, balance: r.data.balance });
    }
    if (u.pathname === "/api/confirmed") {              // depois do "Usar pérolas" na tela do VYRON: confere e só então entrega
      const r = await vyron("GET", "/requests/" + encodeURIComponent(b.request || ""));
      if (r.data.status !== "approved") return json(res, 200, { status: r.data.status });
      return json(res, 200, { hint: DICA });
    }
    return json(res, 404, {});
  } catch (e) { json(res, 400, { error: String(e.message || e) }); }
}).listen(PORT, () => console.log("jogo de exemplo em http://127.0.0.1:" + PORT));

const DICA = "Nas rodadas de número par a sorte é a mesma — a dica é só um exemplo de compra com preço fixo 😉";
async function rodada(s, ref) {
  const win = crypto.randomInt(0, 3) === 0;              // 1 em 3 (rodada de graça)
  let balance = null;
  if (win) {
    const e = await vyron("POST", "/earn", { pid: s.pid, amount: 3, ref: "premio-" + ref, reason: "venceu a rodada" });
    balance = e.data.balance ?? null;
  }
  if (balance == null) balance = (await vyron("GET", "/players/" + s.pid)).data.balance;
  return { win, balance };
}
