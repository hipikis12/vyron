// VYRON — sessão e chamadas à API (compartilhado pela versão web e pelo painel de administração).
"use strict";
(function () {
  const KEY = "vyron.session";
  // v6.2: a sessão de verdade fica num cookie HttpOnly (o JavaScript não lê). Aqui só fica quem está conectado.
  // Sessões antigas (até a 6.1) guardavam o token: na primeira abertura ele é trocado pelo cookie e apagado (migrate).
  function load() {
    try { const s = JSON.parse(localStorage.getItem(KEY) || sessionStorage.getItem(KEY) || "null"); return s && (s.token || s.cookie) ? s : null; } catch (e) { return null; }
  }
  let session = load();
  const VERSION = "6.60.0-web";

  const Session = {
    /** só sessões antigas (de antes da 6.2) ainda têm token aqui */
    get token() { return session && session.token ? session.token : ""; },
    get userId() { return session ? session.userId : 0; },
    get username() { return session ? session.username : ""; },
    get remember() { return !!(session && session.remember); },
    active() { return !!session; },
    save(resp, remember) {
      session = { cookie: true, userId: resp.userId, username: resp.username, remember: !!remember };
      if (resp.token) session.token = resp.token;   // servidor antigo (sem cookie)
      try {
        localStorage.removeItem(KEY); sessionStorage.removeItem(KEY);
        (remember ? localStorage : sessionStorage).setItem(KEY, JSON.stringify(session));
      } catch (e) {}
    },
    clear() { session = null; try { localStorage.removeItem(KEY); sessionStorage.removeItem(KEY); } catch (e) {} },
    /** v6.2: troca o token guardado (sessão antiga) pelo cookie protegido */
    async migrate() {
      if (!session || !session.token) return;
      try {
        const r = await fetch("/api/auth/refresh", { method: "POST", headers: { "X-Vyron-Version": VERSION, "Authorization": "Bearer " + session.token }, cache: "no-store" });
        if (r.ok) { const j = await r.json(); if (!j.token) Session.save(j, session.remember); }
        else if (r.status === 401) Session.clear();
      } catch (e) { /* sem rede: tenta na próxima */ }
    },
    /** v6.2: sair — encerra a sessão no servidor (apaga o cookie) */
    async logout() {
      const old = session && session.token;
      Session.clear();   // já sai daqui; o servidor encerra a sessão e apaga o cookie em seguida
      try { await fetch("/api/auth/logout", { method: "POST", headers: Object.assign({ "X-Vyron-Version": VERSION }, old ? { "Authorization": "Bearer " + old } : {}), cache: "no-store" }); } catch (e) {}
    }
  };

  class ApiError extends Error { constructor(status, msg) { super(msg); this.status = status; } }

  async function readError(r) {
    let t = "";
    try { t = await r.text(); } catch (e) {}
    if (t && t.trim().startsWith("{")) {
      try {
        const j = JSON.parse(t);
        if (j.errors) { const first = Object.values(j.errors)[0]; if (Array.isArray(first) && first.length) return String(first[0]); }
        if (j.title) return String(j.title);
        if (j.message) return String(j.message);
      } catch (e) {}
    }
    if (t && t.length < 400 && !t.trim().startsWith("<")) return t;
    switch (r.status) {
      case 401: return "Sua sessão terminou. Entre de novo.";
      case 403: return "Você não tem permissão para isso.";
      case 404: return "Não encontrado.";
      case 413: return "Arquivo grande demais.";
      case 429: return "Você está indo rápido demais. Espere alguns segundos.";
      default: return "Erro " + r.status + " no servidor.";
    }
  }

  let onUnauthorized = null, onLocked = null, onMaintenance = null;   // v6.3: manutenção (503)
  // v5.9.1: o botão clicado fica "executando" (bloqueado, com spinner) enquanto a requisição que ele disparou não termina
  let armedButton = null;
  if (typeof document !== "undefined") {
    document.addEventListener("click", e => {
      const b = e.target && e.target.closest ? e.target.closest("button.btn") : null;
      if (!b || b.disabled) return;
      armedButton = b;
      setTimeout(() => { if (armedButton === b) armedButton = null; }, 0);
    }, true);
  }
  function takeButton() {
    const b = armedButton; armedButton = null;
    if (!b || b.disabled || b.classList.contains("busy")) return null;
    b.disabled = true; b.classList.add("busy"); b.setAttribute("aria-busy", "true");
    return b;
  }
  function releaseButton(b) { if (!b) return; b.disabled = false; b.classList.remove("busy"); b.removeAttribute("aria-busy"); }

  async function request(method, path, body, opts) {
    const busyBtn = takeButton();
    try { return await doRequest(method, path, body, opts); }
    finally { releaseButton(busyBtn); }
  }

  async function doRequest(method, path, body, opts) {
    opts = opts || {};
    const headers = Object.assign({ "X-Vyron-Version": VERSION }, opts.headers || {});
    if (Session.token) headers["Authorization"] = "Bearer " + Session.token;
    let payload;
    if (body instanceof FormData) payload = body;
    else if (body !== undefined && body !== null) { headers["Content-Type"] = "application/json"; payload = JSON.stringify(body); }
    let r;
    // v7.58.1: arquivo no R2 → o servidor devolve {url} (em vez de redirecionar) e o app baixa direto, sem cabeçalhos extras (sem preflight/CORS)
    if ((opts.blob || opts.stream) && method === "GET" && path.startsWith("/api/files/")) path += (path.includes("?") ? "&" : "?") + "link=1";
    try { r = await fetch(path, { method, headers, body: payload, cache: "no-store", credentials: "same-origin" }); }
    catch (e) { throw new ApiError(0, "Sem conexão com o servidor. Confira sua internet."); }
    if (r.status === 401 && Session.active() && !opts.noLogout && onUnauthorized) onUnauthorized();
    if (!r.ok) {
      const err = new ApiError(r.status, await readError(r));
      if (r.status === 428 && onLocked && !opts.noLock) onLocked(err.message);   // v6.2: painel admin bloqueado (confirmar a senha)
      if (r.status === 503 && r.headers.get("X-Vyron-Maintenance") && onMaintenance) onMaintenance(err.message);   // v6.3: VYRON em manutenção
      throw err;
    }
    if (opts.blob || opts.stream) {
      if ((r.headers.get("content-type") || "").includes("json")) {
        let j = null; try { j = await r.json(); } catch (e) { }
        if (j && j.url) {
          let r2; try { r2 = await fetch(j.url, { cache: "no-store", credentials: "omit", referrerPolicy: "no-referrer" }); }
          catch (e) { throw new ApiError(0, "Sem conexão com o servidor de arquivos. Confira sua internet."); }
          if (!r2.ok) throw new ApiError(r2.status, "Arquivo indisponível (" + r2.status + ").");
          return opts.stream ? r2 : await r2.blob();
        }
      }
      return opts.stream ? r : await r.blob();
    }
    if (r.status === 204) return null;
    const ct = r.headers.get("content-type") || "";
    return ct.includes("json") ? await r.json() : await r.text();
  }

  // v7.71: respostas já trazidas pelo /api/boot (uma ida só ao abrir a página). Cada uma é usada UMA vez, nos primeiros 20 s.
  const primed = new Map();
  const Api = {
    get: (p, o) => {
      const hit = primed.get(p);
      if (hit) { primed.delete(p); if (Date.now() - hit.at < 20000) return Promise.resolve(hit.v); }
      return request("GET", p, null, o);
    },
    /** v7.71: guarda as respostas do /api/boot ({ "/api/servers": [...], ... }) para as próximas chamadas. */
    prime: (map) => { primed.clear(); const at = Date.now(); for (const k of Object.keys(map || {})) if (map[k] !== null && map[k] !== undefined) primed.set(k, { v: map[k], at }); },
    post: (p, b, o) => request("POST", p, b === undefined ? null : b, o),
    put: (p, b) => request("PUT", p, b),
    patch: (p, b) => request("PATCH", p, b),
    del: (p) => request("DELETE", p),
    del2: (p, b) => request("DELETE", p, b),   // v6.22: DELETE com corpo
    blob: (p) => request("GET", p, null, { blob: true }),
    fileStream: (p) => request("GET", p, null, { stream: true }),   // v7.58.2: a resposta (para gravar aos poucos)
    set onUnauthorized(fn) { onUnauthorized = fn; },
    set onLocked(fn) { onLocked = fn; },
    set onMaintenance(fn) { onMaintenance = fn; },
    /** upload com progresso (0–100) */
    upload(path, form, onProgress) {
      return new Promise((resolve, reject) => {
        const x = new XMLHttpRequest();
        x.open("POST", path);
        x.setRequestHeader("X-Vyron-Version", VERSION);   // v6.2: anti-CSRF (sessão por cookie)
        if (Session.token) x.setRequestHeader("Authorization", "Bearer " + Session.token);
        x.upload.onprogress = e => { if (e.lengthComputable && onProgress) onProgress(Math.round(e.loaded * 100 / e.total)); };
        x.onload = () => {
          if (x.status >= 200 && x.status < 300) { try { resolve(x.responseText ? JSON.parse(x.responseText) : null); } catch (e) { resolve(null); } }
          else {
            // v7.54: o erro pode vir como texto, "texto entre aspas" ou { error } — a pessoa vê só a frase
            let t = x.responseText || "";
            try { const j = JSON.parse(t); t = typeof j === "string" ? j : (j && (j.error || j.message || j.title)) || ""; } catch (e) {}
            reject(new ApiError(x.status, t && t.length < 400 && !t.startsWith("<") ? t : "Falha no envio (" + x.status + ")."));
          }
        };
        x.onerror = () => reject(new ApiError(0, "Sem conexão com o servidor."));
        x.send(form);
      });
    },
    /**
     * v6.18: envia um arquivo de mensagem. Até 32 MB vai de uma vez (como antes); maior que isso vai em pedaços de 8 MB
     * (a Cloudflare recusa pedidos acima de 100 MB, e um pedaço que falha é mandado de novo sem recomeçar do zero).
     * fields = campos extras do envio (ex.: { expiresInMinutes: 60 }); opts.channelId = limite do plano do servidor.
     */
    async uploadFile(path, file, fields, onProgress, opts) {
      fields = fields || {}; opts = opts || {};
      const addFields = form => { for (const k in fields) if (fields[k] !== undefined && fields[k] !== null && fields[k] !== "") form.append(k, String(fields[k])); };
      // v7.58: servidor com R2: arquivos grandes (não imagem/áudio) vão DIRETO para o armazenamento, em partes, sem passar pelo servidor
      const dAbove = opts.directAbove != null ? opts.directAbove : (Api.directAbove || 0);
      const wantDirect = dAbove > 0 && file.size >= dAbove && !/^(image|audio)\//.test(file.type || "");
      if (!wantDirect && file.size <= (opts.chunkAbove || 32 * 1048576)) {
        const form = new FormData(); form.append("file", file, file.name); addFields(form);
        return Api.upload(path, form, onProgress);
      }
      const startBody = direct => ({ fileName: file.name, size: file.size, contentType: file.type || "application/octet-stream", channelId: opts.channelId || null, direct });
      let st = await doRequest("POST", "/api/uploads", startBody(wantDirect));
      if (st.direct) {
        try { await directUpload(file, st, onProgress); }
        catch (e) {
          doRequest("DELETE", "/api/uploads/" + st.id, null, { noLogout: true }).catch(() => {});
          if (!(e && e.fallback)) throw e;
          st = await doRequest("POST", "/api/uploads", startBody(false));   // o navegador não conseguiu falar com o armazenamento: volta para o jeito pelo servidor
        }
      }
      const id = st.id, chunk = st.chunkSize || 8388608;
      let offset = st.received || 0, fails = 0;
      const pct = n => onProgress && onProgress(Math.min(99, Math.round(n * 100 / file.size)));
      if (!st.direct) try {
        while (offset < file.size) {
          const end = Math.min(file.size, offset + chunk);
          try {
            const r = await putChunk(id, offset, file.slice(offset, end), loaded => pct(offset + loaded));
            offset = r.received; fails = 0; pct(offset);
          } catch (e) {
            if (e.status === 409 && typeof e.received === "number") { offset = e.received; continue; }   // já tinha chegado: continua de lá
            if (e.status && e.status < 500 && e.status !== 408 && e.status !== 429) throw e;          // recusado de verdade
            if (++fails > 6) throw new ApiError(0, "A conexão caiu várias vezes durante o envio. Tente de novo.");
            await new Promise(r => setTimeout(r, Math.min(30000, 1000 * Math.pow(2, fails - 1))));
            try { const s2 = await doRequest("GET", "/api/uploads/" + id, null, { noLogout: true }); offset = s2.received; } catch (x) {}
          }
        }
      } catch (e) { doRequest("DELETE", "/api/uploads/" + id, null, { noLogout: true }).catch(() => {}); throw e; }
      const form = new FormData(); form.append("staged", id); addFields(form);
      const res = await Api.upload(path, form, null);
      if (onProgress) onProgress(100);
      return res;
    }
  };

  /**
   * v7.58: envio DIRETO para o R2. O servidor deu um link assinado por parte; cada parte vai por PUT (3 ao mesmo tempo, cada uma com
   * até 4 tentativas, e o link é renovado se vencer). No fim o servidor confere tudo e manda o R2 juntar (POST .../complete).
   * Se nenhuma parte chegar por falha de rede/CORS, devolve erro com fallback=true e o envio segue pelo servidor, como antes.
   */
  async function directUpload(file, st, onProgress) {
    const id = st.id, ps = st.partSize, n = st.parts;
    let urls = st.urls || {}, have = new Set(st.have || []);
    const sentBytes = {};   // parte → bytes já enviados (para a barra de progresso)
    const partSize = i => (i === n ? file.size - (n - 1) * ps : ps);
    const paint = () => { if (!onProgress) return; let t = 0; for (const i of have) t += partSize(i); for (const i in sentBytes) if (!have.has(+i)) t += sentBytes[i]; onProgress(Math.min(99, Math.round(t * 100 / file.size))); };
    let anyOk = have.size > 0, netFails = 0;
    for (let round = 0; round < 4; round++) {
      const todo = []; for (let i = 1; i <= n; i++) if (!have.has(i)) todo.push(i);
      if (!todo.length) break;
      let stop = null;
      const worker = async () => {
        while (todo.length && !stop) {
          const i = todo.shift();
          for (let tr = 1; ; tr++) {
            try {
              await putPart(urls[i], file.slice((i - 1) * ps, (i - 1) * ps + partSize(i)), loaded => { sentBytes[i] = loaded; paint(); });
              have.add(i); anyOk = true; sentBytes[i] = partSize(i); paint(); break;
            } catch (e) {
              if (!anyOk && e.status === 0 && ++netFails >= 2) { stop = Object.assign(new ApiError(0, "Sem acesso direto ao armazenamento."), { fallback: true }); return; }
              if (tr >= 4) { stop = stop || e; return; }
              await new Promise(r => setTimeout(r, 800 * tr));
              if (e.status === 403) { try { const s2 = await doRequest("GET", "/api/uploads/" + id, null, { noLogout: true }); urls = Object.assign({}, urls, s2.urls || {}); } catch (x) {} }   // link vencido: pede outro
            }
          }
        }
      };
      await Promise.all([worker(), worker(), worker()]);
      if (stop) throw stop;
      try { await doRequest("POST", "/api/uploads/" + id + "/complete", null, { noLogout: true }); return; }
      catch (e) {
        if (e.status !== 409) throw e;   // 400 = não confere; 5xx = o R2 não juntou
        const s2 = await doRequest("GET", "/api/uploads/" + id, null, { noLogout: true });   // faltou parte: vê o que chegou e manda o resto
        have = new Set(s2.have || []); urls = Object.assign({}, urls, s2.urls || {});
      }
    }
    throw new ApiError(0, "Não deu para terminar o envio. Tente de novo.");
  }

  /** v7.58: uma parte direto para o R2 (PUT sem cabeçalhos nossos — o link já leva a assinatura). */
  function putPart(url, blob, onLoaded) {
    return new Promise((resolve, reject) => {
      if (!url) return reject(new ApiError(400, "Link da parte não veio."));
      const x = new XMLHttpRequest();
      x.open("PUT", url);
      x.upload.onprogress = e => { if (e.lengthComputable && onLoaded) onLoaded(e.loaded); };
      x.onload = () => (x.status >= 200 && x.status < 300) ? resolve() : reject(new ApiError(x.status, "Falha no envio (" + x.status + ")."));
      x.onerror = () => reject(new ApiError(0, "Sem conexão com o armazenamento."));
      x.ontimeout = () => reject(new ApiError(0, "O envio demorou demais."));
      x.timeout = 300000;
      x.send(blob);
    });
  }

  /** v6.18: um pedaço do envio em partes (PUT com o pedaço cru). Erro traz status e até onde o servidor já recebeu. */
  function putChunk(id, offset, blob, onLoaded) {
    return new Promise((resolve, reject) => {
      const x = new XMLHttpRequest();
      x.open("PUT", "/api/uploads/" + encodeURIComponent(id) + "?offset=" + offset);
      x.setRequestHeader("X-Vyron-Version", VERSION);
      x.setRequestHeader("Content-Type", "application/octet-stream");
      if (Session.token) x.setRequestHeader("Authorization", "Bearer " + Session.token);
      x.upload.onprogress = e => { if (e.lengthComputable && onLoaded) onLoaded(e.loaded); };
      x.onload = () => {
        let j = null; try { j = x.responseText ? JSON.parse(x.responseText) : null; } catch (e) {}
        if (x.status >= 200 && x.status < 300) return resolve(j || { received: offset + blob.size });
        const err = new ApiError(x.status, (j && j.error) || "Falha no envio (" + x.status + ").");
        if (j && typeof j.received === "number") err.received = j.received;
        reject(err);
      };
      x.onerror = () => reject(new ApiError(0, "Sem conexão com o servidor."));
      x.ontimeout = () => reject(new ApiError(0, "O envio demorou demais."));
      x.timeout = 120000;
      x.send(blob);
    });
  }

  // utilidades de texto/data
  const esc = s => String(s ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&#39;");
  const pad = n => String(n).padStart(2, "0");
  function fmtDate(v, withTime) {
    if (!v) return "—";
    const d = new Date(v); if (isNaN(d)) return "—";
    const s = pad(d.getDate()) + "/" + pad(d.getMonth() + 1) + "/" + d.getFullYear();
    return withTime === false ? s : s + " " + pad(d.getHours()) + ":" + pad(d.getMinutes());
  }
  function fmtBytes(n) { const u = ["B", "KB", "MB", "GB", "TB"]; let v = +n || 0, i = 0; while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; } return (Math.round(v * 10) / 10).toLocaleString("pt-BR") + " " + u[i]; }
  /** só imagens do próprio servidor (/media/...) */
  const mediaUrl = u => {
    if (typeof u !== "string" || !u) return "";
    if (/^https?:\/\//i.test(u)) { try { const x = new URL(u); if (x.origin !== location.origin) return ""; u = x.pathname; } catch (e) { return ""; } }   // v5.8.1: endereço completo do próprio servidor
    return /^\/media\/[a-z]+\/[a-f0-9]{32}\.(png|jpg|gif|webp)$/.test(u) ? u : "";
  };

  window.Vy = { Session, Api, ApiError, esc, fmtDate, fmtBytes, mediaUrl, pad };
})();
