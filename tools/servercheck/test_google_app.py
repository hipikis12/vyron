#!/usr/bin/env python3
"""v7.79 — login com Google pelo APP ANDROID (aba do Chrome + código de uso único), testado no servidor de verdade.
Uso: python3 test_google_app.py http://127.0.0.1:5196
O servidor roda com um Google__ClientId/ClientSecret FALSOS (nada vai ao Google: o teste para antes da troca do código).
Confere: o começo do app recusa resumo inválido; o começo leva ao Google e amarra o fluxo à aba (cookie); a volta do app
Android abre o APP do VYRON (intent:// com o pacote), nunca a página; sem o cookie do fluxo, recusa; o app do Windows
continua voltando pelo endereço local; código inventado não vale; conectar pelo app exige estar logado."""
import base64, hashlib, json, os, sys, urllib.error, urllib.parse, urllib.request

BASE = sys.argv[1].rstrip("/")
fails = []

def check(cond, msg):
    print(("ok   " if cond else "::error::FAIL ") + msg)
    if not cond: fails.append(msg)

def call(method, path, body=None):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "7.79.0")
    try:
        with urllib.request.urlopen(req, timeout=30) as r: code, b = r.status, r.read()
    except urllib.error.HTTPError as e: code, b = e.code, e.read()
    try: return code, (json.loads(b) if b else None)
    except ValueError: return code, b.decode(errors="replace")

class NoRedir(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k): return None

def get(path, cookie=""):
    req = urllib.request.Request(BASE + path)
    if cookie: req.add_header("Cookie", cookie)
    try: r = urllib.request.build_opener(NoRedir).open(req, timeout=15)
    except urllib.error.HTTPError as e: r = e
    cookies = [c.split(";")[0] for c in (r.headers.get_all("Set-Cookie") or [])]
    return r.status if hasattr(r, "status") else r.code, r.headers.get("Location", ""), "; ".join(cookies)

b64 = lambda b: base64.urlsafe_b64encode(b).rstrip(b"=").decode()
verifier = b64(os.urandom(48))
ac = b64(hashlib.sha256(verifier.encode()).digest())

code, g = call("GET", "/api/auth/google/enabled")
check(code == 200 and isinstance(g, dict) and g.get("enabled") is True, f"login com Google ligado no servidor de teste ({code} {g})")

code, _, _ = get("/api/auth/google/app?target=android&ac=curto")
check(code == 400, f"Android: resumo do verificador inválido é recusado ({code})")

code, loc, ck = get("/api/auth/google/app?target=android&remember=true&ac=" + ac)
q = urllib.parse.parse_qs(urllib.parse.urlparse(loc).query)
st = (q.get("state") or [""])[0]
check(code in (302, 303) and loc.startswith("https://accounts.google.com/") and st and "vy_gflow=" in ck, f"Android: o começo leva ao Google e amarra o fluxo à aba ({code} {loc[:40]})")
check(verifier not in loc and ac not in loc, "Android: o endereço do Google não leva o verificador nem o resumo do app")

code, loc, _ = get("/api/auth/google/callback?error=access_denied&state=" + urllib.parse.quote(st), ck)
check(code in (302, 303) and loc.startswith("intent://google?r=cancel") and loc.endswith("#Intent;scheme=vyron;package=br.com.vyronbr.app;end"),
      f"Android: cancelar no Google volta para o APP do VYRON (intent com o pacote), não para a página ({code} {loc[:100]})")

code, loc, ck2 = get("/api/auth/google/app?target=android&ac=" + ac)
st2 = (urllib.parse.parse_qs(urllib.parse.urlparse(loc).query).get("state") or [""])[0]
code, loc, _ = get("/api/auth/google/callback?code=abc&state=" + urllib.parse.quote(st2))
check(code in (302, 303) and loc == "/app/#google=state", f"Android: volta sem o cookie do fluxo é recusada e não abre o app ({code} {loc})")

code, loc, ck3 = get("/api/auth/google/app?port=50111&ac=" + ac)
st3 = (urllib.parse.parse_qs(urllib.parse.urlparse(loc).query).get("state") or [""])[0]
code, loc, _ = get("/api/auth/google/callback?error=access_denied&state=" + urllib.parse.quote(st3), ck3)
check(code in (302, 303) and loc.startswith("http://127.0.0.1:50111/google?r=cancel"), f"Windows: continua voltando pelo endereço local do app ({code} {loc[:60]})")

code, _ = call("POST", "/api/auth/google/app-exchange", {"code": b64(os.urandom(32)), "verifier": verifier})
check(code == 400, f"Android: código inventado não vale ({code})")
code, _ = call("POST", "/api/auth/google/app-exchange", {"code": "x", "verifier": "y"})
check(code == 400, f"Android: pedido malformado é recusado ({code})")

code, _ = call("POST", "/api/auth/google/link", {"app": "android", "appChallenge": ac})
check(code == 401, f"Android: conectar o Google exige estar logado ({code})")
code, _, _ = get("/api/auth/google/app?target=android&ac=" + ac + "&lt=falso")
check(code == 400, f"Android: bilhete de conectar falso é recusado ({code})")

if fails: print(f"\n{len(fails)} falha(s)"); sys.exit(1)
print("\nlogin com Google pelo app Android ok")
