// v7.86 — testes do Worker de manutenção (node --test deploy/cloudflare-manutencao)
import test from "node:test";
import assert from "node:assert/strict";
import worker, { local } from "./worker.js";

const B = "https://vyronbr.com.br";
function withOrigin(fn) { const old = globalThis.fetch; globalThis.fetch = fn; return () => { globalThis.fetch = old; }; }
const html = (path = "/", init = {}) => new Request(B + path, { headers: { Accept: "text/html,application/xhtml+xml" }, ...init });

test("servidor no ar: repassa a resposta sem mexer", async () => {
  const back = withOrigin(async () => new Response("ok", { status: 200, headers: { "X-Origem": "vyron" } }));
  try {
    const r = await worker.fetch(html("/app/"), {});
    assert.equal(r.status, 200); assert.equal(await r.text(), "ok"); assert.equal(r.headers.get("X-Origem"), "vyron");
  } finally { back(); }
});

for (const status of [502, 504, 520, 521, 522, 523, 524, 525, 526, 527, 530]) {
  test(`origem com ${status} (530 = túnel caído, erro 1033): página de manutenção`, async () => {
    const back = withOrigin(async () => new Response("erro", { status }));
    try {
      const r = await worker.fetch(html("/app/"), {});
      assert.equal(r.status, 503);
      assert.match(r.headers.get("Content-Type"), /text\/html/);
      assert.equal(r.headers.get("X-Vyron-Maintenance"), "1");
      assert.equal(r.headers.get("Cache-Control"), "no-store");
      const t = await r.text();
      assert.match(t, /VYRON fora do ar/);
      assert.match(t, /\/api\/version/);   // confere sozinha e volta
    } finally { back(); }
  });
}

test("origem sem resposta (exceção): página de manutenção", async () => {
  const back = withOrigin(async () => { throw new Error("connection refused"); });
  try { const r = await worker.fetch(html("/"), {}); assert.equal(r.status, 503); assert.match(await r.text(), /<title>VYRON em manutenção/); }
  finally { back(); }
});

test("503 do próprio VYRON passa como veio (manutenção dele, aviso do Mercado Pago)", async () => {
  const back = withOrigin(async () => new Response("VYRON em manutenção: atualizando", { status: 503, headers: { "X-Vyron-Maintenance": "1" } }));
  try { const r = await worker.fetch(html("/api/servers"), {}); assert.equal(r.status, 503); assert.equal(await r.text(), "VYRON em manutenção: atualizando"); }
  finally { back(); }
});

test("API com o servidor caído: 503 + X-Vyron-Maintenance + texto (como a manutenção do servidor)", async () => {
  const back = withOrigin(async () => new Response("", { status: 530 }));
  try {
    const r = await worker.fetch(new Request(B + "/api/servers", { method: "POST", body: "{}", headers: { Accept: "application/json" } }), {});
    assert.equal(r.status, 503);
    assert.equal(r.headers.get("X-Vyron-Maintenance"), "1");
    assert.equal(r.headers.get("Retry-After"), "30");
    assert.match(r.headers.get("Content-Type"), /text\/plain/);
    assert.match(await r.text(), /^VYRON em manutenção: /);
  } finally { back(); }
});

test("tempo real (/hubs) e arquivos (.js) com o servidor caído: texto, não HTML", async () => {
  const back = withOrigin(async () => new Response("", { status: 502 }));
  try {
    for (const p of ["/hubs/chat/negotiate", "/app/app.js?v=7860", "/shared/vyron.css"]) {
      const r = await worker.fetch(new Request(B + p, { headers: { Accept: "*/*" } }), {});
      assert.equal(r.status, 503, p); assert.match(r.headers.get("Content-Type"), /text\/plain/, p);
    }
  } finally { back(); }
});

test("/api/status com o servidor caído diz maintenance: true (os apps esperam e voltam sozinhos)", async () => {
  const back = withOrigin(async () => new Response("", { status: 530 }));
  try {
    const r = await worker.fetch(new Request(B + "/api/status"), {});
    assert.equal(r.status, 200);
    const j = await r.json();
    assert.equal(j.maintenance, true); assert.equal(j.offline, true); assert.deepEqual(j.announcements, []);
  } finally { back(); }
});

test("manutenção programada (MANUTENCAO=1): página na hora, sem chamar a origem; mensagem e previsão", async () => {
  let called = 0;
  const back = withOrigin(async () => { called++; return new Response("ok"); });
  try {
    const env = { MANUTENCAO: "1", MENSAGEM: "Atualizando para a 7.86 <b>", PREVISAO: "2026-12-12T03:00:00Z" };
    const r = await worker.fetch(html("/"), env);
    assert.equal(r.status, 503); assert.equal(called, 0);
    const t = await r.text();
    assert.match(t, /VYRON em manutenção<\/h1>/);
    assert.match(t, /Atualizando para a 7\.86 &lt;b&gt;/);   // sem HTML de fora
    assert.match(t, /12\/12 às 00:00 \(Brasília\)/);
    const s = await (await worker.fetch(new Request(B + "/api/status"), env)).json();
    assert.equal(s.maintenance, true); assert.equal(s.offline, false); assert.equal(s.until, "2026-12-12T03:00:00.000Z");
  } finally { back(); }
});

test("passe do admin: chave certa grava o cookie e passa; chave errada não", async () => {
  const back = withOrigin(async () => new Response("vyron de verdade"));
  try {
    const env = { MANUTENCAO: "1", CHAVE_ADMIN: "chave-de-teste-123" };
    const wrong = await worker.fetch(html("/?passe=errada"), env);
    assert.equal(wrong.status, 503);
    const ok = await worker.fetch(html("/app/?passe=chave-de-teste-123"), env);
    assert.equal(ok.status, 302); assert.equal(ok.headers.get("Location"), "/app/");
    const c = ok.headers.get("Set-Cookie");
    assert.match(c, /HttpOnly/); assert.match(c, /Secure/);
    const withCookie = await worker.fetch(html("/app/", { headers: { Accept: "text/html", Cookie: c.split(";")[0] } }), env);
    assert.equal(withCookie.status, 200); assert.equal(await withCookie.text(), "vyron de verdade");
    const badCookie = await worker.fetch(html("/app/", { headers: { Accept: "text/html", Cookie: "vy_passe=outra" } }), env);
    assert.equal(badCookie.status, 503);
  } finally { back(); }
});

test("sem CHAVE_ADMIN, ?passe= não faz nada", async () => {
  const r = await worker.fetch(html("/?passe=qualquer"), { MANUTENCAO: "sim" });
  assert.equal(r.status, 503);
});

test("HEAD com o servidor caído: 503 sem corpo", async () => {
  const back = withOrigin(async () => new Response("", { status: 530 }));
  try { const r = await worker.fetch(new Request(B + "/", { method: "HEAD" }), {}); assert.equal(r.status, 503); assert.equal(await r.text(), ""); }
  finally { back(); }
});

test("a página não depende do servidor (sem endereços externos) e tem CSP", async () => {
  const back = withOrigin(async () => new Response("", { status: 530 }));
  try {
    const r = await worker.fetch(html("/"), {});
    const t = await r.text();
    assert.doesNotMatch(t, /(src|href)="\/(shared|app)\//);
    assert.doesNotMatch(t, /(src|href)="https?:/);   // nada de fora (o servidor caído não pode ser necessário)
    assert.match(r.headers.get("Content-Security-Policy"), /default-src 'none'/);
  } finally { back(); }
});

test("data da previsão no horário de Brasília", () => {
  assert.equal(local("2026-12-12T03:00:00Z"), "12/12 às 00:00 (Brasília)");
  assert.equal(local("lixo"), "");
});
