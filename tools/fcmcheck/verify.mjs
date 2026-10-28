// v6.82 — confere, com o crypto do Node (independente do .NET), o que o tools/fcmcheck imprimiu.
import { createVerify } from "node:crypto";
const out = JSON.parse(await new Promise(r => { let s = ""; process.stdin.on("data", d => s += d); process.stdin.on("end", () => r(s)); }));
const fails = [];
const check = (c, m) => { console.log((c ? "ok   " : "FAIL ") + m); if (!c) fails.push(m); };
const b64u = s => Buffer.from(s.replace(/-/g, "+").replace(/_/g, "/"), "base64");

const [h, c, sig] = out.assertion.split(".");
const header = JSON.parse(b64u(h)), claims = JSON.parse(b64u(c));
check(header.alg === "RS256" && header.typ === "JWT", "cabeçalho RS256");
check(createVerify("RSA-SHA256").update(h + "." + c).verify(out.publicKey, b64u(sig)), "assinatura RS256 confere com a chave pública");
check(claims.iss === out.email, "iss = client_email");
check(claims.aud === "https://oauth2.googleapis.com/token", "aud fixo no Google (ignora token_uri do arquivo)");
check(claims.scope === "https://www.googleapis.com/auth/firebase.messaging", "escopo só do FCM");
check(claims.iat === out.iat && claims.exp - claims.iat === 3600, "validade de 1 hora");

const m = out.message.message;
check(m.token === out.token, "mensagem vai para o aparelho certo");
check(m.notification.title === "Ana" && !m.notification.body.includes("\n") && m.notification.body.length <= 240, "título e corpo (sem quebra, cortado)");
check(Object.values(m.data).every(v => typeof v === "string"), "data só com textos");
check(m.data.kind === "dm" && m.data.conversationId === "12" && m.data.messageId === "99", "data com o que abrir");
check(!("from" in m.data) && !Object.keys(m.data).some(k => k.startsWith("google")), "data sem chaves reservadas do FCM");
check(m.android.priority === "HIGH" && m.android.ttl === "3600s" && m.android.collapse_key === "dm-12", "android: prioridade, ttl e collapse_key");
const n = m.android.notification;
check(n.channel_id === "mensagens" && n.tag === "dm-12" && n.icon === "ic_stat_vyron" && n.visibility === "PRIVATE", "android: canal, etiqueta, ícone e tela bloqueada");
// v6.83: chamada só com dados (o app monta a tela de chamada mesmo fechado)
const cm = out.call.message;
check(!("notification" in cm) && !("notification" in cm.android), "chamada sem aviso pronto (só dados)");
check(cm.android.priority === "HIGH" && cm.android.ttl === "35s", "chamada com prioridade alta e 35 s");
check(cm.data.kind === "call" && cm.data.conversationId === "12" && cm.data.fromUserId === "7" && cm.data.fromName === "Ana", "chamada com quem liga e a conversa");
for (const [k, v] of Object.entries(out.checks)) check(v === true, k);
if (fails.length) { console.log("::error::fcmcheck: " + fails.join("; ")); process.exit(1); }
console.log("fcm ok");
