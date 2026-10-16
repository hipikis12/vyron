import json, threading, http.server, functools, sys, time
from playwright.sync_api import sync_playwright
ROOT = sys.argv[1]
class Q(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8765), functools.partial(Q, directory=ROOT))
threading.Thread(target=srv.serve_forever, daemon=True).start()

WEBVIEW = """
window.__posts = [];
window.__listeners = [];
window.chrome = window.chrome || {};
window.chrome.webview = {
  postMessage: o => window.__posts.push(JSON.parse(JSON.stringify(o))),
  addEventListener: (t, f) => window.__listeners.push(f),
};
window.__send = d => window.__listeners.forEach(f => f({ data: d }));
"""
fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond: fails += 1

def posts(page, t=None): return [p for p in page.evaluate("window.__posts") if t is None or p.get("type") == t]

with sync_playwright() as p:
    b = p.chromium.launch(args=["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream", "--autoplay-policy=no-user-gesture-required"])
    ctx = b.new_context(permissions=["microphone", "camera"])
    INIT = {"type": "init", "me": {"id": 1, "name": "Ana", "identity": "u1_ana", "avatar": None}, "url": "wss://x", "token": "t",
            "settings": {"ai": False, "gate": True}, "muted": False, "deaf": False, "serverMute": False, "serverDeaf": False,
            "ice": [{"urls": ["stun:stun.l.google.com:19302"]}, {"urls": ["turn:vps:3478?transport=udp"], "username": "u", "credential": "c"}]}

    # ── room.html: conexão com TURN ──
    pg = ctx.new_page(); pg.add_init_script(WEBVIEW)
    pg.goto("http://127.0.0.1:8765/room.html"); pg.wait_for_timeout(300)
    check(len(posts(pg, "ready")) == 1, "room: página avisou ready")
    pg.evaluate("d => window.__send(d)", INIT); pg.wait_for_timeout(1500)
    opts = pg.evaluate("window.__mock.opts")
    check(opts and opts.get("rtcConfig", {}).get("iceServers") and len(opts["rtcConfig"]["iceServers"]) == 2, "room: TURN/STUN do servidor passados ao connect (rtcConfig.iceServers)")
    check(opts and opts.get("peerConnectionTimeout") == 20000, "room: tempo limite de conexão maior (20 s)")
    check(len(posts(pg, "connected")) == 1, "room: conectou")
    logs = [x["text"] for x in posts(pg, "log")]
    check(any("2 servidores ICE" in l for l in logs) and any("conectado em" in l for l in logs), "room: rastro de conexão enviado ao app: " + "; ".join(logs))
    # queda depois de conectada → disconnected com wasConnected
    pg.evaluate("window.__mock.rooms[0].emit('disc', 2)"); pg.wait_for_timeout(100)
    d = posts(pg, "disconnected")
    check(len(d) == 1 and d[0]["wasConnected"] and not d[0]["kicked"], "room: queda depois de conectado avisa o app (para entrar de novo)")
    check("entrando de novo" in pg.inner_text("#statusText"), "room: status mostra 'entrando de novo'")
    # erro de JS vai para o app
    pg.evaluate("setTimeout(() => { throw new Error('boom-teste') }, 0)"); pg.wait_for_timeout(100)
    pg.evaluate("setTimeout(() => { Promise.reject(new Error('promessa-teste')) }, 0)"); pg.wait_for_timeout(100)
    js = posts(pg, "jsError")
    check(any(j["message"].endswith("boom-teste") and j["kind"] == "error" for j in js), "room: erro de JS enviado (window.onerror)")
    check(any("promessa-teste" in j["message"] and j["kind"] == "promise" for j in js), "room: promessa rejeitada enviada")
    pg.close()

    # ── room.html: saída pedida não vira queda ──
    pg = ctx.new_page(); pg.add_init_script(WEBVIEW)
    pg.goto("http://127.0.0.1:8765/room.html"); pg.wait_for_timeout(200)
    pg.evaluate("d => window.__send(d)", INIT); pg.wait_for_timeout(1200)
    pg.evaluate("window.__send({type:'leave'})"); pg.wait_for_timeout(200)
    check(len(posts(pg, "disconnected")) == 0, "room: 'leave' (troca de modo/sair) não é tratado como queda")
    pg.close()

    # ── room.html: servidor de mídia inalcançável ──
    pg = ctx.new_page(); pg.add_init_script(WEBVIEW); pg.add_init_script("window.__mock = { mode: 'fail', opts: null, rooms: [] };")
    pg.goto("http://127.0.0.1:8765/room.html"); pg.wait_for_timeout(200)
    pg.evaluate("d => window.__send(d)", INIT); pg.wait_for_timeout(1200)
    f = posts(pg, "failed")
    check(len(f) == 1 and "pc connection" in f[0]["message"], "room: falha de conexão avisada uma vez (o app pede o Tencent)")
    check(len(posts(pg, "disconnected")) == 0, "room: falha ao entrar não dispara também 'disconnected' (sem tratamento duplo)")
    check("trocando de servidor" in pg.inner_text("#statusText"), "room: status explica a troca de servidor")
    pg.close()

    # ── call.html: qualidade da tela ──
    pg = ctx.new_page(); pg.add_init_script(WEBVIEW)
    pg.add_init_script("""
      window.__dm = []; window.__ac = []; window.__sp = [];
      navigator.mediaDevices.getDisplayMedia = async c => { window.__dm.push(c); const cv = document.createElement('canvas'); cv.width = 640; cv.height = 360;
        const s = cv.captureStream(30); const ctx = cv.getContext('2d'); setInterval(() => { ctx.fillStyle = '#'+Math.floor(Math.random()*16777215).toString(16); ctx.fillRect(0,0,640,360); }, 50); return s; };
      const ac = MediaStreamTrack.prototype.applyConstraints; MediaStreamTrack.prototype.applyConstraints = function (c) { window.__ac.push(c); return ac.call(this, c).catch(() => {}); };
      const sp = RTCRtpSender.prototype.setParameters; RTCRtpSender.prototype.setParameters = function (p) { if (this.track && this.track.kind === 'video') window.__sp.push(p.encodings && p.encodings[0] && p.encodings[0].maxBitrate); return sp.call(this, p); };
    """)
    pg.goto("http://127.0.0.1:8765/call.html"); pg.wait_for_timeout(300)
    QUALS = [{"id": "540p30", "label": "540p • 30 fps", "hint": "Internet fraca"}, {"id": "720p30", "label": "720p • 30 fps", "hint": "Padrão"}, {"id": "1080p30", "label": "1080p • 30 fps", "hint": "Full HD"}]
    q1080 = {"id": "1080p30", "w": 1920, "h": 1080, "fps": 30, "kbps": 4500}
    pg.evaluate("d => window.__send(d)", {"type": "init", "me": {"id": 1, "name": "Ana"}, "peer": {"id": 2, "name": "Bia"}, "ice": [], "settings": {"ai": False, "quality": q1080},
                                         "qualities": QUALS, "muted": False, "deaf": False, "relayOnly": False})
    pg.wait_for_timeout(800)
    pg.click("#bScreen"); pg.wait_for_timeout(1000)
    dm = pg.evaluate("window.__dm")
    check(len(dm) == 1 and dm[0]["video"]["width"]["max"] == 1920 and dm[0]["video"]["frameRate"]["max"] == 30, "call: getDisplayMedia pede 1920x1080 a 30 fps: " + json.dumps(dm[0]["video"] if dm else None))
    sp = pg.evaluate("window.__sp")
    check(4500000 in sp, f"call: limite de envio da tela = 4,5 Mbps em 1080p30 (setParameters: {sp})")
    pg.click("#bQuality"); pg.wait_for_timeout(200)
    items = pg.locator("#qmenu .qi")
    check(items.count() == 3 and "sel" in (items.nth(2).get_attribute("class") or ""), "call: menu de qualidade com a atual marcada")
    items.nth(0).click(); pg.wait_for_timeout(100)
    sq = posts(pg, "screenQuality")
    check(len(sq) == 1 and sq[0]["id"] == "540p30", "call: escolher 540p avisa o app (que salva e devolve)")
    q540 = {"id": "540p30", "w": 960, "h": 540, "fps": 30, "kbps": 1200}
    pg.evaluate("d => window.__send(d)", {"type": "settings", "settings": {"quality": q540}}); pg.wait_for_timeout(600)
    ac = pg.evaluate("window.__ac")
    check(any(c.get("width", {}).get("max") == 960 for c in ac), "call: transmissão no ar muda para 960x540 (applyConstraints)")
    check(1200000 in pg.evaluate("window.__sp"), "call: limite de envio passa para 1,2 Mbps")
    check("540p" in pg.inner_text("#toast"), "call: aviso 'Transmitindo em 540p'")
    pg.close()
    b.close()
srv.shutdown()
print("\n" + ("TUDO OK" if fails == 0 else f"{fails} FALHA(S)"))
sys.exit(1 if fails else 0)
