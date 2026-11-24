#!/usr/bin/env python3
"""v6.78 — Encontrar pessoas e pedir amizade, testado no servidor de verdade (SQLite).
Uso: python3 test_friends.py http://127.0.0.1:5199
Cria contas de teste, um servidor e amizades, e confere a busca, as sugestões, a privacidade e o aceite automático."""
import json, sys, time, urllib.request, urllib.error

BASE = sys.argv[1].rstrip("/")
PW = "Senha-Forte-Teste-123!"
fails = []

def call(method, path, body=None, token=None, expect=None):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    req.add_header("X-Vyron-Version", "6.78.0")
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

for _ in range(60):
    try:
        urllib.request.urlopen(BASE + "/api/config", timeout=3); break
    except urllib.error.HTTPError as e:
        print(f"::error::/api/config respondeu {e.code}: {e.read().decode()[:200]}"); break
    except Exception: time.sleep(1)
else: raise SystemExit("::error::o servidor não subiu")

U = {}
for n in ["alice", "bob", "carol", "dave", "eve", "frank"]:
    _, r = call("POST", "/api/auth/register", {"username": "t" + n, "password": PW, "acceptTerms": True, "pow": solve_pow()}, expect=200)
    U[n] = {"id": r["userId"], "t": r["token"]}
T = lambda n: U[n]["t"]

# v6.98: cadastro sem o desafio, com desafio reaproveitado, número errado ou campo-isca preenchido → recusado
code, _ = call("POST", "/api/auth/register", {"username": "tbot1", "password": PW, "acceptTerms": True})
check(code == 400, f"cadastro sem o desafio anti-robô é recusado ({code})")
p1 = solve_pow()
code, _ = call("POST", "/api/auth/register", {"username": "tbot2", "password": PW, "acceptTerms": True, "pow": p1, "website": "http://spam"})
check(code == 400, f"campo-isca preenchido é recusado ({code})")
ch = p1.rsplit(":", 1)[0]
bad = next(ch + ":" + str(n) for n in range(10**6) if hashlib.sha256((ch + ":" + str(n)).encode()).digest()[0] != 0)
code, _ = call("POST", "/api/auth/register", {"username": "tbot3", "password": PW, "acceptTerms": True, "pow": bad})
check(code == 400, f"número que não resolve o desafio é recusado ({code})")
code, r = call("POST", "/api/auth/register", {"username": "tbot4", "password": PW, "acceptTerms": True, "pow": p1})
check(code == 200, f"desafio certo cria a conta ({code} {r})")
code, _ = call("POST", "/api/auth/register", {"username": "tbot5", "password": PW, "acceptTerms": True, "pow": p1})
check(code == 400, f"o mesmo desafio não vale duas vezes ({code})")


def search(who, q):
    _, r = call("GET", "/api/social/users/search?q=" + urllib.request.quote(q), token=T(who), expect=200)
    return r
def find(lst, n): return next((x for x in lst if x["id"] == U[n]["id"]), None)

# alice cria um servidor; bob e carol entram
_, srv = call("POST", "/api/servers", {"name": "Teste Amigos"}, token=T("alice"), expect=200)
sid = srv["id"]
_, inv = call("POST", f"/api/servers/{sid}/invites", {"expiresInHours": 24, "maxUses": 0}, token=T("alice"), expect=200)
for n in ["bob", "carol"]: call("POST", "/api/invites/join", {"code": inv["code"]}, token=T(n), expect=200)

# nomes de exibição
call("PUT", "/api/social/me", {"displayName": "Roberto Silva", "bio": "", "avatarUrl": "", "status": "Online"}, token=T("bob"), expect=200)
call("PUT", "/api/social/me", {"displayName": "Roberto Estranho", "bio": "", "avatarUrl": "", "status": "Online"}, token=T("eve"), expect=200)

# dave amigo de alice e de carol (aceite automático: o segundo pedido vira amizade)
_, r = call("POST", "/api/social/friends/request", {"userId": U["alice"]["id"]}, token=T("dave"), expect=200)
check(r.get("status") == "Pending", "pedido novo fica pendente")
_, r = call("POST", "/api/social/friends/request", {"userId": U["dave"]["id"]}, token=T("alice"), expect=200)
check(r.get("status") == "Accepted", "pedir quem já tinha pedido para você vira amizade na hora")
call("POST", "/api/social/friends/request", {"userId": U["dave"]["id"]}, token=T("carol"), expect=200)
_, pend = call("GET", "/api/social/friends/pending", token=T("dave"), expect=200)
rid = next(p["id"] for p in pend if p["userId"] == U["carol"]["id"])
call("POST", f"/api/social/friends/{rid}/action", {"action": "accept"}, token=T("dave"), expect=200)
code, _ = call("POST", "/api/social/friends/request", {"userId": U["dave"]["id"]}, token=T("alice"))
check(code == 409, "pedir quem já é amigo dá 409")

# busca: sem diferenciar maiúsculas, com @, melhor primeiro
r = search("alice", "@TBOB")
check(len(r) >= 1 and r[0]["id"] == U["bob"]["id"], "busca com @ e maiúsculas acha o usuário exato primeiro")
b = find(r, "bob")
check(b and b["relationship"] == "None" and b["canRequest"] and b["mutualServers"] == 1, "resultado mostra relação, servidor em comum e que dá para pedir")
check(b and b["status"] == "Offline", "status de quem não é amigo não aparece")
r = search("alice", "roberto")
check(find(r, "bob") is not None, "acha pelo nome de exibição quem tem servidor em comum")
check(find(r, "eve") is None, "pelo nome de exibição NÃO acha estranhos")
r = search("alice", "TEVE")
check(find(r, "eve") is not None, "estranho aparece pelo nome de usuário")
r = search("alice", "tdave")
d = find(r, "dave")
check(d and d["relationship"] == "Friend", "amigo aparece como amigo")
r = search("alice", "t")
check(r == [], "menos de 2 letras não busca")
# resposta antiga continua tendo os campos que os apps antigos usam
check(all(k in b for k in ["id", "username", "displayName", "status", "avatarUrl"]), "campos antigos continuam na resposta")

# bloqueio: quem bloqueou você some da busca
call("POST", "/api/social/blocks", {"userId": U["alice"]["id"]}, token=T("frank"), expect=200)
check(find(search("alice", "tfrank"), "frank") is None, "quem bloqueou você não aparece")
check(find(search("frank", "talice"), "alice") is None, "quem você bloqueou não aparece")

# sugestões: carol (servidor + amigo em comum) antes de bob (só servidor); dave (amigo) não aparece
_, sug = call("GET", "/api/social/users/suggestions", token=T("alice"), expect=200)
ids = [x["id"] for x in sug]
check(U["carol"]["id"] in ids and U["bob"]["id"] in ids, "sugestões trazem gente dos servidores")
check(ids.index(U["carol"]["id"]) < ids.index(U["bob"]["id"]), "quem tem amigo em comum vem antes")
c = find(sug, "carol")
check(c and c["mutualFriends"] == 1 and c["mutualServers"] == 1, "sugestão mostra amigos e servidores em comum")
check(U["dave"]["id"] not in ids and U["eve"]["id"] not in ids, "amigos e estranhos não são sugeridos")

# privacidade
_, p = call("GET", "/api/social/me/privacy", token=T("eve"), expect=200)
check(p["friendRequests"] == "all", "padrão: todo mundo pode pedir")
call("PUT", "/api/social/me/privacy", {"friendRequests": "none"}, token=T("eve"), expect=200)
e = find(search("alice", "teve"), "eve")
check(e and e["canRequest"] is False and e["reason"], "quem não aceita pedidos aparece com o motivo")
code, _ = call("POST", "/api/social/friends/request", {"userId": U["eve"]["id"]}, token=T("alice"))
check(code == 403, "pedido para quem não aceita dá 403")
code, _ = call("PUT", "/api/social/me/privacy", {"friendRequests": "qualquer"}, token=T("eve"))
check(code == 400, "valor inválido de privacidade dá 400")
call("PUT", "/api/social/me/privacy", {"friendRequests": "mutual"}, token=T("bob"), expect=200)
call("PUT", "/api/social/me/privacy", {"friendRequests": "all"}, token=T("eve"), expect=200)
code, _ = call("POST", "/api/social/friends/request", {"userId": U["bob"]["id"]}, token=T("eve"))
check(code == 403, "'só quem tem algo em comum': estranho não consegue pedir")
code, r = call("POST", "/api/social/friends/request", {"userId": U["bob"]["id"]}, token=T("alice"))
check(code == 200 and r.get("status") == "Pending", "'só quem tem algo em comum': quem divide servidor consegue")
b = find(search("alice", "tbob"), "bob")
check(b and b["relationship"] == "Outgoing", "depois de pedir aparece 'pedido enviado'")
a = find(search("bob", "talice"), "alice")
check(a and a["relationship"] == "Incoming" and a["requestId"], "quem recebeu vê 'aceitar' com o número do pedido")
code, _ = call("POST", "/api/social/friends/request", {"userId": U["bob"]["id"]}, token=T("alice"))
check(code == 409, "pedir de novo enquanto pendente dá 409")
code, r = call("POST", "/api/social/friends/request", {"userId": U["alice"]["id"]}, token=T("bob"))
check(code == 200 and r.get("status") == "Accepted", "bob pede de volta → amizade feita")
_, sug = call("GET", "/api/social/users/suggestions", token=T("alice"), expect=200)
check(U["bob"]["id"] not in [x["id"] for x in sug], "novo amigo sai das sugestões")

# v6.95: CSP — cabeçalhos das páginas e os avisos do navegador indo para os relatórios do painel (origem "csp")
try:   # aqui o servidor roda sem a pasta wwwroot (404) — os cabeçalhos das páginas vêm do mesmo jeito
    with urllib.request.urlopen(BASE + "/app/", timeout=10) as r: hdr = r.headers
except urllib.error.HTTPError as e: hdr = e.headers
csp, ro = hdr.get("Content-Security-Policy") or "", hdr.get("Content-Security-Policy-Report-Only") or ""
check("report-uri /api/diagnostics/csp" in csp and "script-src 'self' 'wasm-unsafe-eval';" in csp and "'unsafe-eval'" not in csp.replace("'wasm-unsafe-eval'", ""), "CSP da página manda os bloqueios para /api/diagnostics/csp")
# v7.40: sem o Tencent ligado, nada de blob: e a regra sem <style> embutido vale de verdade (não fica mais só avisando)
check("blob:" not in csp.split("script-src", 1)[1].split(";", 1)[0] and "style-src-elem 'self'" in csp and not ro, "CSP do app sem blob: nos scripts e sem <style> embutido (style-src-elem 'self')")
try:
    with urllib.request.urlopen(BASE + "/termos/", timeout=10) as r: hs = r.headers   # (sem wwwroot, "/" redireciona para /app/)
except urllib.error.HTTPError as e: hs = e.headers
cs = hs.get("Content-Security-Policy") or ""
check("style-src 'self';" in cs and "unsafe-inline" not in cs and "wasm" not in cs and "blob:" not in cs, "CSP do site (termos) sem nada embutido: " + cs[:120])
try:
    with urllib.request.urlopen(BASE + "/admin/admin.js", timeout=10) as r: adm = r.status
except urllib.error.HTTPError as e: adm = e.code
check(adm == 404, f"código do painel (/admin/admin.js) sem login = 404 ({adm})")
def post_raw(ctype, body):
    req = urllib.request.Request(BASE + "/api/diagnostics/csp", data=body.encode(), method="POST")
    req.add_header("Content-Type", ctype)
    try:
        with urllib.request.urlopen(req, timeout=10) as r: return r.status
    except urllib.error.HTTPError as e: return e.code
old_fmt = json.dumps({"csp-report": {"document-uri": BASE + "/app/?segredo=1#/s/5", "violated-directive": "style-src-elem", "effective-directive": "style-src-elem",
                                      "blocked-uri": "inline", "source-file": BASE + "/vendor/trtc.js?x=1", "line-number": 12, "disposition": "report"}})
new_fmt = json.dumps([{"type": "csp-violation", "body": {"documentURL": BASE + "/admin/", "effectiveDirective": "script-src-elem", "blockedURL": "https://mal.example/x.js?t=9",
                                                          "disposition": "enforce", "lineNumber": 3}}])
check(post_raw("application/csp-report", old_fmt) == 204, "aviso da CSP (formato antigo) aceito")
check(post_raw("application/reports+json", new_fmt) == 204, "aviso da CSP (formato novo) aceito")
check(post_raw("application/csp-report", "{nada") == 204, "aviso da CSP quebrado não derruba nada")
got = []
for _ in range(20):
    _, got = call("GET", "/api/diagnostics/errors?source=csp", token=T("alice"))
    if isinstance(got, list) and len(got) >= 2: break
    time.sleep(1)
msgs = [x.get("message", "") for x in got] if isinstance(got, list) else []
check(any("style-src-elem: inline em " + BASE + "/app/" == m.replace("CSP ", "", 1) for m in msgs), "relatório CSP: regra, o que foi barrado e a página (sem ? nem #) " + str(msgs))
check(any("https://mal.example/x.js em" in m and "?t=" not in m for m in msgs), "relatório CSP: script de fora barrado, sem a consulta do endereço")
check(not any("segredo" in m for m in msgs), "relatório CSP não guarda ?consulta nem #fragmento")

# v6.98: miniatura das imagens (SkiaSharp no lugar do ImageSharp): WebP de até 720 px, girada pelo EXIF, sem dados da câmera
try:
    from PIL import Image as PILImage
    import io, os as _os, uuid
    w0, h0 = 1600, 1200
    pic = PILImage.frombytes("RGB", (w0, h0), _os.urandom(w0 * h0 * 3))
    ex = PILImage.Exif(); ex[0x0112] = 6; ex[0x010F] = "CameraTeste"   # orientação 6 = celular em pé; fabricante (não pode vazar)
    buf = io.BytesIO(); pic.save(buf, "JPEG", quality=92, exif=ex.tobytes()); jpg = buf.getvalue()
    _, chans0 = call("GET", f"/api/servers/{sid}/channels", token=T("alice"), expect=200)
    tch = next(c for c in chans0 if c["type"] == "Text")
    bnd = uuid.uuid4().hex
    body = (f"--{bnd}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"foto.jpg\"\r\nContent-Type: image/jpeg\r\n\r\n").encode() + jpg + f"\r\n--{bnd}--\r\n".encode()
    req = urllib.request.Request(BASE + f"/api/channels/{tch['id']}/files", data=body, method="POST")
    req.add_header("Content-Type", "multipart/form-data; boundary=" + bnd); req.add_header("X-Vyron-Version", "6.98.0"); req.add_header("Authorization", "Bearer " + T("alice"))
    with urllib.request.urlopen(req, timeout=30) as r: up = json.loads(r.read().decode())
    att = (up.get("attachment") or (up.get("attachments") or [{}])[0] or {}) if isinstance(up, dict) else {}
    aid = att.get("id")
    req = urllib.request.Request(BASE + f"/api/files/{aid}/thumb"); req.add_header("Authorization", "Bearer " + T("alice"))
    with urllib.request.urlopen(req, timeout=30) as r: th, ctype = r.read(), r.headers.get("Content-Type")
    im = PILImage.open(io.BytesIO(th))
    check(ctype == "image/webp" and im.format == "WEBP", f"miniatura em WebP ({ctype}, {im.format}, {len(th)} bytes de {len(jpg)})")
    check(im.size == (540, 720), f"miniatura em pé (girada pelo EXIF) e no máximo 720 px: {im.size}")
    check(b"CameraTeste" not in th and not im.getexif(), "miniatura sem os dados da câmera (EXIF)")
    check((up.get("message") or {}).get("type") == "Image", f"foto boa continua mensagem de imagem ({(up.get('message') or {}).get('type')})")
    # v7.54: imagem que não abre (cortada) ou HEIC (o navegador não mostra) vira arquivo — nada de imagem vazia na conversa
    def up_file(name, ctype, data):
        b2 = uuid.uuid4().hex
        bd = (f"--{b2}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n").encode() + data + f"\r\n--{b2}--\r\n".encode()
        rq = urllib.request.Request(BASE + f"/api/channels/{tch['id']}/files", data=bd, method="POST")
        rq.add_header("Content-Type", "multipart/form-data; boundary=" + b2); rq.add_header("X-Vyron-Version", "7.54.0"); rq.add_header("Authorization", "Bearer " + T("alice"))
        with urllib.request.urlopen(rq, timeout=30) as r: return json.loads(r.read().decode())
    cut = up_file("cortada.jpg", "image/jpeg", jpg[:200])
    check((cut.get("message") or {}).get("type") == "File", f"JPEG cortado no meio vira arquivo ({(cut.get('message') or {}).get('type')})")
    heic = up_file("foto.heic", "image/heic", b"\x00\x00\x00\x18ftypheic" + _os.urandom(2000))
    check((heic.get("message") or {}).get("type") == "File", f"HEIC vira arquivo ({(heic.get('message') or {}).get('type')})")
except ImportError:
    print("::warning::sem Pillow: teste da miniatura pulado")

# v7.22: o app Android (Google Play) não compra nada com dinheiro — Premium e pérolas recusados pelo app
for path, body in [("/api/billing/checkout", {"plan": "monthly"}), ("/api/billing/pearls/p1", {})]:
    req = urllib.request.Request(BASE + path, data=json.dumps(body).encode(), method="POST")
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "7.22.0")
    req.add_header("Authorization", "Bearer " + T("alice")); req.add_header("User-Agent", "Mozilla/5.0 (Linux; Android 14; wv) VYRON-Android/7.22")
    try:
        with urllib.request.urlopen(req, timeout=15) as r: code, txt = r.status, r.read().decode()
    except urllib.error.HTTPError as e: code, txt = e.code, e.read().decode()
    check(code == 403 and "app do celular" in txt, f"app Android: {path} recusado ({code} {txt[:80]})")

# v6.97: Início — as últimas mensagens dos servidores (só de quem pode ver; nada de quem você bloqueou)
_, chans = call("GET", f"/api/servers/{sid}/channels", token=T("alice"), expect=200)
txt = next(c for c in chans if c["type"] == "Text")
call("GET", "/api/unread", token=T("alice"), expect=200)   # o canal começa como lido para a alice
call("POST", f"/api/channels/{txt['id']}/messages", {"content": "oi pessoal do teste"}, token=T("bob"), expect=200)
_, feed = call("GET", "/api/home/feed", token=T("alice"), expect=200)
m = next((x for x in feed.get("messages", []) if x["channelId"] == txt["id"]), None)
check(m is not None and m["preview"] == "oi pessoal do teste" and m["displayName"] == "Roberto Silva" and m["serverName"] == "Teste Amigos",
      "Início: última mensagem do canal com quem mandou e o servidor " + str(m))
check(m is not None and m["unread"] is True and m["mine"] is False, "Início: a mensagem nova aparece como não lida")
_, feed_b = call("GET", "/api/home/feed", token=T("bob"), expect=200)
mb = next((x for x in feed_b.get("messages", []) if x["channelId"] == txt["id"]), None)
check(mb is not None and mb["mine"] is True and mb["unread"] is False, "Início: a sua própria mensagem não conta como nova")
_, feed_f = call("GET", "/api/home/feed", token=T("frank"), expect=200)
check(not any(x["channelId"] == txt["id"] for x in feed_f.get("messages", [])), "Início: quem não está no servidor não vê nada dele")
check(isinstance(feed.get("voice"), list), "Início: lista das salas com gente agora")
call("POST", "/api/social/blocks", {"userId": U["bob"]["id"]}, token=T("alice"), expect=200)
_, feed2 = call("GET", "/api/home/feed", token=T("alice"), expect=200)
check(not any(x["userId"] == U["bob"]["id"] for x in feed2.get("messages", [])), "Início: nada de quem você bloqueou")

# v7.56: limite de servidores por conta (conta nova: até 3 nas primeiras 24 h) e servidor criado completo (canais + sala Ausente)
for i in range(3):
    code, sv = call("POST", "/api/servers", {"name": f"Servidor do limite {i + 1}"}, token=T("eve"))
    check(code == 200 and sv and sv.get("afkChannelId"), f"servidor {i + 1} de 3 da conta nova ({code})")
    if i == 0:
        _, chs = call("GET", f"/api/servers/{sv['id']}/channels", token=T("eve"), expect=200)
        names = sorted(c["name"] for c in (chs.get("channels", chs) if isinstance(chs, dict) else chs))
        check(names == ["Ausente", "Geral", "geral"], f"servidor novo nasce completo ({names})")
code, r = call("POST", "/api/servers", {"name": "Servidor do limite 4"}, token=T("eve"))
check(code == 400 and "Contas novas" in str(r), f"conta nova: o 4º servidor é recusado com aviso ({code}, {str(r)[:80]})")
code, mine = call("GET", "/api/servers", token=T("eve"))
check(code == 200 and sum(1 for x in mine if str(x["name"]).startswith("Servidor do limite")) == 3, "a conta ficou só com os 3 servidores")

print()
if fails: raise SystemExit(f"::error::{len(fails)} falha(s)")
print("encontrar pessoas: tudo certo")
