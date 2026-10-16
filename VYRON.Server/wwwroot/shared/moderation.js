// VYRON — v6.3: telas de moderação (fila de denúncias e filtro de palavras), usadas pela versão web (servidor) e pelo painel /admin.
// Tudo que vem de usuários passa por esc(). O servidor confere as permissões de novo em cada ação.
"use strict";
(function () {
  const { esc, fmtDate } = window.Vy;
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => [...(r || document).querySelectorAll(s)];
  const GRAVE = ["menor", "ameaca", "risco", "dados", "autolesao"];
  const ACTION = {
    dismiss: ["Arquivar (não violou)", ""], resolve: ["Marcar resolvida", ""], delete: ["Apagar a mensagem", "danger"], warn: ["Avisar a pessoa", ""],
    support: ["💛 Enviar mensagem de apoio", "primary"], timeout: ["Silenciar", "danger"], suspend: ["Suspender a conta", "danger"],
    kick: ["Expulsar do servidor", "danger"], ban: ["Banir do servidor", "danger"], escalate: ["Repassar ao VYRON", ""], disable: ["Desativar a conta", "danger"]
  };
  /** v6.3 passo 3: durações para silenciar/suspender */
  const DURATIONS = [[10, "10 min"], [60, "1 hora"], [24 * 60, "24 horas"], [3 * 24 * 60, "3 dias"], [7 * 24 * 60, "7 dias"], [28 * 24 * 60, "28 dias"]];
  const durSelect = (cls, sel) => '<select class="input ' + cls + '" title="Por quanto tempo">' + DURATIONS.map(([m, t]) => '<option value="' + m + '"' + (m === sel ? " selected" : "") + ">" + t + "</option>").join("") + "</select>";
  const CARE = ["dismiss", "resolve", "support", "delete", "escalate"];   // passo 4: risco à própria pessoa nunca pune
  const DONE = { support: "mensagem de apoio enviada", timeout: "pessoa silenciada", suspend: "conta suspensa", view: "aberta na fila do servidor (o servidor decide)", open: "aberta", dismiss: "arquivada", resolve: "resolvida", delete: "mensagem apagada", warn: "pessoa avisada", kick: "expulso do servidor", ban: "banido do servidor", disable: "conta desativada" };
  const MATCH = { word: "palavra inteira", contains: "em qualquer lugar", regex: "expressão regular" };
  const ACT = { block: "não envia", hide: "esconde + avisa", flag: "só avisa a moderação" };

  function evidence(r) {
    const e = r.evidence || {};
    const where = e.servidor ? esc(e.servidor) + (e.canal ? " › #" + esc(e.canal) : "") : e.conversa ? "Mensagem direta: " + esc(e.conversa) : r.scope === "profile" ? "Perfil" : "";
    let h = where ? '<div class="muted small">' + where + "</div>" : "";
    if (Array.isArray(e.mensagens) && e.mensagens.length)
      h += '<div class="ev">' + e.mensagens.map(m => '<div class="' + (m.denunciada ? "hit" : "") + '"><span class="me">' + esc(m.autor || "") + ":</span> " + esc(m.content || (m.anexo ? "[arquivo " + m.anexo + "]" : "")) + (m.anexo && m.content ? " [arquivo " + esc(m.anexo) + "]" : "") + "</div>").join("") + "</div>";
    else if (e.perfil) h += '<div class="ev"><span class="me">Nome:</span> ' + esc(e.perfil.displayName || "") + "\n<span class=\"me\">Bio:</span> " + esc(e.perfil.bio || "") + "</div>";
    return h;
  }

  /** Lista de denúncias. opts: { actions: [..], can: {kick, ban}, onResolve: async (report, action, note) => {} } */
  function renderReports(box, list, opts) {
    if (!list.length) { box.innerHTML = '<div class="empty">Nenhuma denúncia aqui. 🎉</div>'; return; }
    box.innerHTML = '<div class="mod-list">' + list.map(r => {
      const grave = GRAVE.includes(r.reason), care = r.reason === "risco";
      const acts = (opts.actions || []).filter(a => (care ? CARE.includes(a) : a !== "support") && !(a === "kick" && opts.can && !opts.can.kick) && !(a === "ban" && opts.can && !opts.can.ban) && !(a === "delete" && !r.messageId));
      return '<div class="rep' + (care ? " care" : grave ? " grave" : "") + '" data-id="' + r.id + '"><div class="rh"><span class="tag' + (care ? " care" : grave ? " bad" : "") + '">' + (care ? "💛 " : "") + esc(r.reasonLabel) + "</span>" +
        '<span>contra <span class="who">' + esc(r.target) + "</span>" + (r.targetReports > 1 ? ' <span class="muted small">(' + r.targetReports + " denúncias)</span>" : "") + "</span>" +
        '<span class="muted small">por ' + esc(r.reporter) + "</span>" + (r.server && r.level === "site" ? '<span class="muted small">• ' + esc(r.server) + "</span>" : "") +
        '<span class="when">' + esc(fmtDate(r.createdAt)) + "</span></div>" + evidence(r) +
        (r.note ? '<div class="small"><b>Observação:</b> ' + esc(r.note) + "</div>" : "") +
        (r.ai ? '<div class="ai-verdict small ' + (r.ai.category === "ok" ? "ok" : r.ai.risk >= 70 ? "hi" : "") + '">🤖 <b>IA (' + esc(r.ai.provider) + "):</b> " + esc(r.ai.label) + (r.ai.category === "ok" ? "" : " — " + (+r.ai.risk || 0) + "%") + (r.ai.summary ? " · " + esc(r.ai.summary) : "") + ' <span class="muted">(sugestão — decida você)</span></div>' : "") +
        (care && r.status === "open" ? '<div class="note care-tip small">Isto <b>não</b> é para punir. Uma palavra sua pode ajudar: chame a pessoa com carinho, sem expor no canal. "Enviar mensagem de apoio" manda os contatos do CVV (188) sem dizer quem foi. Se houver perigo imediato, ligue 192 ou 190.</div>' : "") +
        (r.status === "open"
          ? '<div class="ra" style="margin-top:8px"><input class="input" placeholder="Recado / motivo (opcional)" maxlength="500">' + (acts.some(a => a === "timeout" || a === "suspend") ? durSelect("dur", 24 * 60) : "") +
            acts.map(a => '<button class="btn sm ' + ACTION[a][1] + '" data-a="' + a + '">' + ACTION[a][0] + "</button>").join("") + (opts.onRecord ? '<a class="small" data-rec="1">ver ficha</a>' : "") + "</div>"
          : '<div class="muted small" style="margin-top:6px">✔ ' + esc(r.status === "view" ? DONE.view : DONE[r.action] || r.status) + (r.handledBy ? " por " + esc(r.handledBy) : "") + (r.handledAt ? " em " + esc(fmtDate(r.handledAt)) : "") + (r.resolution ? " — " + esc(r.resolution) : "") + "</div>") +
        "</div>";
    }).join("") + "</div>";
    $$(".rep", box).forEach(card => {
      const r = list.find(x => x.id === +card.dataset.id);
      $$("[data-a]", card).forEach(b => b.onclick = async () => {
        const a = b.dataset.a, note = $("input", card).value.trim(), dur = $(".dur", card), minutes = dur ? +dur.value : 0;
        const what = ACTION[a][0] + (a === "timeout" || a === "suspend" ? " por " + dur.options[dur.selectedIndex].text : "");
        if (ACTION[a][1] === "danger" && !(opts.confirm ? await opts.confirm(ACTION[a][0], what + ": " + r.target + "?", ACTION[a][0], true) : window.confirm(what + " — " + r.target + "?"))) return;
        try { await opts.onResolve(r, a, note, minutes); } catch (e) { (opts.toast || alert)(e.message); }
      });
      const rec = $("[data-rec]", card); if (rec) rec.onclick = () => opts.onRecord(r);
    });
  }

  /** Lista de palavras. opts: { allowRegex, categories, onAdd(rule), onDelete(id), onTest(text) → resultado } */
  function renderFilter(box, data, opts) {
    const rules = data.rules || [];
    const cats = data.categories || [];
    box.innerHTML =
      '<div class="flt-add"><input class="input" id="fTerm" maxlength="200" placeholder="palavra ou expressão">' +
      '<select class="input" id="fMatch">' + Object.entries(MATCH).filter(([k]) => k !== "regex" || opts.allowRegex).map(([k, v]) => '<option value="' + k + '">' + v + "</option>").join("") + "</select>" +
      '<select class="input" id="fAct">' + Object.entries(ACT).map(([k, v]) => '<option value="' + k + '"' + (k === "hide" ? " selected" : "") + ">" + v + "</option>").join("") + "</select>" +
      '<select class="input" id="fCat">' + cats.map(c => '<option value="' + esc(c.id) + '">' + esc(c.label) + "</option>").join("") + "</select>" +
      '<button class="btn primary" id="fAdd">Adicionar</button></div><div class="error-text" id="fErr"></div>' +
      '<p class="muted small">Pega também variações: maiúsculas, acentos, letras trocadas por números (p0rr4), separadas (p.o.r.r.a) e repetidas (viadooo). "Palavra inteira" não pega dentro de outras palavras.</p>' +
      '<div class="card">' + (rules.length ? rules.map(x => '<div class="flt-row"><span class="t" title="' + esc(x.term) + '">' + esc(x.term) + '</span><span class="muted small">' + esc(MATCH[x.match] || x.match) + " • " + esc(ACT[x.action] || x.action) + " • " + esc(x.categoryLabel) + '</span><button class="btn sm link" data-del="' + x.id + '">Remover</button></div>').join("") : '<p class="muted" style="margin:0">Nenhum termo ainda.</p>') + "</div>" +
      '<h4 style="margin:18px 0 6px">Testar uma frase</h4><div class="flt-add"><input class="input" id="fTest" maxlength="500" placeholder="escreva uma frase para ver o que acontece"><button class="btn" id="fRun">Testar</button></div><div id="fOut" class="small"></div>';
    $("#fAdd", box).onclick = async () => {
      $("#fErr", box).textContent = "";
      try { await opts.onAdd({ term: $("#fTerm", box).value.trim(), match: $("#fMatch", box).value, action: $("#fAct", box).value, category: $("#fCat", box).value }); }
      catch (e) { $("#fErr", box).textContent = e.message; }
    };
    $$("[data-del]", box).forEach(b => b.onclick = async () => { try { await opts.onDelete(+b.dataset.del); } catch (e) { $("#fErr", box).textContent = e.message; } });
    $("#fRun", box).onclick = async () => {
      try {
        const r = await opts.onTest($("#fTest", box).value);
        $("#fOut", box).innerHTML = "<b>Resultado:</b> " + esc(r.outcome) + (r.support ? '<div class="note care-tip">💛 ' + esc(r.support) + "</div>" : "") + (r.message ? '<div class="error-text">' + esc(r.message) + "</div>" : "") +
          (r.hits && r.hits.length ? "<ul>" + r.hits.map(h => "<li>" + esc(h.term) + " — " + esc(ACT[h.action] || h.action) + " (" + esc(h.category) + ", " + (h.global ? "lista do VYRON" : "lista do servidor") + ")</li>").join("") + "</ul>" : "");
      } catch (e) { $("#fOut", box).textContent = e.message; }
    };
  }

  /** v6.3 passo 3: ficha da pessoa (pontos ativos, histórico, punições). */
  function recordHtml(d) {
    return '<p><b style="font-size:20px;color:var(--text)">' + d.points + "</b> ponto(s) ativo(s)</p>" +
      "<h4>Punições</h4>" + (d.sanctions.length ? '<div class="card">' + d.sanctions.map(s => '<div class="flt-row"><span class="t">' + (s.kind === "suspension" ? "Suspensão" : "Silenciado") + (s.automatic ? " (automático)" : "") + '</span><span class="muted small">até ' + esc(fmtDate(s.until)) + (s.active ? " • ativa" : s.liftedAt ? " • retirada" : " • terminou") + " — " + esc(s.reason) + "</span></div>").join("") + "</div>" : '<p class="muted">Nenhuma.</p>') +
      "<h4>Infrações</h4>" + (d.infractions.length ? '<div class="card">' + d.infractions.map(i => '<div class="flt-row"><span class="t">+' + i.points + " " + esc(i.category) + '</span><span class="muted small">' + esc(fmtDate(i.createdAt)) + " • " + esc(i.source) + " • " + (i.active ? "vale até " + esc(fmtDate(i.expiresAt, false)) : "vencida") + "</span></div>").join("") + "</div>" : '<p class="muted">Nenhuma.</p>');
  }

  /** v6.3 passo 3: editor da escada (degraus: pontos → ação [+ tempo]). kinds: [["timeout","Silenciar"],["kick","Expulsar"]] */
  function ladderEditor(box, steps, kinds) {
    const row = s => '<div class="flt-row lad"><input class="input lp" type="number" min="1" max="1000" value="' + (s.points || 1) + '" style="width:90px"> pontos →' +
      '<select class="input la">' + kinds.map(([k, t]) => '<option value="' + k + '"' + (k === s.action ? " selected" : "") + ">" + t + "</option>").join("") + "</select>" +
      durSelect("lm", s.minutes || 24 * 60) + '<button class="btn sm link" data-rm="1">remover</button></div>';
    const draw = list => {
      box.innerHTML = '<div class="card lad-list">' + list.map(row).join("") + '</div><button class="btn sm" data-addstep="1">+ degrau</button>';
      const sync = () => $$(".lad", box).forEach(r => { const needs = ["timeout", "suspend"].includes($(".la", r).value); $(".lm", r).style.visibility = needs ? "visible" : "hidden"; });
      $$(".la", box).forEach(s => s.onchange = sync); sync();
      $$("[data-rm]", box).forEach((b, i) => b.onclick = () => { const cur = read(); cur.splice(i, 1); draw(cur); });
      $("[data-addstep]", box).onclick = () => { const cur = read(); cur.push({ points: (cur.length ? cur[cur.length - 1].points : 0) + 3, action: kinds[0][0], minutes: 60 }); draw(cur); };
    };
    const read = () => $$(".lad", box).map(r => ({ points: +$(".lp", r).value || 1, action: $(".la", r).value, minutes: +$(".lm", r).value || 0 }));
    draw(steps.map(s => ({ points: s.points, action: s.action, minutes: s.minutes })));
    return { read };
  }

  /** v6.3 passo 4: corpo do recado de apoio (texto + contatos). */
  function supportHtml(e) {
    const res = (e.resources || []).map(r => '<div class="sup-row"><div><b>' + esc(r.name) + "</b>" + (r.phone ? ' — <a href="tel:' + esc(r.phone) + '">' + esc(r.phone) + "</a>" : "") +
      (r.url ? ' — <a href="' + esc(r.url) + '" target="_blank" rel="noopener">' + esc(r.url.replace(/^https?:\/\//, "")) + "</a>" : "") + '</div><div class="muted small">' + esc(r.detail || "") + "</div></div>").join("");
    return '<p style="white-space:pre-wrap;margin-top:0">' + esc(e.text || "") + '</p><div class="card support-list">' + res + "</div>";
  }

  window.VyMod = { supportHtml, renderReports, renderFilter, recordHtml, ladderEditor, durSelect };
})();
