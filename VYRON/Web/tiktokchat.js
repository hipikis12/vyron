/*
  v6.61 — Leitor do chat da live do TikTok (roda DENTRO da página tiktok.com/@perfil/live, na janela "Chat do TikTok").
  Caminho principal: a própria página do TikTok tem o cliente das mensagens da live (o mesmo que desenha o chat na tela);
  ele é achado pelos componentes da página e avisa cada mensagem já pronta: comentário, presente e quem começou a seguir.
  Reserva: se esse cliente não aparecer, lê as linhas do chat na tela (só os comentários; presente só pelo caminho principal).
  Não manda nada para fora: só passa nome e texto para o VYRON (chrome.webview.postMessage), que confere tudo de novo.
  Não lê cookies, conta, nem nada além do chat.
*/
(function () {
  "use strict";
  if (window.top !== window || window.__vyTikTok) return;
  if (!/(^|\.)tiktok\.com$/i.test(location.hostname)) return;   // só na página do TikTok
  window.__vyTikTok = true;

  var send = function (m) { try { window.chrome.webview.postMessage(m); } catch (e) {} };
  var clip = function (s, n) { return String(s == null ? "" : s).replace(/[\u0000-\u001f\u007f]+/g, " ").replace(/\s+/g, " ").trim().slice(0, n); };

  // ── mensagens já vistas (a página pode mandar a mesma de novo) ──
  var seen = new Set(), seenQ = [];
  function already(id) {
    if (!id) return false;
    if (seen.has(id)) return true;
    seen.add(id); seenQ.push(id);
    if (seenQ.length > 3000) seen.delete(seenQ.shift());
    return false;
  }
  function msgId(p, env) {
    var c = (p && p.common) || {};
    return String(c.msg_id || c.msgId || (env && (env.msg_id || env.msgId)) || "");
  }
  function userOf(u) {
    u = u || {};
    var handle = clip(u.display_id || u.displayId || u.unique_id || u.uniqueId || "", 40);
    return { name: clip(u.nickname || u.nick_name || u.nickName || handle, 40), handle: handle, id: String(u.id_str || u.idStr || u.id || "") };
  }
  // para o registro: só os NOMES dos campos da primeira mensagem de cada tipo (sem o conteúdo), para ajustar se o TikTok mudar
  var keysSent = {};
  function keys(kind, p) {
    if (keysSent[kind]) return;
    keysSent[kind] = 1;
    try {
      send({ t: "keys", kind: kind, top: Object.keys(p || {}).slice(0, 40), user: Object.keys((p && p.user) || {}).slice(0, 40), gift: Object.keys((p && p.gift) || {}).slice(0, 40) });
    } catch (e) {}
  }

  var stats = { chat: 0, gift: 0, follow: 0 };
  function onChat(p, env) {
    try {
      keys("chat", p);
      if (already("c" + msgId(p, env))) return;
      var u = userOf(p && p.user), text = clip(p && (p.content || p.comment || p.text), 300);
      if (!text) return;
      stats.chat++;
      send({ t: "chat", name: u.name, handle: u.handle, text: text });
    } catch (e) {}
  }

  function iconOf(g) {
    try {
      var c = [g.image, g.icon, g.giftImage, g.gift_image, g.giftPictureUrl, g.image_url];
      for (var i = 0; i < c.length; i++) {
        var x = c[i]; if (!x) continue;
        if (typeof x === "string") return x;
        var l = x.url_list || x.urlList || x.urls || x.url;
        if (typeof l === "string") return l;
        if (l && l.length) for (var j = 0; j < l.length; j++) if (typeof l[j] === "string" && /^https:\/\//.test(l[j])) return l[j];
      }
    } catch (e) {}
    return "";
  }
  // presente: os que dá para mandar em sequência ("combo") chegam várias vezes com a conta subindo; só avisa no fim
  var streaks = new Map();
  function onGift(p, env) {
    try {
      keys("gift", p);
      if (already("g" + msgId(p, env))) return;
      var g = (p && p.gift) || {}, u = userOf(p && p.user);
      var gift = clip(g.name || g.describe || p.gift_name || "", 40) || "um presente";
      var count = Math.max(1, Math.min(100000, Number(p.repeat_count || p.repeatCount || p.combo_count) || 1));
      var diamonds = Math.max(0, Math.min(1000000, Number(g.diamond_count || g.diamondCount || 0) || 0));
      var streakable = g.type === 1 || g.combo === true;
      var ended = p.repeat_end === 1 || p.repeat_end === true || p.repeatEnd === 1 || p.repeatEnd === true;
      var icon = clip(iconOf(g), 600);   // v6.71: a figurinha do presente (o app confere o endereço e baixa)
      var fire = function (n) { stats.gift++; send({ t: "gift", name: u.name, handle: u.handle, gift: gift, count: n, diamonds: diamonds, icon: icon }); };
      if (!streakable) { fire(count); return; }
      var key = String(p.group_id || p.groupId || "") + "|" + (u.id || u.name) + "|" + String(p.gift_id || p.giftId || gift);
      var s = streaks.get(key);
      if (!s) { s = { count: 0, timer: 0 }; streaks.set(key, s); }
      s.count = Math.max(s.count, count);
      clearTimeout(s.timer);
      var done = function () { streaks.delete(key); fire(s.count); };
      if (ended) done(); else s.timer = setTimeout(done, 4000);
    } catch (e) {}
  }

  function onSocial(p, env) {
    try {
      keys("social", p);
      if (already("s" + msgId(p, env))) return;
      var action = Number(p && p.action);
      var label = clip((p && p.common && (p.common.describe || (p.common.display_text && p.common.display_text.default_pattern))) || "", 120);
      if (action !== 1 && !/follow|seguiu|segui/i.test(label)) return;   // 1 = começou a seguir (3 = compartilhou)
      var u = userOf(p && p.user);
      stats.follow++;
      send({ t: "follow", name: u.name, handle: u.handle });
    } catch (e) {}
  }

  // ── caminho principal: o cliente das mensagens da página ──
  var client = null, mode = "";
  function fiberOf(el) {
    if (!el) return null;
    var k = Object.keys(el).find(function (x) { return x.indexOf("__reactFiber") === 0; });
    return k ? el[k] : null;
  }
  function findClient() {
    var roots = document.querySelectorAll('[data-e2e="chat-message"],[data-e2e="social-message"],[data-e2e="chat-room"],[data-e2e="live-chat-container"],[data-e2e="public-screen-live-chat-slot"]');
    for (var i = 0; i < roots.length && i < 8; i++) {
      var f = fiberOf(roots[i]);
      for (var d = 0; f && d < 90; d++, f = f.return) {
        var v = f.memoizedProps && f.memoizedProps.value;
        var c = v && v.imInstance;
        if (c && typeof c.on === "function" && typeof c.off === "function") return c;
      }
    }
    return null;
  }
  function attach(c) {
    if (client === c) return;
    detach();
    client = c;
    client.on("ChatMessage", onChat);
    client.on("GiftMessage", onGift);
    client.on("SocialMessage", onSocial);
    setMode("eventos");
  }
  function detach() {
    if (!client) return;
    try { client.off("ChatMessage", onChat); client.off("GiftMessage", onGift); client.off("SocialMessage", onSocial); } catch (e) {}
    client = null;
  }

  // ── reserva: as linhas do chat na tela ──
  var lastKeys = null;
  function rowOf(r) {
    var n = r.querySelector('[data-e2e="message-owner-name"]');
    var name = clip(n && (n.textContent || n.getAttribute("title")), 40), text = "";
    if (n && n.parentElement) {
      var parts = [], sib = n.parentElement.nextSibling;
      while (sib) { parts.push(sib.textContent || ""); sib = sib.nextSibling; }
      text = clip(parts.join(" "), 300);
    }
    if (!text) { text = clip(r.textContent, 300); if (name && text.indexOf(name) === 0) text = text.slice(name.length).trim(); }
    var gift = !!r.querySelector('img[src*="tiktokcdn"]') && /[x×]\s*\d+/.test(r.textContent || "");
    return { name: name, text: text, gift: gift, key: name + "\u0001" + text };
  }
  /** As linhas que entraram desde a última olhada (a lista da tela tira as de cima e põe embaixo). */
  function scanDom() {
    var items = Array.prototype.map.call(document.querySelectorAll('[data-e2e="chat-message"]'), rowOf).filter(function (x) { return x.text && !x.gift; });
    var now = items.map(function (x) { return x.key; });
    if (lastKeys === null) { lastKeys = now; return; }   // o que já estava na tela ao abrir não é lido
    var start = 0, prev = lastKeys;
    if (prev.length) {
      start = -1;
      for (var t = Math.min(3, prev.length); t >= 1 && start < 0; t--) {
        var tail = prev.slice(prev.length - t);
        for (var j = now.length - t; j >= 0; j--) {
          var ok = true;
          for (var k = 0; k < t; k++) if (now[j + k] !== tail[k]) { ok = false; break; }
          if (ok) { start = j + t; break; }
        }
      }
      if (start < 0) start = Math.max(0, items.length - 5);   // trocou tudo de uma vez: só as últimas
    }
    lastKeys = now;
    for (var i = start; i < items.length; i++) { stats.chat++; send({ t: "chat", name: items[i].name, handle: "", text: items[i].text }); }
  }

  function setMode(m) {
    if (mode === m) return;
    mode = m;
    send({ t: "status", mode: m });
  }
  var started = Date.now(), lastReport = 0;
  function tick() {
    try {
      var c = findClient();
      if (c) { attach(c); lastKeys = null; }
      else if (client && !document.querySelector('[data-e2e="chat-room"],[data-e2e="live-chat-container"],[data-e2e="chat-message"]')) { detach(); setMode("procurando"); }
      if (!client) {
        var rows = document.querySelector('[data-e2e="chat-message"],[data-e2e="chat-room"],[data-e2e="live-chat-container"]');
        if (rows && Date.now() - started > 15000) { setMode("pagina"); scanDom(); }
        else setMode(document.querySelector('[data-e2e="top-login-button"],[data-e2e="nav-login-button"]') && !rows ? "login" : "procurando");
      }
      // com o caminho principal ligado, o vídeo da live não precisa tocar aqui (economiza internet e processador)
      if (client) document.querySelectorAll("video").forEach(function (v) { try { v.muted = true; if (!v.paused) v.pause(); } catch (e) {} });
      if (Date.now() - lastReport > 30000) { lastReport = Date.now(); send({ t: "stats", chat: stats.chat, gift: stats.gift, follow: stats.follow, mode: mode }); }
    } catch (e) {}
  }
  setInterval(tick, 1000);
  window.addEventListener("beforeunload", detach);
})();
