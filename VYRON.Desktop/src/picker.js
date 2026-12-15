"use strict";
(async function () {
  const grid = document.getElementById("grid"), go = document.getElementById("go");
  let tab = "screen", sel = null;
  const all = await window.vyPicker.list();
  function draw() {
    const list = all.filter(s => (tab === "screen") === s.screen);
    grid.replaceChildren();
    if (!list.length) { const p = document.createElement("p"); p.className = "sub"; p.textContent = "Nada aqui."; grid.append(p); return; }
    for (const s of list) {
      const b = document.createElement("button"); b.className = "src" + (s.id === sel ? " on" : ""); b.type = "button";
      const im = s.thumb ? Object.assign(document.createElement("img"), { src: s.thumb, alt: "" }) : Object.assign(document.createElement("div"), { className: "ph" });
      const t = document.createElement("span"); t.textContent = s.name || (s.screen ? "Tela" : "Janela");
      b.append(im, t);
      b.onclick = () => { sel = s.id; go.disabled = false; draw(); };
      b.ondblclick = () => window.vyPicker.choose(s.id);
      grid.append(b);
    }
  }
  document.querySelectorAll(".tabs button").forEach(b => b.onclick = () => {
    tab = b.dataset.t; document.querySelectorAll(".tabs button").forEach(x => x.classList.toggle("on", x === b)); draw();
  });
  go.onclick = () => { if (sel) window.vyPicker.choose(sel); };
  document.getElementById("cancel").onclick = () => window.vyPicker.choose(null);
  document.addEventListener("keydown", e => { if (e.key === "Escape") window.vyPicker.choose(null); if (e.key === "Enter" && sel) window.vyPicker.choose(sel); });
  if (!all.some(s => s.screen)) document.querySelector('.tabs [data-t="window"]').click(); else draw();
})();
