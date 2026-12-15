#!/usr/bin/env python3
"""v6.99 — Depois de copiar o banco para a "Supabase" (deploy/db-move.sh): o VYRON liga no banco novo e os dados vieram.
Uso: python3 test_dbmove.py http://127.0.0.1:5199
As contas são as que o test_friends.py criou no banco antigo (mesma senha)."""
import json, sys, time, urllib.request, urllib.error

BASE = sys.argv[1].rstrip("/")
PW = "Senha-Forte-Teste-123!"
fails = []

def call(method, path, body=None, token=None):
    req = urllib.request.Request(BASE + path, data=None if body is None else json.dumps(body).encode(), method=method)
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "6.99.0")
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=20) as r: code, txt = r.status, r.read().decode()
    except urllib.error.HTTPError as e: code, txt = e.code, e.read().decode()
    try: return code, json.loads(txt) if txt else None
    except ValueError: return code, txt

def check(cond, msg):
    print(("ok   " if cond else "::error::FAIL ") + msg)
    if not cond: fails.append(msg)

for _ in range(60):
    try: urllib.request.urlopen(BASE + "/api/config", timeout=3); break
    except urllib.error.HTTPError: break
    except Exception: time.sleep(1)
else: raise SystemExit("::error::o servidor não subiu no banco novo")

code, r = call("POST", "/api/auth/login", {"username": "talice", "password": PW})
check(code == 200 and r and r.get("token"), f"login com conta criada ANTES da cópia ({code})")
tok = (r or {}).get("token")
code, r = call("GET", "/api/social/users/search?q=tdave", token=tok)
b = next((x for x in (r or []) if x.get("username") == "tdave"), None) if code == 200 else None
check(b is not None and b.get("relationship") == "Friend", f"amizade (alice e dave) de antes da cópia continua ({code}, {b})")
code, r = call("GET", "/api/social/friends", token=tok)
check(code == 200 and len(r) >= 1, f"lista de amigos veio do banco novo ({code}, {len(r or [])})")
# o banco novo aceita gravar (as sequências dos números vieram certas)
code, srv = call("POST", "/api/servers", {"name": "Depois da cópia"}, token=tok)
check(code == 200 and srv and srv.get("id"), f"criar servidor no banco novo (sequências certas) ({code})")
print()
if fails: raise SystemExit(f"::error::{len(fails)} falha(s)")
print("banco copiado: tudo certo")
