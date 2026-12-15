// VYRON web — markdown no estilo Discord (mesmas regras da página de chat do app). Tudo é escapado antes;
// só sobram as tags que este arquivo cria. Links: só http/https, abrem em nova aba sem enviar de onde veio.
"use strict";
(function () {
  const esc = s => String(s ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&#39;");

  // v7.38: realce de código (o mesmo da página de chat do app do Windows, tema One Dark)
  const KW = new Set(("abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern " +
    "false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public " +
    "readonly record ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using var virtual void volatile while " +
    "yield get set init required let function export import from extends implements super undefined declare type keyof module def elif lambda pass raise with not and or None True False self " +
    "nonlocal global del print fn mut impl pub use crate match loop where trait func go defer chan package map range select val fun when data companion end then begin echo local").split(" "));
  const HASH_COMMENT = new Set(["py","python","sh","bash","shell","yaml","yml","ps1","powershell","rb","ruby","r","toml","dockerfile","conf"]);
  function highlight(code, lang) {
    lang = (lang || "").toLowerCase();
    const hash = HASH_COMMENT.has(lang);
    const re = new RegExp([
      hash ? "(#.*$)" : "(\\/\\/.*$|\\/\\*[\\s\\S]*?\\*\\/|<!--[\\s\\S]*?-->)",
      "(\"\"\"[\\s\\S]*?\"\"\"|\"(?:\\\\.|[^\"\\\\\\n])*\"|'(?:\\\\.|[^'\\\\\\n])*'|`(?:\\\\.|[^`\\\\])*`)",
      "\\b(0x[0-9a-fA-F]+|\\d+(?:\\.\\d+)?[fFdDmMlL]?)\\b",
      "\\b([A-Za-z_$][\\w$]*)(?=\\s*\\()",
      "\\b([A-Za-z_$][\\w$]*)\\b"
    ].join("|"), "gm");
    let out = "", last = 0, m;
    while ((m = re.exec(code))) {
      out += esc(code.slice(last, m.index));
      const t = m[0];
      if (m[1]) out += '<span class="tk-c">' + esc(t) + "</span>";
      else if (m[2]) out += '<span class="tk-s">' + esc(t) + "</span>";
      else if (m[3]) out += '<span class="tk-n">' + esc(t) + "</span>";
      else if (m[4]) out += KW.has(t) ? '<span class="tk-k">' + esc(t) + "</span>" : '<span class="tk-f">' + esc(t) + "</span>";
      else if (m[5]) out += KW.has(t) ? '<span class="tk-k">' + esc(t) + "</span>" : /^[A-Z][a-z0-9]/.test(t) ? '<span class="tk-t">' + esc(t) + "</span>" : esc(t);
      last = re.lastIndex;
      if (t.length === 0) re.lastIndex++;
    }
    return out + esc(code.slice(last));
  }

  /**
   * text: conteúdo da mensagem; opts.usernames: nomes conhecidos (para @menções); opts.emojis: Map nome → url do servidor
   */
  function markdown(text, opts) {
    opts = opts || {};
    const keep = [];
    const hold = html => "\u0000" + (keep.push(html) - 1) + "\u0000";
    let s = String(text ?? "").replace(/\u0000/g, "");
    // v7.38: com cores por linguagem, botão "Copiar" e o nome da linguagem (igual ao app do Windows)
    s = s.replace(/```(?:([\w#+.-]+)\n)?([\s\S]*?)```/g, (_, lang, body) => {
      body = body.replace(/^\n+|\n+$/g, "");
      return hold('<pre class="code" data-lang="' + esc(lang || "") + '"><button class="copy" data-act="copycode" type="button">Copiar</button><code>' + highlight(body, lang) + "</code>" +
        (lang ? '<span class="lang">' + esc(lang) + "</span>" : "") + "</pre>");
    });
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
    if ((opts.usernames && opts.usernames.length) || opts.all) {
      s = s.replace(/(^|[\s(])@([\w.\-]{2,32})/g, (all, pre, name) => {
        // v7.75: @all = todos do canal (realçado como menção; não abre perfil)
        const bare = name.replace(/[.\-]+$/, "");
        if (opts.all && bare.toLowerCase() === "all") return pre + '<span class="mt mt-all">@all</span>' + esc(name.slice(bare.length));
        const u = (opts.usernames || []).find(x => x.toLowerCase() === name.toLowerCase());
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

  window.VyMd = { markdown, jumbo, highlight };
})();
