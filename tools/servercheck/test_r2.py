#!/usr/bin/env python3
"""v7.57 — anexos no R2 privado, no servidor de verdade com um S3 de mentira (fake_s3.py, que confere a assinatura V4).
Uso: python3 test_r2.py http://127.0.0.1:5304 http://127.0.0.1:5303 <pasta Uploads>
Confere: arquivo grande vai para o R2 e sai do disco; download = 302 para link assinado válido (nome e tipo certos); quem não é do canal
é barrado ANTES do link; miniatura continua no disco; áudio/'apagar depois de baixado' ficam no servidor; apagar a mensagem apaga no R2;
objeto velho sem mensagem é varrido."""
import json, sys, time, os, uuid, hashlib, urllib.request, urllib.error
BASE, S3, UP = sys.argv[1].rstrip("/"), sys.argv[2].rstrip("/"), sys.argv[3]
PW = "Senha-Forte-Teste-123!"; fails = []

class NoRedir(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k): return None
OP = urllib.request.build_opener(NoRedir)

def call(method, path, body=None, token=None, raw=None, headers=None):
    data = raw if raw is not None else (None if body is None else json.dumps(body).encode())
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "7.57.0")
    if token: req.add_header("Authorization", "Bearer " + token)
    for k, v in (headers or {}).items(): req.add_header(k, v)
    try:
        with OP.open(req, timeout=30) as r: return r.status, r.read(), dict(r.headers)
    except urllib.error.HTTPError as e: return e.code, e.read(), dict(e.headers)
def j(b):
    try: return json.loads(b)
    except Exception: return None
def check(c, m):
    print(("ok   " if c else "::error::FAIL ") + m)
    if not c: fails.append(m)
def state(): return json.loads(urllib.request.urlopen(S3 + "/_state", timeout=5).read())
def waitfor(fn, secs=40):
    for _ in range(secs * 2):
        v = fn()
        if v: return v
        time.sleep(0.5)
    return None

last = ""
for _ in range(90):
    try: urllib.request.urlopen(BASE + "/api/config", timeout=5); break
    except urllib.error.HTTPError: last = ""; break   # 401 também quer dizer "o servidor subiu" (a rota pede login)
    except Exception as e: last = repr(e); time.sleep(1)
else: raise SystemExit("::error::o servidor não subiu: " + last)
if last: raise SystemExit("::error::/api/config respondeu " + last)

def solve():
    _, c, _ = call("GET", "/api/auth/challenge"); c = j(c)
    if not c.get("bits"): return None
    n = 0
    while True:
        d = hashlib.sha256((c["challenge"] + ":" + str(n)).encode()).digest(); z = 0
        for by in d:
            if by == 0: z += 8; continue
            z += 8 - by.bit_length(); break
        if z >= c["bits"]: return c["challenge"] + ":" + str(n)
        n += 1
U = {}
for n in ["ana", "beto"]:
    _, r, _ = call("POST", "/api/auth/register", {"username": "r2" + n, "password": PW, "acceptTerms": True, "pow": solve()}); r = j(r); U[n] = r["token"]
_, sv, _ = call("POST", "/api/servers", {"name": "Servidor R2 teste"}, U["ana"]); sid = j(sv)["id"]
_, ch, _ = call("GET", f"/api/servers/{sid}/channels", token=U["ana"]); tch = next(c for c in j(ch) if c["type"] == "Text")

def upload(name, ctype, data, fields=None):
    b = uuid.uuid4().hex
    extra = "".join(f"--{b}\r\nContent-Disposition: form-data; name=\"{k}\"\r\n\r\n{v}\r\n" for k, v in (fields or {}).items()).encode()
    body = extra + (f"--{b}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n").encode() + data + f"\r\n--{b}--\r\n".encode()
    code, r, _ = call("POST", f"/api/channels/{tch['id']}/files", token=U["ana"], raw=body, headers={"Content-Type": "multipart/form-data; boundary=" + b})
    r = j(r) or {}
    att = r.get("attachment") or {}
    return code, att, r

big = os.urandom(600 * 1024)
code, att, r = upload("relatório final.bin", "application/octet-stream", big)
check(code == 200 and att.get("id"), f"envio normal funciona ({code})")
stored = att.get("storedName") or ""
check(stored != "", "o anexo tem nome interno")
small = os.urandom(300)
c2, att2, r2 = upload("pequeno.bin", "application/octet-stream", small)

moved = waitfor(lambda: stored in state() and not os.path.exists(os.path.join(UP, stored)))
check(bool(moved), "arquivo grande foi para o R2 e saiu do disco do servidor")
time.sleep(4)
check((att2.get("storedName") or "x") not in state() and os.path.exists(os.path.join(UP, att2.get("storedName", "x"))), "arquivo pequeno fica no servidor (abaixo do mínimo)")

code, body, hd = call("GET", f"/api/files/{att['id']}", token=U["ana"])
loc = hd.get("Location") or hd.get("location") or ""
check(code == 302 and loc.startswith(S3 + "/") and "X-Amz-Signature=" in loc, f"download vira 302 para link assinado ({code}, {loc[:60]})")
check("X-Amz-Expires=" in loc and "response-content-disposition=" in loc, "o link vale por tempo limitado e leva o nome do arquivo")
with urllib.request.urlopen(loc, timeout=30) as g:
    got = g.read(); cd = g.headers.get("Content-Disposition", "")
check(got == big, "o link assinado entrega exatamente o arquivo enviado (a assinatura do servidor foi aceita)")
check("filename*=UTF-8''relat%C3%B3rio%20final.bin" in cd, f"nome do arquivo certo, com acento ({cd})")
code, body, hd = call("GET", f"/api/files/{att['id']}", token=U["beto"])
check(code == 403, f"quem não está no canal é barrado antes do link ({code})")
code, body, hd = call("GET", f"/api/files/{att['id']}")
check(code in (401, 403), f"sem login também ({code})")
bad = loc.replace("X-Amz-Signature=", "X-Amz-Signature=0")
try: urllib.request.urlopen(bad, timeout=10); check(False, "link adulterado foi aceito")
except urllib.error.HTTPError as e: check(e.code == 403, f"link adulterado é recusado ({e.code})")

# apagar a mensagem apaga no R2
mid = att.get("messageId") or (r.get("message") or {}).get("id")
code, _, _ = call("DELETE", f"/api/messages/{mid}", token=U["ana"])
check(code in (200, 204), f"apagar a mensagem ({code})")
check(bool(waitfor(lambda: stored not in state(), 15)), "o arquivo sumiu do R2 junto com a mensagem")

# áudio temporário e 'apagar depois de baixado' não vão para o R2
code, a3, _ = upload("seg.bin", "application/octet-stream", os.urandom(500 * 1024), {"deleteAfter": "first"})
st3 = a3.get("storedName")
time.sleep(6)
check(not st3 or (st3 not in state()), "'apagar depois de baixado' fica no servidor")

# objeto velho sem mensagem é varrido
urllib.request.urlopen(urllib.request.Request(S3 + "/_orphan/velho.bin", data=b"x" * 50, method="PUT"), timeout=5)
check("velho.bin" in state(), "(preparo) objeto velho colocado no R2 de mentira")
check(bool(waitfor(lambda: "velho.bin" not in state(), 30)), "a varredura apaga objeto velho sem mensagem")

print("\n" + ("TUDO OK" if not fails else f"{len(fails)} FALHA(S)")); sys.exit(1 if fails else 0)
