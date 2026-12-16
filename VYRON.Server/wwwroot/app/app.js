// VYRON — versão web (v5.8). Conversa com a mesma API e o mesmo tempo real do app para Windows.
// Tudo que vem de usuários passa por esc() antes de virar HTML; nada é carregado de outros sites.
"use strict";
(function () {
  const { Session, Api, esc, fmtDate, fmtBytes, mediaUrl, pad } = window.Vy;
  // v7.25: arquivo que roda programa ao abrir (a mesma lista do servidor: SecurityPolicy.ExecutableExtensions) → aviso no chat
  const EXEC = new Set(["exe","msi","msix","msixbundle","appx","appxbundle","bat","cmd","ps1","psm1","js","jar","dll","sys","reg","apk","xapk","sh","run","appimage","deb","rpm","dmg","pkg","command","iso","img","vhd","vhdx","docm","xlsm","pptm","scr","pif","com","hta","lnk","vbs","vbe","jse","wsf","wsh","cpl","msc"]);
  // v7.29: avião de papel do botão Enviar (desenhado, não depende de fonte de emoji)
  const SEND_ICON = '<svg viewBox="0 0 24 24" width="20" height="20" aria-hidden="true"><path fill="currentColor" d="M3.4 20.4 21.5 12.6c.8-.4.8-1.5 0-1.9L3.4 2.9c-.7-.3-1.4.2-1.4.9L2 9.1c0 .5.4 1 .9 1l12.6 1.9-12.6 1.9c-.5.1-.9.5-.9 1l.01 5.3c0 .8.7 1.3 1.4 1z"/></svg>';
  const isExecFile = name => { const m = /\.([a-z0-9]+)$/i.exec(name || ""); return !!m && EXEC.has(m[1].toLowerCase()); };
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => [...(r || document).querySelectorAll(s)];
  const root = $("#root");
  const COLORS = ["#e5222e", "#757e8a", "#3ba55c", "#faa61a", "#5865f2", "#eb459e"];
  const GROUP_MS = 7 * 60 * 1000;
  const PERM = { ManageChannels: 1, ManageMessages: 2, ModerateVoice: 16, ManageServer: 64 };
  const EMOJIS = ["👍","👎","❤️","😂","😮","😢","😡","🎉","🔥","👀","🙏","👏","💯","✅","❌","🤔","😎","🥳","😅","🤣","😭","🙌","💀","🫡","🤝","⭐","🚀","🎮","🍕","☕","😍","😴",
    "😀","😃","😄","😁","😆","🙂","🙃","😉","😊","😇","🥰","😘","😋","😛","😜","🤪","🤗","🤭","🤫","🤨","😐","😑","😶","😏","😒","🙄","😬","😌","😔","😪","🤤","🤯",
    "🥵","🥶","😳","🥺","😱","😤","🤬","😈","👻","👽","🤖","💩","🙈","🙉","🙊","💔","💕","💖","💙","💚","💛","💜","🖤","👌","✌️","🤞","🤟","🤘","👋","🤙","💪","🎂"];

  const S = {
    limits: { maxUploadMB: 500, maxImageMB: 8, maxEmojiKB: 512, videoOnOwnServer: false },   // v5.10: vem de /api/config
    me: null, servers: [], serverId: null, channels: [], categories: [], members: [], voice: [], emojis: new Map(),
    unread: new Map(), dms: [], dmId: null, dm: null, channelId: null, view: "friends", friendsTab: "online",
    messages: [], byId: new Map(), hasMore: false, loadingOlder: false, replyTo: null, editing: null, typers: new Map(),
    thread: null, myPerms: 0, rtState: "disconnected", attUrls: new Map(), lastTyping: 0, acts: new Map(), newSince: 0
  };
  let rt = null;
  // v5.9: preferências deste navegador (mensagens temporárias)
  const prefs = (() => { try { return Object.assign({ expireChannel: 0, expireDm: 0 }, JSON.parse(localStorage.getItem("vyron.prefs") || "{}")); } catch (e) { return { expireChannel: 0, expireDm: 0 }; } })();
  const savePrefs = () => { try { localStorage.setItem("vyron.prefs", JSON.stringify(prefs)); } catch (e) {} };

  // ── utilidades ─────────────────────────────────────────────
  function toast(text, ok) {
    if (window.VyNative && VyNative.nativeUi && VyNative.nativeUi.on) VyNative.nativeUi.toast(text);   // v7.61: telas nativas na frente
    const t = document.createElement("div"); t.className = "toast" + (ok ? " ok" : ""); t.textContent = text;
    $("#toasts").appendChild(t); setTimeout(() => t.remove(), 4500);
  }
  const color = id => COLORS[((id % 6) + 6) % 6];
  /**
   * v6.88: esqueleto no formato do que vai aparecer (no lugar de "Carregando...").
   * kind: "msgs" (mensagens), "list" (canais, amigos, membros) ou "block" (linhas de texto). Larguras variadas e fixas
   * por posição (não pisca diferente a cada vez).
   */
  function skel(kind, n) {
    const W = [72, 46, 88, 58, 80, 40, 66, 92, 52, 76];
    let h = '<div class="skel" role="status" aria-label="Carregando">';
    for (let i = 0; i < (n || (kind === "msgs" ? 6 : kind === "list" ? 7 : 3)); i++) {
      const w = W[i % W.length];
      if (kind === "msgs") h += '<div class="skel-msg"><i class="sk c"></i><div class="tx"><i class="sk h" style="width:' + Math.round(w / 3 + 12) + '%"></i><i class="sk l" style="width:' + w + '%"></i>' + (i % 3 === 1 ? '<i class="sk l" style="width:' + Math.round(w * 0.6) + '%"></i>' : "") + "</div></div>";
      else if (kind === "list") h += '<div class="skel-row"><i class="sk c"></i><i class="sk l" style="width:' + Math.round(w * 0.7) + '%"></i></div>';
      else h += '<i class="sk l" style="width:' + w + '%"></i>';
    }
    return h + "</div>";
  }
  const skelBlock = n => skel("block", n).replace('class="skel"', 'class="skel skel-block"');
  /** v6.90: app Android — tela sensível (sem prints nem miniatura nos recentes) */
  const secure = (on, why) => { if (window.VyNative && VyNative.isApp) VyNative.secure(on, why); };
  /**
   * v7.78: foto/vídeo de VISUALIZAÇÃO ÚNICA também na página (web e app). Sem prévia; abre UMA vez por pessoa (o servidor
   * entrega e marca); fica só na memória (blob apagado ao fechar), sem baixar nem salvar; no app a tela fica protegida (sem
   * print nem gravação). Quem enviou não abre de novo. O vídeo fecha sozinho quando termina.
   */
  const onceSeen = new Set();
  function onceCard(m, a) {
    const video = /^video/i.test(a.contentType || ""), me = S.me && S.me.id, mine = m.userId === me;
    const seen = a.gone || onceSeen.has(a.id) || (Array.isArray(a.heardBy) && a.heardBy.includes(me));
    const sub = mine ? ((a.gone || (a.heardBy || []).length) ? "Aberta" : "Enviada • ainda não aberta") : seen ? "Aberta" : "Toque para abrir • uma vez só";
    return '<button type="button" class="file-card once-card' + (seen || mine ? " used" : "") + '" data-once="' + a.id + '" data-kind="' + (video ? "v" : "i") + '"' + (mine ? ' data-mine="1"' : "") + (seen ? ' data-seen="1"' : "") + '>' +
      '<span class="once-ico">1</span><div><b>' + (video ? "🎬 Vídeo" : "📷 Foto") + '</b><div class="muted small">' + sub + "</div></div></button>";
  }
  document.addEventListener("click", async e => {
    const b = e.target.closest && e.target.closest("[data-once]"); if (!b) return;
    e.preventDefault(); e.stopPropagation();
    if (b.dataset.mine) { toast("A visualização única é para quem recebe: quem enviou não abre de novo."); return; }
    if (b.dataset.seen) { toast("Você já abriu. Visualização única não abre de novo."); return; }
    if (b.disabled) return; b.disabled = true;
    const id = +b.dataset.once, video = b.dataset.kind === "v";
    let blob;
    try { blob = await Api.post("/api/files/" + id + "/listen", null, { blob: true }); }
    catch (x) { toast(x.message || "Não deu para abrir."); if (x && x.status === 410) { onceSeen.add(id); b.dataset.seen = "1"; b.classList.add("used"); } b.disabled = false; return; }
    onceSeen.add(id); b.dataset.seen = "1"; b.classList.add("used");
    const sub = b.querySelector(".muted"); if (sub) sub.textContent = "Aberta";
    const url = URL.createObjectURL(blob);
    const back = document.createElement("div"); back.className = "lightbox once-view"; back.setAttribute("role", "dialog"); back.setAttribute("aria-label", "Visualização única");
    back.innerHTML = '<div class="once-top"><span>1 • visualização única</span><button type="button" class="btn sm">Fechar ✕</button></div>' +
      (video ? '<video playsinline autoplay controls controlslist="nodownload noplaybackrate" disablepictureinpicture></video>' : '<img alt="Foto de visualização única" draggable="false">');
    const el = back.querySelector(video ? "video" : "img"); el.src = url;
    const close = () => { if (!back.isConnected) return; back.remove(); try { el.removeAttribute("src"); if (video) el.load(); } catch (x) {} URL.revokeObjectURL(url); document.removeEventListener("keydown", esc); };
    const esc = ev => { if (ev.key === "Escape") close(); };
    back.querySelector(".once-top button").onclick = close;
    back.addEventListener("contextmenu", ev => ev.preventDefault());
    if (video) el.addEventListener("ended", close);   // terminou: fecha (não repete)
    document.addEventListener("keydown", esc);
    document.body.appendChild(back);
    secureWhile(back, "once");
  }, true);

  /** v6.90: protege enquanto a janela (modal) estiver aberta */
  function secureWhile(back, why) {
    secure(true, why);
    const mo = new MutationObserver(() => { if (!back.isConnected) { mo.disconnect(); secure(false, why); } });
    mo.observe(document.body, { childList: true });
  }
  function initials(n) { const p = String(n || "?").trim().split(/\s+/).filter(Boolean); if (!p.length) return "?"; return p.length === 1 ? p[0][0].toUpperCase() : p.slice(0, 2).map(x => x[0].toUpperCase()).join(""); }
  function avatar(id, name, url, cls, status) {
    const src = mediaUrl(url);
    const inner = '<div class="av ' + (cls || "") + '" style="background:' + color(id) + '">' + (src ? '<img src="' + esc(src) + '" alt="">' : esc(initials(name))) + "</div>";
    return status ? '<div class="av-wrap">' + inner + '<i class="status-dot ' + esc(status) + '"></i></div>' : inner;
  }
  // ── v7.04: itens equipados (moldura, efeito no nome, selo, bolha, mascote) ──
  const decoLive = new Map();   // quem trocou de item depois que a página carregou (DecoChanged)
  const decoOf = (uid, d) => decoLive.has(uid) ? decoLive.get(uid) : (d || null);
  const IT = () => window.VyItems;
  function decoAv(html, d, size) { return d && d.frame && IT() ? IT().wrap(html, d.frame, size) : html; }
  function decoName(d) { return d && d.name && IT() ? " " + IT().nameClass(d.name) : ""; }
  function decoBadge(d) { return d && d.badge && IT() ? " " + IT().badgeHtml(d.badge) : ""; }
  function decoChanged(uid, d) {
    decoLive.set(uid, d || null);
    const m = S.members.find(x => x.userId === uid); if (m) { m.deco = d || null; renderMembers(); }
    if (S.messages && S.messages.some(x => x.userId === uid)) renderMessages(true);
    if (window.VyVoice && VyVoice.decoChanged) VyVoice.decoChanged(uid, d);
  }
  const sameDay = (a, b) => a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();
  const hhmm = d => pad(d.getHours()) + ":" + pad(d.getMinutes());
  function stamp(d) { const t = new Date(), y = new Date(); y.setDate(t.getDate() - 1); return sameDay(d, t) ? "Hoje às " + hhmm(d) : sameDay(d, y) ? "Ontem às " + hhmm(d) : fmtDate(d); }
  const can = p => (S.myPerms & p) === p;
  const memberName = uid => { const m = S.members.find(x => x.userId === uid); return m ? m.displayName : null; };

  function modal(title, bodyHtml, buttons, opts) {
    opts = opts || {};
    const back = document.createElement("div"); back.className = "modal-back";
    back.innerHTML = '<div class="modal' + (opts.wide ? " wide" : "") + (opts.cls ? " " + opts.cls : "") + '"><div class="modal-head"><div><h2>' + esc(title) + "</h2>" + (opts.sub ? "<p>" + esc(opts.sub) + "</p>" : "") +
      '</div><button class="icon-btn" data-x title="Fechar">✕</button></div><div class="modal-body">' + bodyHtml + '</div>' + (buttons && buttons.length ? '<div class="modal-foot"></div>' : "") + "</div>";
    const close = () => { back.remove(); document.removeEventListener("keydown", onKey); };
    const onKey = e => { if (e.key === "Escape") close(); };
    document.addEventListener("keydown", onKey);
    back.addEventListener("mousedown", e => { if (e.target === back) close(); });
    $("[data-x]", back).onclick = close;
    const foot = $(".modal-foot", back);
    for (const b of buttons || []) {
      const el = document.createElement("button"); el.className = "btn " + (b.cls || ""); el.textContent = b.text;
      el.onclick = async () => { if (b.onClick) { el.disabled = true; try { const r = await b.onClick(back); if (r !== false) close(); } catch (e) { const er = $(".error-text", back); if (er) er.textContent = e.message; else toast(e.message); } finally { el.disabled = false; } } else close(); };
      foot.appendChild(el);
    }
    document.body.appendChild(back);
    const first = $("input,textarea", back); if (first) setTimeout(() => first.focus(), 30);
    back.addEventListener("keydown", e => { if (e.key === "Enter" && e.target.tagName === "INPUT") { const p = $(".modal-foot .btn.primary,.modal-foot .btn.danger", back); if (p) p.click(); } });
    return back;
  }
  function confirmBox(title, text, okText, danger) {
    return new Promise(res => {
      modal(title, "<p>" + esc(text) + "</p>", [{ text: "Cancelar", cls: "link", onClick: () => { res(false); } }, { text: okText || "Confirmar", cls: danger ? "danger" : "primary", onClick: () => { res(true); } }]);
    });
  }

  // ── entrar / criar conta ───────────────────────────────────
  // v7.77: login com Google — o que aconteceu quando não deu para entrar
  const GOOGLE_MSG = {
    cancel: "Você cancelou o login com Google.",
    state: "O login com Google venceu ou foi aberto em outra aba. Tente de novo.",
    token: "O Google não confirmou o login. Tente de novo.",
    off: "O login com Google está desligado agora.",
    unverified: "O e-mail dessa conta Google não está verificado no Google. Use outra conta ou entre com usuário e senha.",
    unconfirmed: "Já existe uma conta do VYRON com esse e-mail, mas ele ainda não foi confirmado. Entre com usuário e senha (ou use \"Esqueci a senha\"), confirme o e-mail e depois conecte o Google em Configurações › Minha conta.",
    other: "A conta do VYRON com esse e-mail já está ligada a outra conta Google.",
    taken: "Essa conta Google já está ligada a outra conta do VYRON.",
    already: "A sua conta já tem uma conta Google ligada. Desligue a atual antes.",
    disabled: "Esta conta foi desativada.",
    closed: "O cadastro de novas contas está fechado agora."
  };
  /**
   * v7.79: login com Google no APP Android. O Google não deixa entrar pelo navegador embutido do app, então o login abre numa
   * aba do Chrome. Antes, esta página cria um segredo de uso único (verificador) que nunca sai daqui — vai só o resumo (S256).
   * Na volta, o servidor manda um código de uso único para o app; trocar código + verificador cria a sessão AQUI.
   */
  const gApp = () => !!(window.VyNative && VyNative.google && VyNative.google.can);
  const b64url = bytes => btoa(String.fromCharCode.apply(null, Array.from(bytes))).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
  /** link = conectar o Google numa conta logada (o servidor dá um bilhete de 2 min, porque a aba do Chrome não tem a sessão) */
  async function googleAppStart(link, remember) {
    const ver = b64url(crypto.getRandomValues(new Uint8Array(48)));
    const ch = b64url(new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(ver))));
    try { sessionStorage.setItem("vy.gver", ver); } catch (e) {}
    window.__gver = ver;
    const path = link ? (await Api.post("/api/auth/google/link", { app: "android", appChallenge: ch })).url
      : "/api/auth/google/app?target=android&ac=" + ch + "&remember=" + (remember ? "true" : "false");
    await VyNative.google.open(path);
  }
  let gBackOn = false;
  function googleAppListen() {
    if (gBackOn || !gApp()) return; gBackOn = true;
    VyNative.google.onBack(async d => {
      let ver = window.__gver || ""; try { ver = ver || sessionStorage.getItem("vy.gver") || ""; sessionStorage.removeItem("vy.gver"); } catch (e) {}
      window.__gver = "";
      let what = d.r || "token";
      if (d.code) {
        if (!ver) what = "state";
        else try { const x = await Api.post("/api/auth/google/app-exchange", { code: d.code, verifier: ver }, { noLogout: true }); what = (x && x.result) || "token"; }
        catch (e) { what = "state"; }
      }
      // mesmo caminho da web: a página recarrega com #google=… (ok, signup, linked ou o motivo)
      location.replace(location.pathname + "#google=" + what); location.reload();
    });
  }

  /** v7.77: primeira vez com o Google — falta só o nome de usuário, a data de nascimento e os termos */
  async function showGoogleSignup() {
    let p;
    try { p = await Api.get("/api/auth/google/pending", { noLogout: true }); }
    catch (e) { showAuth("register", e.message); return; }
    secure(true, "auth");
    root.innerHTML = '<div class="auth"><form class="auth-card" novalidate><div class="brand"><div class="logo">V</div><b>VYRON</b></div>' +
      '<h1>Quase lá!</h1><p class="sub">Criando a sua conta com o Google <b>' + esc(p.email) + "</b> (o e-mail já fica confirmado).</p>" +
      '<div class="field"><label>Nome de usuário <span class="req">*</span></label><input class="input" name="username" maxlength="32" required value="' + esc(p.username || "") + '"></div>' +
      '<p class="hint">3 a 32 caracteres: letras sem acento, números, ponto ou sublinhado. É assim que te acham e te marcam (@nome).</p>' +
      '<div class="field"><label>Data de nascimento <span class="req">*</span></label><input class="input" name="birth" type="date" required max="' + new Date().toISOString().slice(0, 10) + '" min="1900-01-01"></div>' +
      '<p class="hint">Serve só para conferir a idade mínima (13 anos). Não aparece no seu perfil.</p>' +
      '<label class="check" style="margin-bottom:16px;align-items:flex-start"><input type="checkbox" name="terms" style="margin-top:3px"> <span>Li e aceito os <a href="/termos/" target="_blank" rel="noopener">Termos de uso e a Política de privacidade</a>.</span></label>' +
      '<div class="error-text"></div><button class="btn primary" type="submit">Criar conta</button>' +
      '<div class="switch">Já tem conta? <a data-go="login">Entrar com usuário e senha</a></div></form></div>';
    const form = $("form", root);
    $("[data-go]", root).onclick = () => showAuth("login");
    form.onsubmit = async e => {
      e.preventDefault();
      const f = Object.fromEntries(new FormData(form).entries()), err = $(".error-text", form), btn = $("button[type=submit]", form);
      err.textContent = "";
      if (!/^\d{4}-\d{2}-\d{2}$/.test(f.birth || "")) { err.textContent = "Informe a sua data de nascimento."; return; }
      if (!f.terms) { err.textContent = "Para criar a conta, leia e aceite os Termos de uso."; return; }
      btn.disabled = true;
      try {
        const r = await Api.post("/api/auth/google/complete", { username: (f.username || "").trim(), birthDate: f.birth, acceptTerms: true }, { noLogout: true });
        Session.save({ userId: r.userId, username: r.username }, r.remember !== false);
        await boot();
      } catch (ex) { err.textContent = ex.message; btn.disabled = false; }
    };
  }
  function showAuth(mode, msg) {
    if (rt) { rt.stop(); rt = null; }
    secure(true, "auth");   // v6.90: senha na tela
    const reg = mode === "register";
    root.innerHTML = '<div class="auth"><form class="auth-card" autocomplete="on" novalidate><div class="brand"><div class="logo">V</div><b>VYRON</b></div>' +
      "<h1>" + (reg ? "Criar uma conta" : "Boas-vindas de volta!") + '</h1><p class="sub">' + (reg ? "Leva menos de um minuto." : "Que bom te ver de novo.") + "</p>" +
      (reg
        ? '<div class="field"><label>E-mail <span class="req">*</span></label><input class="input" name="email" type="email" autocomplete="email" maxlength="254" required></div>' +
          '<div class="field"><label>Nome de usuário <span class="req">*</span></label><input class="input" name="username" autocomplete="username" maxlength="32" required></div>' +
          '<p class="hint">3 a 32 caracteres: letras sem acento, números, ponto ou sublinhado.</p>' +
          '<div class="field"><label>Data de nascimento <span class="req">*</span></label><input class="input" name="birth" type="date" autocomplete="bday" required max="' + new Date().toISOString().slice(0, 10) + '" min="1900-01-01"></div>' +
          '<p class="hint">Serve só para conferir a idade mínima (13 anos). Não aparece no seu perfil.</p>' +
          '<div class="field"><label>Senha <span class="req">*</span></label><input class="input" name="password" type="password" autocomplete="new-password" maxlength="72" required></div>' +
          '<div class="field"><label>Confirmar senha <span class="req">*</span></label><input class="input" name="password2" type="password" autocomplete="new-password" maxlength="72" required></div>' +
          '<div class="hp-trap" aria-hidden="true"><label>Site <input name="website" tabindex="-1" autocomplete="off"></label></div>'
        : '<div class="field"><label>Usuário ou e-mail <span class="req">*</span></label><input class="input" name="username" autocomplete="username" maxlength="254" required></div>' +
          '<div class="field"><label>Senha <span class="req">*</span></label><input class="input" name="password" type="password" autocomplete="current-password" maxlength="72" required></div>') +
      '<label class="check" style="margin-bottom:12px"><input type="checkbox" name="remember" checked> Manter conectado neste navegador</label>' +
      (reg ? '<label class="check" style="margin-bottom:16px;align-items:flex-start"><input type="checkbox" name="terms" style="margin-top:3px"> <span>Li e aceito os <a href="/termos/" target="_blank" rel="noopener">Termos de uso</a> do VYRON (inclui como cuidamos dos seus dados).</span></label>' : "") +
      '<div class="error-text">' + esc(msg || "") + '</div><button class="btn primary" type="submit">' + (reg ? "Criar conta" : "Entrar") + "</button>" +
      // v7.77: entrar (ou criar a conta) com o Google — só na versão web por enquanto (aparece se o servidor tiver o login com Google ligado)
      '<div class="g-or" id="gWrap" hidden><span>ou</span><button class="btn g-btn" type="button" id="gBtn"><svg viewBox="0 0 48 48" width="18" height="18" aria-hidden="true"><path fill="#EA4335" d="M24 9.5c3.5 0 6.6 1.2 9.1 3.6l6.8-6.8C35.8 2.4 30.3 0 24 0 14.6 0 6.6 5.4 2.6 13.3l7.9 6.1C12.4 13.7 17.7 9.5 24 9.5z"/><path fill="#4285F4" d="M46.5 24.5c0-1.6-.1-3.1-.4-4.5H24v9h12.7c-.6 3-2.3 5.5-4.8 7.2l7.7 6c4.5-4.2 6.9-10.3 6.9-17.7z"/><path fill="#FBBC05" d="M10.5 28.6c-.5-1.4-.8-3-.8-4.6s.3-3.2.8-4.6l-7.9-6.1C.9 16.6 0 20.2 0 24s.9 7.4 2.6 10.7l7.9-6.1z"/><path fill="#34A853" d="M24 48c6.5 0 11.9-2.1 15.9-5.8l-7.7-6c-2.1 1.4-4.9 2.3-8.2 2.3-6.3 0-11.6-4.2-13.5-9.9l-7.9 6.1C6.6 42.6 14.6 48 24 48z"/></svg> ' + (reg ? "Criar conta com Google" : "Entrar com Google") + "</button></div>" +
      '<div class="switch">' + (reg ? 'Já tem uma conta? <a data-go="login">Entrar</a>' : 'Precisa de uma conta? <a data-go="register">Cadastre-se</a>') + "</div>" +
      (reg ? "" : '<div class="switch small"><a data-forgot="1">Esqueci a senha</a></div>') +   // v6.4
      '<div class="switch small"><a href="/baixar/">Baixar o app para Windows</a> • <a href="/ajuda/" target="_blank" rel="noopener">Central de ajuda</a> • <a href="/termos/" target="_blank" rel="noopener">Termos de uso</a></div></form></div>';
    const form = $("form", root);
    if (!(window.VyNative && VyNative.isApp) || gApp()) {   // v7.77: navegador • v7.78: e o app Android (aba do Chrome)
      googleAppListen();
      Api.get("/api/auth/google/enabled", { noLogout: true }).then(g => { const w = $("#gWrap", root); if (g && g.enabled && w) w.hidden = false; }).catch(() => {});
      $("#gBtn", root).onclick = async () => {
        const b = $("#gBtn", root), err = $(".error-text", form); b.disabled = true; err.textContent = "";
        const remember = !!$("[name=remember]", form).checked;
        try {
          if (gApp()) { await googleAppStart(false, remember); setTimeout(() => { b.disabled = false; }, 4000); }
          else { const r = await Api.post("/api/auth/google/start", { remember }, { noLogout: true }); location.href = r.url; }
        }
        catch (e) { err.textContent = e.message; b.disabled = false; }
      };
    }
    const fg = $("[data-forgot]", root); if (fg) fg.onclick = () => showForgot();
    $("[data-go]", root).onclick = e => showAuth(e.target.dataset.go);
    form.onsubmit = async e => {
      e.preventDefault();
      const f = Object.fromEntries(new FormData(form).entries());
      const err = $(".error-text", form), btn = $("button[type=submit]", form);
      err.textContent = "";
      if (reg) {
        if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(f.email || "")) { err.textContent = "Informe um e-mail válido."; return; }
        if (!/^\d{4}-\d{2}-\d{2}$/.test(f.birth || "")) { err.textContent = "Informe a sua data de nascimento."; return; }
        if ((f.password || "") !== (f.password2 || "")) { err.textContent = "As senhas não são iguais."; return; }
        if (!f.terms) { err.textContent = "Para criar a conta, leia e aceite os Termos de uso."; return; }
      }
      btn.disabled = true;
      const label = btn.textContent;
      try {
        let pow = null;
        if (reg) { btn.textContent = "Confirmando que você não é um robô…"; pow = await solvePow(); }   // v6.98
        const r = await Api.post("/api/auth/" + (reg ? "register" : "login"),
          { username: (f.username || "").trim(), password: f.password || "", remember: !!f.remember, email: reg ? (f.email || "").trim() : null, acceptTerms: reg && !!f.terms, birthDate: reg ? f.birth : null,
            pow, website: reg ? (f.website || "") : null }, { noLogout: true });
        Session.save(r, !!f.remember);
        await boot();
      } catch (ex) { err.textContent = ex.message; }
      finally { btn.disabled = false; btn.textContent = label; }
    };
  }
  /**
   * v6.98: desafio anti-robô do cadastro — acha o número que deixa o SHA-256 de "desafio:número" começando com N bits
   * zero (≈1 s no celular; para quem cria contas em massa vira horas). Sem serviço de fora e sem rastrear ninguém.
   */
  async function solvePow() {
    const c = await Api.get("/api/auth/challenge");
    if (!c || !c.bits) return null;
    if (!(window.crypto && crypto.subtle)) throw new Error("Este navegador não consegue confirmar o cadastro. Use o endereço com https ou outro navegador.");
    const enc = new TextEncoder(), bits = c.bits, B = 512;
    const zeros = h => { let z = 0; for (const b of new Uint8Array(h)) { if (b === 0) { z += 8; continue; } z += Math.clz32(b) - 24; break; } return z; };
    for (let n = 0; n < 1 << 26; n += B) {
      const hs = await Promise.all(Array.from({ length: B }, (_, k) => crypto.subtle.digest("SHA-256", enc.encode(c.challenge + ":" + (n + k)))));
      const i = hs.findIndex(h => zeros(h) >= bits);
      if (i >= 0) return c.challenge + ":" + (n + i);
    }
    throw new Error("Não foi possível confirmar o cadastro. Tente de novo.");
  }

  // ── v6.4: esqueci a senha (link por e-mail) ────────────────
  function authCard(title, sub, body) {
    root.innerHTML = '<div class="auth"><form class="auth-card" novalidate><div class="brand"><div class="logo">V</div><b>VYRON</b></div><h1>' + esc(title) + '</h1><p class="sub">' + esc(sub) + "</p>" + body + "</form></div>";
    return $("form", root);
  }
  function showForgot(msg) {
    secure(true, "auth");   // v6.90
    const f = authCard("Esqueci a senha", "Digite o e-mail da sua conta. Vamos mandar um link para você criar uma senha nova.",
      '<div class="field"><label>E-mail <span class="req">*</span></label><input class="input" name="email" type="email" autocomplete="email" maxlength="254" required></div>' +
      '<div class="error-text">' + esc(msg || "") + '</div><div class="ok-text"></div><button class="btn primary" type="submit">Enviar o link</button>' +
      '<div class="switch"><a data-back="1">Voltar para o login</a></div><p class="hint" style="margin-top:12px">Sem acesso ao e-mail? Peça para a administração do VYRON gerar uma senha temporária.</p>');
    $("[data-back]", f).onclick = () => { location.hash = ""; showAuth("login"); };
    f.onsubmit = async e => {
      e.preventDefault();
      const email = f.email.value.trim(), btn = $("button[type=submit]", f);
      $(".error-text", f).textContent = ""; $(".ok-text", f).textContent = "";
      if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) { $(".error-text", f).textContent = "Informe um e-mail válido."; return; }
      btn.disabled = true;
      try { const r = await Api.post("/api/auth/forgot", { email }, { noLogout: true }); $(".ok-text", f).textContent = r.message; btn.textContent = "Enviar de novo"; }
      catch (ex) { $(".error-text", f).textContent = ex.message; }
      finally { btn.disabled = false; }
    };
  }
  function showReset(token) {
    secure(true, "auth");   // v6.90
    history.replaceState(null, "", location.pathname);   // o código sai da barra de endereço (e do histórico)
    const f = authCard("Criar uma senha nova", "Escolha uma senha forte que você não usa em outro lugar.",
      '<div class="field"><label>Senha nova <span class="req">*</span></label><input class="input" name="password" type="password" autocomplete="new-password" maxlength="72" required></div>' +
      '<div class="field"><label>Confirmar a senha <span class="req">*</span></label><input class="input" name="password2" type="password" autocomplete="new-password" maxlength="72" required></div>' +
      '<div class="error-text"></div><button class="btn primary" type="submit">Salvar a senha nova</button><div class="switch"><a data-back="1">Voltar para o login</a></div>');
    $("[data-back]", f).onclick = () => showAuth("login");
    f.onsubmit = async e => {
      e.preventDefault();
      const err = $(".error-text", f);
      if (f.password.value !== f.password2.value) { err.textContent = "As senhas não são iguais."; return; }
      try { const r = await Api.post("/api/auth/reset", { token, password: f.password.value }, { noLogout: true }); Session.clear(); showAuth("login"); toast(r.message || "Senha nova criada!", true); }
      catch (ex) { err.textContent = ex.message; }
    };
  }

  // ── início ────────────────────────────────────────────────
  /** v7.59: abre uma tela pelo endereço (#/s/servidor/canal, #/dm/id, #/inicio, #/friends, #/config/seção...) — usado pelas telas nativas */
  async function routeTo(h) {
    h = String(h || ""); S.lightBoot = false;
    if (!Session.active() || !S.me) { if (h === "#forgot" || h === "#/cadastro") { location.hash = h; location.reload(); } return; }
    document.querySelectorAll(".modal-back").forEach(x => x.remove());
    const app = document.getElementById("app"); if (app) app.classList.remove("show-side");
    let m;
    if ((m = /^#\/s\/(\d+)(?:\/(\d+))?$/.exec(h))) {
      if (!S.servers.some(x => x.id === +m[1])) await loadServers();
      if (!S.servers.some(x => x.id === +m[1])) { toast("Você não está mais nesse servidor."); return; }
      await openServer(+m[1], m[2] ? +m[2] : null);
      // v7.63: o endereço é de uma sala de voz → entra nela (antes abria só o canal de texto e não entrava na sala)
      const vc = m[2] ? S.channels.find(x => x.id === +m[2] && x.type === "Voice") : null;
      if (vc && window.VyVoice) await window.VyVoice.open(vc);
      if (!m[2] && app) app.classList.add("show-side");
    }
    else if ((m = /^#\/dm\/(\d+)(?:\/(ligar|video))?$/.exec(h))) {
      let d = S.dms.find(x => x.id === +m[1]); if (!d) { await loadDms(); d = S.dms.find(x => x.id === +m[1]); }
      if (!d) { openHome(); return; }
      await openDm(d);
      if (m[2] && window.VyCall && S.dm) window.VyCall.start(S.dm, m[2] === "video");   // v7.60: 📞/🎥 da conversa nativa
    }
    else if ((m = /^#\/config(?:\/(\w+))?$/.exec(h))) openSettings(m[1] || undefined);
    else if (h === "#/friends") openFriends();
    else if ((m = /^#\/perfil\/(\d+)$/.exec(h))) { openHome(); showProfile(+m[1]); }   // v7.62: cartão de perfil (bloquear, denunciar...)
    else if (h === "#/atividade") openActivity();
    else if (h === "#/jogos") openGames();
    else if ((m = /^#\/jogos\/([a-z0-9-]{1,40})$/.exec(h))) openGames(m[1]);   // v7.73: o catálogo nativo abre o jogo direto
    else if (h === "#/vyron") openInbox();
    else { openHome(); if (app) app.classList.add("show-side"); }
  }

  // ── v7.66: versão nova no servidor → a página (aberta há horas, ex.: por trás das telas do app) se atualiza sozinha num
  //    momento seguro: sem chamada/sala, sem envio em andamento, sem texto digitado e sem janela aberta. Antes, figurinha e
  //    outras novidades apareciam como texto até a pessoa sair e voltar. ──
  const MY_WEB = (((document.querySelector('script[src*="/app/app.js?v="]') || {}).src || "").split("v=")[1] || "").replace(/[^0-9A-Za-z._-]/g, "");
  /** v7.85: módulos pesados (Arsenal, 🕹️ Jogos, TV) só baixam quando alguém abre — a página abre mais rápido (sobretudo no celular).
   *  Mesmo endereço e a mesma versão (?v=) dos outros scripts: o CSP (script-src 'self') continua valendo. */
  const LAZY = { VyArsenal: "arsenal", VyGames: "games", VyTv: "tv" }, lazyP = {};
  function need(name) {
    if (window[name]) return Promise.resolve(window[name]);
    if (lazyP[name]) return lazyP[name];
    return lazyP[name] = new Promise((ok, fail) => {
      const sc = document.createElement("script");
      sc.src = "/app/" + LAZY[name] + ".js" + (MY_WEB ? "?v=" + MY_WEB : "");
      sc.onload = () => window[name] ? ok(window[name]) : fail(new Error("módulo"));
      sc.onerror = () => { delete lazyP[name]; sc.remove(); fail(new Error("rede")); };
      document.head.appendChild(sc);
    });
  }
  const lazyFail = '<div class="empty">Não carregou. Confira a internet e tente de novo.</div>';
  let newWeb = "", updTimer = 0;
  function busyForUpdate() {
    if ((window.VyVoice && VyVoice.channelId) || (window.VyCall && VyCall.active) || (window.VyGroupCall && VyGroupCall.active)) return true;
    if (typeof ups !== "undefined" && ups.some(u => u.state !== "done" && u.state !== "failed")) return true;
    const ta = document.getElementById("input"); if (ta && ta.value.trim()) return true;
    if (document.querySelector(".modal-back")) return true;
    if (window.VyAudioMsg && VyAudioMsg.busy && VyAudioMsg.busy()) return true;
    return false;
  }
  // v7.71: recarrega no MÁXIMO uma vez por versão nova nesta aba. Se depois de recarregar a página continuar diferente do
  // servidor (ex.: index.html com ?v= que não bate com a versão publicada, ou cache no caminho), não fica em ciclo.
  function triedUpdate() { try { return sessionStorage.getItem("vy.updTried") === newWeb; } catch (e) { return true; } }
  function reloadForUpdate() {
    if (triedUpdate()) return;
    try { sessionStorage.setItem("vy.updTried", newWeb); } catch (e) { return; }
    location.reload();
  }
  function tryUpdate() {
    if (!newWeb || busyForUpdate() || triedUpdate()) return;
    const hidden = document.visibilityState !== "visible" || (window.VyNative && VyNative.nativeUi && VyNative.nativeUi.behind);
    if (hidden) { reloadForUpdate(); return; }
    if (!document.querySelector(".upd-bar")) {   // na frente: avisa e atualiza em 20 s (ou já, tocando)
      const bar = document.createElement("div"); bar.className = "upd-bar";
      bar.innerHTML = "<span>Nova versão do VYRON — atualizando…</span><button class=\"btn sm primary\">Atualizar agora</button>";
      bar.querySelector("button").onclick = () => { try { sessionStorage.setItem("vy.updTried", newWeb); } catch (e) {} location.reload(); };
      document.body.appendChild(bar);
      setTimeout(() => { if (!busyForUpdate()) reloadForUpdate(); bar.remove(); }, 20000);
    }
  }
  async function checkWeb() {
    if (!MY_WEB || newWeb) { tryUpdate(); return; }
    try { const r = await Api.get("/api/version", { noLogout: true }); if (r && r.web && /^\d+$/.test(r.web) && r.web !== MY_WEB) { newWeb = r.web; tryUpdate(); } } catch (e) {}
  }
  function watchWeb() {
    clearInterval(updTimer); updTimer = setInterval(checkWeb, 5 * 60000);
    document.addEventListener("visibilitychange", () => { if (document.visibilityState === "visible") checkWeb(); else tryUpdate(); });
    setTimeout(checkWeb, 15000);
  }

  async function boot() {
    watchWeb();
    const rh = location.hash.match(/^#reset=([A-Za-z0-9_-]{20,100})$/);   // v6.4: link do e-mail
    if (rh) { showReset(rh[1]); return; }
    const ch = location.hash.match(/^#confirmar=([A-Za-z0-9_-]{20,100})$/);   // v7.16: confirmar o e-mail (com ou sem login)
    if (ch) {
      history.replaceState(null, "", location.pathname);
      try { const r = await Api.post("/api/auth/email/confirm", { token: ch[1] }, { noLogout: true }); setTimeout(() => toast(r.message || "E-mail confirmado!", true), 400); }
      catch (e) { setTimeout(() => toast(e.message), 400); }
    }
    // v7.77: volta do login com Google (#google=ok/linked/signup ou o motivo de não ter dado certo)
    const gh = location.hash.match(/^#google=([a-z-]+)$/);
    if (gh) {
      history.replaceState(null, "", location.pathname);
      if (gh[1] === "ok" || gh[1] === "linked") {
        try { const me = await Api.get("/api/auth/me", { noLogout: true }); if (me && me.userId) Session.save({ userId: me.userId, username: me.username }, true); } catch (e) {}
        if (gh[1] === "linked") setTimeout(() => toast("Conta Google conectada. Agora dá para entrar com ela.", true), 800);
      } else if (gh[1] === "signup") { showGoogleSignup(); return; }
      else if (!Session.active()) { showAuth("login", GOOGLE_MSG[gh[1]] || GOOGLE_MSG.token); return; }
      else setTimeout(() => toast(GOOGLE_MSG[gh[1]] || GOOGLE_MSG.token), 800);
    }
    // v7.59: entrou pela tela nativa do app Android — a sessão (cookie) é a mesma; aqui só falta saber quem é
    if (!Session.active() && window.VyNative && VyNative.isApp) {
      try { const me = await Api.get("/api/auth/me", { noLogout: true }); if (me && me.userId) Session.save({ userId: me.userId, username: me.username }, true); } catch (e) {}
    }
    if (location.hash === "#forgot" && !Session.active()) { showForgot(); return; }
    if (location.hash === "#/cadastro" && !Session.active()) { history.replaceState(null, "", location.pathname); showAuth("register"); return; }   // v7.59: "Criar conta" da tela nativa
    if (!Session.active()) { showAuth("login"); return; }
    await Session.migrate();   // v6.2: sessão antiga (token no navegador) vira cookie protegido
    if (!Session.active()) { showAuth("login", "Sua sessão terminou. Entre de novo."); return; }
    // v7.71: tudo o que a abertura precisa numa ida só (servidor antigo/manutenção: segue pedindo um por um)
    if (!/[?&]embed=/.test(location.search)) { try { Api.prime(await Api.get("/api/boot", { noLogout: true })); } catch (e) {} }   // janelas embutidas do app do Windows só precisam da conta
    try {
      const [acc, prof] = await Promise.all([Api.get("/api/auth/me"), Api.get("/api/social/me")]);
      try { S.limits = Object.assign(S.limits, await Api.get("/api/config")); } catch (e) {}   // v5.10: limites do painel
      Api.directAbove = (+S.limits.directUploadMB || 0) * 1048576;   // v7.58: servidor com R2: arquivos grandes vão direto para o armazenamento
      if (window.VyNative && VyNative.nativeVoice && VyNative.nativeVoice.setServer) VyNative.nativeVoice.setServer(!!S.limits.nativeVoice);   // v7.52
      if (window.VyNative && VyNative.nativeVoice && VyNative.nativeVoice.crashedNow) setTimeout(() => toast("⚠️ O app fechou enquanto ligava a voz nativa. Neste celular as chamadas e salas voltaram a usar o navegador do app (dá para ligar de novo em Configurações › Notificações e som)."), 2500);
      loadBilling();   // v6.0: plano da pessoa (ícone 💎 na barra)
      loadTheme();     // v6.1: visual Premium da conta
      S.me = { id: acc.userId, username: acc.username, email: acc.email || "", isAdmin: !!acc.isAdmin, displayName: prof.displayName || acc.username, avatarUrl: prof.avatarUrl || "", status: prof.status || "Online", bio: prof.bio || "",
        emailConfirmed: acc.emailConfirmed !== false, emailIssue: acc.emailIssue || "", emailIssueLabel: acc.emailIssueLabel || "", emailCanConfirm: !!acc.emailCanConfirm };   // v7.16
    } catch (e) {
      if (e.status === 401 || e.status === 403) { Session.clear(); showAuth("login", e.status === 403 ? e.message : "Sua sessão terminou. Entre de novo."); return; }
      root.innerHTML = '<div class="auth"><div class="auth-card"><div class="brand"><div class="logo">V</div><b>VYRON</b></div><p class="sub">' + esc(e.message) + '</p><button class="btn primary" id="retry">Tentar de novo</button></div></div>';
      $("#retry").onclick = boot; return;
    }
    secure(false, "auth");   // v6.90: entrou — telas de login fora
    if (/[?&]embed=arsenal\b/.test(location.search)) {   // v7.06: janela do Arsenal dentro do app para Windows (só o Arsenal)
      document.body.classList.add("embed");
      root.innerHTML = '<div id="app" class="embed-arsenal"><main class="main" id="main"></main></div>';
      const tab = (location.hash.match(/arsenal\/(loja|inventario|extrato)/) || [])[1];
      need("VyArsenal").then(m => m.open($("#main"), tab), () => { $("#main").innerHTML = lazyFail; });
      return;
    }
    const ej = /[?&]embed=jogos&s=(\d+)/.exec(location.search);
    if (ej) {   // v7.16: 🎮 Jogos do servidor dentro do app para Windows
      document.body.classList.add("embed");
      root.innerHTML = '<div id="app" class="embed-steam"><main class="main" id="main"><div class="settings"><section id="setSec"></section></div></main></div>';
      if (window.VySteam && S.limits.steam) VySteam.openServer(+ej[1], $("#setSec")); else $("#setSec").innerHTML = '<h3>🎮 Jogos</h3><p class="muted">A integração com a Steam não está disponível agora.</p>';
      return;
    }
    // v7.31: Minhas compras e a loja do servidor dentro do app para Windows
    if (/[?&]embed=compras\b/.test(location.search)) {
      document.body.classList.add("embed");
      root.innerHTML = '<div id="app" class="embed-steam"><main class="main" id="main"><div class="settings"><section id="setSec"></section></div></main></div>';
      if (window.VyShop) VyShop.purchases($("#setSec")); return;
    }
    const el = /[?&]embed=loja&s=(\d+)/.exec(location.search);
    if (el) {
      document.body.classList.add("embed");
      root.innerHTML = '<div id="app" class="embed-steam"><main class="main" id="main"><div class="settings"><section id="setSec"></section></div></main></div>';
      try { S.channels = await Api.get("/api/servers/" + el[1] + "/channels"); } catch (e) { S.channels = []; }
      if (window.VyShop) VyShop.manage($("#setSec"), +el[1]); return;
    }
    const eg = /[?&]embed=jogar\b/.test(location.search);
    if (eg) {   // v7.43: 🕹️ Jogos dentro do app para Windows (a mesma tela; a janela do app abre só isto)
      document.body.classList.add("embed");
      root.innerHTML = '<div id="app" class="embed-games"><main class="main" id="main"></main></div>';
      const qs = new URLSearchParams(location.search), gs = qs.get("g"), gc = +(qs.get("c") || 0) || null;
      need("VyGames").then(m => { if (gs) m.open($("#main"), gs, gc, { channelId: gc }); else m.catalog($("#main"), { channelId: gc }); }, () => { $("#main").innerHTML = lazyFail; });
      return;
    }
    if (/[?&]embed=steam\b/.test(location.search)) {   // v7.15: Steam dentro do app para Windows (conectar e escolher o que aparece)
      document.body.classList.add("embed");
      root.innerHTML = '<div id="app" class="embed-steam"><main class="main" id="main"><div class="settings"><section id="setSec"></section></div></main></div>';
      if (window.VySteam && S.limits.steam) VySteam.settings($("#setSec")); else $("#setSec").innerHTML = '<h3>🎮 Steam</h3><p class="muted">A integração com a Steam não está disponível agora.</p>';
      return;
    }
    renderShell();
    offerPlay();   // v7.76: Android no navegador → oferece o app da Google Play
    connectRealtime();
    loadSiteStatus();   // v6.3: avisos gerais (faixa no topo)
    await Promise.all([loadServers(), loadUnread(), loadDms(), loadInbox()]);
    loadFeedbackUnread();   // v6.18: resposta da equipe que você ainda não viu
    loadPendingCount();     // v6.89: pedidos de amizade (contador da aba Notificações)
    // volta para onde estava (endereço com #)
    const wantSteam = location.hash === "#/steam";   // v7.15 (o Início troca o endereço)
    const h = location.hash.match(/^#\/(s)\/(\d+)(?:\/(\d+))?$|^#\/dm\/(\d+)$/);
    const ent = location.hash.match(/^#\/entrar\/([a-z0-9-]{3,40})$/i);   // v7.34: "Entrar na loja" da vitrine pública
    if (ent) {
      try { const r = await Api.post("/api/invites/join", { code: ent[1] }); await loadServers(); history.replaceState(null, "", "#/s/" + r.serverId); await openServer(r.serverId); toast("Você entrou no servidor da loja.", true); }
      catch (e) { toast(e.message); await openLastServer(); }
    }
    else if (h && h[1] && S.servers.some(s => s.id === +h[2])) await openServer(+h[2], h[3] ? +h[3] : null);
    else if (h && h[4]) { const d = S.dms.find(x => x.id === +h[4]); if (d) await openDm(d); else openHome(); }
    else if (location.hash === "#/vyron") openInbox();   // v6.3
    else if (location.hash === "#/atividade") openActivity();   // v6.89
    else if (/^#\/?arsenal/.test(location.hash)) openArsenal();   // v7.04 (também a volta do Mercado Pago: #arsenal-ok)
    else if (location.hash === "#/jogos") openGames();   // v7.43
    else if (location.hash === "#/friends") openFriends();   // v6.97: Amigos tem endereço próprio
    // v7.63: atrás das telas nativas do Android a página não abre canal nem baixa mensagens (deixa a internet e o
    // processador para as telas nativas); abre quando aparecer de verdade (Voltar, versão completa, chamada)
    else if (window.VyNative && VyNative.nativeUi && VyNative.nativeUi.behind) {
      S.lightBoot = true;
      VyNative.nativeUi.onForeground(() => { if (S.lightBoot) { S.lightBoot = false; if (S.serverId === null && S.view !== "home" && !S.dmId) openLastServer().catch(() => {}); } });
    }
    else if (location.hash === "#/inicio" || !S.servers.length) openHome();   // v7.26: o Início só quando pedido (ou sem servidor)
    else await openLastServer();   // v7.26: logado → direto para os servidores (o último que você abriu)
    if (/^#\/config/.test(location.hash)) openSettings((location.hash.split("/")[2]) || undefined);   // v7.59
    // v7.59: telas nativas do Android pedem uma tela daqui (sala de voz, conversas, configurações...)
    // v7.78: continua valendo sem as telas nativas — avisos e atalhos do Android também abrem telas por aqui
    if (window.VyNative && VyNative.nativeUi && VyNative.isApp) {
      VyNative.nativeUi.onNavigate(h => { routeTo(h).catch(e => toast(e.message)); });
      if (VyNative.nativeUi.canPrefs) { VyNative.nativeUi.onCmd(d => onPrefsCmd(d).catch(e => toast(e.message))); setTimeout(publishPrefs, 2000); }   // v7.67: configurações nativas
      // v7.61: a tela nativa pediu para entrar numa sala de voz ou ligar (a conexão é feita aqui, escondida por baixo)
      if (VyNative.media && VyNative.media.can) VyNative.media.onCommand(async d => {
        try {
          if (d.action === "join") await joinFromAlert(+d.serverId, +d.channelId);
          else if (d.action === "call") {
            let dm = S.dms.find(x => x.id === +d.convId); if (!dm) { await loadDms(); dm = S.dms.find(x => x.id === +d.convId); }
            if (!dm) { toast("Conversa não encontrada."); return; }
            if (window.VyCall) await window.VyCall.start(dm, !!d.video);
          }
        } catch (e) { toast(e.message); }
        VyNative.media.tick();
      });
      setTimeout(() => { if (VyNative.nativeUi.crashedOff) toast("⚠️ O app fechou nas telas nativas e voltou para estas telas. Dá para ligar de novo em Configurações › Notificações e som."); }, 2500);
    }
    if (wantSteam) { openSettings(S.limits.steam ? "steam" : "account"); }   // v7.15: volta do "Entrar com a Steam"
    else maybeWelcome();   // v7.15: primeira vez na versão web → primeiros passos
    if (window.VyVoice && window.VyVoice.offerResume) window.VyVoice.offerResume();   // v6.14: estava numa sala → oferece voltar
    const qc = /[?&]call=([a-f0-9]{8,32})(?:&conv=(\d+))?/.exec(location.search);   // v7.42: "Atender" no aviso do navegador com o VYRON fechado
    if (qc && window.VyCall) { history.replaceState(null, "", location.pathname + location.hash); waitRealtime(10000).then(ok => { if (ok) VyCall.appAction({ action: "answer", callId: qc[1], conversationId: +(qc[2] || 0) }); }); }
    const qv = /[?&]voice=(\d+):(\d+)/.exec(location.search);   // v6.22: clicou num aviso de sala com o VYRON fechado
    if (qv) { history.replaceState(null, "", location.pathname + location.hash); joinFromAlert(+qv[1], +qv[2]); }
    if (/[?&]share=1/.test(location.search)) { history.replaceState(null, "", location.pathname + location.hash); openWebShare(); }   // v7.54: Compartilhar → app do Chrome
    if (pushOn()) pushEnable().catch(() => {});   // v6.22: renova a inscrição (o navegador pode trocar sem avisar)
    if (window.VyNative && VyNative.isApp) {   // v6.82: app Android
      VyNative.onPushAction(d => { openFromPush(d).catch(e => toast(e.message)); });
      // v6.83: "Sair" no aviso fixo da sala/chamada; o Android não deixou manter o som com a tela desligada
      VyNative.onSession({
        leave: () => { if (window.VyCall && VyCall.active) VyCall.hangup(false, "saiu pelo aviso do Android"); else if (window.VyGroupCall && VyGroupCall.active) VyGroupCall.leave("saiu pelo aviso do Android"); else if (window.VyVoice && VyVoice.channelId) VyVoice.leave(); },
        error: () => toast("O Android não deixou manter o som com a tela desligada. Deixe o VYRON aberto durante a sala.")
      });
      VyNative.onCallAction(d => { onAppCall(d).catch(e => toast(e.message)); });
      initUploads();   // v7.54: envios que o Android continuou (ou que falharam) aparecem na conversa
      if (VyNative.shareIn && VyNative.shareIn.can) { VyNative.shareIn.on(() => { openShareInbox().catch(e => toast(e.message)); }); openShareInbox().catch(() => {}); }
      if (appPushOn()) { appPushEnable(false).catch(() => {}); setTimeout(() => checkCallReadiness().catch(() => {}), 6000); }   // o identificador do aparelho pode mudar; sessão nova precisa dele • v7.42: chamadas
      else setTimeout(() => offerAppPush().catch(() => {}), 4000);
    }
  }

  function logout(msg) {
    if (rt) { rt.stop(); rt = null; }
    Session.logout();   // v6.2: encerra a sessão no servidor e apaga o cookie
    try { window.VyTheme.use(null); } catch (e) {}   // v6.1: o próximo a entrar neste navegador começa no padrão
    for (const u of S.attUrls.values()) URL.revokeObjectURL(u);
    S.attUrls.clear();
    location.hash = "";
    showAuth("login", msg);
  }
  Api.onUnauthorized = () => logout("Sua sessão terminou. Entre de novo.");
  Api.onMaintenance = msg => showMaintenance({ message: msg });   // v6.3

  // ── v6.3: manutenção e avisos gerais ───────────────────────
  let maintTimer = null;
  function showMaintenance(st) {
    if (document.getElementById("maint")) return;
    if (rt) { try { rt.stop(); } catch (e) {} rt = null; }
    const msg = String((st && st.message) || "").replace(/^VYRON em manutenção:\s*/, "");
    const d = document.createElement("div"); d.id = "maint"; d.className = "maint";
    d.innerHTML = '<div class="maint-card"><div class="logo">V</div><h1>Estamos em manutenção 🛠️</h1><p>' + esc(msg || "Estamos fazendo uma manutenção para melhorar o VYRON. Volta já!") + "</p>" +
      (st && st.until ? '<p class="muted">Previsão de volta: <b>' + esc(fmtDate(st.until)) + "</b></p>" : "") +
      '<p class="muted small">Esta página volta sozinha quando terminar. Suas mensagens e servidores estão seguros.</p><button class="btn" id="maintRetry">Tentar agora</button></div>';
    document.body.appendChild(d);
    const check = async () => {
      try { const s = await Api.get("/api/status"); if (!s.maintenance) { location.reload(); return; } } catch (e) {}
    };
    $("#maintRetry").onclick = check;
    clearInterval(maintTimer); maintTimer = setInterval(check, 30000);
  }
  let noticesClosed = new Set();
  try { noticesClosed = new Set(JSON.parse(localStorage.getItem("vy.closedNotices") || "[]")); } catch (e) {}
  async function loadSiteStatus() { try { applySiteStatus(await Api.get("/api/status")); } catch (e) {} }
  function applySiteStatus(st) {
    if (!st) return;
    if (st.maintenance && !(S.me && S.me.isAdmin)) { showMaintenance(st); return; }
    let box = $("#siteNotices");
    if (!box) { box = document.createElement("div"); box.id = "siteNotices"; root.insertBefore(box, root.firstChild); }
    const list = (st.announcements || []).filter(a => !noticesClosed.has(a.id));
    box.innerHTML = (st.maintenance ? '<div class="site-notice urgent"><span>🛠️ <b>Manutenção ligada</b> — só a equipe está usando agora (você é da equipe).</span></div>' : "") +
      list.map(a => '<div class="site-notice ' + esc(a.level) + '" data-id="' + esc(a.id) + '"><span>' + (a.level === "urgent" ? "🚨 " : a.level === "warn" ? "⚠️ " : "📣 ") + esc(a.text) + "</span>" +
        (a.linkUrl ? ' <a href="' + esc(a.linkUrl) + '" target="_blank" rel="noopener noreferrer">' + esc(a.linkText || "Saiba mais") + "</a>" : "") +
        '<button class="icon-btn" data-close-notice="' + esc(a.id) + '" title="Fechar">✕</button></div>').join("");
    $$("[data-close-notice]", box).forEach(b => b.onclick = () => {
      noticesClosed.add(b.dataset.closeNotice); try { localStorage.setItem("vy.closedNotices", JSON.stringify([...noticesClosed].slice(-50))); } catch (e) {}
      b.closest(".site-notice").remove(); fitNotices();
    });
    fitNotices();
  }
  function fitNotices() { const b = $("#siteNotices"); document.documentElement.style.setProperty("--nh", (b ? b.offsetHeight : 0) + "px"); }

  // ── v6.18: "💬 fale-com-o-vyron" — perguntas, reclamações e opiniões para a equipe do VYRON (só a equipe vê) ──
  S.feedback = { unread: 0, messages: [], kind: "opiniao", loaded: false, sending: false };
  const FB_KINDS = [["pergunta", "❓ Pergunta"], ["reclamacao", "⚠️ Reclamação"], ["opiniao", "💡 Opinião"]];
  const fbLabel = k => (FB_KINDS.find(x => x[0] === k) || FB_KINDS[2])[1];
  const fbCfg = () => (S.limits && S.limits.feedback) || { enabled: false };
  async function loadFeedbackUnread() {
    if (!fbCfg().enabled) return;
    try { S.feedback.unread = (await Api.get("/api/feedback/unread")).unread || 0; } catch (e) {}
    if (S.serverId > 0) renderSidebar();
  }
  function openFeedback() {
    if (!fbCfg().enabled) return;
    leaveCurrent();
    S.view = "feedback"; S.thread = null; S.dmId = null; S.dm = null;
    location.hash = "#/s/" + S.serverId + "/vyron";
    renderRail(); renderSidebar(); renderFeedback(); loadFeedback();
  }
  async function loadFeedback() {
    try {
      const d = await Api.get("/api/feedback");
      S.feedback.messages = d.messages || []; S.feedback.status = d.status; S.feedback.loaded = true; S.feedback.unread = 0;
      if (d.name || d.intro !== undefined) S.limits.feedback = Object.assign({}, fbCfg(), { enabled: d.enabled, name: d.name, intro: d.intro });
    } catch (e) { toast(e.message); }
    if (S.view === "feedback") renderFeedbackMessages();
    if (S.serverId > 0) renderSidebar();
  }
  function renderFeedback() {
    const cfg = fbCfg();
    $("#main").innerHTML = '<div class="main-head"><button class="icon-btn menu-toggle" data-act="toggleSide">☰</button><span class="ico">💬</span><span class="t">' + esc(cfg.name || "fale-com-o-vyron") + '</span><span class="sp"></span><span class="muted small fb-private">🔒 Só a equipe do VYRON vê</span></div>' +
      '<div class="fb-view"><div class="fb-msgs" id="fbMsgs"></div><div class="fb-compose"><div class="fb-kinds" role="radiogroup" aria-label="Tipo">' +
      FB_KINDS.map(([k, t]) => '<button type="button" role="radio" class="fb-kind' + (S.feedback.kind === k ? " on" : "") + '" aria-checked="' + (S.feedback.kind === k) + '" data-k="' + k + '">' + t + "</button>").join("") + "</div>" +
      '<textarea class="input" id="fbText" maxlength="2000" rows="3" placeholder="Escreva aqui para a equipe do VYRON..."></textarea>' +
      '<div class="fb-row"><span class="muted small" id="fbCount">0 / 2000</span><button class="btn primary" id="fbSend">Enviar para a equipe</button></div></div></div>';
    document.querySelectorAll(".fb-kind").forEach(b => b.onclick = () => { S.feedback.kind = b.dataset.k; document.querySelectorAll(".fb-kind").forEach(x => { x.classList.toggle("on", x === b); x.setAttribute("aria-checked", String(x === b)); }); });
    const ta = $("#fbText");
    ta.oninput = () => { $("#fbCount").textContent = ta.value.length + " / 2000"; };
    ta.onkeydown = e => { if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) { e.preventDefault(); sendFeedback(); } };
    $("#fbSend").onclick = sendFeedback;
    renderFeedbackMessages();
  }
  function renderFeedbackMessages() {
    const box = $("#fbMsgs"); if (!box) return;
    const cfg = fbCfg(), list = S.feedback.messages;
    box.innerHTML = '<div class="fb-intro"><div class="av vyav">V</div><div><b>Fale com o VYRON</b><p>' + esc(cfg.intro || "Perguntas, reclamações e opiniões para melhorar o VYRON. Só a equipe do VYRON lê o que você escreve aqui — os outros membros do servidor não veem. A resposta chega aqui mesmo.") + "</p></div></div>" +
      (!S.feedback.loaded ? skel("msgs", 3) : list.length ? list.map(m => '<div class="fb-msg ' + (m.fromStaff ? "staff" : "mine") + '"><div class="fb-meta">' +
        (m.fromStaff ? "<b>" + esc(m.staffName || "Equipe VYRON") + '</b><span class="tag">equipe</span>' : '<b>Você</b><span class="fb-k k-' + esc(m.kind) + '">' + esc(fbLabel(m.kind)) + "</span>") +
        '<span class="when">' + esc(fmtDate(m.createdAt, true)) + '</span></div><div class="fb-text">' + esc(m.text) + "</div></div>").join("")
        : '<p class="muted small fb-empty">Nenhuma mensagem ainda. Escolha o tipo, escreva abaixo e envie. 👇</p>');
    box.scrollTop = box.scrollHeight;
  }
  async function sendFeedback() {
    const ta = $("#fbText"); if (!ta || S.feedback.sending) return;
    const text = ta.value.trim();
    if (text.length < 3) { toast("Escreva um pouco mais."); return; }
    S.feedback.sending = true; $("#fbSend").disabled = true;
    try {
      const m = await Api.post("/api/feedback", { kind: S.feedback.kind, text, serverId: S.serverId > 0 ? S.serverId : null });
      S.feedback.messages.push(m); ta.value = ""; $("#fbCount").textContent = "0 / 2000";
      renderFeedbackMessages();
      toast("Enviado! A equipe do VYRON vai ler e responder aqui.", true);
    } catch (e) { toast(e.message); }
    finally { S.feedback.sending = false; const b = $("#fbSend"); if (b) b.disabled = false; }
  }

  // ── v6.3: mensagens do VYRON (caixa na barra de servidores) ──
  const INBOX = -1;
  S.inbox = { items: [], unread: 0, lastRead: 0 };
  async function loadInbox(announce) {
    try {
      const old = S.inbox.items.length ? S.inbox.items[0].id : 0;
      S.inbox = await Api.get("/api/vyron/inbox");
      const top = S.inbox.items[0];
      if (announce && top && top.id > old && S.serverId !== INBOX) toast("📣 Nova mensagem do VYRON: " + top.title, true);
    } catch (e) {}
    renderRail();
    if (S.serverId === INBOX) renderInbox();
  }
  function openInbox() {
    leaveCurrent();
    S.serverId = INBOX; S.dmId = null; S.dm = null; S.thread = null; S.view = "inbox"; S.members = []; S.emojis = new Map();
    $("#sideHead").innerHTML = "<span>VYRON</span>";
    $("#sideList").innerHTML = '<div class="inbox-side"><div class="ch active"><span class="ico">📣</span>novidades</div><p class="muted small" style="padding:8px">Novidades, promoções e avisos da equipe do VYRON. Ninguém responde por aqui.</p></div>';
    renderRail(); renderInbox();
    location.hash = "#/vyron";
  }
  function renderInbox() {
    const items = S.inbox.items || [];
    $("#main").innerHTML = '<div class="main-head"><button class="icon-btn menu-toggle" data-act="toggleSide">☰</button><span class="ico">📣</span><span class="t">novidades</span></div>' +
      '<div class="inbox">' + (items.length ? items.map(b => '<article class="vy-msg' + (b.kind === "promo" ? " promo" : "") + (b.id > S.inbox.lastRead ? " new" : "") + '">' +
        '<div class="vy-head"><div class="av vy">V</div><b>VYRON</b><span class="tag">equipe</span><span class="when">' + esc(fmtDate(b.createdAt)) + "</span></div>" +
        (b.imageUrl ? '<img class="vy-img" src="' + esc(mediaUrl(b.imageUrl)) + '" alt="">' : "") +
        "<h3>" + esc(b.title) + "</h3>" + (b.body ? '<p class="vy-body">' + esc(b.body) + "</p>" : "") +
        (b.buttonUrl ? '<a class="btn primary" href="' + esc(b.buttonUrl) + '" target="_blank" rel="noopener noreferrer">' + esc(b.buttonText || "Ver mais") + "</a>" : "") +
        (b.expiresAt ? '<div class="muted small" style="margin-top:6px">Válido até ' + esc(fmtDate(b.expiresAt, false)) + "</div>" : "") + "</article>").join("")
        : '<div class="empty">Nenhuma novidade por enquanto. 📭</div>') + "</div>";
    const max = items.reduce((a, b) => Math.max(a, b.id), 0);
    if (max > S.inbox.lastRead) { S.inbox.lastRead = max; S.inbox.unread = 0; renderRail(); Api.post("/api/vyron/inbox/read", { lastId: max }).catch(() => {}); }
  }

  // ── tempo real ─────────────────────────────────────────────
  function connectRealtime() {
    rt = new window.VyronRealtime(() => Session.token || (Session.active() ? "cookie" : ""));   // v6.2: cookie
    rt.onstatechange = st => { S.rtState = st; const c = $("#conn"); if (c) c.classList.toggle("hidden", st === "connected"); if (st === "connected") { loadActivities(); if (window.VyCall) window.VyCall.onConnected(); } };   // v7.38: jogos • v7.39: chamadas tocando/em andamento
    rt.onreconnected = async () => {
      checkWeb();   // v7.66: o servidor pode ter sido atualizado (a queda costuma ser o reinício dele)
      if (S.channelId) { try { await rt.invoke("JoinChannel", S.channelId); } catch (e) {} await reloadHistory(); }
      if (S.dmId) { try { await rt.invoke("JoinDirect", S.dmId); } catch (e) {} await reloadHistory(); }
      loadUnread(); loadDms();
      if (S.serverId > 0) loadVoice();   // v7.37: o que mudou nas salas enquanto a conexão estava fora
      if (window.VyVoice) window.VyVoice.onReconnected();
    };
    const on = (n, f) => rt.on(n, f);
    on("SiteConfigChanged", c => { if (c) Object.assign(S.limits, c); });   // v5.10: o admin mudou os limites
    on("SiteStatus", st => applySiteStatus(st));   // v6.3: manutenção e avisos
    on("VyronInboxChanged", () => loadInbox(true));   // v6.3: mensagem nova do VYRON
    // v6.18: fale com o VYRON — a equipe respondeu (ou você escreveu em outro aparelho); o admin ligou/desligou o canal
    on("FeedbackChanged", d => {
      if (S.view === "feedback") { loadFeedback(); return; }
      if (d && d.fromStaff) { S.feedback.unread = d.unread || 1; toast("💬 A equipe do VYRON respondeu você no canal " + (fbCfg().name || "fale-com-o-vyron") + ".", true); }
      if (S.serverId > 0) renderSidebar();
    });
    on("FeedbackConfigChanged", c => { if (!c) return; S.limits.feedback = c; if (S.view === "feedback" && !c.enabled) openHome(); else if (S.view === "feedback") renderFeedback(); if (S.serverId > 0) renderSidebar(); });
    on("PlansChanged", () => { loadBilling(); loadTheme(); if (window.VyVoice && window.VyVoice.planChanged) window.VyVoice.planChanged(); });   // v6.0 (v6.1: o visual depende do plano)
    on("ThemeChanged", () => { if (!themePreviewing) loadTheme(); });   // v6.1: trocou o visual no app ou em outra aba
    on("PremiumChanged", e => { loadBilling(); loadTheme(); if (window.VyVoice && window.VyVoice.planChanged) window.VyVoice.planChanged(); if (e && e.premium) toast("💎 Premium ativo" + (e.premiumUntil ? " até " + fmtDate(e.premiumUntil, false) : "") + ". Obrigado!", true); });
    on("DecoChanged", (uid, d) => decoChanged(uid, d));
    on("ActivityChanged", (uid, name, icon) => { setActivity(uid, name, icon); if (S.serverId > 0) { renderSidebar(); renderMembers(); } });   // v7.38   // v7.04: alguém trocou de moldura/nome/selo
    on("PearlsChanged", n => {
      if (window.VyArsenal) VyArsenal.pearlsChanged(n);
      if (window.VyGames && VyGames.active) { VyGames.pearlsChanged(n); return; }   // v7.43: jogando, o saldo aparece no topo do jogo (sem aviso a cada cobrança)
      toast("🫧 Suas pérolas: " + (+n).toLocaleString("pt-BR"), true);
    });
    on("ItemReceived", x => { if (window.VyArsenal) VyArsenal.itemReceived(x); });
    on("VoiceMediaDenied", (cid, why) => toast(why || "Câmera/tela não liberadas no seu plano."));
    // v6.3: moderação — nova denúncia na fila (para quem modera), resposta a quem denunciou e aviso da moderação
    on("ReportsChanged", e => { if (!e || e.ai) return;   /* v6.3 passo 5: só o parecer da IA chegou — sem aviso */ S.reportCounts = S.reportCounts || {}; S.reportCounts[e.serverId == null ? "site" : e.serverId] = e.open;
      if (e.priority) { toast("💛 Alguém pode precisar de apoio" + (e.serverId == null ? " (fila do VYRON)" : " neste servidor") + ". Não é para punir — veja em " + (e.serverId == null ? "/admin › Moderação." : "Configurações do servidor › Denúncias.")); return; }   // v6.3 passo 4
      if (e.open > 0 && e.reason) toast("⚑ Nova denúncia" + (e.serverId == null ? " para a equipe do VYRON" : " no servidor") + ": " + e.label + ". " + (e.serverId == null ? "Veja em /admin › Moderação." : "Veja em Configurações do servidor › Denúncias.")); });
    on("ReportResolved", e => { if (e && e.outcome) toast(e.outcome, true); });
    on("SupportNotice", e => { if (e) showSupport(e); });   // v6.3 passo 4: recado de apoio (só para a pessoa)
    on("ModerationNotice", e => { if (e) modal(e.title || "Aviso da moderação", '<p style="white-space:pre-wrap">' + esc(e.text || "") + "</p>", [{ text: "Entendi", cls: "primary" }]); });
    on("MessageCreated", m => { if (m.channelId === S.channelId && !m.threadId) appendMessage(normChannel(m)); });
    on("FileCreated", x => { if (x && x.message && x.message.channelId === S.channelId) appendMessage(normChannel(x.message, x.attachment)); });
    on("MessageUpdated", m => {
      if (m.channelId !== S.channelId) return;
      const n = normChannel(m);
      if (m.threadId) { if (S.thread && S.thread.root.id === m.threadId) { const i = S.thread.messages.findIndex(x => x.id === m.id); if (i >= 0) { n.attachment = S.thread.messages[i].attachment; S.thread.messages[i] = n; renderThread(); } } return; }
      const old = S.byId.get(m.id); if (!old) return;
      n.attachment = old.attachment; replaceMessage(n);
      if (S.thread && S.thread.root.id === m.id) { S.thread.root = n; renderThread(); }
    });
    on("MessageDeleted", (cid, id) => {
      if (cid !== S.channelId) return;
      removeMessage(id);
      if (S.thread) { if (S.thread.root.id === id) closeThread(); else { const i = S.thread.messages.findIndex(x => x.id === id); if (i >= 0) { S.thread.messages.splice(i, 1); renderThread(); } } }
    });
    on("ReactionsChanged", (cid, id, list) => {
      if (cid !== S.channelId) return;
      const m = S.byId.get(id); if (m) { m.reactions = list || []; refreshMessage(m); }
      if (S.thread) { const t = S.thread.root.id === id ? S.thread.root : S.thread.messages.find(x => x.id === id); if (t) { t.reactions = list || []; renderThread(); } }
    });
    on("ThreadMessageCreated", x => {
      const m = x && x.message; if (!m || m.channelId !== S.channelId) return;
      if (S.thread && S.thread.root.id === m.threadId && !S.thread.messages.some(y => y.id === m.id)) { S.thread.messages.push(normChannel(m, x.attachment)); renderThread(true); }
    });
    on("ThreadUpdated", (cid, rootId, count, last) => {
      if (cid !== S.channelId) return;
      const m = S.byId.get(rootId); if (m) { m.threadCount = count; m.threadLastAt = last; refreshMessage(m); }
    });
    on("ChannelActivity", (sid, cid, mid, mentioned) => {
      if (cid === S.channelId && document.hasFocus()) { markRead(); return; }
      const u = S.unread.get(cid) || { serverId: sid, mentions: 0, count: 0 };
      if ((mentioned || []).includes(S.me.id)) u.mentions++;
      u.count = Math.min(999, (u.count || 0) + 1);   // v7.78: número de não lidas no ícone do servidor
      S.unread.set(cid, u); renderRail(); if (S.serverId === sid) renderSidebar();
    });
    on("ReadSync", (kind, id) => readSync(kind, +id));   // v7.87: lido em outro aparelho
    on("MentionNotification", n => {
      const title = (n.authorName || "Alguém") + " em #" + (n.channelName || "") + (n.serverName ? " • " + n.serverName : "");
      if (appBack()) { VyNative.alert("mensagens", "ch-" + n.channelId, title, n.preview || "", { kind: "mention", serverId: n.serverId, channelId: n.channelId, messageId: n.messageId }); return; }   // v6.86
      if (!document.hasFocus() && window.VySound) VySound.play("notify"); notifyDesktop((n.authorName || "Alguém") + " em #" + (n.channelName || ""), n.preview || "", "ch-" + n.channelId);
    });
    on("ChannelTyping", (cid, uid, name, typing) => { if (cid !== S.channelId || uid === S.me.id) return; setTyper(uid, name, typing); });
    on("VoiceHeard", ev => { if (ev) voiceHeard(ev); });   // v6.21: alguém ouviu um áudio temporário
    on("DirectMessageCreated", dto => { if (dto.conversationId === S.dmId) appendMessage(normDm(dto)); loadDms(); });
    on("DirectMessageUpdated", dto => { if (dto.conversationId !== S.dmId) return; const old = S.byId.get(dto.id); const n = normDm(dto); if (old && !n.attachment) n.attachment = old.attachment; replaceMessage(n); });
    on("DirectMessageDeleted", (conv, id) => { if (conv === S.dmId) removeMessage(id); });
    on("DirectReactionsChanged", (conv, id, list) => { if (conv !== S.dmId) return; const m = S.byId.get(id); if (m) { m.reactions = list || []; refreshMessage(m); } });
    on("DirectTyping", (conv, uid, typing) => { if (conv !== S.dmId || uid === S.me.id) return; setTyper(uid, S.dm ? S.dm.displayName || S.dm.username : "Alguém", typing); });
    on("DirectNotification", n => {
      loadDms();
      if (appBack()) { VyNative.alert("mensagens", "dm-" + n.conversationId, n.senderName || "Mensagem direta", n.preview || "", { kind: "dm", conversationId: n.conversationId, messageId: n.messageId }); return; }   // v6.86
      if (n.conversationId !== S.dmId || !document.hasFocus()) { if (window.VySound) VySound.play("dm"); notifyDesktop(n.senderName || "Mensagem direta", n.preview || "", "dm-" + n.conversationId); }
    });
    on("PresenceChanged", (uid, status) => {
      const m = S.members.find(x => x.userId === uid); if (m) { m.status = status; renderMembers(); }
      if (S.view === "friends" && S.serverId === null) renderFriendsSoon();
      if (S.view === "home") { const f = (homeFriends || []).find(x => x.id === uid); if (f) f.status = status; const d = S.dms.find(x => x.otherUserId === uid); if (d) d.status = status; renderHomeSoon(false); }   // v6.97
    });
    on("VoiceStateChanged", (m, joined) => { roomSounds(m, joined); applyVoiceEvent(m, joined); });   // v7.37: na hora, sem esperar a busca
    on("SoundsChanged", v => { if (window.VySound) VySound.refresh(v); });   // v6.22: sons mudaram no painel
    on("TvChanged", cid => { if (window.VyTv) VyTv.changed(cid); });   // v6.23: admins mudaram o canal de TV
    on("VoiceAlert", ev => { if (ev) onVoiceAlert(ev); });                    // v6.22: alguém entrou numa sala de voz
    on("FileDownloaded", ev => { if (ev) fileDownloaded(ev); });             // v6.22: alguém baixou um arquivo que some
    on("ChannelsChanged", sid => { if (sid === S.serverId) loadChannels(); });
    on("ServerUpdated", () => loadServers());
    on("RolesChanged", sid => { if (sid === S.serverId) loadMembers(); });
    on("EmojisChanged", sid => { if (sid === S.serverId) loadEmojis(); });
    on("ServerDeleted", sid => { S.servers = S.servers.filter(s => s.id !== sid); renderRail(); if (S.serverId === sid) { toast("Você não faz mais parte desse servidor."); openHome(); } });
    on("FriendRequestReceived", () => { toast("Você recebeu um pedido de amizade."); renderFriendsSoon(); loadPendingCount(); if (S.view === "activity") renderActivity(); });
    on("FriendshipChanged", () => { renderFriendsSoon(); loadPendingCount(); if (S.view === "activity") renderActivity(); });
    on("ProfileUpdated", p => { if (p.userId === S.me.id) { Object.assign(S.me, { displayName: p.displayName, avatarUrl: p.avatarUrl, status: p.status, bio: p.bio }); renderUserbar(); } });
    on("PinsChanged", cid => { if (cid === S.channelId && S.sideMode === "pins") openPins(); });
    on("DirectPinsChanged", conv => { if (conv === S.dmId && S.sideMode === "pins") openPins(); });
    // v6.8: chamadas de DM (toque e sinais P2P — os mesmos do app para Windows)
    on("DirectRing", (conv, from, name, ringing) => { if (window.VyCall) window.VyCall.onRing(conv, from, name, ringing); });
    on("CallSignal", (conv, from, kind, payload) => { if (window.VyCall) window.VyCall.onSignal(conv, from, kind, payload); });
    // v7.39: central de chamadas — toca em todos os aparelhos, atende em um só, chamada perdida, grupo
    on("CallRing", d => { if (window.VyCall) window.VyCall.onCallRing(d); });
    on("CallEnded", e => { if (window.VyCall) window.VyCall.onCallEnded(e); });
    on("CallUpdate", d => { if (window.VyCall) window.VyCall.onCallUpdate(d); });
    for (const ev of ["VoiceModeChanged", "ScreenViewers", "VoiceKicked", "VoiceMoveTo", "VoiceModerated", "VoiceRefresh", "VoiceMediaDenied", "VoiceElsewhere"]) on(ev, (...args) => { if (window.VyVoice) window.VyVoice.hubEvent(ev, args); });
    on("ShopTicketClosed", d => { if (window.VyShop) VyShop.ticketClosed(d); });   // v7.31: ticket da loja fechado (vendido → avaliar)
    on("ScamWarning", d => { if (window.VyShop) VyShop.scamWarning(d); });                 // v7.32: DM de golpista / de quem imita a equipe da loja
    on("ShopScamAlert", d => { if (window.VyShop) VyShop.scamAlert(d); });                 // v7.32: golpista abriu ticket (só a equipe)
    on("ShopDisputeUpdated", d => { if (window.VyShop) VyShop.disputeUpdated(d); });       // v7.32
    on("ShopVerificationDecided", d => { if (window.VyShop) VyShop.verificationDecided(d); });   // v7.32
    on("ShopDelivered", d => { if (window.VyShop) VyShop.delivered(d); });   // v7.33: entrega automática chegou
    on("ShopRestock", d => { if (window.VyShop) VyShop.restock(d); });       // v7.33: avise-me
    on("ShopReferralReward", d => { if (window.VyShop) VyShop.referralReward(d); });   // v7.34: indicação virou compra
    on("SessionRevoked", () => logout("Sua sessão foi encerrada (senha trocada ou saída de todos os dispositivos)."));
    rt.start().catch(() => { /* tenta de novo sozinho */ });
  }

  // ── v6.22: sons da sala (você e quem está na sua sala entrando/saindo) ──
  const room = { ch: 0, people: new Set() };
  function roomSounds(m, joined) {
    if (!m || !window.VySound) return;
    const mine = m.userId === S.me.id;
    if (mine) {
      if (joined && room.ch !== m.channelId) {
        room.ch = m.channelId; room.people = new Set((S.voice || []).filter(v => v.channelId === m.channelId && v.userId !== S.me.id).map(v => v.userId));
        VySound.play("selfJoin");
      } else if (!joined && room.ch) { room.ch = 0; room.people.clear(); VySound.play("selfLeave"); }
      return;
    }
    if (!room.ch) return;
    const was = room.people.has(m.userId), now = joined && m.channelId === room.ch;
    if (now && !was) { room.people.add(m.userId); VySound.play("otherJoin"); }
    else if (!now && was) { room.people.delete(m.userId); VySound.play("otherLeave"); }
  }

  // ── v6.22: aviso "alguém entrou numa sala de voz" (o dono liga; cada um escolhe no menu do servidor) ──
  const pushOn = () => { try { return localStorage.getItem("vyron.push") === String(S.me.id); } catch (e) { return false; } };
  /** v6.86: app Android aberto mas fora da tela (tela bloqueada, outro app) — o aviso vai pelo Android, como no PC pelo Windows */
  const appBack = () => !!(window.VyNative && VyNative.isApp && !VyNative.foreground);
  function onVoiceAlert(ev) {
    if (ev.userId === S.me.id || (window.VyVoice && window.VyVoice.channelId === ev.channelId) || (S.me.status || "") === "Busy") return;
    if (appBack()) {   // v6.86: "🔊 fulano entrou na sala" — tocar entra na sala
      VyNative.alert("salas", "voice-" + ev.channelId, ev.title || "Sala de voz", (ev.body || "") + " • Toque para entrar", { kind: "voice", serverId: ev.serverId, channelId: ev.channelId });
      return;
    }
    if (window.VyNative && VyNative.isApp) { if (window.VySound) VySound.play("voiceAlert"); alertBanner(ev); return; }   // app na tela: balão com "Entrar"
    const visible = document.visibilityState === "visible" && document.hasFocus();
    if (!visible && pushOn()) return;   // com as notificações push ligadas neste navegador, quem avisa é o push (sem aviso duplo)
    if (window.VySound) VySound.play("voiceAlert");
    if (visible) { alertBanner(ev); return; }
    if (!("Notification" in window) || Notification.permission !== "granted") { alertBanner(ev); return; }
    try {
      const n = new Notification(ev.title || "Sala de voz", { body: ev.body || "", tag: "voice-" + ev.channelId });
      n.onclick = () => { try { window.focus(); } catch (e) {} n.close(); joinFromAlert(ev.serverId, ev.channelId); };
    } catch (e) { alertBanner(ev); }
  }
  function alertBanner(ev) {
    let box = $("#vyAlerts"); if (!box) { box = document.createElement("div"); box.id = "vyAlerts"; document.body.appendChild(box); }
    const el = document.createElement("div"); el.className = "vy-alert";
    el.innerHTML = '<div class="tx"><b>' + esc(ev.title || "") + "</b><small>" + esc(ev.body || "") + '</small></div><button class="btn sm primary">Entrar</button><button class="icon-btn" title="Fechar">✕</button>';
    $(".btn", el).onclick = () => { el.remove(); joinFromAlert(ev.serverId, ev.channelId); };
    $(".icon-btn", el).onclick = () => el.remove();
    box.appendChild(el); setTimeout(() => el.remove(), 12000);
  }
  async function joinFromAlert(serverId, channelId) {
    if (!S.servers.some(x => x.id === serverId)) await loadServers();
    if (S.serverId !== serverId) await openServer(serverId);
    const c = S.channels.find(x => x.id === channelId && x.type === "Voice");
    if (c && window.VyVoice) window.VyVoice.open(c); else if (!c) toast("Essa sala não existe mais.");
  }
  async function alertModeDialog() {
    const s = S.servers.find(x => x.id === S.serverId); if (!s) return;
    const opts = [["open", "Quando a sala abrir", "A primeira pessoa entrou numa sala vazia."], ["all", "Toda vez que alguém entrar", "No máximo um aviso por pessoa e sala a cada 10 minutos."],
      ["friends", "Só quando amigos entrarem", ""], ["off", "Desligado", "Sem avisos de sala deste servidor."]];
    const cur = s.alertMode || "open";
    modal("Avisos de sala de voz", '<p class="muted">Avisar quando alguém entrar numa sala de voz de <b>' + esc(s.name) + "</b>:</p>" +
      opts.map(([v, t, h]) => '<label class="choice"><input type="radio" name="am" value="' + v + '"' + (v === cur ? " checked" : "") + "><span><b>" + esc(t) + "</b>" + (h ? "<small>" + esc(h) + "</small>" : "") + "</span></label>").join("") +
      '<p class="muted small">Com o VYRON fechado, o aviso chega se as notificações estiverem ligadas em Configurações › Notificações.</p><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Salvar", cls: "primary", onClick: async back => {
        const v = (back.querySelector("input[name=am]:checked") || {}).value || "open";
        await Api.put("/api/servers/" + s.id + "/alerts/me", { mode: v }); s.alertMode = v; toast("Avisos de sala: salvo.", true);
      } }]);
  }

  // ── v6.22: notificações push (celular e navegador fechado) ──
  const pushSupported = () => "serviceWorker" in navigator && "PushManager" in window && "Notification" in window && location.protocol === "https:";
  const b64ToBytes = s => { s = s.replace(/-/g, "+").replace(/_/g, "/"); s += "===".slice((s.length + 3) % 4); const r = atob(s), o = new Uint8Array(r.length); for (let i = 0; i < r.length; i++) o[i] = r.charCodeAt(i); return o; };
  async function pushEnable() {
    if (!pushSupported()) throw new Error(/iPhone|iPad/.test(navigator.userAgent) && !navigator.standalone ? "No iPhone, primeiro adicione o VYRON à Tela de Início (Safari › Compartilhar › Adicionar à Tela de Início) e abra por lá." : "Este navegador não tem notificações push.");
    if (await Notification.requestPermission() !== "granted") throw new Error("As notificações foram bloqueadas. Libere nas configurações do navegador para este site.");
    const reg = await navigator.serviceWorker.register("/app/sw.js", { scope: "/app/" });
    await navigator.serviceWorker.ready;
    const key = (await Api.get("/api/push/key")).publicKey;
    let sub = await reg.pushManager.getSubscription();
    if (sub && sub.options && sub.options.applicationServerKey) {
      const cur = new Uint8Array(sub.options.applicationServerKey), want = b64ToBytes(key);
      if (cur.length !== want.length || cur.some((x, i) => x !== want[i])) { await sub.unsubscribe(); sub = null; }   // chave do servidor mudou
    }
    if (!sub) sub = await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: b64ToBytes(key) });
    const j = sub.toJSON();
    await Api.post("/api/push/subscribe", { endpoint: j.endpoint, keys: { p256dh: j.keys.p256dh, auth: j.keys.auth } });
    try { localStorage.setItem("vyron.push", String(S.me.id)); } catch (e) {}
  }
  async function pushDisable() {
    try {
      const reg = await navigator.serviceWorker.getRegistration("/app/");
      const sub = reg && await reg.pushManager.getSubscription();
      if (sub) { await Api.del2("/api/push/subscribe", { endpoint: sub.endpoint }).catch(() => {}); await sub.unsubscribe(); }
    } finally { try { localStorage.removeItem("vyron.push"); } catch (e) {} }
  }
  // ── v6.82: avisos do app Android (FCM). O identificador do aparelho fica preso à sessão de login no servidor. ──
  const appPushOn = () => { try { return localStorage.getItem("vyron.apppush") === String(S.me && S.me.id); } catch (e) { return false; } };
  // ── v7.67: configurações nativas do Android — o que fica guardado aqui na página vai para lá, e as mudanças de lá voltam ──
  async function publishPrefs() {
    if (!window.VyNative || !VyNative.nativeUi || !VyNative.nativeUi.canPrefs) return;
    let push = { avail: false, server: false, on: false };
    try { push.avail = !!(await VyNative.pushAvailable()); } catch (e) {}
    try { push.server = !!(await Api.get("/api/push/app", { noLogout: true })).enabled; } catch (e) {}
    push.on = appPushOn();
    const T = window.VyTheme, nv = VyNative.nativeVoice;
    VyNative.nativeUi.publish({
      expireChannel: +prefs.expireChannel || 0, expireDm: +prefs.expireDm || 0, embeds: !prefs.noEmbeds,
      sound: !!(window.VySound && VySound.enabled), haptics: VyNative.canHaptic ? VyNative.hapticsOn() : null,
      nativeVoice: VyNative.canNativeVoice ? { chosen: nv.chosen, server: nv.server, crashed: !!(nv.crashedAt && !nv.chosen) } : null,
      base: T ? T.base() : "abismo", bases: T ? T.BASES.map(b => ({ id: b.id, name: b.name, sub: b.sub, c: b.c })) : [],
      push, at: Date.now()
    });
  }
  async function onPrefsCmd(d) {
    const a = String(d.action || ""), v = d.value;
    if (a === "set") {
      const k = String(d.key || "");
      if (k === "expireChannel" || k === "expireDm") { prefs[k] = [0, 60, 1440, 10080].includes(+v) ? +v : 0; savePrefs(); }
      else if (k === "embeds") { prefs.noEmbeds = !v; savePrefs(); if (S.channelId || S.dmId) renderMessages(true); }
      else if (k === "sound" && window.VySound) VySound.enabled = !!v;
      else if (k === "haptics" && VyNative.setHaptics) VyNative.setHaptics(!!v);
      else if (k === "nativeVoice" && VyNative.nativeVoice) VyNative.nativeVoice.setEnabled(!!v);
      else if (k === "base" && window.VyTheme) window.VyTheme.setBase(String(v || "abismo"));
    }
    else if (a === "pushOn") await appPushEnable(!!d.ask);
    else if (a === "pushOff") await appPushDisable();
    await publishPrefs();
  }

  async function appPushEnable(ask) {
    const token = await VyNative.pushRegister(ask);
    if (!token) throw new Error("O Android não devolveu o identificador do aparelho. Tente de novo.");
    await Api.post("/api/push/app", { token });
    try { localStorage.setItem("vyron.apppush", String(S.me.id)); localStorage.setItem("vyron.apptoken", token); } catch (e) {}
  }
  async function appPushDisable() {
    let token = ""; try { token = localStorage.getItem("vyron.apptoken") || ""; } catch (e) {}
    try { if (token) await Api.del2("/api/push/app", { token }); } catch (e) {}
    await VyNative.pushUnregister();
    try { localStorage.removeItem("vyron.apppush"); localStorage.removeItem("vyron.apptoken"); } catch (e) {}
  }
  /** tocou num aviso do app: abre a conversa, o canal (na mensagem) ou entra na sala */
  async function openFromPush(d) {
    if (!Session.active() || !S.me || !d) return;
    const k = d.kind;
    // v7.60: com as telas nativas, conversa direta e menção abrem nelas (o app já cuidou disso ao abrir pelo aviso)
    if (window.VyNative && VyNative.nativeUi && VyNative.nativeUi.on && (k === "dm" || k === "mention")) return;
    if (k === "voice" && d.serverId && d.channelId) { await joinFromAlert(+d.serverId, +d.channelId); return; }
    if ((k === "dm" || k === "call") && d.conversationId) {
      let dm = S.dms.find(x => x.id === +d.conversationId);
      if (!dm) { await loadDms(); dm = S.dms.find(x => x.id === +d.conversationId); }
      if (dm) await openDm(dm);
      return;
    }
    if (k === "mention" && d.serverId && d.channelId) {
      if (!S.servers.some(x => x.id === +d.serverId)) await loadServers();
      if (!S.servers.some(x => x.id === +d.serverId)) { toast("Você não está mais nesse servidor."); return; }
      await openServer(+d.serverId, +d.channelId);
      if (d.messageId && S.channelId === +d.channelId) await jumpTo(+d.messageId);
    }
  }
  /** v6.83: chamada pelo aviso do Android — tocar no aviso (ring), Atender, Recusar, ou quem ligou desistiu (ended) */
  async function waitRealtime(ms) {
    const until = Date.now() + ms;
    while (S.rtState !== "connected" && Date.now() < until) await new Promise(r => setTimeout(r, 200));
    return S.rtState === "connected";
  }
  async function onAppCall(d) {
    const conv = +d.conversationId; if (!conv || !window.VyCall || !S.me) return;
    if (d.action === "ended") { VyCall.appAction(d); return; }
    if (d.action === "answer" && VyCall.expectAnswer) VyCall.expectAnswer(d);   // v7.44: antes de conectar (a página não toca de novo)
    if (!await waitRealtime(10000)) { toast("Sem conexão com o servidor para atender. Confira a internet."); VyNative.lockScreen(false); return; }
    await VyCall.appAction(d);   // v7.39: a central de chamadas diz o que está tocando (e se já atenderam em outro aparelho)
  }

  // ── v7.42: chamadas com o app fechado e a tela bloqueada (app Android) ──
  const BRAND_HELP = {
    xiaomi: "Xiaomi/Redmi/POCO: Segurança › Permissões › Início automático › VYRON ligado. Em Bateria do app, escolha \"Sem restrições\".",
    samsung: "Samsung: Configurações › Bateria › Limites de uso em segundo plano › tire o VYRON de \"Apps em suspensão\" e \"Suspensão profunda\".",
    motorola: "Motorola: Configurações › Apps › VYRON › Bateria › \"Sem restrições\".",
    oppo: "OPPO/realme: Configurações › Bateria › VYRON › \"Permitir atividade em segundo plano\" e \"Início automático\".",
    realme: "realme: Configurações › Bateria › VYRON › \"Permitir atividade em segundo plano\" e \"Início automático\".",
    vivo: "vivo: i Manager › Gerenciador de apps › Início automático › VYRON ligado.",
    huawei: "Huawei/Honor: Configurações › Bateria › Inicialização de apps › VYRON › Gerenciar manualmente (tudo ligado).",
    honor: "Honor: Configurações › Bateria › Inicialização de apps › VYRON › Gerenciar manualmente (tudo ligado).",
    asus: "ASUS: Gerenciador do celular › Gerenciador de inicialização › VYRON ligado."
  };
  const brandOf = m => Object.keys(BRAND_HELP).find(k => (m || "").includes(k)) || (/(redmi|poco)/.test(m || "") ? "xiaomi" : "");
  function callIssues(st) {
    if (!st) return [];
    const L = [];
    if (!st.notifications) L.push(["notifications", "Os avisos do VYRON estão desligados neste celular.", "Ligar avisos"]);
    else if (!st.callChannel) L.push(["channel", "O aviso de \"Chamadas\" está sem som ou escondido.", "Ajustar toque"]);
    if (!st.fullScreen) L.push(["fullscreen", "Falta permitir a chamada em tela cheia com a tela bloqueada (Android 14 ou mais novo).", "Permitir"]);
    if (st.mic === false) L.push(["app", "O microfone não está liberado para o VYRON (as chamadas começariam sem a sua voz).", "Liberar"]);   // v7.44
    if (st.bluetooth === false) L.push(["app", "O fone Bluetooth não está liberado para o VYRON.", "Liberar"]);
    if (!st.battery) L.push(["battery", "A economia de bateria pode atrasar ou bloquear as chamadas. Em \"Otimização de bateria\", escolha VYRON › Não otimizar.", "Liberar"]);
    return L;
  }
  /** Lista do que falta para as chamadas tocarem, com os botões que abrem o ajuste certo do Android e "Testar chamada". */
  async function callReadyCard(card, rerender) {
    if (!card) return;
    const st = await VyNative.calls.setup();
    if (!st) { card.remove(); return; }
    const issues = callIssues(st), brand = brandOf(st.manufacturer);
    card.innerHTML = '<p style="margin-top:0"><b>📞 Chamadas com o app fechado e a tela bloqueada</b></p>' +
      (issues.length ? issues.map(i => '<div class="row" style="gap:10px;align-items:center;margin:0 0 8px"><span style="flex:1">⚠️ ' + esc(i[1]) + '</span><button class="btn sm primary" data-cfix="' + i[0] + '">' + esc(i[2]) + "</button></div>").join("")
        : '<p style="color:var(--green);margin:0 0 8px">✔ Tudo certo para as chamadas tocarem neste celular.</p>') +
      (brand ? '<p class="muted small" style="margin:4px 0 8px">' + esc(BRAND_HELP[brand]) + '</p><button class="btn sm" data-cfix="autostart">Abrir início automático</button> ' : "") +
      '<button class="btn sm" id="callTest">Testar chamada</button>' +
      '<p class="muted small" style="margin:10px 0 0">No teste, bloqueie a tela: em alguns segundos o celular toca como uma ligação. Se você "Forçar parada" do VYRON nas configurações do Android, nenhum aviso chega até abrir o app de novo.</p>';
    card.querySelectorAll("[data-cfix]").forEach(b => b.onclick = async () => {
      const ok = await VyNative.calls.open(b.dataset.cfix);
      if (!ok) toast("Não consegui abrir esse ajuste neste celular. Abra Configurações › Apps › VYRON.");
      const back = () => { if (document.visibilityState === "visible") { document.removeEventListener("visibilitychange", back); setTimeout(rerender, 400); } };
      document.addEventListener("visibilitychange", back);
    });
    const t = $("#callTest", card);
    if (t) t.onclick = async () => {
      t.disabled = true;
      try { const r = await Api.post("/api/calls/test?delay=8"); toast(r.sent ? "📞 Bloqueie a tela agora: o celular vai tocar em 8 segundos." : r.reason, !!r.sent); }
      catch (e) { toast(e.message); }
      setTimeout(() => { t.disabled = false; }, 30000);
    };
  }
  /** Ao abrir o app: se algo impede as chamadas de tocarem, avisa (no máximo a cada 3 dias). */
  async function checkCallReadiness() {
    if (!window.VyNative || !VyNative.calls || !VyNative.calls.can || !appPushOn()) return;
    try { if (Date.now() - +(localStorage.getItem("vyron.callcheck.at") || 0) < 3 * 86400000) return; } catch (e) { return; }
    const issues = callIssues(await VyNative.calls.setup());
    if (!issues.length) return;
    try { localStorage.setItem("vyron.callcheck.at", String(Date.now())); } catch (e) {}
    modal("📞 Chamadas não vão tocar direito neste celular", "<p>Com o app fechado ou a tela bloqueada, as ligações podem não tocar:</p><ul>" + issues.map(i => "<li>" + esc(i[1]) + "</li>").join("") + "</ul>",
      [{ text: "Depois", cls: "link" }, { text: "Corrigir agora", cls: "primary", onClick: () => { openSettings("notify"); } }]);
  }

  /** 1ª vez no app: pergunta uma vez se quer os avisos (o Android 13+ também pergunta) */
  async function offerAppPush() {
    if (!window.VyNative || !VyNative.isApp || appPushOn()) return;
    try { if (localStorage.getItem("vyron.apppush.asked")) return; } catch (e) { return; }
    if (!await VyNative.pushAvailable()) return;
    try { if (!(await Api.get("/api/push/app")).enabled) return; } catch (e) { return; }
    try { localStorage.setItem("vyron.apppush.asked", "1"); } catch (e) {}
    modal("Receber avisos no celular?", '<p class="muted">Mensagens diretas, menções, chamadas e salas de voz chegam mesmo com o VYRON fechado. Dá para mudar depois em Configurações › Notificações.</p>',
      [{ text: "Agora não", cls: "link" }, { text: "Ligar avisos", cls: "primary", onClick: async () => { await appPushEnable(true); toast("Avisos ligados neste celular.", true); } }]);
  }

  // clicou no aviso push com o VYRON aberto → entra na sala
  if ("serviceWorker" in navigator) navigator.serviceWorker.addEventListener("message", e => {
    const d = e.data || {};
    if (d.type === "joinVoice" && Session.active()) joinFromAlert(+d.serverId, +d.channelId);
    // v7.42: "Atender" no aviso de chamada do navegador
    if (d.type === "callAnswer" && Session.active() && window.VyCall) {
      if (d.live) waitRealtime(10000).then(ok => { if (ok) VyCall.appAction({ action: "answer", callId: d.callId, conversationId: +d.conversationId }); });
      else { const dm = S.dms.find(x => x.id === +d.conversationId); if (dm) openDm(dm); }
    }
  });

  // ── v6.22: arquivo que some depois de baixado ──
  function fileDownloaded(ev) {
    const lists = [S.messages, S.thread ? S.thread.messages : [], S.thread ? [S.thread.root] : []];
    for (const arr of lists) for (const m of arr) if (m && m.attachment && m.attachment.id === ev.attachmentId) {
      const a = m.attachment; a.downloadedBy = (a.downloadedBy || []).filter(x => x !== ev.userId).concat([ev.userId]);
      if (arr === S.messages) refreshMessage(m); else renderThread();
    }
  }
  function deleteTag(m, a) {
    const n = (a.downloadedBy || []).length, mine = m.userId === S.me.id;
    const what = a.deleteMode === "first" ? "Some depois que a primeira pessoa baixar" : m.dm ? "Some depois que a outra pessoa baixar" : "Some depois que todos baixarem";
    const st = n ? (a.deleteMode === "first" || m.dm ? " • já baixado — vai sumir" : " • baixado por " + n) : mine ? " • ninguém baixou ainda" : "";
    return '<div class="deltag">⏱ ' + esc(what + st) + "</div>";
  }

  // v7.87: cada aviso do navegador tem a etiqueta da conversa ("ch-5", "dm-12") e some assim que ela é lida — aqui ou em
  // outro aparelho (o servidor avisa com "ReadSync"). Antes ficava na central de notificações depois de lido.
  const notices = new Map();   // etiqueta → avisos abertos
  function notifyDesktop(title, body, tag) {
    if (document.hasFocus() || !("Notification" in window) || Notification.permission !== "granted") return;
    try {
      const n = new Notification(title, tag ? { body: String(body).slice(0, 140), silent: false, tag, renotify: true } : { body: String(body).slice(0, 140), silent: false });
      if (!tag) return;
      if (!notices.has(tag)) notices.set(tag, new Set());
      notices.get(tag).add(n);
      n.onclose = () => { const s = notices.get(tag); if (s) { s.delete(n); if (!s.size) notices.delete(tag); } };
      n.onclick = () => { try { window.focus(); } catch (e) {} n.close();
        const m = /^(ch|dm)-(\d+)$/.exec(tag); if (!m) return;
        if (m[1] === "dm") { const d = S.dms.find(x => x.id === +m[2]); if (d) openDm(d); else location.hash = "#/dm/" + m[2]; }
        else { const u = S.unread.get(+m[2]); location.hash = "#/s/" + ((u && u.serverId) || S.serverId) + "/" + m[2]; } };
    } catch (e) {}
  }
  /** Tira os avisos desta conversa: do navegador, do service worker e da barra do Android. */
  function clearNotices(tag) {
    const s = notices.get(tag);
    if (s) { for (const n of s) { try { n.close(); } catch (e) {} } notices.delete(tag); }
    try { if ("serviceWorker" in navigator) navigator.serviceWorker.getRegistration().then(r => r && r.getNotifications && r.getNotifications({ tag }).then(l => l.forEach(n => n.close()))).catch(() => {}); } catch (e) {}
    if (window.VyNative && VyNative.isApp) VyNative.clearNotifications(tag);
  }
  /** v7.87: leu em outro aparelho (ou nesta mesma conta em outra aba) — o "não lida" e o aviso somem na hora. */
  function readSync(kind, id) {
    if (kind === "ch") {
      clearNotices("ch-" + id);
      if (S.unread.delete(id)) { renderRail(); if (S.serverId) renderSidebar(); }
    } else if (kind === "dm") {
      clearNotices("dm-" + id);
      const d = S.dms.find(x => x.id === id);
      if (d && d.unread) { d.unread = 0; renderRail(); if (S.serverId === null) renderDmList(); }
    }
  }
  // v7.87: voltou para a janela com a conversa aberta → os avisos dela somem
  window.addEventListener("focus", () => { if (S.view === "chat" && S.channelId) clearNotices("ch-" + S.channelId); else if (S.view === "dm" && S.dmId) clearNotices("dm-" + S.dmId); });

  // ── v6.19: celular — arrastar da borda esquerda abre a lista de canais; arrastar para a esquerda (ou tocar fora) fecha ──
  function sideSwipe() {
    let t = null;
    const narrow = () => window.matchMedia("(max-width:640px)").matches;
    document.addEventListener("touchstart", e => {
      t = null;
      const app = $("#app"); if (!app || !narrow() || e.touches.length !== 1) return;
      const x = e.touches[0].clientX, y = e.touches[0].clientY, open = app.classList.contains("show-side");
      if (e.target.closest(".voice-user.drag, .vpip, .call-view, .lightbox, .modal-back, .picker, input, textarea")) return;
      if (open ? !e.target.closest(".sidebar, .side-shade") : x > 28) return;   // fechado: só da borda (para não brigar com a rolagem)
      t = { x, y, open };
    }, { passive: true });
    document.addEventListener("touchend", e => {
      if (!t) return;
      const c = e.changedTouches[0], dx = c.clientX - t.x, dy = c.clientY - t.y, app = $("#app");
      if (app && Math.abs(dx) > 60 && Math.abs(dy) < Math.abs(dx) * 0.7) {
        if (!t.open && dx > 0) app.classList.add("show-side");
        else if (t.open && dx < 0) app.classList.remove("show-side");
      }
      t = null;
    }, { passive: true });
    document.addEventListener("touchcancel", () => { t = null; }, { passive: true });
  }

  // ── estrutura da tela ──────────────────────────────────────
  function renderShell() {
    root.innerHTML = '<div id="app"><nav class="rail" id="rail"></nav><aside class="sidebar"><div class="side-head" id="sideHead"></div><div class="conn hidden" id="conn">Reconectando ao tempo real...</div>' +
      '<div class="side-list" id="sideList"></div><div class="userbar" id="userbar"></div></aside><div class="side-shade" data-act="closeSide"></div><main class="main" id="main"></main>' +
      '<nav class="tabbar" id="tabbar" aria-label="Navegação"></nav></div>';   // v6.89: barra de baixo (só no celular)
    renderUserbar();
    tabbarWatch();
    document.addEventListener("click", globalClick);
    sideSwipe();
    window.addEventListener("focus", () => { if (S.channelId || S.dmId) markRead(); });
  }

  function renderUserbar() {
    const u = S.me; const el = $("#userbar"); if (!el || !u) return;
    const st = { Online: "Disponível", Away: "Ausente", Busy: "Não perturbe", Offline: "Invisível" }[u.status] || "Disponível";
    el.innerHTML = '<div class="who" data-act="settings" title="Configurações">' + avatar(u.id, u.displayName, u.avatarUrl, "", u.status) +
      '<div class="nm">' + esc(u.displayName) + "<small>" + esc(st) + "</small></div></div>" +
      '<a class="icon-btn" href="/ajuda/" target="_blank" rel="noopener" title="Central de ajuda">❔</a>' +
      (u.isAdmin ? '<a class="icon-btn" href="/admin/" title="Painel de administração">🛡️</a>' : "") +
      '<button class="icon-btn" data-act="settings" title="Configurações">⚙️</button>';
  }

  // ── servidores ─────────────────────────────────────────────
  async function loadServers() {
    try { S.servers = await Api.get("/api/servers"); } catch (e) { toast(e.message); }
    renderRail();
  }
  function renderRail() {
    const el = $("#rail"); if (!el) return;
    const dmUnread = S.dms.reduce((a, d) => a + (d.unread || 0), 0);
    let h = '<div class="rail-slot' + (S.serverId === null ? " active" : "") + '"><i class="rail-pill"></i><button class="rail-item' + (S.serverId === null ? " active" : "") + '" data-act="home" title="Mensagens diretas">' +
      '<img class="vy-mark" src="/shared/vyron-mark.svg" alt="VYRON"></button>' + (dmUnread ? '<span class="rail-badge">' + Math.min(dmUnread, 99) + "</span>" : "") + '</div><div class="rail-sep"></div>';
    for (const s of S.servers) {
      const un = [...S.unread.entries()].filter(([, v]) => v.serverId === s.id);
      const mentions = un.reduce((a, [, v]) => a + v.mentions, 0);
      const unreadN = un.reduce((a, [, v]) => a + (v.count || 1), 0);   // v7.78: quantas mensagens não lidas (cinza; vermelho = menção)
      const icon = mediaUrl(s.iconUrl);
      h += '<div class="rail-slot' + (S.serverId === s.id ? " active" : "") + (un.length ? " unread" : "") + '"><i class="rail-pill"></i><button class="rail-item' + (S.serverId === s.id ? " active" : "") +
        (icon ? " has-img" : "") + '" data-act="server" data-id="' + s.id + '" title="' + esc(s.name) + '"' + (icon && iconBg.get(icon) ? ' style="--icon-bg:' + iconBg.get(icon) + '"' : "") + ">" + (icon ? '<img src="' + esc(icon) + '" alt="">' : esc(initials(s.name))) + "</button>" +
        (mentions ? '<span class="rail-badge">' + Math.min(mentions, 99) + "</span>" : un.length && S.serverId !== s.id ? '<span class="rail-badge muted-badge">' + (unreadN > 99 ? "99+" : unreadN) + "</span>" : "") + "</div>";
    }
    h += '<div class="rail-slot"><button class="rail-item add" data-act="addServer" title="Criar ou entrar num servidor">+</button></div>';
    // v6.0: planos (Premium)
    if (S.billing && S.billing.plansOn) h += '<div class="rail-slot"><button class="rail-item premium' + (S.billing.me && S.billing.me.premium ? " on" : "") + '" data-act="premium" title="' + (S.billing.me && S.billing.me.premium ? "Seu Premium" : "Planos — Premium") + '">💎</button></div>';
    h += '<div class="rail-slot' + (S.view === "arsenal" ? " active" : "") + '"><i class="rail-pill"></i><button class="rail-item arsenal' + (S.view === "arsenal" ? " active" : "") + '" data-act="arsenal" title="Arsenal Abissal — itens e pérolas">🔱</button></div>';   // v7.04
    h += '<div class="rail-slot' + (S.view === "games" ? " active" : "") + '"><i class="rail-pill"></i><button class="rail-item games' + (S.view === "games" ? " active" : "") + '" data-act="games" title="Jogos">🕹️</button></div>';   // v7.43
    // v6.3.1: novidades e promoções do VYRON no fim da barra
    h += '<div class="rail-slot rail-bottom' + (S.serverId === INBOX ? " active" : "") + (S.inbox.unread ? " unread" : "") + '"><i class="rail-pill"></i><button class="rail-item vyron' + (S.serverId === INBOX ? " active" : "") + '" data-act="inbox" title="VYRON — novidades e promoções">📣</button>' +
      (S.inbox.unread ? '<span class="rail-badge">' + Math.min(S.inbox.unread, 99) + "</span>" : "") + "</div>";
    el.innerHTML = h;
    $$(".rail-item.has-img img", el).forEach(img => { if (!iconBg.has(img.getAttribute("src"))) { if (img.complete) iconColor(img); else img.onload = () => iconColor(img); } });
    renderTabbar();   // v6.89: os contadores da barra de baixo acompanham
    if (S.view === "activity") { clearTimeout(activityTimer); activityTimer = setTimeout(() => renderActivity(true), 400); }
    if (S.view === "home") renderHomeSoon(true);   // v6.97: mensagem nova / lida → o Início acompanha
  }
  let activityTimer = 0;

  // ── v6.89: barra de navegação embaixo no celular (Servidores, Mensagens, Notificações, Você) ──
  // Os servidores ficam dentro da gaveta (com os canais), e a conversa usa a tela toda. Dentro de uma conversa, sala de
  // voz ou chamada a barra some (o teclado e os controles precisam do espaço); volta ao abrir a gaveta (☰ ou Voltar).
  const TB_ICON = {
    home: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M3 10.5 12 3l9 7.5"/><path d="M5 9.5V20h5v-6h4v6h5V9.5"/></svg>',   // v6.97
    servers: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="3" width="7" height="7" rx="2"/><rect x="14" y="3" width="7" height="7" rx="2"/><rect x="3" y="14" width="7" height="7" rx="2"/><rect x="14" y="14" width="7" height="7" rx="2"/></svg>',
    dms: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z"/></svg>',
    activity: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M18 8a6 6 0 0 0-12 0c0 7-3 9-3 9h18s-3-2-3-9"/><path d="M13.7 21a2 2 0 0 1-3.4 0"/></svg>'
  };
  const narrowNow = () => window.matchMedia("(max-width:640px)").matches;
  let lastServerId = null;
  function activityCount() {
    let n = 0;
    for (const [, v] of S.unread) n += v.mentions || 0;
    return n + (S.pendingIn || 0) + (S.inbox && S.inbox.unread || 0);
  }
  function renderTabbar() {
    const el = $("#tabbar"); if (!el || !S.me) return;
    const dmUnread = S.dms.reduce((a, d) => a + (d.unread || 0), 0), act = activityCount();
    const on = k => k === "home" ? S.view === "home" : k === "servers" ? S.serverId > 0 : k === "dms" ? S.serverId === null && S.view !== "activity" && S.view !== "home" : k === "activity" ? S.view === "activity" : false;
    const badge = n => n ? '<span class="tb-badge">' + (n > 99 ? "99+" : n) + "</span>" : "";
    const u = S.me;
    el.innerHTML =
      '<button class="tb' + (on("home") ? " on" : "") + '" data-act="home">' + TB_ICON.home + "<span>Início</span></button>" +   // v6.97
      '<button class="tb' + (on("servers") ? " on" : "") + '" data-act="tabServers">' + TB_ICON.servers + "<span>Servidores</span>" + ([...S.unread.values()].some(v => v.serverId > 0) ? '<i class="tb-dot"></i>' : "") + "</button>" +   // bolinha: tem canal não lido
      '<button class="tb' + (on("dms") ? " on" : "") + '" data-act="tabDms">' + TB_ICON.dms + "<span>Mensagens</span>" + badge(dmUnread) + "</button>" +
      '<button class="tb' + (on("activity") ? " on" : "") + '" data-act="tabActivity">' + TB_ICON.activity + "<span>Notificações</span>" + badge(act) + "</button>" +
      '<button class="tb me" data-act="settings">' + avatar(u.id, u.displayName, u.avatarUrl, "tb-av", u.status) + "<span>Você</span></button>";
    updateTabbar();
  }
  /** a barra aparece na lista (gaveta aberta) e nas telas de início; some dentro de conversa, sala de voz e chamada */
  function updateTabbar() {
    const app = $("#app"); if (!app) return;
    const inChat = !!(S.channelId || S.dmId || S.view === "feedback");
    const voice = !!$("#main .voice-view");
    const vis = narrowNow() && !voice && (app.classList.contains("show-side") || !inChat);
    document.body.classList.toggle("tabs-on", vis);
  }
  function tabbarWatch() {
    const app = $("#app"), main = $("#main"); if (!app || !main) return;
    new MutationObserver(updateTabbar).observe(app, { attributes: true, attributeFilter: ["class"] });
    new MutationObserver(updateTabbar).observe(main, { childList: true });
    window.matchMedia("(max-width:640px)").addEventListener("change", updateTabbar);
  }
  /** v7.26: o último servidor/canal fica guardado neste aparelho (por conta) para abrir direto nele */
  const lastKey = () => "vyron.last." + (S.me ? S.me.id : 0);
  function saveLast(sid, cid) { try { localStorage.setItem(lastKey(), JSON.stringify({ s: sid, c: cid || null })); } catch (e) {} }
  async function openLastServer() {
    let last = null; try { last = JSON.parse(localStorage.getItem(lastKey()) || "null"); } catch (e) {}
    const s = (last && S.servers.find(x => x.id === last.s)) || S.servers[0];
    if (!s) { openHome(); return; }
    await openServer(s.id, last && last.s === s.id ? last.c : null);
    if (narrowNow()) $("#app").classList.add("show-side");   // celular: a lista de servidores e canais, como a aba Servidores
  }
  async function tabServers() {
    if (S.serverId > 0) { $("#app").classList.add("show-side"); return; }   // já num servidor: mostra os canais
    const target = S.servers.find(x => x.id === lastServerId) || S.servers[0];
    if (!target) { addServer(); return; }
    await openServer(target.id);
    $("#app").classList.add("show-side");
  }
  function tabDms() {
    if (!(S.serverId === null && S.view !== "activity" && S.view !== "home")) openFriends();   // v6.97: Mensagens = Amigos + a lista de conversas
    $("#app").classList.add("show-side");   // a lista de conversas
  }
  /** v6.3.1: cor da borda do ícone do servidor (o fundo atrás dele fica dessa cor, não vermelho). */
  const iconBg = new Map();
  function iconColor(img) {
    const src = img.getAttribute("src");
    try {
      const c = document.createElement("canvas"); c.width = c.height = 24;
      const g = c.getContext("2d", { willReadFrequently: true }); g.drawImage(img, 0, 0, 24, 24);
      const d = g.getImageData(0, 0, 24, 24).data; let r = 0, gg = 0, b = 0, n = 0, t = 0;
      for (let y = 0; y < 24; y++) for (let x = 0; x < 24; x++) {
        if (x > 2 && x < 21 && y > 2 && y < 21) continue;   // só a borda
        const i = (y * 24 + x) * 4; t++;
        if (d[i + 3] < 128) continue;
        r += d[i]; gg += d[i + 1]; b += d[i + 2]; n++;
      }
      iconBg.set(src, n < t * 0.4 ? "transparent" : "rgb(" + Math.round(r / n) + "," + Math.round(gg / n) + "," + Math.round(b / n) + ")");
    } catch (e) { iconBg.set(src, "transparent"); }
    const btn = img.closest(".rail-item"); if (btn) btn.style.setProperty("--icon-bg", iconBg.get(src));
  }

  async function openServer(id, channelId) {
    const s = S.servers.find(x => x.id === id); if (!s) return;
    leaveCurrent();
    lastServerId = id;   // v6.89: a aba "Servidores" volta para ele
    saveLast(id, channelId);   // v7.26
    S.serverId = id; S.dmId = null; S.dm = null; S.view = "chat"; S.thread = null;
    S.channels = []; S.members = []; S.voice = []; S.emojis = new Map();
    renderRail();
    $("#sideHead").innerHTML = '<span>' + esc(s.name) + '</span><button class="icon-btn" data-act="serverMenu" title="Opções do servidor">⌄</button>';
    $("#sideList").innerHTML = skel("list", 8);   // v6.88
    $("#main").innerHTML = "";
    await Promise.all([loadChannels(), loadMembers(), loadVoice(), loadEmojis()]);
    if (S.serverId !== id) return;
    const text = S.channels.filter(c => c.type !== "Voice");
    const target = (channelId && text.find(c => c.id === channelId)) || text.find(c => c.type !== "Tv") || text[0];   // v6.23: texto antes da TV
    if (target) await openChannel(target.id);
    else { $("#main").innerHTML = '<div class="main-head"><span class="t">Sem canais de texto</span></div><div class="empty">Este servidor ainda não tem canais de texto.</div>'; location.hash = "#/s/" + id; }
  }

  async function loadChannels() {
    const sid = S.serverId; if (!sid) return;
    try {
      const [ch, cats] = await Promise.all([Api.get("/api/servers/" + sid + "/channels"), Api.get("/api/servers/" + sid + "/categories").catch(() => [])]);
      if (S.serverId !== sid) return;
      S.channels = ch; S.categories = cats || [];
    } catch (e) { toast(e.message); }
    renderSidebar();
  }
  async function loadMembers() {
    const sid = S.serverId; if (!sid) return;
    try {
      const m = await Api.get("/api/servers/" + sid + "/members");
      if (S.serverId !== sid) return;
      S.members = m; const me = m.find(x => x.userId === S.me.id); S.myPerms = me ? me.permissions : 0;
    } catch (e) {}
    renderMembers(); renderSidebar();
  }
  // v7.37: a resposta mais nova sempre ganha (duas buscas seguidas não trazem a lista velha de volta) e a ordem é a de entrada
  let voiceSeq = 0, voiceSoon = 0;
  const byJoin = (a, b) => (Date.parse(a.joinedAt || 0) || 0) - (Date.parse(b.joinedAt || 0) || 0) || a.userId - b.userId;
  async function loadVoice() {
    const sid = S.serverId; if (!sid) return;
    const my = ++voiceSeq;
    try { const v = await Api.get("/api/servers/" + sid + "/voice"); if (S.serverId === sid && my === voiceSeq) S.voice = (v || []).slice().sort(byJoin); } catch (e) {}
    if (my === voiceSeq) renderSidebar();
  }
  /** v7.37: entrou/saiu/mudou alguém — aplica na hora com o próprio aviso e confere com o servidor logo depois. */
  function applyVoiceEvent(m, joined) {
    if (!m || m.serverId !== S.serverId) return;
    voiceSeq++;   // uma busca que já estava em andamento chegou atrasada: ignora
    S.voice = (S.voice || []).filter(v => v.userId !== m.userId || (!joined && v.channelId !== m.channelId));
    if (joined) S.voice.push(m);
    S.voice.sort(byJoin);
    renderSidebar();
    clearTimeout(voiceSoon); voiceSoon = setTimeout(loadVoice, 1500);
  }
  // v7.37: depois de a conexão voltar, de a aba voltar a aparecer e a cada 30 s (rede de segurança) a lista das salas é conferida
  document.addEventListener("visibilitychange", () => { if (document.visibilityState === "visible" && S.serverId > 0) loadVoice(); });
  // v7.89: com o tempo real conectado as mudanças já chegam na hora — a conferência pelo servidor passa a ser a cada 5 min
  // (antes: um pedido ao servidor a cada 30 s por pessoa com a página aberta). Sem tempo real, continua a cada 30 s.
  let voiceCheckAt = Date.now();
  setInterval(() => {
    if (document.visibilityState !== "visible" || !(S.serverId > 0) || !S.me) return;
    const live = rt && rt.state === "connected";
    if (live && Date.now() - voiceCheckAt < 5 * 60000) return;
    voiceCheckAt = Date.now(); loadVoice();
  }, 30000);
  async function loadEmojis() {
    const sid = S.serverId; if (!sid) return;
    try {
      const list = await Api.get("/api/servers/" + sid + "/emojis");
      if (S.serverId !== sid) return;
      S.emojis = new Map(list.filter(e => /^[a-z0-9_]{2,32}$/.test(e.name) && mediaUrl(e.url)).map(e => [e.name, e.url]));
      if (S.messages.length) renderMessages(true);
    } catch (e) {}
  }
  async function loadUnread() {
    try { const list = await Api.get("/api/unread"); S.unread = new Map(list.map(u => [u.channelId, { serverId: u.serverId, mentions: u.mentions, count: u.count || 1 }])); }
    catch (e) {}
    if (S.channelId) S.unread.delete(S.channelId);
    renderRail(); if (S.serverId) renderSidebar();
  }

  function renderSidebar() {
    const el = $("#sideList"); if (!el) return;
    if (S.serverId === null) { renderDmList(); return; }
    const byCat = new Map();
    for (const c of S.channels) { const k = c.categoryId || 0; if (!byCat.has(k)) byCat.set(k, []); byCat.get(k).push(c); }
    const cats = [{ id: 0, name: "" }].concat([...S.categories].sort((a, b) => a.position - b.position));
    let h = "";
    // v6.18: "💬 fale-com-o-vyron" no topo de todos os servidores (conversa particular com a equipe do VYRON)
    const fbc = fbCfg();
    if (fbc.enabled) h += '<div class="ch fb-ch' + (S.view === "feedback" ? " active" : "") + (S.feedback.unread ? " unread" : "") + '" data-act="feedback" title="Perguntas, reclamações e opiniões para a equipe do VYRON (só a equipe vê)">' +
      '<span class="ico">💬</span><span class="nm">' + esc(fbc.name || "fale-com-o-vyron") + "</span>" + (S.feedback.unread ? '<span class="badge">' + S.feedback.unread + "</span>" : "") + "</div>";
    for (const cat of cats) {
      const afkId = (S.servers.find(x => x.id === S.serverId) || {}).afkChannelId;
      const list = (byCat.get(cat.id) || []).sort((a, b) => (a.id === afkId) - (b.id === afkId) || a.position - b.position || a.id - b.id);   // v6.11: Ausente por último
      if (!list.length && cat.id === 0) continue;
      if (cat.id) h += '<div class="cat" data-cat="' + cat.id + '"><span>' + esc(cat.name) + "</span>" + (can(PERM.ManageChannels) ? '<button class="icon-btn" style="width:20px;height:20px;font-size:14px" data-act="newChannel" data-cat="' + cat.id + '" title="Criar canal">+</button>' : "") + "</div>";
      for (const c of list) {
        const voice = c.type === "Voice";
        const un = S.unread.get(c.id);
        const people = voice ? S.voice.filter(v => v.channelId === c.id) : [];
        const since = voice ? roomSince(people) : 0;   // v7.87: cronômetro da sala (começa com o primeiro, some quando esvazia)
        h += '<div class="ch' + (c.id === S.channelId ? " active" : "") + (un && !voice ? " unread" : "") + '" data-act="' + (voice ? "voice" : "channel") + '" data-id="' + c.id + '">' +
          '<span class="ico">' + (voice ? (c.id === afkId ? "🌙" : "🔊") : c.type === "Tv" ? "📺" : c.isPrivate ? "🔒" : "#") + '</span><span class="nm">' + esc(c.name) + "</span>" +
          (since ? '<span class="vtime" data-since="' + since + '" title="Tempo de conversa nesta sala">' + clock(since) + "</span>" : "") +
          (un && un.mentions ? '<span class="badge">' + un.mentions + "</span>" : "") + "</div>";
        if (voice) {
          const dragOk = uid => uid === S.me.id || can(PERM.ModerateVoice);   // v6.11: arrastar para outra sala (o servidor confere o cargo)
          if (people.length) h += '<div class="voice-users">' + people.map(v => '<div class="voice-user' + (dragOk(v.userId) ? " drag" : "") + (v.dropping ? " dropping" : "") + '" data-act="vuser" data-uid="' + v.userId + '" data-from="' + c.id + '"' + (v.dropping ? ' title="A conexão caiu — esperando voltar (até 20 s)"' : dragOk(v.userId) ? ' title="Clique para ver as opções — arraste para outra sala de voz"' : ' title="Clique para ver as opções"') + ">" + avatar(v.userId, v.name, v.avatarUrl) + "<span>" + esc(v.name) + "</span>" + gameIcon(v.userId) + '<span class="flags">' +   // v7.38: jogo
            (v.mobile ? '<span title="No celular">📱</span>' : "") +    // v6.41 (v7.88: sem selo "PC no limite")
            (v.streaming ? "🖥️" : "") + (v.video ? "📷" : "") + (v.muted || v.serverMuted ? "🔇" : "") + (v.deafened || v.serverDeafened ? "🎧" : "") + "</span></div>").join("") + "</div>";
        }
      }
    }
    if (!h) h = '<p class="muted small" style="padding:8px">Nenhum canal.</p>';
    if (can(PERM.ManageChannels)) h += '<button class="btn link sm" style="margin:12px 0 0 4px" data-act="newChannel">+ Criar canal</button>';
    el.innerHTML = h;
  }

  // ── v7.87: cronômetro das salas de voz — começa quando o primeiro entra e some quando a sala esvazia ──
  /** início da sala (ms): o que o servidor manda (roomSince); servidor antigo → a entrada mais antiga de quem está lá */
  function roomSince(people) {
    if (!people || !people.length) return 0;
    let t = 0;
    for (const v of people) { const s = Date.parse(v.roomSince || 0) || Date.parse(v.joinedAt || 0) || 0; if (s > 946684800000 && (!t || s < t)) t = s; }
    return t;
  }
  function clock(since) {
    let s = Math.max(0, Math.floor((Date.now() - since) / 1000));
    const h = Math.floor(s / 3600), m = Math.floor(s / 60) % 60; s %= 60;
    const p = n => (n < 10 ? "0" : "") + n;
    return h ? h + ":" + p(m) + ":" + p(s) : p(m) + ":" + p(s);
  }
  setInterval(() => {
    if (document.visibilityState !== "visible") return;
    document.querySelectorAll(".vtime[data-since]").forEach(el => { const t = clock(+el.dataset.since); if (el.textContent !== t) el.textContent = t; });
  }, 1000);

  // ── v6.11: arrastar quem está numa sala de voz para outra (mouse: arrastar; dedo: segurar e arrastar) ──
  (function voiceDrag() {
    let st = null;
    const roomAt = (x, y) => { const el = document.elementFromPoint(x, y); const r = el && (el.closest('.ch[data-act="voice"]') || (el.closest(".voice-users") && el.closest(".voice-users").previousElementSibling)); return r && r.matches('.ch[data-act="voice"]') ? r : null; };
    const clear = () => { document.querySelectorAll(".ch.drop-target").forEach(x => x.classList.remove("drop-target")); if (st && st.ghost) st.ghost.remove(); if (st && st.el) st.el.classList.remove("dragging"); };
    document.addEventListener("pointerdown", e => {
      const el = e.target.closest && e.target.closest(".voice-user.drag"); if (!el || e.button > 0) return;
      st = { el, id: e.pointerId, x: e.clientX, y: e.clientY, on: false, touch: e.pointerType !== "mouse", t0: Date.now(), uid: +el.dataset.uid, from: +el.dataset.from };
      if (st.touch) st.hold = setTimeout(() => { if (st) begin(); }, 350);
    });
    function begin() {
      st.on = true; st.el.classList.add("dragging");
      const g = st.ghost = st.el.cloneNode(true); g.className = "voice-user drag-ghost"; g.style.left = st.x + "px"; g.style.top = st.y + "px"; document.body.appendChild(g);
      if (navigator.vibrate && st.touch) try { navigator.vibrate(15); } catch (e) {}
    }
    document.addEventListener("pointermove", e => {
      if (!st || e.pointerId !== st.id) return;
      const far = Math.abs(e.clientX - st.x) + Math.abs(e.clientY - st.y) > 8;
      if (!st.on) { if (st.touch) { if (far) { clearTimeout(st.hold); st = null; } return; } if (!far) return; begin(); }
      e.preventDefault();
      st.ghost.style.left = e.clientX + "px"; st.ghost.style.top = e.clientY + "px";
      const r = roomAt(e.clientX, e.clientY);
      document.querySelectorAll(".ch.drop-target").forEach(x => { if (x !== r) x.classList.remove("drop-target"); });
      if (r && +r.dataset.id !== st.from) r.classList.add("drop-target");
    }, { passive: false });
    document.addEventListener("touchmove", e => { if (st && st.on) e.preventDefault(); }, { passive: false });   // não rola a lista enquanto arrasta
    const end = async e => {
      if (!st || e.pointerId !== st.id) return;
      clearTimeout(st.hold);
      const was = st; const r = was.on ? roomAt(e.clientX, e.clientY) : null;
      clear(); st = null;
      if (!was.on) return;
      const swallow = ev => { ev.stopPropagation(); ev.preventDefault(); }; document.addEventListener("click", swallow, { capture: true, once: true }); setTimeout(() => document.removeEventListener("click", swallow, true), 50);
      if (!r || +r.dataset.id === was.from) return;
      const to = S.channels.find(x => x.id === +r.dataset.id); if (!to) return;
      if (was.uid === S.me.id) { if (window.VyVoice) window.VyVoice.open(to); return; }   // você mesmo: entra na sala
      try { if (!rt) return; await rt.invoke("VoiceMoveUser", was.uid, to.id); const v = S.voice.find(x => x.userId === was.uid); toast((v ? v.name : "A pessoa") + " foi para " + to.name, true); }
      catch (err) { toast(cleanHubError(err)); }
    };
    document.addEventListener("pointerup", end);
    document.addEventListener("pointercancel", e => { if (st && e.pointerId === st.id) { clearTimeout(st.hold); clear(); st = null; } });
  })();
  function cleanHubError(e) { const m = (e && e.message) || String(e); const i = m.indexOf("HubException:"); return i >= 0 ? m.slice(i + 13).trim() : m.replace(/^.*Exception:\s*/, ""); }

  // ── v7.38: jogo que cada pessoa está jogando (o app do Windows detecta; a web mostra) ──
  function setActivity(uid, name, icon) {
    if (!uid) return;
    if (name) S.acts.set(uid, { name: String(name).slice(0, 80), icon: /^[A-Za-z0-9+/=]{20,20000}$/.test(icon || "") ? icon : "" });
    else S.acts.delete(uid);
  }
  async function loadActivities() {
    if (!rt) return;
    try { const list = await rt.invoke("GetActivities"); S.acts.clear(); for (const a of list || []) setActivity(a.userId, a.name, a.icon); } catch (e) { return; }
    if (S.serverId > 0) { renderSidebar(); renderMembers(); }
  }
  function gameIcon(uid, inline) {
    const a = S.acts.get(uid); if (!a) return "";
    const t = ' title="Jogando ' + esc(a.name) + '"';
    return a.icon ? '<img class="game' + (inline ? " in" : "") + '" alt=""' + t + ' src="data:image/png;base64,' + a.icon + '">' : '<span class="game' + (inline ? " in" : "") + '"' + t + ">🎮</span>";
  }

  function renderMembers() {
    const el = $("#members"); if (!el) return;
    const on = S.members.filter(m => m.status && m.status !== "Offline"), off = S.members.filter(m => !m.status || m.status === "Offline");
    const row = m => { const d = decoOf(m.userId, m.deco);
      return '<div class="member' + (m.status === "Offline" ? " off" : "") + '" data-act="user" data-uid="' + m.userId + '">' + decoAv(avatar(m.userId, m.displayName, m.avatarUrl, "", m.status || "Offline"), d, 32) +
      '<span class="nm' + decoName(d) + '">' + esc(m.displayName) + (S.acts.has(m.userId) ? '<small class="playing">' + gameIcon(m.userId, true) + "Jogando " + esc(S.acts.get(m.userId).name) + "</small>" : "") + "</span>" + (d && d.pet && IT() ? IT().petSvg(d.pet, 22) : "") + "</div>"; };   // v7.04 (v7.38: jogando)
    el.innerHTML = (on.length ? "<h4>Online — " + on.length + "</h4>" + on.map(row).join("") : "") + (off.length ? "<h4>Offline — " + off.length + "</h4>" + off.map(row).join("") : "");
  }

  // ── início (DMs e amigos) ──────────────────────────────────
  async function loadDms() {
    try { S.dms = await Api.get("/api/social/dms"); } catch (e) {}
    pushShareTargets();   // v7.54
    renderRail(); if (S.serverId === null) renderDmList();
  }
  function renderDmList() {
    const el = $("#sideList"); if (!el) return;
    let h = '<div class="ch' + (S.view === "home" ? " active" : "") + '" data-act="home"><span class="ico">🏠</span><span class="nm">Início</span></div>' +   // v6.97
      '<div class="ch' + (S.view === "friends" ? " active" : "") + '" data-act="friends"><span class="ico">👥</span><span class="nm">Amigos</span></div><div class="cat"><span>Mensagens diretas</span></div>';
    if (!S.dms.length) h += '<p class="muted small" style="padding:4px 8px">Nenhuma conversa ainda. Abra pela lista de amigos ou clicando em alguém.</p>';
    for (const d of S.dms) {
      h += '<div class="dm-row' + (d.id === S.dmId ? " active" : "") + (d.unread ? " unread" : "") + '" data-act="dm" data-id="' + d.id + '" data-uid="' + d.otherUserId + '">' + avatar(d.otherUserId, d.displayName || d.username, d.avatarUrl, "", d.status || "Offline") +
        '<span class="nm">' + esc(d.displayName || d.username) + "<small>" + esc(d.lastMessage || "") + "</small></span>" + (d.unread ? '<span class="badge" style="background:var(--red);color:#fff;border-radius:8px;padding:0 5px;font-size:11px;font-weight:700">' + d.unread + "</span>" : "") + "</div>";
    }
    el.innerHTML = h;
  }
  /** v6.97: tela de Início — amigos e conversas numa faixa (de lado) e, embaixo, as últimas novidades */
  function openHome() {
    leaveCurrent();
    S.serverId = null; S.view = "home"; S.dmId = null; S.dm = null; S.thread = null; S.members = []; S.emojis = new Map();
    $("#sideHead").innerHTML = "<span>Mensagens diretas</span>";
    renderRail(); renderDmList(); renderHome();
    if (location.hash !== "#/inicio") location.hash = "#/inicio";
  }
  function openFriends(tab) {
    leaveCurrent();
    S.serverId = null; S.view = "friends"; S.dmId = null; S.dm = null; S.thread = null; S.members = []; S.emojis = new Map();
    if (tab) S.friendsTab = tab;
    $("#sideHead").innerHTML = "<span>Mensagens diretas</span>";
    renderRail(); renderDmList(); renderFriends();
    location.hash = "#/friends";
  }

  // ── v6.97: Início ──
  const agoText = iso => {
    const d = new Date(iso), s = Math.max(0, (Date.now() - d.getTime()) / 1000);
    if (s < 60) return "agora"; if (s < 3600) return Math.floor(s / 60) + " min"; if (s < 86400) return Math.floor(s / 3600) + " h";
    if (s < 7 * 86400) return Math.floor(s / 86400) + (Math.floor(s / 86400) === 1 ? " dia" : " dias");
    return pad(d.getDate()) + "/" + pad(d.getMonth() + 1);
  };
  let homeTimer = null, homeSeq = 0, homeFriends = null, homeFeed = null, homeFetchedAt = 0;
  /** refetch = buscar as novidades de novo (no máximo a cada 15 s — servidor movimentado não vira uma enxurrada de pedidos) */
  function renderHomeSoon(refetch) {
    clearTimeout(homeTimer);
    homeTimer = setTimeout(() => { if (S.view === "home" && S.serverId === null) renderHome(!(refetch && Date.now() - homeFetchedAt > 15000)); }, 400);
  }
  /** pessoas da faixa: amigos + quem já conversou com você; online primeiro, depois a conversa mais recente */
  function homePeople() {
    const map = new Map();
    for (const d of S.dms) map.set(d.otherUserId, { uid: d.otherUserId, name: d.displayName || d.username, avatar: d.avatarUrl, status: d.status || "Offline", at: d.lastAt ? Date.parse(d.lastAt) : 0, unread: d.unread || 0, dm: d.id });
    for (const f of homeFriends || []) {
      const x = map.get(f.id);
      if (x) { x.friend = true; x.status = f.status || x.status; }
      else map.set(f.id, { uid: f.id, name: f.displayName || f.username, avatar: f.avatarUrl, status: f.status || "Offline", at: 0, unread: 0, friend: true });
    }
    const on = p => p.status && p.status !== "Offline" ? 1 : 0;
    return [...map.values()].sort((a, b) => on(b) - on(a) || b.unread - a.unread || b.at - a.at || a.name.localeCompare(b.name, "pt-BR"));
  }
  /** cached = desenha de novo com o que já tem (presença/mensagem nova) sem buscar o servidor */
  async function renderHome(cached) {
    const main = $("#main"); if (!main || S.view !== "home") return;
    const seq = ++homeSeq;
    if (!$("#homeBox")) {
      main.innerHTML = '<div class="main-head"><button class="icon-btn menu-toggle" data-act="toggleSide">☰</button><span class="ico">🏠</span><span class="t">Início</span><span class="sp"></span>' +
        '<button class="icon-btn" data-act="friends" title="Amigos">👥</button></div>' + emailBanner() +
        '<div class="home" id="homeBox"><div class="home-sec">AMIGOS E CONVERSAS</div><div class="home-people" id="homePeople">' +
        '<div class="skel home-skel">' + '<i class="sk c"></i>'.repeat(6) + '</div></div><div class="home-sec">ÚLTIMAS NOVIDADES</div><div class="home-feed" id="homeFeed">' + skel("list", 5) + "</div></div>";
    }
    if (!cached || !homeFeed) {
      const [fr, fd] = await Promise.all([Api.get("/api/social/friends").catch(() => homeFriends || []), Api.get("/api/home/feed").catch(() => homeFeed)]);
      if (seq !== homeSeq || S.view !== "home") return;
      homeFriends = fr; homeFeed = fd || { messages: [], voice: [] }; homeFetchedAt = Date.now();
    }
    const pe = $("#homePeople"), fe = $("#homeFeed"); if (!pe || !fe) return;
    // faixa de pessoas (desliza para o lado)
    const people = homePeople();
    pe.innerHTML = '<button class="hp hp-add" data-act="homeAdd" title="Adicionar amigo"><span class="hp-plus">＋</span><span class="hp-n">Adicionar</span></button>' +
      people.map(p => '<button class="hp" data-act="homePerson" data-uid="' + p.uid + '"' + (p.dm ? ' data-dm="' + p.dm + '"' : "") + ' title="' + esc(p.name) + '">' +
        avatar(p.uid, p.name, p.avatar, "hp-av", p.status) + (p.unread ? '<span class="hp-badge">' + (p.unread > 99 ? "99+" : p.unread) + "</span>" : "") +
        '<span class="hp-n">' + esc(String(p.name).split(" ")[0]) + "</span></button>").join("") +
      (people.length ? "" : '<p class="muted small hp-empty">Seus amigos e as pessoas com quem você conversar aparecem aqui.</p>');
    // novidades: salas com gente agora, depois mensagens dos servidores e conversas, da mais nova para a mais antiga
    let h = "";
    const voice = homeFeed.voice || [];
    if (voice.length) h += '<div class="home-sub">AGORA NAS SALAS</div>' + voice.map(v =>
      '<div class="hf hf-voice" data-act="homeOpen" data-sid="' + v.serverId + '" data-vid="' + v.channelId + '"><div class="act-ic">' + (v.video ? "🎥" : "🔊") + '</div><div class="nm"><b>' + esc(v.channelName) +
      "</b><small>" + esc(v.serverName) + " · " + v.count + (v.count === 1 ? " pessoa" : " pessoas") + '</small></div><div class="hf-stack">' +
      (v.people || []).slice(0, 4).map(x => avatar(x.userId, x.name, x.avatarUrl, "hf-av")).join("") + "</div></div>").join("");
    const items = [];
    for (const m of homeFeed.messages || []) items.push({ at: Date.parse(m.at), html:
      '<div class="hf' + (m.unread ? " unread" : "") + '" data-act="homeOpen" data-sid="' + m.serverId + '" data-cid="' + m.channelId + '">' + avatar(m.userId, m.displayName, m.avatarUrl) +
      '<div class="nm"><b>' + esc(m.mine ? "Você" : m.displayName) + ' <span class="hf-where">em #' + esc(m.channelName) + " · " + esc(m.serverName) + "</span></b><small>" + esc(m.preview) + "</small></div>" +
      '<span class="hf-t">' + agoText(m.at) + "</span></div>" });
    for (const d of S.dms) if (d.lastAt && d.lastMessage) items.push({ at: Date.parse(d.lastAt), html:
      '<div class="hf' + (d.unread ? " unread" : "") + '" data-act="dm" data-id="' + d.id + '" data-uid="' + d.otherUserId + '">' + avatar(d.otherUserId, d.displayName || d.username, d.avatarUrl, "", d.status || "Offline") +
      '<div class="nm"><b>' + esc(d.displayName || d.username) + ' <span class="hf-where">mensagem direta</span></b><small>' + esc(d.lastMessage) + "</small></div>" +
      '<span class="hf-t">' + agoText(d.lastAt) + "</span></div>" });
    const news = S.inbox && S.inbox.items && S.inbox.items[0];
    if (news && news.createdAt) items.push({ at: Date.parse(news.createdAt), html:
      '<div class="hf' + (S.inbox.unread ? " unread" : "") + '" data-act="act" data-kind="inbox"><div class="act-ic">📣</div><div class="nm"><b>Novidades do VYRON</b><small>' + esc(news.title || "") + "</small></div>" +
      '<span class="hf-t">' + agoText(news.createdAt) + "</span></div>" });
    items.sort((a, b) => b.at - a.at);
    if (items.length) h += '<div class="home-sub">RECENTES</div>' + items.slice(0, 30).map(x => x.html).join("");
    fe.innerHTML = h || '<div class="empty"><div style="font-size:42px">✨</div><p>Nada novo por aqui ainda. Entre num servidor ou chame alguém para conversar.</p></div>';
  }
  async function openHomeItem(d) {
    const sid = +d.sid;
    if (!S.servers.some(x => x.id === sid)) await loadServers();
    if (!S.servers.some(x => x.id === sid)) { toast("Você não está mais nesse servidor."); return; }
    if (d.cid) { await openServer(sid, +d.cid); return; }
    await openServer(sid);   // sala de voz: abre o servidor com a sala na lista (entrar é um toque nela)
    if (narrowNow()) $("#app").classList.add("show-side");
    const row = document.querySelector('#sideList [data-act="voice"][data-id="' + (+d.vid) + '"]'); if (row) { row.scrollIntoView({ block: "center" }); row.classList.add("flash"); setTimeout(() => row.classList.remove("flash"), 1600); }
  }

  let friendsTimer = null;
  function renderFriendsSoon() { clearTimeout(friendsTimer); friendsTimer = setTimeout(() => { if (S.serverId === null && S.view === "friends") renderFriends(); }, 250); }
  async function renderFriends() {
    const main = $("#main");
    const tab = S.friendsTab;
    main.innerHTML = '<div class="main-head"><button class="icon-btn menu-toggle" data-act="toggleSide">☰</button><span class="ico">👥</span><span class="t">Amigos</span><div class="tabs">' +
      [["online", "Online"], ["all", "Todos"], ["pending", "Pendentes"], ["add", "Adicionar amigo"]].map(([k, t]) => '<button class="tab' + (k === "add" ? " add" : "") + (tab === k ? " active" : "") + '" data-act="ftab" data-tab="' + k + '">' + t + "</button>").join("") +
      '</div></div>' + emailBanner() + '<div class="friends" id="friends">' + skel("list", 6) + '</div>';
    const box = $("#friends");
    try {
      if (tab === "add") {
        // v6.78: procura enquanto digita (nome de usuário ou nome), mostra o que vocês têm em comum e sugestões
        box.innerHTML = '<h3 style="margin:0 0 4px;color:var(--text)">Adicionar amigo</h3><p class="muted" style="margin:0 0 12px">Procure pelo nome de usuário (com ou sem @) ou pelo nome de quem está nos seus servidores.</p>' +
          '<div style="display:flex;gap:8px"><input class="input" id="fq" placeholder="Digite um nome de usuário ou nome" style="flex:1" maxlength="40" autocomplete="off" spellcheck="false"><button class="btn primary" data-act="fsearch">Procurar</button></div><div id="fres" class="find-res" style="margin-top:12px"></div>';
        const fq = $("#fq"); fq.value = S.findQ || "";
        fq.addEventListener("keydown", e => { if (e.key === "Enter") { clearTimeout(findTimer); searchUsers(); } });
        fq.addEventListener("input", () => { S.findQ = fq.value; clearTimeout(findTimer); findTimer = setTimeout(searchUsers, 300); });
        fq.focus(); searchUsers();
        return;
      }
      if (tab === "pending") {
        const list = await Api.get("/api/social/friends/pending");
        box.innerHTML = list.length ? "<p class='muted small'>PENDENTES — " + list.length + "</p>" + list.map(p => '<div class="friend">' + avatar(p.userId, p.displayName, "") +
          '<div class="nm">' + esc(p.displayName) + "<small>" + (p.incoming ? "Pedido recebido" : "Pedido enviado") + "</small></div>" +
          (p.incoming ? '<button class="btn success sm" data-act="faccept" data-id="' + p.id + '">Aceitar</button><button class="btn sm" data-act="freject" data-id="' + p.id + '">Recusar</button>' : "") + "</div>").join("")
          : '<div class="empty">Nenhum pedido pendente.</div>';
        return;
      }
      let list = await Api.get("/api/social/friends");
      if (tab === "online") list = list.filter(f => f.status && f.status !== "Offline");
      box.innerHTML = list.length ? "<p class='muted small'>" + (tab === "online" ? "ONLINE" : "TODOS OS AMIGOS") + " — " + list.length + "</p>" + list.map(f => '<div class="friend" data-uid="' + f.id + '" data-name="' + esc(f.displayName) + '">' + avatar(f.id, f.displayName, f.avatarUrl, "", f.status || "Offline").replace('class="av ', 'data-act="user" data-uid="' + f.id + '" data-name="' + esc(f.displayName) + '" class="av ') +
        '<div class="nm"><span data-act="user" data-uid="' + f.id + '" data-name="' + esc(f.displayName) + '" style="cursor:pointer">' + esc(f.displayName) + "</span>" + "<small>" + esc(f.username) + '</small></div><button class="btn sm" data-act="dmWith" data-uid="' + f.id + '">Mensagem</button></div>').join("")
        : '<div class="empty">' + (tab === "online" ? "Nenhum amigo online agora." : "Você ainda não adicionou amigos.") + "</div>";
    } catch (e) { box.innerHTML = '<div class="empty">' + esc(e.message) + "</div>"; }
  }
  // ── v6.78: encontrar pessoas ──
  let findTimer = null, findSeq = 0;
  function mutualText(u) {
    const p = [];
    if (u.mutualFriends) p.push(u.mutualFriends + (u.mutualFriends === 1 ? " amigo" : " amigos") + " em comum");
    if (u.mutualServers) p.push(u.mutualServers + (u.mutualServers === 1 ? " servidor" : " servidores") + " em comum");
    return p.join(" · ");
  }
  function findActions(u) {
    switch (u.relationship) {
      case "Friend": return '<span class="find-tag ok">✓ Amigos</span><button class="btn sm" data-act="dmWith" data-uid="' + u.id + '">Mensagem</button>';
      case "Outgoing": return '<span class="find-tag">Pedido enviado</span><button class="btn sm" data-act="fcancel" data-uid="' + u.id + '" title="Cancelar o pedido">Cancelar</button>';
      case "Incoming": return '<button class="btn success sm" data-act="faccept" data-id="' + u.requestId + '">Aceitar</button><button class="btn sm" data-act="freject" data-id="' + u.requestId + '">Recusar</button>';
      default: return u.canRequest === false ? '<span class="find-tag muted" title="' + esc(u.reason || "") + '">' + esc(u.reason || "Não aceita pedidos") + "</span>"
        : '<button class="btn primary sm" data-act="frequest" data-uid="' + u.id + '">Enviar pedido</button>';
    }
  }
  function findRow(u) {
    const mt = mutualText(u);
    return '<div class="friend find-row">' + avatar(u.id, u.displayName, u.avatarUrl || "", "", u.relationship === "Friend" ? (u.status || "Offline") : undefined) +
      '<div class="nm">' + (mt || u.relationship !== "None" ? '<span data-act="user" data-uid="' + u.id + '" style="cursor:pointer">' + esc(u.displayName) + "</span>" : esc(u.displayName)) + '<small>@' + esc(u.username) + (u.relationship === "Incoming" ? " · quer ser seu amigo" : "") + "</small>" +
      (mt ? '<small class="find-mutual">' + esc(mt) + "</small>" : "") + "</div>" + findActions(u) + "</div>";
  }
  async function searchUsers() {
    const fq = $("#fq"), res = $("#fres"); if (!fq || !res) return;
    const q = fq.value.trim().replace(/^@+/, "").trim(); S.findQ = fq.value;
    const seq = ++findSeq;
    try {
      if (q.length < 2) {
        const sug = await Api.get("/api/social/users/suggestions");
        if (seq !== findSeq) return;
        res.innerHTML = (q.length === 1 ? '<p class="muted">Digite pelo menos 2 letras.</p>' : "") +
          (sug.length ? "<p class='muted small'>PESSOAS QUE VOCÊ TALVEZ CONHEÇA</p>" + sug.map(findRow).join("")
            : q.length ? "" : '<p class="muted">Entre em servidores e faça amigos: quem estiver com você por lá aparece aqui como sugestão.</p>');
        return;
      }
      res.innerHTML = res.innerHTML || '<p class="muted">Procurando...</p>';
      const list = await Api.get("/api/social/users/search?q=" + encodeURIComponent(q));
      if (seq !== findSeq) return;
      res.innerHTML = list.length ? "<p class='muted small'>RESULTADOS — " + list.length + "</p>" + list.map(findRow).join("")
        : '<p class="muted">Ninguém encontrado com "' + esc(q) + '". Confira o nome de usuário (ex.: @maria_23). Pelo nome de exibição só aparece quem tem algo em comum com você.</p>';
    } catch (e) { if (seq === findSeq) res.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; }
  }
  function refreshFriendsView() { if (S.view === "activity") { renderActivity(); return; } if (S.friendsTab === "add" && $("#fres")) searchUsers(); else renderFriends(); }

  // ── v6.89: Notificações (aba do celular) — tudo o que espera por você num lugar só ──
  const chanNames = new Map();   // canal → { name, serverId } (servidores que não estão abertos)
  async function loadPendingCount() {
    try { const list = await Api.get("/api/social/friends/pending"); S.pendingList = list; S.pendingIn = list.filter(p => p.incoming).length; }
    catch (e) { S.pendingList = S.pendingList || []; }
    renderTabbar();
  }
  /** v7.04: Arsenal Abissal (loja de itens, inventário, extrato de pérolas) */
  function openArsenal(tab) {
    const back = /^#arsenal-ok/.test(location.hash);
    leaveCurrent();
    S.serverId = null; S.view = "arsenal"; S.dmId = null; S.dm = null; S.thread = null; S.members = []; S.emojis = new Map();
    $("#sideHead").innerHTML = "<span>Mensagens diretas</span>";
    renderRail(); renderDmList();
    location.hash = "#/arsenal";
    if (back) setTimeout(() => toast("Pagamento recebido! As pérolas entram assim que o Mercado Pago aprovar.", true), 800);
    if (!window.VyArsenal) $("#main").innerHTML = '<div class="empty">Carregando…</div>';
    need("VyArsenal").then(m => { if (S.view === "arsenal") m.open($("#main"), tab); }, () => { if (S.view === "arsenal") $("#main").innerHTML = lazyFail; });
  }
  /** v7.43: 🕹️ Jogos no meio do app (catálogo e o jogo aberto). channelId = jogar com a sala de voz em que você está. */
  function openGames(slug, channelId) {
    leaveCurrent();
    S.serverId = null; S.view = "games"; S.dmId = null; S.dm = null; S.thread = null; S.members = []; S.emojis = new Map();
    $("#sideHead").innerHTML = "<span>Mensagens diretas</span>";
    renderRail(); renderDmList();
    location.hash = "#/jogos";
    const room = channelId || (window.VyVoice && window.VyVoice.channelId) || null;
    if (!window.VyGames) $("#main").innerHTML = '<div class="empty">Carregando…</div>';
    need("VyGames").then(m => {
      if (S.view !== "games") return;
      if (slug) m.open($("#main"), slug, channelId || null, { channelId: room });
      else m.catalog($("#main"), { channelId: room });
    }, () => { if (S.view === "games") $("#main").innerHTML = lazyFail; });
  }
  function openActivity() {
    leaveCurrent();
    S.serverId = null; S.view = "activity"; S.dmId = null; S.dm = null; S.thread = null; S.members = []; S.emojis = new Map();
    $("#sideHead").innerHTML = "<span>Mensagens diretas</span>";
    renderRail(); renderDmList();
    location.hash = "#/atividade";
    renderActivity();
  }
  /** refresh = só atualiza a lista (chegou menção/DM), sem esqueleto e sem buscar os pedidos de novo */
  async function renderActivity(refresh) {
    const main = $("#main"); if (!main || S.view !== "activity") return;
    if (!refresh || !$("#actBox")) {
      main.innerHTML = '<div class="main-head"><button class="icon-btn menu-toggle" data-act="toggleSide">☰</button><span class="ico">🔔</span><span class="t">Notificações</span></div>' +
        '<div class="activity" id="actBox">' + skel("list", 5) + "</div>";
      await loadPendingCount();
    }
    // nomes dos canais com menção (dos servidores que não estão abertos agora)
    const sids = [...new Set([...S.unread.entries()].filter(([cid, v]) => v.mentions && !chanNames.has(cid)).map(([, v]) => v.serverId))];
    await Promise.all(sids.map(async sid => {
      try { for (const c of await Api.get("/api/servers/" + sid + "/channels")) chanNames.set(c.id, { name: c.name, serverId: sid }); } catch (e) {}
    }));
    if (S.view !== "activity") return;
    const box = $("#actBox"); if (!box) return;
    const srvName = id => { const x = S.servers.find(v => v.id === id); return x ? x.name : "Servidor"; };
    const row = (icon, title, sub, n, attrs) => '<div class="act-row" data-act="act" ' + attrs + ">" + icon + '<div class="nm"><b>' + esc(title) + "</b><small>" + esc(sub) + "</small></div>" +
      (n ? '<span class="act-n">' + (n > 99 ? "99+" : n) + "</span>" : "") + "</div>";
    let h = "";
    const ment = [...S.unread.entries()].filter(([, v]) => v.mentions).sort((a, b) => b[1].mentions - a[1].mentions);
    if (ment.length) h += '<div class="act-sec">MENÇÕES</div>' + ment.map(([cid, v]) => {
      const c = chanNames.get(cid) || S.channels.find(x => x.id === cid);
      return row('<div class="act-ic">@</div>', "#" + (c ? c.name : "canal"), srvName(v.serverId), v.mentions, 'data-kind="mention" data-sid="' + v.serverId + '" data-cid="' + cid + '"');
    }).join("");
    const dms = S.dms.filter(d => d.unread);
    if (dms.length) h += '<div class="act-sec">MENSAGENS DIRETAS</div>' + dms.map(d =>
      row(avatar(d.otherUserId, d.displayName || d.username, d.avatarUrl, "", d.status || "Offline"), d.displayName || d.username, d.lastMessage || "", d.unread, 'data-kind="dm" data-id="' + d.id + '"')).join("");
    const inc = (S.pendingList || []).filter(p => p.incoming);
    if (inc.length) h += '<div class="act-sec">PEDIDOS DE AMIZADE</div>' + inc.map(p => '<div class="act-row">' + avatar(p.userId, p.displayName, "") +
      '<div class="nm"><b>' + esc(p.displayName) + '</b><small>Quer ser seu amigo</small></div><button class="btn success sm" data-act="faccept" data-id="' + p.id + '">Aceitar</button><button class="btn sm" data-act="freject" data-id="' + p.id + '">Recusar</button></div>').join("");
    if (S.inbox && S.inbox.unread) h += '<div class="act-sec">VYRON</div>' + row('<div class="act-ic">📣</div>', "Novidades do VYRON", (S.inbox.items[0] && S.inbox.items[0].title) || "", S.inbox.unread, 'data-kind="inbox"');
    box.innerHTML = h || '<div class="empty"><div style="font-size:42px">🔔</div><p>Tudo em dia! Quando alguém te mencionar, mandar mensagem ou pedir amizade, aparece aqui.</p></div>';
  }
  async function openActivityItem(d) {
    if (d.kind === "mention") {
      const sid = +d.sid, cid = +d.cid;
      if (!S.servers.some(x => x.id === sid)) await loadServers();
      if (!S.servers.some(x => x.id === sid)) { toast("Você não está mais nesse servidor."); return; }
      await openServer(sid, cid);
    } else if (d.kind === "dm") {
      const dm = S.dms.find(x => x.id === +d.id); if (dm) await openDm(dm);
    } else if (d.kind === "inbox") openInbox();
  }

  function emailBanner() {
    if (!S.me) return "";
    if (!S.me.email) return '<div class="banner"><span>📧 Sua conta ainda não tem e-mail. Adicione para recuperar o acesso se esquecer a senha.</span><button class="btn sm" data-act="settings" data-sec="account">Adicionar e-mail</button></div>';
    // v7.16: e-mail com problema (domínio que não recebe, digitação, descartável) ou ainda não confirmado
    if (S.me.emailIssue) return '<div class="banner warn"><span>⚠️ O e-mail <b>' + esc(S.me.email) + "</b> parece estar errado (" + esc(S.me.emailIssueLabel || "não recebe e-mails") + "). Corrija para não perder o acesso à conta.</span>" +
      '<button class="btn sm" data-act="settings" data-sec="account">Corrigir e-mail</button></div>';
    if (!S.me.emailConfirmed && S.me.emailCanConfirm && !S.emailBannerHidden) return '<div class="banner"><span>📧 Confirme o seu e-mail: mandamos um link para <b>' + esc(S.me.email) + "</b> (veja também o spam).</span>" +
      '<button class="btn sm" data-act="resendEmail">Mandar de novo</button><button class="btn sm link" data-act="settings" data-sec="account">Trocar e-mail</button><button class="icon-btn" data-act="hideEmailBanner" title="Fechar" style="width:24px;height:24px;font-size:12px">✕</button></div>';
    return "";
  }
  async function resendEmail() {
    try { const r = await Api.post("/api/auth/email/resend"); toast(r.message || "Link enviado.", true); } catch (e) { toast(e.message); }
  }

  // ── abrir canal / DM ───────────────────────────────────────
  function leaveCurrent() {
    if (window.VyGames) VyGames.unmount();   // v7.43: saiu do jogo → fecha de verdade (memória volta)
    if (rt && S.channelId) rt.invoke("LeaveChannel", S.channelId).catch(() => {});
    if (rt && S.dmId) rt.invoke("LeaveDirect", S.dmId).catch(() => {});
    S.channelId = null; S.typers.clear(); S.replyTo = null; S.editing = null; closePicker();
    if (window.VyAudioMsg) { VyAudioMsg.cancel(); VyAudioMsg.stopAll(); }   // v6.21: trocou de conversa
    $("#app") && $("#app").classList.remove("show-side");
  }

  function chatLayout(title, icon, withMembers) {
    $("#main").innerHTML = '<div class="main-head"><button class="icon-btn menu-toggle" data-act="toggleSide">☰</button><span class="ico">' + icon + '</span><span class="t">' + esc(title) + '</span><span class="sp"></span>' +
      (S.view === "dm" && S.dm ? '<button class="icon-btn" data-act="dmCall" title="Chamada de voz">📞</button><button class="icon-btn" data-act="dmVideo" title="Chamada de vídeo">🎥</button>' : "") +   // v6.8
      '<button class="icon-btn" data-act="pins" title="Mensagens fixadas">📌</button>' +
      (withMembers ? '<input class="input search-box" id="searchBox" placeholder="Buscar" maxlength="200" title="Filtros: from:nome  in:canal  has:image/video/file/link/pin">' : "") +
      (withMembers ? '<button class="icon-btn" data-act="toggleMembers" title="Membros">👥</button>' : "") + "</div>" + emailBanner() +
      '<div class="content-row"><div class="chat"><div class="messages" id="msgs"></div><div class="typing" id="typing"></div><div class="composer" id="composer"></div></div>' +
      '<div class="thread hidden" id="thread"></div><aside class="side-panel hidden" id="sidePanel"></aside>' + (withMembers ? '<aside class="members" id="members"></aside>' : "") + "</div>";
    const sb = $("#searchBox");
    if (sb) sb.addEventListener("keydown", e => { if (e.key === "Enter") { e.preventDefault(); runSearch(sb.value.trim(), 0); } else if (e.key === "Escape") { sb.value = ""; closeSidePanel(); } });
    $("#msgs").addEventListener("scroll", onScroll);
    $("#msgs").innerHTML = skel("msgs");   // v6.88: some quando o histórico chega (renderMessages troca tudo)
    renderComposer();
    if (withMembers) renderMembers();
  }

  async function openChannel(id, around) {
    const c = S.channels.find(x => x.id === id); if (!c) return;
    if (c.type === "Voice") { if (window.VyVoice) window.VyVoice.open(c); else voiceInfo(c); return; }
    if (around && S.channelId === id) { await jumpTo(around); return; }
    leaveCurrent();
    S.channelId = id; S.view = "chat"; S.thread = null;
    S.unread.delete(id);
    location.hash = "#/s/" + S.serverId + "/" + id;
    saveLast(S.serverId, id);   // v7.26: abre direto aqui da próxima vez
    clearNotices("ch-" + id);   // v6.82 / v7.87: aviso do Android e do navegador some ao abrir
    renderRail(); renderSidebar();
    chatLayout(c.name, c.type === "Tv" ? "📺" : "#", true);
    if (c.type === "Tv") need("VyTv").then(m => { if (S.channelId === id && S.view === "chat") m.mount(c); }, () => {});   // v6.23: faixa da TV (tocador completo no app para Windows)
    if (rt) rt.invoke("JoinChannel", id).catch(() => {});
    await reloadHistory(around);
    if (!around) markRead();
  }

  async function openDm(d) {
    leaveCurrent();
    if (S.serverId !== null) { S.serverId = null; S.members = []; S.emojis = new Map(); $("#sideHead").innerHTML = "<span>Mensagens diretas</span>"; }
    S.dmId = d.id; S.dm = d; S.view = "dm"; S.thread = null;
    location.hash = "#/dm/" + d.id;
    clearNotices("dm-" + d.id);   // v6.82 / v7.87
    renderRail(); renderDmList();
    chatLayout(d.displayName || d.username, "@", false);
    if (rt) rt.invoke("JoinDirect", d.id).catch(() => {});
    await reloadHistory();
    markRead();
  }

  async function reloadHistory(around) {
    const cid = S.channelId, dm = S.dmId;
    try {
      let list;
      const q = "?take=60" + (around ? "&around=" + around : "");
      if (cid) list = (await Api.get("/api/channels/" + cid + "/messages" + q)).map(m => normChannel(m));
      else if (dm) list = (await Api.get("/api/social/dms/" + dm + "/messages" + q)).map(normDm);
      else return;
      if (cid !== S.channelId || dm !== S.dmId) return;
      S.messages = list; S.byId = new Map(list.map(m => [m.id, m])); S.hasMore = around ? true : list.length >= 60;
      S.newSince = seenGet(seenKey());   // v7.38: linha "Novas mensagens" desde a última vez que você viu esta conversa
      renderMessages(false);
      if (around) setTimeout(() => flashMessage(around), 50);
      else { const nl = $("#msgs .new-line"); if (nl) { const el = $("#msgs"); el.scrollTop = Math.max(0, nl.offsetTop - 90); } }
    } catch (e) { const el = $("#msgs"); if (el) el.innerHTML = '<div class="empty">' + esc(e.message) + "</div>"; }
  }

  async function loadOlder() {
    if (!S.hasMore || S.loadingOlder || !S.messages.length) return;
    S.loadingOlder = true;
    const cid = S.channelId, dm = S.dmId, before = S.messages[0].id;
    try {
      let list;
      if (cid) list = (await Api.get("/api/channels/" + cid + "/messages?take=60&before=" + before)).map(m => normChannel(m));
      else list = (await Api.get("/api/social/dms/" + dm + "/messages?take=60&before=" + before)).map(normDm);
      if (cid !== S.channelId || dm !== S.dmId) return;
      const older = list.filter(m => !S.byId.has(m.id));
      S.messages = older.concat(S.messages); for (const m of older) S.byId.set(m.id, m);
      S.hasMore = list.length >= 60;
      const el = $("#msgs"), h = el.scrollHeight, top = el.scrollTop;
      renderMessages(true);
      el.scrollTop = top + (el.scrollHeight - h);
    } catch (e) { toast(e.message); }
    finally { S.loadingOlder = false; }
  }
  function onScroll(e) { if (e.target.scrollTop < 200) loadOlder(); }
  function flashMessage(id) {
    const n = $('#msgs .msg[data-id="' + id + '"]'); if (!n) return false;
    n.scrollIntoView({ block: "center" }); n.classList.add("flash"); setTimeout(() => n.classList.remove("flash"), 1800);
    return true;
  }
  /** v5.9: vai até uma mensagem do canal/conversa atual (carrega o trecho se não estiver na tela) */
  async function jumpTo(id) {
    if (flashMessage(id)) return;
    await reloadHistory(id);
  }

  // ── v7.38: até onde você já viu cada conversa (neste navegador) — para a linha "Novas mensagens" ──
  const SEEN_KEY = "vyron.seen";
  const seenKey = () => S.channelId ? "c" + S.channelId : S.dmId ? "d" + S.dmId : "";
  function seenMap() { try { return JSON.parse(localStorage.getItem(SEEN_KEY) || "{}") || {}; } catch (e) { return {}; } }
  function seenGet(k) { return k ? +(seenMap()[k] || 0) : 0; }
  function seenSet(k, id) {
    if (!k || !id) return;
    try {
      const m = seenMap(); if ((+m[k] || 0) >= id) return;
      m[k] = id;
      const keys = Object.keys(m); if (keys.length > 400) for (const x of keys.slice(0, keys.length - 400)) delete m[x];   // guarda as 400 mais recentes
      localStorage.setItem(SEEN_KEY, JSON.stringify(m));
    } catch (e) {}
  }

  async function markRead() {
    if (!document.hasFocus() || !S.messages.length) return;
    const last = S.messages[S.messages.length - 1].id;
    seenSet(seenKey(), last);   // v7.38
    try {
      if (S.channelId) { await Api.post("/api/channels/" + S.channelId + "/read", { messageId: last }); S.unread.delete(S.channelId); renderRail(); renderSidebar(); }
      else if (S.dmId) { await Api.post("/api/social/dms/" + S.dmId + "/read"); const d = S.dms.find(x => x.id === S.dmId); if (d && d.unread) { d.unread = 0; renderRail(); renderDmList(); } }
    } catch (e) {}
  }

  // ── mensagens ──────────────────────────────────────────────
  function normChannel(m, att) {
    return {
      id: m.id, channelId: m.channelId, userId: m.userId, type: m.type || "Text", content: m.content || "", createdAt: m.createdAt,
      authorName: m.displayName || m.username || ("Usuário " + m.userId), username: m.username || "", avatarUrl: m.avatarUrl || "",
      reply: m.reply || null, edited: !!m.editedAt, reactions: m.reactions || [], attachment: att || m.attachment || null,
      threadId: m.threadId || null, threadCount: m.threadCount || 0, threadLastAt: m.threadLastAt || null, bot: !!m.bot, dm: false, expiresAt: m.expiresAt || null,
      pinned: !!m.pinnedAt, deco: m.deco || null,   // v7.04: itens (moldura, nome, selo, bolha)
      card: m.card || null,   // v7.31: cartão com botões (loja)
      sticker: m.sticker || null   // v7.64: figurinha
    };
  }
  function normDm(m) {
    const mine = m.senderUserId === S.me.id;
    const peer = (S.dm && (!m.conversationId || S.dm.id === m.conversationId) ? S.dm : (S.dms || []).find(d => d.id === m.conversationId)) || S.dm || {};   // v7.66: a conversa certa (nome da pessoa certa)
    return {
      id: m.id, channelId: 0, userId: m.senderUserId, type: m.type || "Text", content: m.content || "", createdAt: m.createdAt,
      authorName: mine ? S.me.displayName : (peer.displayName || peer.username || "Usuário"), username: mine ? S.me.username : (peer.username || ""),
      avatarUrl: mine ? S.me.avatarUrl : (peer.avatarUrl || ""), reply: m.reply || null, edited: !!m.editedAt, reactions: m.reactions || [],
      attachment: m.attachment || null, threadId: null, threadCount: 0, bot: false, dm: true, expiresAt: m.expiresAt || null,
      pinned: !!m.pinnedAt, deco: m.deco || null,   // v7.04: itens (moldura, nome, selo, bolha)
      sticker: m.sticker || null   // v7.64
    };
  }
  const isPin = m => (m.type || "").toLowerCase() === "pin" || isCallLog(m);
  const isCallLog = m => (m.type || "").toLowerCase() === "call";   // v7.39: 📞 chamada perdida / recusada / duração
  const ALL_RX = /(^|[\s(])@all(?![\w]|\.\w)/i;   // v7.75: @all marca todos do canal (o servidor só aceita de quem tem "Gerenciar mensagens")
  const mentionsMe = m => m.userId !== S.me.id && ((!m.dm && ALL_RX.test(m.content || "")) || new RegExp("(^|[\\s(])@" + S.me.username.replace(/[.*+?^${}()|[\]\\]/g, "\\$&") + "(?![\\w]|\\.\\w)", "i").test(m.content) || (m.reply && m.reply.userId === S.me.id));
  function startsGroup(m, prev) {
    if (!prev || isPin(prev) || m.reply) return true;
    if (prev.userId !== m.userId || prev.bot !== m.bot || (m.bot && prev.authorName !== m.authorName)) return true;
    const a = new Date(prev.createdAt), b = new Date(m.createdAt);
    return b - a > GROUP_MS || !sameDay(a, b);
  }

  // ── v6.21: mensagem de áudio (gravar e tocar; o código fica em /shared/voicemsg.js, o mesmo do app para Windows) ──
  const voiceMsgs = new Map();   // id do anexo → mensagem (para os botões do áudio acharem a mensagem depois de redesenhar)
  function voiceCtx(m) {
    return { att: m.attachment, me: S.me.id, mine: m.userId === S.me.id, dm: !!m.dm,
      fetch: (att, once) => once ? Api.post("/api/files/" + att.id + "/listen", null, { blob: true }) : Api.blob("/api/files/" + att.id),
      toast: t => toast(t), changed: () => refreshMessage(m) };
  }
  if (window.VyAudioMsg) new MutationObserver(() => VyAudioMsg.hydrate(document.body, id => { const m = voiceMsgs.get(id); return m ? voiceCtx(m) : null; }))
    .observe(document.body, { childList: true, subtree: true });
  async function recordVoice() {
    if (!window.VyAudioMsg || !VyAudioMsg.supported()) { toast("Este navegador não grava áudio."); return; }
    if (VyAudioMsg.busy()) return;
    const el = $("#composer"), box = el && $(".box", el); if (!box) return;
    const path = S.channelId ? "/api/channels/" + S.channelId + "/files" : S.dmId ? "/api/social/dms/" + S.dmId + "/files" : null;
    if (!path) return;
    const exp = S.channelId ? prefs.expireChannel : prefs.expireDm;
    box.style.display = "none";
    const r = await VyAudioMsg.record(el, { toast });
    box.style.display = "";
    if (!r) return;
    const name = "audio-" + new Date().toISOString().slice(0, 19).replace(/[-:T]/g, "") + "." + r.ext;
    const bar = $("#upl");
    try {
      await Api.uploadFile(path, new File([r.blob], name, { type: r.mime }), { voiceMs: r.ms, waveform: r.wave, once: r.once ? "true" : "false", expiresInMinutes: exp || "" }, p => { if (bar) bar.style.width = p + "%"; });
    } catch (e) { toast("Áudio não enviado: " + e.message); }
    finally { if (bar) bar.style.width = "0"; }
  }
  function voiceHeard(ev) {
    const m = voiceMsgs.get(ev.attachmentId); if (!m || !m.attachment) return;
    const a = m.attachment; a.heardBy = (a.heardBy || []).filter(x => x !== ev.userId).concat([ev.userId]); if (ev.gone) a.gone = true;
    refreshMessage(m);
  }

  function bodyHtml(m) {
    if (m.sticker && window.VyStickers) return VyStickers.html(m);   // v7.64: figurinha (animada, com som ao tocar)
    if (m.card && window.VyShop) return VyShop.cardHtml(m, !m.dm && can(PERM.ManageMessages));   // v7.31: cartão da loja (produto, ticket, avaliação)
    const a = m.attachment;
    if (a && (m.type || "") === "Voice" && window.VyAudioMsg) { voiceMsgs.set(a.id, m); return VyAudioMsg.html(a, voiceCtx(m)); }   // v6.21
    if (a && a.deleteMode) return fileCard(m, a) + deleteTag(m, a);   // v6.22: some depois de baixado — sem prévia
    if (a && a.once && /^(image|video)\//i.test(a.contentType || "")) return onceCard(m, a);   // v7.78: abre aqui também (antes: "abra no app")
    const isFile = a || ["file", "image", "video"].includes((m.type || "").toLowerCase());
    if (isFile && a) {
      const ct = (a.contentType || "").toLowerCase();
      if (ct.startsWith("image/") && (m.type || "").toLowerCase() !== "file") return '<img class="att-img" data-att="' + a.id + '" data-scope="' + (m.dm ? "d" : "c") + '" alt="' + esc(a.originalName) + '">';
      if (ct.startsWith("video/")) return vidHtml(m, a);   // v7.64: toca direto do servidor (sem baixar tudo antes) + menu ⌄
      if (codeLang(a.originalName)) return codeCard(m, a);   // v7.38: arquivo de código (prévia colorida + "Abrir código")
      return fileCard(m, a);
    }
    if (isFile) return '<div class="body">📎 ' + esc(m.content) + "</div>";
    const usernames = S.members.map(x => x.username);
    const emojis = m.dm ? null : S.emojis;
    return '<div class="body' + (window.VyMd.jumbo(m.content, emojis) ? " jumbo" : "") + '">' + window.VyMd.markdown(m.content, { usernames, emojis, all: !m.dm }) + (m.edited ? '<span class="edited">(editado)</span>' : "") + "</div>" + embedSlots(m);
  }

  // ── v7.01: prévia de links (como no Discord) — o servidor busca a página com segurança; a imagem vem regravada por ele ──
  const LP_RE = /(?<![<\w])https?:\/\/[^\s<>]+[^\s<>.,:;"')\]!?]/gi;   // "<link>" não ganha prévia (como no Discord)
  function linkUrls(text) {
    const t = String(text || "").replace(/```[\s\S]*?```|`[^`\n]+`/g, " ");
    const out = [];
    for (const x of t.matchAll(LP_RE)) { if (!out.includes(x[0])) out.push(x[0]); if (out.length >= 3) break; }
    return out;
  }
  function embedSlots(m) {
    // v7.38: convites viram cartão (como no app do Windows) — mesmo com as prévias de link desligadas
    const codes = inviteCodes(m.content);
    const inv = codes.map(c => '<div class="invc" data-code="' + esc(c) + '"></div>').join("");
    if (prefs.noEmbeds) return inv;
    const us = linkUrls(m.content).filter(u => !INV_URL_RE.test(u));
    return inv + (us.length ? '<div class="lps">' + us.map(u => '<div class="lp" data-url="' + esc(u) + '"' + (ytId(u) ? ' data-yt="' + ytId(u) + '"' : "") + "></div>").join("") + "</div>" : "");
  }

  // ── v7.38: cartão de convite (trtc://convite/CÓDIGO ou o link da web …/app/#/entrar/CÓDIGO) ──
  const INV_RE = /(?:trtc:\/\/convite\/|https?:\/\/[^\s<>]+?\/(?:app\/)?#\/entrar\/)([a-z0-9]{4,32})/gi;
  const INV_URL_RE = /^https?:\/\/[^\s<>]+?\/(?:app\/)?#\/entrar\/[a-z0-9]{4,32}$/i;
  function inviteCodes(text) {
    const t = String(text || "").replace(/```[\s\S]*?```|`[^`\n]+`/g, " ");
    const out = [];
    for (const x of t.matchAll(INV_RE)) { const c = x[1].toLowerCase(); if (!out.includes(c)) out.push(c); if (out.length >= 3) break; }
    return out;
  }
  const invCache = new Map();
  function invGet(code, fresh) {
    if (fresh || !invCache.has(code)) invCache.set(code, Api.get("/api/invites/" + encodeURIComponent(code)).then(r => r, e => ({ invalid: true, message: e.message })));
    return invCache.get(code);
  }
  function inviteCardHtml(code, d) {
    if (!d) return '<h5>Convite para um servidor</h5><div class="row"><div class="sicon skel"></div><div class="info"><div class="title muted">Carregando...</div></div></div>';
    if (d.invalid) return '<h5>Você recebeu um convite, mas…</h5><div class="row"><div class="sicon off">✖</div><div class="info"><div class="title bad">Convite inválido</div><div class="chan">Peça um convite novo para quem mandou.</div></div></div>';
    const srv = S.servers.find(s => s.id === d.serverId);
    const member = d.alreadyMember || !!srv;
    const icon = srv && srv.iconUrl ? '<img src="' + esc(mediaUrl(srv.iconUrl)) + '" alt="">' : esc(initials(d.serverName));
    const ch = d.channelName ? (d.channelType === "Voice" ? "🔊 " : "# ") + esc(d.channelName) : "";
    return "<h5>" + (d.inviter ? esc(d.inviter) + " convidou você para entrar num servidor" : "Convite para um servidor") + '</h5><div class="row"><div class="sicon">' + icon + '</div><div class="info">' +
      '<div class="title">' + esc(d.serverName) + "</div>" + (ch ? '<div class="chan">' + ch + "</div>" : "") +
      '<div class="meta"><span><i class="dot on"></i>' + (+d.onlineCount || 0) + ' online</span><span><i class="dot"></i>' + (+d.memberCount || 0) + (d.memberCount === 1 ? " membro" : " membros") + "</span></div></div>" +
      (member ? '<button class="btn" data-act="invOpen" data-sid="' + d.serverId + '" data-cid="' + (d.channelId || 0) + '">Abrir</button>'
              : '<button class="btn primary" data-act="invJoin" data-code="' + esc(code) + '">Entrar</button>') + "</div>";
  }
  function hydrateInvites(rootEl) {
    for (const box of $$(".invc:not([data-state])", rootEl)) {
      box.dataset.state = "1";
      box.innerHTML = inviteCardHtml(box.dataset.code, null);
      invGet(box.dataset.code).then(d => { if (!box.isConnected) return; box.classList.toggle("invalid", !!d.invalid); box.innerHTML = inviteCardHtml(box.dataset.code, d); keepBottom(box); });
    }
  }
  async function joinInvite(code, btn) {
    try {
      if (btn) { btn.disabled = true; btn.textContent = "Entrando..."; }
      const r = await Api.post("/api/invites/join", { code });
      invCache.delete(code);
      await loadServers();
      $$('.invc[data-code="' + CSS.escape(code) + '"]').forEach(b => { b.removeAttribute("data-state"); }); hydrateInvites(document);
      toast("Você entrou em " + (r.serverName || "um servidor") + "!", true);
      await openServer(r.serverId, r.channelId || undefined);
    } catch (e) { toast(e.message); if (btn) { btn.disabled = false; btn.textContent = "Entrar"; } }
  }

  // ── v7.38: arquivo de código (a mesma lista do app do Windows) ──
  const CODE_LANG = { cs: "C#", py: "Python", js: "JavaScript", ts: "TypeScript", dart: "Dart", cpp: "C/C++", c: "C/C++", h: "C/C++", hpp: "C/C++", java: "Java", html: "HTML", htm: "HTML",
    css: "CSS", json: "JSON", sql: "SQL", ps1: "PowerShell", sh: "Shell", xml: "XML", yaml: "YAML", yml: "YAML", go: "Go", rs: "Rust", php: "PHP", rb: "Ruby", kt: "Kotlin", swift: "Swift" };
  const extOf = n => { const m = /\.([a-z0-9]+)$/i.exec(n || ""); return m ? m[1].toLowerCase() : ""; };
  const codeLang = n => CODE_LANG[extOf(n)] || "";
  const codeCache = new Map();
  function codeText(id) {
    if (!codeCache.has(id)) { if (codeCache.size > 100) codeCache.clear(); codeCache.set(id, Api.get("/api/files/" + id + "/text").then(t => typeof t === "string" ? t : JSON.stringify(t, null, 2), e => { codeCache.delete(id); throw e; })); }
    return codeCache.get(id);
  }
  function codeCard(m, a) {
    const sc = m.dm ? "d" : "c";
    return '<div class="codecard" data-code-att="' + a.id + '"><div class="top"><span class="ficon">📄</span><span class="t">' + esc(a.originalName) + '</span><span class="s">' + esc(codeLang(a.originalName)) + " • " + fmtBytes(a.size) + "</span></div>" +
      '<pre class="code"><code><span class="tk-c">Carregando prévia...</span></code></pre>' +
      '<div class="bar"><button class="btn sm" data-act="opencode" data-att="' + a.id + '" data-name="' + esc(a.originalName) + '" data-scope="' + sc + '">Abrir código</button>' +
      '<button class="btn primary sm" data-act="download" data-att="' + a.id + '" data-scope="' + sc + '" data-name="' + esc(a.originalName) + '">Baixar</button></div></div>';
  }
  function hydrateCode(rootEl) {
    for (const card of $$(".codecard:not([data-state])", rootEl)) {
      card.dataset.state = "1";
      const id = card.dataset.codeAtt, name = card.querySelector(".t").textContent, code = card.querySelector("pre code");
      codeText(id).then(t => { code.innerHTML = VyMd.highlight(String(t).replace(/\r\n/g, "\n").split("\n").slice(0, 6).join("\n"), extOf(name)); keepBottom(card); })
        .catch(e => { code.innerHTML = '<span class="tk-c">// Não foi possível carregar a prévia: ' + esc(e.message) + "</span>"; });
    }
  }
  async function openCode(id, name, scope) {
    try {
      const t = String(await codeText(id)).replace(/\r\n/g, "\n");
      const lines = t.split("\n").length;
      const back = modal("📄 " + name, '<p class="muted small" style="margin-top:0">' + esc(codeLang(name)) + " • " + lines + (lines === 1 ? " linha" : " linhas") + "</p>" +
        '<pre class="code big"><code>' + VyMd.highlight(t.length > 400000 ? t.slice(0, 400000) + "\n… (arquivo cortado na visualização — baixe para ver tudo)" : t, extOf(name)) + "</code></pre>",
        [{ text: "Copiar tudo", onClick: async () => { await copyText(t); return false; } }, { text: "Baixar", cls: "primary", onClick: () => { download(id, scope, name); } }], { wide: true, cls: "code-view" });
      return back;
    } catch (e) { toast(e.message); }
  }

  // ── v7.38: YouTube — a prévia vira o player ao clicar (nada do YouTube carrega antes do clique; youtube-nocookie) ──
  function ytId(u) { const m = /(?:youtube\.com\/(?:watch\?(?:[^#\s]*&)?v=|shorts\/|embed\/|live\/)|youtu\.be\/)([A-Za-z0-9_-]{11})/i.exec(u || ""); return m ? m[1] : ""; }
  function playYoutube(box) {
    const id = box.dataset.yt; if (!/^[A-Za-z0-9_-]{11}$/.test(id || "")) return;
    const f = document.createElement("iframe");
    f.className = "yt-frame"; f.allow = "autoplay; encrypted-media; picture-in-picture; fullscreen"; f.allowFullscreen = true;
    f.referrerPolicy = "strict-origin-when-cross-origin";
    f.src = "https://www.youtube-nocookie.com/embed/" + id + "?autoplay=1&rel=0";
    const media = box.querySelector(".lp-media,.lp-thumb"), body = box.querySelector(".lp-body");
    if (media) media.remove();
    (body || box).appendChild(f);
    box.classList.add("playing");
  }
  const lpCache = new Map(), lpImgs = new Map();
  function lpGet(u) {
    if (!lpCache.has(u)) { if (lpCache.size > 600) lpCache.clear(); lpCache.set(u, Api.get("/api/embeds?url=" + encodeURIComponent(u)).catch(() => null)); }
    return lpCache.get(u);
  }
  function lpImg(src) {
    if (!lpImgs.has(src)) lpImgs.set(src, Api.blob(src).then(b => URL.createObjectURL(b)).catch(() => null));
    return lpImgs.get(src);
  }
  function lpHtml(p, url) {
    const a = (cls, inner) => '<a class="' + cls + '" href="' + esc(url) + '" target="_blank" rel="noopener noreferrer nofollow">' + inner + "</a>";
    const im = p.image;
    const media = im ? '<img alt="" data-src="' + esc(im.src) + '" width="' + (im.w | 0) + '" height="' + (im.h | 0) + '">' + (p.video ? '<span class="lp-play"></span>' : "") : "";
    if (p.kind === "image") return im ? a("lp-media", media) : "";
    return '<div class="lp-body">' + (p.site ? '<div class="lp-site">' + esc(p.site) + "</div>" : "") + (p.title ? a("lp-title", esc(p.title)) : "") +
      (p.description ? '<div class="lp-desc">' + esc(p.description) + "</div>" : "") + (im && p.large ? a("lp-media", media) : "") + "</div>" + (im && !p.large ? a("lp-thumb", media) : "");
  }
  function hydrateLinks(rootEl) {
    for (const box of $$(".lp:not([data-state])", rootEl)) {
      box.dataset.state = "1";
      lpGet(box.dataset.url).then(p => {
        if (!box.isConnected) return;
        const html = p ? lpHtml(p, box.dataset.url) : "";
        if (!html) { box.remove(); return; }
        box.innerHTML = html; box.classList.add("on", p.kind === "image" ? "img" : "card");
        if (p.color && /^#[0-9a-f]{3,6}$/i.test(p.color)) box.style.borderLeftColor = p.color;
        const img = box.querySelector("img[data-src]");
        if (img) lpImg(img.dataset.src).then(u => {
          if (u) { img.addEventListener("load", () => keepBottom(img), { once: true }); img.src = u; }
          else { const w = img.closest(".lp-media,.lp-thumb"); if (w) w.remove(); if (!box.querySelector(".lp-body")) box.remove(); }
        });
        keepBottom(box);
      });
    }
  }
  function fileCard(m, a) {
    const ex = isExecFile(a.originalName);   // v7.25
    return '<div class="file-card' + (ex ? " exec" : "") + '"><span class="fi">' + (ex ? "⚠️" : "📄") + '</span><div class="fm"><a data-act="download" data-att="' + a.id + '" data-scope="' + (m.dm ? "d" : "c") + '" data-name="' + esc(a.originalName) + '">' + esc(a.originalName) + "</a><small>" + fmtBytes(a.size) + "</small>" +
      (ex ? '<small class="fwarn">Arquivo executável: pode instalar ou rodar um programa. Só abra se confiar em quem mandou.</small>' : "") + "</div></div>";
  }
  function emojiHtml(e, dm) {
    const c = /^:([a-z0-9_]{2,32}):$/.exec(e || "");
    if (c && !dm && S.emojis.has(c[1])) return '<img src="' + esc(S.emojis.get(c[1])) + '" alt="' + esc(e) + '">';
    return esc(e);
  }
  function reactionsHtml(m) {
    if (!m.reactions || !m.reactions.length) return "";
    return '<div class="rxs">' + m.reactions.map(r => {
      const me = (r.userIds || []).includes(S.me.id);
      const who = (r.userIds || []).slice(0, 5).map(u => u === S.me.id ? "Você" : (memberName(u) || "alguém")).join(", ");
      return '<button class="rx' + (me ? " me" : "") + '" data-act="react" data-emoji="' + esc(r.emoji) + '" title="' + esc(who) + '">' + emojiHtml(r.emoji, m.dm) + " " + r.count + "</button>";
    }).join("") + '<button class="rx rx-add" data-act="pick" title="Adicionar reação" aria-label="Adicionar reação">☺＋</button></div>';   // v7.65
  }
  function msgHtml(m, head, inThread) {
    const d = new Date(m.createdAt);
    if (isCallLog(m)) {   // v7.39
      const missed = /perdida|não completada/.test(m.content || "") && m.userId !== S.me.id;
      return '<div class="msg call-log" data-id="' + m.id + '"><span class="gut">📞</span><div class="body' + (missed ? "" : " muted") + '">' + (missed ? '<b style="color:var(--red,#f23f43)">' : "<b>") + esc(String(m.content || "").replace(/^📞\s*/, "")) + "</b> · " + esc(m.authorName) + " <span class='time'>" + esc(stamp(d)) + "</span></div></div>";
    }
    if (isPin(m)) return '<div class="msg" data-id="' + m.id + '"><span class="gut">📌</span><div class="body muted">📌 <b>' + esc(m.authorName) + "</b> fixou uma mensagem. <span class='time'>" + esc(stamp(d)) + "</span></div></div>";
    const mine = m.userId === S.me.id;
    const canEdit = mine && !m.attachment && (m.type || "Text") === "Text";
    const canDel = mine || (!m.dm && can(PERM.ManageMessages));
    const reply = m.reply ? '<div class="reply" data-act="jump" data-target="' + m.reply.id + '"><b>@' + esc(m.reply.authorName || "") + "</b><span>" + esc(m.reply.content || "Mensagem original excluída") + "</span></div>" : "";
    const deco = m.bot ? null : decoOf(m.userId, m.deco);   // v7.04
    const name = m.bot ? '<span class="name" style="cursor:default">' + esc(m.authorName) + '</span><span class="bot">Bot</span>' : '<span class="name' + decoName(deco) + '" data-act="user" data-uid="' + m.userId + '">' + esc(m.authorName) + "</span>" + decoBadge(deco);
    const bub = deco && deco.bubble && IT() && (m.type || "Text") === "Text" && !m.attachment ? IT().bubbleClass(deco.bubble) : "";
    const thread = !inThread && !m.dm && m.threadCount ? '<div class="threadbar" data-act="thread">💬 ' + m.threadCount + (m.threadCount === 1 ? " resposta" : " respostas") + (m.threadLastAt ? " <small>última " + esc(stamp(new Date(m.threadLastAt)).replace(/^Hoje/, "hoje").replace(/^Ontem/, "ontem")) + "</small>" : "") + "</div>" : "";
    const tools = '<div class="tools"><button data-act="pick" title="Reagir">😊</button><button data-act="reply" title="Responder">↩️</button>' +
      (!inThread && !m.dm && !m.threadId ? '<button data-act="thread" title="Abrir tópico">💬</button>' : "") +
      (canEdit ? '<button data-act="edit" title="Editar">✏️</button>' : "") + (canDel ? '<button data-act="delete" title="Excluir">🗑️</button>' : "") +
      '<button data-act="msgMenu" title="Mais">⋯</button></div>';
    return '<div class="msg' + (head ? " head" : "") + (mentionsMe(m) ? " mention" : "") + (m.pending ? " pending" : "") + '" data-id="' + m.id + '">' + reply +
      (head ? (m.bot ? '<div class="av" style="background:var(--accent)">🤖</div>' : decoAv(avatar(m.userId, m.authorName, m.avatarUrl).replace('class="av ', 'data-act="user" data-uid="' + m.userId + '" class="av '), deco, 40)) +
        '<div class="hdr">' + name + '<span class="time" title="' + esc(d.toLocaleString("pt-BR")) + '">' + esc(stamp(d)) + "</span>" + (m.expiresAt ? '<span class="time" title="Mensagem temporária">⌛</span>' : "") + "</div>"
        : '<span class="gut">' + hhmm(d) + "</span>") +
      (bub ? '<div class="' + bub + '">' + bodyHtml(m) + "</div>" : bodyHtml(m)) + reactionsHtml(m) + thread + tools + "</div>";
  }

  function renderMessages(keep) {
    const el = $("#msgs"); if (!el) return;
    const wasBottom = el.scrollHeight - el.scrollTop - el.clientHeight < 120;
    let h = '<div class="fill"></div>';
    if (S.hasMore) h += '<div class="loading-older">Carregando mensagens antigas...</div>';
    else if (S.channelId) { const c = S.channels.find(x => x.id === S.channelId); h += '<div class="welcome"><div class="big">#</div><h1>Boas-vindas a #' + esc(c ? c.name : "") + "!</h1><p>Este é o começo do canal.</p></div>"; }
    else if (S.dm) h += '<div class="welcome">' + avatar(S.dm.otherUserId, S.dm.displayName || S.dm.username, S.dm.avatarUrl, "", null).replace('class="av ', 'style="width:68px;height:68px;font-size:26px;background:' + color(S.dm.otherUserId) + '" class="av ') +
      "<h1>" + esc(S.dm.displayName || S.dm.username) + "</h1><p>Este é o começo da sua conversa com <b>@" + esc(S.dm.username) + "</b>.</p></div>";
    let prev = null, marked = false;
    for (const m of S.messages) {
      const d = new Date(m.createdAt);
      if (!prev || !sameDay(new Date(prev.createdAt), d)) h += '<div class="day"><span>' + esc(d.toLocaleDateString("pt-BR", { day: "numeric", month: "long", year: "numeric" })) + "</span></div>";
      // v7.38: a primeira mensagem de outra pessoa depois da última que você viu (igual ao app do Windows)
      if (!marked && S.newSince > 0 && m.id > S.newSince && m.userId !== S.me.id && !m.pending) { h += '<div class="new-line"><span>Novas mensagens</span></div>'; marked = true; }
      h += msgHtml(m, startsGroup(m, prev), false); prev = m;
    }
    el.innerHTML = h;
    hydrateMedia(el);
    if (!keep || wasBottom) el.scrollTop = el.scrollHeight;
  }
  function appendMessage(m) {
    if (S.byId.has(m.id)) return;
    const el = $("#msgs"); if (!el) return;
    const wasBottom = el.scrollHeight - el.scrollTop - el.clientHeight < 140;
    const prev = S.messages[S.messages.length - 1] || null;
    S.messages.push(m); S.byId.set(m.id, m);
    let h = "";
    if (!prev || !sameDay(new Date(prev.createdAt), new Date(m.createdAt))) h += '<div class="day"><span>' + esc(new Date(m.createdAt).toLocaleDateString("pt-BR", { day: "numeric", month: "long", year: "numeric" })) + "</span></div>";
    h += msgHtml(m, startsGroup(m, prev), false);
    el.insertAdjacentHTML("beforeend", h);
    hydrateMedia(el);
    setTyper(m.userId, "", false);
    if (wasBottom || m.userId === S.me.id) el.scrollTop = el.scrollHeight;
    if (document.hasFocus()) markReadSoon();
    // v6.89: conversa aberta muito tempo (canal movimentado): passou de 500 na tela e você está no fim → as 150 mais
    // antigas saem da tela (voltam ao rolar para cima). Menos memória e rolagem leve no celular.
    if (S.messages.length > MAX_ON_SCREEN && (wasBottom || m.userId === S.me.id)) {
      for (const x of S.messages.splice(0, 150)) S.byId.delete(x.id);
      S.hasMore = true;
      renderMessages(true);
    }
  }
  const MAX_ON_SCREEN = 500;
  let readTimer = null;
  function markReadSoon() { clearTimeout(readTimer); readTimer = setTimeout(markRead, 600); }
  function replaceMessage(m) {
    const i = S.messages.findIndex(x => x.id === m.id); if (i < 0) return;
    S.messages[i] = m; S.byId.set(m.id, m);
    if (S.editing !== m.id) refreshMessage(m);
  }
  function refreshMessage(m) {
    const node = $('#msgs .msg[data-id="' + m.id + '"]'); if (!node) return;
    const i = S.messages.indexOf(m);
    const tmp = document.createElement("div"); tmp.innerHTML = msgHtml(m, startsGroup(m, S.messages[i - 1] || null), false);
    node.replaceWith(tmp.firstChild); hydrateMedia($("#msgs"));
  }
  function removeMessage(id) {
    const i = S.messages.findIndex(x => x.id === id); if (i < 0) return;
    S.messages.splice(i, 1); S.byId.delete(id);
    if (S.replyTo && S.replyTo.id === id) { S.replyTo = null; renderComposer(); }
    renderMessages(true);
  }

  // anexos: precisam do token → baixa e mostra como blob
  async function attUrl(id, scope, thumb) {   // v6.11: thumb = miniatura leve (a original só ao abrir)
    const key = scope + id + (thumb ? "t" : "");
    if (S.attUrls.has(key)) return S.attUrls.get(key);
    let b;
    try { b = await Api.blob("/api/files/" + id + (thumb ? "/thumb" : "")); }
    catch (e) { if (!thumb) throw e; b = await Api.blob("/api/files/" + id); }   // servidor antigo: sem miniatura
    const u = URL.createObjectURL(b); S.attUrls.set(key, u); return u;
  }
  /** v7.54: imagem que não abre (formato que o navegador não mostra, arquivo incompleto) vira o cartão do arquivo — dá para baixar */
  function brokenImg(img) {
    img.classList.remove("loading"); img.classList.add("failed"); img.dataset.state = "failed"; img.alt = "Imagem indisponível";
    const id = +img.dataset.att, pool = S.messages.concat(S.thread && S.thread.messages || []);
    const m = pool.find(x => x && x.attachment && x.attachment.id === id);
    if (!m || !img.isConnected) return;
    const box = document.createElement("div"); box.innerHTML = '<div class="muted small">Não deu para mostrar esta imagem aqui — baixe para abrir.</div>' + fileCard(m, m.attachment);
    img.replaceWith(box);
  }
  function hydrateMedia(rootEl) {
    for (const img of $$("img.att-img:not([data-state])", rootEl)) {
      img.dataset.state = "loading"; img.classList.add("loading");
      const key = (img.dataset.scope || "c") + img.dataset.att + "t";
      if (S.attUrls.has(key)) { img.src = S.attUrls.get(key); }   // já baixada: sem piscar
      img.addEventListener("load", () => { img.classList.remove("loading"); img.dataset.state = "ok"; keepBottom(img); }, { once: true });
      img.addEventListener("error", () => brokenImg(img), { once: true });
      if (!img.src) attUrl(img.dataset.att, img.dataset.scope, true).then(u => { img.src = u; }).catch(() => brokenImg(img));
    }
    for (const v of $$(".vid video:not([data-ready])", rootEl)) {   // v7.64: vídeo direto do servidor; se não der (sessão antiga por token), cai no jeito antigo
      v.dataset.ready = "1";
      v.addEventListener("error", () => {
        if (v.dataset.fb) return; v.dataset.fb = "1";
        attUrl(v.dataset.att, v.dataset.scope).then(u => { const t = v.currentTime; v.src = u; if (t) v.currentTime = t; }).catch(() => { const b = v.closest(".vid"); if (b) b.classList.add("failed"); });
      });
      v.addEventListener("loadedmetadata", () => keepBottom(v), { once: true });
    }
    for (const v of $$("video.att-img:not([data-ready])", rootEl)) {
      v.dataset.ready = "1";
      v.addEventListener("play", () => { if (!v.src) attUrl(v.dataset.att, v.dataset.scope).then(u => { v.src = u; v.play().catch(() => {}); }).catch(() => toast("Vídeo indisponível.")); }, { once: true });
      v.addEventListener("click", () => { if (!v.src) v.play().catch(() => {}); }, { once: true });
    }
    hydrateLinks(rootEl);   // v7.01
    hydrateInvites(rootEl); hydrateCode(rootEl);   // v7.38
  }
  // ── v7.64: vídeo na conversa — toca enquanto baixa (pedaços, como no YouTube) e o menu ⌄ no canto (baixar, velocidade, tela cheia, janelinha, repetir) ──
  function vidHtml(m, a) {
    const sc = m.dm ? "d" : "c";
    return '<div class="vid" data-att="' + a.id + '" data-scope="' + sc + '"><video controls playsinline preload="metadata" controlslist="nodownload" data-att="' + a.id + '" data-scope="' + sc + '" src="/api/files/' + a.id + '"></video>' +
      '<button class="vid-more" data-act="vidMenu" title="Opções do vídeo" aria-label="Opções do vídeo">⌄</button>' +
      '<div class="vid-name">' + esc(a.originalName || "vídeo") + " · " + fmtBytes(a.size || 0) + "</div></div>";
  }
  function vidMenu(btn) {
    const box = btn.closest(".vid"), v = box && $("video", box); if (!v) return;
    const id = box.dataset.att, sc = box.dataset.scope;
    const m = S.messages.concat(S.thread && S.thread.messages || []).find(x => x && x.attachment && String(x.attachment.id) === String(id));
    const name = m && m.attachment ? m.attachment.originalName : "video.mp4";
    const r = btn.getBoundingClientRect();
    const speeds = [0.5, 1, 1.25, 1.5, 2];
    const sp = x => (x + "×").replace(".", ",");
    const items = [
      { text: "⬇️ Baixar", onClick: () => download(id, sc, name) },   // v7.83: temporária também baixa (antes de sumir)
      { text: "⏩ Velocidade (" + sp(v.playbackRate) + ")", sub: () => speeds.map(x => ({ text: (x === v.playbackRate ? "✓ " : "") + sp(x) + (x === 1 ? " normal" : ""), onClick: () => { v.playbackRate = x; } })) },
      { text: "⛶ Tela cheia", onClick: () => { const f = v.requestFullscreen || v.webkitRequestFullscreen || v.webkitEnterFullscreen; try { const p = f && f.call(v); if (p && p.catch) p.catch(() => {}); } catch (e) {} v.play().catch(() => {}); } },
      ...(document.pictureInPictureEnabled && !v.disablePictureInPicture ? [{ text: (document.pictureInPictureElement === v ? "🗗 Fechar a janelinha" : "🗗 Janelinha (continua vendo)"), onClick: () => { (document.pictureInPictureElement === v ? document.exitPictureInPicture() : v.requestPictureInPicture()).catch(() => toast("Este navegador não abriu a janelinha.")); } }] : []),
      { text: (v.loop ? "✓ " : "🔁 ") + "Repetir", onClick: () => { v.loop = !v.loop; toast(v.loop ? "O vídeo vai repetir." : "Sem repetir.", true); } },
      { text: v.muted ? "🔊 Ligar o som" : "🔇 Sem som", onClick: () => { v.muted = !v.muted; } }
    ];
    openCtx(r.right - 4, r.bottom + 2, items);
  }
  /** imagem terminou de carregar: se a lista estava no fim, continua no fim (a altura mudou) */
  function keepBottom(el) {
    const list = el.closest(".messages"); if (!list) return;
    if (list.scrollHeight - list.scrollTop - list.clientHeight < 500) list.scrollTop = list.scrollHeight;
  }
  /** v7.70: arquivo de mensagem que some sozinha (v7.83: pode ser baixado; só a foto aberta continua sem print no Android) */
  function tempAtt(id) {
    const pool = S.messages.concat(S.thread && S.thread.messages || []);
    const m = pool.find(x => x && x.attachment && String(x.attachment.id) === String(id));
    return !!(m && m.expiresAt);
  }
  async function download(id, scope, name) {
    try {
      if (window.VyNative && VyNative.canDirectDownload) {   // v7.62: o Android baixa direto do servidor para a pasta Downloads (aviso com o andamento)
        await VyNative.downloadFile({ id, name });
        toast("Baixando para a pasta Downloads… acompanhe pelo aviso.", true);
        return;
      }
      if (window.VyNative && VyNative.canSave && VyNative.saveStream) {   // v7.58.2: app Android — grava em Downloads aos poucos, sem carregar o arquivo inteiro na memória
        const r = await Api.fileStream("/api/files/" + id);
        toast("Baixando...");
        const res = await VyNative.saveStream(r, name, null);
        toast("Salvo em " + (res && res.folder || "Download") + ": " + (res && res.name || name), true);
        return;
      }
      const u = await attUrl(id, scope);
      if (window.VyNative && VyNative.canSave) { await saveInApp(await (await fetch(u)).blob(), name); return; }   // v6.81: app Android
      const a = document.createElement("a"); a.href = u; a.download = name || "arquivo"; document.body.appendChild(a); a.click(); a.remove();
    } catch (e) { toast(e.message); }
  }
  /** v6.81: no app Android o WebView não baixa blob: — o app grava em Downloads/VYRON */
  async function saveInApp(blob, name) {
    if (blob.size > 2 * 1024 * 1024) toast("Salvando no aparelho...");
    const r = await VyNative.saveBlob(blob, name || "arquivo");
    toast("Salvo em " + (r && r.folder || "Download/VYRON") + ": " + (r && r.name || name), true);
  }

  // ── digitando ──────────────────────────────────────────────
  function setTyper(uid, name, on) {
    if (on) S.typers.set(uid, { name, until: Date.now() + 9000 }); else S.typers.delete(uid);
    renderTyping();
  }
  function renderTyping() {
    const el = $("#typing"); if (!el) return;
    const now = Date.now();
    for (const [k, v] of S.typers) if (v.until < now) S.typers.delete(k);
    const names = [...S.typers.values()].map(v => v.name);
    el.innerHTML = names.length === 0 ? "" : names.length === 1 ? "<b>" + esc(names[0]) + "</b> está digitando..." : names.length < 4 ? "<b>" + esc(names.join(", ")) + "</b> estão digitando..." : "Várias pessoas estão digitando...";
  }
  setInterval(() => { if (S.typers.size || ($("#typing") && $("#typing").innerHTML)) renderTyping(); }, 3000);   // v7.89: só com alguém digitando
  function sendTyping() {
    if (!rt || Date.now() - S.lastTyping < 3000) return;
    S.lastTyping = Date.now();
    if (S.channelId) rt.invoke("TypingChannel", S.channelId, true).catch(() => {});
    else if (S.dmId) rt.invoke("TypingDirect", S.dmId, true).catch(() => {});
  }

  // ── campo de mensagem ──────────────────────────────────────
  function renderComposer() {
    const el = $("#composer"); if (!el) return;
    const target = S.channelId ? "#" + ((S.channels.find(c => c.id === S.channelId) || {}).name || "") : S.dm ? "@" + (S.dm.displayName || S.dm.username) : "";
    el.innerHTML = '<div class="up-tray" id="upTray"></div><div class="upload-progress" id="upl"></div>' + (S.replyTo ? '<div class="reply-bar"><span>Respondendo a <b>' + esc(S.replyTo.authorName) + '</b></span><button class="icon-btn" data-act="cancelReply" style="width:22px;height:22px;font-size:12px">✕</button></div>' : "") +
      '<div class="box"><button class="icon-btn" data-act="attach" title="Enviar arquivo">➕</button><textarea id="input" rows="1" maxlength="4000" placeholder="Conversar em ' + esc(target) + '"></textarea>' +
      (window.VyAudioMsg && VyAudioMsg.supported() ? '<button class="icon-btn" data-act="voiceRec" title="Mensagem de áudio (dá para escolher &quot;temporário&quot; antes de enviar)">🎙</button>' : "") +
      '<button class="icon-btn" data-act="emoji" title="Emojis">😊</button>' +
      (window.VyStickers ? '<button class="icon-btn" data-act="sticker" title="Figurinhas">🏷️</button>' : "") +   // v7.64
      '<button class="icon-btn send-btn" data-act="send" title="Enviar (Ctrl+Enter) — Enter quebra a linha" aria-label="Enviar">' + SEND_ICON + "</button></div>" +   // v7.29
      '<input type="file" id="file" multiple class="hidden">';
    const tray = $("#upTray"); tray.addEventListener("click", onTrayClick); paintUploads();   // v7.54
    const ta = $("#input");
    if (S.channelId) attachMentions(ta, S.channelId);   // v6.60: "@" mostra quem tem acesso ao canal
    ta.addEventListener("input", () => { fit(ta); sendTyping(); });
    $('[data-act="send"]', el).addEventListener("mousedown", e => e.preventDefault());   // v7.29: o campo não perde o foco (o teclado do celular não fecha)
    ta.addEventListener("keydown", e => {
      // v7.29: Enter quebra a linha; envia pelo botão ➤ ou Ctrl+Enter (⌘+Enter no Mac)
      if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) { e.preventDefault(); sendMessage(); }
      else if (e.key === "Escape" && S.replyTo) { S.replyTo = null; renderComposer(); }
      else if (e.key === "ArrowUp" && !ta.value) { const mine = [...S.messages].reverse().find(m => m.userId === S.me.id && !m.attachment && (m.type || "Text") === "Text"); if (mine) { e.preventDefault(); startEdit(mine); } }
    });
    ta.addEventListener("paste", e => { const files = [...(e.clipboardData && e.clipboardData.files || [])]; if (files.length) { e.preventDefault(); uploadFiles(files); } });
    $("#file").addEventListener("change", e => { uploadFiles([...e.target.files]); e.target.value = ""; });
    const chat = $(".chat");
    if (chat && !chat.dataset.drop) {
      chat.dataset.drop = "1";
      chat.addEventListener("dragover", e => { if ([...(e.dataTransfer.types || [])].includes("Files")) e.preventDefault(); });
      chat.addEventListener("drop", e => { const f = [...(e.dataTransfer.files || [])]; if (f.length) { e.preventDefault(); uploadFiles(f); } });
    }
    setTimeout(() => ta.focus(), 0);
  }
  function fit(ta) { ta.style.height = "auto"; ta.style.height = Math.min(ta.scrollHeight, 240) + "px"; }

  // ── v6.60: menção com "@": lista flutuante de quem tem acesso ao canal, filtrando enquanto digita ──
  const mentionCache = new Map();   // canal → { at, list }
  async function mentionList(cid) {
    const c = mentionCache.get(cid);
    if (c && Date.now() - c.at < 60000) return c.list;
    try { const list = await Api.get("/api/channels/" + cid + "/mentionable"); mentionCache.set(cid, { at: Date.now(), list }); return list; }
    catch (e) { return c ? c.list : []; }
  }
  const fold = t => (t || "").normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase();
  function attachMentions(ta, cid) {
    let box = null, items = [], sel = 0, start = -1, seq = 0;
    const close = () => { if (box) { box.remove(); box = null; } items = []; start = -1; };
    const paint = () => {
      if (!box) { box = document.createElement("div"); box.className = "mention-pop"; ta.closest(".box").appendChild(box); }
      box.innerHTML = items.map((u, i) => '<div class="mi' + (i === sel ? " sel" : "") + '" data-i="' + i + '">' + (u.all ? '<span class="mi-all">@</span>' : avatar(u.userId, u.displayName, u.avatarUrl)) +
        '<b>' + esc(u.displayName) + '</b><span>@' + esc(u.username) + "</span></div>").join("");
      box.querySelectorAll(".mi").forEach(el => el.onmousedown = e => { e.preventDefault(); sel = +el.dataset.i; pick(); });
      const cur = box.querySelector(".mi.sel"); if (cur) cur.scrollIntoView({ block: "nearest" });
    };
    const pick = () => {
      const u = items[sel]; if (!u || start < 0) { close(); return; }
      const end = ta.selectionStart, ins = "@" + u.username + " ";
      ta.value = ta.value.slice(0, start) + ins + ta.value.slice(end);
      ta.selectionStart = ta.selectionEnd = start + ins.length;
      close(); fit(ta); ta.focus();
    };
    const update = async () => {
      const pos = ta.selectionStart, before = ta.value.slice(0, pos);
      const m = /(^|[\s(])@([^\s@]{0,32})$/.exec(before);
      if (!m) { close(); return; }
      start = pos - m[2].length - 1;
      const q = fold(m[2]), my = ++seq;
      const list = await mentionList(cid);
      if (my !== seq) return;
      const meId = S.me && S.me.id;
      const starts = [], has = [];
      for (const u of list) {
        if (u.userId === meId) continue;
        const dn = fold(u.displayName), un = fold(u.username);
        if (!q || dn.startsWith(q) || un.startsWith(q) || dn.split(/\s+/).some(w => w.startsWith(q))) starts.push(u);
        else if (dn.includes(q) || un.includes(q)) has.push(u);
      }
      items = starts.concat(has).slice(0, 8); sel = 0;
      // v7.75: "@all" no topo para quem pode marcar todos (Gerenciar mensagens)
      if (can(2) && (!q || "all".startsWith(q) || "todos".startsWith(q))) items.unshift({ userId: 0, username: "all", displayName: "Todos do canal", avatarUrl: "", all: true });
      items = items.slice(0, 8);
      if (!items.length) { close(); return; }
      paint();
    };
    ta.addEventListener("input", update);
    ta.addEventListener("click", update);
    ta.addEventListener("blur", () => setTimeout(close, 150));
    ta.addEventListener("keydown", e => {
      if (!box || !items.length) return;
      if (e.key === "ArrowDown") { sel = (sel + 1) % items.length; paint(); }
      else if (e.key === "ArrowUp") { sel = (sel - 1 + items.length) % items.length; paint(); }
      else if (e.key === "Enter" || e.key === "Tab") pick();
      else if (e.key === "Escape") close();
      else return;
      e.preventDefault(); e.stopImmediatePropagation();
    }, true);   // antes do Enter que envia
  }

  async function sendMessage() {
    const ta = $("#input"); const text = ta.value.trim();
    if (!text) return;
    if (text.length > 4000) { toast("A mensagem pode ter no máximo 4000 caracteres."); return; }
    const replyTo = S.replyTo ? S.replyTo.id : null;
    ta.value = ""; fit(ta);
    if (S.replyTo) { S.replyTo = null; renderComposer(); }
    try {
      if (window.VyNative) VyNative.haptic("tap");   // v6.88: enviou
      if (S.channelId) await Api.post("/api/channels/" + S.channelId + "/messages", { content: text, type: "Text", replyToId: replyTo, expiresInMinutes: prefs.expireChannel });
      else if (S.dmId) await Api.post("/api/social/dms/" + S.dmId + "/messages", { content: text, type: "Text", replyToId: replyTo, expiresInMinutes: prefs.expireDm });
      S.lastTyping = 0;
    } catch (e) { toast(e.message); const t = $("#input"); if (t && !t.value) { t.value = text; fit(t); } }
  }

  /** v7.64: manda uma figurinha da coleção (no canal ou na DM aberta) */
  async function sendSticker(key) {
    const replyTo = S.replyTo ? S.replyTo.id : null;
    if (S.replyTo) { S.replyTo = null; renderComposer(); }
    try {
      if (window.VyNative) VyNative.haptic("tap");
      if (S.channelId) await Api.post("/api/channels/" + S.channelId + "/messages", { content: "", sticker: key, replyToId: replyTo, expiresInMinutes: prefs.expireChannel });
      else if (S.dmId) await Api.post("/api/social/dms/" + S.dmId + "/messages", { content: "", sticker: key, replyToId: replyTo, expiresInMinutes: prefs.expireDm });
    } catch (e) { toast(e.message); }
  }

  /** v6.22: antes de enviar, quando o arquivo some (o prazo do servidor também vale). Devolve { exp, del } ou null (cancelou). */
  function uploadOptions(files) {
    return new Promise(res => {
      const dm = !S.channelId, srv = S.servers.find(x => x.id === S.serverId), days = !dm && srv ? srv.fileRetentionDays || 0 : 0;
      const photos = window.VyMedia && VyMedia.isPhoto ? files.filter(f => VyMedia.isPhoto(f)).length : 0;   // v7.54
      const opts = [["", "", "Como nas suas configurações"], ["0", "", "Não apagar"], ["60", "", "Apagar em 1 hora"], ["1440", "", "Apagar em 1 dia"], ["10080", "", "Apagar em 1 semana"],
        ["0", "first", dm ? "Apagar depois que a pessoa baixar" : "Apagar depois que a primeira pessoa baixar"]].concat(dm ? [] : [["0", "all", "Apagar depois que todos do canal baixarem"]]);
      let done = false; const fin = v => { if (!done) { done = true; res(v); } };
      const back = modal(files.length === 1 ? "Enviar " + files[0].name : "Enviar " + files.length + " arquivos",
        '<div class="muted small" style="margin-bottom:10px">' + files.slice(0, 6).map(f => esc(f.name) + " • " + fmtBytes(f.size)).join("<br>") + (files.length > 6 ? "<br>e mais " + (files.length - 6) : "") + "</div>" +
        '<div class="field"><label>Apagar o arquivo</label><select class="input" id="upDel">' + opts.map((o, i) => '<option value="' + i + '">' + esc(o[2]) + "</option>").join("") + "</select></div>" +
        (days ? '<p class="muted small">Neste servidor, arquivos com mais de ' + days + " dia(s) são apagados (regra do dono).</p>" : "") +
        (photos ? '<label class="check small" style="display:flex;gap:8px;align-items:flex-start;margin-top:6px"><input type="checkbox" id="upOrig"><span>Enviar ' + (photos > 1 ? "as fotos" : "a foto") +
          ' no tamanho original<br><span class="muted">Sem marcar: até 2560 px, já de pé e sem a localização (GPS) e os dados escondidos da foto.</span></span></label>' : ""),
        [{ text: "Cancelar", cls: "link", onClick: () => fin(null) }, { text: "Enviar", cls: "primary", onClick: b => { const o = opts[+$("#upDel", b).value || 0]; const oc = $("#upOrig", b); fin({ exp: o[0] === "" ? null : +o[0], del: o[1], orig: !!(oc && oc.checked) }); } }]);
      const obs = new MutationObserver(() => { if (!back.isConnected) { obs.disconnect(); fin(null); } }); obs.observe(document.body, { childList: true });
    });
  }

  async function uploadFiles(files) {
    files = files.slice(0, 10);
    if (!files.length) return;
    const path = curUpPath(); if (!path) return;
    if (window.VyStickers) { files = await VyStickers.intercept(files, sendSticker); if (!files.length) return; }   // v7.64: figurinha do WhatsApp (.webp)
    const choice = await uploadOptions(files);   // v6.22
    if (!choice) return;
    for (const f of files) {
      if (f.size > S.limits.maxUploadMB * 1048576) { toast(f.name + ": maior que o limite de " + S.limits.maxUploadMB + " MB."); continue; }
      const exp = choice.exp === null ? (S.channelId ? prefs.expireChannel : prefs.expireDm) : choice.exp;
      queueUpload({ path, file: f, name: f.name, mime: f.type || "", fields: { expiresInMinutes: exp || "", deleteAfter: choice.del || "" },
        prepare: !choice.orig && !!(window.VyMedia && VyMedia.isPhoto && VyMedia.isPhoto(f)), channelId: S.channelId || null });
    }
  }

  // ── v7.54: envios na conversa — bandeja em cima do campo com o andamento de cada arquivo ──
  // No app Android o próprio Android envia (continua com o app em segundo plano, tenta de novo sozinho, aviso com %);
  // no navegador/PC a página envia (arquivo grande em partes, como antes). Falhou: "Não enviada — tocar para tentar de novo".
  const ups = [];   // { key, path, name, mime, pct, state, err, file, fields, prepare, channelId, nid (envio do Android) }
  let upSeq = 0, upChain = Promise.resolve(), upPaint = 0, upInit = false;
  const UP_TXT = { staging: "preparando", preparing: "preparando a foto", queued: "na fila", sending: "enviando", waiting: "a conexão caiu — tentando de novo", failed: "Não enviada" };
  function curUpPath() { return S.channelId ? "/api/channels/" + S.channelId + "/files" : S.dmId ? "/api/social/dms/" + S.dmId + "/files" : null; }
  function paintUploadsSoon() { if (!upPaint) upPaint = requestAnimationFrame(() => { upPaint = 0; paintUploads(); }); }
  function paintUploads() {
    const el = $("#upTray"); if (!el) return;
    const p = curUpPath(), list = ups.filter(u => u.path === p);
    el.innerHTML = list.map(u => '<div class="up-item' + (u.state === "failed" ? " bad" : "") + '" data-k="' + u.key + '"><span class="up-ico">' + (/^image\//i.test(u.mime) || /\.(jpe?g|png|webp|heic|heif)$/i.test(u.name) ? "🖼️" : /^video\//i.test(u.mime) ? "🎬" : "📎") + "</span>" +
      '<div class="up-info"><div class="up-name">' + esc(u.name) + "</div>" +
      (u.state === "failed" ? '<button class="up-err" data-up="retry">' + esc(u.err || "Não enviada") + " — tocar para tentar de novo</button>"
        : '<div class="up-bar"><i style="width:' + (u.pct || 0) + '%"></i></div><div class="up-st">' + (UP_TXT[u.state] || "enviando") + (u.state === "sending" || u.state === "staging" ? " " + (u.pct || 0) + "%" : "") + "</div>") +
      '</div><button class="icon-btn" data-up="x" title="' + (u.state === "failed" ? "Descartar" : "Cancelar") + '" aria-label="Cancelar">✕</button></div>').join("");
  }
  function onTrayClick(e) {
    const b = e.target.closest("[data-up]"); if (!b) return;
    const it = b.closest(".up-item"), u = ups.find(x => String(x.key) === (it && it.dataset.k)); if (!u) return;
    if (b.dataset.up === "retry") { u.state = "queued"; u.err = ""; paintUploads(); upChain = upChain.then(() => runUpload(u)); }
    else { if (u.nid && window.VyNative) VyNative.uploads.cancel(u.nid); dropUpload(u); }
  }
  function dropUpload(u) { const i = ups.indexOf(u); if (i >= 0) ups.splice(i, 1); u.dead = true; paintUploadsSoon(); }
  function queueUpload(o) {
    initUploads();
    const u = Object.assign({ key: ++upSeq, pct: 0, state: "queued", err: "" }, o);
    ups.push(u); paintUploadsSoon();
    upChain = upChain.then(() => runUpload(u));
    return u;
  }
  async function runUpload(u) {
    if (u.dead) return;
    u.err = ""; u.pct = 0;
    try {
      if (u.nid) { u.state = "queued"; paintUploadsSoon(); await VyNative.uploads.retry(u.nid); return; }   // o Android ainda tem o arquivo
      const nat = window.VyNative && VyNative.uploads;
      if (u.file && nat && nat.fits(u.file)) {
        u.state = "staging"; paintUploadsSoon();
        u.nid = await nat.start(u.path, u.file, u.fields, u.prepare, p => { u.pct = p; paintUploadsSoon(); });
        if (u.dead) { nat.cancel(u.nid); return; }
        u.file = null; u.state = "queued"; u.pct = 0; paintUploadsSoon();   // daqui para frente, os eventos "upload" do Android
        return;
      }
      if (!u.file) throw new Error("O arquivo não está mais guardado. Escolha de novo.");
      let f = u.file;
      if (u.prepare && window.VyMedia && VyMedia.prepareImage) { u.state = "preparing"; paintUploadsSoon(); f = await VyMedia.prepareImage(f); }
      if (u.dead) return;
      u.state = "sending"; paintUploadsSoon();
      // v6.18: arquivos grandes vão em pedaços (passam do limite de 100 MB da Cloudflare e retomam se a internet piscar)
      await Api.uploadFile(u.path, f, u.fields, p => { u.pct = p; paintUploadsSoon(); }, { channelId: u.channelId || null });
      dropUpload(u);
    } catch (e) {
      if (u.dead) return;
      u.state = "failed"; u.err = (e && e.message) || "Falha no envio"; paintUploadsSoon();
    }
  }
  function onNativeUpload(d) {
    if (!d || !d.id) return;
    let u = ups.find(x => x.nid === d.id);
    if (!u) {   // envio que continuou depois de o app fechar/abrir de novo
      if (d.state === "done" || d.state === "canceled") return;
      u = { key: ++upSeq, nid: d.id, path: d.path, name: d.name || "arquivo", mime: "", pct: 0, state: "queued", err: "" }; ups.push(u);
    }
    if (d.state === "done") { dropUpload(u); return; }
    if (d.name) u.name = d.name;
    u.state = d.state || u.state; u.pct = +d.pct || 0; u.err = d.error || "";
    paintUploadsSoon();
  }
  function initUploads() {
    if (upInit) return; upInit = true;
    if (window.VyNative && VyNative.uploads && VyNative.uploads.can) {
      VyNative.uploads.on(onNativeUpload);
      VyNative.uploads.list().then(items => { for (const d of items) onNativeUpload(d); });
    }
  }

  // ── v7.54: "Enviar para…" — o que veio do Compartilhar do Android (ou do app instalado pelo Chrome) ──
  // Nada é enviado antes de escolher o destino e tocar em Enviar. Até 5 destinos de uma vez.
  async function openShareInbox() {
    if (!window.VyNative || !VyNative.shareIn || !VyNative.shareIn.can || !Session.active() || !S.me) return;
    if (document.querySelector(".share-modal")) return;   // já está aberto (o aviso e a abertura chegam juntos)
    const box = await VyNative.shareIn.take();
    const items = (box && box.items) || [];
    const text = [box && box.subject, box && box.text].filter(x => x && String(x).trim()).filter((x, i, a) => a.indexOf(x) === i).join("\n");
    if (!items.length && !text) return;
    shareTo({ items: items.map(x => ({ key: x.key, name: x.name, mime: x.mime, size: x.size })), text, target: box.target, native: true });
  }
  async function openWebShare() {
    // sw.js guardou o que veio do "Compartilhar" (share_target do manifest) no cache "vyron-share"
    try {
      if (!("caches" in window)) return;
      const c = await caches.open("vyron-share");
      const meta = await c.match("/__share/meta"); if (!meta) return;
      const m = await meta.json();
      const files = [];
      for (const f of m.files || []) { const r = await c.match("/__share/f/" + f.i); if (r) files.push(new File([await r.blob()], f.name, { type: f.type || "" })); }
      await caches.delete("vyron-share");
      const text = [m.title, m.text, m.url].filter(x => x && String(x).trim()).filter((x, i, a) => a.indexOf(x) === i).join("\n");
      if (!files.length && !text) return;
      shareTo({ items: files.map((f, i) => ({ key: "w" + i, name: f.name, mime: f.type, size: f.size, file: f })), text, native: false });
    } catch (e) { toast("Não deu para abrir o que foi compartilhado: " + e.message); }
  }
  async function shareTargetsList() {
    const out = [];
    const dms = S.dms.slice().sort((a, b) => (Date.parse(b.lastAt || 0) || 0) - (Date.parse(a.lastAt || 0) || 0));
    for (const d of dms) out.push({ id: "d:" + d.id, kind: "dm", dm: d.id, uid: d.otherUserId, name: d.displayName || d.username || "Conversa", sub: "Conversa", av: d.avatarUrl });
    try {
      const fr = await Api.get("/api/social/friends");
      for (const f of fr) if (!S.dms.some(d => d.otherUserId === f.id)) out.push({ id: "u:" + f.id, kind: "friend", uid: f.id, name: f.displayName || f.username, sub: "Amigo", av: f.avatarUrl });
    } catch (e) {}
    const lists = await Promise.all(S.servers.map(s => Api.get("/api/servers/" + s.id + "/channels").then(ch => ({ s, ch }), () => ({ s, ch: [] }))));
    for (const { s, ch } of lists) for (const c of ch) if ((c.type || "Text") === "Text") out.push({ id: "c:" + s.id + ":" + c.id, kind: "channel", sid: s.id, cid: c.id, name: "# " + c.name, sub: s.name, sicon: s.iconUrl, sname: s.name });
    return out;
  }
  function shareTo(sh) {
    const kinds = sh.items.reduce((a, x) => { const k = /^image\//.test(x.mime || "") ? "foto" : /^video\//.test(x.mime || "") ? "vídeo" : "arquivo"; a[k] = (a[k] || 0) + 1; return a; }, {});
    const what = Object.entries(kinds).map(([k, n]) => n + " " + (n > 1 ? (k === "foto" ? "fotos" : k === "vídeo" ? "vídeos" : "arquivos") : k)).join(", ");
    const photos = sh.items.filter(x => /^image\/(jpeg|jpg|png|webp|heic|heif)$/i.test(x.mime || "")).length;
    const stks = sh.items.filter(isStickerItem).length;   // v7.64: figurinha do WhatsApp (.webp pequeno)
    let all = [], picked = sh.target ? [sh.target] : [], sent = false;
    const back = modal("Enviar para…", (what ? '<p class="muted small" style="margin:0 0 8px">' + esc(what) + ": " + esc(sh.items.slice(0, 3).map(x => x.name).join(", ")) + (sh.items.length > 3 ? "…" : "") + "</p>" : "") +
      '<input class="input" id="shQ" placeholder="Buscar conversa, amigo ou canal" autocomplete="off">' +
      '<div class="share-list" id="shList">' + skel("list", 6) + "</div>" +
      '<div class="field" style="margin-top:8px"><label>Mensagem (opcional)</label><textarea class="input" id="shMsg" rows="2" maxlength="4000"></textarea></div>' +
      (photos > stks ? '<label class="check small" style="display:flex;gap:8px;align-items:center"><input type="checkbox" id="shOrig"><span>Fotos no tamanho original (com os dados da foto)</span></label>' : "") +
      (stks ? '<label class="check small" style="display:flex;gap:8px;align-items:center;margin-top:4px"><input type="checkbox" id="shStk" checked><span>Enviar como figurinha (animada, como no WhatsApp) — fica também nas suas figurinhas</span></label>' : "") +
      '<p class="error-text"></p>',
      [{ text: "Cancelar", cls: "link", onClick: () => {} }, { text: "Enviar", cls: "primary", onClick: async b => {
        if (!picked.length) throw new Error("Escolha pelo menos um destino.");
        await shareSend(sh, picked.map(id => all.find(x => x.id === id)).filter(Boolean), $("#shMsg", b).value.trim(), !!($("#shOrig", b) && $("#shOrig", b).checked), !!($("#shStk", b) && $("#shStk", b).checked));
        sent = true;
      } }], { cls: "share-modal" });
    $("#shMsg", back).value = sh.text || "";
    const obs = new MutationObserver(() => { if (!back.isConnected) { obs.disconnect(); if (sh.native) VyNative.shareIn.discard(); if (!sent) toast("Nada foi enviado."); } });
    obs.observe(document.body, { childList: true });
    const paint = () => {
      const q = fold($("#shQ", back).value.trim());
      const list = all.filter(x => !q || fold(x.name + " " + x.sub).includes(q));
      const sel = all.filter(x => picked.includes(x.id) && !list.includes(x));
      $("#shList", back).innerHTML = sel.concat(list).slice(0, 80).map(x => '<label class="share-row' + (picked.includes(x.id) ? " on" : "") + '"><input type="checkbox" data-id="' + esc(x.id) + '"' + (picked.includes(x.id) ? " checked" : "") + ">" +
        (x.kind === "channel" ? '<div class="av sq" style="background:' + color(x.sid) + '">' + (mediaUrl(x.sicon) ? '<img src="' + esc(mediaUrl(x.sicon)) + '" alt="">' : esc(initials(x.sname))) + "</div>" : avatar(x.uid, x.name, x.av)) +
        '<span class="nm"><b>' + esc(x.name) + "</b><small>" + esc(x.sub) + "</small></span></label>").join("") || '<div class="empty">Nada encontrado.</div>';
    };
    $("#shList", back).addEventListener("change", e => {
      const c = e.target.closest("input[data-id]"); if (!c) return;
      const id = c.dataset.id;
      if (c.checked) { if (picked.length >= 5) { c.checked = false; toast("Até 5 destinos de uma vez."); return; } picked.push(id); } else picked = picked.filter(x => x !== id);
      c.closest(".share-row").classList.toggle("on", c.checked);
    });
    $("#shQ", back).addEventListener("input", paint);
    shareTargetsList().then(l => { all = l; picked = picked.filter(id => all.some(x => x.id === id)); if (back.isConnected) paint(); }, e => { $("#shList", back).innerHTML = '<div class="empty">' + esc(e.message) + "</div>"; });
  }
  /** v7.64: .webp de até 1 MB = figurinha (é assim que o WhatsApp compartilha figurinhas) */
  const isStickerItem = it => /^image\/webp$/i.test(it.mime || "") && it.size > 0 && it.size <= 1048576;
  /** v7.64: transforma o item compartilhado em figurinha da coleção (uma vez, vale para todos os destinos) */
  async function shareSticker(sh, it) {
    if (it.stk) return it.stk;
    let r;
    if (sh.native && VyNative.shareIn.sticker) r = await VyNative.shareIn.sticker(it.key);
    else if (it.file) { const fd = new FormData(); fd.append("image", it.file, it.name || "figurinha.webp"); r = await Api.upload("/api/stickers", fd, null); }
    if (!r || !r.key) throw new Error("Não deu para criar a figurinha.");
    if (window.VyStickers) VyStickers.load(true).catch(() => {});
    return (it.stk = r.key);
  }
  async function shareSend(sh, dests, msg, orig, asSticker) {
    let first = null, fails = 0;
    for (const d of dests) {
      try {
        let path, msgPath, exp;
        if (d.kind === "channel") { path = "/api/channels/" + d.cid + "/files"; msgPath = "/api/channels/" + d.cid + "/messages"; exp = prefs.expireChannel; }
        else {
          let conv = d.dm;
          if (!conv) { conv = (await Api.post("/api/social/dms/with/" + d.uid)).id; }
          path = "/api/social/dms/" + conv + "/files"; msgPath = "/api/social/dms/" + conv + "/messages"; exp = prefs.expireDm;
          d.dm = conv;
        }
        if (msg) await Api.post(msgPath, { content: msg, type: "Text", expiresInMinutes: exp });
        for (const it of sh.items) {
          if (asSticker && isStickerItem(it) && (!sh.native || VyNative.shareIn.sticker)) {   // v7.64
            await Api.post(msgPath, { content: "", sticker: await shareSticker(sh, it), expiresInMinutes: exp });
            continue;
          }
          const prepare = !orig && !!(window.VyMedia && VyMedia.isPhoto({ type: it.mime, name: it.name }));
          const fields = { expiresInMinutes: exp || "", deleteAfter: "" };
          if (sh.native && (!it.size || it.size <= VyNative.uploads.max)) {
            initUploads();
            const nid = await VyNative.shareIn.send(it.key, path, it.name, it.mime, fields, prepare);
            if (!ups.some(x => x.nid === nid)) ups.push({ key: ++upSeq, nid, path, name: it.name, mime: it.mime || "", pct: 0, state: "queued", err: "" });
          } else if (it.file) queueUpload({ path, file: it.file, name: it.name, mime: it.mime || "", fields, prepare, channelId: d.cid || null });
          else { fails++; toast(it.name + ": grande demais para enviar pelo Compartilhar. Envie pelo ➕ da conversa."); }
        }
        if (!first) first = d;
      } catch (e) { fails++; toast(d.name + ": " + e.message); }
    }
    if (!first) throw new Error("Nada foi enviado.");
    await loadDms();
    if (first.kind === "channel") await openServer(first.sid, first.cid);
    else { const dm = S.dms.find(x => x.id === first.dm); if (dm) await openDm(dm); }
    paintUploadsSoon();
    toast(dests.length > 1 ? "Enviando para " + dests.length + " destinos." : "Enviando…", true);
  }
  /** v7.54: as conversas mais recentes aparecem direto no Compartilhar do Android (Direct Share) */
  let shareTargetsSent = "";
  function pushShareTargets() {
    if (!window.VyNative || !VyNative.shareIn || !VyNative.shareIn.can) return;
    const top = S.dms.slice().sort((a, b) => (Date.parse(b.lastAt || 0) || 0) - (Date.parse(a.lastAt || 0) || 0)).slice(0, 4)
      .map(d => ({ id: "d:" + d.id, label: d.displayName || d.username || "Conversa" }));
    const key = JSON.stringify(top); if (key === shareTargetsSent) return;
    shareTargetsSent = key; VyNative.shareIn.targets(top);
  }

  function startEdit(m, inThread) {
    const node = $((inThread ? "#threadMsgs" : "#msgs") + ' .msg[data-id="' + m.id + '"]'); if (!node) return;
    const body = $(".body", node); if (!body) return;
    S.editing = m.id;
    const box = document.createElement("div"); box.className = "editbox";
    box.innerHTML = '<textarea maxlength="4000"></textarea><small>Esc para cancelar • Enter para salvar</small>';
    body.replaceWith(box);
    const ta = $("textarea", box); ta.value = m.content; fit(ta); ta.focus(); ta.setSelectionRange(ta.value.length, ta.value.length);
    const done = () => { S.editing = null; if (inThread) renderThread(); else refreshMessage(m); };
    ta.addEventListener("input", () => fit(ta));
    ta.addEventListener("keydown", async e => {
      if (e.key === "Escape") { e.preventDefault(); done(); }
      else if (e.key === "Enter" && !e.shiftKey) {
        e.preventDefault();
        const t = ta.value.trim();
        if (!t) { done(); deleteMessage(m); return; }
        if (t === m.content) { done(); return; }
        try { await Api.patch(m.dm ? "/api/social/dms/messages/" + m.id : "/api/messages/" + m.id, { content: t }); m.content = t; m.edited = true; }
        catch (ex) { toast(ex.message); }
        done();
      }
    });
  }
  async function deleteMessage(m) {
    if (!await confirmBox("Excluir mensagem", "Tem certeza de que quer excluir esta mensagem?" + (m.threadCount ? " As respostas do tópico também serão apagadas." : ""), "Excluir", true)) return;
    try { await Api.del(m.dm ? "/api/social/dms/messages/" + m.id : "/api/messages/" + m.id); } catch (e) { toast(e.message); }
  }
  async function react(m, emoji) {
    try { await Api.post(m.dm ? "/api/social/dms/messages/" + m.id + "/reactions" : "/api/messages/" + m.id + "/reactions", { emoji }); } catch (e) { toast(e.message); }
  }

  // ── seletor de emojis ──────────────────────────────────────
  let picker = null;
  function closePicker() { if (picker) { picker.remove(); picker = null; } }
  const QUICK_RX = ["👍", "❤️", "😂", "😮", "😢", "🔥"];
  function openPicker(anchor, onPick, dm) {
    closePicker();
    picker = document.createElement("div"); picker.className = "picker";
    let h = '<div class="ttl">Emojis</div><div class="grid">' + EMOJIS.map(e => '<button data-e="' + e + '">' + e + "</button>").join("") + "</div>";
    if (!dm && S.emojis.size) h += '<div class="ttl" style="margin-top:8px">Servidor</div><div class="grid">' + [...S.emojis.keys()].sort().map(n => '<button data-e=":' + esc(n) + ':" title=":' + esc(n) + ':"><img src="' + esc(S.emojis.get(n)) + '" alt=""></button>').join("") + "</div>";
    picker.innerHTML = h;
    document.body.appendChild(picker);
    const r = anchor.getBoundingClientRect(), w = picker.offsetWidth, ph = picker.offsetHeight;
    picker.style.left = Math.max(8, Math.min(innerWidth - w - 8, r.right - w)) + "px";
    picker.style.top = (r.top - ph - 6 > 8 ? r.top - ph - 6 : Math.min(innerHeight - ph - 8, r.bottom + 6)) + "px";
    picker.addEventListener("click", e => { const b = e.target.closest("button[data-e]"); if (!b) return; e.stopPropagation(); closePicker(); onPick(b.dataset.e); });
  }
  function insertAtCaret(text) {
    const ta = $("#input"); if (!ta) return;
    const s = ta.selectionStart ?? ta.value.length, e = ta.selectionEnd ?? s;
    const before = ta.value.slice(0, s), sp = before && !/\s$/.test(before) ? " " : "";
    ta.value = before + sp + text + ta.value.slice(e);
    const pos = (before + sp + text).length; ta.focus(); ta.setSelectionRange(pos, pos); fit(ta);
  }

  // ── tópicos ────────────────────────────────────────────────
  async function openThread(rootId) {
    const panel = $("#thread"); if (!panel || !S.channelId) return;
    try {
      const page = await Api.get("/api/messages/" + rootId + "/thread?take=100");
      S.thread = { root: normChannel(page.root, page.root.attachment), messages: page.messages.map(m => normChannel(m, m.attachment)), replyTo: null };
      panel.classList.remove("hidden");
      const mem = $("#members"); if (mem) mem.classList.add("hidden");
      renderThread(true);
    } catch (e) { toast(e.message); }
  }
  function closeThread() { S.thread = null; const p = $("#thread"); if (p) { p.classList.add("hidden"); p.innerHTML = ""; } const mem = $("#members"); if (mem && !mem.dataset.off) mem.classList.remove("hidden"); }
  function renderThread(toBottom) {
    const p = $("#thread"); if (!p || !S.thread) return;
    const t = S.thread;
    const old = $("#threadMsgs"), wasBottom = old ? old.scrollHeight - old.scrollTop - old.clientHeight < 100 : true, draft = $("#threadInput") ? $("#threadInput").value : "";
    const title = (t.root.attachment ? t.root.attachment.originalName : t.root.content).replace(/\s+/g, " ").slice(0, 60) || "Tópico";
    let h = '<div class="main-head"><span class="ico">💬</span><span class="t">' + esc(title) + '</span><span class="sp"></span><button class="icon-btn" data-act="closeThread" title="Fechar">✕</button></div><div class="messages" id="threadMsgs">' +
      msgHtml(t.root, true, true) + '<div class="day"><span>' + (t.messages.length ? t.messages.length + (t.messages.length === 1 ? " resposta" : " respostas") : "Nenhuma resposta ainda") + "</span></div>";
    let prev = null;
    for (const m of t.messages) { h += msgHtml(m, startsGroup(m, prev), true); prev = m; }
    h += '</div><div class="composer">' + (t.replyTo ? '<div class="reply-bar"><span>Respondendo a <b>' + esc(t.replyTo.authorName) + '</b></span><button class="icon-btn" data-act="cancelThreadReply" style="width:22px;height:22px;font-size:12px">✕</button></div>' : "") +
      '<div class="box"><textarea id="threadInput" rows="1" maxlength="4000" placeholder="Responder no tópico"></textarea>' +
      '<button class="icon-btn send-btn" data-act="threadSend" title="Enviar (Ctrl+Enter) — Enter quebra a linha" aria-label="Enviar">' + SEND_ICON + "</button></div></div>";   // v7.29
    p.innerHTML = h;
    hydrateMedia(p);
    const list = $("#threadMsgs"); if (toBottom || wasBottom) list.scrollTop = list.scrollHeight;
    const ta = $("#threadInput"); ta.value = draft; fit(ta);
    ta.addEventListener("input", () => fit(ta));
    const sendThread = async () => {
        const text = ta.value.trim(); if (!text || !S.thread) return;
        const reply = S.thread.replyTo ? S.thread.replyTo.id : null;
        ta.value = ""; fit(ta);
        try { await Api.post("/api/messages/" + S.thread.root.id + "/thread", { content: text, type: "Text", replyToId: reply }); if (S.thread && S.thread.replyTo) { S.thread.replyTo = null; renderThread(true); } }
        catch (ex) { toast(ex.message); ta.value = text; }
    };
    $('[data-act="threadSend"]', p).onclick = () => { sendThread(); ta.focus(); };
    ta.addEventListener("keydown", e => {
      // v7.29: Enter quebra a linha; envia pelo botão ➤ ou Ctrl+Enter
      if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) { e.preventDefault(); sendThread(); }
      else if (e.key === "Escape") { if (S.thread.replyTo) { S.thread.replyTo = null; renderThread(); } else closeThread(); }
    });
  }

  // ── perfis e menus ─────────────────────────────────────────
  async function showProfile(uid) {
    if (!uid || uid <= 0) return;
    try {
      const p = await Api.get("/api/social/users/" + uid + "/profile");
      const name = p.displayName || p.username;
      // v7.04: itens — banner no topo, moldura, efeito no nome, selo, mascote, vitrine e os itens únicos (com certificado)
      const it = p.items || {}, d = decoOf(uid, it.deco), I = IT();
      const ban = I && it.banner ? '<div class="pf-banner">' + I.bannerSvg(it.banner) + "</div>" : "";
      const show = I && (it.showcase || []).length ? '<div class="pf-show"><h4>Vitrine</h4><div>' + it.showcase.map(x => '<span class="pf-item" title="' + esc(x) + '">' + I.art(x, 44) + "</span>").join("") + "</div></div>" : "";
      const uniq = I && (it.uniques || []).length ? '<div class="pf-uniq">' + it.uniques.map(u => '<button class="btn small" data-cert="' + esc(u.itemId) + '" data-serial="' + u.serial + '">📜 ' + esc(u.itemId.replace(/^\w+\./, "")) + " Nº " + String(u.serial).padStart(3, "0") + "</button>").join("") + "</div>" : "";
      const badges = I && (it.badges || []).length ? '<div class="pf-badges">' + it.badges.map(x => I.badgeHtml(x)).join(" ") + "</div>" : "";
      const steam = window.VySteam ? VySteam.awardsHtml(p.steamAwards) + VySteam.cardHtml(p.steam) : "";   // v7.15: cartão Steam (só o que a pessoa escolheu mostrar); v7.16: pódios
      const back = modal(name, ban + '<div class="pf-head" style="display:flex;gap:16px;align-items:center;margin-bottom:12px">' + decoAv(avatar(uid, name, p.avatarUrl).replace('class="av ', 'style="width:72px;height:72px;font-size:26px;background:' + color(uid) + '" class="av '), d, 72) +
        '<div style="flex:1;min-width:0"><div class="' + decoName(d).trim() + '" style="font-size:18px;color:var(--text);font-weight:700">' + esc(name) + '</div><div class="muted">@' + esc(p.username) + "</div>" + badges + "</div>" + (d && d.pet && I ? I.petSvg(d.pet, 56) : "") + "</div>" + show + uniq + steam +
        (p.bio ? '<div class="card" style="white-space:pre-wrap">' + esc(p.bio) + "</div>" : "") + (p.memberSince || p.createdAt ? '<p class="muted small">Membro desde ' + esc(fmtDate(p.memberSince || p.createdAt, false)) + "</p>" : ""),
        uid === S.me.id ? [{ text: "🔱 Meus itens", onClick: () => { openArsenal("inventario"); } }, { text: "Editar perfil", cls: "primary", onClick: () => { openSettings("profile"); } }]
          : (p.relationship === "Blocked"
              ? [{ text: "Desbloquear", onClick: async () => { await Api.del("/api/social/blocks/" + uid); toast("Desbloqueado.", true); } }]
              : [{ text: "Bloquear", cls: "danger", onClick: async () => { if (!await confirmBox("Bloquear " + name, "Essa pessoa não vai mais conseguir te mandar mensagens diretas nem pedidos de amizade.", "Bloquear", true)) return false; await Api.post("/api/social/blocks", { userId: uid }); toast("Bloqueado.", true); } }]
                .concat(p.relationship === "Friend" ? [{ text: "Remover amizade", onClick: async () => { await Api.del("/api/social/friends/" + uid); toast("Amizade removida.", true); renderFriendsSoon(); } }]
                  : p.relationship === "None" ? [{ text: "Adicionar amigo", onClick: async () => { await Api.post("/api/social/friends/request", { userId: uid }); toast("Pedido de amizade enviado.", true); } }] : [])
                .concat([{ text: "💛 Estou preocupado", cls: "link", onClick: () => { concern(uid, name); } }])   // v6.3 passo 4
                .concat([{ text: "⚑ Denunciar", cls: "link", onClick: () => { openReport({ scope: "profile", userId: uid, who: name }); } }])   // v6.3
                .concat([{ text: "Enviar mensagem", cls: "primary", onClick: async () => { await dmWith(uid); } }])), { cls: ban ? "has-banner" : "" });
      $$("[data-cert]", back).forEach(btn => btn.onclick = () => need("VyArsenal").then(m => m.certificate(btn.dataset.cert, +btn.dataset.serial), () => toast("Não carregou. Tente de novo.")));
      if (steam) VySteam.bind(back);
      return back;
    } catch (e) { toast(e.message); }
  }
  // ── v6.3 passo 4: acolhimento ──
  function showSupport(e) {
    modal(e.title || "Você não está sozinho 💛", VyMod.supportHtml(e), [{ text: "Abrir o chat do CVV", cls: "link", onClick: () => { window.open("https://cvv.org.br", "_blank", "noopener"); return false; } }, { text: "Obrigado", cls: "primary" }]);
  }
  async function concern(uid, name) {
    if (!await confirmBox("Estou preocupado com " + name, "Vamos mandar para " + name + " um recado gentil com contatos de apoio (CVV 188), sem dizer quem pediu. Não é uma denúncia e ninguém é punido.", "Enviar recado", false)) return;
    try {
      const r = await Api.post("/api/wellbeing/concern", { userId: uid });
      modal("Obrigado por se importar 💛", '<p>' + esc(r.message || "Recado enviado.") + "</p>" + '<p class="muted small">E você? Cuidar de alguém também cansa. O CVV atende você também: <b>188</b>, de graça, 24 h.</p>', [{ text: "Fechar", cls: "primary" }]);
    } catch (e) { toast(e.message); }
  }
  // ── v6.3: denunciar (mensagem do canal, mensagem direta ou perfil) ──
  let reasonCache = null;
  async function openReport(t) {
    try { reasonCache = reasonCache || await Api.get("/api/reports/reasons"); } catch (e) { toast(e.message); return; }
    const back = modal("Denunciar" + (t.who ? " " + t.who : ""),
      '<p class="muted" style="margin-top:0">' + (t.scope === "message" ? "A denúncia vai para a moderação do servidor (motivos graves vão direto para a equipe do VYRON)." : "A denúncia vai para a equipe do VYRON.") +
      " Quem foi denunciado não fica sabendo quem denunciou.</p>" +
      '<div class="reasons">' + reasonCache.map((r, i) => '<label class="check reason"><input type="radio" name="rr" value="' + esc(r.id) + '"' + (i === 0 ? " checked" : "") + "> " + esc(r.label) + "</label>").join("") + "</div>" +
      '<div class="note warn rr-risk hidden">Se alguém corre perigo agora, ligue <b>190</b> (polícia) ou <b>192</b> (SAMU). Se for você que está passando por um momento difícil, o <b>CVV</b> atende 24 h pelo <b>188</b> ou em cvv.org.br — de graça.</div>' +
      '<div class="field"><label>Conte o que aconteceu (opcional)</label><textarea class="input" id="rrNote" maxlength="500" rows="3"></textarea></div><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Enviar denúncia", cls: "danger", onClick: async b => {
        const reason = ($("input[name=rr]:checked", b) || {}).value || "outro";
        const r = await Api.post("/api/reports", { scope: t.scope, messageId: t.messageId || null, userId: t.userId || null, reason, note: $("#rrNote", b).value.trim() });
        toast(r.message || "Denúncia enviada. Obrigado!", true);
      } }]);
    $$("input[name=rr]", back).forEach(i => i.onchange = () => $(".rr-risk", back).classList.toggle("hidden", !["risco", "ameaca"].includes(i.value)));
  }

  async function dmWith(uid) {
    const conv = await Api.post("/api/social/dms/with/" + uid);
    await loadDms();
    const d = S.dms.find(x => x.id === conv.id) || { id: conv.id, otherUserId: uid, username: "", displayName: memberName(uid) || "Conversa" };
    await openDm(d);
  }

  let ctx = null;
  function closeCtx() { if (ctx) { ctx.remove(); ctx = null; } }
  function openCtx(x, y, items) {
    if (window.VyNative) VyNative.haptic("long");   // v6.88: menu do toque longo
    closeCtx();
    ctx = document.createElement("div"); ctx.className = "ctx";
    let last = null;
    for (const it of items) {
      if (it === "-") { if (last && last !== "-") { ctx.appendChild(document.createElement("hr")); last = "-"; } continue; }   // v7.36: sem traços repetidos
      last = it;
      if (it.head) {   // v7.36: cabeçalho com a pessoa (clicar abre o perfil)
        const h = document.createElement("div"); h.className = "ctx-head"; h.title = "Ver perfil";
        h.innerHTML = avatar(it.head.uid, it.head.name, it.head.avatarUrl) + '<div><b>' + esc(it.head.name) + "</b>" + (it.head.sub ? "<small>" + esc(it.head.sub) + "</small>" : "") + "</div>";
        h.onclick = () => { closeCtx(); if (it.onClick) it.onClick(); };
        ctx.appendChild(h); continue;
      }
      if (it.emojis) {   // v7.65: fileira de reações rápidas + "＋" (todos os emojis)
        const w = document.createElement("div"); w.className = "ctx-rx";
        for (const e of it.emojis) { const b = document.createElement("button"); b.textContent = e; b.title = "Reagir com " + e; b.onclick = () => { closeCtx(); it.onPick(e); }; w.appendChild(b); }
        const more = document.createElement("button"); more.textContent = "＋"; more.className = "more"; more.title = "Mais emojis";
        more.onclick = ev => { ev.stopPropagation(); const r = more.getBoundingClientRect(); closeCtx(); const a = document.createElement("span"); a.style.cssText = "position:fixed;left:" + r.left + "px;top:" + r.top + "px;width:" + r.width + "px;height:" + r.height + "px"; document.body.appendChild(a); it.onMore(a); setTimeout(() => a.remove(), 0); };
        w.appendChild(more); ctx.appendChild(w); last = it; continue;
      }
      if (it.slider) {   // v7.36: barra (volume da pessoa só para você)
        const w = document.createElement("label"); w.className = "ctx-slider";
        w.innerHTML = "<span>" + esc(it.slider.label) + ' <em>' + Math.round(it.slider.value) + '%</em></span><input type="range" min="0" max="' + (it.slider.max || 100) + '" value="' + Math.round(it.slider.value) + '">';
        const r = w.querySelector("input"), em = w.querySelector("em");
        r.oninput = () => { em.textContent = r.value + "%"; it.slider.onInput(+r.value); };
        ctx.appendChild(w); continue;
      }
      const b = document.createElement("button"); b.textContent = it.text; if (it.danger) b.className = "danger";
      if (it.disabled) { b.disabled = true; b.className = "off"; }
      else if (it.sub) b.onclick = e => { e.stopPropagation(); const r = ctx.getBoundingClientRect(); openCtx(r.left, r.top, [{ text: "← Voltar", onClick: () => openCtx(r.left, r.top, items) }, "-", ...it.sub()]); };   // v7.36: submenu (ex.: Mover para)
      else b.onclick = () => { closeCtx(); it.onClick(); };
      ctx.appendChild(b);
    }
    if (ctx.lastChild && ctx.lastChild.tagName === "HR") ctx.lastChild.remove();
    document.body.appendChild(ctx);
    ctx.style.left = Math.min(x, innerWidth - ctx.offsetWidth - 8) + "px";
    ctx.style.top = Math.min(y, innerHeight - ctx.offsetHeight - 8) + "px";
  }

  /**
   * v7.36: menu da pessoa — o mesmo em todo lugar (lista de membros, quem está nas salas de voz, blocos da sala,
   * autor e @menção das mensagens, conversas e amigos). Abre com o botão esquerdo e com o direito (ou segurando, no celular),
   * igual ao app do Windows: perfil, mensagem, volume/silenciar só para você, moderação de voz e do servidor (pelo cargo).
   */
  function userMenu(uid, x, y, o) {
    uid = +uid; o = o || {};
    if (!uid || uid <= 0 || !S.me) return;
    const me = uid === S.me.id;
    const mem = S.members.find(z => z.userId === uid);
    const vu = S.serverId ? S.voice.find(v => v.userId === uid) : null;
    const dm = S.dms && S.dms.find(d => d.otherUserId === uid);
    const name = (mem && mem.displayName) || (vu && vu.name) || o.name || (dm && (dm.displayName || dm.username)) || "Usuário";
    const username = (mem && mem.username) || o.username || (dm && dm.username) || "";
    const avatarUrl = (mem && mem.avatarUrl) || (vu && vu.avatarUrl) || (dm && dm.avatarUrl) || "";
    const items = [{ head: { uid, name: me ? name + " (você)" : name, sub: username ? "@" + username : "", avatarUrl }, onClick: () => showProfile(uid) }, "-"];
    items.push({ text: "👤 Ver perfil", onClick: () => showProfile(uid) });
    if (!me) items.push({ text: "💬 Enviar mensagem", onClick: () => dmWith(uid).catch(e => toast(e.message)) });
    if (!me && username && S.channelId && !S.dmId && $("#input")) items.push({ text: "@ Mencionar", onClick: () => insertAtCaret("@" + username + " ") });

    // voz: você mesmo, volume e silenciar só para você, e moderação (Moderar voz, em cargos abaixo do seu)
    const VV = window.VyVoice, inMyRoom = vu && VV && VV.channelId === vu.channelId;
    if (vu) {
      items.push("-");
      if (me && inMyRoom) {
        items.push({ text: VV.muted ? "🎙️ Reativar microfone" : "🔇 Silenciar microfone", onClick: () => VV.toggleMute() });
        items.push({ text: VV.deaf ? "🔈 Reativar áudio" : "🎧 Desativar áudio", onClick: () => VV.toggleDeaf() });
      } else if (!me && inMyRoom && VV.peer && VV.peer.has(uid)) {
        const off = VV.peer.mutedForMe(uid);
        items.push({ text: off ? "🔈 Reativar áudio para você" : "🔇 Silenciar para você", danger: !off, onClick: () => VV.peer.setMutedForMe(uid, !off) });
        items.push({ slider: { label: "Volume do usuário", value: VV.peer.volume(uid), onInput: v => VV.peer.setVolume(uid, v) } });
      } else if (!me) {
        const room = S.channels.find(c => c.id === vu.channelId);
        items.push({ text: "Em " + (room ? "🔊 " + room.name : "uma sala de voz") + " — entre para ajustar o volume", disabled: true });
        if (room && !inMyRoom && VV) items.push({ text: "Entrar na sala", onClick: () => VV.open(room) });
      }
      const mv = window.VyManage;
      if (can(PERM.ModerateVoice) && mv && mv.outranks(uid)) {
        items.push("-");
        const sm = !!vu.serverMuted, sd = !!vu.serverDeafened;
        const mod = async (mute, deaf) => { try { await rt.invoke("VoiceModerate", uid, mute, deaf); } catch (e) { toast(hubMsg(e)); } };
        items.push({ text: sm ? "Remover silêncio no servidor" : "Silenciar no servidor", danger: !sm, onClick: () => mod(!sm, sd) });
        items.push({ text: sd ? "Remover ensurdecimento no servidor" : "Ensurdecer no servidor", danger: !sd, onClick: () => mod(sm, !sd) });
        if (!me) {
          const rooms = S.channels.filter(c => c.type === "Voice" && c.id !== vu.channelId);
          const afkId = (S.servers.find(s => s.id === S.serverId) || {}).afkChannelId;
          if (rooms.length) items.push({ text: "➜ Mover para…", sub: () => rooms.map(c => ({ text: (c.id === afkId ? "🌙 " : "🔊 ") + c.name, onClick: async () => { try { await rt.invoke("VoiceMoveUser", uid, c.id); toast(name + " foi para " + c.name, true); } catch (e) { toast(hubMsg(e)); } } })) });
          items.push({ text: "Desconectar da sala", danger: true, onClick: async () => {
            if (!await confirmBox("Desconectar " + name, "Tirar " + name + " da sala de voz? A pessoa poderá entrar de novo.", "Desconectar", true)) return;
            try { await rt.invoke("VoiceDisconnectUser", uid); } catch (e) { toast(hubMsg(e)); }
          } });
        }
      }
    }
    // moderação do servidor (cargos, silenciar por tempo, ficha, expulsar, banir)
    if (mem && S.serverId && window.VyManage) { const mod = window.VyManage.memberModItems(uid); if (mod.length) items.push("-", ...mod); }

    items.push("-");
    items.push({ text: "Copiar nome", onClick: () => copyText(name) });
    if (username) items.push({ text: "Copiar @" + username, onClick: () => copyText("@" + username) });
    items.push({ text: "Copiar ID do usuário", onClick: () => copyText(String(uid)) });
    if (!me) items.push("-", { text: "⚑ Denunciar perfil", danger: true, onClick: () => openReport({ scope: "profile", userId: uid, who: name }) });
    openCtx(x, y, items);
  }
  const hubMsg = e => { const s = String((e && e.message) || e || "Não foi possível."); const i = s.indexOf("HubException: "); return i >= 0 ? s.slice(i + 14) : s; };
  /** v7.36: de qual pessoa é este elemento (nome, foto, linha da lista, bloco da sala, @menção, conversa). */
  function userOfEl(t) {
    const el = t.closest('[data-act="user"][data-uid],[data-act="vuser"][data-uid],.voice-user[data-uid],.vtile[data-uid],.member[data-uid],.friend[data-uid],.dm-row[data-uid],.hf[data-uid],.hp[data-uid]');
    if (el) return { uid: +el.dataset.uid, name: el.dataset.name || "", el };
    const mt = t.closest(".mt[data-mt]");
    if (mt) { const m = S.members.find(z => (z.username || "").toLowerCase() === mt.dataset.mt.toLowerCase()); if (m) return { uid: m.userId, el: mt }; }
    return null;
  }

  function serverMenu(anchor) {
    const s = S.servers.find(x => x.id === S.serverId); if (!s) return;
    const r = anchor.getBoundingClientRect();
    const items = [{ text: "Convidar pessoas", onClick: invitePeople }, { text: "Configurações do servidor", onClick: () => window.VyManage.openServerSettings() }];
    if (S.limits.steam && window.VySteam) items.push({ text: "🎮 Jogos e ranking (Steam)", onClick: () => VySteam.openServer(S.serverId) });   // v7.16
    if (s.voiceAlerts) items.push({ text: "🔊 Avisos de sala de voz", onClick: alertModeDialog });   // v6.22
    if (can(PERM.ManageChannels)) { items.push({ text: "Criar canal", onClick: () => newChannel(null) }); items.push({ text: "Criar categoria", onClick: () => window.VyManage.newCategory() }); }
    items.push("-");
    if (s.role !== "Owner") items.push({ text: "Sair do servidor", danger: true, onClick: leaveServer });
    else items.push({ text: "Excluir servidor", danger: true, onClick: () => window.VyManage.openServerSettings("delete") });
    openCtx(r.left, r.bottom + 4, items);
  }
  async function invitePeople() {
    try {
      const inv = await Api.post("/api/servers/" + S.serverId + "/invites", { expiresInHours: 24, maxUses: 0 });
      const link = "trtc://convite/" + inv.code;
      const web = location.origin + "/app/#/entrar/" + inv.code;   // v7.38: abre direto no navegador (e vira cartão no chat)
      modal("Convidar pessoas", '<p class="muted">Mande o link no chat ou para alguém: no VYRON ele vira um cartão com o botão "Entrar". Vale por 24 horas.</p>' +
        '<div class="field"><label>Link do convite</label><input class="input" readonly value="' + esc(web) + '"></div>' +
        '<div class="field"><label>Código</label><input class="input" readonly value="' + esc(inv.code) + '"></div><div class="field"><label>Link para o app</label><input class="input" readonly value="' + esc(link) + '"></div>',
        [{ text: "Copiar código", onClick: async () => { await copyText(inv.code); return false; } },
         { text: "Copiar link", cls: "primary", onClick: async () => { await copyText(web); } }]);
    } catch (e) { toast(e.message); }
  }
  async function leaveServer() {
    const s = S.servers.find(x => x.id === S.serverId); if (!s) return;
    if (!await confirmBox("Sair de " + s.name, "Tem certeza? Você só volta com um novo convite.", "Sair do servidor", true)) return;
    try { await Api.post("/api/servers/" + s.id + "/leave"); S.servers = S.servers.filter(x => x.id !== s.id); openHome(); } catch (e) { toast(e.message); }
  }
  function newChannel(catId) {
    modal("Criar canal", '<div class="field"><label>Tipo</label><select class="input" id="nct"><option value="Text"># Texto</option><option value="Voice">🔊 Voz</option><option value="Tv">📺 TV (IPTV, com chat)</option></select></div>' +
      '<div class="field"><label>Nome do canal</label><input class="input" id="ncn" maxlength="100" placeholder="novo-canal"></div><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Criar canal", cls: "primary", onClick: async back => {
        const name = $("#ncn", back).value.trim(); if (!name) throw new Error("Dê um nome ao canal.");
        const c = await Api.post("/api/servers/" + S.serverId + "/channels", { name, type: $("#nct", back).value, isPrivate: false, categoryId: catId ? +catId : null });
        await loadChannels(); if (c && c.type !== "Voice") openChannel(c.id);
      } }]);
  }
  function addServer() {
    modal("Adicionar um servidor", '<p class="muted" style="margin-top:0">Crie o seu próprio servidor ou entre num com um convite.</p>' +
      '<div class="field"><label>Criar servidor — nome</label><input class="input" id="nsn" maxlength="100" placeholder="Servidor de ' + esc(S.me.displayName) + '"></div>' +
      '<div class="field"><label>Ou entrar com convite — código ou link</label><input class="input" id="nsi" maxlength="80" placeholder="ex.: abc123 ou trtc://convite/abc123"></div><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Continuar", cls: "primary", onClick: async back => {
        const code = ($("#nsi", back).value || "").trim().replace(/^.*(?:convite|\/entrar)\//i, "").replace(/[^a-z0-9]/gi, "").toLowerCase();
        const name = ($("#nsn", back).value || "").trim();
        if (code) {
          const r = await Api.post("/api/invites/join", { code });
          await loadServers(); await openServer(r.serverId, r.channelType && r.channelType.toLowerCase() === "text" ? r.channelId : null);
          toast("Você entrou no servidor!", true); return;
        }
        if (!name) throw new Error("Escreva um nome para criar, ou um código de convite para entrar.");
        const s = await Api.post("/api/servers", { name });
        await loadServers(); await openServer(s.id);
      } }]);
  }
  // v7.76: no navegador de um Android (fora do app), uma faixa discreta oferece o app da Google Play; ✕ esconde por 30 dias
  function offerPlay() {
    if (!/Android/i.test(navigator.userAgent) || (window.VyNative && VyNative.isApp) || document.getElementById("playBar")) return;
    try { if (Date.now() - +(localStorage.getItem("vy.playHide") || 0) < 30 * 86400000) return; } catch (e) { return; }
    const bar = document.createElement("div"); bar.id = "playBar"; bar.className = "play-bar";
    bar.innerHTML = '<span>📱 O VYRON tem app para Android: avisos com o celular bloqueado, chamadas e downloads direto.</span>' +
      '<a class="btn sm primary" href="' + PLAY_URL + '" target="_blank" rel="noopener">Google Play</a><button class="btn sm link" aria-label="Fechar">✕</button>';
    bar.querySelector("button").onclick = () => { try { localStorage.setItem("vy.playHide", String(Date.now())); } catch (e) {} bar.remove(); };
    document.body.appendChild(bar);
  }
  // v7.87: quem transmite a tela pelo navegador vê, de vez em quando, uma dica pequena (some sozinha em 12 s) de que o app do
  // Windows ou do Android transmite com mais qualidade e menos peso. Primeira vez 15 s depois de começar; depois a cada
  // 20 min de transmissão, no máximo 3 vezes por transmissão. ✕ esconde por 7 dias. Nunca no app (Android/Windows) nem no iPhone.
  let tipOn = false, tipTimer = 0, tipHideT = 0, tipCount = 0;
  function streamTip(on) {
    clearTimeout(tipTimer);
    if (!on) { tipOn = false; tipCount = 0; hideStreamTip(); return; }
    if (tipOn) return;
    tipOn = true; tipCount = 0;
    if (window.VyNative && VyNative.isApp) return;
    const ua = navigator.userAgent || "";
    const win = /Windows/i.test(ua), android = /Android/i.test(ua);
    if (!win && !android) return;   // iPhone, Mac e Linux: não há app para oferecer aqui
    try { if (Date.now() - +(localStorage.getItem("vy.streamTipHide") || 0) < 7 * 86400000) return; } catch (e) {}
    const show = () => {
      if (!tipOn || document.getElementById("streamTip")) return;
      tipCount++;
      const el = document.createElement("div"); el.id = "streamTip"; el.className = "stream-tip"; el.setAttribute("role", "status");
      el.innerHTML = '<span>💡 ' + (win ? "No app do Windows a transmissão fica mais leve e com mais qualidade." : "No app do Android a transmissão da tela fica mais estável.") + "</span>" +
        '<a class="btn sm primary" href="' + (win ? STORE_URL : PLAY_URL) + '" target="_blank" rel="noopener">' + (win ? "Baixar" : "Google Play") + "</a>" +
        '<button class="btn sm link" aria-label="Não mostrar por 7 dias" title="Não mostrar por 7 dias">✕</button>';
      el.querySelector("button").onclick = () => { try { localStorage.setItem("vy.streamTipHide", String(Date.now())); } catch (e) {} tipOn = false; clearTimeout(tipTimer); hideStreamTip(); };
      document.body.appendChild(el);
      requestAnimationFrame(() => el.classList.add("on"));
      clearTimeout(tipHideT); tipHideT = setTimeout(hideStreamTip, 12000);
      if (tipCount < 3) tipTimer = setTimeout(show, 20 * 60000);
    };
    tipTimer = setTimeout(show, 15000);
  }
  function hideStreamTip() {
    clearTimeout(tipHideT);
    const el = document.getElementById("streamTip"); if (!el) return;
    el.classList.remove("on"); setTimeout(() => el.remove(), 300);
  }
  /** v7.77: Configurações › Minha conta — conectar/desconectar o Google (só na versão web) */
  async function googleAccount(box) {
    if (!box || (window.VyNative && VyNative.isApp && !gApp())) return;   // v7.78: no app Android também (aba do Chrome)
    googleAppListen();
    let st; try { st = await Api.get("/api/auth/google/status"); } catch (e) { return; }
    if (!st || !st.enabled) return;
    box.innerHTML = '<h3 style="margin-top:24px">Entrar com Google</h3><div class="card"><div class="row"><div><div class="lbl">Conta Google</div><div class="val">' +
      (st.linked ? esc(st.email) + ' <span class="em-tag ok">✓ conectada</span>' : '<span class="muted">não conectada</span>') + "</div></div>" +
      (st.linked ? '<button class="btn sm" id="gUnlink">Desconectar</button>' : '<button class="btn sm primary" id="gLink">Conectar Google</button>') + "</div>" +
      '<p class="muted small" style="margin:6px 0 0">' + (st.linked ? "Você pode entrar com o Google ou com usuário e senha." + (st.createdAccount ? " Conta criada pelo Google: para ter uma senha, saia e use \"Esqueci a senha\"." : "")
        : "Conecte para entrar no VYRON com um clique, sem digitar a senha.") + "</p></div>";
    const l = $("#gLink", box); if (l) l.onclick = async () => { l.disabled = true; try { if (gApp()) { await googleAppStart(true); setTimeout(() => { l.disabled = false; }, 4000); } else { const r = await Api.post("/api/auth/google/link"); location.href = r.url; } } catch (e) { toast(e.message); l.disabled = false; } };
    const u = $("#gUnlink", box); if (u) u.onclick = () => modal("Desconectar o Google", '<p>Depois disso, para entrar você vai usar o usuário (ou e-mail) e a senha.</p><div class="field"><label>Sua senha do VYRON</label><input class="input" id="guPw" type="password" maxlength="72" autocomplete="current-password"></div><div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" }, { text: "Desconectar", cls: "danger", onClick: async b => { await Api.post("/api/auth/google/unlink", { password: $("#guPw", b).value }); toast("Google desconectado.", true); googleAccount(box); } }]);
  }
  // ── v7.15: primeiros passos (primeira vez na versão web; depois em Configurações › 🚀 Primeiros passos) ──
  const STORE_URL = "https://apps.microsoft.com/detail/9NKD5NVW05XS?hl=pt-BR&gl=BR";   // v7.76: endereço novo na Microsoft Store
  const PLAY_URL = "https://play.google.com/store/apps/details?id=br.com.vyronbr.app";   // v7.76: app Android na Google Play
  function welcomeHtml() {
    const step = (n, ico, title, text, btn) => '<div class="wl-step"><div class="wl-n">' + n + '</div><div class="wl-b"><b>' + ico + " " + esc(title) + "</b><p>" + text + "</p>" + (btn || "") + "</div></div>";
    return '<div class="wl">' +
      step(1, "🪐", "Crie o seu servidor", "Um servidor é o lugar da sua turma: canais de texto para conversar e salas de voz para falar, ver a câmera e mostrar a tela. Você é o dono e chama quem quiser.",
        '<div class="wl-row"><input class="input" id="wlName" maxlength="100" placeholder="Servidor de ' + esc(S.me.displayName) + '"><button class="btn primary" data-wl="create">Criar servidor</button></div>') +
      step(2, "🔗", "Recebeu um convite?", "Cole aqui o código ou o link que te mandaram (ex.: <code>abc123</code>) e você entra direto no servidor da pessoa.",
        '<div class="wl-row"><input class="input" id="wlCode" maxlength="80" placeholder="código ou link do convite"><button class="btn" data-wl="join">Entrar</button></div>') +
      step(3, "👥", "Chame os amigos", "Dentro do servidor, clique no nome do servidor › <b>Convidar pessoas</b> e mande o código do convite. Também dá para adicionar amigos em <b>Amigos</b> e conversar no privado.", "") +
      step(4, "💻", "Baixe o app para Windows", "Salas de voz, câmera e transmissão de tela em alta qualidade funcionam no <b>app para Windows</b>. Ele é grátis e está na Microsoft Store (instala e atualiza sozinho).",
        '<div class="wl-row"><a class="btn primary" href="' + STORE_URL + '" target="_blank" rel="noopener">🛍️ Baixar na Microsoft Store</a>' + (window.VyNative && VyNative.isApp ? "" : '<a class="btn" href="' + PLAY_URL + '" target="_blank" rel="noopener">📱 Android na Google Play</a>') + '<a class="btn link" href="/baixar/" target="_blank" rel="noopener">Outras formas (iPhone, Mac, Linux)</a></div>') +
      (S.limits.steam && window.VySteam ? step(5, "🎮", "Mostre os seus jogos", "Conecte a sua Steam para mostrar no perfil o seu nível, os jogos mais jogados e as conquistas.", '<button class="btn" data-wl="steam">Conectar a Steam</button>') : "") +
      "</div>";
  }
  function bindWelcome(box, close) {
    const go = async (fn, btn) => { btn.disabled = true; try { await fn(); close(); } catch (e) { toast(e.message); } finally { btn.disabled = false; } };
    const b = s => box.querySelector('[data-wl="' + s + '"]');
    if (b("create")) b("create").onclick = () => go(async () => {
      const name = ($("#wlName", box).value || "").trim() || "Servidor de " + S.me.displayName;
      const s = await Api.post("/api/servers", { name: name.slice(0, 100) });
      await loadServers(); await openServer(s.id); toast("Servidor criado! Agora chame a sua turma 🎉", true);
    }, b("create"));
    if (b("join")) b("join").onclick = () => go(async () => {
      const code = ($("#wlCode", box).value || "").trim().replace(/^.*(?:convite|\/entrar)\//i, "").replace(/[^a-z0-9]/gi, "").toLowerCase();
      if (!code) throw new Error("Cole o código ou o link do convite.");
      const r = await Api.post("/api/invites/join", { code });
      await loadServers(); await openServer(r.serverId, r.channelType && r.channelType.toLowerCase() === "text" ? r.channelId : null);
      toast("Você entrou no servidor!", true);
    }, b("join"));
    if (b("steam")) b("steam").onclick = () => { close(); openSettings("steam"); };
  }
  function maybeWelcome() {
    if (window.VyNative && VyNative.isApp) return;   // app Android tem o próprio começo
    const k = "vyron.welcome." + S.me.id;
    try { if (localStorage.getItem(k)) return; localStorage.setItem(k, "1"); } catch (e) { return; }
    if (S.servers.length) return;   // já está em algum servidor: não precisa
    const back = modal("Bem-vindo ao VYRON, " + S.me.displayName + "! 🌊", '<p class="muted" style="margin-top:0">Primeiros passos para começar. Dá para ver de novo quando quiser em Configurações › 🚀 Primeiros passos.</p>' + welcomeHtml(),
      [{ text: "Depois", cls: "link" }], { wide: true, cls: "welcome-modal" });
    bindWelcome(back, () => back.remove());
  }

  function voiceInfo(c) {
    const people = S.voice.filter(v => v.channelId === c.id);
    modal("🔊 " + c.name, '<p>As salas de voz, câmera e transmissão de tela funcionam no <b>app para Windows</b>. Na versão web você acompanha quem está na sala e conversa pelos canais de texto.</p>' +
      (people.length ? '<div class="card">' + people.map(v => '<div style="display:flex;align-items:center;gap:8px;margin:4px 0">' + avatar(v.userId, v.name, v.avatarUrl) + esc(v.name) + "</div>").join("") + "</div>" : '<p class="muted">Ninguém na sala agora.</p>'),
      [{ text: "Ok", cls: "primary" }]);
  }

  /** v6.90: Configurações › 🔒 Segurança (app Android) — bloqueio com digital/senha, apps recentes e prints */
  async function securitySection(box) {
    box.innerHTML = "<h3>🔒 Segurança</h3>" + skelBlock(4);
    let st;
    try { st = await VyNative.lockStatus(); } catch (e) { box.innerHTML = '<h3>🔒 Segurança</h3><p class="error-text">' + esc(e.message) + "</p>"; return; }
    const times = [[0, "Na hora (sempre que sair do VYRON)"], [60, "Depois de 1 minuto fora"], [300, "Depois de 5 minutos fora"], [900, "Depois de 15 minutos fora"]];
    const lockCard = !st.available
      ? '<p class="muted" style="margin:0">' + (st.reason === "none" ? "Para usar, cadastre uma digital ou uma senha/PIN/padrão de tela nas configurações do celular." : "Este celular não tem como confirmar quem é você (sem digital nem trava de tela).") + "</p>"
      : '<label class="check"><input type="checkbox" id="lkOn"' + (st.enabled ? " checked" : "") + "> Pedir a digital ou a senha do celular para abrir o VYRON</label>" +
        '<div class="field" style="margin-top:12px"><label>Bloquear de novo</label><select id="lkTime"' + (st.enabled ? "" : " disabled") + ">" +
        times.map(([v, t]) => '<option value="' + v + '"' + (st.timeout === v ? " selected" : "") + ">" + esc(t) + "</option>").join("") + "</select></div>" +
        '<p class="muted small" style="margin:8px 0 0">A sala de voz e as chamadas continuam tocando com o VYRON bloqueado. Para atender uma chamada com o app bloqueado, você desbloqueia antes.</p>';
    box.innerHTML = "<h3>🔒 Segurança</h3>" +
      '<div class="card"><p style="margin-top:0"><b>Bloqueio do app</b></p>' + lockCard + "</div>" +
      '<div class="card"><label class="check"><input type="checkbox" id="lkRecents"' + (st.hideRecents ? " checked" : "") + (st.enabled ? " disabled" : "") + "> Esconder as conversas na lista de apps recentes</label>" +
      '<p class="muted small" style="margin:6px 0 0">' + (st.enabled ? "Com o bloqueio ligado, fica sempre escondido." : "Na troca de apps aparece só o fundo do VYRON.") + "</p></div>" +
      '<div class="card"><label class="check"><input type="checkbox" id="lkShots"' + (st.noScreenshots ? " checked" : "") + "> Não deixar tirar print nem gravar a tela do VYRON</label>" +
      '<p class="muted small" style="margin:6px 0 0">O login, a troca de senha e o pagamento já ficam sempre protegidos. Isto vale para o app todo (outras pessoas na sala continuam podendo ver o que você transmite).</p></div>';
    const cur = () => ({ enabled: !!($("#lkOn", box) && $("#lkOn", box).checked), timeout: +(($("#lkTime", box) || {}).value || st.timeout || 60),
      hideRecents: $("#lkRecents", box).checked, noScreenshots: $("#lkShots", box).checked });
    const apply = async () => {
      try { await VyNative.lockSet(cur()); toast("Segurança: salvo.", true); }
      catch (e) { toast(e.message || "Não confirmado."); }
      securitySection(box);   // mostra o que ficou valendo (ex.: não confirmou a digital → continua como estava)
    };
    for (const id of ["#lkOn", "#lkTime", "#lkRecents", "#lkShots"]) { const el = $(id, box); if (el) el.onchange = apply; }
  }

  /**
   * v6.86 (v6.88: usada também nas Configurações do servidor) — janela com seções (.settings: nav + section).
   * No celular a lista de seções ocupa a tela toda; tocar numa abre a página dela com "‹ Configurações" no topo
   * (antes a lista ficava de um lado e o texto espremido no canto). No PC: lista ao lado, como sempre.
   * Se pedir uma seção (sec), abre direto nela; senão, no celular mostra a lista e no PC a primeira seção (first).
   */
  function sectionNav(back, show, sec, first) {
    const box = $(".settings", back); if (!box) { show(sec || first); return; }
    const modalEl = $(".modal", back); if (modalEl) modalEl.classList.add("settings-modal");
    if (!$(".set-back", box)) { const nav = $("nav", box); if (nav) nav.insertAdjacentHTML("afterend", '<button class="set-back" type="button">‹ Configurações</button>'); }
    const narrow = () => window.matchMedia("(max-width:640px)").matches;
    const top = () => { const body = back.querySelector(".modal-body"); if (body) body.scrollTop = 0; };
    const openPage = k => { show(k); box.classList.add("m-page"); top(); };
    $(".set-back", box).onclick = () => { box.classList.remove("m-page"); top(); };
    $$("nav button", box).forEach(b => b.onclick = () => openPage(b.dataset.sec));
    if (narrow() && !sec) show(first);   // a lista aparece primeiro; a página só ao tocar
    else openPage(sec || first);
  }

  // ── configurações ──────────────────────────────────────────
  function openSettings(sec) {
    const back = modal("Configurações", '<div class="settings"><nav><button data-sec="account">Minha conta</button><button data-sec="profile">Perfil</button><button data-sec="messages">Mensagens</button><button data-sec="voice">🎙️ Voz e áudio</button><button data-sec="notify">Notificações</button>' +
      '<button data-sec="purchases">🛍️ Minhas compras</button><button data-sec="theme">🌊 Aparência</button><button data-sec="look">💎 Visual</button>' + (S.limits.steam && window.VySteam ? '<button data-sec="steam">🎮 Steam</button>' : "") +   // v7.15
      '<button data-sec="welcome">🚀 Primeiros passos</button>' + (window.VyNative && VyNative.canLock ? '<button data-sec="security">🔒 Segurança</button>' : "") + '<button data-sec="help">Ajuda e termos</button>' +
      '<hr style="border:0;border-top:1px solid var(--sep)"><button data-sec="logout" style="color:var(--red)">Sair</button></nav><button class="set-back" type="button">‹ Configurações</button><section id="setSec"></section></div>', [], { wide: true, cls: "settings-modal" });
    const show = s => {
      if (s !== "look") revertThemePreview();   // v6.1: saiu do editor sem salvar → volta ao visual salvo
      $$("nav button", back).forEach(b => b.classList.toggle("active", b.dataset.sec === s));
      const box = $("#setSec", back);
      secure(s === "account", "settings-account");   // v6.90: troca de senha/e-mail na tela
      if (s === "security") { securitySection(box); return; }   // v6.90: só no app
      if (s === "look") { themeEditor(box, back); return; }
      if (s === "steam") { VySteam.settings(box); return; }   // v7.15
      if (s === "purchases") { if (window.VyShop) VyShop.purchases(box); return; }   // v7.31: Minhas compras
      if (s === "welcome") { box.innerHTML = "<h3>🚀 Primeiros passos</h3>" + welcomeHtml(); bindWelcome(box, () => back.remove()); return; }   // v7.15
      if (s === "theme") {   // v7.03: tema Mergulho Cósmico (vale neste aparelho; o visual 💎 personalizado fica por cima)
        const VT = window.VyTheme, cur = VT.base();
        box.innerHTML = '<h3>Aparência</h3><p class="muted" style="margin-top:-8px">Escolha o tema do VYRON neste aparelho.' + (VT.current ? " Você está usando um visual personalizado (💎 Visual): ele fica por cima do tema." : "") + "</p>" +
          '<div class="base-grid">' + VT.BASES.map(b => '<button class="base-card' + (b.id === cur ? " on" : "") + '" data-base="' + b.id + '"><span class="base-sw">' + b.c.map(x => '<i style="background:' + x + '"></i>').join("") + "</span><b>" + esc(b.name) + "</b><small>" + esc(b.sub) + "</small></button>").join("") + "</div>";
        box.querySelectorAll("[data-base]").forEach(btn => btn.onclick = () => { VT.setBase(btn.dataset.base); show("theme"); });
        return;
      }
      if (s === "logout") { box.innerHTML = '<h3>Sair</h3><p class="muted">Encerra a sessão neste navegador.</p><button class="btn danger" id="doLogout">Sair</button>'; $("#doLogout", back).onclick = () => { back.remove(); logout(); }; return; }
      if (s === "account") {
        box.innerHTML = '<h3>Minha conta</h3><div class="card"><div class="row"><div><div class="lbl">Nome de usuário</div><div class="val">' + esc(S.me.username) + '</div></div></div>' +
          '<div class="row"><div><div class="lbl">E-mail</div><div class="val">' + (S.me.email ? esc(S.me.email) : '<span style="color:var(--yellow)">nenhum e-mail cadastrado</span>') +
          (S.me.email ? (S.me.emailIssue ? ' <span class="em-tag bad">⚠ ' + esc(S.me.emailIssueLabel) + "</span>" : S.me.emailConfirmed ? ' <span class="em-tag ok">✓ confirmado</span>' : ' <span class="em-tag">não confirmado</span>') : "") + "</div></div>" +   // v7.16
          (S.me.email && !S.me.emailConfirmed && S.me.emailCanConfirm ? '<button class="btn sm" data-act="resendEmail">Mandar link de confirmação</button>' : "") +
          '<button class="btn sm" id="chEmail">' + (S.me.email ? "Trocar" : "Adicionar") + "</button></div></div>" +
          '<div class="card" id="emailForm" style="display:none"><div class="field"><label>Novo e-mail</label><input class="input" id="em1" type="email" maxlength="254" autocomplete="email"></div>' +
          '<div class="field"><label>Sua senha (para confirmar)</label><input class="input" id="em2" type="password" maxlength="72" autocomplete="current-password"></div><div class="error-text" id="emErr"></div><button class="btn primary" id="emSave">Salvar e-mail</button></div>' +
          '<div id="gAcc"></div>' +   // v7.77: login com Google
          '<h3 style="margin-top:24px">Senha</h3><div class="card"><div class="field"><label>Senha atual</label><input class="input" id="pw1" type="password" maxlength="72" autocomplete="current-password"></div>' +
          '<div class="field"><label>Nova senha</label><input class="input" id="pw2" type="password" maxlength="72" autocomplete="new-password"></div><div class="field"><label>Confirmar nova senha</label><input class="input" id="pw3" type="password" maxlength="72" autocomplete="new-password"></div>' +
          '<div class="error-text" id="pwErr"></div><button class="btn primary" id="pwSave">Trocar senha</button></div>' +
          '<h3 style="margin-top:24px">Sessões</h3><div class="card"><p class="muted" style="margin-top:0">Onde a sua conta está conectada agora. Não reconhece alguma? Encerre e troque a senha.</p><div id="sessList" class="sess-list"><p class="muted">Carregando...</p></div>' +
          '<button class="btn danger" id="logoutAll" style="margin-top:10px">Sair de todos os dispositivos</button></div>' +
          // v6.2: LGPD — acesso/portabilidade e eliminação
          '<h3 style="margin-top:24px">Seus dados (LGPD)</h3><div class="card"><p class="muted" style="margin-top:0">Baixe um arquivo com tudo o que o VYRON guarda sobre você: conta, perfil, servidores, amizades, mensagens, pagamentos e sessões.</p>' +
          '<button class="btn" id="myData">Baixar os meus dados</button></div>' +
          '<div class="card danger-zone"><b>Excluir a conta</b><p class="muted">Apaga e-mail, data de nascimento, perfil, foto, amizades e sessões, e tira você de todos os servidores. As mensagens enviadas ficam para os outros como "usuário excluído". Não dá para desfazer.</p>' +
          '<button class="btn danger" id="delAcc">Excluir a minha conta</button></div>';
        $("#chEmail", back).onclick = () => { const f = $("#emailForm", back); f.style.display = "block"; $("#em1", back).value = S.me.email; $("#em1", back).focus(); };
        $("#emSave", back).onclick = async () => {
          const err = $("#emErr", back); err.textContent = "";
          try { const r = await Api.post("/api/auth/email", { email: $("#em1", back).value.trim(), password: $("#em2", back).value }); S.me.email = r.email; S.me.emailConfirmed = false; S.me.emailIssue = ""; toast(r.confirmSent ? "E-mail salvo. Mandamos um link para confirmar." : "E-mail salvo.", true); show("account"); const bn = $(".banner"); if (bn) bn.remove(); }
          catch (e) { err.textContent = e.message; }
        };
        $("#pwSave", back).onclick = async () => {
          const err = $("#pwErr", back); err.textContent = "";
          if ($("#pw2", back).value !== $("#pw3", back).value) { err.textContent = "As senhas novas não são iguais."; return; }
          try { const r = await Api.post("/api/auth/password", { currentPassword: $("#pw1", back).value, newPassword: $("#pw2", back).value }); Session.save(r, Session.remember); toast("Senha trocada. Os outros dispositivos foram desconectados.", true); if (rt) { rt.stop(); connectRealtime(); } show("account"); }
          catch (e) { err.textContent = e.message; }
        };
        sessionsList($("#sessList", back));
        googleAccount($("#gAcc", back));   // v7.77
        $("#myData", back).onclick = async () => {
          try {
            if (window.VyNative && VyNative.canDirectDownload) { await VyNative.downloadFile({ path: "/api/auth/my-data", name: "vyron-meus-dados-" + S.me.username + ".json", mime: "application/json" }); toast("Baixando para a pasta Downloads…", true); return; }   // v7.62
            const blob = await Api.blob("/api/auth/my-data");
            if (window.VyNative && VyNative.canSave) { await saveInApp(blob, "vyron-meus-dados-" + S.me.username + ".json"); return; }   // v6.81
            const a = document.createElement("a"); a.href = URL.createObjectURL(blob); a.download = "vyron-meus-dados-" + S.me.username + ".json";
            document.body.appendChild(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(a.href), 5000);
            toast("Arquivo baixado.", true);
          } catch (e) { toast(e.message); }
        };
        $("#delAcc", back).onclick = () => {
          const m = modal("Excluir a minha conta", '<p>Isto <b>não pode ser desfeito</b>. Seus dados pessoais são apagados agora e você sai de todos os servidores. Se for dono de algum servidor, exclua-o antes.</p>' +
            '<div class="field"><label>Sua senha</label><input class="input" id="daPw" type="password" maxlength="72" autocomplete="current-password"></div>' +
            '<div class="field"><label>Digite <b>EXCLUIR</b> para confirmar</label><input class="input" id="daOk" maxlength="10" autocomplete="off"></div><div class="error-text"></div>',
            [{ text: "Cancelar", cls: "link" }, { text: "Excluir para sempre", cls: "danger", onClick: async b => {
              await Api.post("/api/auth/delete", { password: $("#daPw", b).value, confirm: $("#daOk", b).value.trim() });
              back.remove(); logout("A sua conta foi excluída.");
            } }]);
          return m;
        };
        $("#logoutAll", back).onclick = async () => { if (!await confirmBox("Sair de todos os dispositivos", "Todos os apps e navegadores conectados à sua conta vão sair.", "Sair de todos", true)) return; try { await Api.post("/api/auth/logout-all"); } catch (e) {} back.remove(); logout("Você saiu de todos os dispositivos."); };
        return;
      }
      if (s === "profile") {
        box.innerHTML = '<h3>Perfil</h3><div class="card" style="display:flex;gap:16px;align-items:center">' + avatar(S.me.id, S.me.displayName, S.me.avatarUrl).replace('class="av ', 'id="pfAv" style="width:80px;height:80px;font-size:28px;background:' + color(S.me.id) + '" class="av ') +
          '<div style="display:flex;gap:8px;flex-wrap:wrap"><button class="btn primary sm" id="avUp">Trocar foto</button>' + (S.me.avatarUrl ? '<button class="btn sm" id="avDel">Remover</button>' : "") + '<input type="file" id="avFile" accept="image/png,image/jpeg,image/gif,image/webp" class="hidden"></div></div>' +
          '<div class="field"><label>Nome de exibição</label><input class="input" id="pfName" maxlength="40" value="' + esc(S.me.displayName) + '"></div>' +
          '<div class="field"><label>Sobre mim</label><textarea class="input" id="pfBio" maxlength="300">' + esc(S.me.bio || "") + "</textarea></div>" +
          '<div class="field"><label>Status</label><select class="input" id="pfSt">' + [["Online", "Disponível"], ["Away", "Ausente"], ["Busy", "Não perturbe"], ["Offline", "Invisível"]].map(([v, t]) => '<option value="' + v + '"' + (S.me.status === v ? " selected" : "") + ">" + t + "</option>").join("") + "</select></div>" +
          '<div class="error-text" id="pfErr"></div><button class="btn primary" id="pfSave">Salvar</button>' +
          // v6.78: quem pode mandar pedido de amizade
          '<h3 style="margin-top:24px">Pedidos de amizade</h3><div class="card"><div class="field" style="margin:0"><label>Quem pode me enviar pedido de amizade</label><select class="input" id="pfFr" disabled>' +
          [["all", "Todo mundo"], ["mutual", "Só quem tem amigos ou servidores em comum comigo"], ["none", "Ninguém (só eu mando pedidos)"]].map(([v, t]) => '<option value="' + v + '">' + t + "</option>").join("") + "</select></div></div>";
        Api.get("/api/social/me/privacy").then(r => { const sl = $("#pfFr", back); if (sl) { sl.value = r.friendRequests || "all"; sl.disabled = false; } }).catch(() => {});
        $("#pfFr", back).onchange = async e => { try { await Api.put("/api/social/me/privacy", { friendRequests: e.target.value }); toast("Preferência salva.", true); } catch (ex) { toast(ex.message); } };
        $("#avUp", back).onclick = () => $("#avFile", back).click();
        $("#avFile", back).onchange = async e => {
          const f = e.target.files[0]; if (!f) return;
          if (f.size > S.limits.maxImageMB * 1048576) { toast("Imagem maior que " + S.limits.maxImageMB + " MB."); return; }
          const form = new FormData(); form.append("file", f, f.name);
          try { const r = await Api.upload("/api/social/me/avatar", form); S.me.avatarUrl = (r && r.avatarUrl) || S.me.avatarUrl; renderUserbar(); show("profile"); toast("Foto atualizada.", true); } catch (ex) { toast(ex.message); }
        };
        const del = $("#avDel", back); if (del) del.onclick = async () => { try { await Api.del("/api/social/me/avatar"); S.me.avatarUrl = ""; renderUserbar(); show("profile"); } catch (ex) { toast(ex.message); } };
        $("#pfSave", back).onclick = async () => {
          const err = $("#pfErr", back); err.textContent = "";
          const body = { displayName: $("#pfName", back).value.trim(), bio: $("#pfBio", back).value, avatarUrl: S.me.avatarUrl, status: $("#pfSt", back).value };
          try {
            await Api.put("/api/social/me", body);
            Object.assign(S.me, { displayName: body.displayName || S.me.username, bio: body.bio, status: body.status });
            if (rt) rt.invoke("SetPresence", body.status).catch(() => {});
            renderUserbar(); toast("Perfil salvo.", true);
          } catch (e) { err.textContent = e.message; }
        };
        return;
      }
      if (s === "messages") {
        const opts = [[0, "Nunca (ficam até alguém apagar)"], [60, "1 hora"], [1440, "1 dia"], [10080, "1 semana"]];
        const sel = (id, v) => '<select class="input" id="' + id + '">' + opts.map(([m, t]) => '<option value="' + m + '"' + (+v === m ? " selected" : "") + ">" + t + "</option>").join("") + "</select>";
        box.innerHTML = '<h3>Mensagens temporárias</h3><div class="card"><p style="margin-top:0">As mensagens que <b>você</b> enviar a partir de agora somem sozinhas depois do tempo escolhido (para todo mundo). Vale neste navegador.</p>' +
          '<div class="field"><label>Em canais de servidores</label>' + sel("exC", prefs.expireChannel) + '</div><div class="field"><label>Em mensagens diretas</label>' + sel("exD", prefs.expireDm) + "</div></div>" +
          '<h3>Prévia de links</h3><div class="card"><label class="check"><input type="checkbox" id="lpOn"' + (prefs.noEmbeds ? "" : " checked") + '> Mostrar a prévia (título, descrição e imagem) dos links nas conversas</label></div>';   // v7.01
        const upd = () => { prefs.expireChannel = +$("#exC", back).value; prefs.expireDm = +$("#exD", back).value; savePrefs(); toast("Preferência salva.", true); };
        $("#exC", back).onchange = upd; $("#exD", back).onchange = upd;
        $("#lpOn", back).onchange = e => { prefs.noEmbeds = !e.target.checked; savePrefs(); renderMessages(true); toast("Preferência salva.", true); };
        return;
      }
      if (s === "help") {
        // v6.7: instalar a versão web como app (celular, Mac, Linux, Windows)
        const inApp = !!(window.VyNative && VyNative.isApp);   // v6.81: app Android
        const standalone = inApp || window.matchMedia && matchMedia("(display-mode: standalone)").matches || navigator.standalone;
        const ios = /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
        const inst = inApp ? '<p style="color:var(--green);margin:0">✔ Você está usando o app do VYRON para Android' + (VyNative.appVersion ? " (versão " + esc(VyNative.appVersion) + ")" : "") + ".</p>" +
            (VyNative.canLock ? "" : '<p class="muted small" style="margin:6px 0 0">Existe uma versão mais nova do app com bloqueio por digital e vibração. Instale o APK novo para ter tudo.</p>')   // v6.91
          : standalone ? '<p style="color:var(--green);margin:0">✔ Você está usando o VYRON instalado.</p>'
          : installPrompt ? '<button class="btn primary" id="pwaInstall">📲 Instalar o VYRON neste aparelho</button>'
          : ios ? '<p class="muted" style="margin:0">No iPhone/iPad: abra no <b>Safari</b>, toque em <b>Compartilhar</b> (□↑) e em <b>Adicionar à Tela de Início</b>.</p>'
          : '<p class="muted" style="margin:0">No Chrome ou Edge: clique no ícone de instalar na barra de endereço (ou menu ⋮ → <b>Instalar VYRON</b>).</p>';
        box.innerHTML = '<h3>Ajuda e termos</h3><div class="card"><p style="margin-top:0">Use o VYRON como um app, com ícone próprio, sem abrir o navegador.</p>' + inst + '</div>' +
          '<div class="card"><p style="margin-top:0">Guia completo das funções, atalhos e como criar bots e webhooks.</p><a class="btn primary" href="/ajuda/" target="_blank" rel="noopener">Abrir a Central de ajuda</a></div>' +
          '<div class="card"><p style="margin-top:0">Regras de uso e como cuidamos dos seus dados (LGPD).</p><a class="btn" href="/termos/" target="_blank" rel="noopener">Ler os Termos de uso</a></div>';
        if (inApp) {   // v6.85: diagnóstico da sala/transmissão para mandar ao suporte (o celular não tem console)
          box.insertAdjacentHTML("beforeend", '<div class="card"><p style="margin-top:0"><b>Diagnóstico da conexão</b></p><p class="muted small" style="margin:0 0 10px">Use durante a sala de voz ou a transmissão da tela quando algo travar, e mande o texto para o suporte. Não tem senha nem mensagens.</p><button class="btn sm" id="diagBtn">Ver diagnóstico</button></div>');
          const db = $("#diagBtn", back);
          if (db) db.onclick = () => {
            const c = navigator.connection || {};
            const d = { app: navigator.userAgent.match(/VYRON-Android\/[\d.]+/) ? navigator.userAgent.match(/VYRON-Android\/[\d.]+/)[0] : "", hora: new Date().toISOString(),
              rede: { tipo: c.effectiveType || "", download_mbps: c.downlink || "", rtt_ms: c.rtt || "", economia: !!c.saveData }, servidor: S.rtState || "",
              sala: window.VyVoice ? VyVoice.diag() : null, tela: VyNative.screenStats ? VyNative.screenStats() : null };
            const txt = JSON.stringify(d, null, 2);
            modal("Diagnóstico", '<pre style="white-space:pre-wrap;font-size:12px;max-height:50vh;overflow:auto;user-select:text">' + esc(txt) + "</pre>",
              [{ text: "Fechar", cls: "link" }, { text: "Copiar", cls: "primary", onClick: async () => { try { await navigator.clipboard.writeText(txt); toast("Copiado.", true); } catch (e) { toast("Não deu para copiar: segure o texto e copie."); } return false; } }]);
          };
        }
        const ib = $("#pwaInstall", back);
        if (ib) ib.onclick = async () => { const p = installPrompt; installPrompt = null; try { p.prompt(); const r = await p.userChoice; if (r && r.outcome === "accepted") toast("VYRON instalado!", true); } catch (e) {} show("help"); };
        return;
      }
      if (s === "voice") {   // v7.0: microfone, saída, sensibilidade, IA de ruído, eco e aperte para falar (audiokit.js)
        if (window.VyAudio) VyAudio.renderSettings(box, { toast }); else box.innerHTML = "<h3>Voz e áudio</h3><p class='muted'>Recarregue a página.</p>";
        return;
      }
      if (s === "notify") {
        if (window.VyNative && VyNative.isApp) {   // v6.82: app Android — avisos pelo sistema do Android (Firebase)
          const sounds = '<div class="card"><label class="check"><input type="checkbox" id="sndOn"' + (window.VySound && VySound.enabled ? " checked" : "") + "> Sons com o app aberto (notificação, entrar/sair da sala, aviso de sala)</label></div>";
          // v6.88: vibração leve ao tocar (a do próprio Android — se a "vibração ao tocar" do celular estiver desligada, não vibra)
          const haptics = !VyNative.canHaptic ? "" : '<div class="card"><label class="check"><input type="checkbox" id="hpOn"' + (VyNative.hapticsOn() ? " checked" : "") + "> Vibração leve ao tocar (entrar na sala, mutar, enviar, desligar)</label></div>";   // v6.91: só com o APK que vibra
          // v6.96: voz nativa (teste) — só com o APK que tem
          const nvoice = !VyNative.canNativeVoice ? "" : '<div class="card"><label class="check"><input type="checkbox" id="nvOn"' + (VyNative.nativeVoice.chosen ? " checked" : "") + (VyNative.nativeVoice.server ? "" : " disabled") + "> Voz nativa — o microfone e o som das chamadas e salas pelo Android, não pelo navegador do app</label>" +
            (!VyNative.nativeVoice.server ? '<p class="muted small">Ainda desligada pela equipe do VYRON para todos.</p>' : VyNative.nativeVoice.crashedAt && !VyNative.nativeVoice.chosen ? '<p class="small" style="color:var(--yellow)">Desligada sozinha neste celular porque o app fechou enquanto ela ligava.</p>' : "") +
            '<p class="muted small">Menos bateria e som mais estável com a tela desligada e no Bluetooth. Vale a partir da próxima vez que entrar numa sala. Se algo der errado, desligue aqui.</p></div>';
          // v7.59: telas nativas (login, servidores, canais e chat feitos para o Android)
          const nui = !(VyNative.nativeUi && VyNative.nativeUi.can) ? "" : '<div class="card"><label class="check"><input type="checkbox" id="nuOn"' + (VyNative.nativeUi.on ? " checked" : "") + "> Telas nativas (beta) — servidores, canais e chat feitos para o Android, mais rápidos e leves</label>" +
            '<p class="muted small">Conversas diretas, salas de voz, configurações e o resto continuam por aqui por enquanto (abrem sozinhos quando você toca). Se algo der errado, desligue aqui ou no ⋮ das telas nativas.</p></div>';
          box.innerHTML = '<h3>Notificações e som</h3><div class="card">' + skelBlock(2) + "</div>" + (VyNative.calls && VyNative.calls.can ? '<div class="card" id="callReady">' + skelBlock(2) + "</div>" : "") + nui + sounds + haptics + nvoice;
          const nu = $("#nuOn", back); if (nu) nu.onchange = async () => { await VyNative.nativeUi.set(nu.checked); toast(nu.checked ? "Telas nativas ligadas." : "Telas nativas desligadas: o app usa estas telas.", true); if (nu.checked) VyNative.nativeUi.open().catch(() => {}); };
          if (VyNative.calls && VyNative.calls.can) callReadyCard($("#callReady", box), () => show("notify"));   // v7.42
          const nv = $("#nvOn", back); if (nv) nv.onchange = () => { VyNative.nativeVoice.setEnabled(nv.checked); toast(nv.checked ? "Voz nativa ligada: vale ao entrar na próxima sala." : "Voz nativa desligada: vale ao entrar na próxima sala.", true); };
          const so = $("#sndOn", back); if (so) so.onchange = () => { if (window.VySound) { VySound.enabled = so.checked; if (so.checked) VySound.play("notify"); } };
          const hp = $("#hpOn", back); if (hp) hp.onchange = () => { VyNative.setHaptics(hp.checked); if (hp.checked) VyNative.haptic("confirm"); };
          (async () => {
            const card = $(".card", box); if (!card) return;
            const avail = await VyNative.pushAvailable();
            let srv = false; try { srv = !!(await Api.get("/api/push/app")).enabled; } catch (e) {}
            const on = appPushOn();
            card.innerHTML = '<p style="margin-top:0"><b>Avisos com o app fechado</b></p><p class="muted small" style="margin:0 0 10px">Mensagens diretas, menções, chamadas e salas de voz (conforme o aviso de sala de cada servidor). Com o VYRON aberto na tela, o aviso não aparece — o próprio app avisa.</p>' +
              (!avail ? '<p class="muted small" style="margin:0">Esta versão do app foi gerada sem os avisos. Atualize o app.</p>'
                : !srv ? '<p class="muted small" style="margin:0">Os avisos do app ainda não foram ligados no servidor do VYRON.</p>'
                : on ? '<p style="color:var(--green);margin:0 0 10px">✔ Ligados neste celular.</p><button class="btn sm" id="apTest">Mandar um teste</button> <button class="btn sm danger" id="apOff">Desligar</button>'
                : '<button class="btn primary sm" id="apOn">Ligar neste celular</button>') +
              (avail && srv ? '<p class="muted small" style="margin:10px 0 0">Para escolher quais tipos tocam (mensagens, chamadas, salas): Configurações do Android › Apps › VYRON › Notificações.</p>' : "");
            const b1 = $("#apOn", card); if (b1) b1.onclick = async () => { b1.disabled = true; try { await appPushEnable(true); toast("Avisos ligados neste celular.", true); } catch (e) { toast(e.message); } show("notify"); };
            const b2 = $("#apOff", card); if (b2) b2.onclick = async () => { await appPushDisable(); toast("Avisos desligados neste celular.", true); show("notify"); };
            const b3 = $("#apTest", card); if (b3) b3.onclick = async () => { try { await Api.post("/api/push/test"); toast("Teste enviado. Feche o app para ver o aviso.", true); } catch (e) { toast(e.message); } };
          })();
          return;
        }
        const perm = "Notification" in window ? Notification.permission : "unsupported";
        box.innerHTML = '<h3>Notificações</h3><div class="card"><p style="margin-top:0">Avisos do navegador quando alguém te mencionar ou mandar mensagem direta com esta aba em segundo plano.</p>' +
          (perm === "granted" ? '<p style="color:var(--green)">✔ Ligadas neste navegador.</p>' : perm === "denied" ? '<p class="muted">Bloqueadas nas configurações do navegador para este site.</p>' : perm === "unsupported" ? '<p class="muted">Este navegador não tem notificações.</p>' : '<button class="btn primary" id="nfOn">Ligar notificações</button>') + "</div>";
        const b = $("#nfOn", back); if (b) b.onclick = async () => { try { await Notification.requestPermission(); } catch (e) {} show("notify"); };
        // v6.22: push (celular e navegador fechado) e sons
        const ps = pushSupported(), pOn = pushOn();
        box.insertAdjacentHTML("beforeend", '<div class="card"><b>Celular e navegador fechado</b><p class="muted small" style="margin:6px 0 10px">Avisos de sala de voz mesmo com o VYRON fechado (Android, Windows, Mac; no iPhone, com o VYRON na Tela de Início).</p>' +
          (pOn ? '<p style="color:var(--green);margin:0 0 10px">✔ Ligadas neste aparelho.</p><button class="btn sm" id="psTest">Mandar um teste</button> <button class="btn sm danger" id="psOff">Desligar</button>'
               : '<button class="btn primary sm" id="psOn"' + (ps || /iPhone|iPad/.test(navigator.userAgent) ? "" : " disabled") + ">Ligar neste aparelho</button>" + (ps ? "" : '<p class="muted small">' + (/iPhone|iPad/.test(navigator.userAgent) ? "No iPhone: Safari › Compartilhar › Adicionar à Tela de Início, e abra o VYRON por lá." : "Este navegador não tem notificações push.") + "</p>")) +
          '</div><div class="card"><label class="check"><input type="checkbox" id="sndOn"' + (window.VySound && VySound.enabled ? " checked" : "") + "> Sons (notificação, entrar/sair da sala, aviso de sala)</label>" +
          '<p class="muted small" style="margin:6px 0 0">O toque de chamada recebida continua tocando. Os sons são escolhidos pela equipe do VYRON.</p></div>');
        const on1 = $("#psOn", back); if (on1) on1.onclick = async () => { on1.disabled = true; try { await pushEnable(); toast("Notificações ligadas neste aparelho.", true); } catch (e) { toast(e.message); } show("notify"); };
        const off1 = $("#psOff", back); if (off1) off1.onclick = async () => { await pushDisable(); toast("Notificações desligadas neste aparelho.", true); show("notify"); };
        const t1 = $("#psTest", back); if (t1) t1.onclick = async () => { try { await Api.post("/api/push/test"); toast("Teste enviado: deve chegar em alguns segundos.", true); } catch (e) { toast(e.message); } };
        const sn = $("#sndOn", back); if (sn) sn.onchange = () => { if (window.VySound) { VySound.enabled = sn.checked; if (sn.checked) VySound.play("notify"); } };
      }
    };
    sectionNav(back, show, sec, "account");   // v6.86/v6.88
    // v6.1: fechou as configurações no meio de uma prévia → volta ao visual salvo (v6.90: e a proteção da tela da conta)
    const gone = new MutationObserver(() => { if (!back.isConnected) { gone.disconnect(); revertThemePreview(); secure(false, "settings-account"); } });
    gone.observe(document.body, { childList: true });
  }

  // ── v6.2: sessões (aparelhos conectados) ──
  async function sessionsList(box) {
    let list;
    try { list = await Api.get("/api/auth/sessions"); } catch (e) { box.innerHTML = '<p class="error-text">' + esc(e.message) + "</p>"; return; }
    if (!list.length) { box.innerHTML = '<p class="muted">Nenhuma sessão registrada ainda (as sessões aparecem a partir da versão 6.2).</p>'; return; }
    box.innerHTML = list.map(s => '<div class="sess' + (s.current ? " cur" : "") + '"><div class="ic">' + (s.client === "web" ? "🌐" : "🖥️") + '</div><div class="tx"><b>' + esc(s.device || s.client) + "</b>" + (s.current ? ' <span class="tag">esta sessão</span>' : "") +
      '<small>' + esc(s.client === "web" ? "Versão web" : "App " + s.client.replace(/^app\s*/, "")) + " • rede " + esc(s.ipPrefix || "?") + " • ativa em " + esc(fmtDate(s.lastSeenAt)) + " • entrou em " + esc(fmtDate(s.createdAt, false)) + "</small></div>" +
      '<button class="btn sm' + (s.current ? "" : " danger") + '" data-end="' + esc(s.id) + '">' + (s.current ? "Sair" : "Encerrar") + "</button></div>").join("");
    $$("[data-end]", box).forEach(b => b.onclick = async () => {
      const cur = list.find(x => x.id === b.dataset.end && x.current);
      try { await Api.del("/api/auth/sessions/" + encodeURIComponent(b.dataset.end)); } catch (e) { toast(e.message); return; }
      if (cur) { const mb = box.closest(".modal-back"); if (mb) mb.remove(); logout("Você saiu."); return; }
      toast("Sessão encerrada.", true); sessionsList(box);
    });
  }

  // ── v6.1: visual Premium (cores e fonte, salvo na conta; o mesmo do app) ──
  let themePreviewing = false;
  async function loadTheme() {
    try { S.theme = await Api.get("/api/me/theme"); window.VyTheme.use(S.theme.active); } catch (e) { /* servidor antigo */ }
  }
  function revertThemePreview() {
    if (!themePreviewing) return;
    themePreviewing = false;
    window.VyTheme.apply(S.theme ? S.theme.active : null);
  }
  async function themeEditor(box, back) {
    box.innerHTML = '<h3>💎 Visual personalizado</h3>' + skelBlock(4);
    await loadTheme();
    const T = S.theme, VT = window.VyTheme;
    if (!T) { box.innerHTML = '<h3>💎 Visual personalizado</h3><p class="muted">O servidor ainda não tem o visual personalizado.</p>'; return; }
    const cur = getComputedStyle(document.documentElement);
    const start = T.theme || T.presets[0] || { id: "vyron", colors: {}, font: "" };
    let draft = { preset: start.preset || start.id || "custom", colors: Object.assign({}, start.colors), font: start.font || "" };
    VT.KEYS.forEach(k => { if (!/^#[0-9a-f]{6}$/i.test(draft.colors[k] || "")) draft.colors[k] = (cur.getPropertyValue({ bg: "--bg", panel: "--panel", rail: "--rail", input: "--input", text: "--text", textNormal: "--text-normal", muted: "--muted", accent: "--accent", link: "--link" }[k]) || "#000000").trim(); });
    const mock = c => '<span class="th-mock" style="background:' + c.bg + '"><i style="background:' + c.rail + '"></i><i class="p" style="background:' + c.panel + '"><u style="background:' + c.muted + '"></u><u class="on" style="background:' + c.accent + '"></u><u style="background:' + c.muted + '"></u></i>' +
      '<b><u style="background:' + c.text + '"></u><u class="w" style="background:' + c.textNormal + '"></u><u style="background:' + c.text + '"></u><u class="w" style="background:' + c.link + '"></u><s style="background:' + c.input + '"></s></b></span>';
    box.innerHTML = '<h3>💎 Visual personalizado</h3>' +
      '<p class="muted" style="margin-top:-8px">Troque as cores e a fonte do VYRON. Fica salvo na sua conta e vale aqui e no app para Windows. As mudanças aparecem na hora — só ficam se você salvar.</p>' +
      (T.allowed ? "" : '<div class="note warn">' + (T.plansOn ? 'Pode experimentar à vontade. <b>Salvar o visual é do Premium.</b> <a id="thPlans">Ver planos 💎</a>' : "O visual personalizado está desligado no momento.") + "</div>") +
      '<div class="th-presets">' + T.presets.map(p => '<button class="th-card" data-p="' + esc(p.id) + '">' + mock(p.colors) + "<span class='nm'>" + esc(p.name) + "</span><small>" + esc(p.subtitle) + "</small></button>").join("") + "</div>" +
      '<div class="th-grid">' + VT.KEYS.map((k, i) => '<label class="th-row"><span>' + esc(VT.LABELS[i]) + '</span><input type="color" data-k="' + k + '"><input class="input th-hex" data-h="' + k + '" maxlength="7" spellcheck="false"></label>').join("") + "</div>" +
      '<div class="field" style="max-width:320px;margin-top:12px"><label>Fonte</label><select id="thFont">' + T.fonts.map(f => '<option value="' + esc(f) + '">' + (f ? esc(f) : "Padrão do VYRON") + "</option>").join("") + "</select></div>" +
      '<div class="error-text" id="thErr"></div>' +
      '<div class="th-actions"><button class="btn primary" id="thSave">' + (T.allowed ? "Salvar visual" : T.plansOn ? "💎 Ver planos" : "Indisponível") + '</button>' +
      (T.theme ? '<button class="btn" id="thReset">Voltar ao padrão</button>' : "") + '<button class="btn link" id="thUndo">Desfazer</button></div>';
    const err = $("#thErr", box), save = $("#thSave", box);
    if (!T.allowed && !T.plansOn) save.disabled = true;
    const sync = (preview = true) => {
      VT.KEYS.forEach(k => { $('[data-k="' + k + '"]', box).value = draft.colors[k]; const h = $('[data-h="' + k + '"]', box); if (document.activeElement !== h) h.value = draft.colors[k]; });
      $("#thFont", box).value = draft.font;
      $$(".th-card", box).forEach(c => c.classList.toggle("on", c.dataset.p === draft.preset));
      const p = VT.problem(draft.colors);
      err.textContent = p ? p + " Escolha cores mais diferentes entre texto e fundo." : "";
      if (T.allowed) save.disabled = !!p;
      if (!preview) return;   // abriu o editor: a página continua com o visual salvo até a pessoa mexer
      themePreviewing = true;
      VT.apply(draft);
    };
    $$(".th-card", box).forEach(c => c.onclick = () => { const p = T.presets.find(x => x.id === c.dataset.p); if (!p) return; draft = { preset: p.id, colors: Object.assign({}, p.colors), font: p.font || "" }; sync(); });
    $$("[data-k]", box).forEach(inp => inp.oninput = () => { draft.colors[inp.dataset.k] = inp.value.toLowerCase(); draft.preset = "custom"; sync(); });
    $$("[data-h]", box).forEach(inp => inp.oninput = () => {
      let v = inp.value.trim().toLowerCase(); if (v && v[0] !== "#") v = "#" + v;
      const ok = /^#[0-9a-f]{6}$/.test(v); inp.classList.toggle("bad", !ok && v.length >= 7);
      if (ok) { draft.colors[inp.dataset.h] = v; draft.preset = "custom"; sync(); }
    });
    $("#thFont", box).onchange = e => { draft.font = e.target.value; sync(); };
    $("#thUndo", box).onclick = () => { const s0 = T.theme || T.presets[0]; draft = { preset: s0.preset || s0.id, colors: Object.assign({}, s0.colors), font: s0.font || "" }; sync(); };
    const pl = $("#thPlans", box); if (pl) pl.onclick = () => { back.remove(); openPremium(); };
    save.onclick = async () => {
      if (!T.allowed) { back.remove(); openPremium(); return; }
      err.textContent = ""; save.classList.add("busy");
      try {
        const r = await Api.put("/api/me/theme", draft);
        S.theme.theme = r.theme; S.theme.active = r.active; themePreviewing = false; VT.use(r.active);
        toast("Visual salvo. No app para Windows ele aparece ao reiniciar.", true); themeEditor(box, back);
      } catch (e) { err.textContent = e.message; }
      finally { save.classList.remove("busy"); }
    };
    const rs = $("#thReset", box); if (rs) rs.onclick = async () => {
      try { await Api.del("/api/me/theme"); themePreviewing = false; await loadTheme(); toast("Voltou ao visual padrão.", true); themeEditor(box, back); } catch (e) { toast(e.message); }
    };
    sync(false);
  }

  // ── cliques ────────────────────────────────────────────────
  function msgOf(el) {
    const n = el.closest(".msg"); if (!n) return null;
    const id = +n.dataset.id;
    if (el.closest("#thread") && S.thread) return S.thread.root.id === id ? S.thread.root : S.thread.messages.find(m => m.id === id) || null;
    return S.byId.get(id) || null;
  }
  async function globalClick(e) {
    const t = e.target;
    if (picker && !t.closest(".picker") && !t.closest('[data-act="pick"],[data-act="emoji"]')) closePicker();
    if (ctx && !t.closest(".ctx")) closeCtx();
    const sp = t.closest(".spoiler"); if (sp) { sp.classList.add("shown"); return; }
    const yt = t.closest(".lp[data-yt] .lp-media, .lp[data-yt] .lp-thumb"); if (yt) { e.preventDefault(); playYoutube(yt.closest(".lp")); return; }   // v7.38
    const img = t.closest("img.att-img"); if (img && img.dataset.state === "ok" && img.src.startsWith("blob:")) {
      // v6.11: abre já com a miniatura e troca pela original quando ela chegar
      const tmp = tempAtt(img.dataset.att);   // v7.70: foto temporária — no app Android, sem print enquanto aberta (v7.83: "salvar imagem" liberado)
      const lb = document.createElement("div"); lb.className = "lightbox" + (tmp ? " temp" : ""); lb.innerHTML = '<img alt="" src="' + esc(img.src) + '">';
      if (tmp && window.VyNative && VyNative.secure) VyNative.secure(true, "temp-media");
      lb.onclick = () => { lb.remove(); if (tmp && window.VyNative && VyNative.secure) VyNative.secure(false, "temp-media"); }; document.body.appendChild(lb);
      attUrl(img.dataset.att, img.dataset.scope || "c", false).then(u => { const big = lb.querySelector("img"); if (big && lb.isConnected) big.src = u; }).catch(() => {});
      return; }
    const mt = t.closest(".mt[data-mt]"); if (mt && !t.closest(".ctx")) { const w = userOfEl(mt); if (w) { userMenu(w.uid, e.clientX, e.clientY); return; } }   // v7.36: clicar na @menção
    const a = t.closest("[data-act]"); if (!a) return;
    const act = a.dataset.act;
    const inThread = !!a.closest("#thread");
    switch (act) {
      case "home": openHome(); break;
      case "tabServers": tabServers(); break;    // v6.89
      case "tabDms": tabDms(); break;            // v6.89
      case "tabActivity": openActivity(); break; // v6.89
      case "act": openActivityItem(a.dataset); break;   // v6.89
      case "inbox": openInbox(); break;   // v6.3
      case "dmCall": if (window.VyCall && S.dm) window.VyCall.start(S.dm, false); break;   // v6.8: chamada de DM na web
      case "dmVideo": if (window.VyCall && S.dm) window.VyCall.start(S.dm, true); break;
      case "server": {   // v6.6: servidor da sala de voz em que você está → volta para a sala
        const sid = +a.dataset.id, vv = window.VyVoice;
        if (vv && vv.channelId && vv.serverId === sid) { if (S.serverId === sid) vv.show(); else openServer(sid).then(() => vv.show()); }
        else openServer(sid);
        break;
      }
      case "addServer": addServer(); break;
      case "premium": openPremium(); break;   // v6.0
      case "arsenal": openArsenal(); break;   // v7.04
      case "games": openGames(null, a.dataset.room ? +a.dataset.room : null); break;   // v7.43
      case "serverMenu": serverMenu(a); break;
      case "channel": openChannel(+a.dataset.id); break;
      case "feedback": openFeedback(); break;   // v6.18
      case "voice": { const c = S.channels.find(x => x.id === +a.dataset.id); if (c) { if (window.VyVoice) window.VyVoice.open(c); else voiceInfo(c); } break; }
      case "pins": openPins(); break;
      case "closeSidePanel": closeSidePanel(); break;
      case "searchPage": runSearch(S.lastSearch || "", +a.dataset.skip); break;
      case "result": { const cid = +a.dataset.cid, mid = +a.dataset.id; if (S.dmId || cid === S.channelId) jumpTo(mid); else openChannel(cid, mid); break; }
      case "unpin": try { await setPinned({ id: +a.dataset.id, dm: !!S.dmId }, false); openPins(); } catch (ex) { toast(ex.message); } break;
      case "msgMenu": { const m = msgOf(a); if (m) { const r = a.getBoundingClientRect(); messageMenu(m, r.left - 150, r.bottom + 4, inThread); } break; }
      case "newChannel": newChannel(a.dataset.cat || null); break;
      case "friends": openFriends(); break;   // v6.97
      case "homeAdd": openFriends("add"); break;
      case "homePerson": { const dm = S.dms.find(x => x.id === +a.dataset.dm); if (dm) await openDm(dm); else { try { await dmWith(+a.dataset.uid); } catch (ex) { toast(ex.message); } } break; }
      case "homeOpen": openHomeItem(a.dataset); break;
      case "dm": { const d = S.dms.find(x => x.id === +a.dataset.id); if (d) openDm(d); break; }
      case "ftab": S.friendsTab = a.dataset.tab; renderFriends(); break;
      case "fsearch": searchUsers(); break;
      case "frequest": try { a.disabled = true; const r = await Api.post("/api/social/friends/request", { userId: +a.dataset.uid }); toast(r && r.status === "Accepted" ? "Agora vocês são amigos!" : "Pedido enviado.", true); refreshFriendsView(); } catch (ex) { a.disabled = false; toast(ex.message); } break;
      case "fcancel": try { await Api.del("/api/social/friends/" + a.dataset.uid); toast("Pedido cancelado.", true); refreshFriendsView(); } catch (ex) { toast(ex.message); } break;
      case "faccept": case "freject": try { await Api.post("/api/social/friends/" + a.dataset.id + "/action", { action: act === "faccept" ? "accept" : "reject" }); refreshFriendsView(); } catch (ex) { toast(ex.message); } break;
      case "dmWith": try { await dmWith(+a.dataset.uid); } catch (ex) { toast(ex.message); } break;
      case "settings": openSettings(a.dataset.sec); break;
      case "resendEmail": resendEmail(); break;   // v7.16
      case "hideEmailBanner": S.emailBannerHidden = true; $$(".banner").forEach(b => { if (b.querySelector('[data-act="resendEmail"]')) b.remove(); }); break;
      case "user": case "vuser": userMenu(+a.dataset.uid, e.clientX, e.clientY, { name: a.dataset.name }); break;   // v7.36: clique abre o menu da pessoa (o perfil é o 1º item)
      case "toggleMembers": { const m = $("#members"); if (m) { m.classList.toggle("hidden"); m.dataset.off = m.classList.contains("hidden") ? "1" : ""; } break; }
      case "toggleSide": $("#app").classList.toggle("show-side"); break;
      case "closeSide": $("#app").classList.remove("show-side"); break;
      case "attach": $("#file").click(); break;
      case "voiceRec": recordVoice(); break;   // v6.21
      case "emoji": if (picker) closePicker(); else openPicker(a, e2 => insertAtCaret(e2), !!S.dmId); break;
      case "sticker": if (window.VyStickers) VyStickers.open(a, sendSticker); break;   // v7.64
      case "send": { sendMessage(); const ta = $("#input"); if (ta) ta.focus(); break; }   // v7.29
      case "cardBtn": if (window.VyShop) VyShop.cardClick(a); break;
      // v7.38: convite, código e "Copiar" dos blocos de código
      case "invJoin": joinInvite(a.dataset.code, a); break;
      case "invOpen": { const cid = +a.dataset.cid; await openServer(+a.dataset.sid, cid || undefined); break; }
      case "opencode": openCode(a.dataset.att, a.dataset.name || "código", a.dataset.scope); break;
      case "copycode": { const c = a.closest("pre") && a.closest("pre").querySelector("code"); if (c) { await copyText(c.textContent); a.textContent = "Copiado!"; setTimeout(() => { a.textContent = "Copiar"; }, 1500); } break; }   // v7.31: botão de cartão (Comprar, vendido, fechar ticket, termos)
      case "cancelReply": S.replyTo = null; renderComposer(); break;
      case "cancelThreadReply": if (S.thread) { S.thread.replyTo = null; renderThread(); } break;
      case "closeThread": closeThread(); break;
      case "download": download(a.dataset.att, a.dataset.scope, a.dataset.name); break;
      case "vidMenu": vidMenu(a); break;   // v7.64
      case "pick": { const m = msgOf(a); if (m) openPicker(a, em => react(m, em), m.dm); break; }
      case "react": { const m = msgOf(a); if (m) react(m, a.dataset.emoji); break; }
      case "reply": { const m = msgOf(a); if (!m) break; if (inThread && S.thread) { S.thread.replyTo = m; renderThread(); setTimeout(() => $("#threadInput") && $("#threadInput").focus(), 0); } else { S.replyTo = m; renderComposer(); } break; }
      case "edit": { const m = msgOf(a); if (m) startEdit(m, inThread); break; }
      case "delete": { const m = msgOf(a); if (m) deleteMessage(m); break; }
      case "thread": { const m = msgOf(a); if (m) openThread(m.id); break; }
      case "jump": jumpTo(+a.dataset.target); break;
    }
  }

  // ── v5.9: menu da mensagem, fixadas e busca ────────────────
  function messageMenu(m, x, y, inThread) {
    const mine = m.userId === S.me.id;
    const items = [
      { emojis: QUICK_RX, onPick: e => react(m, e), onMore: anchor => openPicker(anchor, em => react(m, em), m.dm) },   // v7.65: reagir pelo menu (no celular não há o botão ao passar o mouse)
      { text: "Responder", onClick: () => { if (inThread && S.thread) { S.thread.replyTo = m; renderThread(); } else { S.replyTo = m; renderComposer(); } } },
      { text: "Copiar texto", onClick: () => copyText(m.attachment ? m.attachment.originalName : m.content) },
      { text: "Citar", onClick: () => { const q = String(m.content || "").split("\n").slice(0, 6).map(l => "> " + l).join("\n") + "\n@" + (m.username || "") + " "; insertAtCaret(q); } }
    ];
    if (!inThread && !m.dm && !m.threadId) items.push({ text: m.threadCount ? "Abrir tópico (" + m.threadCount + ")" : "Criar tópico", onClick: () => openThread(m.id) });
    if (!m.threadId && (m.dm || can(PERM.ManageMessages))) items.push({ text: m.pinned ? "Desafixar mensagem" : "Fixar mensagem", onClick: async () => { try { await setPinned(m, !m.pinned); m.pinned = !m.pinned; toast(m.pinned ? "Mensagem fixada." : "Mensagem desafixada.", true); } catch (e) { toast(e.message); } } });
    if (!m.bot && !mine && m.userId > 0) items.push({ text: "Ver perfil", onClick: () => showProfile(m.userId) });
    items.push({ text: "Copiar ID da mensagem", onClick: () => copyText(String(m.id)) });
    if (!mine && !m.bot && m.userId > 0) items.push("-", { text: "💛 Estou preocupado com essa pessoa", onClick: () => concern(m.userId, m.displayName || m.username) }, { text: "⚑ Denunciar mensagem", danger: true, onClick: () => openReport({ scope: m.dm ? "dm" : "message", messageId: m.id, who: m.displayName || m.username }) });   // v6.3
    if (mine && !m.attachment && (m.type || "Text") === "Text") items.push("-", { text: "Editar mensagem", onClick: () => startEdit(m, inThread) });
    if (mine || (!m.dm && can(PERM.ManageMessages))) items.push("-", { text: "Excluir mensagem", danger: true, onClick: () => deleteMessage(m) });
    openCtx(x, y, items);
  }
  async function copyText(t) { try { await navigator.clipboard.writeText(t); toast("Copiado.", true); } catch (e) { toast("Não foi possível copiar."); } }
  async function setPinned(m, pinned) {
    await Api.post(m.dm ? "/api/social/dms/messages/" + m.id + "/pin" : "/api/messages/" + m.id + "/pin", { pinned });
  }
  function sidePanel(title, html) {
    const p = $("#sidePanel"); if (!p) return null;
    closeThread();
    p.classList.remove("hidden");
    const mem = $("#members"); if (mem) mem.classList.add("hidden");
    p.innerHTML = '<div class="main-head"><span class="t">' + esc(title) + '</span><span class="sp"></span><button class="icon-btn" data-act="closeSidePanel" title="Fechar">✕</button></div><div class="side-body">' + html + "</div>";
    return p;
  }
  function closeSidePanel() {
    const p = $("#sidePanel"); if (!p || p.classList.contains("hidden")) return;
    p.classList.add("hidden"); p.innerHTML = ""; S.sideMode = null;
    const mem = $("#members"); if (mem && !mem.dataset.off) mem.classList.remove("hidden");
  }
  function resultCard(m, chanName) {
    return '<div class="result" data-act="result" data-id="' + m.id + '" data-cid="' + (m.channelId || 0) + '">' + (chanName ? '<div class="rchan"># ' + esc(chanName) + "</div>" : "") +
      msgHtml(m, true, true).replace('<div class="tools">', '<div class="tools hidden">') + "</div>";
  }
  async function openPins() {
    S.sideMode = "pins";
    const p = sidePanel("Mensagens fixadas", skel("msgs", 3)); if (!p) return;
    try {
      const list = S.dmId ? (await Api.get("/api/social/dms/" + S.dmId + "/pins")).map(normDm) : (await Api.get("/api/channels/" + S.channelId + "/pins")).map(m => normChannel(m));
      if (S.sideMode !== "pins") return;
      const canUnpin = !!S.dmId || can(PERM.ManageMessages);
      $(".side-body", p).innerHTML = list.length ? list.map(m => resultCard(m, "").replace('<div class="result"', (canUnpin ? '<div class="ract"><button class="btn sm" data-act="unpin" data-id="' + m.id + '">Desafixar</button></div>' : "") + '<div class="result"')).join("")
        : '<div class="empty">📌<br>Nenhuma mensagem fixada aqui ainda.</div>';
      hydrateMedia(p);
    } catch (e) { $(".side-body", p).innerHTML = '<p class="error-text" style="padding:12px">' + esc(e.message) + "</p>"; }
  }
  /** v7.38: destaca as palavras buscadas no texto dos resultados (sem os filtros from:, in:, has:...) */
  function markTerms(root, q) {
    const terms = String(q || "").replace(/"/g, " ").split(/\s+/).filter(w => w && !/^[a-z]+:/i.test(w) && w.length >= 2).map(w => w.toLowerCase()).slice(0, 8);
    if (!terms.length) return;
    const re = new RegExp("(" + terms.map(w => w.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")).join("|") + ")", "gi");
    for (const body of $$(".result .body", root)) {
      const walk = document.createTreeWalker(body, NodeFilter.SHOW_TEXT), nodes = [];
      while (walk.nextNode()) if (!walk.currentNode.parentElement.closest("pre,code,mark,a")) nodes.push(walk.currentNode);
      for (const n of nodes) {
        const s = n.nodeValue; re.lastIndex = 0; if (!re.test(s)) continue;
        const parts = s.split(re);   // com o grupo: [texto, achado, texto, achado, ...]
        n.replaceWith(...parts.map((x, i) => { if (i % 2 === 0) return document.createTextNode(x); const mk = document.createElement("mark"); mk.textContent = x; return mk; }));
      }
    }
  }
  async function runSearch(q, skip) {
    if (!q || !S.serverId) return;
    S.lastSearch = q; S.sideMode = "search";
    const p = sidePanel("Resultados da busca", '<p class="muted" style="padding:12px">Buscando...</p>'); if (!p) return;
    try {
      const r = await Api.get("/api/servers/" + S.serverId + "/search?q=" + encodeURIComponent(q) + "&skip=" + skip + "&take=25");
      if (S.sideMode !== "search") return;
      const list = (r.messages || []).map(m => normChannel(m, m.attachment));
      const chan = id => (S.channels.find(c => c.id === id) || {}).name || "";
      const total = r.total || 0;
      $(".side-body", p).innerHTML = '<div class="rhead">' + total + (total === 1 ? " resultado" : " resultados") + "</div>" +
        (list.length ? list.map(m => resultCard(m, chan(m.channelId))).join("") : '<div class="empty">🔎<br>Nada encontrado. Dica: <code>from:nome</code>, <code>in:canal</code>, <code>has:image</code>.</div>') +
        (total > 25 ? '<div class="pager"><button class="btn sm" data-act="searchPage" data-skip="' + Math.max(0, skip - 25) + '"' + (skip <= 0 ? " disabled" : "") + '>Anterior</button><span>' + (Math.floor(skip / 25) + 1) + " de " + Math.ceil(total / 25) +
          '</span><button class="btn sm" data-act="searchPage" data-skip="' + (skip + 25) + '"' + (skip + 25 >= total ? " disabled" : "") + ">Próxima</button></div>" : "");
      markTerms(p, q);   // v7.38: as palavras buscadas em destaque
      hydrateMedia(p);
    } catch (e) { $(".side-body", p).innerHTML = '<p class="error-text" style="padding:12px">' + esc(e.message) + "</p>"; }
  }

  // botão direito: mensagens, canais e membros
  document.addEventListener("contextmenu", e => {
    const t = e.target;
    if (t.closest("input,textarea") || (window.getSelection && String(window.getSelection()))) return;
    const who = t.closest(".ctx") ? null : userOfEl(t);   // v7.36: nome/foto de alguém → menu da pessoa (antes do menu da mensagem)
    if (who && who.uid > 0) { e.preventDefault(); userMenu(who.uid, e.clientX, e.clientY, { name: who.name }); return; }
    const msg = t.closest(".msg"); const m = msg && !msg.closest(".result") ? msgOf(msg) : null;
    if (m) { e.preventDefault(); messageMenu(m, e.clientX, e.clientY, !!msg.closest("#thread")); return; }
    const ch = t.closest('.ch[data-act="channel"],.ch[data-act="voice"]');
    if (ch && window.VyManage) { e.preventDefault(); window.VyManage.channelMenu(+ch.dataset.id, e.clientX, e.clientY); return; }
    const cat = t.closest(".cat[data-cat]");
    if (cat && window.VyManage) { e.preventDefault(); window.VyManage.categoryMenu(+cat.dataset.cat, e.clientX, e.clientY); return; }
  });

  document.addEventListener("keydown", e => { if (e.key === "Escape") { closePicker(); closeCtx(); } });

  // v5.9: o que os módulos de gerenciamento (manage.js) e voz (voice.js) usam
  // ── v6.0: planos (Premium pelo Mercado Pago) ───────────────
  async function loadBilling() {
    try { S.billing = await Api.get("/api/billing/me"); S.ent = S.billing.me; } catch (e) { S.billing = null; }
    renderRail();
  }
  const brl = v => (+v || 0).toLocaleString("pt-BR", { style: "currency", currency: "BRL" });
  function tierList(t) {
    if (!t) return "";
    return "<ul class='perks'>" + [
      [t.camera, "Ligar a câmera"], [t.screen, "Transmitir a tela até " + esc((t.maxQuality || "").replace("p", "p • ") + " fps")],
      [t.watchHQ, "Assistir telas em alta qualidade"], [true, t.maxUploadMB ? "Arquivos até " + t.maxUploadMB + " MB" : "Arquivos até " + S.limits.maxUploadMB + " MB"],
      [!!t.themes, "Visual personalizado (cores e fonte)"], [!!t.hideIp, "Ocultar o IP em todas as chamadas de DM (no app)"]   // v6.3
    ].map(([on, txt]) => "<li class='" + (on ? "on" : "off") + "'>" + (on ? "✔" : "✖") + " " + txt + "</li>").join("") + "</ul>";
  }
  /**
   * v7.22: app Android da Google Play — nada de compra com dinheiro dentro do app (regra de pagamentos da Play para
   * itens digitais). O Premium e as pérolas compradas em outro lugar continuam valendo aqui; só os botões de compra somem.
   */
  const storeApp = () => !!(window.VyNative && VyNative.isApp && VyNative.platform === "android");
  async function openPremium() {
    await loadBilling();
    const b = S.billing; if (!b) { toast("Não foi possível carregar os planos agora."); return; }
    const me = b.me || {};
    const status = me.premium && me.premiumUntil ? '<div class="note ok">💎 Você é <b>Premium</b> até <b>' + esc(fmtDate(me.premiumUntil, false)) + "</b>. Comprar de novo soma os dias.</div>"
      : '<div class="note">Você está no plano <b>Grátis</b>.</div>';
    const buy = (k, o, label, sub) => storeApp() ? "" : o ? '<button class="plan-buy" data-plan="' + k + '"' + (b.purchasable ? "" : " disabled") + '><b>' + label + "</b><span>" + brl(o.price) + "</span><small>" + sub + "</small></button>" : "";
    const html = status +
      '<div class="plans"><div class="plan"><h3>Grátis</h3>' + tierList(b.free) + '<p class="muted small">Salas de voz quando há lugar nos servidores (o Premium tem prioridade). Câmera e tela no servidor do VYRON quando houver capacidade.</p></div>' +
      '<div class="plan hi"><h3>💎 Premium</h3>' + tierList(b.premium) + '<p class="muted small">✔ Prioridade nas salas de voz: entra mesmo quando os servidores estão cheios. Transmite e assiste em alta qualidade, também quando a sala vai para o Tencent.</p>' +
      '<div class="buy">' + buy("monthly", b.monthly, "Mensal", "30 dias") + buy("annual", b.annual, "Anual", "365 dias" + (b.monthly && b.annual ? " • economize " + Math.max(0, Math.round(100 - b.annual.price / (b.monthly.price * 12) * 100)) + "%" : "")) + "</div>" +
      (storeApp() ? '<p class="muted small">Neste app não há compras. O Premium da sua conta vale em todos os aparelhos.</p>'
        : b.purchasable ? '<p class="muted small">Pagamento pelo Mercado Pago (PIX, cartão ou boleto). Aprovado, o Premium liga sozinho.</p>' : '<p class="muted small">Pagamentos ainda não liberados neste servidor.</p>') + "</div></div>" +
      (b.serverTencent ? '<div class="plan" style="margin-top:12px"><h3>🖥️ Servidor com Tencent próprio</h3><p class="muted small">Dono de servidor? Use o seu próprio Tencent (SDKAppID + chave) e as salas do seu servidor rodam 100% no Tencent, pagas por você. Configure em Configurações do servidor → Tencent próprio' + (b.serverTencentRequiresPremium ? " (precisa do Premium)" : "") + ".</p>" + tierList(b.serverTencent) + "</div>" : "") +
      ((b.payments || []).length ? '<h3 style="margin-top:16px">Seus pagamentos</h3><table class="pays">' + b.payments.map(p => "<tr><td>" + esc(fmtDate(p.createdAt, true)) + "</td><td>" + esc(p.admin ? "cortesia" : p.plan === "annual" ? "Anual" : "Mensal") + "</td><td>" + (p.admin ? p.days + " dias" : brl(p.amount)) + "</td><td>" + esc({ approved: "aprovado", pending: "aguardando", granted: "cortesia", rejected: "recusado", cancelled: "cancelado", refunded: "estornado", in_process: "em análise" }[p.status] || p.status) + "</td><td>" + (p.status === "pending" || p.status === "in_process" ? '<a data-check="' + p.id + '">Já paguei</a>' : "") + "</td></tr>").join("") + "</table>" : "");
    const back = modal("Planos do VYRON", html, [], { wide: true });
    secureWhile(back, "premium");   // v6.90: pagamento
    $$("[data-plan]", back).forEach(btn => btn.onclick = async () => {
      btn.disabled = true;
      try {
        const r = await Api.post("/api/billing/checkout", { plan: btn.dataset.plan });
        window.open(r.url, "_blank", "noopener");
        toast("Abrimos o Mercado Pago em outra aba. Depois de pagar, o Premium liga sozinho em instantes.", true);
      } catch (e) { toast(e.message); }
      finally { btn.disabled = false; }
    });
    $$("[data-check]", back).forEach(a => a.onclick = async () => {
      try { const r = await Api.post("/api/billing/payments/" + a.dataset.check + "/check"); toast(r.status === "approved" ? "Pagamento aprovado! Premium ligado." : "Ainda não aprovado (" + r.status + "). PIX costuma levar alguns segundos.", r.status === "approved"); if (r.status === "approved") { back.remove(); loadBilling(); } } catch (e) { toast(e.message); }
    });
  }
  // voltou do Mercado Pago
  if (/^#premium-(ok|pending|fail)/.test(location.hash)) {
    const k = location.hash.slice(9); history.replaceState(null, "", location.pathname);
    setTimeout(() => toast(k === "ok" ? "Pagamento recebido! O Premium liga em instantes." : k === "pending" ? "Pagamento em análise. Avisamos quando for aprovado." : "O pagamento não foi concluído.", k === "ok"), 1500);
  }

  // v6.7: versão web instalável (PWA)
  let installPrompt = null;
  window.addEventListener("beforeinstallprompt", e => { e.preventDefault(); installPrompt = e; });
  window.addEventListener("appinstalled", () => { installPrompt = null; });
  // v7.53: o service worker (instalar o app + cache de arquivos) só entra com o aceite do aviso de cookies
  const regSw = () => {
    if (!("serviceWorker" in navigator) || location.protocol !== "https:" || !(window.VyronConsent && VyronConsent.allowed())) return;
    navigator.serviceWorker.register("/app/sw.js", { scope: "/app/" })
      .then(() => navigator.serviceWorker.ready).then(r => { if (r.active) r.active.postMessage({ type: "vyron-consent", all: true }); }).catch(() => {});
  };
  regSw();
  window.addEventListener("vyron-consent", regSw);
  window.VyApp = {
    storeApp,   // v7.22
    streamTip,   // v7.87: dica do app para quem transmite pelo navegador
    S, openPremium, loadBilling, PERM, can, toast, modal, confirmBox, avatar, color, openCtx, closeCtx, userMenu, initials, skel, skelBlock, sectionNav,
    get rt() { return rt; },
    decoChanged, decoOf, openArsenal, openSettings, openGames, need,   // v7.85: need = módulo sob demanda • v7.16: openSettings (Steam) • v7.43: openGames
    loadChannels, loadMembers, loadServers, loadEmojis, loadVoice, openServer, openChannel, openHome, showProfile, dmWith, renderSidebar, renderMembers
  };
  boot();
})();
