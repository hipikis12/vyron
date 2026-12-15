// v6.22: confere a saída do pushcheck (C#) com a biblioteca de referência do Web Push (http_ece) e o crypto do Node.
import ece from "http_ece";
import crypto from "node:crypto";
import fs from "node:fs";
const d = JSON.parse(fs.readFileSync(0, "utf8"));
const fail = m => { console.error("::error::" + m); process.exit(1); };
const ecdh = crypto.createECDH("prime256v1");
ecdh.setPrivateKey(Buffer.from(d.uaPrivate, "base64url"));
if (ecdh.getPublicKey("base64url") !== d.uaPublic) fail("chave de teste inconsistente");
const body = Buffer.from(d.body, "base64");
if (body.readUInt32BE(16) !== 4096 || body[20] !== 65 || body[21] !== 4) fail("cabeçalho aes128gcm inválido");
let out;
try { out = ece.decrypt(body, { version: "aes128gcm", privateKey: ecdh, authSecret: Buffer.from(d.auth, "base64url") }); }
catch (e) { fail("a biblioteca de referência não conseguiu decifrar: " + e.message); }
if (out.toString("utf8") !== d.payload) fail("conteúdo decifrado diferente do original");
const [h, p, s] = d.jwt.split(".");
const raw = Buffer.from(d.vapidPublic, "base64url");
const key = crypto.createPublicKey({ key: { kty: "EC", crv: "P-256", x: raw.subarray(1, 33).toString("base64url"), y: raw.subarray(33, 65).toString("base64url") }, format: "jwk" });
if (!crypto.verify("sha256", Buffer.from(h + "." + p), { key, dsaEncoding: "ieee-p1363" }, Buffer.from(s, "base64url"))) fail("assinatura VAPID inválida");
const head = JSON.parse(Buffer.from(h, "base64url").toString()), claims = JSON.parse(Buffer.from(p, "base64url").toString());
if (head.alg !== "ES256" || claims.aud !== "https://fcm.googleapis.com" || !claims.sub || claims.exp < Date.now() / 1000 + 3600 || claims.exp > Date.now() / 1000 + 86400) fail("JWT VAPID com dados errados: " + JSON.stringify(claims));
if (!d.allowed.every(Boolean)) fail("filtro de serviços de push errado: " + JSON.stringify(d.allowed));
console.log("push ok: aes128gcm decifrado pela biblioteca de referência, VAPID ES256 válido, filtro de endereços ok");
