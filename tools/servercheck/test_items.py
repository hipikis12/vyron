#!/usr/bin/env python3
"""v7.04 — Arsenal Abissal (pérolas e itens), testado no servidor de verdade (SQLite).
Uso: python3 test_items.py http://127.0.0.1:5199   (roda depois do test_friends.py: a conta nº 1, "talice", é a administradora)
Confere: pérolas do dia uma vez só, compra sem saldo / com saldo / repetida, item único e item de evento fora da loja,
equipar só o que é seu e no espaço certo, a moldura/nome aparecendo nas mensagens, na lista de membros e no perfil,
entrega pela equipe (número de série, sem segunda cópia do único), certificado, presente com espera de 7 dias,
recompensa por mensagem com limite, vitrine, extrato, pacotes de pérolas desligados e a exportação dos dados."""
import hashlib, json, sys, time, urllib.error, urllib.request

BASE = sys.argv[1].rstrip("/")
PW = "Senha-Forte-Teste-123!"
fails = []

def call(method, path, body=None, token=None):
    if method != "GET": time.sleep(0.6)   # o limite de escrita é 20 a cada 10 s por pessoa
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "7.4.0")
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=20) as r: code, txt = r.status, r.read().decode()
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

for _ in range(60):
    try: urllib.request.urlopen(BASE + "/api/config", timeout=3); break
    except urllib.error.HTTPError: break
    except Exception: time.sleep(1)
else: raise SystemExit("::error::o servidor não subiu")

U = {}
for n in ["itens1", "itens2"]:
    r = must("POST", "/api/auth/register", {"username": "t" + n, "password": PW, "acceptTerms": True, "pow": solve_pow()})
    U[n] = {"id": r["userId"], "t": r["token"]}
A, B = U["itens1"]["t"], U["itens2"]["t"]
adm = must("POST", "/api/auth/login", {"username": "talice", "password": PW})["token"]
code, r = call("POST", "/api/admin/unlock", {"password": PW}, token=adm)
check(code == 200, f"administradora desbloqueia o painel ({code} {str(r)[:120]})")

# catálogo
cat = must("GET", "/api/items/catalog", token=A)
ids = {i["id"]: i for i in cat["items"]}
check(len(cat["slots"]) == 7 and len(ids) >= 20, f"catálogo com 7 espaços e os itens ({len(cat['slots'])}, {len(ids)})")
check(ids.get("frame.tritao", {}).get("unique") is True and ids["frame.tritao"]["shop"] is False, "Coroa de Tritão é única e não está à venda")

me = must("GET", "/api/items/me", token=A)
check(me["pearls"] == 0 and me["enabled"] is True and me["shop"] is None, f"começa com 0 pérolas, Arsenal ligado, sem pacotes à venda ({me['pearls']}, {me['shop']})")

# pérolas do dia: uma vez só
d1 = must("POST", "/api/items/daily", token=A)
d2 = must("POST", "/api/items/daily", token=A)
check(d1["got"] == 20 and d2["got"] == 0 and d2["pearls"] == 20, f"pérolas do dia: 20 e depois 0 ({d1}, {d2})")

# compras recusadas
code, r = call("POST", "/api/items/buy", {"itemId": "frame.saturno"}, token=A)
check(code == 400 and "insuficientes" in str(r), f"sem saldo não compra ({code} {r})")
code, r = call("POST", "/api/items/buy", {"itemId": "frame.tritao"}, token=A)
check(code == 400 and "único" in str(r), f"item único não se compra ({code} {r})")
code, r = call("POST", "/api/items/buy", {"itemId": "badge.fundador"}, token=A)
check(code == 400, f"item de evento não se compra ({code})")
code, r = call("POST", "/api/items/buy", {"itemId": "frame.nao-existe"}, token=A)
check(code == 404, f"item inexistente ({code})")

# só a equipe entrega
code, _ = call("POST", "/api/admin/items/award", {"username": "titens1", "pearls": 5000}, token=B)
check(code == 403, f"quem não é da equipe não entrega pérolas ({code})")
r = must("POST", "/api/admin/items/award", {"username": "titens1", "pearls": 1000, "note": "teste"}, token=adm)
check(r["pearls"] == 1020, f"equipe entrega 1000 pérolas ({r})")

# compra
r = must("POST", "/api/items/buy", {"itemId": "frame.saturno"}, token=A)
check(r["pearls"] == 420, f"comprou o Anel de Saturno (600) → 420 ({r})")
code, _ = call("POST", "/api/items/buy", {"itemId": "frame.saturno"}, token=A)
check(code == 409, f"não compra o mesmo item duas vezes ({code})")
must("POST", "/api/items/buy", {"itemId": "name.coral"}, token=A)
check(must("GET", "/api/items/me", token=A)["pearls"] == 170, "comprou o Coral (250) → 170")

# equipar
code, _ = call("POST", "/api/items/equip", {"slot": "frame", "itemId": "frame.bolhas"}, token=A)
check(code == 403, f"não equipa item que não é seu ({code})")
code, _ = call("POST", "/api/items/equip", {"slot": "banner", "itemId": "frame.saturno"}, token=A)
check(code == 400, f"não equipa no espaço errado ({code})")
code, _ = call("POST", "/api/items/equip", {"slot": "cabeca", "itemId": ""}, token=A)
check(code == 400, f"espaço inválido ({code})")
r = must("POST", "/api/items/equip", {"slot": "frame", "itemId": "frame.saturno"}, token=A)
must("POST", "/api/items/equip", {"slot": "name", "itemId": "name.coral"}, token=A)
check(r["equipped"]["frame"] == "frame.saturno", f"equipou a moldura ({r['equipped']})")

# aparece no chat, na lista de membros e no perfil
srv = must("POST", "/api/servers", {"name": "Arsenal"}, token=A)
sid = srv["id"]
chans = must("GET", f"/api/servers/{sid}/channels", token=A)
ch = [c for c in chans if c["type"] == "Text"][0]["id"]
inv = must("POST", f"/api/servers/{sid}/invites", {"expiresInHours": 24, "maxUses": 0}, token=A)
must("POST", "/api/invites/join", {"code": inv["code"]}, token=B)
m = must("POST", f"/api/channels/{ch}/messages", {"content": "oi tripulação", "type": "Text"}, token=A)
check((m.get("deco") or {}).get("frame") == "frame.saturno", f"mensagem enviada leva a moldura ({m.get('deco')})")
hist = must("GET", f"/api/channels/{ch}/messages", token=B)
mine = [x for x in hist if x["userId"] == U["itens1"]["id"]]
check(mine and (mine[-1].get("deco") or {}).get("name") == "name.coral", f"histórico leva o efeito no nome ({mine[-1].get('deco') if mine else None})")
mem = must("GET", f"/api/servers/{sid}/members", token=B)
me1 = [x for x in mem if x["userId"] == U["itens1"]["id"]][0]
check((me1.get("deco") or {}).get("frame") == "frame.saturno", f"lista de membros leva a moldura ({me1.get('deco')})")
me2 = [x for x in mem if x["userId"] == U["itens2"]["id"]][0]
check(me2.get("deco") is None, "quem não equipou nada vem sem deco")
card = must("GET", f"/api/social/users/{U['itens1']['id']}/profile", token=B)
check(((card.get("items") or {}).get("deco") or {}).get("frame") == "frame.saturno", f"perfil mostra a moldura ({card.get('items')})")

# recompensa por mensagem: 1 por minuto (a segunda logo em seguida não conta)
must("POST", f"/api/channels/{ch}/messages", {"content": "mais uma", "type": "Text"}, token=A)
msgs = 0
for _ in range(20):
    msgs = must("GET", "/api/items/me", token=A)["today"]["msgs"]
    if msgs: break
    time.sleep(0.5)
time.sleep(1.5)
msgs = must("GET", "/api/items/me", token=A)["today"]["msgs"]
check(msgs == 1, f"mensagens rendem no máximo 1 pérola por minuto ({msgs})")

# vitrine: só itens seus, até 3
r = must("POST", "/api/items/showcase", {"ids": ["frame.saturno", "frame.tritao", "nada.disso"]}, token=A)
check(r["showcase"] == ["frame.saturno"], f"vitrine aceita só itens seus ({r})")

# item único: entrega com número de série, sem segunda cópia
r = must("POST", "/api/admin/items/award", {"username": "titens1", "itemId": "frame.tritao", "note": "campeã do evento"}, token=adm)
check("001" in (r.get("item") or ""), f"Coroa de Tritão entregue com Nº 001 ({r})")
code, r = call("POST", "/api/admin/items/award", {"username": "titens2", "itemId": "frame.tritao"}, token=adm)
check(code == 409, f"o único não ganha segunda cópia ({code} {r})")
must("POST", "/api/items/equip", {"slot": "frame", "itemId": "frame.tritao"}, token=A)
cert = must("GET", "/api/items/unique/frame.tritao?serial=1", token=B)
check(cert["owner"]["username"] == "titens1" and cert["mine"] is False and cert["copies"] == 1, f"certificado mostra a dona ({cert.get('owner')})")
check(any(e["kind"] == "entregue" for e in cert["events"]) and any(e["kind"] == "forjado" for e in cert["events"]), f"história do item ({[e['kind'] for e in cert['events']]})")
cat2 = must("GET", "/api/items/catalog", token=B)
own = [i for i in cat2["items"] if i["id"] == "frame.tritao"][0]["owners"]
check(len(own) == 1 and own[0]["username"] == "titens1", f"loja mostra quem tem o único ({own})")

# presente (só o dono; depois espera 7 dias)
code, _ = call("POST", "/api/items/gift", {"itemId": "frame.tritao", "toUsername": "titens1"}, token=B)
check(code == 403, f"quem não tem não presenteia ({code})")
code, _ = call("POST", "/api/items/gift", {"itemId": "frame.saturno", "toUsername": "titens2"}, token=A)
check(code == 400, f"item comum não se presenteia ({code})")
must("POST", "/api/items/gift", {"itemId": "frame.tritao", "toUsername": "@titens2", "note": "pra você"}, token=A)
cert = must("GET", "/api/items/unique/frame.tritao?serial=1", token=B)
check(cert["owner"]["username"] == "titens2" and cert["mine"] is True, f"presente passou o item ({cert.get('owner')})")
check(must("GET", "/api/items/me", token=A)["equipped"]["frame"] == "", "quem deu o presente fica sem a moldura equipada")
code, r = call("POST", "/api/items/gift", {"itemId": "frame.tritao", "toUsername": "titens1"}, token=B)
check(code == 400 and "7 dias" in str(r), f"presente de novo antes de 7 dias é recusado ({code} {r})")

# v7.07: edição limitada (numerada, só na loja) e itens regionais
check(ids.get("pet.mico", {}).get("limited") is True and ids["pet.mico"]["maxCopies"] == 100 and ids["pet.mico"]["tag"] == "Sudeste", f"Mico-leão-dourado é edição limitada ({ids.get('pet.mico')})")
check(len([i for i in cat["items"] if i.get("tag") and i["tag"] != "Mergulho Cósmico"]) >= 30, "itens regionais do Brasil no catálogo")
must("POST", "/api/admin/items/award", {"username": "titens2", "pearls": 7000}, token=adm)
must("POST", "/api/admin/items/award", {"username": "titens1", "pearls": 3200}, token=adm)
r1 = must("POST", "/api/items/buy", {"itemId": "pet.mico"}, token=B)
r2 = must("POST", "/api/items/buy", {"itemId": "pet.mico"}, token=A)
check(r1.get("serial") == 1 and r2.get("serial") == 2, f"edição limitada numerada na ordem ({r1.get('serial')}, {r2.get('serial')})")
code, _ = call("POST", "/api/items/buy", {"itemId": "pet.mico"}, token=B)
check(code == 409, f"não compra a mesma edição limitada duas vezes ({code})")
mico = [i for i in must("GET", "/api/items/catalog", token=A)["items"] if i["id"] == "pet.mico"][0]
check(mico["sold"] == 2, f"loja mostra quantas foram vendidas ({mico['sold']})")
cert = must("GET", "/api/items/unique/pet.mico?serial=2", token=A)
check(cert["owner"]["username"] == "titens1" and any(e["kind"] == "comprado" for e in cert["events"]), f"certificado da edição limitada ({cert.get('owner')})")
r = must("POST", "/api/items/buy", {"itemId": "badge.arretado"}, token=B)
check(r.get("serial") is None, "item regional comum não tem número")

# v7.10: presentes com o saldo (item da loja para outra pessoa) e Premium com pérolas
must("POST", "/api/admin/items/award", {"username": "titens1", "pearls": 1000}, token=adm)
gi = must("GET", "/api/items/gift-info", token=A)
check(gi["giftsLeft"] == gi["giftsPerDay"] and gi["giftsPerDay"] > 0, f"limite de presentes por dia ({gi})")
code, _ = call("POST", "/api/items/gift-buy", {"itemId": "badge.uai", "toUsername": "titens1"}, token=A)
check(code == 400, f"não presenteia a si mesmo ({code})")
code, _ = call("POST", "/api/items/gift-buy", {"itemId": "frame.tritao", "toUsername": "titens2"}, token=A)
check(code == 400, f"item único não se compra de presente ({code})")
before = must("GET", "/api/items/me", token=A)["pearls"]
r = must("POST", "/api/items/gift-buy", {"itemId": "badge.uai", "toUsername": "@titens2", "note": "uai!"}, token=A)
check(r["pearls"] == before - 200, f"presente sai do saldo de quem dá ({before} → {r['pearls']})")
check(any(o["itemId"] == "badge.uai" for o in must("GET", "/api/items/me", token=B)["owned"]), "o item chega no inventário de quem recebe")
code, _ = call("POST", "/api/items/gift-buy", {"itemId": "badge.uai", "toUsername": "titens2"}, token=A)
check(code == 409, f"não presenteia quem já tem ({code})")
check(must("GET", "/api/items/gift-info", token=A)["giftsLeft"] == gi["giftsLeft"] - 1, "conta o presente do dia")
code, r = call("POST", "/api/items/premium", {"months": 1, "toUsername": "titens2"}, token=A)
check(code == 400, f"Premium com pérolas: com os planos desligados não cobra ({code} {r})")

# extrato, pacotes desligados, configuração e exportação
led = must("GET", "/api/items/ledger", token=A)
check(len(led) >= 4 and led[0]["balance"] == must("GET", "/api/items/me", token=A)["pearls"], f"extrato com o saldo ({len(led)})")
code, r = call("POST", "/api/billing/pearls/p500", token=A)
check(code in (400, 503), f"pacotes de pérolas: sem o token do Mercado Pago não vende ({code} {r})")
cfg = must("GET", "/api/admin/pearls", token=adm)
check(cfg["settings"]["dailyLogin"] == 20 and cfg["totalPearls"] >= 170, f"painel vê a configuração ({cfg['settings']['dailyLogin']}, {cfg['totalPearls']})")
s = dict(cfg["settings"]); s["dailyLogin"] = 30
r = must("PUT", "/api/admin/pearls", s, token=adm)
check(r["dailyLogin"] == 30, f"painel muda as pérolas do dia ({r.get('dailyLogin')})")
d = must("POST", "/api/items/daily", token=B)
check(d["got"] == 30, f"vale na hora ({d})")
code, _ = call("PUT", "/api/admin/pearls", s, token=A)
check(code == 403, f"quem não é da equipe não muda a configuração ({code})")
code, exp = call("GET", "/api/auth/my-data", token=A)
if code == 200 and isinstance(exp, dict):
    check("itens" in exp and "perolas" in exp, "exportação dos dados (LGPD) inclui itens e pérolas")

# v7.12: controle da loja pelo painel (preço, fora da loja, destaque, promoção)
shopc = must("GET", "/api/admin/shop", token=adm)
check(any(i["id"] == "badge.bah" for i in shopc["items"]), "painel lista os itens da loja")
code, _ = call("GET", "/api/admin/shop", token=A)
check(code == 403, f"quem não é da equipe não vê o controle da loja ({code})")
must("PUT", "/api/admin/shop", {"salePercent": 50, "saleTitle": "Teste", "items": [{"id": "badge.bah", "price": 300, "shop": True, "featured": True, "new": False},
     {"id": "badge.pequi", "price": 200, "shop": False, "featured": False, "new": False}, {"id": "frame.tritao", "price": 10, "shop": True, "featured": False, "new": False}]}, token=adm)
catx = {i["id"]: i for i in must("GET", "/api/items/catalog", token=A)["items"]}
check(catx["badge.bah"]["price"] == 150 and catx["badge.bah"]["basePrice"] == 300 and catx["badge.bah"]["featured"], f"preço do painel com 50% de promoção ({catx['badge.bah']['price']})")
check(catx["badge.pequi"]["shop"] is False, "item tirado da loja")
check(catx["frame.tritao"]["shop"] is False, "item único nunca vai à venda, nem pelo painel")
code, _ = call("POST", "/api/items/buy", {"itemId": "badge.pequi"}, token=A)
check(code == 400, f"não compra item tirado da loja ({code})")
before = must("GET", "/api/items/me", token=A)["pearls"]
r = must("POST", "/api/items/buy", {"itemId": "badge.bah"}, token=A)
check(r["pearls"] == before - 150, f"cobra o preço com a promoção ({before} → {r['pearls']})")
must("PUT", "/api/admin/shop", {"salePercent": 0, "items": []}, token=adm)
check({i["id"]: i for i in must("GET", "/api/items/catalog", token=A)["items"]}["badge.pequi"]["shop"] is True, "voltar ao padrão")

# v7.16: e-mails — digitação, descartável, domínio que não recebe, confirmação e o painel
code, r = call("POST", "/api/auth/email", {"email": "titens1@gmial.com", "password": PW}, token=A)
check(code == 400 and "gmail.com" in str(r), f"gmial.com recusado com a sugestão do certo ({code} {str(r)[:100]})")
code, r = call("POST", "/api/auth/email", {"email": "titens1@mailinator.com", "password": PW}, token=A)
check(code == 400 and "tempor" in str(r), f"e-mail descartável recusado ({code} {str(r)[:100]})")
code, r = call("POST", "/api/auth/email", {"email": "titens1@dominio-que-nao-existe-vyron-7160.com.br", "password": PW}, token=A)
check(code == 400 and "não recebe" in str(r), f"domínio que não existe recusado ({code} {str(r)[:100]})")
code, r = call("POST", "/api/auth/email", {"email": "titens1.vyron.teste@gmail.com", "password": PW}, token=A)
check(code == 200, f"e-mail certo aceito ({code} {str(r)[:100]})")
me = must("GET", "/api/auth/me", token=A)
check(me.get("emailConfirmed") is False and me.get("emailIssue") == "", f"e-mail novo começa não confirmado ({me})")
code, _ = call("POST", "/api/auth/email/confirm", {"token": "x" * 43})
check(code == 400, f"link de confirmação inventado recusado ({code})")
code, _ = call("GET", "/api/admin/emails", token=A)
check(code == 403, f"painel de e-mails só para a equipe ({code})")
sc = must("POST", "/api/admin/emails/scan", token=adm)
check(sc["checkedCount"] >= 1 and "problems" in sc, f"conferir todos os e-mails ({sc})")
el = must("GET", "/api/admin/emails?filter=unconfirmed&q=titens1", token=adm)
check(el["count"] == 1 and el["rows"][0]["email"] == "titens1.vyron.teste@gmail.com", f"lista dos não confirmados ({str(el)[:200]})")

# v7.15: Steam — o admin liga/desliga; sem a chave (Steam__ApiKey) nada aparece e ninguém conecta
r = must("GET", "/api/steam/me", token=A)
check(r.get("enabled") is False, "Steam desligada por padrão (nada aparece)")
code, _ = call("GET", "/api/admin/steam", token=A)
check(code == 403, f"Steam no painel só para a equipe ({code})")
st = must("GET", "/api/admin/steam", token=adm)
check(st["settings"]["enabled"] is False and st["hasKey"] is False and st["linked"] == 0, f"painel mostra a Steam desligada e sem chave ({str(st)[:160]})")
r = must("PUT", "/api/admin/steam", {"enabled": True, "refreshHours": 999, "dailyCallCap": 5}, token=adm)
check(r["settings"]["enabled"] is True and r["settings"]["refreshHours"] == 48 and r["settings"]["dailyCallCap"] == 100 and r["active"] is False, f"ligar sem chave salva, mas não ativa (e corrige os limites) ({str(r)[:160]})")
check(must("GET", "/api/config", token=A).get("steam") is False, "/api/config: Steam fica escondida sem a chave")
code, _ = call("POST", "/api/steam/start", {}, token=A)
check(code == 409, f"conectar recusado enquanto a Steam não estiver ativa ({code})")
class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k): return None
try:
    with urllib.request.build_opener(NoRedirect).open(BASE + "/api/steam/callback?n=" + "a" * 48, timeout=10) as rr: cb = (rr.status, rr.headers.get("Location", ""))
except urllib.error.HTTPError as e: cb = (e.code, e.headers.get("Location", ""))
check(cb[0] in (301, 302) and cb[1].startswith("/app/steam/?r="), f"volta da Steam sem pedido válido só redireciona para a página de aviso ({cb})")
must("PUT", "/api/admin/steam", {"enabled": False, "refreshHours": 3, "dailyCallCap": 90000}, token=adm)
pr = must("GET", f"/api/social/users/{must('GET', '/api/auth/me', token=A)['userId']}/profile", token=A)
check(pr.get("steam") is None, "perfil sem cartão Steam para quem não conectou")

# v7.25: senhas comuns/vazadas recusadas ao trocar a senha (a conta continua com a senha de antes)
for weak in ["flamengo2026", "@gabriel123", "qwerty123", "palmeiras1914"]:
    code, r = call("POST", "/api/auth/password", {"currentPassword": PW, "newPassword": weak}, token=B)
    check(code == 400 and "comum" in str(r), f"senha comum recusada: {weak} ({code} {str(r)[:80]})")
code, r = call("GET", "/api/auth/me", token=B)   # (o login tem limite por minuto; a sessão não pode ter caído)
check(code == 200, f"a conta continua com a sessão e a senha de antes depois das recusas ({code})")

# v7.25: arquivos executáveis — com aviso por padrão; o dono pode bloquear nos canais
al = must("GET", f"/api/servers/{sid}/alerts", token=A)
check(al.get("blockExecutables") is False, f"executáveis liberados (com aviso) por padrão ({al.get('blockExecutables')})")
code, r = call("POST", "/api/uploads", {"fileName": "setup.exe", "size": 100, "contentType": "application/octet-stream", "channelId": ch}, token=A)
check(code == 200, f"sem bloqueio, .exe pode ser enviado ({code} {str(r)[:80]})")
code, r = call("PUT", f"/api/servers/{sid}/files", {"retentionDays": 0, "blockExecutables": True}, token=B)
check(code == 403, f"só quem gerencia o servidor bloqueia executáveis ({code})")
r = must("PUT", f"/api/servers/{sid}/files", {"retentionDays": 0, "blockExecutables": True}, token=A)
check(r.get("blockExecutables") is True, "dono bloqueia executáveis")
code, r = call("POST", "/api/uploads", {"fileName": "setup.exe", "size": 100, "contentType": "application/octet-stream", "channelId": ch}, token=A)
check(code == 400 and "executáveis" in str(r), f"com bloqueio, .exe é recusado no canal ({code} {str(r)[:80]})")
code, r = call("POST", "/api/uploads", {"fileName": "foto.png", "size": 100, "contentType": "image/png", "channelId": ch}, token=A)
check(code == 200, f"com bloqueio, imagem continua passando ({code})")
r = must("PUT", f"/api/servers/{sid}/files", {"retentionDays": 0}, token=A)
check(r.get("blockExecutables") is True, "salvar só o prazo não desliga o bloqueio (app antigo)")

# v7.31: loja no servidor — vitrine com cartão e botão, ticket privado, venda, avaliação, Minhas compras e termos opcionais
code, _ = call("PUT", f"/api/shop/{sid}", {"enabled": True, "name": "Loja Teste", "isOpen": True, "legalEnabled": False}, token=B)
check(code == 403, f"só quem gerencia o servidor liga a loja ({code})")
shop = must("PUT", f"/api/shop/{sid}", {"enabled": True, "name": "Loja Teste", "about": "", "hours": "9h–18h", "isOpen": True, "legalEnabled": False, "legalText": ""}, token=A)
check(shop["enabled"] and shop["settings"]["showcaseChannelId"] and shop["settings"]["reviewsChannelId"] and shop["settings"]["ticketCategoryId"], f"loja ligada cria #vitrine, #avaliações e a categoria Tickets ({shop.get('settings')})")
prod = must("POST", f"/api/shop/{sid}/products", {"name": "Chave de teste", "description": "Entrega no ticket", "priceCents": 1990, "stock": 2, "active": True}, token=A)
must("POST", f"/api/shop/{sid}/products/{prod['id']}/publish", {"channelId": ch}, token=A)
hist = must("GET", f"/api/channels/{ch}/messages", token=B)
cardmsg = [x for x in hist if (x.get("card") or {}).get("kind") == "product"]
check(len(cardmsg) == 1 and cardmsg[0]["card"]["price"].startswith("R$") and cardmsg[0]["bot"] and "Chave de teste" in cardmsg[0]["content"], f"cartão do produto no canal, com preço e texto para apps antigos ({cardmsg[:1]})")
code, r = call("POST", f"/api/shop/{sid}/products", {"name": "x", "priceCents": 1}, token=B)
check(code == 403, f"membro comum não cria produto ({code})")
tk = must("POST", f"/api/messages/{cardmsg[0]['id']}/card/buy", {}, token=B)
tch = tk.get("openChannelId")
check(bool(tch) and tk.get("serverId") == sid, f"Comprar abre um ticket ({tk})")
again = must("POST", f"/api/messages/{cardmsg[0]['id']}/card/buy", {}, token=B)
check(again.get("openChannelId") == tch and again.get("existing"), "Comprar de novo volta para o mesmo ticket aberto")
chans_b = [c["id"] for c in must("GET", f"/api/servers/{sid}/channels", token=B)]
check(tch in chans_b, "o cliente vê o canal do ticket")
tmsgs = must("GET", f"/api/channels/{tch}/messages", token=B)
tcard = [x for x in tmsgs if (x.get("card") or {}).get("kind") == "ticket"]
check(len(tcard) == 1 and any(b["a"] == "sold" and b["staff"] for b in tcard[0]["card"]["buttons"]), f"cartão do ticket com 'Marcar como vendido' só para a equipe ({tcard[:1]})")
code, _ = call("POST", f"/api/messages/{tcard[0]['id']}/card/sold", {}, token=B)
check(code == 403, f"o cliente não marca a própria venda ({code})")
must("POST", f"/api/channels/{tch}/messages", {"content": "paguei pelo pix", "type": "Text"}, token=B)
must("POST", f"/api/messages/{tcard[0]['id']}/card/sold", {}, token=A)
p2 = [p for p in must("GET", f"/api/shop/{sid}", token=A)["products"] if p["id"] == prod["id"]][0]
check(p2["stock"] == 1, f"estoque baixou com a venda ({p2['stock']})")
mine = must("GET", "/api/shop/me/purchases", token=B)
t0 = [t for t in mine if t["serverId"] == sid][0]
check(t0["sold"] and t0["canReview"] and t0["status"] == "open", f"Minhas compras mostra a venda e libera a avaliação ({t0})")
code, _ = call("POST", f"/api/shop/tickets/{t0['id']}/review", {"stars": 5, "comment": "ok"}, token=A)
check(code == 403, f"só quem comprou avalia ({code})")
must("POST", f"/api/shop/tickets/{t0['id']}/review", {"stars": 4, "comment": "Entrega rápida"}, token=B)
code, _ = call("POST", f"/api/shop/tickets/{t0['id']}/review", {"stars": 1}, token=B)
check(code == 409, f"avaliação é uma só por compra ({code})")
rch = shop["settings"]["reviewsChannelId"]
rv = [x for x in must("GET", f"/api/channels/{rch}/messages", token=B) if (x.get("card") or {}).get("kind") == "review"]
check(len(rv) == 1 and rv[0]["card"]["stars"] == 4, f"avaliação publicada em #avaliações ({rv[:1]})")
must("POST", f"/api/messages/{tcard[0]['id']}/card/close", {}, token=B)
chans_a = [c["id"] for c in must("GET", f"/api/servers/{sid}/channels", token=A)]
check(tch not in chans_a, "fechar o ticket apaga o canal")
tr = must("GET", f"/api/shop/tickets/{t0['id']}/transcript", token=B)
check(any("paguei pelo pix" in (x.get("text") or "") for x in tr), "a conversa do ticket fica guardada")
code, _ = call("GET", f"/api/shop/tickets/{t0['id']}/transcript", token=adm)
check(code == 403, f"a conversa do ticket não é de quem é de fora ({code})")
code, _ = call("GET", f"/api/shop/{sid}/terms", token=B)
check(code == 404, f"sem termos quando o dono não ligou o kit legal ({code})")
must("PUT", f"/api/shop/{sid}", {"enabled": True, "name": "Loja Teste", "isOpen": True, "legalEnabled": True, "legalText": ""}, token=A)
terms = must("GET", f"/api/shop/{sid}/terms", token=B)
check("art. 49" in terms["text"] and "LGPD" in terms["text"], "termos opcionais com arrependimento (CDC art. 49) e LGPD")

# v7.32–v7.34: lojas fases 2, 3 e 4 (selo, Pix da loja, entrega, avise-me, disputa, painel, indicação, vitrine pública, Steam, chamada e live)
SHOPB = {"enabled": True, "name": "Loja Teste", "about": "", "hours": "9h–18h", "isOpen": True, "legalEnabled": True, "legalText": ""}
code, r = call("POST", f"/api/shop/{sid}/verification", {"docType": "cpf", "doc": "111.111.111-11", "legalName": "Teste Dono", "contact": "teste@exemplo.com"}, token=A)
check(code == 400, f"CPF com dígitos errados é recusado ({code})")
must("POST", f"/api/shop/{sid}/verification", {"docType": "cpf", "doc": "529.982.247-25", "legalName": "Teste Dono", "contact": "teste@exemplo.com"}, token=A)
trust = must("GET", "/api/admin/shop-trust", token=adm)
vf = [v for v in trust["verifications"] if v["serverId"] == sid][0]
check(vf["status"] == "pending" and "52998224725" not in json.dumps(vf), f"pedido de selo em análise, com o CPF mascarado ({vf['docShown']})")
must("POST", f"/api/admin/shop-verifications/{vf['id']}", {"approve": True, "note": ""}, token=adm)
check(must("GET", f"/api/shop/{sid}", token=B).get("verified") is True, "loja verificada depois da aprovação")
must("PUT", f"/api/shop/{sid}", dict(SHOPB, pixKey="teste@exemplo.com", pixName="Loja Teste", pixCity="Manaus"), token=A)
p3 = must("POST", f"/api/shop/{sid}/products", {"name": "Chave dois", "description": "", "priceCents": 500, "stock": 1, "active": True, "delivery": "CHAVE-ABC-123", "deliveryMode": "same"}, token=A)
must("POST", f"/api/shop/{sid}/products/{p3['id']}/publish", {"channelId": ch}, token=A)
pc = [x for x in must("GET", f"/api/channels/{ch}/messages", token=B) if (x.get("card") or {}).get("ref") == f"product:{p3['id']}"][-1]
check(any(b["a"] == "ref" for b in pc["card"]["buttons"]), "cartão do produto com o botão Indicar")
tk2 = must("POST", f"/api/messages/{pc['id']}/card/buy", {}, token=B)
tch2 = tk2["openChannelId"]
tcard2 = [x for x in must("GET", f"/api/channels/{tch2}/messages", token=B) if (x.get("card") or {}).get("kind") == "ticket"][0]
check(any(b["a"] == "pix" for b in tcard2["card"]["buttons"]), "ticket com o botão Pagar com Pix (chave da loja)")
must("POST", f"/api/messages/{tcard2['id']}/card/pix", {}, token=B)
pixc = [x for x in must("GET", f"/api/channels/{tch2}/messages", token=B) if ((x.get("card") or {}).get("pix") or {}).get("code", "").startswith("000201")]
check(len(pixc) >= 1 and "teste@exemplo.com" in pixc[-1]["card"]["pix"]["code"], "Pix copia e cola da loja com a chave dela (BR Code)")
call_r = must("POST", f"/api/messages/{tcard2['id']}/card/call", {}, token=B)
vch = [c for c in must("GET", f"/api/servers/{sid}/channels", token=B) if c["id"] == call_r.get("openChannelId")]
check(len(vch) == 1 and vch[0]["type"] == "Voice" and vch[0]["isPrivate"], f"chamada do ticket: sala de voz privada ({vch})")
code, _ = call("POST", f"/api/messages/{tcard2['id']}/card/call", {}, token=adm)
check(code == 403, f"quem é de fora não abre a chamada do ticket ({code})")
must("POST", f"/api/messages/{tcard2['id']}/card/sold", {}, token=A)
t2 = [t for t in must("GET", "/api/shop/me/purchases", token=B) if t["serverId"] == sid and t["status"] == "open"][0]
dl = must("GET", f"/api/shop/tickets/{t2['id']}/delivery", token=B)
check("CHAVE-ABC-123" in json.dumps(dl), "entrega automática ao marcar a venda (só o comprador vê)")
code, _ = call("GET", f"/api/shop/tickets/{t2['id']}/delivery", token=A)
check(code in (403, 404), f"a entrega não aparece para a equipe ({code})")
pc2 = [x for x in must("GET", f"/api/channels/{ch}/messages", token=B) if (x.get("card") or {}).get("ref") == f"product:{p3['id']}"][-1]
check(any(b["a"] == "watch" for b in pc2["card"]["buttons"]), "esgotado: botão Avise-me no cartão")
w = must("POST", f"/api/messages/{pc2['id']}/card/watch", {}, token=B)
check(w.get("watching") is True, f"avise-me ligado ({w})")
must("POST", f"/api/messages/{tcard2['id']}/card/dispute", {"reason": "teste de disputa"}, token=B)
dsp = [d for d in must("GET", "/api/admin/shop-trust", token=adm)["disputes"] if d["serverId"] == sid]
check(len(dsp) >= 1 and dsp[0]["status"] == "open" and "teste de disputa" in dsp[0]["reason"], "disputa aberta chega para a equipe do VYRON com a conversa guardada")
st = must("GET", f"/api/shop/{sid}/stats?days=30", token=A)
check(st["tickets"] >= 2 and st["sold"] >= 2 and len(st["byHour"]) == 24, f"painel da loja ({st['tickets']} tickets, {st['sold']} vendas)")
code, _ = call("GET", f"/api/shop/{sid}/stats", token=B)
check(code == 403, f"painel só para a equipe ({code})")
ref = must("POST", f"/api/messages/{pc2['id']}/card/ref", {}, token=B)
check(ref.get("code", "").startswith("ind-"), f"convite de indicação ({ref})")
code, _ = call("GET", f"/api/public/shops/{sid}")
check(code == 404, f"sem vitrine pública até o dono ligar ({code})")
must("PUT", f"/api/shop/{sid}", dict(SHOPB, publicPage=True), token=A)
code, pub = call("GET", f"/api/public/shops/{sid}")
check(code == 200 and pub["verified"] and pub["invite"].startswith("loja-") and "Teste Dono" not in json.dumps(pub), f"vitrine pública sem login, com selo e convite ({code})")
must("PUT", f"/api/shop/{sid}/products/{p3['id']}", {"name": "Chave dois", "description": "", "priceCents": 500, "stock": 5, "active": True, "requireSteam": True}, token=A)
pc3 = [x for x in must("GET", f"/api/channels/{ch}/messages", token=B) if (x.get("card") or {}).get("ref") == f"product:{p3['id']}"][-1]
code, r = call("POST", f"/api/messages/{pc3['id']}/card/buy", {}, token=B)
check(code == 400 and "Steam" in str(r), f"produto que pede Steam recusa quem não conectou ({code})")
gv = [c for c in must("GET", f"/api/servers/{sid}/channels", token=A) if c["type"] == "Voice" and not c["isPrivate"]][0]
must("POST", f"/api/shop/{sid}/live", {"channelId": gv["id"], "productIds": [prod["id"]]}, token=A)
live = [x for x in must("GET", f"/api/channels/{shop['settings']['showcaseChannelId']}/messages", token=B) if (x.get("card") or {}).get("kind") == "live"]
check(len(live) == 1 and any(b["a"] == "join" for b in live[0]["card"]["buttons"]), "live de vendas: cartão AO VIVO na vitrine")
lj = must("POST", f"/api/messages/{live[0]['id']}/card/join", {}, token=B)
check(lj.get("openChannelId") == gv["id"], "Entrar na live abre a sala de voz")
must("DELETE", f"/api/shop/{sid}/live", token=A, expect=204)

# v7.35: liga/desliga no painel, os 3 jeitos de receber (chave Pix, Mercado Pago por autorização, sistema da própria loja) e a VYRON IA
import hmac as _hmac
ft = must("GET", "/api/admin/features", token=adm)
check(ft["values"]["shops"] and ft["values"]["shopExtWebhook"] and not ft["values"]["guideAi"] and ft["openRouter"] is False, f"chaves do painel com os padrões (lojas ligadas, IA desligada) ({ft['values']})")
code, _ = call("GET", "/api/admin/features", token=B)
check(code == 403, f"só a equipe mexe nas chaves ({code})")
code, r = call("PUT", f"/api/shop/{sid}", dict(SHOPB, mpToken="APP_" + "USR-1234567890-abcdefghijklmnop"), token=A)
check(code == 400 and "Conectar com Mercado Pago" in str(r), f"não aceita mais colar o Access Token ({code})")
code, r = call("POST", f"/api/shop/{sid}/mp/connect", {}, token=A)
check(code == 400, f"sem a aplicação do Mercado Pago do VYRON, o Conectar fica desligado ({code})")
p4 = must("POST", f"/api/shop/{sid}/products", {"name": "Produto ext", "description": "", "priceCents": 300, "stock": None, "active": True}, token=A)
must("POST", f"/api/shop/{sid}/products/{p4['id']}/publish", {"channelId": ch}, token=A)
pc4 = [x for x in must("GET", f"/api/channels/{ch}/messages", token=B) if (x.get("card") or {}).get("ref") == f"product:{p4['id']}"][-1]
tk4 = must("POST", f"/api/messages/{pc4['id']}/card/buy", {}, token=B)
tc4 = [x for x in must("GET", f"/api/channels/{tk4['openChannelId']}/messages", token=B) if (x.get("card") or {}).get("kind") == "ticket"][0]
must("POST", f"/api/messages/{tc4['id']}/card/pix", {}, token=B)   # Pix pela chave da loja (marca o pedido de Pix)
t4 = [t for t in must("GET", "/api/shop/me/purchases", token=B) if t["serverId"] == sid and t["productName"] == "Produto ext"][0]
code, r = call("PUT", f"/api/shop/{sid}", dict(SHOPB, extUrl="http://127.0.0.1/hook"), token=A)
check(code == 400, f"o sistema da loja precisa de https público ({code})")
must("PUT", f"/api/shop/{sid}", dict(SHOPB, extUrl="https://example.com/vyron"), token=A)
sec = must("POST", f"/api/shop/{sid}/ext/secret", {}, token=A)
check(sec["secret"].startswith("vys_") and sec["paidUrl"].endswith(f"/api/shop/ext/{sid}/paid"), "segredo do sistema da loja aparece uma vez, com o endereço do aviso")
code, _ = call("POST", f"/api/shop/{sid}/ext/secret", {}, token=B)
check(code == 403, f"só o dono vê o segredo ({code})")
def ext_paid(body, secret=sec["secret"], ts=None):
    ts = str(int(time.time())) if ts is None else ts
    raw = json.dumps(body)
    sig = "sha256=" + _hmac.new(secret.encode(), (ts + "." + raw).encode(), hashlib.sha256).hexdigest()
    req = urllib.request.Request(BASE + f"/api/shop/ext/{sid}/paid", data=raw.encode(), method="POST")
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Timestamp", ts); req.add_header("X-Vyron-Signature", sig)
    try:
        with urllib.request.urlopen(req, timeout=20) as r: return r.status, json.loads(r.read().decode() or "null")
    except urllib.error.HTTPError as e: return e.code, e.read().decode()
ref4 = f"vyron-{sid}-{t4['id']}"
code, _ = ext_paid({"reference": ref4, "amountCents": 300, "nonce": "teste-nonce-1"}, secret="vys_errado")
check(code == 401, f"aviso com assinatura errada é recusado ({code})")
code, _ = ext_paid({"reference": ref4, "amountCents": 300, "nonce": "teste-nonce-2"}, ts=str(int(time.time()) - 900))
check(code == 401, f"aviso velho (mais de 5 min) é recusado ({code})")
code, _ = ext_paid({"reference": ref4, "amountCents": 299, "nonce": "teste-nonce-3"})
check(code == 409, f"valor diferente do ticket é recusado ({code})")
code, r = ext_paid({"reference": f"vyron-{sid + 999}-{t4['id']}", "amountCents": 300, "nonce": "teste-nonce-4"})
check(code == 400, f"ticket de outra loja é recusado ({code})")
code, r = ext_paid({"reference": ref4, "amountCents": 300, "nonce": "teste-nonce-5"})
check(code == 200 and r.get("ok"), f"aviso certo do sistema da loja confirma o pagamento ({code} {r})")
t4b = [t for t in must("GET", "/api/shop/me/purchases", token=B) if t["id"] == t4["id"]][0]
check(t4b["sold"], "ticket vendido pelo aviso do sistema da loja")
code, r = ext_paid({"reference": ref4, "amountCents": 300, "nonce": "teste-nonce-6"})
check(code == 200 and r.get("alreadyPaid"), f"aviso repetido não vende duas vezes ({code} {r})")
fv = dict(ft["values"]); fv["shops"] = False
must("PUT", "/api/admin/features", fv, token=adm)
off = must("GET", f"/api/shop/{sid}", token=B)
code, r = call("POST", f"/api/messages/{pc4['id']}/card/buy", {}, token=B)
check(off.get("off") and code == 400, f"lojas desligadas no painel: some e ninguém compra ({code})")
fv["shops"] = True; fv["guideAi"] = True; fv["aiModel"] = "openai/gpt-4o-mini"
sv = must("PUT", "/api/admin/features", fv, token=adm)
check(sv["values"]["shops"] and sv["values"]["guideAi"], "lojas ligadas de novo e a VYRON IA ligada (sem chave do OpenRouter ela só fica quieta)")
fv["guideAi"] = False
must("PUT", "/api/admin/features", fv, token=adm)
code, _ = call("GET", "/api/shop/mp/callback?code=x&state=y")
check(code == 400, f"volta do Mercado Pago sem a aplicação configurada não conecta nada ({code})")

# v7.30: servidor geral (aberto a todos) e VPS de voz fixa por servidor
def has_web():
    try: urllib.request.urlopen(BASE + "/robots.txt", timeout=5); return True
    except Exception: return False
ids_of = lambda tok: [s["id"] for s in must("GET", "/api/servers", token=tok)]
code, r = call("POST", "/api/admin/public-server", {"name": "Geral teste"}, token=A)
check(code == 403, f"só o dono do VYRON cria o servidor geral ({code})")
st = must("GET", "/api/admin/public-server", token=adm)
if st.get("exists"): must("DELETE", "/api/admin/public-server", token=adm, expect=204)
pub = must("POST", "/api/admin/public-server", {"name": "Geral teste", "owner": ""}, token=adm)
psid = pub.get("serverId")
check(pub.get("exists") is True and pub.get("inviteCode", "").startswith("geral-") and ((pub.get("iconUrl") or "").startswith("/media/icons/") or not has_web()), f"servidor geral criado com convite permanente e a imagem do VYRON ({pub})")   # (sem wwwroot no teste: sem a imagem)
pch = must("GET", f"/api/servers/{psid}/channels", token=adm)
check(sorted((c["name"], c["type"]) for c in pch) == [("Ausente", "Voice"), ("Geral", "Voice"), ("geral", "Text")], f"canais geral (texto), Geral (voz) e Ausente ({[(c['name'], c['type']) for c in pch]})")
code, _ = call("POST", "/api/admin/public-server", {"name": "Outro"}, token=adm)
check(code == 409, f"só um servidor geral por vez ({code})")
check(psid in ids_of(B), "o servidor geral aparece para todo mundo (entra sozinho)")
check(psid in ids_of(A), "o servidor geral aparece para outra conta também")
must("POST", f"/api/servers/{psid}/leave", token=B, expect=204)
check(psid not in ids_of(B), "quem sai do servidor geral não volta sozinho")
must("POST", "/api/invites/join", {"code": pub["inviteCode"]}, token=B)
check(psid in ids_of(B), "volta pelo convite permanente")
vp = must("GET", "/api/admin/voice-pins", token=adm)
check(isinstance(vp.get("nodes"), list) and isinstance(vp.get("pins"), list), f"lista de VPS fixas ({vp})")
code, r = call("PUT", f"/api/admin/voice-pins/{psid}", {"node": "nao-existe", "onDown": "unavailable"}, token=adm)
check(code == 400, f"VPS inexistente é recusada ({code} {str(r)[:60]})")
code, _ = call("PUT", f"/api/admin/voice-pins/{psid}", {"node": "", "onDown": "other"}, token=A)
check(code == 403, f"só a equipe fixa VPS de voz ({code})")
must("DELETE", "/api/admin/public-server", token=adm, expect=204)
check(psid not in ids_of(B) and not must("GET", "/api/admin/public-server", token=adm).get("exists"), "servidor geral encerrado some para todos")

# v7.11: página inicial para buscadores e IAs (não redireciona mais para /app/)
def raw(path):
    try:
        with urllib.request.urlopen(urllib.request.Request(BASE + path, headers={"Accept": "text/html"}), timeout=10) as r: return r.status, r.read().decode("utf-8", "replace"), dict(r.headers)
    except urllib.error.HTTPError as e: return e.code, "", {}
code, html, hdr = raw("/")
if raw("/robots.txt")[0] == 404:
    print("pulado: este servidor de teste roda sem a pasta wwwroot")
    html = None
if html is not None:
  check(code == 200 and "<h1" in html and "application/ld+json" in html and "og:image" in html, f"página inicial com título, dados estruturados e prévia ({code})")
  check("script-src 'self'" in hdr.get("Content-Security-Policy", ""), "página inicial com a CSP das páginas (estilos e scripts do próprio site)")
  for pth, needle in [("/robots.txt", "Sitemap:"), ("/sitemap.xml", "<urlset"), ("/llms.txt", "# VYRON"), ("/site/site.css", ".hero")]:
    code, body, _ = raw(pth)
    check(code == 200 and needle in body, f"{pth} publicado ({code})")

print(f"\n{len(fails)} falha(s)")
sys.exit(1 if fails else 0)
