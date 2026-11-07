/*
 * VYRON — Conector da loja (Cloudflare Worker) — v7.35
 * ---------------------------------------------------------------------------------------------
 * Para quem quer o Pix automático SEM dar nenhuma chave ao VYRON: o seu Access Token do Mercado Pago fica só aqui,
 * na SUA conta da Cloudflare. O VYRON pede o Pix e este conector avisa o VYRON quando o pagamento for aprovado.
 *
 * Como publicar (grátis, uns 5 minutos):
 *  1. Crie uma conta em dash.cloudflare.com › Workers & Pages › Create › Worker. Cole este arquivo inteiro e publique.
 *  2. Em Settings › Variables, crie como "Secret" (cifrado):
 *       MP_TOKEN        = Access Token de produção da SUA conta do Mercado Pago (APP_USR-...)
 *       VYRON_SECRET    = o segredo que o VYRON mostrou (Loja › Sistema da própria loja › Gerar segredo)
 *       VYRON_PAID_URL  = o "Endereço para avisar pago" que aparece na loja no VYRON
 *  3. No VYRON (Loja › Sistema da própria loja), coloque o endereço do worker, ex.: https://minha-loja.SEU-USUARIO.workers.dev/
 *
 * O que ele faz:
 *  • POST /     ← VYRON ("vyron.charge", assinado): cria o Pix no seu Mercado Pago e devolve { pixCode, qrBase64 }.
 *  • POST /mp   ← Mercado Pago (aviso de pagamento): confere o pagamento com o SEU token; aprovado → avisa o VYRON (assinado).
 * Segurança: só aceita pedidos do VYRON com assinatura certa (e com menos de 5 min); o aviso do Mercado Pago não é confiado —
 * o pagamento é sempre consultado de novo na API com o seu token antes de avisar o VYRON.
 */
export default {
  async fetch(req, env) {
    const url = new URL(req.url);
    if (req.method !== "POST") return new Response("VYRON conector da loja: ok", { status: 200 });
    if (url.pathname.replace(/\/+$/, "") === "/mp") return mpNotice(req, url, env);
    return charge(req, url, env);
  }
};

const enc = new TextEncoder();
async function hmac(secret, text) {
  const key = await crypto.subtle.importKey("raw", enc.encode(secret), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const sig = await crypto.subtle.sign("HMAC", key, enc.encode(text));
  return "sha256=" + [...new Uint8Array(sig)].map(b => b.toString(16).padStart(2, "0")).join("");
}
function same(a, b) { if (a.length !== b.length) return false; let r = 0; for (let i = 0; i < a.length; i++) r |= a.charCodeAt(i) ^ b.charCodeAt(i); return r === 0; }
const json = (o, s = 200) => new Response(JSON.stringify(o), { status: s, headers: { "content-type": "application/json" } });

// 1) o VYRON pede o Pix
async function charge(req, url, env) {
  const body = await req.text();
  const ts = req.headers.get("X-Vyron-Timestamp") || "", sig = req.headers.get("X-Vyron-Signature") || "";
  if (Math.abs(Date.now() / 1000 - Number(ts)) > 300) return json({ error: "hora" }, 401);
  if (!same(sig, await hmac(env.VYRON_SECRET, ts + "." + body))) return json({ error: "assinatura" }, 401);
  const c = JSON.parse(body);
  if (c.event !== "vyron.charge" || !/^vyron-\d+-\d+$/.test(c.reference || "")) return json({ error: "pedido" }, 400);
  const mp = await fetch("https://api.mercadopago.com/v1/payments", {
    method: "POST",
    headers: { authorization: "Bearer " + env.MP_TOKEN, "content-type": "application/json", "X-Idempotency-Key": c.reference + "-" + c.nonce },
    body: JSON.stringify({
      transaction_amount: Number(c.amount), description: c.description, payment_method_id: "pix", external_reference: c.reference,
      notification_url: url.origin + "/mp",
      payer: { email: "comprador." + c.reference + "@" + url.hostname },   // o e-mail do comprador não passa pelo VYRON
      date_of_expiration: new Date(Date.now() + 24 * 3600 * 1000).toISOString()
    })
  });
  if (!mp.ok) return json({ error: "mercadopago " + mp.status }, 502);
  const p = await mp.json();
  const td = (p.point_of_interaction || {}).transaction_data || {};
  return json({ pixCode: td.qr_code, qrBase64: td.qr_code_base64 || "" });
}

// 2) o Mercado Pago avisa → confere com o SEU token → avisa o VYRON
async function mpNotice(req, url, env) {
  let id = url.searchParams.get("data.id") || url.searchParams.get("id");
  try { const b = await req.json(); id = id || (b.data && b.data.id); } catch (e) {}
  if (!id || !/^\d+$/.test(String(id))) return json({ ok: true });
  const r = await fetch("https://api.mercadopago.com/v1/payments/" + id, { headers: { authorization: "Bearer " + env.MP_TOKEN } });
  if (!r.ok) return json({ ok: true });
  const p = await r.json();
  if (p.status !== "approved" || !/^vyron-\d+-\d+$/.test(p.external_reference || "")) return json({ ok: true });
  const ts = String(Math.floor(Date.now() / 1000));
  const body = JSON.stringify({ reference: p.external_reference, amountCents: Math.round(Number(p.transaction_amount) * 100), timestamp: Number(ts), nonce: "mp-" + id });
  const v = await fetch(env.VYRON_PAID_URL, { method: "POST", headers: { "content-type": "application/json", "X-Vyron-Timestamp": ts, "X-Vyron-Signature": await hmac(env.VYRON_SECRET, ts + "." + body) }, body });
  return json({ ok: v.ok || v.status === 409 });   // 409 = o VYRON já tinha recebido este aviso
}
