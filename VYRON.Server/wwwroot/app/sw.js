// VYRON v6.7 — torna a versão web instalável (celular, Mac, Linux, Windows).
// Não guarda páginas nem dados em cache: tudo vem sempre do servidor (sem versão velha presa no aparelho).
// Sem internet, a abertura do app mostra um aviso em vez da página de erro do navegador.
"use strict";
self.addEventListener("install", () => self.skipWaiting());
self.addEventListener("activate", e => e.waitUntil(self.clients.claim()));
self.addEventListener("fetch", e => {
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
    await self.registration.showNotification(d.title || "VYRON", {
      body: d.body || "", icon: "/shared/apple-touch-icon.png", badge: "/shared/apple-touch-icon.png",
      tag: d.channelId ? "voice-" + d.channelId : (d.kind || "vyron"), renotify: true,
      data: { url: d.url || "/app/", serverId: d.serverId || 0, channelId: d.channelId || 0 },
      actions: d.kind === "voice" ? [{ action: "join", title: "Entrar" }] : []
    });
  })());
});
self.addEventListener("notificationclick", e => {
  e.notification.close();
  const d = e.notification.data || {};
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
