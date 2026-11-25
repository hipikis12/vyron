// VYRON v7.40 — porta de entrada do painel. O painel de verdade (/admin/admin.js) só é entregue pelo servidor para quem já
// entrou com uma conta da equipe (sem sessão de admin, o arquivo responde 404). Esta parte pública só faz o login e carrega o painel.
"use strict";
(function () {
  const { Session, Api, esc } = window.Vy;
  const $ = (s, r) => (r || document).querySelector(s);
  const root = $("#root");
  const ADMIN_JS = "/admin/admin.js?v=7640";

  function card(inner) { root.innerHTML = '<div class="auth"><div class="auth-card"><div class="brand"><div class="logo">V</div><b>VYRON</b></div>' + inner + "</div></div>"; }

  function showLogin(msg) {
    root.innerHTML = '<div class="auth"><form class="auth-card"><div class="brand"><div class="logo">V</div><b>VYRON</b></div><h1>Administração</h1><p class="sub">Entre com uma conta de administrador.</p>' +
      '<div class="field"><label>Usuário ou e-mail</label><input class="input" name="u" autocomplete="username" required></div><div class="field"><label>Senha</label><input class="input" name="p" type="password" autocomplete="current-password" required></div>' +
      '<div class="error-text">' + esc(msg || "") + '</div><button class="btn primary" type="submit">Entrar</button><div class="switch"><a href="/app/">Ir para a versão web</a></div></form></div>';
    const f = $("form", root);
    f.onsubmit = async e => {
      e.preventDefault();
      const d = Object.fromEntries(new FormData(f).entries());
      try { const r = await Api.post("/api/auth/login", { username: d.u.trim(), password: d.p, remember: false }, { noLogout: true }); Session.save(r, false); await start(); }
      catch (ex) { $(".error-text", f).textContent = ex.message; }
    };
  }

  function noAccess(me) {
    card('<h1>Sem acesso</h1><p class="sub">A conta <b>' + esc(me.username) + "</b> não é administradora do site.</p>" +
      '<a class="btn primary wide" href="/app/">Ir para a versão web</a><div class="switch"><a id="other">Entrar com outra conta</a></div>');
    $("#other").onclick = async () => { await Session.logout(); showLogin(); };
  }

  let loading = null;
  function loadPanel() {
    if (loading) return loading;
    loading = new Promise((res, rej) => {
      const s = document.createElement("script"); s.src = ADMIN_JS;
      s.onload = res; s.onerror = () => { loading = null; rej(new Error("Não foi possível abrir o painel. Recarregue a página.")); };
      document.body.appendChild(s);
    });
    return loading;
  }

  async function start() {
    if (!Session.active()) { showLogin(); return; }
    await Session.migrate();   // v6.2: sessão antiga vira cookie protegido
    if (!Session.active()) { showLogin("Sua sessão terminou. Entre de novo."); return; }
    let me;
    try { me = await Api.get("/api/auth/me"); }
    catch (e) { if (e.status === 401) { Session.clear(); showLogin(); } else card('<p class="sub">' + esc(e.message) + "</p>"); return; }
    if (!me.isAdmin) { noAccess(me); return; }
    try { await loadPanel(); }   // o admin.js assume daqui (desbloqueio com senha e código, e o painel)
    catch (e) { card('<p class="sub">' + esc(e.message) + "</p>"); }
  }
  Api.onUnauthorized = () => { Session.clear(); showLogin("Sua sessão terminou. Entre de novo."); };

  start();
})();
