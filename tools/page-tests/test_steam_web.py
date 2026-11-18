# v7.15 — a versão web DE VERDADE (app/index.html + scripts) contra uma API falsa: primeiros passos na primeira vez
# (criar servidor, convite, app na Microsoft Store), Configurações › 🎮 Steam (conectada, interruptores) e o cartão Steam no perfil.
# Uso: python3 test_steam_web.py <pasta wwwroot>   (CHROMIUM_PATH opcional) — prints em <pasta>/../prints-steam/
import json, os, re, sys, threading, http.server, functools
from playwright.sync_api import sync_playwright
ROOT = os.path.abspath(sys.argv[1])
OUT = os.path.join(os.path.dirname(ROOT), "prints-steam")
os.makedirs(OUT, exist_ok=True)

CARD = {"persona": "Marina_SP", "avatar": "", "profileUrl": "https://steamcommunity.com/id/marina", "level": 37, "isPublic": True, "gameCount": 214,
        "totalHours": 2418, "twoWeeksHours": 31, "achievements": 1204,
        "games": [{"appId": 730, "name": "Counter-Strike 2", "hours": 1380, "recent": True, "got": 1, "total": 1},
                  {"appId": 578080, "name": "PUBG: BATTLEGROUNDS", "hours": 640, "recent": False, "got": 21, "total": 50},
                  {"appId": 367520, "name": "Hollow Knight", "hours": 88, "recent": False, "got": 63, "total": 63}],
        "rare": {"name": "Steel Heart", "game": "Hollow Knight", "appId": 367520, "percent": 1.8}, "nowPlaying": {"name": "Counter-Strike 2", "appId": 730}}
state = {"prefs": {"card": True, "games": True, "achievements": True, "nowPlaying": True, "hours": True}, "created": None, "puts": 0}
API = {
    "/api/auth/me": {"userId": 1, "username": "charles", "email": "c@exemplo.com", "isAdmin": False},
    "/api/social/me": {"displayName": "Charles", "avatarUrl": "", "status": "Online", "bio": ""},
    "/api/config": {"steam": True}, "/api/billing/me": {}, "/api/billing/plans": {}, "/api/me/theme": {},
    "/api/servers": [],
    "/api/servers/7/voice": [],   # v7.26: o app abre direto no último servidor
    "/api/servers/7/steam": {"enabled": True, "serverName": "Turma do Charles", "finder": True, "ranking": True, "rankingOff": False, "rankingSite": True, "challenges": True, "canManage": True,
                             "linked": True, "inRanking": True, "season": {"key": "2026-11", "label": "Novembro de 2026", "endsAt": "2026-12-01T03:00:00Z"}, "prizes": [1500, 800, 400], "minPlayers": 10},
    "/api/servers/7/steam/games": {"linked": 4, "games": [
        {"appId": 730, "name": "Counter-Strike 2", "count": 3, "playing": 1, "players": [
            {"userId": 2, "name": "Marina", "avatarUrl": "", "status": "Online", "playing": True, "recent": True, "hours": 1380},
            {"userId": 3, "name": "Leo", "avatarUrl": "", "status": "Online", "playing": False, "recent": True, "hours": None},
            {"userId": 1, "name": "Charles", "avatarUrl": "", "status": "Online", "playing": False, "recent": False, "hours": 95}]},
        {"appId": 578080, "name": "PUBG: BATTLEGROUNDS", "count": 2, "playing": 0, "players": [
            {"userId": 3, "name": "Leo", "avatarUrl": "", "status": "Online", "playing": False, "recent": False, "hours": None},
            {"userId": 4, "name": "Bia", "avatarUrl": "", "status": "Offline", "playing": False, "recent": False, "hours": 40}]}]},
    "/api/servers/7/steam/ranking": {"season": {"key": "2026-11", "label": "Novembro de 2026", "endsAt": "2026-12-01T03:00:00Z", "current": True}, "tab": "geral", "participants": 12, "minPlayers": 10,
        "prizes": [1500, 800, 400], "tabs": [{"id": "geral", "name": "⚡ Geral"}, {"id": "conquistas", "name": "🎯 Conquistas"}, {"id": "app:730", "name": "Counter-Strike 2"}],
        "rows": [{"pos": 1, "userId": 2, "name": "Marina", "avatarUrl": "", "points": 482, "hours": 62, "achPoints": 420, "achCount": 14, "me": False},
                 {"pos": 2, "userId": 3, "name": "Leo", "avatarUrl": "", "points": 431, "hours": 71, "achPoints": 360, "achCount": 9, "me": False},
                 {"pos": 3, "userId": 5, "name": "Kai", "avatarUrl": "", "points": 399, "hours": 55, "achPoints": 344, "achCount": 11, "me": False},
                 {"pos": 4, "userId": 1, "name": "Charles", "avatarUrl": "", "points": 194, "hours": 24, "achPoints": 170, "achCount": 6, "me": True}],
        "me": None, "ahead": 206, "lastWinners": [{"season": "2026-10", "label": "Outubro", "place": 1, "userId": 3, "name": "Leo", "points": 300, "pearls": 1500}]},
    "/api/steam/challenges": {"enabled": True, "linked": True, "week": "2026-W45", "endsAt": "2026-11-09T03:00:00Z", "cap": 300, "earned": 100, "updatedAt": None,
        "items": [{"id": "conquistas5", "title": "Desbloqueie 5 conquistas", "reward": 80, "goal": 5, "unit": "", "progress": 3, "done": False, "claimed": False},
                  {"id": "novo", "title": "Experimente um jogo novo: 1 h num jogo que você ainda não tinha jogado", "reward": 100, "goal": 60, "unit": "min", "progress": 60, "done": True, "claimed": True},
                  {"id": "amigo", "title": "Jogue o mesmo jogo que um amigo do VYRON nesta semana (30 min cada)", "reward": 120, "goal": 1, "unit": "", "progress": 1, "done": True, "claimed": False}]},
    "/api/social/users/2/profile": {"id": 2, "username": "marina", "displayName": "Marina", "bio": "", "avatarUrl": "", "status": "Online", "memberSince": "2025-01-10T00:00:00Z",
                                    "relationship": "Friend", "mutualServers": [], "items": None, "steam": CARD, "steamAwards": [{"place": 1, "server": "Turma do Charles", "month": "Outubro"}]},
}
class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
    def _json(self, obj, code=200):
        b = json.dumps(obj).encode()
        self.send_response(code); self.send_header("Content-Type", "application/json; charset=utf-8"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self):
        path = self.path.split("?")[0]
        if path == "/api/steam/me": return self._json({"enabled": True, "linked": True, "prefs": state["prefs"], "card": CARD, "problem": "", "refreshedAt": "2026-11-04T12:00:00Z"})
        if path.startswith("/api/"):
            if path in API: return self._json(API[path])
            return self._json([] if path.endswith("s") else {})
        if path.startswith("/hubs/"): self.send_response(404); self.end_headers(); return
        return super().do_GET()
    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0); body = json.loads(self.rfile.read(n) or b"{}")
        if self.path.startswith("/api/steam/challenges/"): state["claimed"] = self.path.split("/")[-2]; return self._json({"pearls": 120, "message": "+120 pérolas! 🫧"})
        if self.path == "/api/servers": state["created"] = body.get("name"); API["/api/servers"] = [{"id": 7, "name": body.get("name"), "iconUrl": "", "role": "Owner"}]; return self._json({"id": 7, "name": body.get("name")})
        return self._json({})
    def do_PUT(self):
        n = int(self.headers.get("Content-Length") or 0); body = json.loads(self.rfile.read(n) or b"{}")
        if self.path == "/api/steam/prefs": state["prefs"] = body; state["puts"] += 1; return self._json({"prefs": body})
        if self.path == "/api/servers/7/steam/ranking": state["rankOff"] = body.get("off"); return self._json({"off": body.get("off")})
        return self._json({})

srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8774), functools.partial(H, directory=ROOT))
threading.Thread(target=srv.serve_forever, daemon=True).start()
BASE = "http://127.0.0.1:8774"

fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Steam e primeiros passos::" + msg, flush=True)

with sync_playwright() as p:
    b = p.chromium.launch(**({"executable_path": os.environ["CHROMIUM_PATH"]} if os.environ.get("CHROMIUM_PATH") else {}))
    ctx = b.new_context(viewport={"width": 1280, "height": 860}, device_scale_factor=1.5)
    ctx.add_init_script("localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'})); localStorage.setItem('vyron.session', JSON.stringify({cookie:true,userId:1,username:'charles',remember:true}))")
    errors = []
    pg = ctx.new_page()
    pg.on("pageerror", lambda e: errors.append(str(e)))
    pg.goto(BASE + "/app/")
    # 1) primeira vez, sem servidores: primeiros passos
    pg.wait_for_selector(".welcome-modal", timeout=15000)
    txt = pg.inner_text(".welcome-modal")
    check("Crie o seu servidor" in txt and "Recebeu um convite" in txt and "Microsoft Store" in txt and "Steam" in txt, "primeiros passos: servidor, convite, app na loja e Steam")
    href = pg.get_attribute(".welcome-modal a.btn.primary", "href") or ""
    check(href.startswith("https://apps.microsoft.com/detail/9n2lmbhth9zr"), f"link da Microsoft Store ({href})")
    pg.screenshot(path=os.path.join(OUT, "primeiros-passos.png"))
    pg.fill("#wlName", "Turma do Charles"); pg.click('[data-wl="create"]')
    pg.wait_for_timeout(800)
    check(state["created"] == "Turma do Charles" and not pg.query_selector(".welcome-modal"), "criar servidor pelos primeiros passos fecha a janela")
    # 2) só na primeira vez
    pg.reload(); pg.wait_for_timeout(1500)
    check(not pg.query_selector(".welcome-modal"), "primeiros passos não aparecem de novo")
    # 3) Configurações › Steam
    pg.evaluate("location.hash = '#/steam'"); pg.reload()
    pg.wait_for_selector(".stm-sw", timeout=15000); pg.wait_for_timeout(400)
    st = pg.inner_text("#setSec")
    check("Marina_SP" in st and "Conectada" in st and "Desconectar" in st, "Steam conectada nas configurações")
    check(len(pg.query_selector_all("[data-pref]")) == 6, "6 interruptores (o que aparece no perfil e o ranking)")
    check(pg.query_selector('.settings nav [data-sec="steam"]') is not None, "🎮 Steam no menu das configurações")
    pg.screenshot(path=os.path.join(OUT, "config-steam.png"))
    pg.click('[data-pref="hours"]'); pg.wait_for_timeout(600)
    check(state["puts"] == 1 and state["prefs"].get("hours") is False and state["prefs"].get("card") is True, f"desligar as horas salva ({state['prefs']})")
    # 4) cartão Steam no perfil de outra pessoa
    pg.keyboard.press("Escape"); pg.wait_for_timeout(300)
    pg.evaluate("VyApp.showProfile(2)"); pg.wait_for_selector(".stm-card", timeout=8000); pg.wait_for_timeout(500)
    card = pg.inner_text(".stm-card")
    check("Nível" in card and "2.418 h" in card and "Jogando agora" in card and "Steel Heart" in card and "100% ★" in card, "perfil: nível, horas, jogando agora, 100% e conquista rara")
    check(card.count("Counter-Strike 2") == 1, "o jogo em andamento não aparece duas vezes")
    check("1º · Outubro" in pg.inner_text(".stm-awards"), "pódio da temporada no perfil")
    pg.locator(".modal:has(.stm-card)").screenshot(path=os.path.join(OUT, "perfil-steam.png"))
    pg.keyboard.press("Escape"); pg.wait_for_timeout(300)
    # v7.16: 🎮 Jogos do servidor — quem joga o quê, ranking e desafios
    pg.evaluate("VySteam.openServer(7)"); pg.wait_for_selector(".stm-gg", timeout=8000); pg.wait_for_timeout(400)
    gtxt = pg.inner_text("#stmBody")
    check("Counter-Strike 2" in gtxt and "1 jogando agora" in gtxt and "Marina" in gtxt and "você" in gtxt, "quem joga o quê: jogos, jogando agora e você")
    check(len(pg.query_selector_all("[data-call]")) >= 3, "botão Chamar para os outros")
    pg.locator(".modal:has(.stm-srv)").screenshot(path=os.path.join(OUT, "jogos-servidor.png"))
    pg.click('[data-stab="ranking"]'); pg.wait_for_selector(".stm-rk", timeout=8000); pg.wait_for_timeout(300)
    rtxt = pg.inner_text("#stmBody")
    check("Novembro de 2026" in rtxt and "482 pts" in rtxt and "Charles (você)" in rtxt and "Faltam 206" in rtxt and "Pódio de Outubro" in rtxt, "ranking: temporada, pontos, você e o pódio anterior")
    pg.locator(".modal:has(.stm-srv)").screenshot(path=os.path.join(OUT, "ranking-servidor.png"))
    pg.click('[data-stab="desafios"]'); pg.wait_for_selector("[data-claim]", timeout=8000); pg.wait_for_timeout(300)
    check(len(pg.query_selector_all("[data-claim]")) == 1 and "resgatado" in pg.inner_text("#stmBody"), "desafios: 1 para resgatar, 1 já resgatado")
    pg.locator(".modal:has(.stm-srv)").screenshot(path=os.path.join(OUT, "desafios.png"))
    pg.click("[data-claim]"); pg.wait_for_timeout(700)
    check(state.get("claimed") == "amigo", f"resgatar chama o servidor ({state.get('claimed')})")
    pg.keyboard.press("Escape"); pg.wait_for_timeout(300)
    # 5) página de volta da Steam
    pg.goto(BASE + "/app/steam/?r=ok"); pg.wait_for_timeout(500)
    check("Steam conectada" in pg.inner_text("body"), "página de volta: conectada")
    pg.goto(BASE + "/app/steam/?r=em-uso"); pg.wait_for_timeout(500)
    check("outra conta do VYRON" in pg.inner_text("body"), "página de volta: conta já usada")
    pg.screenshot(path=os.path.join(OUT, "volta-steam.png"))
    check(not errors, "sem erros de script: " + "; ".join(errors[:3]))
    b.close()
srv.shutdown()
print(f"\n{fails} falha(s)")
sys.exit(1 if fails else 0)
