import json, threading, http.server, functools, sys, time
from playwright.sync_api import sync_playwright
ROOT = sys.argv[1]
# v6.55: como o app, embute phonecam.js e relief.js na página (se estiverem junto) — sem eles a página nem abre
import os
for page in ("room.html", "call.html"):
    fp = os.path.join(ROOT, page)
    if not os.path.exists(fp): continue
    html = open(fp, encoding="utf-8").read()
    for mark, js in (("/*VYPHONECAM*/", "phonecam.js"), ("/*VYRELIEF*/", "relief.js")):
        jp = os.path.join(ROOT, js)
        if mark in html and os.path.exists(jp): html = html.replace(mark, open(jp, encoding="utf-8").read())
    open(fp, "w", encoding="utf-8").write(html)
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

    # ── room.html (v6.55): tela nativa de outra pessoa ("u2_bia.tela") e "só a tela no meio" ──
    pg = ctx.new_page(); pg.add_init_script(WEBVIEW)
    pg.goto("http://127.0.0.1:8765/room.html"); pg.wait_for_timeout(200)
    pg.evaluate("d => window.__send(d)", dict(INIT, video=True, native=True)); pg.wait_for_timeout(1200)
    pg.evaluate("""() => {
      const R = window.__mock.rooms[0], S = LivekitClient.Track.Source;
      const mk = (identity, name) => ({ identity, name, metadata: "", isMicrophoneEnabled: true, trackPublications: new Map(),
        getTrackPublication(src) { for (const x of this.trackPublications.values()) if (x.source === src) return x; return undefined; } });
      const bia = mk("u2_bia", "Bia"), tela = mk("u2_bia.tela", "Bia (tela)"), caio = mk("u3_caio", "Caio");
      R.remoteParticipants.set(caio.identity, caio); R.emit("pc", caio);
      window.__subs = [];
      const pub = { source: S.ScreenShare, trackName: "tela", isMuted: false, isSubscribed: false, setSubscribed(on) { window.__subs.push(on); this.isSubscribed = on; this.track = on ? {} : null; } };
      window.__lowSubs = [];
      const low = { source: S.ScreenShare, trackName: "tela-leve", isMuted: false, isSubscribed: false, setSubscribed(on) { window.__lowSubs.push(on); this.isSubscribed = on; this.track = on ? {} : null; } };
      tela.trackPublications.set("tv", pub); tela.trackPublications.set("tl", low);
      window.__pubs = { pub, low };
      R.remoteParticipants.set(bia.identity, bia); R.emit("pc", bia);
      R.remoteParticipants.set(tela.identity, tela); R.emit("pc", tela); R.emit("tp", pub, tela); R.emit("tp", low, tela);
      window.__tela = tela;
    }""")
    pg.wait_for_timeout(150)
    check(pg.locator('.tile.screen[data-sid="u2_bia"]').count() == 1, "room: tela nativa aparece como 'Tela de Bia' (chave da própria pessoa)")
    check(pg.locator('.tile:not(.screen)[data-id="u2_bia.tela"]').count() == 0, "room: a tela nativa não vira um quadradinho de pessoa")
    check("sharing" in (pg.get_attribute("#app", "class") or ""), "room: com tela no ar, a sala entra no modo 'só a tela'")
    check(not pg.locator('.tile[data-id="u2_bia"]').is_visible(), "room: o quadradinho de voz da Bia some do meio enquanto ela transmite")
    check(pg.locator('.tile[data-id="u3_caio"]').is_visible() and pg.locator('.tile[data-id="u1_ana"]').is_visible(), "room: os quadradinhos de quem não transmite continuam (v6.56)")
    check(not pg.evaluate("window.__pubs.pub.isSubscribed || window.__pubs.low.isSubscribed"), "room: a tela nativa não é recebida antes de clicar em Assistir")
    pg.evaluate("localStorage.removeItem('vyScreenLayer')")
    pg.click('.tile.screen[data-sid="u2_bia"] .watch button'); pg.wait_for_timeout(100)
    check(pg.evaluate("window.__pubs.pub.isSubscribed && !window.__pubs.low.isSubscribed"), "room: Assistir recebe a camada normal da tela nativa (….tela)")
    lb = pg.locator('.tile.screen[data-sid="u2_bia"] [data-a="layer"]')
    check(lb.count() == 1 and "automática" in lb.inner_text(), "room (v6.58): botão 'Qualidade: automática' aparece quando há camada leve")
    pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-a=\"layer\"]').click()"); pg.wait_for_timeout(50)
    pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-a=\"layer\"]').click()"); pg.wait_for_timeout(50)
    check(pg.evaluate("window.__pubs.low.isSubscribed && !window.__pubs.pub.isSubscribed"), "room (v6.58): escolhendo 'leve' recebe só a camada leve")
    check("leve" in lb.inner_text(), "room (v6.58): o botão mostra 'leve'")
    pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-a=\"layer\"]').click()"); pg.wait_for_timeout(50)   # volta para automática
    check(pg.evaluate("window.__pubs.pub.isSubscribed && !window.__pubs.low.isSubscribed"), "room (v6.58): voltando para 'automática' recebe a normal de novo")
    check(any(x.get("identity") == "u2_bia" and x.get("on") for x in posts(pg, "watch")), "room: o app é avisado de que você assiste a Bia")
    pg.evaluate("() => { const R = window.__mock.rooms[0]; R.remoteParticipants.delete('u2_bia.tela'); R.emit('pd', window.__tela); }"); pg.wait_for_timeout(100)
    check(pg.locator('.tile.screen').count() == 0 and "sharing" not in (pg.get_attribute("#app", "class") or ""), "room: a tela nativa saiu → a sala volta a mostrar todos")
    check(pg.locator('.tile[data-id="u2_bia"]').is_visible(), "room: a Bia continua na sala (só a tela saiu)")
    pg.click("#bScreen"); pg.wait_for_timeout(100)
    check(len(posts(pg, "nativeScreen")) == 1, "room: 'Compartilhar tela' pede a tela nativa ao app")
    pg.evaluate("window.__send({type:'nativeShare', on:true, audio:false, hmon:'123'})"); pg.wait_for_timeout(100)
    med = posts(pg, "media")
    check(med and med[-1].get("native") is True and "on" in (pg.get_attribute("#bScreen", "class") or ""), "room: tela nativa no ar → botão ligado e o app avisado")
    # a sua tela nativa publicada ("u1_ana.tela"): bloco "Sua tela" com aviso no lugar da imagem, sem receber a própria tela
    pg.evaluate("""() => {
      const R = window.__mock.rooms[0], S = LivekitClient.Track.Source;
      const t = { identity: "u1_ana.tela", name: "Ana (tela)", metadata: "", isMicrophoneEnabled: false, trackPublications: new Map(),
        getTrackPublication(src) { for (const x of this.trackPublications.values()) if (x.source === src) return x; } };
      window.__mySubs = [];
      const pub = { source: S.ScreenShare, isMuted: false, isSubscribed: false, setSubscribed(on) { window.__mySubs.push(on); this.isSubscribed = on; } };
      t.trackPublications.set("v", pub); R.remoteParticipants.set(t.identity, t); R.emit("pc", t); R.emit("tp", pub, t);
    }""")
    pg.wait_for_timeout(100)
    mine = pg.locator('.tile.screen.mine[data-sid="u1_ana"]')
    check(mine.count() == 1 and "Você está transmitindo" in mine.inner_text(), "room: a sua tela nativa mostra 'Você está transmitindo' (não fica uma tela preta sem explicação)")
    check(pg.evaluate("window.__mySubs") == [False], "room: a própria tela nativa não é recebida sem pedir")
    check(not pg.locator('.tile[data-id="u1_ana"]').is_visible(), "room: o seu quadradinho de voz dá lugar ao da sua transmissão")
    pg.evaluate("document.querySelector('.tile.screen.mine .mynative button').click()"); pg.wait_for_timeout(50)
    check(pg.evaluate("window.__mySubs")[-1] is True, "room: 'Ver como os outros veem' recebe a própria tela")
    pg.evaluate("document.querySelector('.tile.screen.mine [data-a=\"aud\"]').click()"); pg.wait_for_timeout(300)
    check(any(x.get("on") and x.get("hmon") == "123" for x in posts(pg, "screenAudio")), "room: o botão do som funciona na tela nativa (som do monitor transmitido)")
    pg.click("#bScreen"); pg.wait_for_timeout(100)
    check(len(posts(pg, "stopNative")) == 1, "room: clicar de novo para a tela nativa")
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
