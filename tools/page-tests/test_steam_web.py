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
    "/api/social/users/2/profile": {"id": 2, "username": "marina", "displayName": "Marina", "bio": "", "avatarUrl": "", "status": "Online", "memberSince": "2025-01-10T00:00:00Z",
                                    "relationship": "Friend", "mutualServers": [], "items": None, "steam": CARD},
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
        if self.path == "/api/servers": state["created"] = body.get("name"); API["/api/servers"] = [{"id": 7, "name": body.get("name"), "iconUrl": "", "role": "Owner"}]; return self._json({"id": 7, "name": body.get("name")})
        return self._json({})
    def do_PUT(self):
        n = int(self.headers.get("Content-Length") or 0); body = json.loads(self.rfile.read(n) or b"{}")
        if self.path == "/api/steam/prefs": state["prefs"] = body; state["puts"] += 1; return self._json({"prefs": body})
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
    ctx.add_init_script("localStorage.setItem('vyron.session', JSON.stringify({cookie:true,userId:1,username:'charles',remember:true}))")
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
    check(len(pg.query_selector_all("[data-pref]")) == 5, "5 interruptores do que aparece no perfil")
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
    pg.locator(".modal:has(.stm-card)").screenshot(path=os.path.join(OUT, "perfil-steam.png"))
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
