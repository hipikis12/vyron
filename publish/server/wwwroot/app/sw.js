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
