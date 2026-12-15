"""v7.51 — Testes de unidade das funções PURAS da página do Estúdio (studio.html), uma a uma.

Os outros testes (test_pages.py) simulam o app e conferem o comportamento da tela inteira. Aqui cada função pequena
(filtro de palavrão, nome de quem fala, texto da voz, o que é pergunta para a IA, configuração da apresentadora)
é chamada direto, com entradas boas e ruins — é o que protege a live de uma alteração que "quebra sem ninguém ver".

Rodar (precisa de Python + playwright):
    pip install playwright && python -m playwright install chromium
    cp VYRON/Web/studio.html /tmp/studio && python tools/page-tests/test_studio_units.py /tmp/studio
"""
import json, threading, http.server, functools, sys, os
from playwright.sync_api import sync_playwright

ROOT = sys.argv[1]
class Q(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8766), functools.partial(Q, directory=ROOT))
threading.Thread(target=srv.serve_forever, daemon=True).start()

# o app (WebView2) é trocado por um objeto de mentira que só guarda o que a página manda
WEBVIEW = """
window.__posts = []; window.__listeners = [];
window.chrome = window.chrome || {};
window.chrome.webview = { postMessage: o => window.__posts.push(JSON.parse(JSON.stringify(o))), addEventListener: (t, f) => window.__listeners.push(f) };
window.__send = d => window.__listeners.forEach(f => f({ data: d }));
window.__vyAllTabs = true;
"""
fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Teste de unidade (Estúdio)::" + msg[:900], flush=True)

with sync_playwright() as p:
    b = p.chromium.launch()
    pg = b.new_context().new_page(); pg.add_init_script(WEBVIEW)
    errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
    pg.goto("http://127.0.0.1:8766/studio.html"); pg.wait_for_timeout(300)
    pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": json.dumps({"voice": {"filter": True}, "ai": {"on": True}}), "logo": "", "folder": "C:\\\\V", "pcAudio": False, "dests": [], "ffmpeg": False, "quick": False, "aiKey": True})
    pg.wait_for_timeout(600)
    ev = lambda js, arg=None: pg.evaluate(js, arg) if arg is not None else pg.evaluate(js)

    # ── isBlocked: o filtro que decide o que a voz e o vídeo NÃO mostram ──
    for texto, esperado, porque in [
        ("oi gente, tudo bem?", False, "frase normal passa"),
        ("vai tomar no cu", True, "palavrão direto"),
        ("t0m4r n0 cu", True, "palavrão com números no lugar de letras"),
        ("f d p", True, "letras soltas juntas"),
        ("vai se matar", True, "frase de ódio"),
        ("acesse www.site.com agora", True, "link"),
        ("https://exemplo.xyz", True, "link com endereço"),
        ("caralhooooo", True, "letra repetida"),
        ("", False, "vazio"),
    ]:
        check(ev("t => isBlocked(t)", texto) == esperado, f"isBlocked: {porque} ({texto!r})")
    ev("cfg.voice.block = 'banana, abacaxi'; 0")
    check(ev("isBlocked('eu amo banana')") and not ev("isBlocked('eu amo uva')"), "isBlocked: palavras da própria pessoa bloqueiam (e só elas)")
    ev("cfg.voice.block = ''; cfg.voice.filter = false; 0")
    check(not ev("isBlocked('vai tomar no cu')"), "isBlocked: com o filtro desligado, só vale a lista da pessoa")
    ev("cfg.voice.filter = true; 0")

    # ── cleanName: o nome que aparece no vídeo e é falado ──
    check(ev("cleanName('João_Silva 😀')") == "João Silva", "cleanName: tira emoji e troca _ por espaço")
    check(ev("cleanName('😀😀😀')") == "alguém", "cleanName: nome só de emoji vira 'alguém'")
    check(ev("cleanName('a'.repeat(100))").__len__() == 24, "cleanName: no máximo 24 letras")
    check(ev("cleanName('vai tomar no cu')") == "alguém", "cleanName: nome com palavrão vira 'alguém'")
    check(ev("cleanName(null)") == "alguém", "cleanName: vazio vira 'alguém'")

    # ── speechText: o que a voz lê ──
    check(ev("speechText('kkkkkkkkkkk')") == "kkk", "speechText: risada comprida encurta")
    check(ev("speechText('😀😀')") == "", "speechText: só emoji = nada a falar")
    check(ev("speechText('oi\\n\\tgente')") == "oi gente", "speechText: quebra de linha e tab viram espaço")
    longo = ev("speechText('palavra '.repeat(60))")
    check(len(longo) <= 140 and not longo.endswith(" "), "speechText: corta em 140 letras, sem deixar palavra pela metade")
    check(len(ev("speechText('abc '.repeat(100), 50)")) <= 50, "speechText: o limite pode ser mudado")

    # ── aiQuestion: o que vai para a IA ──
    ev("cfg.ai.mode = 'q'; 0")
    for texto, esperado, porque in [
        ("qual a melhor comida daqui?", "qual a melhor comida daqui?", "comentário com ?"),
        ("!pergunta onde fica a praça?", "onde fica a praça?", "!pergunta tira o comando"),
        ("/p que horas são", "que horas são", "/p também vale"),
        ("!pergunta   :  oi tudo?", "oi tudo?", "!pergunta tira : e espaços"),
        ("!p oi", None, "pergunta curta demais"),
        ("oi?", None, "comentário curto demais"),
        ("?????????", None, "só sinais, sem letras"),
        ("sem interrogação nenhuma", None, "comentário sem ?"),
    ]:
        check(ev("t => aiQuestion(t)", texto) == esperado, f"aiQuestion: {porque}")
    ev("cfg.ai.mode = 'cmd'; 0")
    check(ev("aiQuestion('qual a melhor comida daqui?')") is None and ev("aiQuestion('!pergunta onde fica?')") == "onde fica?", "aiQuestion: no modo 'só !pergunta', o ? sozinho não vale")

    # ── fixHost: a configuração da apresentadora sempre sai válida ──
    h = ev("fixHost({style: 'gritando', hello: undefined, jokes: false, jokeMin: 7, channel: 'c'.repeat(200), extra: 'e'.repeat(500)})")
    check(h["style"] == "normal" and h["hello"] is True and h["jokes"] is False and h["jokeMin"] == 5 and len(h["channel"]) == 60 and len(h["extra"]) == 200, "fixHost: tom/intervalo inválidos voltam ao padrão, textos são cortados")
    h = ev("fixHost(null)")
    check(h == {"style": "normal", "hello": True, "jokes": True, "jokeMin": 5, "channel": "", "extra": ""}, "fixHost: sem configuração = padrão (boas-vindas e piadas ligadas, 5 min)")
    check(ev("fixHost({style:'party', jokeMin:'10'})")["style"] == "party" and ev("fixHost({jokeMin:'10'})")["jokeMin"] == 10, "fixHost: aceita 'party' e o intervalo como texto")

    # ── fix748: endereços dos canais das outras plataformas ──
    ev("cfg.src = {tw: 'x'.repeat(500), yt: null, kk: 5, icons: 0}; fix748(); 0")
    s = ev("cfg.src")
    check(len(s["tw"]) == 80 and s["yt"] == "" and s["kk"] == "5" and s["icons"] is True, "fix748: textos limitados e os ícones só desligam com false de verdade")

    # ── v7.56: chave do TikTok pelo login (opcional): desligado por padrão, nada sensível na página ──
    check(ev("document.getElementById('ttkOn').checked") is False and ev("document.getElementById('ttkBox').hidden") is True, "TikTok pelo login: desligado por padrão (e escondido)")
    check(any(x.get("type") == "ttkInfo" for x in ev("window.__posts")), "TikTok pelo login: a página pergunta ao app a situação ao abrir")
    ev("window.__posts.length = 0; document.getElementById('ttkOn').click(); 0")
    check(ev("window.__posts").pop().get("on") is True, "TikTok pelo login: ligar manda ttkEnable com on=true")
    ev("window.__send({type:'ttk', on:true, logged:false, open:false, error:'', ok:''})")
    check(ev("document.getElementById('ttkBox').hidden") is False and ev("document.getElementById('ttkLive').hidden") is True and ev("document.getElementById('ttkLogin').hidden") is False, "TikTok pelo login: ligado e sem conta mostra só o botão de entrar")
    ev("window.__send({type:'ttk', on:true, logged:true, open:false, error:'', ok:''})")
    check(ev("document.getElementById('ttkLive').hidden") is False and ev("document.getElementById('ttkOut').hidden") is False, "TikTok pelo login: com conta mostra título/categoria e 'Sair'")
    ev("window.__send({type:'ttkCats', items:[{id:'1',name:'<b>Jogo</b>'}], error:''})")
    check(ev("document.querySelectorAll('#ttkCat option').length") == 2 and ev("document.querySelector('#ttkCat b')") is None, "TikTok pelo login: categorias entram como texto (sem HTML)")
    ev("window.__posts.length = 0; document.getElementById('ttkTitle').value = 'Minha live'; document.getElementById('ttkGet').click(); 0")
    m = ev("window.__posts").pop()
    check(m.get("type") == "ttkStart" and m.get("title") == "Minha live" and "key" not in m, "TikTok pelo login: pedir a chave manda só título e categoria")

    check(not errs, "sem erro de JavaScript: " + "; ".join(errs))
    b.close()
srv.shutdown()
print("\n" + ("TUDO OK" if fails == 0 else f"{fails} FALHA(S)"))
sys.exit(1 if fails else 0)
