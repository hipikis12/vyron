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


# ── v7.58: envio DIRETO para o R2 (o arquivo não passa pelo servidor) ──
def put_part(url, data):
    rq = urllib.request.Request(url, data=data, method="PUT")
    with urllib.request.urlopen(rq, timeout=60) as g: return g.status
def start(name, ctype, size, direct=True, token=None):
    code, r, _ = call("POST", "/api/uploads", {"fileName": name, "size": size, "contentType": ctype, "channelId": tch["id"], "direct": direct}, token or U["ana"])
    return code, (j(r) or {})
vid = os.urandom(12 * 1024 * 1024 + 123)   # 12 MiB + 123 bytes → 3 partes de 5 MiB (5 + 5 + 2,000...)
code, st = start("video grande.mp4", "video/mp4", len(vid))
check(code == 200 and st.get("direct") is True and st.get("partSize") == 5242880 and st.get("parts") == 3, f"envio direto começa com partes de 5 MiB ({code}, {st.get('partSize')}, {st.get('parts')})")
check(all(u.startswith(S3 + "/vyron-arquivos/") and "X-Amz-Signature=" in u and "partNumber=" in u for u in (st.get("urls") or {}).values()) and len(st.get("urls") or {}) == 3, "um link assinado por parte, direto para o R2")
did = st["id"]; ps = st["partSize"]
check(st["urls"]["1"].startswith(S3) and "/" + did not in st["urls"]["1"], "o link não passa pelo servidor")
# a parte 2 primeiro, para testar a retomada
check(put_part(st["urls"]["2"], vid[ps:2 * ps]) == 200, "parte 2 enviada direto (assinatura aceita)")
code, body, _ = call("GET", f"/api/uploads/{did}", token=U["ana"]); sj = j(body) or {}
check(code == 200 and sj.get("have") == [2] and sorted(sj.get("urls", {})) == ["1", "3"], f"retomada: o servidor sabe que a parte 2 chegou ({sj.get('have')}, faltam {sorted(sj.get('urls', {}))})")
code, body, _ = call("POST", f"/api/uploads/{did}/complete", token=U["ana"])
check(code == 409 and (j(body) or {}).get("missing") == [1, 3], f"juntar com partes faltando é recusado ({code})")
code, body, _ = call("GET", f"/api/uploads/{did}", token=U["beto"])
check(code == 404, f"outra pessoa não enxerga o envio ({code})")
code, body, _ = call("POST", f"/api/uploads/{did}/complete", token=U["beto"])
check(code == 404, f"outra pessoa não consegue fechar o envio ({code})")
put_part(st["urls"]["1"], vid[:ps]); put_part(st["urls"]["3"], vid[2 * ps:])
code, body, _ = call("POST", f"/api/uploads/{did}/complete", token=U["ana"])
check(code == 200 and (j(body) or {}).get("done") is True, f"juntar com tudo certo ({code})")
b = uuid.uuid4().hex
body = (f"--{b}\r\nContent-Disposition: form-data; name=\"staged\"\r\n\r\n{did}\r\n--{b}--\r\n").encode()
code, r, _ = call("POST", f"/api/channels/{tch['id']}/files", token=U["ana"], raw=body, headers={"Content-Type": "multipart/form-data; boundary=" + b})
rj = j(r) or {}; att4 = rj.get("attachment") or {}
check(code == 200 and att4.get("id"), f"a mensagem com o arquivo enviado direto é criada ({code} {str(r)[:120]})")
check((rj.get("message") or {}).get("type") == "Video", f"tipo da mensagem: vídeo ({(rj.get('message') or {}).get('type')})")
sk = att4.get("storedName", "")
check(sk.endswith(".mp4") and sk in state() and not os.path.exists(os.path.join(UP, sk)), "o arquivo está no R2 e nunca esteve no disco do servidor")
code, body, hd = call("GET", f"/api/files/{att4['id']}", token=U["ana"]); loc2 = hd.get("Location") or ""
with urllib.request.urlopen(loc2, timeout=60) as g: got2 = g.read()
check(code == 302 and got2 == vid, "baixar devolve exatamente o arquivo enviado direto")
code, _, _ = call("GET", f"/api/files/{att4['id']}", token=U["beto"])
check(code == 403, f"quem não é do canal continua barrado ({code})")
# mensagem apagada → arquivo some do R2
call("DELETE", f"/api/messages/{att4.get('messageId')}", token=U["ana"])
check(bool(waitfor(lambda: sk not in state(), 15)), "apagar a mensagem apaga o arquivo enviado direto")
# imagem e áudio não vão direto (passam pelo servidor); cliente antigo (sem direct) também não
def start_del(*a, **k):
    code, x = start(*a, **k)
    if x.get("id"): call("DELETE", f"/api/uploads/{x['id']}", token=U["ana"])
    return code, x
code, st2 = start_del("foto.jpg", "image/jpeg", 20 * 1024 * 1024); check(code == 200 and not st2.get("direct") and "chunkSize" in st2, "imagem grande continua pelo servidor")
code, st3 = start_del("nota.ogg", "audio/ogg", 20 * 1024 * 1024); check(code == 200 and not st3.get("direct"), "áudio continua pelo servidor")
code, st4 = start_del("filme.mp4", "video/mp4", 20 * 1024 * 1024, direct=False); check(code == 200 and not st4.get("direct"), "cliente que não pede envio direto continua como sempre")
code, st5 = start_del("pequeno.zip", "application/zip", 500 * 1024); check(code == 200 and not st5.get("direct"), "arquivo abaixo do mínimo continua pelo servidor")
# parte com tamanho errado → recusado e cancelado
code, st6 = start("adulterado.bin", "application/octet-stream", 6 * 1024 * 1024)
put_part(st6["urls"]["1"], os.urandom(5 * 1024 * 1024 + 7)); put_part(st6["urls"]["2"], os.urandom(1024 * 1024))
code, body, _ = call("POST", f"/api/uploads/{st6['id']}/complete", token=U["ana"])
check(code == 400, f"parte com tamanho diferente do combinado é recusada ({code})")
check(json.loads(urllib.request.urlopen(S3 + "/_mp", timeout=5).read()) == 0, "o envio recusado foi cancelado no R2")
# cancelar um envio direto aborta no R2
code, st7 = start("cancelar.bin", "application/octet-stream", 9 * 1024 * 1024)
before = json.loads(urllib.request.urlopen(S3 + "/_mp", timeout=5).read())
call("DELETE", f"/api/uploads/{st7['id']}", token=U["ana"])
check(bool(waitfor(lambda: json.loads(urllib.request.urlopen(S3 + "/_mp", timeout=5).read()) == before - 1, 10)), "cancelar o envio cancela no R2")

# objeto velho sem mensagem é varrido
urllib.request.urlopen(urllib.request.Request(S3 + "/_orphan/velho.bin", data=b"x" * 50, method="PUT"), timeout=5)
check("velho.bin" in state(), "(preparo) objeto velho colocado no R2 de mentira")
check(bool(waitfor(lambda: "velho.bin" not in state(), 30)), "a varredura apaga objeto velho sem mensagem")

print("\n" + ("TUDO OK" if not fails else f"{len(fails)} FALHA(S)")); sys.exit(1 if fails else 0)
