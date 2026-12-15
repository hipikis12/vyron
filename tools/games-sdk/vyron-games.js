/*! VYRON Games SDK v1 (VYRON 7.43) — inclua na página do SEU jogo: <script src="vyron-games.js"></script>
 *
 * O jogo abre dentro do VYRON numa janela isolada (iframe). Este arquivo conversa com o VYRON por postMessage,
 * só com os endereços oficiais do VYRON (confira/edite VYRON_ORIGINS abaixo).
 *
 *   const v = await VyronGames.connect();          // { ticket, me: {pid, name, avatarUrl}, instance, room, balance, allowance, canSpend, canEarn }
 *   // mande v.ticket para o SEU servidor: ele confere a assinatura (ES256) e cria a sessão do jogo
 *   VyronGames.on("participants", list => ...);     // quem está na sala de voz (quando o jogo foi aberto "com a sala")
 *   VyronGames.on("ticket", t => ...);              // passe renovado (a cada 4 min; vale 5 min)
 *   VyronGames.on("balance", b => ...);             // saldo de pérolas mudou
 *   const r = await VyronGames.confirmSpend(code);  // cobrança acima do limite: o VYRON pergunta na tela DELE → { status: "approved" | "declined" | ... }
 *   VyronGames.openAllowance();                     // abre "quanto este jogo pode gastar por dia sem perguntar"
 *   VyronGames.close();                             // volta para o catálogo
 *
 * IMPORTANTE: pérolas NUNCA pelo navegador. Quem cobra/dá é o SEU servidor, com a chave do jogo (ver README.md).
 */
(function (root) {
  "use strict";
  var VYRON_ORIGINS = ["https://vyronbr.com.br", "https://www.vyronbr.com.br"];
  var parentOrigin = null, nextId = 1, pending = {}, handlers = {}, initData = null, initWaiters = [];

  function emit(type, data) { (handlers[type] || []).slice().forEach(function (fn) { try { fn(data); } catch (e) { console.error(e); } }); }

  window.addEventListener("message", function (e) {
    if (e.source !== window.parent || VYRON_ORIGINS.indexOf(e.origin) < 0) return;   // só o VYRON, só a janela que abriu o jogo
    var m = e.data; if (!m || m.vyron !== 1) return;
    parentOrigin = e.origin;
    if (m.re != null && pending[m.re]) { var p = pending[m.re]; delete pending[m.re]; if (m.ok) p.resolve(m.data); else p.reject(new Error(m.data || "recusado")); return; }
    switch (m.type) {
      case "init":
        initData = { ticket: m.ticket, me: m.me, instance: m.instance, room: !!m.room, balance: m.balance, allowance: m.allowance, canSpend: !!m.canSpend, canEarn: !!m.canEarn };
        initWaiters.splice(0).forEach(function (w) { w(initData); });
        emit("init", initData); break;
      case "ticket": if (initData) initData.ticket = m.ticket; emit("ticket", m.ticket); break;
      case "participants": emit("participants", m.list || []); break;
      case "balance": if (initData) initData.balance = m.balance; emit("balance", m.balance); break;
      case "allowance": if (initData) initData.allowance = m.allowance; emit("allowance", m.allowance); break;
      case "spendResult": emit("spendResult", { request: m.request, status: m.status, balance: m.balance }); break;
    }
  });

  function send(type, extra, wantReply) {
    var msg = { vyron: 1, type: type };
    for (var k in extra || {}) msg[k] = extra[k];
    // antes do "init" ainda não sabemos qual endereço oficial abriu o jogo: manda para cada um (só o certo recebe)
    var targets = parentOrigin ? [parentOrigin] : VYRON_ORIGINS;
    if (!wantReply) { targets.forEach(function (o) { try { window.parent.postMessage(msg, o); } catch (e) {} }); return Promise.resolve(); }
    msg.id = nextId++;
    return new Promise(function (resolve, reject) {
      pending[msg.id] = { resolve: resolve, reject: reject };
      targets.forEach(function (o) { try { window.parent.postMessage(msg, o); } catch (e) {} });
      setTimeout(function () { if (pending[msg.id]) { delete pending[msg.id]; reject(new Error("o VYRON não respondeu")); } }, type === "confirmSpend" || type === "allowance" ? 600000 : 15000);
    });
  }

  var api = {
    /** Fora do VYRON (aberto direto no navegador) isto nunca resolve — mostre "abra pelo VYRON" depois de alguns segundos. */
    inVyron: window.parent !== window,
    connect: function () {
      if (initData) return Promise.resolve(initData);
      return new Promise(function (resolve) { initWaiters.push(resolve); send("ready", {}, false); });
    },
    on: function (type, fn) { (handlers[type] = handlers[type] || []).push(fn); return function () { handlers[type] = (handlers[type] || []).filter(function (f) { return f !== fn; }); }; },
    participants: function () { return send("participants", {}, true); },
    balance: function () { return send("balance", {}, true); },
    confirmSpend: function (code) { return send("confirmSpend", { request: String(code) }, true); },
    openAllowance: function () { return send("allowance", {}, true); },
    fullscreen: function () { return send("fullscreen", {}, true); },
    close: function () { send("close", {}, false); },
    get data() { return initData; }
  };
  root.VyronGames = api;
})(this);
