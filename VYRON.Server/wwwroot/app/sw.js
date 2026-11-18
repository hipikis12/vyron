// VYRON v6.7 — torna a versão web instalável (celular, Mac, Linux, Windows).
// Não guarda páginas nem dados em cache: tudo vem sempre do servidor (sem versão velha presa no aparelho).
// Sem internet, a abertura do app mostra um aviso em vez da página de erro do navegador.
// v6.87: guarda no aparelho SÓ os scripts, estilos e imagens com versão no endereço (?v=6870) — eles nunca mudam:
// versão nova = endereço novo. Abrir o VYRON passa a baixar só a página (index.html); o resto sai do aparelho.
// Páginas, API, anexos, login e qualquer coisa sem ?v= continuam vindo sempre do servidor.
"use strict";
const STATIC = "vyron-static-v1";
// v7.53: o cache de arquivos só funciona com o aceite de cookies/armazenamento (a página avisa por mensagem; o sinal fica guardado no aparelho).
const FLAG = "vyron-consent-v1";
async function consentOk() { try { return !!(await caches.match("/__consent", { cacheName: FLAG })); } catch (e) { return false; } }
self.addEventListener("message", e => {
  const d = e.data;
  if (!d || d.type !== "vyron-consent") return;
  e.waitUntil((async () => {
    try {
      if (d.all === true) { const c = await caches.open(FLAG); await c.put("/__consent", new Response("1")); }
      else { await caches.delete(FLAG); await caches.delete(STATIC); }
    } catch (x) {}
  })());
});
self.addEventListener("install", () => self.skipWaiting());
self.addEventListener("activate", e => e.waitUntil((async () => {
  for (const k of await caches.keys()) if (k !== STATIC && k !== FLAG && k !== "vyron-share") await caches.delete(k);   // caches de versões antigas do service worker
  await self.clients.claim();
})()));

/** Só arquivos do próprio site, em /app/ ou /shared/, com ?v= e sem mais nada no endereço. */
function versioned(req) {
  if (req.method !== "GET") return null;
  let u; try { u = new URL(req.url); } catch (e) { return null; }
  if (u.origin !== self.location.origin || !/^\/(app|shared)\//.test(u.pathname) || u.pathname.endsWith("/sw.js")) return null;
  const keys = [...u.searchParams.keys()];
  if (keys.length !== 1 || keys[0] !== "v" || !/^[0-9A-Za-z._-]{1,20}$/.test(u.searchParams.get("v"))) return null;
  if (!/\.(js|css|png|svg|webp|jpg|ico|woff2|wasm|json|mp3|ogg)$/i.test(u.pathname)) return null;
  return u;
}
async function fromCache(req, u) {
  if (!(await consentOk())) return fetch(req);   // sem aceite: nada vai para o cache
  let c;
  try { c = await caches.open(STATIC); } catch (e) { return fetch(req); }   // sem armazenamento (modo anônimo): direto
  const hit = await c.match(req);
  if (hit) return hit;
  const resp = await fetch(req);
  if (resp.ok && resp.status === 200 && resp.type === "basic") {
    const copy = resp.clone();
    (async () => {
      try {
        await c.put(req, copy);
        // a versão anterior do mesmo arquivo não serve mais: sai do aparelho
        for (const k of await c.keys()) { const ku = new URL(k.url); if (ku.pathname === u.pathname && ku.search !== u.search) await c.delete(k); }
      } catch (e) {}
    })();
  }
  return resp;
}
// ── v7.54: "Compartilhar" de outro app para o VYRON instalado pelo Chrome (share_target do manifest.json) ──
// Guarda o que veio só neste aparelho (cache "vyron-share") e abre o VYRON, que mostra "Enviar para…". Nada vai para o
// servidor antes de a pessoa escolher o destino e tocar em Enviar.
async function takeShare(req) {
  try {
    const form = await req.formData();
    await caches.delete("vyron-share");
    const c = await caches.open("vyron-share");
    const files = [];
    for (const f of form.getAll("files").slice(0, 10)) {
      if (!f || typeof f === "string" || !f.size || f.size > 500 * 1048576) continue;
      const i = files.length;
      await c.put("/__share/f/" + i, new Response(f, { headers: { "Content-Type": f.type || "application/octet-stream" } }));
      files.push({ i, name: String(f.name || "arquivo").slice(0, 120), type: f.type || "" });
    }
    const str = k => { const v = form.get(k); return typeof v === "string" ? v.slice(0, 4000) : ""; };
    await c.put("/__share/meta", new Response(JSON.stringify({ files, title: str("title"), text: str("text"), url: str("url") }), { headers: { "Content-Type": "application/json" } }));
  } catch (x) {}
  return Response.redirect("/app/?share=1", 303);
}

self.addEventListener("fetch", e => {
  if (e.request.method === "POST" && new URL(e.request.url).pathname === "/app/compartilhar") { e.respondWith(takeShare(e.request)); return; }
  const u = versioned(e.request);
  if (u) { e.respondWith(fromCache(e.request, u)); return; }
  if (e.request.mode !== "navigate") return;   // só a abertura da página; o resto segue direto
  e.respondWith(fetch(e.request).catch(() => new Response(
    '<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>VYRON</title>' +
    '<body style="margin:0;height:100vh;display:flex;align-items:center;justify-content:center;background:#0a0b0e;color:#dbdee1;font-family:Segoe UI,Arial,sans-serif;text-align:center">' +
    '<div><h2 style="color:#fff">Sem conexão</h2><p>Confira a internet e tente de novo.</p><p><a href="/app/" style="color:#00a8fc">Tentar de novo</a></p></div></body>',
    { status: 503, headers: { "Content-Type": "text/html; charset=utf-8" } })));
});

// ── v6.22: notificações push (aviso de sala de voz com o VYRON fechado) ──
// Com o VYRON aberto e na frente, a própria página avisa — aqui não mostra de novo.
self.addEventListener("push", e => {
  let d = {};
  try { d = e.data ? e.data.json() : {}; } catch (x) { d = { title: "VYRON", body: e.data ? e.data.text() : "" }; }
  e.waitUntil((async () => {
    const wins = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
    if (d.kind !== "test" && wins.some(w => w.visibilityState === "visible" && w.focused)) return;
    if (d.kind === "call") {   // v7.42: chamada com o VYRON fechado — Atender abre o VYRON já atendendo
      await self.registration.showNotification(d.title || "VYRON", {
        body: d.body || "", icon: "/shared/apple-touch-icon.png", badge: "/shared/apple-touch-icon.png",
        tag: "call-" + (d.conversationId || 0), renotify: true, requireInteraction: true, vibrate: [600, 400, 600, 400, 600],
        data: { kind: "call", url: d.url || "/app/", callId: d.callId || "", conversationId: d.conversationId || 0, until: d.until || 0 },
        actions: [{ action: "answer", title: "Atender" }, { action: "decline", title: "Recusar" }]
      });
      return;
    }
    await self.registration.showNotification(d.title || "VYRON", {
      body: d.body || "", icon: "/shared/apple-touch-icon.png", badge: "/shared/apple-touch-icon.png",
      tag: d.channelId ? "voice-" + d.channelId : d.kind === "missed" ? "call-" + (d.conversationId || 0) : (d.kind || "vyron"), renotify: true,
      data: { url: d.url || "/app/", serverId: d.serverId || 0, channelId: d.channelId || 0 },
      actions: d.kind === "voice" ? [{ action: "join", title: "Entrar" }] : []
    });
  })());
});
self.addEventListener("notificationclick", e => {
  e.notification.close();
  const d = e.notification.data || {};
  if (d.kind === "call") {   // v7.42
    e.waitUntil((async () => {
      const live = !d.until || Date.now() < d.until;
      if (e.action === "decline") {
        if (live && /^[a-f0-9]{8,32}$/.test(d.callId)) await fetch("/api/calls/" + d.callId + "/decline", { method: "POST", credentials: "same-origin",
          headers: { "Content-Type": "application/json", "X-Vyron-Version": "web-sw" }, body: JSON.stringify({ device: "web" }) }).catch(() => {});
        return;
      }
      const wins = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
      const w = wins.find(x => new URL(x.url).pathname.startsWith("/app"));
      if (w) { await w.focus(); w.postMessage({ type: "callAnswer", callId: d.callId, conversationId: d.conversationId, live }); return; }
      await self.clients.openWindow(live ? "/app/?call=" + encodeURIComponent(d.callId) + "&conv=" + (d.conversationId || 0) : "/app/#/dm/" + (d.conversationId || 0));
    })());
    return;
  }
  e.waitUntil((async () => {
    const wins = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
    const w = wins.find(x => new URL(x.url).pathname.startsWith("/app"));
    if (w) {
      await w.focus();
      if (d.serverId && d.channelId) w.postMessage({ type: "joinVoice", serverId: d.serverId, channelId: d.channelId });
      return;
    }
    await self.clients.openWindow(d.url || "/app/");
  })());
});
// o navegador trocou a inscrição sozinho: a página renova quando abrir (sem login aqui)
self.addEventListener("pushsubscriptionchange", () => {});
