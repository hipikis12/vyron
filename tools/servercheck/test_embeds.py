#!/usr/bin/env python3
"""v7.01 — Prévia de links (como no Discord) e as consultas otimizadas, testadas no servidor de verdade (SQLite).
Uso: python3 test_embeds.py http://127.0.0.1:5199 5301
O servidor precisa rodar com LinkPreview__AllowLoopbackPort=5301 (libera SÓ 127.0.0.1:5301, onde este teste sobe as páginas).
Confere: título/descrição/site/cor/imagem, redirecionamento, imagem direta, acentos em iso-8859-1, imagem regravada em WebP
com assinatura, e que nada da rede interna é buscado (outra porta local, localhost, 10.x, 169.254.169.254, [::1], file:)."""
import hashlib, json, struct, sys, threading, time, urllib.error, urllib.parse, urllib.request, zlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

BASE = sys.argv[1].rstrip("/")
PORT = int(sys.argv[2]) if len(sys.argv) > 2 else 5301
PW = "Senha-Forte-Teste-123!"
fails = []
hits = {}

def check(cond, msg):
    print(("ok   " if cond else "::error::FAIL ") + msg)
    if not cond: fails.append(msg)

def png(w, h, rgb):
    raw = b"".join(b"\x00" + bytes(rgb) * w for _ in range(h))
    def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")

IMG = png(1200, 630, (200, 30, 40))
PAGE = f"""<!doctype html><html><head><meta charset="utf-8">
<title>Título da aba</title>
<!-- <meta property="og:title" content="comentário não vale"> -->
<meta property="og:site_name" content="Site de Teste">
<meta property="og:title" content="Notícia &amp; novidades do VYRON">
<meta name="description" content="descrição comum">
<meta property="og:description" content="Uma descrição   com  espaços
e quebra de linha.">
<meta name="theme-color" content="#E5222E">
<meta name="twitter:card" content="summary_large_image">
<meta property="og:image" content="/img.png">
</head><body>{'x' * 5000}</body></html>""".encode()
LATIN = '<html><head><meta property="og:title" content="Ação e coração"></head></html>'.encode("iso-8859-1")
SMALL = b'<html><head><meta property="og:title" content="Pequena"><meta property="og:image" content="http://127.0.0.1:5199/favicon.ico"></head></html>'

class H(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def send(self, code, ctype, body, extra=None):
        self.send_response(code); self.send_header("Content-Type", ctype); self.send_header("Content-Length", str(len(body)))
        for k, v in (extra or {}).items(): self.send_header(k, v)
        self.end_headers(); self.wfile.write(body)
    def do_GET(self):
        hits[self.path] = hits.get(self.path, 0) + 1
        p = self.path
        if p == "/page": return self.send(200, "text/html; charset=utf-8", PAGE)
        if p == "/img.png": return self.send(200, "image/png", IMG)
        if p == "/pic.png": return self.send(200, "image/png", png(300, 200, (20, 160, 90)))
        if p == "/redir": return self.send(302, "text/plain", b"", {"Location": "/page"})
        if p == "/redir-int": return self.send(302, "text/plain", b"", {"Location": BASE + "/api/config"})
        if p == "/latin": return self.send(200, "text/html; charset=iso-8859-1", LATIN)
        if p == "/small": return self.send(200, "text/html", SMALL)
        if p == "/empty": return self.send(200, "text/html", b"<html><head></head><body>nada</body></html>")
        if p == "/svg": return self.send(200, "image/svg+xml", b'<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>')
        self.send(404, "text/plain", b"nao")

srv = ThreadingHTTPServer(("127.0.0.1", PORT), H)
threading.Thread(target=srv.serve_forever, daemon=True).start()
L = f"http://127.0.0.1:{PORT}"

def call(method, path, body=None, token=None, raw=False):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "7.01.0")
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=30) as r: code, b, ct = r.status, r.read(), r.headers.get("Content-Type", "")
    except urllib.error.HTTPError as e: code, b, ct = e.code, e.read(), e.headers.get("Content-Type", "")
    if raw: return code, b, ct
    try: return code, json.loads(b) if b else None
    except ValueError: return code, b.decode(errors="replace")

def solve_pow():
    _, c = call("GET", "/api/auth/challenge")
    if not c.get("bits"): return None
    ch, bits, n = c["challenge"], c["bits"], 0
    while True:
        h = hashlib.sha256((ch + ":" + str(n)).encode()).digest(); z = 0
        for byte in h:
            if byte == 0: z += 8; continue
            z += 8 - byte.bit_length(); break
        if z >= bits: return ch + ":" + str(n)
        n += 1

for _ in range(60):
    try: urllib.request.urlopen(BASE + "/api/config", timeout=3); break
    except urllib.error.HTTPError: break   # respondeu (mesmo 401): está no ar
    except Exception: time.sleep(1)
else: raise SystemExit("::error::o servidor não subiu")

def reg(name):
    code, r = call("POST", "/api/auth/register", {"username": name, "password": PW, "acceptTerms": True, "pow": solve_pow()})
    if code != 200: raise SystemExit(f"::error::cadastro {name} → {code}: {r}")
    return r["token"]
A = reg("lpana"); B = reg("lpbia")

def emb(url, tok=A):
    return call("GET", "/api/embeds?url=" + urllib.parse.quote(url, safe=""), token=tok)

# sem login → 401
code, _ = emb(L + "/page", tok=None)
check(code == 401, f"sem login: 401 (veio {code})")

code, p = emb(L + "/page")
check(code == 200 and isinstance(p, dict), f"página com Open Graph: 200 (veio {code} {p})")
if isinstance(p, dict):
    check(p.get("kind") == "link", "tipo link")
    check(p.get("title") == "Notícia & novidades do VYRON", f"título do og:title, entidades decodificadas, comentário ignorado ({p.get('title')!r})")
    check(p.get("description") == "Uma descrição com espaços e quebra de linha.", f"descrição limpa ({p.get('description')!r})")
    check(p.get("site") == "Site de Teste", "nome do site")
    check(p.get("color") == "#e5222e", f"cor do theme-color ({p.get('color')})")
    check(p.get("large") is True, "summary_large_image → imagem grande")
    im = p.get("image") or {}
    check(im.get("w") == 800 and im.get("h") == 420, f"imagem reduzida para até 800 px mantendo a proporção ({im.get('w')}x{im.get('h')})")
    src = im.get("src", "")
    check(src.startswith("/api/embeds/img?u="), f"imagem pelo servidor ({src[:60]})")
    code, body, ct = call("GET", src, token=B, raw=True)
    check(code == 200 and ct.startswith("image/webp") and body[:4] == b"RIFF" and body[8:12] == b"WEBP", f"imagem regravada em WebP ({code} {ct} {body[:12]!r})")
    code, _, _ = call("GET", src[:-4] + "0000", token=B, raw=True)
    check(code == 404, f"assinatura errada → 404 (veio {code})")
    other = "/api/embeds/img?u=" + urllib.parse.quote(L + "/pic.png", safe="") + "&s=" + src.rsplit("&s=", 1)[1]
    code, _, _ = call("GET", other, token=B, raw=True)
    check(code == 404, f"assinatura de outra imagem não serve para buscar outra URL (veio {code})")
    code, _, _ = call("GET", src, raw=True)
    check(code == 401, f"imagem sem login → 401 (veio {code})")

before = hits.get("/page", 0)
emb(L + "/page"); emb(L + "/page#parte")
check(hits.get("/page", 0) == before, "segundo pedido (e com #) vem do cache, sem buscar a página de novo")

code, p = emb(L + "/redir")
check(code == 200 and isinstance(p, dict) and p.get("title", "").startswith("Notícia"), f"segue redirecionamento ({code})")

code, p = emb(L + "/pic.png")
check(code == 200 and isinstance(p, dict) and p.get("kind") == "image" and (p.get("image") or {}).get("w") == 300, f"link direto de imagem ({code} {p})")

code, p = emb(L + "/latin")
check(code == 200 and isinstance(p, dict) and p.get("title") == "Ação e coração", f"página em iso-8859-1 ({p})")

code, p = emb(L + "/small")
check(code == 200 and isinstance(p, dict) and p.get("image") is None, f"imagem da página apontando para a rede interna não é buscada ({p})")

code, _ = emb(L + "/empty")
check(code == 204, f"página sem título nem imagem → sem prévia (veio {code})")
code, _ = emb(L + "/svg")
check(code == 204, f"SVG nunca vira imagem da prévia (veio {code})")

# anti-SSRF: nada da rede interna
cfg_hits_before = 0
for bad in [BASE + "/api/config", L.replace("127.0.0.1", "localhost") + "/page", f"http://[::1]:{PORT}/page", "http://10.0.0.1/", "http://169.254.169.254/latest/meta-data/",
            "http://192.168.0.1/", "http://0.0.0.0/", "http://2130706433/", "http://[::ffff:127.0.0.1]/", "http://[64:ff9b::a00:1]/", "file:///etc/passwd", "ftp://example.com/x",
            "http://user:senha@example.com/", "http://intranet/", L + "/redir-int"]:
    code, _ = emb(bad)
    check(code == 204, f"recusado: {bad} (veio {code})")

# mensagem com link: envio, histórico, não lidas e servidores continuam certos (consultas otimizadas)
code, s = call("POST", "/api/servers", {"name": "Prévias"}, token=A)
check(code == 200, f"criar servidor ({code})")
sid = s["id"]
code, chans = call("GET", f"/api/servers/{sid}/channels", token=A)
text_ch = [c for c in chans if c["type"] == "Text"][0]["id"]
code, inv = call("POST", f"/api/servers/{sid}/invites", {"expiresInHours": 24, "maxUses": 0}, token=A)
code, _ = call("POST", "/api/invites/join", {"code": inv["code"]}, token=B)
check(code == 200, f"bia entra no servidor ({code})")
call("GET", "/api/unread", token=B)   # canal nunca aberto começa como lido
code, m = call("POST", f"/api/channels/{text_ch}/messages", {"content": "olha isso " + L + "/page e @lpbia", "type": "Text"}, token=A)
check(code == 200 and m.get("username") == "lpana", f"enviar mensagem com link ({code})")
code, hist = call("GET", f"/api/channels/{text_ch}/messages", token=B)
check(code == 200 and any(x.get("id") == m.get("id") and x.get("username") == "lpana" for x in hist), "histórico com o autor certo")
# v7.40: as menções são gravadas logo depois da resposta do envio (em segundo plano) — espera até 3 s
for _ in range(15):
    code, un = call("GET", "/api/unread", token=B)
    row = [u for u in un if u.get("channelId") == text_ch] if isinstance(un, list) else []
    if row and row[0].get("mentions") == 1: break
    time.sleep(0.2)
check(code == 200 and len(row) == 1 and row[0].get("mentions") == 1, f"não lidas: 1 canal com 1 menção ({un})")
# v7.74: o número de mensagens não lidas (para o ícone do servidor no app)
call("POST", f"/api/channels/{text_ch}/messages", {"content": "mais uma", "type": "Text"}, token=A)
code, un = call("GET", "/api/unread", token=B)
row = [u for u in un if u.get("channelId") == text_ch] if isinstance(un, list) else []
check(code == 200 and row and row[0].get("count") == 2, f"não lidas: conta 2 mensagens ({un})")
code, sv = call("GET", "/api/servers", token=B)
check(code == 200 and any(x.get("id") == sid for x in sv), "lista de servidores")

# v7.75: @all — só quem tem "Gerenciar mensagens" (dono) marca todos; membro comum é recusado; conta como menção
code, r = call("POST", f"/api/channels/{text_ch}/messages", {"content": "@all oi gente", "type": "Text"}, token=B)
check(code == 403 and "@all" in json.dumps(r, ensure_ascii=False), f"@all de membro comum é recusado ({code} {r})")
code, _ = call("POST", "/api/auth/register", {"username": "all", "password": PW, "acceptTerms": True, "pow": solve_pow()})
check(code == 400, f"nome de usuário 'all' é reservado ({code})")
code, m2 = call("POST", f"/api/channels/{text_ch}/messages", {"content": "aviso para @all.", "type": "Text"}, token=A)
check(code == 200, f"@all do dono é aceito ({code})")
for _ in range(15):
    code, un = call("GET", "/api/unread", token=B)
    row = [u for u in un if u.get("channelId") == text_ch] if isinstance(un, list) else []
    if row and row[0].get("mentions", 0) >= 2: break
    time.sleep(0.2)
check(row and row[0].get("mentions", 0) >= 2, f"@all conta como menção para quem está no canal ({un})")

# v7.77: login com Google sem configuração → botão escondido e início recusado
code, g = call("GET", "/api/auth/google/enabled")
check(code == 200 and isinstance(g, dict) and g.get("enabled") is False, f"login com Google desligado sem Client ID ({code} {g})")
code, _ = call("POST", "/api/auth/google/start", {"remember": True})
check(code == 404, f"início do login com Google recusado sem configuração ({code})")
class _NoRedir(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k): return None
try:
    rr = urllib.request.build_opener(_NoRedir).open(urllib.request.Request(BASE + "/api/auth/google/callback?code=x&state=y"), timeout=15); code, loc = rr.status, rr.headers.get("Location", "")
except urllib.error.HTTPError as e: code, loc = e.code, e.headers.get("Location", "")
check(code in (302, 303) and loc.startswith("/app/#google="), f"volta do Google sem fluxo válido só redireciona para a página ({code} {loc})")

# v7.78: app do Windows — código inválido ou sem o verificador não vira sessão
code, _ = call("POST", "/api/auth/google/app-token", {"code": "x" * 43, "verifier": "y" * 43})
check(code == 400, f"código do app do Windows inválido é recusado ({code})")
code, _ = call("GET", "/api/auth/google/app-pending?code=" + "z" * 43)
check(code == 404, f"cadastro do app sem código válido → 404 ({code})")

srv.shutdown()
if fails: raise SystemExit(f"::error::{len(fails)} falha(s) na prévia de links")
print("prévia de links: tudo certo")
