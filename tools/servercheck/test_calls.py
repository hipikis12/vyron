#!/usr/bin/env python3
"""v7.39 — central de chamadas, testada no servidor de verdade pelo tempo real (SignalR, JSON).
Uso: python3 test_calls.py http://127.0.0.1:5199   (roda depois do test_friends.py: a conta "talice" é a administradora)
A mesma conta conectada em vários aparelhos ao mesmo tempo (web, celular e um app antigo):
toca em todos • "tocando no celular" para quem liga • só um aparelho atende (os outros param: "atendida no celular") •
sinais só para o aparelho que atendeu • "bye" de outro aparelho não derruba • reconectar no meio da chamada •
➕ chamar mais gente (só amigos) e a chamada vira grupo • recusar • desistir antes de atenderem = "chamada perdida" na conversa •
app antigo ligando (RingDirect) entra na central • painel /admin › Chamadas com o motivo do fim."""
import hashlib, json, sys, threading, time, urllib.error, urllib.request
import websocket   # pip: websocket-client

BASE = sys.argv[1].rstrip("/")
PW = "Senha-Forte-Teste-123!"
RS = "\x1e"
fails = []

def call(method, path, body=None, token=None):
    if method != "GET": time.sleep(0.6)
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json"); req.add_header("X-Vyron-Version", "7.39.0")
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
    print(("ok   " if cond else "::error::FAIL ") + msg, flush=True)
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

class Hub:
    """Uma conexão do tempo real (um "aparelho")."""
    def __init__(self, token, name):
        self.name, self.events, self.results, self.lock, self.inv = name, [], {}, threading.Condition(), 0
        req = urllib.request.Request(BASE + "/hubs/chat/negotiate?negotiateVersion=1", data=b"", method="POST")
        req.add_header("Authorization", "Bearer " + token)
        with urllib.request.urlopen(req, timeout=20) as r: neg = json.loads(r.read().decode())
        url = BASE.replace("http", "ws", 1) + "/hubs/chat?id=" + neg["connectionToken"] + "&access_token=" + token
        self.ws = websocket.create_connection(url, timeout=20)
        self.ws.send(json.dumps({"protocol": "json", "version": 1}) + RS)
        self.ws.recv()   # resposta do aperto de mão
        self.alive = True
        threading.Thread(target=self._loop, daemon=True).start()
    def _loop(self):
        buf = ""
        while self.alive:
            try: buf += self.ws.recv()
            except Exception: break
            while RS in buf:
                raw, buf = buf.split(RS, 1)
                if not raw: continue
                m = json.loads(raw)
                with self.lock:
                    if m.get("type") == 1: self.events.append((m["target"], m.get("arguments", [])))
                    elif m.get("type") == 3: self.results[m["invocationId"]] = m
                    elif m.get("type") == 7: self.alive = False
                    self.lock.notify_all()
    def invoke(self, target, *args, ok=True):
        with self.lock: self.inv += 1; iid = str(self.inv)
        self.ws.send(json.dumps({"type": 1, "invocationId": iid, "target": target, "arguments": list(args)}) + RS)
        with self.lock:
            self.lock.wait_for(lambda: iid in self.results, timeout=15)
            r = self.results.pop(iid, None)
        if r is None: raise SystemExit(f"::error::{self.name}: {target} sem resposta")
        if ok and r.get("error"): raise SystemExit(f"::error::{self.name}: {target} → {r['error']}")
        return r if not ok else r.get("result")
    def wait(self, target, pred=lambda a: True, timeout=6):
        end = time.time() + timeout
        with self.lock:
            while True:
                for i, (t, a) in enumerate(self.events):
                    if t == target and pred(a): self.events.pop(i); return a
                left = end - time.time()
                if left <= 0: return None
                self.lock.wait(left)
    def has(self, target, pred=lambda a: True, wait=1.5):
        return self.wait(target, pred, wait) is not None
    def clear(self):
        with self.lock: self.events.clear()
    def close(self):
        self.alive = False
        try: self.ws.close()
        except Exception: pass

for _ in range(60):
    try: urllib.request.urlopen(BASE + "/api/config", timeout=3); break
    except urllib.error.HTTPError: break
    except Exception: time.sleep(1)
else: raise SystemExit("::error::o servidor não subiu")

U = {}
for n in ["cham1", "cham2", "cham3"]:
    r = must("POST", "/api/auth/register", {"username": "t" + n, "password": PW, "acceptTerms": True, "pow": solve_pow()})
    U[n] = {"id": r["userId"], "t": r["token"]}
A, B, C = U["cham1"], U["cham2"], U["cham3"]
conv = must("POST", f"/api/social/dms/with/{B['id']}", token=A["t"])["id"]
# A e C amigos (só amigos podem ser chamados para a chamada em grupo)
must("POST", "/api/social/friends/request", {"userId": C["id"]}, token=A["t"])
rid = next(p["id"] for p in must("GET", "/api/social/friends/pending", token=C["t"]) if p["userId"] == A["id"])
must("POST", f"/api/social/friends/{rid}/action", {"action": "accept"}, token=C["t"])

a1 = Hub(A["t"], "A-web"); a1.invoke("CallsHello", "web")
b_web = Hub(B["t"], "B-web"); b_web.invoke("CallsHello", "web")
b_cel = Hub(B["t"], "B-celular"); b_cel.invoke("CallsHello", "android")
b_old = Hub(B["t"], "B-app-antigo")   # não chama CallsHello: entende só DirectRing/CallSignal
c1 = Hub(C["t"], "C-web"); c1.invoke("CallsHello", "web")

# ── 1) liga: toca em todos os aparelhos ──
r = a1.invoke("CallStart", conv, False, "web")
cid = r["call"]["callId"]
check(r["devices"] == 3, f"quem liga sabe quantos aparelhos receberam ({r['devices']})")
check(b_web.has("CallRing", lambda a: a[0]["callId"] == cid) and b_cel.has("CallRing", lambda a: a[0]["callId"] == cid), "toca na web e no celular (CallRing)")
check(b_old.has("DirectRing", lambda a: a[0] == conv and a[3] is True), "toca também no app antigo (DirectRing)")
b_cel.invoke("CallRinging", cid)
up = a1.wait("CallUpdate", lambda a: a[0]["callId"] == cid and any("android" in m.get("ringingOn", []) for m in a[0]["members"]))
check(up is not None, "quem liga vê \"tocando no celular\"")

# ── 2) atende no celular: os outros param ──
r = b_cel.invoke("CallAnswer", cid, "android")
check(r["ok"] is True, "atendeu no celular")
e = b_web.wait("CallEnded", lambda a: a[0]["callId"] == cid)
check(e is not None and e[0]["reason"] == "elsewhere" and e[0]["device"] == "android", f"a web para de tocar: \"atendida no celular\" ({e})")
check(b_old.has("DirectRing", lambda a: a[0] == conv and a[3] is False), "o app antigo para de tocar")
check(a1.has("CallUpdate", lambda a: a[0]["callId"] == cid and a[0]["state"] == "active"), "quem liga vê a chamada atendida")
r = b_web.invoke("CallAnswer", cid, "web")
check(r["ok"] is False and r["reason"] == "elsewhere:android", f"atender em outro aparelho depois: recusado com o motivo ({r})")

# ── 3) sinais só para o aparelho que atendeu ──
b_web.clear(); b_old.clear(); b_cel.clear()
a1.invoke("CallSignal", conv, "offer", json.dumps({"sid": "x", "sdp": "v=0"}))
check(b_cel.has("CallSignal", lambda a: a[2] == "offer"), "a oferta chega no celular (que atendeu)")
check(not b_web.has("CallSignal", wait=1.0) and not b_old.has("CallSignal", wait=0.5), "a oferta NÃO vai para os outros aparelhos")
b_cel.invoke("CallSignal", conv, "answer", json.dumps({"sid": "x", "sdp": "v=0"}))
check(a1.has("CallSignal", lambda a: a[2] == "answer"), "a resposta volta para quem ligou")
# um "bye" de outro aparelho da mesma pessoa não derruba a chamada (antes derrubava)
a1.clear()
b_web.invoke("CallSignal", conv, "bye", json.dumps({"sid": ""}))
check(not a1.has("CallSignal", lambda a: a[2] == "bye", wait=1.0) and not a1.has("CallEnded", wait=0.5), "\"bye\" de outro aparelho é ignorado (a ligação não cai)")

# ── 4) o celular reconecta (conexão nova) no meio da chamada ──
b_cel.close(); time.sleep(0.8)
b_cel2 = Hub(B["t"], "B-celular-2")
h = b_cel2.invoke("CallsHello", "android")
check(h["active"] is not None and h["active"]["callId"] == cid, "ao reconectar, o aparelho sabe da chamada em andamento")
b_cel2.invoke("CallResume", cid)
a1.invoke("CallSignal", conv, "ice", json.dumps({"sid": "x", "candidate": {"candidate": "c"}}))
check(b_cel2.has("CallSignal", lambda a: a[2] == "ice"), "os sinais seguem para a conexão nova")

# ── 5) ➕ chamar mais gente: só amigos; vira grupo ──
r = a1.invoke("CallInvite", cid, [C["id"]])
check(r["added"] and not r["skipped"], f"chamou um amigo ({r['added']}, {r['skipped']})")
ring = c1.wait("CallRing", lambda a: a[0]["callId"] == cid)
check(ring is not None and ring[0]["group"] is True and ring[0]["fromUserId"] == A["id"], "o amigo recebe o toque da chamada em grupo")
check(a1.has("CallUpdate", lambda a: a[0]["callId"] == cid and a[0]["mode"] == "room") and b_cel2.has("CallUpdate", lambda a: a[0]["callId"] == cid and a[0]["mode"] == "room"),
      "quem está na chamada vê que virou grupo (sala na VPS de voz)")
r = c1.invoke("CallRoom", cid, ok=False)
check(r.get("error") and "Atenda" in r["error"], f"passe da sala só para quem atendeu ({r.get('error')})")
r = b_cel2.invoke("CallInvite", cid, [A["id"], 999999])
check(not r["added"], "não chama quem não é amigo nem quem já está na chamada")
c1.invoke("CallDecline", cid)
check(a1.has("CallUpdate", lambda a: a[0]["callId"] == cid and any(m["userId"] == C["id"] and m["state"] == "declined" for m in a[0]["members"])), "recusou: os outros veem")

# ── 6) desligar acaba a chamada para todos e fica registrada ──
a1.invoke("CallHangup", cid, "teste")
e = b_cel2.wait("CallEnded", lambda a: a[0]["callId"] == cid)
check(e is not None and e[0]["reason"] == "hangup", f"o outro lado recebe o fim ({e})")
time.sleep(0.8)
msgs = must("GET", f"/api/social/dms/{conv}/messages", token=B["t"])
last = msgs[-1] if msgs else {}
check(last.get("type") == "Call" and "Chamada em grupo" in last.get("content", ""), f"a conversa registra a chamada ({last.get('content')})")

# ── 7) desistiu antes de atenderem = chamada perdida ──
for x in (a1, b_web, b_cel2, b_old): x.clear()
time.sleep(3.2)
cid2 = a1.invoke("CallStart", conv, True, "web")["call"]["callId"]
check(b_web.has("CallRing", lambda a: a[0]["callId"] == cid2 and a[0]["video"] is True), "chamada de vídeo toca")
a1.invoke("CallHangup", cid2, "desistiu")
e = b_web.wait("CallEnded", lambda a: a[0]["callId"] == cid2)
check(e is not None and e[0]["reason"] == "canceled", f"quem estava tocando para ({e})")
check(b_old.has("DirectRing", lambda a: a[0] == conv and a[3] is False), "o app antigo também para")
check(b_web.has("DirectNotification", lambda a: "perdida" in a[0].get("preview", a[0].get("Preview", ""))), "aviso de chamada perdida")
time.sleep(0.5)
last = must("GET", f"/api/social/dms/{conv}/messages", token=B["t"])[-1]
check(last["type"] == "Call" and "perdida" in last["content"], f"\"📞 Chamada de vídeo perdida\" na conversa ({last['content']})")

# ── 8) recusar vale para todos ──
time.sleep(3.2)
cid3 = a1.invoke("CallStart", conv, False, "web")["call"]["callId"]
b_cel2.wait("CallRing", lambda a: a[0]["callId"] == cid3)
b_cel2.invoke("CallDecline", cid3)
e = a1.wait("CallEnded", lambda a: a[0]["callId"] == cid3)
check(e is not None and e[0]["reason"] == "declined", f"quem liga recebe \"recusou\" ({e})")
check(b_web.has("CallEnded", lambda a: a[0]["callId"] == cid3), "a web também para de tocar")

# ── 8b) v7.42: app Android FECHADO — o aviso confirma "tocando no celular" e recusa direto pela API ──
time.sleep(3.2)
for x in (a1, b_web, b_cel2, b_old): x.clear()
cid5 = a1.invoke("CallStart", conv, False, "web")["call"]["callId"]
must("POST", f"/api/calls/{cid5}/ringing", {"device": "android"}, token=B["t"])
check(a1.has("CallUpdate", lambda a: a[0]["callId"] == cid5 and any("android" in m.get("ringingOn", []) for m in a[0]["members"]), wait=4), "app fechado: quem liga vê \"tocando no celular\"")
must("POST", f"/api/calls/{cid5}/decline", {"device": "android"}, token=B["t"])
e = a1.wait("CallEnded", lambda a: a[0]["callId"] == cid5)
check(e is not None and e[0]["reason"] == "declined", f"app fechado: Recusar no aviso vale na hora ({e})")
check(b_web.has("CallEnded", lambda a: a[0]["callId"] == cid5), "app fechado: os outros aparelhos param de tocar")
code, _ = call("POST", "/api/calls/zz/decline", {"device": "android"}, token=B["t"])
check(code == 400, f"id de chamada inválido recusado ({code})")
code, _ = call("POST", f"/api/calls/{cid5}/decline", {"device": "android"})
check(code in (401, 403), f"sem login não mexe na chamada ({code})")
r = must("POST", "/api/calls/test?delay=0", token=B["t"])
check(r["sent"] is False and "avisos" in r["reason"], f"testar chamada sem os avisos do app ligados explica o que falta ({r})")

# ── 9) app antigo ligando (RingDirect) entra na central ──
time.sleep(3.2)
for x in (a1, b_web, b_cel2, b_old): x.clear()
b_old.invoke("RingDirect", conv, True)
ring = a1.wait("CallRing", lambda a: a[0]["conversationId"] == conv and a[0]["fromUserId"] == B["id"])
check(ring is not None, "ligação do app antigo toca na web nova (CallRing)")
cid4 = ring[0]["callId"] if ring else ""
r = a1.invoke("CallAnswer", cid4, "web")
check(r["ok"] is True, "atendeu a ligação do app antigo")
a1.invoke("CallSignal", conv, "hello", json.dumps({"sid": ""}))
check(b_old.has("CallSignal", lambda a: a[2] == "hello"), "o app antigo recebe os sinais")
b_old.invoke("CallSignal", conv, "bye", json.dumps({"sid": ""}))
e = a1.wait("CallEnded", lambda a: a[0]["callId"] == cid4)
check(e is not None and e[0]["reason"] == "hangup", "o app antigo desligou: a web recebe o fim")

# ── 10) painel do admin ──
adm = must("POST", "/api/auth/login", {"username": "talice", "password": PW})["token"]
call("POST", "/api/admin/unlock", {"password": PW}, token=adm)
code, d = call("GET", "/api/admin/calls", token=adm)
check(code == 200 and len(d["recent"]) >= 4 and all(c["reasonText"] for c in d["recent"]), f"painel: chamadas com o motivo do fim ({code})")
check(any("atendeu no celular" in " ".join(c["log"]) for c in d["recent"]), "painel: passo a passo (\"atendeu no celular\")")
code, _ = call("GET", "/api/admin/calls", token=A["t"])
check(code in (401, 403), f"só a equipe vê as chamadas ({code})")

# ── 11) v7.44: o app Android abre direto no VYRON (sem a página de apresentação do site) ──
class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k): return None
op = urllib.request.build_opener(NoRedirect)
def head_of(ua):
    req = urllib.request.Request(BASE + "/"); req.add_header("User-Agent", ua)
    try:
        with op.open(req, timeout=10) as r: return r.status, r.headers.get("Location")
    except urllib.error.HTTPError as e: return e.code, e.headers.get("Location")
code, loc = head_of("Mozilla/5.0 (Linux; Android 14; wv) Chrome/131 VYRON-Android/7.44")
check(code in (301, 302) and loc and loc.endswith("/app/"), f"app Android: / vai direto para /app/ ({code} {loc})")
# (navegador comum: no teste não há a página do site no wwwroot, então "/" já manda para /app/ de qualquer jeito)

# ── 12) v7.52: "native=1" (app Android antigo) não é mais "Valor inválido em native" ──
for q in ("1", "true"):
    code, r = call("GET", f"/api/voice/channels/1/connect?native={q}", token=A["t"])
    check(code != 400 or "native" not in str(r), f"sala de voz com native={q} aceita o pedido ({code} {str(r)[:80]})")

for x in (a1, b_web, b_cel2, b_old, c1): x.close()
if fails: raise SystemExit(f"::error::{len(fails)} falha(s) nas chamadas")
print("chamadas ok")
