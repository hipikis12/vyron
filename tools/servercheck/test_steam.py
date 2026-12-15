#!/usr/bin/env python3
"""v7.16 — Steam fases 1 a 4 no servidor de verdade (SQLite), com uma Steam FALSA em 127.0.0.1 (Steam__TestApiBase/TestOpenIdUrl).
Uso: python3 test_steam.py http://127.0.0.1:5198 <arquivo do banco SQLite> <porta da Steam falsa>
Confere: entrar pela Steam (OpenID conferido com a "Steam"), cartão, quem joga o quê, ranking da temporada (limite de 6 h por dia,
pontos das conquistas pela raridade), desafios da semana (resgate uma vez só, limite por semana), fim da temporada (pódio + pérolas,
um prêmio por pessoa), sair dos rankings e desconectar (apaga tudo)."""
import datetime, hashlib, json, re, sqlite3, sys, threading, time, urllib.error, urllib.parse, urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

BASE, DB, MOCK = sys.argv[1].rstrip("/"), sys.argv[2], int(sys.argv[3])
PW = "Senha-Forte-Teste-123!"
fails = []
NOW = int(time.time())
# ── a Steam falsa ──
SID = {"a": "76561190000000001", "b": "76561190000000002", "c": "76561190000000003"}
GAMES = {s: {730: ["Counter-Strike 2", 6000, 0], 367520: ["Hollow Knight", 300, 0]} for s in SID.values()}
ACH = {s: {} for s in SID.values()}   # steamid → appid → [(api, achieved, unlocktime)]
PCT = {730: {"A1": 3.0, "A2": 15.0, "A3": 50.0, "A4": 60.0, "A5": 70.0, "A6": 80.0}, 367520: {"H1": 1.5}, 892970: {}}
calls = {"n": 0}

class Mock(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def _j(self, o):
        b = json.dumps(o).encode(); self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self):
        calls["n"] += 1
        u = urllib.parse.urlparse(self.path); q = dict(urllib.parse.parse_qsl(u.query))
        if q.get("key") != "0123456789abcdef0123456789ABCDEF": self.send_response(403); self.end_headers(); return
        s = q.get("steamid") or q.get("steamids")
        if u.path.endswith("GetPlayerSummaries/v2/"):
            playing = s == SID["b"]
            return self._j({"response": {"players": [{"steamid": s, "personaname": "Jogador " + s[-1], "avatarfull": "https://avatars.steamstatic.com/x_full.jpg", "profileurl": "https://steamcommunity.com/profiles/" + s,
                                                       "communityvisibilitystate": 3, **({"gameextrainfo": "Counter-Strike 2", "gameid": "730"} if playing else {})}]}})
        if u.path.endswith("GetSteamLevel/v1/"): return self._j({"response": {"player_level": 37}})
        if u.path.endswith("GetOwnedGames/v1/"):
            g = GAMES[s]; return self._j({"response": {"game_count": len(g), "games": [{"appid": k, "name": v[0], "playtime_forever": v[1], "playtime_2weeks": v[2]} for k, v in g.items()]}})
        if u.path.endswith("GetPlayerAchievements/v1/"):
            app = int(q["appid"]); lst = ACH[s].get(app, [])
            allx = [(a, 0, 0) for a in PCT.get(app, {}) if a not in [x[0] for x in lst]] + lst
            return self._j({"playerstats": {"achievements": [{"apiname": a, "achieved": d, "unlocktime": t, "name": "Conquista " + a} for a, d, t in allx]}})
        if u.path.endswith("GetGlobalAchievementPercentagesForApp/v2/"):
            return self._j({"achievementpercentages": {"achievements": [{"name": k, "percent": str(v)} for k, v in PCT.get(int(q["gameid"]), {}).items()]}})
        self.send_response(404); self.end_headers()
    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0); body = dict(urllib.parse.parse_qsl(self.rfile.read(n).decode()))
        ok = body.get("openid.mode") == "check_authentication" and body.get("openid.sig") == "assinatura-certa"
        b = ("ns:http://specs.openid.net/auth/2.0\nis_valid:" + ("true" if ok else "false") + "\n").encode()
        self.send_response(200); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)

threading.Thread(target=ThreadingHTTPServer(("127.0.0.1", MOCK), Mock).serve_forever, daemon=True).start()
OPENID = f"http://127.0.0.1:{MOCK}/openid/login"

def call(method, path, body=None, token=None, raw=False):
    if method != "GET": time.sleep(0.6)
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "7.16.0")
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=30) as r: code, txt = r.status, r.read().decode()
    except urllib.error.HTTPError as e: code, txt = e.code, e.read().decode()
    try: return code, (json.loads(txt) if txt else None)
    except ValueError: return code, txt
def must(method, path, body=None, token=None, expect=200):
    code, r = call(method, path, body, token)
    if code != expect: raise SystemExit(f"::error::{method} {path} → {code} (esperado {expect}): {str(r)[:300]}")
    return r
def check(cond, msg):
    print(("ok   " if cond else "::error::FAIL ") + msg)
    if not cond: fails.append(msg)
def solve_pow():
    c = must("GET", "/api/auth/challenge")
    if not c.get("bits"): return None
    ch, bits, n = c["challenge"], c["bits"], 0
    while True:
        h = hashlib.sha256((ch + ":" + str(n)).encode()).digest(); z = 0
        for byte in h:
            if byte == 0: z += 8; continue
            z += 8 - byte.bit_length(); break
        if z >= bits: return ch + ":" + str(n)
        n += 1
class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k): return None
def get_redirect(url):
    try:
        with urllib.request.build_opener(NoRedirect).open(url, timeout=30) as r: return r.status, r.headers.get("Location", "")
    except urllib.error.HTTPError as e: return e.code, e.headers.get("Location", "")
def db(sql, args=()):
    con = sqlite3.connect(DB, timeout=10); cur = con.execute(sql, args); rows = cur.fetchall(); con.commit(); con.close(); return rows

for _ in range(90):
    try: urllib.request.urlopen(BASE + "/api/health", timeout=3); break
    except urllib.error.HTTPError: break
    except Exception: time.sleep(1)
else: raise SystemExit("::error::o servidor não subiu")

T, ID = {}, {}
for n in ["a", "b", "c"]:
    r = must("POST", "/api/auth/register", {"username": "steam" + n, "password": PW, "acceptTerms": True, "pow": solve_pow()})
    T[n], ID[n] = r["token"], r["userId"]
srv = must("POST", "/api/servers", {"name": "Turma da Steam"}, token=T["a"])
inv = must("POST", f"/api/servers/{srv['id']}/invites", {}, token=T["a"])
code_inv = inv.get("code") or inv.get("Code")
for n in ["b", "c"]: must("POST", "/api/invites/join", {"code": code_inv}, token=T[n])
call("POST", "/api/social/friends/request", {"userId": ID["b"]}, token=T["a"]); call("POST", "/api/social/friends/request", {"userId": ID["a"]}, token=T["b"])

# ── fase 1: entrar pela Steam ──
def link(n, sig="assinatura-certa"):
    r = must("POST", "/api/steam/start", {}, token=T[n])
    q = dict(urllib.parse.parse_qsl(urllib.parse.urlparse(r["url"]).query))
    check(r["url"].startswith(OPENID) and q["openid.mode"] == "checkid_setup", f"start devolve o endereço da Steam ({r['url'][:60]})")
    claimed = "https://steamcommunity.com/openid/id/" + SID[n]
    back = {"openid.ns": "http://specs.openid.net/auth/2.0", "openid.mode": "id_res", "openid.op_endpoint": OPENID, "openid.claimed_id": claimed, "openid.identity": claimed,
            "openid.return_to": q["openid.return_to"], "openid.response_nonce": "2026-11-04T12:00:00Zabc", "openid.assoc_handle": "1234567890", "openid.signed": "signed,op_endpoint,claimed_id,identity,return_to,response_nonce,assoc_handle", "openid.sig": sig}
    return get_redirect(q["openid.return_to"] + "&" + urllib.parse.urlencode({k: v for k, v in back.items()}))
c, loc = link("a", sig="assinatura-falsa")
check(loc.endswith("r=invalido"), f"assinatura que a Steam não confirma é recusada ({loc})")
c, loc = link("a")
check(c in (301, 302) and loc.endswith("r=ok"), f"Steam conectada ({c} {loc})")
c, loc = link("b"); check(loc.endswith("r=ok"), f"segunda pessoa conectada ({loc})")
# a mesma conta da Steam não liga em outra conta do VYRON
SID_c = SID["c"]; SID["c"] = SID["a"]; c, loc = link("c"); SID["c"] = SID_c
check(loc.endswith("r=em-uso"), f"mesma Steam em outra conta recusada ({loc})")
c, loc = link("c"); check(loc.endswith("r=ok"), f"terceira pessoa conectada ({loc})")
me = must("GET", "/api/steam/me", token=T["a"])
check(me["linked"] and me["card"]["level"] == 37 and me["prefs"]["ranking"] is True, f"cartão e participa do ranking por padrão ({str(me)[:160]})")
prof = must("GET", f"/api/social/users/{ID['b']}/profile", token=T["a"])
check(prof["steam"] and prof["steam"]["nowPlaying"]["name"] == "Counter-Strike 2" and prof["steam"]["totalHours"] is None, f"perfil: jogando agora; horas escondidas por padrão ({str(prof.get('steam'))[:160]})")

# ── fase 2: quem joga o quê ──
info = must("GET", f"/api/servers/{srv['id']}/steam", token=T["b"])
check(info["finder"] and info["ranking"] and not info["canManage"], f"tela 🎮 Jogos (b não é dono) ({info})")
check(must("GET", f"/api/servers/{srv['id']}/steam", token=T["a"])["canManage"], "dono pode ligar/desligar o ranking")
g = must("GET", f"/api/servers/{srv['id']}/steam/games", token=T["c"])
cs = next((x for x in g["games"] if x["appId"] == 730), None)
check(g["linked"] == 3 and cs and cs["count"] == 3 and cs["playing"] == 1 and g["games"][0]["appId"] == 730, f"quem joga o quê: CS2 com 3 pessoas, 1 jogando agora, em primeiro ({str(g)[:200]})")
code, _ = call("GET", f"/api/servers/{srv['id'] + 999}/steam/games", token=T["c"])
check(code == 404, f"só membros veem os jogos do servidor ({code})")

# ── fase 3: joga e desbloqueia → pontos ──
GAMES[SID["a"]][730][1] += 300; GAMES[SID["a"]][730][2] = 300                 # +5 h
GAMES[SID["a"]][892970] = ["Valheim", 90, 90]                                  # jogo novo: 1 h 30
ACH[SID["a"]][730] = [("A1", 1, NOW - 60), ("A2", 1, NOW - 60), ("A3", 1, NOW - 60), ("A4", 1, NOW - 60), ("A5", 1, NOW - 60), ("A6", 1, 1000)]   # A6 é antiga
GAMES[SID["b"]][730][1] += 2000; GAMES[SID["b"]][730][2] = 2000               # +33 h numa leitura só → limite de 6 h/dia
GAMES[SID["c"]][367520][1] += 120
db("UPDATE SteamLinks SET RefreshedAt = '2020-01-01 00:00:00'")
for n in ["a", "b", "c"]:
    code, _ = call("POST", "/api/steam/refresh", {}, token=T[n])
    check(code in (200, 429), f"atualizar {n} ({code}; 429 = o segundo plano já leu)")
time.sleep(1)
rk = must("GET", f"/api/servers/{srv['id']}/steam/ranking", token=T["a"])
pts = {r["userId"]: r for r in rk["rows"]}
# a: 5 h + 1 h 30 (Valheim) = 6 h 30 → limite de 6 h; conquistas da temporada: A1 (3% → 120) + A2 (15% → 40) + A3/A4/A5 (10 cada) = 190 → 196
check(pts.get(ID["a"], {}).get("points") == 196, f"pontos de a: 6 h (limite do dia) + 190 das conquistas ({pts.get(ID['a'])})")
check(pts.get(ID["b"], {}).get("points") == 6 and pts.get(ID["b"], {}).get("hours") == 6, f"b: 33 h viram 6 (limite de 6 h por dia) ({pts.get(ID['b'])})")
check(pts.get(ID["c"], {}).get("points") == 2, f"c: 2 h ({pts.get(ID['c'])})")
check(rk["rows"][0]["userId"] == ID["a"] and rk["rows"][0]["pos"] == 1 and rk["season"]["current"], "a em 1º lugar")
check(any(t["id"] == "app:730" for t in rk["tabs"]), f"aba do Counter-Strike 2 ({rk['tabs']})")
rk2 = must("GET", f"/api/servers/{srv['id']}/steam/ranking?tab=conquistas", token=T["a"])
check(rk2["rows"][0]["points"] == 190 and len(rk2["rows"]) == 1, f"aba conquistas ({rk2['rows'][:2]})")
code, _ = call("PUT", f"/api/servers/{srv['id']}/steam/ranking", {"off": True}, token=T["b"])
check(code == 403, f"só o dono desliga o ranking ({code})")
must("PUT", f"/api/servers/{srv['id']}/steam/ranking", {"off": True}, token=T["a"])
code, _ = call("GET", f"/api/servers/{srv['id']}/steam/ranking", token=T["b"])
check(code == 409, f"ranking desligado pelo dono ({code})")
must("PUT", f"/api/servers/{srv['id']}/steam/ranking", {"off": False}, token=T["a"])
# c sai dos rankings
pr = must("GET", "/api/steam/me", token=T["c"])["prefs"]; pr["ranking"] = False
must("PUT", "/api/steam/prefs", pr, token=T["c"])
rk = must("GET", f"/api/servers/{srv['id']}/steam/ranking", token=T["a"])
check(ID["c"] not in [r["userId"] for r in rk["rows"]], "quem sai dos rankings some do ranking")
pr["ranking"] = True; must("PUT", "/api/steam/prefs", pr, token=T["c"])

# ── fase 4: desafios da semana ──
ch = must("GET", "/api/steam/challenges", token=T["a"])
check(ch["enabled"] and len(ch["items"]) == 3 and ch["cap"] == 300, f"3 desafios na semana ({[i['id'] for i in ch['items']]})")
done = [i for i in ch["items"] if i["done"]]
check(len(done) == 3, f"a cumpriu os 3 (5 conquistas, rara, jogo novo, amigo, servidor, 3 h) ({[(i['id'], i['progress'], i['goal']) for i in ch['items']]})")
before = must("GET", "/api/items/me", token=T["a"])["pearls"]
got = 0
for i in done:
    r = must("POST", f"/api/steam/challenges/{i['id']}/claim", {}, token=T["a"]); got += r["pearls"]
check(0 < got <= 300 and must("GET", "/api/items/me", token=T["a"])["pearls"] == before + got, f"pérolas dos desafios ({got}, no máximo 300 por semana)")
code, _ = call("POST", f"/api/steam/challenges/{done[0]['id']}/claim", {}, token=T["a"]) if done else (409, None)
check(code == 409, f"resgatar duas vezes é recusado ({code})")
cc = must("GET", "/api/steam/challenges", token=T["c"])
nd = [i for i in cc["items"] if not i["done"]]
if nd:
    code, _ = call("POST", f"/api/steam/challenges/{nd[0]['id']}/claim", {}, token=T["c"])
    check(code == 409, f"desafio não cumprido não paga ({code})")

# ── fim da temporada (o servidor fecha sozinho a temporada anterior) ──
def prev_season():
    b = datetime.datetime.utcnow() - datetime.timedelta(hours=3); y, m = (b.year, b.month - 1) if b.month > 1 else (b.year - 1, 12); return f"{y}-{m:02d}"
ps = prev_season()
for n, minutes, ach in [("a", 600, 0), ("b", 1200, 0), ("c", 60, 10)]:   # pontos: a 10 · b 20 · c 11
    db("INSERT INTO SteamStats (UserId, Period, StartAt, BaseJson, LastJson, LastAt, PlayMinutes, AchJson, AchPoints, AchCount, RareCount, Claimed) VALUES (?, ?, '2026-01-01 00:00:00', '', '', '2026-01-02 00:00:00', ?, '', ?, 0, 0, '')", (ID[n], ps, minutes, ach))
import os
open(os.path.join(os.path.dirname(DB), "steam-season.txt"), "w").write(ps)   # o servidor "acha" que a temporada anterior ainda não foi fechada
won = None
for _ in range(60):
    p = must("GET", f"/api/social/users/{ID['b']}/profile", token=T["b"])
    if p.get("steamAwards"): won = p["steamAwards"]; break
    time.sleep(2)
check(won and won[0]["place"] == 1 and won[0]["server"] == "Turma da Steam", f"fim da temporada: b em 1º (20 h) com o pódio no perfil ({won})")
led = must("GET", "/api/items/ledger", token=T["b"])
rows = led if isinstance(led, list) else led.get("items", led.get("entries", []))
check(any("ranking Steam" in (e.get("reason") or "") and e.get("delta") == 1500 for e in rows), f"b recebeu 1.500 pérolas do 1º lugar ({str(rows)[:200]})")
check(len(db("SELECT 1 FROM SteamAwards WHERE Season = ?", (ps,))) == 3, "pódio com 3 lugares")

# ── desconectar apaga tudo ──
must("DELETE", "/api/steam", token=T["c"])
check(not db("SELECT 1 FROM SteamLinks WHERE UserId = ?", (ID["c"],)) and not db("SELECT 1 FROM SteamStats WHERE UserId = ?", (ID["c"],)), "desconectar apaga a conta da Steam e o progresso")
check(must("GET", "/api/steam/me", token=T["c"])["linked"] is False, "c desconectado")
print(f"\n{calls['n']} pedidos à Steam falsa · {len(fails)} falha(s)")
sys.exit(1 if fails else 0)
