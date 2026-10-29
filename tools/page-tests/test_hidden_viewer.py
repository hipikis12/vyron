# v6.96 — voz nativa: a página do app assiste a sala ESCONDIDA ("u1_ana.app") enquanto o app fala como "u1_ana".
# Confere no LiveKit de verdade (livekit-server --dev) com o LiveKit do navegador, usando os MESMOS direitos dos passes
# do servidor (LiveKitService.JoinToken / ViewerToken):
#   • quem está na sala (Bruno) não vê a espectadora escondida — só a Ana;
#   • a espectadora vê a Ana e o Bruno, recebe a câmera da Ana e o vídeo, e NÃO publica nada;
#   • sem pedir, a espectadora não recebe o som (a voz toca no app).
# Uso: python3 test_hidden_viewer.py <livekit-server> <livekit-client.umd.js>   (CHROMIUM_PATH opcional)
import base64, hashlib, hmac, http.server, functools, json, os, subprocess, sys, tempfile, threading, time
from playwright.sync_api import sync_playwright

LKS, LKJS = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2])
KEY, SECRET, ROOM = "devkey", "secret", "voz-1"

def b64(b): return base64.urlsafe_b64encode(b).rstrip(b"=").decode()
def token(identity, name, grant, hidden=False):
    now = int(time.time())
    g = dict(grant, room=ROOM, roomJoin=True, canPublishData=False, canUpdateOwnMetadata=False)
    if hidden: g["hidden"] = True
    payload = {"iss": KEY, "sub": identity, "name": name, "nbf": now - 10, "exp": now + 3600, "video": g}
    h = b64(json.dumps({"alg": "HS256", "typ": "JWT"}).encode()) + "." + b64(json.dumps(payload).encode())
    return h + "." + b64(hmac.new(SECRET.encode(), h.encode(), hashlib.sha256).digest())

MAIN = token("u1_ana", "Ana", {"canPublish": True, "canSubscribe": True, "canPublishSources": ["microphone", "camera"]})
VIEW = token("u1_ana.app", "Ana", {"canPublish": False, "canSubscribe": True, "canPublishSources": []}, hidden=True)
BOB = token("u2_bob", "Bruno", {"canPublish": True, "canSubscribe": True, "canPublishSources": ["microphone"]})

d = tempfile.mkdtemp()
open(os.path.join(d, "lk.js"), "wb").write(open(LKJS, "rb").read())
open(os.path.join(d, "index.html"), "w").write('<!doctype html><meta charset="utf-8"><script src="lk.js"></script><body>sala</body>')
class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8781), functools.partial(H, directory=d))
threading.Thread(target=srv.serve_forever, daemon=True).start()

lk = subprocess.Popen([LKS, "--dev", "--bind", "127.0.0.1", "--node-ip", "127.0.0.1", "--port", "7880"], stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT)
time.sleep(3)

fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Voz nativa (espectadora escondida)::" + msg, flush=True)

JOIN = """async ([tok, pub, auto]) => {
  const LK = window.LivekitClient;
  const room = window.room = new LK.Room({ adaptiveStream: false, dynacast: false });
  window.got = []; window.pubErr = "";
  room.on(LK.RoomEvent.TrackSubscribed, (t, p, who) => window.got.push(who.identity + ":" + t.kind + ":" + p.source));
  room.on(LK.RoomEvent.TrackPublished, (p, who) => { if (p.source === "camera") p.setSubscribed(true); });
  await room.connect("ws://127.0.0.1:7880", tok, { autoSubscribe: auto });
  for (const rp of room.remoteParticipants.values()) for (const p of rp.trackPublications.values()) if (p.source === "camera") p.setSubscribed(true);   // como o voice.js
  if (pub.includes("mic")) await room.localParticipant.setMicrophoneEnabled(true);
  if (pub.includes("cam")) await room.localParticipant.setCameraEnabled(true);
  if (pub.includes("try")) { try { await room.localParticipant.setMicrophoneEnabled(true); } catch (e) { window.pubErr = String(e && e.message || e); } }
  return room.localParticipant.identity;
}"""
PEOPLE = "() => [...room.remoteParticipants.keys()].sort()"

try:
    with sync_playwright() as p:
        kw = {"executable_path": os.environ["CHROMIUM_PATH"]} if os.environ.get("CHROMIUM_PATH") else {}
        b = p.chromium.launch(args=["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream", "--autoplay-policy=no-user-gesture-required"], **kw)
        pages = {}
        for who in ["ana", "bob", "viewer"]:
            c = b.new_context(permissions=["microphone", "camera"]); pg = c.new_page(); pg.goto("http://127.0.0.1:8781/"); pages[who] = pg
        pages["ana"].evaluate(JOIN, [MAIN, ["mic", "cam"], True])        # o app (voz nativa): microfone e câmera
        pages["bob"].evaluate(JOIN, [BOB, ["mic"], True])                # outra pessoa na sala
        pages["viewer"].evaluate(JOIN, [VIEW, ["try"], False])           # a página do app, escondida, sem assinar nada sozinha
        time.sleep(4)
        bob_sees, ana_sees, view_sees = (pages[k].evaluate(PEOPLE) for k in ["bob", "ana", "viewer"])
        check(bob_sees == ["u1_ana"], "Bruno vê só a Ana (a espectadora escondida não aparece): " + str(bob_sees))
        check(ana_sees == ["u2_bob"], "o app (Ana) não vê a própria espectadora: " + str(ana_sees))
        check(view_sees == ["u1_ana", "u2_bob"], "a espectadora vê a Ana e o Bruno: " + str(view_sees))
        got = pages["viewer"].evaluate("window.got")
        check("u1_ana:video:camera" in got, "a espectadora recebe a câmera da Ana (a sua imagem na tela do app): " + str(got))
        check(not any(":audio:" in g for g in got), "a espectadora não recebe som sem pedir (a voz toca no app): " + str(got))
        check(bool(pages["viewer"].evaluate("window.pubErr")) or pages["viewer"].evaluate("room.localParticipant.trackPublications.size") == 0,
              "a espectadora não consegue publicar nada")
        bob_got = pages["bob"].evaluate("window.got")
        check("u1_ana:audio:microphone" in bob_got, "o Bruno ouve a Ana (o microfone do app): " + str(bob_got))
        b.close()
finally:
    lk.terminate(); srv.shutdown()

if fails: sys.exit(1)
print("espectadora escondida ok")
