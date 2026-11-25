#!/usr/bin/env python3
"""v7.66 — Figurinhas na versão web DE VERDADE contra o servidor de verdade (duas pessoas, dois navegadores).
Uso: python3 test_stickers_web.py http://127.0.0.1:5199
Confere: a figurinha chega AO VIVO para quem recebe (sem sair e voltar), aparece com o nome de QUEM MANDOU (nas duas telas),
a imagem carrega, tocar toca o som, e o mesmo no canal. Mostra no log o que cada tela desenhou (para achar o problema)."""
import json, sys, time, uuid, hashlib, urllib.request, urllib.error
from playwright.sync_api import sync_playwright

BASE = sys.argv[1].rstrip("/")
PW = "Senha-Forte-Teste-123!"
fails = []

def call(method, path, body=None, token=None, expect=None):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "7.66.0")
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=20) as r: code, txt = r.status, r.read().decode()
    except urllib.error.HTTPError as e: code, txt = e.code, e.read().decode()
    if expect is not None and code != expect: raise SystemExit(f"::error::{method} {path} → {code}: {txt[:300]}")
    try: return code, json.loads(txt) if txt else None
    except ValueError: return code, txt

def form(path, parts, token):
    bnd = uuid.uuid4().hex; body = b""
    for name, (fname, ctype, data) in parts.items():
        if fname is None: body += f"--{bnd}\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n".encode() + data + b"\r\n"
        else: body += f"--{bnd}\r\nContent-Disposition: form-data; name=\"{name}\"; filename=\"{fname}\"\r\nContent-Type: {ctype}\r\n\r\n".encode() + data + b"\r\n"
    body += f"--{bnd}--\r\n".encode()
    req = urllib.request.Request(BASE + path, data=body, method="POST")
    req.add_header("Content-Type", "multipart/form-data; boundary=" + bnd); req.add_header("X-Vyron-Version", "7.66.0"); req.add_header("Authorization", "Bearer " + token)
    with urllib.request.urlopen(req, timeout=30) as r: return json.loads(r.read().decode())

def check(cond, msg):
    print(("ok   " if cond else "::error::FAIL ") + msg, flush=True)
    if not cond: fails.append(msg)

def solve_pow():
    _, c = call("GET", "/api/auth/challenge", expect=200)
    if not c.get("bits"): return None
    ch, bits, n = c["challenge"], c["bits"], 0
    while True:
        h = hashlib.sha256((ch + ":" + str(n)).encode()).digest(); z = 0
        for byte in h:
            if byte == 0: z += 8; continue
            z += 8 - byte.bit_length(); break
        if z >= bits: return ch + ":" + str(n)
        n += 1

U = {}
for n, disp in [("wa", "Ana Remetente"), ("wb", "Bruno Destino")]:
    uname = n + uuid.uuid4().hex[:6]
    _, r = call("POST", "/api/auth/register", {"username": uname, "password": PW, "acceptTerms": True, "pow": solve_pow()}, expect=200)
    U[n] = {"id": r["userId"], "t": r["token"], "u": uname, "name": disp}
    call("PUT", "/api/social/me", {"displayName": disp, "bio": "", "avatarUrl": "", "status": "Online"}, token=r["token"], expect=200)
A, B = U["wa"], U["wb"]
_, dm = call("POST", f"/api/social/dms/with/{B['id']}", token=A["t"], expect=200)
_, srv = call("POST", "/api/servers", {"name": "Figurinhas Web"}, token=A["t"], expect=200)
_, inv = call("POST", f"/api/servers/{srv['id']}/invites", {"expiresInHours": 24, "maxUses": 0}, token=A["t"], expect=200)
call("POST", "/api/invites/join", {"code": inv["code"]}, token=B["t"], expect=200)
_, chans = call("GET", f"/api/servers/{srv['id']}/channels", token=A["t"], expect=200)
cid = next(c for c in chans if c["type"] == "Text")["id"]

# figurinha de verdade: PNG 64×64 (o navegador desenha) + som WAV curto (o navegador toca)
import struct, zlib
def png64():
    raw = b"".join(b"\x00" + bytes([200, 40 + y * 3, 120, 255]) * 64 for y in range(64))
    ch = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    return b"\x89PNG\r\n\x1a\n" + ch(b"IHDR", struct.pack(">IIBBBBB", 64, 64, 8, 6, 0, 0, 0)) + ch(b"IDAT", zlib.compress(raw)) + ch(b"IEND", b"")
def wav(ms=800):
    n = 8000 * ms // 1000; data = bytes((128 + (40 if (i // 10) % 2 else -40)) & 255 for i in range(n))
    return b"RIFF" + struct.pack("<I", 36 + n) + b"WAVEfmt " + struct.pack("<IHHIIHH", 16, 1, 1, 8000, 8000, 1, 8) + b"data" + struct.pack("<I", n) + data
st = form("/api/stickers", {"image": ("f.png", "image/png", png64()), "sound": ("s.wav", "audio/wav", wav()), "soundMs": (None, None, b"800")}, A["t"])
key = st["key"]

def login_page(b, who):
    ctx = b.new_context(viewport={"width": 1200, "height": 850})
    ctx.add_init_script("try { localStorage.setItem('vyron.consent', JSON.stringify({v:1,c:'all'})); } catch (e) {}")
    pg = ctx.new_page(); errs = []
    pg.on("pageerror", lambda e: errs.append(str(e)))
    pg.on("console", lambda m: print(f"[{who['u'][:3]} console {m.type}] {m.text[:300]}") if m.type in ("error", "warning") else None)
    pg.on("requestfailed", lambda r: print(f"[{who['u'][:3]} falhou] {r.url[:120]} {r.failure}"))
    pg.goto(BASE + "/app/")
    r = pg.evaluate("""async ([u, p]) => { const r = await fetch('/api/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Vyron-Version': '7.66.0-web' }, body: JSON.stringify({ username: u, password: p, remember: true }) }); return [r.status, await r.text()]; }""", [who["u"], PW])
    if r[0] != 200: raise SystemExit(f"::error::login web de {who['u']}: {r}")
    j = json.loads(r[1])
    pg.evaluate("s => localStorage.setItem('vyron.session', JSON.stringify(s))", {"cookie": True, "userId": j.get("userId", who["id"]), "username": who["u"], "remember": True})
    pg.goto("about:blank")   # a próxima abertura carrega a página de novo (só trocar o # não recarrega)
    return ctx, pg, errs

def drawn(pg):
    return pg.evaluate("""() => [...document.querySelectorAll('#msgs .msg')].slice(-4).map(m => ({ id: m.dataset.id,
        name: (m.querySelector('.name') || {}).textContent || '', stk: !!m.querySelector('.stk img'), body: (m.querySelector('.body') || {}).textContent || '',
        imgOk: !!(m.querySelector('.stk img') && m.querySelector('.stk img').naturalWidth > 0) }))""")

with sync_playwright() as p:
    b = p.chromium.launch()
    ca, pa, ea = login_page(b, A)
    cb, pb, eb = login_page(b, B)
    # 1) conversa direta: os dois com a conversa aberta; A manda pela tela (🏷️ → figurinha)
    pa.goto(BASE + f"/app/#/dm/{dm['id']}"); pb.goto(BASE + f"/app/#/dm/{dm['id']}")
    def wait_or_dump(pg, sel, who):
        try: pg.wait_for_selector(sel, timeout=20000)
        except Exception:
            print(f"::error::{who}: não apareceu {sel} — endereço {pg.url}")
            print("tela:", pg.evaluate("() => document.body.innerText.slice(0, 800)"))
            print("html:", pg.evaluate("() => document.documentElement.outerHTML.length"), pg.evaluate("() => [...document.scripts].map(s => s.src.split('/').pop()).join(',')"))
            print("composer:", pg.evaluate("() => (document.getElementById('composer') || {}).innerHTML || '(sem #composer)'")[:600])
            raise
    wait_or_dump(pa, "#composer [data-act=sticker]", "quem manda"); wait_or_dump(pb, "#composer", "quem recebe")
    pa.wait_for_timeout(1500)
    pa.click("#composer [data-act=sticker]")
    pa.wait_for_selector(".stk-pick .stk-cell", timeout=8000)
    pa.click(f".stk-pick .stk-cell[data-k='{key}']")
    try: pb.wait_for_selector("#msgs .stk img", timeout=8000); live = True
    except Exception: live = False
    pb.wait_for_timeout(800); pa.wait_for_timeout(800)
    da, db_ = drawn(pa), drawn(pb)
    print("tela de quem mandou:", da); print("tela de quem recebeu:", db_)
    check(live, "DM: a figurinha chega AO VIVO para quem recebe (sem sair e voltar)")
    lb = [m for m in db_ if m["stk"]]; la = [m for m in da if m["stk"]]
    check(bool(la), "DM: aparece para quem mandou")
    check(bool(lb) and lb[-1]["imgOk"], "DM: a imagem da figurinha carrega para quem recebeu")
    # nome: a mensagem com cabeçalho mais próxima acima da figurinha é de quem mandou
    name_b = pb.evaluate("""() => { const s = [...document.querySelectorAll('#msgs .msg')].reverse().find(m => m.querySelector('.stk')); let m = s; while (m && !m.querySelector('.name')) m = m.previousElementSibling; return m ? m.querySelector('.name').textContent : ''; }""")
    name_a = pa.evaluate("""() => { const s = [...document.querySelectorAll('#msgs .msg')].reverse().find(m => m.querySelector('.stk')); let m = s; while (m && !m.querySelector('.name')) m = m.previousElementSibling; return m ? m.querySelector('.name').textContent : ''; }""")
    check(name_b == A["name"], f"DM: quem recebeu vê o nome de quem mandou ({name_b!r})")
    check(name_a == A["name"], f"DM: quem mandou vê o próprio nome ({name_a!r})")
    dmname = pb.evaluate("() => (document.querySelector('.main-head .t') || document.querySelector('.main-head') || {}).textContent || ''")
    check(A["name"] in dmname and B["name"] not in dmname, f"DM: o título da conversa de quem recebeu continua com o nome da outra pessoa ({dmname.strip()[:60]!r})")
    # som: tocar na figurinha
    pb.click("#msgs .stk[data-snd]")
    pb.wait_for_timeout(300)
    playing = pb.evaluate("!!document.querySelector('#msgs .stk.playing')")
    check(playing, "DM: tocar na figurinha toca o som")
    # 2) canal: B manda pela API (salvou antes), A vê ao vivo
    call("POST", f"/api/stickers/{key}/save", token=B["t"], expect=200)
    pa.goto(BASE + f"/app/#/s/{srv['id']}/{cid}"); pa.wait_for_selector("#composer", timeout=20000); pa.wait_for_timeout(1500)
    call("POST", f"/api/channels/{cid}/messages", {"content": "", "sticker": key}, token=B["t"], expect=200)
    try: pa.wait_for_selector("#msgs .stk img", timeout=8000); live2 = True
    except Exception: live2 = False
    check(live2, "canal: a figurinha chega ao vivo")
    print("canal (tela de A):", drawn(pa))
    pa.screenshot(path="stk-a.png"); pb.screenshot(path="stk-b.png")
    check(not ea and not eb, "sem erros de JavaScript: " + " | ".join((ea + eb)[:3]))
    b.close()

if fails: raise SystemExit(f"::error::{len(fails)} falha(s) nas figurinhas (web)")
print("figurinhas na web: tudo certo")
