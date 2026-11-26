#!/usr/bin/env python3
"""v7.64 — Figurinhas (animadas, com som opcional), testado no servidor de verdade (SQLite).
Uso: python3 test_stickers.py http://127.0.0.1:5199
Cria duas contas, um servidor e uma DM; cria figurinha (WEBP animado + som), manda no canal e na DM, salva a de outra pessoa,
e confere tipo/arquivo/cache, recusas (formato, sem estar na coleção, sem login, editar) e o histórico."""
import json, sys, time, uuid, hashlib, urllib.request, urllib.error

BASE = sys.argv[1].rstrip("/")
PW = "Senha-Forte-Teste-123!"
fails = []

def call(method, path, body=None, token=None, expect=None):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    req.add_header("X-Vyron-Version", "7.64.0")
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

def raw(path, token=None):
    req = urllib.request.Request(BASE + path)
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=20) as r: return r.status, dict(r.headers), r.read()
    except urllib.error.HTTPError as e: return e.code, dict(e.headers), e.read()

def form(path, parts, token):
    bnd = uuid.uuid4().hex; body = b""
    for name, (fname, ctype, data) in parts.items():
        if fname is None: body += f"--{bnd}\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n".encode() + data + b"\r\n"
        else: body += f"--{bnd}\r\nContent-Disposition: form-data; name=\"{name}\"; filename=\"{fname}\"\r\nContent-Type: {ctype}\r\n\r\n".encode() + data + b"\r\n"
    body += f"--{bnd}--\r\n".encode()
    req = urllib.request.Request(BASE + path, data=body, method="POST")
    req.add_header("Content-Type", "multipart/form-data; boundary=" + bnd); req.add_header("X-Vyron-Version", "7.64.0"); req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=30) as r: return r.status, json.loads(r.read().decode() or "null")
    except urllib.error.HTTPError as e:
        t = e.read().decode()
        try: return e.code, json.loads(t)
        except ValueError: return e.code, t

def check(cond, msg):
    print(("ok   " if cond else "::error::FAIL ") + msg)
    if not cond: fails.append(msg)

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

for _ in range(60):
    try: urllib.request.urlopen(BASE + "/api/config", timeout=3); break
    except urllib.error.HTTPError: break
    except Exception: time.sleep(1)
else: raise SystemExit("::error::o servidor não subiu")

U = {}
for n in ["stka", "stkb"]:
    _, r = call("POST", "/api/auth/register", {"username": n + uuid.uuid4().hex[:6], "password": PW, "acceptTerms": True, "pow": solve_pow()}, expect=200)
    U[n] = {"id": r["userId"], "t": r["token"]}
A, B = U["stka"], U["stkb"]

_, srv = call("POST", "/api/servers", {"name": "Teste Figurinhas"}, token=A["t"], expect=200)
sid = srv["id"]
_, inv = call("POST", f"/api/servers/{sid}/invites", {"expiresInHours": 24, "maxUses": 0}, token=A["t"], expect=200)
call("POST", "/api/invites/join", {"code": inv["code"]}, token=B["t"], expect=200)
_, chans = call("GET", f"/api/servers/{sid}/channels", token=A["t"], expect=200)
cid = next(c for c in chans if c["type"] == "Text")["id"]

# WEBP animado (VP8X com a marca de animação), como as figurinhas do WhatsApp
vp8x = b"VP8X" + (10).to_bytes(4, "little") + bytes([0x12, 0, 0, 0]) + (511).to_bytes(3, "little") + (511).to_bytes(3, "little")
anim = b"ANIM" + (6).to_bytes(4, "little") + bytes(6)
payload = b"WEBP" + vp8x + anim + uuid.uuid4().bytes
webp = b"RIFF" + len(payload).to_bytes(4, "little") + payload
m4a = (24).to_bytes(4, "big") + b"ftypM4A " + bytes(12) + uuid.uuid4().bytes
png = b"\x89PNG\r\n\x1a\n" + (13).to_bytes(4, "big") + b"IHDR" + (256).to_bytes(4, "big") + (256).to_bytes(4, "big") + bytes([8, 6, 0, 0, 0]) + uuid.uuid4().bytes * 4
# v7.66: "bomba" — arquivo pequeno dizendo ter 4000×4000
big_payload = b"WEBP" + b"VP8X" + (10).to_bytes(4, "little") + bytes([0x12, 0, 0, 0]) + (3999).to_bytes(3, "little") + (3999).to_bytes(3, "little") + uuid.uuid4().bytes
big = b"RIFF" + len(big_payload).to_bytes(4, "little") + big_payload

code, st = form("/api/stickers", {"image": ("f.webp", "image/webp", webp), "sound": ("s.m4a", "audio/mp4", m4a), "soundMs": (None, None, b"2500")}, A["t"])
check(code == 200 and isinstance(st, dict) and len(st.get("key", "")) == 32, f"cria figurinha com som ({code} {str(st)[:120]})")
key = st["key"]
check(st.get("animated") is True and st.get("sound") is True and st.get("soundMs") == 2500, "figurinha animada com som de 2,5 s")
code, st2 = form("/api/stickers", {"image": ("f.webp", "image/webp", webp), "sound": ("s.m4a", "audio/mp4", m4a), "soundMs": (None, None, b"2500")}, A["t"])
check(code == 200 and st2["key"] == key, "a mesma figurinha de novo não duplica")
code, sp = form("/api/stickers", {"image": ("p.png", "image/png", png)}, A["t"])
check(code == 200 and sp.get("animated") is False and sp.get("sound") is False, "figurinha PNG parada sem som")
code, _ = form("/api/stickers", {"image": ("b.webp", "image/webp", big)}, A["t"])
check(code == 400, f"imagem maior que 1024×1024 é recusada ({code})")
code, _ = form("/api/stickers", {"image": ("x.webp", "image/webp", b"nao sou imagem" * 10)}, A["t"])
check(code == 400, f"arquivo que não é imagem é recusado ({code})")
code, _ = form("/api/stickers", {"image": ("f.webp", "image/webp", webp), "sound": ("s.txt", "audio/mp4", b"texto qualquer, nao e audio")}, A["t"])
check(code == 400, f"som que não é áudio é recusado ({code})")
code, _ = form("/api/stickers", {"image": ("f.webp", "image/webp", webp), "sound": ("s.m4a", "audio/mp4", m4a), "soundMs": (None, None, b"60000")}, A["t"])
check(code == 400, f"som longo demais é recusado ({code})")
_, mine = call("GET", "/api/stickers", token=A["t"], expect=200)
check([s["key"] for s in mine][:2] == [sp["key"], key], "minhas figurinhas, a mais nova primeiro")

# arquivos: só com login, tipo certo, cache longo
code, h, body = raw(f"/api/stickers/{key}/img", A["t"])
check(code == 200 and body == webp and h.get("Content-Type", "").startswith("image/webp"), f"imagem da figurinha ({code} {h.get('Content-Type')})")
check("immutable" in h.get("Cache-Control", ""), "imagem com cache longo")
code, h, body = raw(f"/api/stickers/{key}/snd", B["t"])
check(code == 200 and body == m4a and h.get("Content-Type", "").startswith("audio/mp4"), f"som da figurinha ({code} {h.get('Content-Type')})")
code, _, _ = raw(f"/api/stickers/{key}/img")
check(code == 401, f"sem login não baixa ({code})")
code, _, _ = raw(f"/api/stickers/{sp['key']}/snd", A["t"])
check(code == 404, "figurinha sem som não tem /snd")

# mandar no canal
code, m = call("POST", f"/api/channels/{cid}/messages", {"content": "", "sticker": key}, token=A["t"])
check(code == 200 and m.get("type") == "Sticker" and (m.get("sticker") or {}).get("key") == key, f"manda figurinha no canal ({code} {str(m)[:160]})")
code, _ = call("POST", f"/api/channels/{cid}/messages", {"content": "", "sticker": key}, token=B["t"])
check(code == 400, f"quem não tem a figurinha não manda ({code})")
code, _ = call("PATCH", f"/api/messages/{m['id']}", {"content": "editada"}, token=A["t"])
check(code == 400, f"figurinha não se edita ({code})")
_, hist = call("GET", f"/api/channels/{cid}/messages", token=B["t"], expect=200)
hm = next((x for x in hist if x["id"] == m["id"]), {})
check((hm.get("sticker") or {}).get("sound") is True, "histórico do canal traz a figurinha com som")

# B salva a figurinha que recebeu e manda na DM
call("POST", f"/api/stickers/{key}/save", token=B["t"], expect=200)
_, dm = call("POST", f"/api/social/dms/with/{A['id']}", token=B["t"], expect=200)
code, d = call("POST", f"/api/social/dms/{dm['id']}/messages", {"content": "", "sticker": key}, token=B["t"])
check(code == 200 and d.get("type") == "Sticker" and (d.get("sticker") or {}).get("key") == key, f"manda figurinha na DM ({code} {str(d)[:160]})")
_, dh = call("GET", f"/api/social/dms/{dm['id']}/messages", token=A["t"], expect=200)
check(any((x.get("sticker") or {}).get("key") == key for x in dh), "histórico da DM traz a figurinha")
code, _ = call("POST", f"/api/social/dms/{dm['id']}/messages", {"content": "", "sticker": "0" * 32}, token=B["t"])
check(code == 400, f"chave que não existe é recusada ({code})")

# tirar da coleção: a mensagem continua mostrando
call("DELETE", f"/api/stickers/{key}", token=B["t"], expect=204)
_, mineB = call("GET", "/api/stickers", token=B["t"], expect=200)
check(all(s["key"] != key for s in mineB), "tirar das minhas figurinhas")
_, dh = call("GET", f"/api/social/dms/{dm['id']}/messages", token=A["t"], expect=200)
check(any((x.get("sticker") or {}).get("key") == key for x in dh), "a mensagem enviada continua com a figurinha")
code, _ = call("POST", f"/api/social/dms/{dm['id']}/messages", {"content": "", "sticker": key}, token=B["t"])
check(code == 400, "depois de tirar, não manda mais")

# v7.66: figurinha que ninguém mais tem e nenhuma mensagem usa some do servidor (arquivo também)
solo = b"\x89PNG\r\n\x1a\n" + (13).to_bytes(4, "big") + b"IHDR" + (64).to_bytes(4, "big") + (64).to_bytes(4, "big") + bytes([8, 6, 0, 0, 0]) + uuid.uuid4().bytes * 2
code, so = form("/api/stickers", {"image": ("s.png", "image/png", solo)}, B["t"])
check(code == 200, f"cria figurinha avulsa ({code})")
call("DELETE", f"/api/stickers/{so['key']}", token=B["t"], expect=204)
code, _, _ = raw(f"/api/stickers/{so['key']}/img", B["t"])
check(code == 404, f"figurinha sem dono e sem mensagem é apagada ({code})")
code, _, _ = raw(f"/api/stickers/{key}/img", B["t"])
check(code == 200, "figurinha usada em mensagem continua disponível")
# v7.70: arquivo de mensagem temporária não fica guardado no aparelho (sem cache); o normal continua com cache
def upload(exp):
    code, r = form(f"/api/channels/{cid}/files", {"file": ("nota.txt", "text/plain", b"conteudo " + uuid.uuid4().bytes.hex().encode()), "expiresInMinutes": (None, None, str(exp).encode())}, A["t"])
    att = (r.get("attachment") or (r.get("attachments") or [{}])[0] or {}) if isinstance(r, dict) else {}
    return code, att.get("id")
c1, tid = upload(60); c2, nid = upload(0)
check(c1 == 200 and tid and c2 == 200 and nid, f"envia arquivo temporário e normal ({c1} {c2})")
_, h1, _ = raw(f"/api/files/{tid}", A["t"]); _, h2, _ = raw(f"/api/files/{nid}", A["t"])
check(h1.get("Cache-Control") == "no-store", f"arquivo temporário: sem cache ({h1.get('Cache-Control')})")
check("max-age" in (h2.get("Cache-Control") or ""), f"arquivo normal: com cache ({h2.get('Cache-Control')})")
# v7.73: foto de visualização única — sem prévia, abre UMA vez para quem recebe, quem enviou não abre, arquivo some na DM
def post_raw(path, token):
    req = urllib.request.Request(BASE + path, data=b"{}", method="POST")
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "7.64.0"); req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=20) as r: return r.status, dict(r.headers), r.read()
    except urllib.error.HTTPError as e: return e.code, dict(e.headers), e.read()
photo = b"\x89PNG\r\n\x1a\n" + (13).to_bytes(4, "big") + b"IHDR" + (32).to_bytes(4, "big") + (32).to_bytes(4, "big") + bytes([8, 6, 0, 0, 0]) + uuid.uuid4().bytes * 4
code, om = form(f"/api/social/dms/{dm['id']}/files", {"file": ("segredo-viagem.png", "image/png", photo), "once": (None, None, b"true")}, A["t"])
oa = (om or {}).get("attachment") or {} if isinstance(om, dict) else {}
check(code == 200 and oa.get("once") is True, f"envia foto de visualização única na DM ({code} {str(om)[:160]})")
check("segredo-viagem" not in (om or {}).get("content", "") and "visualização única" in (om or {}).get("content", ""), "o texto da mensagem não mostra o nome do arquivo")
check(bool((om or {}).get("expiresAt")), "visualização única tem prazo (some sozinha se ninguém abrir)")
oid = oa.get("id")
check(raw(f"/api/files/{oid}/thumb", B["t"])[0] == 403, "sem prévia (miniatura) para quem recebe")
check(raw(f"/api/files/{oid}", B["t"])[0] == 403, "não dá para baixar o arquivo direto")
check(post_raw(f"/api/files/{oid}/listen", A["t"])[0] == 403, "quem enviou não abre de novo")
c1, h1, b1 = post_raw(f"/api/files/{oid}/listen", B["t"])
check(c1 == 200 and b1 == photo and h1.get("Cache-Control") == "no-store", f"quem recebe abre uma vez ({c1} {h1.get('Cache-Control')})")
check(post_raw(f"/api/files/{oid}/listen", B["t"])[0] == 410, "a segunda vez é recusada")
_, dh2 = call("GET", f"/api/social/dms/{dm['id']}/messages", token=A["t"], expect=200)
ox = next((x for x in dh2 if (x.get("attachment") or {}).get("id") == oid), {})
check((ox.get("attachment") or {}).get("gone") is True, "na DM, depois de aberta, o arquivo some do servidor")
code, _ = form(f"/api/social/dms/{dm['id']}/files", {"file": ("nota.txt", "text/plain", b"oi"), "once": (None, None, b"true")}, A["t"])
check(code == 400, f"visualização única só para foto/vídeo ({code})")
_, ver = call("GET", "/api/version", expect=200)
check(isinstance(ver, dict) and str(ver.get("web", "")).isdigit(), f"/api/version ({ver})")

if fails: raise SystemExit(f"::error::{len(fails)} falha(s) nas figurinhas")
print("figurinhas: tudo certo")
