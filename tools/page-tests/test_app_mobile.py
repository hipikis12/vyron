# v6.89 (v6.91: + app Android com APK antigo e novo) — a versão web DE VERDADE (app/index.html + todos os scripts) num Chromium com tela de celular, contra uma API
# falsa com dados de exemplo. Confere a barra de navegação de baixo, os servidores dentro da gaveta, a tela de
# Notificações e a lista de mensagens mais leve (content-visibility e o limite de 500 na tela).
# Uso: python3 test_app_mobile.py <pasta wwwroot>   (CHROMIUM_PATH opcional) — prints em <pasta>/../prints-*.png
import json, os, re, sys, threading, http.server, functools, datetime
from playwright.sync_api import sync_playwright
ROOT = os.path.abspath(sys.argv[1])
OUT = os.path.join(os.path.dirname(ROOT), "prints")
os.makedirs(OUT, exist_ok=True)

now = datetime.datetime.now(datetime.timezone.utc)
def iso(min_ago): return (now - datetime.timedelta(minutes=min_ago)).strftime("%Y-%m-%dT%H:%M:%SZ")
MSGS = [{"id": i, "channelId": 11, "userId": 2 if i % 3 else 1, "type": "Text", "content": "Mensagem de teste número %d — tudo certo por aqui?" % i,
         "createdAt": iso(600 - i), "displayName": "Ana" if i % 3 else "Charles", "username": "ana" if i % 3 else "charles", "avatarUrl": "", "reactions": []} for i in range(1, 61)]
# v7.64: uma figurinha com som (da Ana) e um vídeo
STK = "0123456789abcdef0123456789abcdef"
MSGS[57].update({"type": "Sticker", "content": "🏷️ Figurinha", "sticker": {"key": STK, "animated": True, "sound": True, "soundMs": 2500}})
MSGS[55].update({"reactions": [{"emoji": "🔥", "count": 2, "userIds": [2, 3]}]})   # v7.65
MSGS[52].update({"type": "Image", "content": "📷 Foto de visualização única", "expiresAt": iso(-600), "attachment": {"id": 777, "originalName": "x.png", "contentType": "image/png", "size": 70, "once": True, "heardBy": []}})   # v7.78
MSGS[56].update({"type": "Video", "content": "clipe.mp4", "attachment": {"id": 501, "originalName": "clipe.mp4", "contentType": "video/mp4", "size": 2048000}})
API = {
    "/api/auth/me": {"userId": 1, "username": "charles", "email": "c@exemplo.com", "isAdmin": False},
    "/api/social/me": {"displayName": "Charles", "avatarUrl": "", "status": "Online", "bio": ""},
    "/api/config": {"nativeVoice": True},   # v7.52: voz nativa ligada no painel "/api/billing/me": {}, "/api/billing/plans": {}, "/api/me/theme": {},
    "/api/servers": [{"id": 5, "name": "Gamers Ariquemes", "iconUrl": "", "role": "Owner", "voiceAlerts": True}, {"id": 6, "name": "Estudos", "iconUrl": "", "role": "Member"}],
    "/api/unread": [{"channelId": 11, "serverId": 5, "mentions": 0, "count": 1}, {"channelId": 13, "serverId": 5, "mentions": 0, "count": 4}, {"channelId": 21, "serverId": 6, "mentions": 2, "count": 3}],
    "/api/social/dms": [{"id": 9, "otherUserId": 2, "username": "ana", "displayName": "Ana", "avatarUrl": "", "status": "Online", "unread": 3, "lastMessage": "bora jogar?", "lastAt": iso(5)}],
    # v6.97: Início — amigos (a Ana também é amiga; os outros nunca conversaram) e as novidades dos servidores
    "/api/social/friends": [{"id": 2, "username": "ana", "displayName": "Ana", "status": "Online", "avatarUrl": ""}] +
        [{"id": 10 + i, "username": "amigo%d" % i, "displayName": n, "status": "Online" if i == 3 else "Offline", "avatarUrl": ""} for i, n in enumerate(["Carla Souza", "Diego", "Eva", "Fábio Lima", "Gabi", "Hugo", "Iara", "João"])],
    "/api/home/feed": {"voice": [{"serverId": 5, "serverName": "Gamers Ariquemes", "channelId": 12, "channelName": "Sala 1", "count": 2, "video": False,
                                  "people": [{"userId": 11, "name": "Diego", "avatarUrl": ""}, {"userId": 13, "name": "Fábio Lima", "avatarUrl": ""}]}],
                       "messages": [{"serverId": 6, "serverName": "Estudos", "channelId": 21, "channelName": "dúvidas", "messageId": 900, "userId": 12, "displayName": "Eva",
                                     "avatarUrl": "", "preview": "alguém tem o resumo de física?", "at": iso(2), "mine": False, "unread": True},
                                    {"serverId": 5, "serverName": "Gamers Ariquemes", "channelId": 11, "channelName": "geral", "messageId": 60, "userId": 1, "displayName": "Charles",
                                     "avatarUrl": "", "preview": "boa noite!", "at": iso(90), "mine": True, "unread": False}]},
    "/api/vyron/inbox": {"items": [{"id": 1, "title": "Novidade: app Android", "body": "x", "kind": "news", "createdAt": iso(30)}], "unread": 1, "lastRead": 0},
    "/api/social/friends/pending": [{"id": 77, "userId": 3, "displayName": "Bruno", "incoming": True}],
    "/api/servers/5/channels": [{"id": 11, "name": "geral", "type": "Text", "position": 0}, {"id": 12, "name": "Sala 1", "type": "Voice", "position": 1}],
    "/api/servers/6/channels": [{"id": 21, "name": "dúvidas", "type": "Text", "position": 0}],
    "/api/channels/11/messages": MSGS,
    "/api/stickers": [{"key": "fedcba9876543210fedcba9876543210", "animated": False, "sound": False, "soundMs": 0}],   # v7.64
    "/api/auth/google/status": {"enabled": True, "linked": False, "email": "", "createdAccount": False},   # v7.78
    "/api/auth/google/enabled": {"enabled": True},
    "/api/auth/challenge": {"bits": 12, "challenge": "dGVzdGUtZGVzYWZpbw.YXNzaW5hdHVyYQ"},   # v6.98: desafio anti-robô (o servidor de verdade assina)
}

# v6.95: as páginas com a regra de estilo que vai entrar na CSP (nenhum <style> embutido — só os .css do VYRON)
CSP = ("default-src 'self'; script-src 'self' blob: 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; style-src-elem 'self'; style-src-attr 'unsafe-inline'; "
       "img-src 'self' data: blob:; media-src 'self' blob:; connect-src 'self'; object-src 'none'; base-uri 'none'")
class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
    def end_headers(self):
        p = self.path.split("?")[0]
        if self.headers.get("X-Test-Csp") and (p.endswith("/") or p.endswith(".html")): self.send_header("Content-Security-Policy", CSP)
        super().end_headers()
    def _json(self, obj, code=200):
        b = json.dumps(obj).encode()
        self.send_response(code); self.send_header("Content-Type", "application/json; charset=utf-8"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self):
        path = self.path.split("?")[0]
        if path.startswith("/api/"):
            if path in API: return self._json(API[path])
            if re.match(r"^/api/servers/\d+/(categories|members|voice|emojis|roles)$", path): return self._json([])
            return self._json([] if path.endswith("s") else {})
        if path.startswith("/hubs/"): self.send_response(404); self.end_headers(); return
        return super().do_GET()
    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0); self.rfile.read(n)
        path = self.path.split("?")[0]
        POSTS.append(path)
        if path == "/api/channels/11/files" and POSTS.count(path) == 1: return self._json({"error": "O servidor caiu no meio (teste)."}, 500)   # v7.54: 1º envio falha
        # v7.78: visualização única — o servidor entrega a foto UMA vez
        if path == "/api/files/777/listen":
            if POSTS.count(path) > 1: return self._json({"error": "Você já abriu esta foto de visualização única."}, 410)
            png = bytes.fromhex("89504e470d0a1a0a0000000d49484452000000010000000108060000001f15c4890000000d49444154789c6360f8cf000000020001e221bc330000000049454e44ae426082")
            self.send_response(200); self.send_header("Content-Type", "image/png"); self.send_header("Content-Length", str(len(png))); self.send_header("Cache-Control", "no-store"); self.end_headers(); self.wfile.write(png); return
        if path in ("/api/auth/google/start", "/api/auth/google/link"): return self._json({"url": "https://accounts.google.com/o/oauth2/v2/auth?state=a.teste"})
        if path == "/api/auth/google/app-exchange": return self._json({"result": "ok"})
        return self._json({})
POSTS = []

srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8772), functools.partial(H, directory=ROOT))
threading.Thread(target=srv.serve_forever, daemon=True).start()
BASE = "http://127.0.0.1:8772"

fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=App no celular::" + msg, flush=True)

csp_msgs = []
def watch_csp(page): page.on("console", lambda m: csp_msgs.append(page.url.split("?")[0] + ": " + m.text) if "Content Security Policy" in m.text else None)

with sync_playwright() as p:
    kw = {"executable_path": os.environ["CHROMIUM_PATH"]} if os.environ.get("CHROMIUM_PATH") else {}
    b = p.chromium.launch(**kw)
    ctx = b.new_context(viewport={"width": 390, "height": 844}, device_scale_factor=2, is_mobile=True, has_touch=True)
    ctx.add_init_script("localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'})); localStorage.setItem('vyron.session', JSON.stringify({cookie:true,userId:1,username:'charles',remember:true}))")
    errors = []
    pg = ctx.new_page()
    pg.on("pageerror", lambda e: errors.append(str(e)))
    pg.goto(BASE + "/app/")
    pg.wait_for_selector("#tabbar .tb", timeout=15000)
    pg.wait_for_timeout(800)
    # v7.26: logado, abre direto nos servidores (o primeiro, na 1ª vez) com a lista de servidores e canais aberta
    check(pg.evaluate("location.hash") == "#/s/5/11" and pg.evaluate("document.getElementById('app').classList.contains('show-side')"),
          "logado: abre direto no servidor (#/s/5/11) com a lista de servidores e canais (" + pg.evaluate("location.hash") + ")")
    pg.evaluate("location.hash = '#/s/6/21'"); pg.reload(); pg.wait_for_selector("#tabbar .tb", state="attached", timeout=15000); pg.wait_for_timeout(800)
    pg.goto(BASE + "/app/"); pg.wait_for_selector("#sideList", timeout=15000); pg.wait_for_timeout(800)
    check(pg.evaluate("location.hash") == "#/s/6/21", "da próxima vez abre no último servidor e canal (" + pg.evaluate("location.hash") + ")")
    pg.goto(BASE + "/app/#/inicio"); pg.reload(); pg.wait_for_selector("#tabbar .tb", timeout=15000); pg.wait_for_timeout(800)

    vis = lambda sel: pg.evaluate("s => { const e = document.querySelector(s); if (!e) return false; const r = e.getBoundingClientRect(); return getComputedStyle(e).display !== 'none' && r.width > 0 && r.height > 0 && r.right > 0 && r.left < innerWidth; }", sel)
    rect = lambda sel: pg.evaluate("s => { const r = document.querySelector(s).getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height }; }", sel)

    # 1) início (amigos): barra embaixo, conversa na largura toda, servidores escondidos na gaveta
    check(vis("#tabbar"), "barra de baixo aparece no início")
    tb = rect("#tabbar")
    check(tb["y"] + tb["h"] >= 843 and tb["h"] >= 56, f"barra colada embaixo ({tb})")
    labels = pg.eval_on_selector_all("#tabbar .tb span:not(.tb-badge)", "els => els.map(e => e.textContent)")
    check(labels == ["Início", "Servidores", "Mensagens", "Notificações", "Você"], "abas: " + ", ".join(labels))
    badges = pg.eval_on_selector_all("#tabbar .tb-badge", "els => els.map(e => e.textContent)")
    check(badges == ["3", "4"], f"contadores: Mensagens 3 (DM), Notificações 4 (2 menções + 1 pedido + 1 novidade) → {badges}")
    check(rect("#main")["x"] <= 1 and rect("#main")["w"] >= 388, f"conversa na largura toda ({rect('#main')})")
    check(not vis("#rail"), "servidores escondidos (ficam na gaveta)")
    # v6.97: Início — faixa de pessoas (de lado) e as últimas novidades
    pg.wait_for_selector("#homePeople .hp[data-uid]", timeout=8000); pg.wait_for_selector("#homeFeed .hf", timeout=8000); pg.wait_for_timeout(300)
    check(pg.evaluate("location.hash") == "#/inicio" and pg.evaluate("document.querySelector('#tabbar .tb.on span').textContent") == "Início", "#/inicio abre o Início (aba Início marcada)")
    order = pg.eval_on_selector_all("#homePeople .hp[data-uid]", "els => els.map(e => e.title)")
    check(order[:2] == ["Ana", "Fábio Lima"] and len(order) == 9 and order.count("Ana") == 1, "faixa: amigos + conversas, sem repetir, online e com mensagem primeiro → " + ", ".join(order))
    check(pg.evaluate("document.querySelector('#homePeople .hp-badge').textContent") == "3", "faixa: a Ana com 3 mensagens não lidas")
    sw = pg.evaluate("(() => { const e = document.getElementById('homePeople'); return [e.scrollWidth, e.clientWidth, getComputedStyle(e).overflowX]; })()")
    check(sw[0] > sw[1] + 100 and sw[2] == "auto", f"faixa desliza para o lado (largura {sw[0]} na tela {sw[1]})")
    hb = rect("#homePeople"); check(hb["h"] < 130, f"faixa baixa, sobra espaço para as novidades ({hb})")
    subs = pg.eval_on_selector_all("#homeFeed .home-sub", "els => els.map(e => e.textContent)")
    check(subs == ["AGORA NAS SALAS", "RECENTES"], "novidades: " + ", ".join(subs))
    feed = pg.eval_on_selector_all("#homeFeed .hf", r"els => els.map(e => e.innerText.replace(/\s+/g, ' ').trim())")
    check("Sala 1" in feed[0] and "2 pessoas" in feed[0], "sala com gente agora em cima: " + feed[0])
    check("Eva" in feed[1] and "#dúvidas" in feed[1] and "Estudos" in feed[1], "mensagem mais nova dos servidores: " + feed[1])
    check("Ana" in feed[2] and "bora jogar?" in feed[2] and "Novidades do VYRON" in feed[3] and "Você" in feed[4] and "#geral" in feed[4], "depois a DM, a novidade do VYRON e a sua mensagem (pela hora) → " + " | ".join(feed[2:]))
    pg.screenshot(path=os.path.join(OUT, "1-inicio.png"))
    pg.click('#homeFeed .hf[data-cid="11"]'); pg.wait_for_function("location.hash === '#/s/5/11'", timeout=5000)
    check(True, "tocar na novidade abre o canal")
    pg.click('#tabbar [data-act="home"]') if vis("#tabbar") else (pg.evaluate("document.getElementById('app').classList.add('show-side')"), pg.wait_for_timeout(300), pg.click('#tabbar [data-act="home"]'))
    pg.wait_for_selector("#homePeople .hp[data-uid]", timeout=8000)
    pg.click('#homePeople .hp[data-uid="2"]'); pg.wait_for_function("location.hash === '#/dm/9'", timeout=5000)
    check(True, "tocar na pessoa da faixa abre a conversa")
    pg.evaluate("document.getElementById('app').classList.add('show-side')"); pg.wait_for_timeout(300)
    pg.click('#tabbar [data-act="home"]'); pg.wait_for_selector("#homePeople .hp[data-uid]", timeout=8000); pg.wait_for_timeout(300)

    # 2) aba Servidores: abre o último/primeiro servidor com a gaveta (servidores + canais)
    pg.click("[data-act=tabServers]")
    pg.wait_for_function("document.getElementById('app').classList.contains('show-side')", timeout=5000)
    pg.wait_for_timeout(500)
    check(vis("#rail") and vis(".sidebar"), "aba Servidores: gaveta com servidores e canais")
    check(vis("#tabbar"), "com a gaveta aberta a barra continua")
    sb = rect(".sidebar")
    check(sb["y"] + sb["h"] <= tb["y"] + 1, "gaveta termina acima da barra (nada por baixo dela)")
    pg.screenshot(path=os.path.join(OUT, "2-servidores.png"))

    # 3) entrou no canal: a barra some e a conversa usa a tela toda
    pg.click('#sideList [data-id="11"]')
    pg.wait_for_selector("#msgs .msg", timeout=8000)
    pg.wait_for_timeout(500)
    check(not vis("#tabbar"), "dentro do canal a barra some (espaço para o teclado)")
    cv = pg.evaluate("getComputedStyle(document.querySelector('#msgs > .msg')).contentVisibility")
    check(cv == "auto", f"mensagens fora da tela não são desenhadas (content-visibility: {cv})")
    pg.screenshot(path=os.path.join(OUT, "3-canal.png"))

    n = pg.evaluate("window.VyApp.S.messages.length")
    check(n == 60, f"canal abriu com 60 mensagens ({n})")

    # v7.64: figurinha (imagem do servidor, 🔊, ＋ salvar porque não é minha) e vídeo com o menu ⌄
    st = pg.evaluate("(() => { const e = document.querySelector('#msgs .stk'); if (!e) return null; e.scrollIntoView(); return { src: e.querySelector('img').getAttribute('src'), snd: !!e.querySelector('.stk-snd'), save: !!e.querySelector('.stk-save:not(.hidden)') }; })()")
    check(st and st["src"] == "/api/stickers/" + STK + "/img" and st["snd"], f"figurinha com som aparece na conversa ({st})")
    pg.wait_for_timeout(300)
    st2 = pg.evaluate("!!document.querySelector('#msgs .stk .stk-save:not(.hidden)')")
    check(st2, "figurinha de outra pessoa tem o ＋ para salvar")
    check(pg.evaluate("!!document.querySelector('#composer [data-act=sticker]')"), "botão 🏷️ de figurinhas no campo de mensagem")
    pg.click("#composer [data-act=sticker]")
    pg.wait_for_selector(".stk-pick .stk-cell", timeout=5000)
    check(pg.evaluate("document.querySelectorAll('.stk-pick .stk-cell').length") == 1 and pg.evaluate("!!document.querySelector('.stk-pick .stk-new')"), "escolher figurinha: as minhas + “Nova”")
    POSTS.clear()
    pg.click(".stk-pick .stk-cell")
    pg.wait_for_timeout(400)
    check("/api/channels/11/messages" in POSTS and not pg.evaluate("!!document.querySelector('.stk-pick')"), f"tocar na figurinha manda no canal ({POSTS})")
    vd = pg.evaluate("(() => { const v = document.querySelector('#msgs .vid video'); return v ? { src: v.getAttribute('src'), pre: v.preload, more: !!document.querySelector('#msgs .vid .vid-more') } : null; })()")
    check(vd and vd["src"] == "/api/files/501" and vd["pre"] == "metadata" and vd["more"], f"vídeo toca direto do servidor e tem o ⌄ ({vd})")
    pg.evaluate("document.querySelector('#msgs .vid').scrollIntoView()")
    pg.click("#msgs .vid .vid-more")
    pg.wait_for_selector(".ctx button", timeout=3000)
    opts = pg.eval_on_selector_all(".ctx button", "els => els.map(e => e.textContent)")
    check(any("Baixar" in o for o in opts) and any("Velocidade" in o for o in opts) and any("Tela cheia" in o for o in opts) and any("Repetir" in o for o in opts), "menu ⌄ do vídeo: " + " | ".join(opts))
    pg.screenshot(path=os.path.join(OUT, "3b-figurinha-video.png"))
    pg.keyboard.press("Escape"); pg.mouse.click(5, 5)

    # v7.65: reagir pelo menu da mensagem (toque longo no celular) e ☺＋ ao lado das reações
    pg.evaluate("document.querySelector('.ctx') && document.querySelector('.ctx').remove()")
    check(pg.evaluate("!!document.querySelector('#msgs .rxs .rx-add')"), "☺＋ ao lado das reações")
    POSTS.clear()
    pg.evaluate("(() => { const m = document.querySelector('#msgs .msg[data-id=\"40\"] .body'); m.scrollIntoView(); const r = m.getBoundingClientRect(); m.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.left + 10, clientY: r.top + 5 })); })()")
    pg.wait_for_selector(".ctx .ctx-rx button", timeout=3000)
    n_rx = pg.evaluate("document.querySelectorAll('.ctx .ctx-rx button').length")
    check(n_rx == 7, f"menu da mensagem começa com 6 reações + ＋ ({n_rx})")
    pg.click(".ctx .ctx-rx button >> nth=0")
    pg.wait_for_timeout(400)
    check("/api/messages/40/reactions" in POSTS, f"tocar na reação do menu reage ({POSTS})")
    # v7.65: velocidade dos áudios guardada e mostrada antes de tocar
    rt = pg.evaluate("(() => { VyAudioMsg.setRate(1.5); const h = VyAudioMsg.html({ id: 9, durationMs: 3000, waveform: '' }, { me: 1 }); return [localStorage.getItem('vyron.voiceRate'), h.includes('1,5×')]; })()")
    check(rt == ["1.5", True], f"velocidade do áudio guardada e no botão ({rt})")

    # 5) aba Notificações (pela gaveta: Voltar → barra → Notificações)
    pg.evaluate("document.getElementById('app').classList.add('show-side')")
    pg.wait_for_timeout(300)
    pg.click("[data-act=tabActivity]")
    pg.wait_for_selector("#actBox .act-row", timeout=8000)
    pg.wait_for_timeout(500)
    secs = pg.eval_on_selector_all("#actBox .act-sec", "els => els.map(e => e.textContent)")
    check(secs == ["MENÇÕES", "MENSAGENS DIRETAS", "PEDIDOS DE AMIZADE", "VYRON"], "Notificações: " + ", ".join(secs))
    txt = pg.inner_text("#actBox")
    check("#dúvidas" in txt and "Estudos" in txt and "Ana" in txt and "Bruno" in txt and "Novidade: app Android" in txt, "Notificações mostram o canal, o servidor, a DM, o pedido e a novidade")
    check(vis("#tabbar"), "a barra aparece em Notificações")
    pg.screenshot(path=os.path.join(OUT, "4-notificacoes.png"))
    pg.click('#actBox [data-kind="dm"]')
    pg.wait_for_function("location.hash === '#/dm/9'", timeout=5000)
    check(True, "tocar na DM abre a conversa")

    check(not errors, "sem erros de JavaScript: " + " | ".join(errors[:3]))

    # v7.85: Arsenal, Jogos e TV não carregam ao abrir — só quando alguém abre (mesma versão ?v= dos outros scripts)
    lazy0 = pg.evaluate("[!!window.VyArsenal, !!window.VyGames, !!window.VyTv, document.querySelectorAll('script[src*=\"/app/arsenal.js\"],script[src*=\"/app/games.js\"],script[src*=\"/app/tv.js\"]').length]")
    check(lazy0 == [False, False, False, 0], "Arsenal, Jogos e TV não carregam ao abrir (%s)" % lazy0)
    pg.evaluate("VyApp.openArsenal()")
    pg.wait_for_function("!!window.VyArsenal", timeout=8000)
    src = pg.evaluate("document.querySelector('script[src*=\"/app/arsenal.js\"]').src")
    check(src.endswith("/app/arsenal.js?v=" + pg.evaluate("document.querySelector('script[src*=\"/app/app.js\"]').src.split('v=')[1]")), "abrir o Arsenal baixa o módulo com a mesma versão (%s)" % src.split("/")[-1])
    pg.evaluate("VyApp.openGames()")
    pg.wait_for_function("!!window.VyGames", timeout=8000)
    check(pg.evaluate("location.hash") == "#/jogos", "abrir os Jogos baixa o módulo e abre o catálogo")

    # PC: nada muda (sem barra de baixo, servidores à esquerda)
    pc = b.new_context(viewport={"width": 1280, "height": 800})
    pc.add_init_script("localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'})); localStorage.setItem('vyron.session', JSON.stringify({cookie:true,userId:1,username:'charles',remember:true}))")
    pp = pc.new_page(); pp.goto(BASE + "/app/#/friends"); pp.wait_for_selector("#rail .rail-item", timeout=15000); pp.wait_for_timeout(500)
    check(not pp.evaluate("getComputedStyle(document.getElementById('tabbar')).display !== 'none'"), "PC: sem barra de baixo")
    check(pp.evaluate("document.getElementById('rail').getBoundingClientRect().width") >= 70, "PC: servidores à esquerda como sempre")
    pp.screenshot(path=os.path.join(OUT, "5-pc.png"))

    # v7.54: envio com bandeja — falhou mostra "tocar para tentar de novo"; tocar envia de novo e some
    c = b.new_context(viewport={"width": 390, "height": 844}, is_mobile=True, has_touch=True)
    c.add_init_script("localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'})); localStorage.setItem('vyron.session', JSON.stringify({cookie:true,userId:1,username:'charles',remember:true}))")
    q = c.new_page(); errs = []; q.on("pageerror", lambda e: errs.append(str(e)))
    q.goto(BASE + "/app/#/s/5/11"); q.wait_for_selector("#msgs .msg", timeout=15000)
    q.set_input_files("#file", files=[{"name": "relatorio.pdf", "mimeType": "application/pdf", "buffer": b"%PDF-1.4 teste"}])
    q.wait_for_selector(".modal-foot .btn.primary", timeout=5000); q.click(".modal-foot .btn.primary")
    q.wait_for_selector("#upTray .up-item.bad", timeout=8000)
    t = q.inner_text("#upTray")
    check("relatorio.pdf" in t and "tocar para tentar de novo" in t and "caiu no meio" in t, "envio que falhou fica na bandeja com \"tocar para tentar de novo\" (" + t.replace("\n", " | ") + ")")
    q.screenshot(path=os.path.join(OUT, "7-envio-falhou.png"))
    q.click("#upTray .up-err"); q.wait_for_timeout(1500)
    check(q.evaluate("document.querySelectorAll('#upTray .up-item').length") == 0 and POSTS.count("/api/channels/11/files") == 2, f"tocar envia de novo e a bandeja some ({POSTS.count('/api/channels/11/files')} envios)")
    check(not errs, "envio com bandeja: sem erros de JavaScript " + " | ".join(errs[:2]))
    c.close()

    # v6.91: app Android com APK ANTIGO (só os comandos da v6.84) e com o APK novo — a web publicada nunca pode quebrar
    # por faltar um comando nativo (antes: "Native.haptic is not a function")
    OLD = ["addListener", "saveStart", "saveChunk", "saveFinish", "saveAbort", "pushAvailable", "sessionStart", "sessionStop",
           "callDismiss", "showOnLockScreen", "screenAvailable", "screenStart", "screenStop"]
    def fake(methods):
        return """
window.__calls = [];
const ALLOWED = %s;
const mk = name => { const o = {}; for (const m of ALLOWED) o[m] = m === 'addListener' ? (() => Promise.resolve({ remove(){} })) :
  (async a => { __calls.push(name + '.' + m); if (m === 'lockStatus') return { available: true, enabled: false, timeout: 60 };
    if (m === 'isForeground') return { foreground: true }; if (/Available$/.test(m)) return { available: false };
    if (m === 'audioRoutes') return { routes: [{ id: 'dev:1', kind: 'speaker', name: 'Alto-falante', active: true }, { id: 'dev:7', kind: 'bluetooth', name: 'Bluetooth • JBL', active: false }], active: 'dev:1', chosen: 'auto' };
    if (m === 'audioRoute') __calls.push('route:' + (a && a.id)); return {}; }); return o; };
window.Capacitor = { isNativePlatform: () => true, getPlatform: () => 'android',
  registerPlugin: n => n === 'VyronNative' ? mk(n) : { addListener: () => Promise.resolve({ remove(){} }) } };
""" % json.dumps(methods)
    for label, methods in [("APK antigo (6.84)", OLD), ("APK novo", OLD + ["haptic", "isForeground", "showAlert", "lockStatus", "lockSet", "setSecure", "screenConfig",
                                                              "liveScreenAvailable", "liveScreenStart", "liveScreenStop", "audioRoutes", "audioRoute", "voiceVolumeKeys",
                                                              "nativeVoiceStart", "nativeVoiceStop", "nativeVoiceMic", "nativeVoiceDeaf", "nativeVoiceVolume", "nativeVoiceCamera", "nativeVoiceSwitchCamera",
                                                              "pip", "pipEnter"])]:
        c = b.new_context(viewport={"width": 390, "height": 844}, is_mobile=True, has_touch=True, user_agent="Mozilla/5.0 (Linux; Android 14) VYRON-Android/6.84")
        c.add_init_script("localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'})); localStorage.setItem('vyron.session', JSON.stringify({cookie:true,userId:1,username:'charles',remember:true}))")
        c.add_init_script(fake(methods))
        q = c.new_page(); errs = []; q.on("pageerror", lambda e, errs=errs: errs.append(str(e)))
        q.goto(BASE + "/app/#/s/5/11"); q.wait_for_selector("#msgs .msg", timeout=15000); q.wait_for_timeout(400)
        q.fill("#input", "teste da vibração"); q.click('#composer [data-act="send"]'); q.wait_for_timeout(300)   # enviar (v7.29: botão; Enter quebra a linha) = vibração
        q.evaluate("document.getElementById('app').classList.add('show-side')"); q.wait_for_timeout(200)
        q.click("[data-act=settings].tb"); q.wait_for_selector('nav button[data-sec="notify"]', timeout=5000)
        q.click('nav button[data-sec="notify"]'); q.wait_for_timeout(600)
        old = label.startswith("APK antigo")
        nvbox = q.evaluate("!!document.getElementById('nvOn')")
        check(nvbox == (not old), f"{label}: opção de voz nativa {'escondida' if old else 'aparece'}")
        if not old:
            # v7.52: ligada no painel → ligada por padrão neste celular; desligar e ligar de novo fica guardado
            check(q.evaluate("VyNative.nativeVoice.enabled && document.getElementById('nvOn').checked && !document.getElementById('nvOn').disabled"), "voz nativa: ligada no painel = ligada por padrão")
            q.click("#nvOn"); q.wait_for_timeout(200)
            check(q.evaluate("!VyNative.nativeVoice.enabled && localStorage.getItem('vyron.nativeVoice') === '0'"), "voz nativa: desligar neste celular fica guardado")
            q.click("#nvOn"); q.wait_for_timeout(200)
            check(q.evaluate("VyNative.nativeVoice.enabled && localStorage.getItem('vyron.nativeVoice') === '1'"), "voz nativa: ligar fica guardado")
            check("VyronNative.nativeVoiceStop" in q.evaluate("__calls"), "voz nativa: ao abrir a página, solta uma voz nativa que sobrou")
        sec = q.is_visible('nav button[data-sec="security"]') or q.evaluate("!!document.querySelector('nav button[data-sec=\"security\"]')")
        hp = q.evaluate("!!document.getElementById('hpOn')")
        calls = q.evaluate("__calls")
        old = label.startswith("APK antigo")
        check(not errs, f"{label}: sem erros de JavaScript " + " | ".join(errs[:2]))
        check(sec == (not old), f"{label}: 🔒 Segurança {'escondida' if old else 'aparece'}")
        check(hp == (not old), f"{label}: opção de vibração {'escondida' if old else 'aparece'}")
        check(("VyronNative.haptic" in calls) == (not old), f"{label}: vibração {'não chamada' if old else 'chamada ao enviar'}")
        # v6.94: tela nativa e saída do som só com o APK novo; com o APK antigo nada quebra (e nada aparece)
        # v7.24: janelinha só no APK novo; pedir duas vezes a mesma coisa manda um pedido só
        q.evaluate("VyNative.pip.want('voice', true, 1920, 1080); VyNative.pip.want('voice', true, 1920, 1080); VyNative.pip.want('call', true, 720, 1280)")
        q.wait_for_timeout(100)
        pc = q.evaluate("__calls.filter(c => c === 'VyronNative.pip').length")
        check(q.evaluate("VyNative.pip.can") == (not old) and pc == (0 if old else 2), f"{label}: janelinha {'desligada' if old else 'pedida 2x (sala e depois a chamada)'} ({pc})")
        caps = q.evaluate("[VyNative.canLiveScreen, VyNative.canAudioRoute]")
        check(caps == [not old, not old], f"{label}: tela nativa e saída do som {'desligadas' if old else 'disponíveis'} ({caps})")
        if not old:
            q.evaluate("VyMedia.audioOutDialog()"); q.wait_for_selector(".aout button[data-r]", timeout=5000)
            names = q.evaluate("[...document.querySelectorAll('.aout button[data-r]')].map(b => b.textContent)")
            check(len(names) == 3 and "Bluetooth • JBL" in names[2] and names[0].startswith("🔁Automático"), "saída do som: automático + alto-falante + Bluetooth " + str(names))
            q.screenshot(path=os.path.join(OUT, "6-saida-do-som.png"))
            q.click('.aout button[data-r="dev:7"]'); q.wait_for_timeout(300)
            check("route:dev:7" in q.evaluate("__calls") and not q.is_visible(".aout"), "saída do som: escolher o Bluetooth chama o app e fecha a janela")
            check(q.evaluate("JSON.parse(localStorage.getItem('vyron.audioOut')).kind") == "bluetooth", "saída do som: escolha lembrada (pelo tipo)")
        q.evaluate("VyMedia.audioOutDialog()"); q.wait_for_timeout(200)   # APK antigo: não faz nada nem dá erro
        errs2 = [e for e in errs]
        check(not errs2, f"{label}: saída do som sem erros")
        c.close()
    # v7.54: "Compartilhar" do Android → "Enviar para…" (nada vai antes de escolher) e conversas no Compartilhar
    NEW = OLD + ["haptic", "isForeground", "upStart", "upChunk", "upGo", "upRetry", "upCancel", "upList", "shareTake", "shareSend", "shareDiscard", "shareTargets"]
    c = b.new_context(viewport={"width": 390, "height": 844}, is_mobile=True, has_touch=True, user_agent="Mozilla/5.0 (Linux; Android 14) VYRON-Android/7.54")
    c.add_init_script("localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'})); localStorage.setItem('vyron.session', JSON.stringify({cookie:true,userId:1,username:'charles',remember:true}))")
    c.add_init_script(fake(NEW).replace("if (m === 'isForeground')", "if (m === 'shareTake') return window.__shareTaken ? {} : (window.__shareTaken = true, { items: [{ key: '0f0e0d0c-0b0a-0908-0706-050403020100', name: 'praia.heic', mime: 'image/heic', size: 2048 }], text: 'olha que foto' }); if (m === 'shareSend') { __calls.push('send:' + a.path + ':' + a.prepare); return { id: 'n1' }; } if (m === 'upList') return { items: [] }; if (m === 'shareTargets') __calls.push('targets:' + a.items.map(x => x.id).join(',')); if (m === 'isForeground')"))
    q = c.new_page(); errs = []; q.on("pageerror", lambda e: errs.append(str(e)))
    before = len(POSTS)
    q.goto(BASE + "/app/#/s/5/11"); q.wait_for_selector(".share-modal .share-row", timeout=15000)
    t = q.inner_text(".share-modal")
    check("1 foto" in t and "Ana" in t and "# geral" in t and "# dúvidas" in t and q.input_value("#shMsg") == "olha que foto", "Compartilhar: \"Enviar para…\" com conversas, amigos e canais e o texto que veio")
    check(not any(p.endswith("/files") or p.endswith("/messages") for p in POSTS[before:]), "Compartilhar: nada enviado antes de escolher")
    q.screenshot(path=os.path.join(OUT, "8-enviar-para.png"))
    q.fill("#shQ", "geral"); q.wait_for_timeout(100)
    q.click(".share-row:has-text('# geral') input"); q.click(".share-modal .modal-foot .btn.primary"); q.wait_for_timeout(1200)
    calls = q.evaluate("__calls")
    check("send:/api/channels/11/files:true" in calls and "/api/channels/11/messages" in POSTS[before:], f"Compartilhar: manda a foto (preparada) e a mensagem para o canal escolhido ({[x for x in calls if x.startswith('send:')]})")
    check("VyronNative.shareDiscard" in calls and not q.is_visible(".share-modal"), "Compartilhar: depois de enviar, apaga a cópia guardada")
    check(any(x == "targets:d:9" for x in calls), "Compartilhar: conversas recentes vão para o Compartilhar do Android")
    check(not errs, "Compartilhar: sem erros de JavaScript " + " | ".join(errs[:2]))
    c.close()

    # v7.59: telas nativas — a página entra sozinha com a sessão do app (cookie), abre a tela que a parte nativa pede e tem o liga/desliga
    NAT = OLD + ["haptic", "isForeground", "nativeUi", "nativeUiSet", "openNative", "mediaState", "nativeToast", "downloadFile", "pagePrefs", "openAuth", "setSecure", "tvShow", "tvState", "tvStop"]
    c = b.new_context(viewport={"width": 390, "height": 844}, is_mobile=True, has_touch=True, user_agent="Mozilla/5.0 (Linux; Android 14) VYRON-Android/7.59")
    c.add_init_script("localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'}))")   # sem vyron.session: entrou pela tela nativa
    c.add_init_script(fake(NAT).replace("m === 'addListener' ? (() => Promise.resolve({ remove(){} }))", "m === 'addListener' ? ((ev, fn) => { (window.__ls = window.__ls || {})[ev] = fn; return Promise.resolve({ remove(){} }); })")
                      .replace("if (m === 'isForeground')", "if (m === 'pagePrefs') window.__prefs = a && a.prefs; if (m === 'nativeUi') return { on: true, wanted: true, crashedOff: false }; if (m === 'isForeground')"))
    q = c.new_page(); errs = []; q.on("pageerror", lambda e: errs.append(str(e)))
    q.goto(BASE + "/app/"); q.wait_for_timeout(3000)
    # v7.78: telas nativas aposentadas — o app usa só a página; nos APKs antigos (que ainda as ligam) a página desliga
    q.wait_for_timeout(1500)
    check("VyronNative.nativeUiSet" in q.evaluate("__calls"), "v7.78: a página desliga as telas nativas nos apps já instalados")
    check(q.evaluate("!document.querySelector('.auth') && !!document.getElementById('app')"), "app: a página entra sozinha com a sessão do app (sem pedir login de novo)")
    check(q.evaluate("!VyNative.nativeUi.can && !VyNative.nativeUi.on"), "v7.78: sem a opção de ligar as telas nativas")
    # sala de voz é da página: conectar e sair NÃO abrem as telas nativas
    q.evaluate("window.__on0 = __calls.filter(c => c.indexOf('openNative') >= 0).length; VyVoice.nativeState = () => ({ kind: 'voice', serverId: 5, channelId: 12, title: 'Sala 1', people: [] }); VyNative.media.tick()")
    q.wait_for_timeout(1300)
    q.evaluate("VyVoice.nativeState = () => null; VyNative.media.tick()"); q.wait_for_timeout(700)
    check(q.evaluate("__calls.filter(c => c.indexOf('openNative') >= 0).length === __on0"), "sala de voz: entrar e sair não chamam as telas nativas")
    check(q.evaluate("!!(VyNative.tv && 'can' in VyNative.tv)"), "TV: a página tem o comando de mandar a sala para a TV")
    # v7.62: baixar vai direto pelo Android (nada passa pela página)
    check(q.evaluate("VyNative.canDirectDownload"), "download direto: o app tem o comando")
    q.evaluate("document.querySelectorAll('.modal-back').forEach(x => x.remove())")
    q.evaluate("__ls.navigate({ hash: '#/config/notify' })"); q.wait_for_selector(".settings", timeout=8000)
    check(q.evaluate("!document.getElementById('nuOn')"), "v7.78: Configurações não mostram mais a opção das telas nativas")
    # v7.78: número de não lidas no ícone do servidor (cinza) e menções em vermelho
    q.evaluate("document.querySelectorAll('.modal-back').forEach(x => x.remove()); __ls.navigate({ hash: '#/inicio' })"); q.wait_for_timeout(1500)
    badges = q.evaluate("[...document.querySelectorAll('.rail-slot .rail-badge')].map(b => [b.textContent, b.classList.contains('muted-badge')])")
    check(any(b[1] and b[0] in ("4", "5") for b in badges) and ["2", False] in badges, f"v7.78: ícones dos servidores — 4 não lidas (cinza) e 2 menções (vermelho) → {badges}")
    # v7.78: foto de visualização única abre na página (uma vez, sem prévia, tela protegida no app)
    q.evaluate("__ls.navigate({ hash: '#/s/5/11' })"); q.wait_for_selector("[data-once='777']", timeout=8000)
    check(q.evaluate("!document.querySelector('[data-once=\\'777\\'] img')"), "visualização única: sem prévia na conversa")
    q.evaluate("document.querySelector(\"[data-once='777']\").click()"); q.wait_for_selector(".once-view img", timeout=6000)
    check(q.evaluate("document.querySelector('.once-view img').src.startsWith('blob:')") and "VyronNative.setSecure" in q.evaluate("__calls"),
          "visualização única: abre só na memória e com a tela protegida no app")
    q.click(".once-view .once-top button"); q.wait_for_timeout(300)
    check(q.evaluate("!document.querySelector('.once-view')"), "visualização única: fechar some com a foto")
    q.evaluate("document.querySelector(\"[data-once='777']\").click()"); q.wait_for_timeout(600)
    check(POSTS.count("/api/files/777/listen") == 1 and q.evaluate("!document.querySelector('.once-view')"), "visualização única: não abre de novo")
    # v7.78: "Entrar com Google" no app — abre o Google numa aba do Chrome e a volta troca código + verificador pela sessão
    q.evaluate("document.querySelectorAll('.modal-back').forEach(x => x.remove()); __ls.navigate({ hash: '#/config/account' })"); q.wait_for_selector("#gLink", timeout=8000)
    q.click("#gLink"); q.wait_for_timeout(800)
    check("VyronNative.openAuth" in q.evaluate("__calls") and "/api/auth/google/link" in POSTS, "Google no app: conectar abre o Google pela aba do Chrome")
    with q.expect_navigation(timeout=8000): q.evaluate("__ls.googleBack({ r: 'ok', code: 'codigo-de-teste-123456789012345' })")
    check("/api/auth/google/app-exchange" in POSTS, "Google no app: a volta troca o código pela sessão aqui")
    check(not errs, "telas nativas: sem erros de JavaScript " + " | ".join(errs[:2]))
    c.close()

    # v6.98: cadastro resolve o desafio anti-robô e manda o campo-isca vazio
    import hashlib
    c = b.new_context(viewport={"width": 390, "height": 844}, is_mobile=True, has_touch=True)
    q = c.new_page(); bodies = []
    q.on("request", lambda r: bodies.append(r.post_data) if r.url.endswith("/api/auth/register") else None)
    q.goto(BASE + "/app/"); q.wait_for_selector("[data-go=register]", timeout=15000)
    check(q.locator(".vy-consent").count() == 1, "cookies: primeira visita no app mostra o aviso")
    q.click(".vy-consent-ok"); check(q.locator(".vy-consent").count() == 0, "cookies: aceitar fecha o aviso")
    q.click("[data-go=register]")
    q.fill("input[name=email]", "novo@exemplo.com"); q.fill("input[name=username]", "novo_teste"); q.fill("input[name=birth]", "2000-01-02")
    q.fill("input[name=password]", "Senha-Forte-Teste-123!"); q.fill("input[name=password2]", "Senha-Forte-Teste-123!"); q.check("input[name=terms]")
    check(q.evaluate("(() => { const r = document.querySelector('input[name=website]').getBoundingClientRect(); return r.right < 0 || r.width <= 1; })()"), "cadastro: o campo-isca fica fora da tela (pessoas não veem)")
    q.click("button[type=submit]"); q.wait_for_timeout(2500)
    body = json.loads(bodies[0]) if bodies else {}
    pw = body.get("pow") or ""
    ok = pw.startswith("dGVzdGUtZGVzYWZpbw.YXNzaW5hdHVyYQ:")
    if ok:
        h = hashlib.sha256(pw.encode()).digest(); z = 0
        for byte in h:
            if byte == 0: z += 8; continue
            z += 8 - byte.bit_length(); break
        ok = z >= 12
    check(ok and body.get("website") == "", f"cadastro: manda o desafio resolvido ({pw}) e o campo-isca vazio")
    c.close()

    # v7.66: versão nova no servidor → a página avisa e se atualiza sozinha (antes a figurinha ficava como texto até sair e voltar)
    API["/api/version"] = {"web": "9999"}
    c = b.new_context(viewport={"width": 412, "height": 860})
    c.add_init_script("localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'})); localStorage.setItem('vyron.session', JSON.stringify({cookie:true,userId:1,username:'charles',remember:true}))")
    q = c.new_page(); q.goto(BASE + "/app/#/s/5/11"); q.wait_for_selector("#msgs .msg", timeout=15000)
    try: q.wait_for_selector(".upd-bar", timeout=20000); upd = True
    except Exception: upd = False
    check(upd, "versão nova no servidor: a página avisa e atualiza sozinha")
    c.close(); del API["/api/version"]

    # v6.95: a CSP mais rígida (sem <style> embutido) não quebra nada nas páginas daqui
    c = b.new_context(viewport={"width": 390, "height": 844}, extra_http_headers={"X-Test-Csp": "1"})
    c.add_init_script("localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'})); localStorage.setItem('vyron.session', JSON.stringify({cookie:true,userId:1,username:'charles',remember:true}))")
    for url in ["/app/#/s/5/11", "/404.html", "/cam/"]:
        q = c.new_page(); watch_csp(q); q.goto(BASE + url); q.wait_for_timeout(1500)
        if url.startswith("/app"):
            check(q.evaluate("!!document.getElementById('vy-voice-css') && document.adoptedStyleSheets.length >= 1"), "CSP: estilo das mensagens de áudio sem <style> (folha construída)")
        if url == "/404.html":
            check(q.evaluate("getComputedStyle(document.querySelector('.nf')).textAlign") == "center", "CSP: 404 com o estilo vindo do 404.css")
        q.close()
    c.close()
    check(not csp_msgs, "CSP: nenhuma violação nas páginas (" + " | ".join(csp_msgs[:3]) + ")")
    b.close()

srv.shutdown()
if fails: sys.exit(1)
print("app no celular ok")
