// v7.64 — Figurinhas na web (e no app do celular, quando a página aparece): animadas (WEBP do WhatsApp, GIF, PNG animado)
// com som opcional que toca quando a pessoa toca nela. "Minhas figurinhas" (coleção da conta, até 300), criar uma nova
// (imagem + som de um arquivo ou gravado na hora, até 15 s), salvar a que recebeu e importar as do WhatsApp
// (arquivo .webp compartilhado, arrastado, colado ou escolhido → "Enviar como figurinha").
(function () {
  "use strict";
  const { Api, esc } = window.Vy;
  const A = () => window.VyApp;
  const $ = (s, r) => (r || document).querySelector(s);
  const MAX = 1024 * 1024, MAX_SOUND_MS = 15000;
  const img = k => "/api/stickers/" + k + "/img", snd = k => "/api/stickers/" + k + "/snd";

  let mine = null, loading = null, pop = null, player = null, playing = "";

  function load(force) {
    if (mine && !force) return Promise.resolve(mine);
    if (loading && !force) return loading;
    loading = Api.get("/api/stickers").then(l => { mine = l || []; loading = null; return mine; }).catch(e => { loading = null; throw e; });
    return loading;
  }
  const has = k => !!(mine && mine.some(s => s.key === k));

  /** a figurinha dentro da mensagem */
  function html(m) {
    const s = m.sticker || {}, k = String(s.key || "");
    if (!/^[a-f0-9]{32}$/.test(k)) return '<div class="body">' + esc(m.content || "🏷️ Figurinha") + "</div>";
    if (mine === null) load().then(() => refreshSave()).catch(() => {});
    return '<div class="stk' + (s.sound ? " has-snd" : "") + '" data-stk="' + k + '"' + (s.sound ? ' data-snd="1" title="Tocar o som"' : "") + '>' +
      '<img src="' + img(k) + '" alt="Figurinha" loading="lazy" draggable="false">' +
      (s.sound ? '<span class="stk-snd" aria-hidden="true">🔊</span>' : "") +
      '<button class="stk-save' + (mine === null || has(k) ? " hidden" : "") + '" data-stksave="' + k + '" title="Salvar nas minhas figurinhas">＋</button></div>';
  }
  function refreshSave() { document.querySelectorAll("[data-stksave]").forEach(b => b.classList.toggle("hidden", has(b.dataset.stksave))); }

  function play(el) {
    const k = el.dataset.stk;
    if (player && playing === k) { player.pause(); player = null; playing = ""; el.classList.remove("playing"); return; }
    if (player) { player.pause(); document.querySelectorAll(".stk.playing").forEach(x => x.classList.remove("playing")); }
    player = new Audio(snd(k)); playing = k; el.classList.add("playing");
    const end = () => { el.classList.remove("playing"); if (playing === k) { player = null; playing = ""; } };
    player.addEventListener("ended", end); player.addEventListener("error", end);
    const me = player; setTimeout(() => { if (player === me) { me.pause(); end(); } }, 15500);   // v7.66: som de figurinha toca no máximo 15 s (mesmo se o arquivo for mais longo)
    player.play().catch(end);
  }

  async function save(k, btn) {
    try { if (btn) btn.disabled = true; const s = await Api.post("/api/stickers/" + k + "/save"); await load(); if (!has(k)) mine.unshift(s); refreshSave(); A().toast("Figurinha salva nas suas figurinhas.", true); }
    catch (e) { A().toast(e.message); } finally { if (btn) btn.disabled = false; }
  }

  document.addEventListener("click", e => {
    const sv = e.target.closest("[data-stksave]");
    if (sv) { e.preventDefault(); e.stopPropagation(); save(sv.dataset.stksave, sv); return; }
    const st = e.target.closest(".msg .stk[data-snd]");
    if (st) { e.preventDefault(); play(st); }
  }, true);

  // ── escolher a figurinha (botão 🏷️ do campo de mensagem) ──
  function close() { if (pop) { pop.remove(); pop = null; document.removeEventListener("mousedown", outside, true); } }
  function outside(e) { if (pop && !pop.contains(e.target) && !e.target.closest('[data-act="sticker"]')) close(); }
  async function open(anchor, send) {
    if (pop) { close(); return; }
    pop = document.createElement("div"); pop.className = "picker stk-pick";
    pop.innerHTML = '<div class="ttl">Minhas figurinhas</div><div class="stk-grid"><div class="muted small" style="padding:8px">Carregando…</div></div>';
    document.body.appendChild(pop); place(anchor);
    document.addEventListener("mousedown", outside, true);
    let list = [];
    try { list = await load(true); } catch (e) { A().toast(e.message); }
    if (!pop) return;
    const grid = $(".stk-grid", pop);
    grid.innerHTML = '<button class="stk-new" data-new title="Nova figurinha (imagem e, se quiser, um som)">＋<small>Nova</small></button>' +
      list.map(s => '<button class="stk-cell" data-k="' + s.key + '" title="' + (s.sound ? "Com som — " : "") + 'clique para enviar • botão direito para tirar">' +
        '<img src="' + img(s.key) + '" alt="" loading="lazy" draggable="false">' + (s.sound ? "<i>🔊</i>" : "") + "</button>").join("") +
      (list.length ? "" : '<div class="muted small" style="grid-column:1/-1;padding:6px">Nenhuma ainda. Crie uma ou salve as que receber (botão ＋ na figurinha). As do WhatsApp: compartilhe ou arraste o arquivo para cá.</div>');
    place(anchor);
    grid.addEventListener("click", e => {
      if (e.target.closest("[data-new]")) { close(); create(null, send); return; }
      const c = e.target.closest("[data-k]"); if (!c) return;
      close(); send(c.dataset.k);
    });
    grid.addEventListener("contextmenu", e => {
      const c = e.target.closest("[data-k]"); if (!c) return;
      e.preventDefault(); remove(c.dataset.k, c);
    });
  }
  function place(anchor) {
    if (!pop) return;
    const r = anchor.getBoundingClientRect(), w = pop.offsetWidth, ph = pop.offsetHeight;
    pop.style.left = Math.max(8, Math.min(innerWidth - w - 8, r.right - w)) + "px";
    pop.style.top = (r.top - ph - 6 > 8 ? r.top - ph - 6 : Math.min(innerHeight - ph - 8, r.bottom + 6)) + "px";
  }
  async function remove(k, cell) {
    if (!(await A().confirmBox("Tirar figurinha", "Tirar esta figurinha das suas figurinhas? As mensagens já enviadas continuam com ela.", "Tirar", true))) return;
    try { await Api.del("/api/stickers/" + k); if (mine) mine = mine.filter(s => s.key !== k); if (cell) cell.remove(); refreshSave(); }
    catch (e) { A().toast(e.message); }
  }

  // ── nova figurinha: imagem + som opcional (arquivo ou gravado) ──
  function durationOf(blob) {
    return new Promise(res => {
      const u = URL.createObjectURL(blob), a = new Audio();
      const done = v => { URL.revokeObjectURL(u); res(v); };
      a.preload = "metadata";
      a.onloadedmetadata = () => {
        if (isFinite(a.duration) && a.duration > 0) return done(Math.round(a.duration * 1000));
        a.currentTime = 1e7; a.ontimeupdate = () => { a.ontimeupdate = null; done(isFinite(a.duration) ? Math.round(a.duration * 1000) : 0); };   // webm gravado: a duração aparece depois de pular para o fim
      };
      a.onerror = () => done(0);
      a.src = u;
      setTimeout(() => done(0), 5000);
    });
  }

  /** abre a janela "Nova figurinha" (file = imagem já escolhida, ex.: a do WhatsApp). send(key) manda depois de salvar. */
  function create(file, send) {
    let image = file || null, sound = null, soundMs = 0, rec = null, recStart = 0, recTimer = 0, url = "";
    const back = A().modal("Nova figurinha",
      '<div class="stk-make"><div class="stk-prev" id="stkPrev">' + (image ? "" : '<span class="muted small">Escolha uma imagem<br>(WEBP do WhatsApp, PNG, GIF ou JPG — até 1 MB)</span>') + '</div>' +
      '<div class="stk-side"><button class="btn sm" id="stkPick">🖼️ Escolher imagem</button>' +
      '<div class="field" style="margin-top:12px"><label>Som ao tocar (opcional, até 15 s)</label>' +
      '<div class="row" style="gap:6px;flex-wrap:wrap"><button class="btn sm" id="stkSndFile">🎵 Arquivo de som</button>' +
      (window.MediaRecorder && navigator.mediaDevices ? '<button class="btn sm" id="stkRec">🎙 Gravar</button>' : "") + "</div>" +
      '<div class="muted small" id="stkSndInfo" style="margin-top:6px">Sem som</div></div></div></div>' +
      '<input type="file" id="stkImgIn" class="hidden" accept="image/webp,image/png,image/gif,image/jpeg"><input type="file" id="stkSndIn" class="hidden" accept="audio/*">' +
      '<div class="error-text"></div>',
      [{ text: "Cancelar", cls: "link" },
       { text: "Salvar", onClick: () => upload(false) },
       ...(send ? [{ text: "Salvar e enviar", cls: "primary", onClick: () => upload(true) }] : [])]);
    const err = $(".error-text", back);
    const showImg = () => {
      if (url) URL.revokeObjectURL(url);
      url = image ? URL.createObjectURL(image) : "";
      $("#stkPrev", back).innerHTML = image ? '<img src="' + url + '" alt="">' : "";
    };
    const showSnd = () => {
      const i = $("#stkSndInfo", back);
      i.innerHTML = sound ? "🔊 " + (soundMs / 1000).toFixed(1).replace(".", ",") + ' s <a href="#" id="stkSndPlay">ouvir</a> · <a href="#" id="stkSndDel">tirar</a>' : "Sem som";
      if (sound) {
        $("#stkSndPlay", back).onclick = e => { e.preventDefault(); const u = URL.createObjectURL(sound), a = new Audio(u); a.onended = () => URL.revokeObjectURL(u); a.play().catch(() => {}); };
        $("#stkSndDel", back).onclick = e => { e.preventDefault(); sound = null; soundMs = 0; showSnd(); };
      }
    };
    $("#stkPick", back).onclick = () => $("#stkImgIn", back).click();
    $("#stkImgIn", back).onchange = e => { const f = e.target.files[0]; e.target.value = ""; if (!f) return; if (f.size > MAX) { err.textContent = "A figurinha pode ter no máximo 1 MB."; return; } err.textContent = ""; image = f; showImg(); };
    $("#stkSndFile", back).onclick = () => $("#stkSndIn", back).click();
    $("#stkSndIn", back).onchange = async e => {
      const f = e.target.files[0]; e.target.value = ""; if (!f) return;
      if (f.size > MAX) { err.textContent = "O som pode ter no máximo 1 MB."; return; }
      const ms = await durationOf(f);
      if (ms && (ms < 300 || ms > MAX_SOUND_MS)) { err.textContent = "O som precisa ter de 0,3 a 15 segundos."; return; }
      err.textContent = ""; sound = f; soundMs = ms || 3000; showSnd();
    };
    const recBtn = $("#stkRec", back);
    if (recBtn) recBtn.onclick = async () => {
      if (rec) { rec.stop(); return; }
      try {
        const stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true } });
        const type = ["audio/webm;codecs=opus", "audio/ogg;codecs=opus", "audio/mp4"].find(t => MediaRecorder.isTypeSupported && MediaRecorder.isTypeSupported(t)) || "";
        rec = new MediaRecorder(stream, type ? { mimeType: type, audioBitsPerSecond: 64000 } : undefined);
        const parts = [];
        rec.ondataavailable = e => { if (e.data && e.data.size) parts.push(e.data); };
        rec.onstop = () => {
          clearInterval(recTimer); stream.getTracks().forEach(t => t.stop());
          const ms = Date.now() - recStart; rec = null; recBtn.textContent = "🎙 Gravar";
          if (ms < 300) { err.textContent = "Gravação curta demais."; return; }
          sound = new Blob(parts, { type: (parts[0] && parts[0].type) || type || "audio/webm" }); soundMs = Math.min(MAX_SOUND_MS, ms); showSnd();
        };
        rec.start(250); recStart = Date.now(); err.textContent = "";
        recTimer = setInterval(() => { const s = (Date.now() - recStart) / 1000; recBtn.textContent = "⏹ Parar (" + s.toFixed(0) + " s)"; if (s * 1000 >= MAX_SOUND_MS) rec && rec.stop(); }, 200);
        recBtn.textContent = "⏹ Parar (0 s)";
      } catch (e) { err.textContent = "Não deu para usar o microfone."; rec = null; }
    };
    const obs = new MutationObserver(() => { if (!back.isConnected) { obs.disconnect(); if (rec) try { rec.stop(); } catch (x) {} if (url) URL.revokeObjectURL(url); } });
    obs.observe(document.body, { childList: true });
    showImg(); showSnd();

    async function upload(andSend) {
      if (!image) { err.textContent = "Escolha a imagem da figurinha."; return false; }
      if (rec) { err.textContent = "Pare a gravação antes de salvar."; return false; }
      const f = new FormData();
      f.append("image", image, image.name || "figurinha.webp");
      if (sound) { f.append("sound", sound, "som." + ((sound.type || "").includes("mp4") ? "m4a" : (sound.type || "").includes("ogg") ? "ogg" : (sound.type || "").includes("mpeg") ? "mp3" : "webm")); f.append("soundMs", String(Math.round(soundMs))); }
      const s = await Api.upload("/api/stickers", f, null);
      await load().catch(() => {});
      if (mine && !has(s.key)) mine.unshift(s);
      refreshSave();
      if (andSend && send) send(s.key); else A().toast("Figurinha salva. Ela fica no botão 🏷️.", true);
    }
  }

  /** arquivo .webp pequeno = figurinha do WhatsApp (o WhatsApp compartilha a figurinha assim) */
  const looksSticker = f => f && f.size > 0 && f.size <= MAX && (/^image\/webp$/i.test(f.type || "") || /\.webp$/i.test(f.name || ""));

  /**
   * Antes de enviar arquivos: se vierem figurinhas do WhatsApp, pergunta se é para mandar como figurinha.
   * Devolve os arquivos que ainda devem ir como arquivo (lista vazia = nada a mais para enviar).
   */
  function intercept(files, send) {
    const st = files.filter(looksSticker);
    if (!st.length || !send) return Promise.resolve(files);
    const rest = files.filter(f => !looksSticker(f));
    return new Promise(res => {
      let done = false; const fin = v => { if (!done) { done = true; res(v); } };
      const back = A().modal(st.length === 1 ? "Figurinha" : st.length + " figurinhas",
        '<div class="stk-row">' + st.slice(0, 8).map((f, i) => '<img data-i="' + i + '" alt="">').join("") + "</div>" +
        '<p class="muted small">Parece figurinha do WhatsApp. Mande como figurinha (animada, como lá) — ela também fica nas suas figurinhas. Para pôr um som, use “Com som…”.</p>',
        [{ text: "Enviar como imagem", cls: "link", onClick: () => fin(files) },
         ...(st.length === 1 ? [{ text: "Com som…", onClick: () => { fin(rest); create(st[0], send); } }] : []),
         { text: "Enviar figurinha" + (st.length > 1 ? "s" : ""), cls: "primary", onClick: async () => {
           for (const f of st) {
             const fd = new FormData(); fd.append("image", f, f.name || "figurinha.webp");
             const s = await Api.upload("/api/stickers", fd, null);
             if (mine && !has(s.key)) mine.unshift(s);
             await send(s.key);
           }
           refreshSave(); fin(rest);
         } }]);
      const urls = [];
      back.querySelectorAll("img[data-i]").forEach(im => { const u = URL.createObjectURL(st[+im.dataset.i]); urls.push(u); im.src = u; });
      const obs = new MutationObserver(() => { if (!back.isConnected) { obs.disconnect(); urls.forEach(u => URL.revokeObjectURL(u)); fin([]); } });
      obs.observe(document.body, { childList: true });
    });
  }

  window.VyStickers = { html, open, create, intercept, load, looksSticker, close };
})();
