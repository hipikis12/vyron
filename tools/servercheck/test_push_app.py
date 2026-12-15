#!/usr/bin/env python3
"""v6.82 — Avisos do app Android (FCM), testados no servidor de verdade (SQLite), com uma conta de serviço FALSA.
Uso: python3 test_push_app.py http://127.0.0.1:5199 caminho/do/vyron.db
Confere: ligar/desligar o aparelho, o aparelho preso à sessão (sair desta sessão / de todas apaga), aparelho inválido,
e que mandar DM/menção/chamada com o Google recusando a conta falsa não quebra nada."""
import json, sqlite3, sys, time, urllib.request, urllib.error

BASE = sys.argv[1].rstrip("/")
DB = sys.argv[2]
PW = "Senha-Forte-Teste-123!"
fails = []

def call(method, path, body=None, token=None, expect=None):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    req.add_header("X-Vyron-Version", "6.82.0")
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=20) as r:
            code, txt = r.status, r.read().decode()
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode()
    if expect is not None and code != expect:
        raise SystemExit(f"::error::{method} {path} → {code} (esperado {expect}): {txt[:300]}")
    try: return code, json.loads(txt) if txt else None
    except ValueError: return code, txt

def check(cond, msg):
    print(("ok   " if cond else "::error::FAIL ") + msg)
    if not cond: fails.append(msg)

# v6.98: o cadastro pede o desafio anti-robô resolvido (GET /api/auth/challenge → achar o número)
import hashlib
def solve_pow():
    _, c = call("GET", "/api/auth/challenge", expect=200)
    if not c.get("bits"): return None
    ch, bits, n = c["challenge"], c["bits"], 0
    while True:
        h = hashlib.sha256((ch + ":" + str(n)).encode()).digest()
        z = 0
        for byte in h:
            if byte == 0: z += 8; continue
            z += 8 - byte.bit_length(); break
        if z >= bits: return ch + ":" + str(n)
        n += 1

def subs(user_id):
    con = sqlite3.connect(DB)
    try: return con.execute("SELECT Endpoint, SessionId FROM PushSubs WHERE UserId = ? ORDER BY Id", (user_id,)).fetchall()
    finally: con.close()

for _ in range(60):
    try:
        urllib.request.urlopen(BASE + "/api/config", timeout=3); break
    except urllib.error.HTTPError as e:
        print(f"::error::/api/config respondeu {e.code}: {e.read().decode()[:200]}"); break
    except Exception: time.sleep(1)
else: raise SystemExit("::error::o servidor não subiu")

U = {}
for n in ["ana", "beto"]:
    _, r = call("POST", "/api/auth/register", {"username": "p" + n, "password": PW, "acceptTerms": True, "pow": solve_pow()}, expect=200)
    U[n] = {"id": r["userId"], "t": r["token"]}
A1 = U["ana"]["t"]
_, r = call("POST", "/api/auth/login", {"username": "pana", "password": PW}, expect=200)
A2 = r["token"]   # segunda sessão da Ana (outro celular)

code, _ = call("GET", "/api/push/app")
check(code == 401, "sem login não vê nada")
_, r = call("GET", "/api/push/app", token=A1, expect=200)
check(r.get("enabled") is True, "servidor com a conta de serviço: avisos do app ligados")

T1 = "celular1:APA91b" + "a" * 120
T2 = "celular2:APA91b" + "b" * 120
for bad in ["abc", "tem espaço " + "x" * 30, "../" + "x" * 30, "fcm:" + "x" * 5000]:
    code, _ = call("POST", "/api/push/app", {"token": bad}, token=A1)
    check(code == 400, "aparelho inválido recusado: " + bad[:20])
call("POST", "/api/push/app", {"token": T1}, token=A1, expect=200)
call("POST", "/api/push/app", {"token": T1}, token=A1, expect=200)   # de novo: não duplica
call("POST", "/api/push/app", {"token": T2}, token=A2, expect=200)
rows = subs(U["ana"]["id"])
check(len(rows) == 2 and {e for e, _ in rows} == {"fcm:" + T1, "fcm:" + T2}, "um registro por aparelho (" + str(len(rows)) + ")")
check(all(sid for _, sid in rows) and rows[0][1] != rows[1][1], "cada aparelho preso à sua sessão")

# o mesmo celular troca de identificador → o antigo desta sessão sai
T1b = "celular1:APA91b" + "c" * 120
call("POST", "/api/push/app", {"token": T1b}, token=A1, expect=200)
check({e for e, _ in subs(U["ana"]["id"])} == {"fcm:" + T1b, "fcm:" + T2}, "identificador novo substitui o antigo da mesma sessão")

# o mesmo celular, outra conta → passa para quem entrou
call("POST", "/api/push/app", {"token": T2}, token=U["beto"]["t"], expect=200)
check(("fcm:" + T2) in {e for e, _ in subs(U["beto"]["id"])} and ("fcm:" + T2) not in {e for e, _ in subs(U["ana"]["id"])}, "celular trocado de conta passa para a conta nova")
call("POST", "/api/push/app", {"token": T2}, token=A2, expect=200)

# DM, menção e chamada com o Google recusando a conta falsa: nada quebra
_, dm = call("POST", f"/api/social/dms/with/{U['ana']['id']}", token=U["beto"]["t"], expect=200)
call("POST", f"/api/social/dms/{dm['id']}/messages", {"content": "oi Ana, teste do aviso"}, token=U["beto"]["t"], expect=200)
call("POST", "/api/push/test", token=A1, expect=200)
time.sleep(3)
check(len(subs(U["ana"]["id"])) == 2, "falha do Google (conta falsa) não apaga os aparelhos")

# web push continua separado: o endereço do app não entra pela rota do navegador
code, _ = call("POST", "/api/push/subscribe", {"endpoint": "fcm:" + T1b, "keys": {"p256dh": "x", "auth": "y"}}, token=A1)
check(code == 400, "rota do navegador recusa endereço do app")

# sair desta sessão → só o aparelho dela para de receber
call("POST", "/api/auth/logout", token=A1, expect=204)
check({e for e, _ in subs(U["ana"]["id"])} == {"fcm:" + T2}, "sair apaga só o aparelho desta sessão")

# desligar no app
call("DELETE", "/api/push/app", {"token": T2}, token=A2, expect=204)
check(subs(U["ana"]["id"]) == [], "desligar apaga o aparelho")

# sair de todos os aparelhos → nenhum aparelho do app sobra
_, r = call("POST", "/api/auth/login", {"username": "pana", "password": PW}, expect=200)
A3 = r["token"]
call("POST", "/api/push/app", {"token": T1}, token=A2, expect=200)
call("POST", "/api/push/app", {"token": T2}, token=A3, expect=200)
call("POST", "/api/auth/logout-all", token=A3, expect=204)
check(subs(U["ana"]["id"]) == [], "sair de todos os aparelhos apaga os avisos do app")

if fails:
    print("::error::" + str(len(fails)) + " falha(s): " + "; ".join(fails)); sys.exit(1)
print("avisos do app ok")
