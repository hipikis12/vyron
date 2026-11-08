// VYRON web — markdown no estilo Discord (mesmas regras da página de chat do app). Tudo é escapado antes;
// só sobram as tags que este arquivo cria. Links: só http/https, abrem em nova aba sem enviar de onde veio.
"use strict";
(function () {
  const esc = s => String(s ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&#39;");

  /**
   * text: conteúdo da mensagem; opts.usernames: nomes conhecidos (para @menções); opts.emojis: Map nome → url do servidor
   */
  function markdown(text, opts) {
    opts = opts || {};
    const keep = [];
    const hold = html => "\u0000" + (keep.push(html) - 1) + "\u0000";
    let s = String(text ?? "").replace(/\u0000/g, "");
    s = s.replace(/```(?:([\w#+.-]+)\n)?([\s\S]*?)```/g, (_, lang, body) => hold("<pre>" + esc(body.replace(/^\n+|\n+$/g, "")) + "</pre>"));
    s = s.replace(/``([^`]+)``|`([^`\n]+)`/g, (_, a, b) => hold("<code>" + esc(a || b) + "</code>"));
    s = s.replace(/\bhttps?:\/\/[^\s<]+[^\s<.,:;"')\]!?]/gi, url => hold('<a href="' + esc(url) + '" target="_blank" rel="noopener noreferrer nofollow">' + esc(url) + "</a>"));
    s = esc(s);
    if (opts.emojis && opts.emojis.size)
      s = s.replace(/:([a-z0-9_]{2,32}):/g, (all, name) => {
        const u = opts.emojis.get(name);
        return u ? hold('<img class="cemoji" src="' + esc(u) + '" alt=":' + name + ':" title=":' + name + ':" draggable="false">') : all;
      });
    const out = []; let quote = [];
    const flush = () => { if (quote.length) { out.push("<blockquote>" + quote.join("\n") + "</blockquote>"); quote = []; } };
    for (const line of s.split("\n")) {
      const q = /^&gt; ?(.*)$/.exec(line);
      if (q) { quote.push(q[1]); continue; }
      flush(); out.push(line);
    }
    flush();
    s = out.join("\n").replace(/<\/blockquote>\n/g, "</blockquote>");
    s = s.replace(/\|\|([\s\S]+?)\|\|/g, '<span class="spoiler">$1</span>')
         .replace(/\*\*\*([^*]+?)\*\*\*/g, "<b><i>$1</i></b>")
         .replace(/\*\*([^*]+?)\*\*/g, "<b>$1</b>")
         .replace(/__([^_]+?)__/g, "<u>$1</u>")
         .replace(/(^|[^\w*])\*([^*\n]+?)\*(?!\w)/g, "$1<i>$2</i>")
         .replace(/(^|[^\w])_([^_\n]+?)_(?!\w)/g, "$1<i>$2</i>")
         .replace(/~~([^~]+?)~~/g, "<s>$1</s>");
    if (opts.usernames && opts.usernames.length) {
      s = s.replace(/(^|[\s(])@([\w.\-]{2,32})/g, (all, pre, name) => {
        const u = opts.usernames.find(x => x.toLowerCase() === name.toLowerCase());
        return u ? pre + '<span class="mt" data-mt="' + esc(u) + '">@' + esc(u) + "</span>" : all;
      });
    }
    return s.replace(/\u0000(\d+)\u0000/g, (_, i) => keep[+i]);
  }

  /** mensagem só com emojis do servidor (fica grande) */
  function jumbo(text, emojis) {
    const t = String(text || "").trim();
    if (!t || !emojis || !emojis.size) return false;
    const parts = t.split(/\s+/);
    return parts.length <= 27 && parts.every(p => { const c = /^:([a-z0-9_]{2,32}):$/.exec(p); return c && emojis.has(c[1]); });
  }

  window.VyMd = { markdown, jumbo };
})();
