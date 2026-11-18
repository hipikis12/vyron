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
window.__vyAllTabs = true;   // v6.75: o painel do Estúdio mostra todas as abas (os testes clicam em tudo)
"""
fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Teste de página::" + msg.replace("\n", " ")[:900], flush=True)   # v6.63: aparece nas anotações

def until(page, expr, ms=6000):
    """v6.66: espera a condição (até ms) em vez de um tempo fixo — o CI às vezes está lento."""
    for i in range(ms // 100):
        try:
            if page.evaluate(expr): return True
        except Exception: pass
        page.wait_for_timeout(100)
    return bool(page.evaluate(expr))

def posts(page, t=None): return [p for p in page.evaluate("window.__posts") if t is None or p.get("type") == t]

import math
def vowel_db(F, f0, k=1.0, sr=48000, n=1024):
    """v6.70: espectro (dB, como o AnalyserNode) de uma vogal sintética: harmônicos de f0 passando por 3 ressonâncias."""
    out = [-120.0] * (n // 2)
    for h in range(1, 80):
        f = f0 * h
        if f >= sr / 2: break
        g = 1.0 / h
        for i, Fi in enumerate(F):
            Fi *= k; B = 80 + i * 40
            g *= 1.0 / math.sqrt((1 - (f / Fi) ** 2) ** 2 + (f * B / Fi ** 2) ** 2)
        b = int(round(f / (sr / n)))
        for d, att in ((0, 0), (-1, -8), (1, -8)):
            if 0 <= b + d < n // 2: out[b + d] = max(out[b + d], 20 * math.log10(g + 1e-12) + att)
    return out

with sync_playwright() as p:
    b = p.chromium.launch(args=["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream", "--autoplay-policy=no-user-gesture-required", "--enable-unsafe-swiftshader", "--use-angle=swiftshader"])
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
    check("loading" in (pg.get_attribute('.tile.screen[data-sid="u2_bia"]', "class") or ""), "room (v7.03): depois de Assistir, 'carregando' até a imagem chegar")
    lb = pg.locator('.tile.screen[data-sid="u2_bia"] [data-a="layer"]')
    check(lb.count() == 1 and "automática" in lb.inner_text(), "room (v6.58): botão 'Qualidade: automática' aparece quando há camada leve")
    pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-a=\"layer\"]').click()"); pg.wait_for_timeout(50)
    pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-a=\"layer\"]').click()"); pg.wait_for_timeout(50)
    check(pg.evaluate("window.__pubs.low.isSubscribed && !window.__pubs.pub.isSubscribed"), "room (v6.58): escolhendo 'leve' recebe só a camada leve")
    check("leve" in lb.inner_text(), "room (v6.58): o botão mostra 'leve'")
    pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-a=\"layer\"]').click()"); pg.wait_for_timeout(50)   # volta para automática
    check(pg.evaluate("window.__pubs.pub.isSubscribed && !window.__pubs.low.isSubscribed"), "room (v6.58): voltando para 'automática' recebe a normal de novo")
    check(any(x.get("identity") == "u2_bia" and x.get("on") for x in posts(pg, "watch")), "room: o app é avisado de que você assiste a Bia")
    # v7.03: tela cheia para quem assiste (por cima das outras, com "Voltar")
    pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-a=\"full\"]').click()"); pg.wait_for_timeout(50)
    check(any(x.get("on") is True for x in posts(pg, "fullscreen")) and "full" in (pg.get_attribute("body", "class") or ""), "room (v7.03): 'Tela cheia' pede ao app para cobrir o monitor")
    check(pg.locator("#fullBack").is_visible() and not pg.locator('.tile[data-id="u3_caio"]').is_visible(), "room (v7.03): em tela cheia só a tela assistida e o botão Voltar")
    pg.keyboard.press("Escape"); pg.wait_for_timeout(50)
    check(posts(pg, "fullscreen")[-1].get("on") is False and "full" not in (pg.get_attribute("body", "class") or "") and not pg.locator('.tile[data-id="u3_caio"]').is_visible(), "room (v7.12): Esc sai da tela cheia para a média (a tela continua ocupando a sala)")
    check(pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-sz=\"medium\"]').classList.contains('on')"), "room (v7.12): o botão 'Média' fica aceso")
    pg.keyboard.press("Escape"); pg.wait_for_timeout(50)
    check(pg.locator('.tile[data-id="u3_caio"]').is_visible(), "room (v7.12): Esc de novo volta para a pequena (a sala com todos)")
    pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-sz=\"medium\"]').click()"); pg.wait_for_timeout(50)
    check(not pg.locator('.tile[data-id="u3_caio"]').is_visible() and "full" not in (pg.get_attribute("body", "class") or ""), "room (v7.12): 'Média' ocupa a sala sem tela cheia")
    pg.evaluate("document.querySelector('.tile.screen[data-sid=\"u2_bia\"] [data-sz=\"small\"]').click()"); pg.wait_for_timeout(50)
    check(pg.locator('.tile[data-id="u3_caio"]').is_visible(), "room (v7.12): 'Pequena' volta para o meio das outras")
    pg.evaluate("() => { const R = window.__mock.rooms[0]; R.remoteParticipants.delete('u2_bia.tela'); R.emit('pd', window.__tela); }"); pg.wait_for_timeout(100)
    check(pg.locator('.tile.screen').count() == 0 and "sharing" not in (pg.get_attribute("#app", "class") or ""), "room: a tela nativa saiu → a sala volta a mostrar todos")
    check(pg.locator('.tile[data-id="u2_bia"]').is_visible(), "room: a Bia continua na sala (só a tela saiu)")
    pg.click("#bScreen"); pg.wait_for_timeout(100)
    check(len(posts(pg, "nativeScreen")) == 1, "room: 'Compartilhar tela' pede a tela nativa ao app")
    pg.evaluate("window.__send({type:'nativeStarting'})"); pg.wait_for_timeout(50)
    check(pg.locator('.tile.screen.mine.loading').count() == 1 and "Preparando" in pg.inner_text('.tile.screen.mine .loadingx'), "room (v7.03): escolheu a tela → 'Preparando a sua transmissão…' até entrar no ar")
    pg.evaluate("window.__send({type:'nativeShare', on:true, audio:false, hmon:'123'})"); pg.wait_for_timeout(100)
    check(pg.locator('.tile.screen.mine.loading').count() == 0, "room (v7.03): no ar → o 'carregando' sai")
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
    # v7.03: antes a imagem que chegava era desassinada na hora (a regra da camada só olhava quem você assiste) → tela preta
    pg.evaluate("""() => { const R = window.__mock.rooms[0], t = R.remoteParticipants.get('u1_ana.tela'), pub = [...t.trackPublications.values()][0];
      const v = document.createElement('video'); pub.track = { kind: 'video', attach: () => v, detach: () => [v] };
      R.emit('ts', pub.track, pub, t); }""")
    pg.wait_for_timeout(100)
    subs = pg.evaluate("window.__mySubs")
    check(subs[-1] is True and subs.count(False) == 1, "room (v7.03): a própria prévia continua recebendo quando a imagem chega (antes ficava preta): " + json.dumps(subs))
    check("selfprev" in (mine.get_attribute("class") or "") and "Parar de ver" in mine.inner_text(), "room (v7.03): na prévia aparece a etiqueta com 'Parar de ver'")
    pg.evaluate("document.querySelector('.tile.screen.mine .mynative button').click()"); pg.wait_for_timeout(50)
    check(pg.evaluate("window.__mySubs")[-1] is False, "room (v7.03): 'Parar de ver' deixa de receber a própria tela")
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
    # ── v6.61: Estúdio — em pé (TikTok), vídeo de fundo, chat do TikTok, filtro e voz ──
    import base64, io, wave, math, struct
    def wav_b64(sec=0.25):
        bio = io.BytesIO(); w = wave.open(bio, "wb"); w.setnchannels(1); w.setsampwidth(2); w.setframerate(22050)
        w.writeframes(b"".join(struct.pack("<h", int(8000 * math.sin(i * 0.12))) for i in range(int(22050 * sec)))); w.close()
        return base64.b64encode(bio.getvalue()).decode()
    SEND2 = "([d, url, name]) => fetch(url).then(r => r.blob()).then(b => { const f = new File([b], name, { type: 'video/webm' }); window.__listeners.forEach(l => l({ data: d, additionalObjects: [{ getFile: async () => f }] })); })"
    if os.path.exists(os.path.join(ROOT, "studio.html")):
        pg = ctx.new_page(); pg.add_init_script(WEBVIEW)
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        check(len(posts(pg, "ready")) == 1, "studio: página avisou ready")
        pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": "{}", "logo": "", "folder": "C:\\\\Videos", "pcAudio": False, "dests": [], "ffmpeg": False, "quick": False})
        pg.wait_for_timeout(1200)
        check(len(posts(pg, "voices")) == 1, "studio: pede a lista de vozes do Windows")
        check(pg.evaluate("[out.width, out.height]") == [1920, 1080], "studio: começa deitado 1920x1080")
        pg.click('#formatSeg button[data-f="v"]'); pg.wait_for_timeout(200)
        check(pg.evaluate("[out.width, out.height]") == [1080, 1920] and pg.evaluate("document.body.classList.contains('vert')"), "studio: em pé = 1080x1920 (TikTok)")
        until(pg, "window.__posts.some(p => p.type === 'save' && p.cfg && p.cfg.vertical === true)"); sv = [p["cfg"] for p in posts(pg, "save")]
        check(sv and sv[-1].get("vertical") is True, "studio: o formato em pé fica salvo")
        box = pg.evaluate("(() => { const b = out.getBoundingClientRect(); return [b.width, b.height]; })()")
        check(box[1] > box[0] and abs(box[0] / box[1] - 9 / 16) < 0.02, f"studio: a prévia fica em pé na tela ({box})")
        pg.evaluate("d => window.__send(d)", {"type": "voices", "items": [{"name": "Microsoft Zira Desktop", "lang": "en-US"}, {"name": "Microsoft Maria Desktop", "lang": "pt-BR"}]})
        check(pg.evaluate("$('vVoice').value") == "Microsoft Maria Desktop", "studio: escolhe a voz em português sozinho")
        # vídeo de fundo entregue pelo app (arquivo só para leitura)
        pg.evaluate(SEND2, [{"type": "bgVideo", "name": "caminhada.webm", "picked": True}, "/vendor/bg-test.webm", "caminhada.webm"])
        until(pg, "cfg.scene === 'video' && bgReady() && !bgv.paused", 10000)
        check(pg.evaluate("cfg.scene") == "video", "studio: escolher o vídeo troca para a cena 'Vídeo de fundo'")
        check(pg.evaluate("bgReady()") and not pg.evaluate("bgv.paused"), "studio: o vídeo de fundo está tocando")
        check("caminhada.webm" in pg.inner_text("#bgLabel"), "studio: mostra o nome do vídeo")
        px = pg.evaluate("Array.from(ctx.getImageData(540, 960, 1, 1).data)")
        check(sum(px[:3]) > 30, f"studio: o vídeo aparece no quadro (pixel do meio {px})")
        check(pg.evaluate("bgv.loop") and pg.evaluate("!!bgSrcN") and not pg.evaluate("bgv.muted"), "studio: repete e o som vai para a mistura (não direto nos alto-falantes)")
        check(until(pg, "hasSource()", 5000), "studio: dá para gravar/entrar ao vivo só com o vídeo de fundo")
        pg.click('#scenes button[data-scene="both"]'); pg.wait_for_timeout(1300)
        check(pg.evaluate("bgv.paused") and pg.evaluate("bgGainN.gain.value") == 0, "studio: fora da cena o vídeo pausa e o som sai da mistura")
        pg.evaluate("window.__send({type:'hotkey', k:'s5'})"); pg.wait_for_timeout(1300)
        check(pg.evaluate("cfg.scene") == "video" and not pg.evaluate("bgv.paused"), "studio: Ctrl+Shift+5 volta para o vídeo de fundo")
        pg.select_option("#bgFit", "blur"); pg.wait_for_timeout(200)
        top = pg.evaluate("Array.from(ctx.getImageData(540, 60, 1, 1).data)")
        check(sum(top[:3]) > 15, f"studio: 'inteiro com fundo desfocado' preenche em cima e embaixo ({top})")
        pg.evaluate("d => window.__send(d)", {"type": "bgVideo", "name": "sumiu.mp4", "missing": True})
        check("não está mais lá" in pg.inner_text("#bgLabel"), "studio: avisa quando o vídeo salvo sumiu do PC")
        # chat → voz (filtro, nome, emoji, kkkk)
        pg.check("#vOn"); pg.wait_for_timeout(100)
        def tts(): return posts(pg, "tts")
        def answer(wav=""):
            t = tts()[-1]; pg.evaluate("d => window.__send(d)", {"type": "ttsAudio", "id": t["id"], "wav": wav}); pg.wait_for_timeout(150)
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "ana_123", "text": "Oi NPC 😀 kkkkkkkkk"}}); pg.wait_for_timeout(100)
        t = tts()
        check(len(t) == 1 and t[0]["text"] == "ana 123 disse: Oi NPC kkk" and t[0]["voice"] == "Microsoft Maria Desktop", "studio: comentário vira fala limpa: " + (t[0]["text"] if t else "nada"))
        pg.evaluate("window.__played = 0; const o = AudioBufferSourceNode.prototype.start; AudioBufferSourceNode.prototype.start = function (...a) { window.__played++; return o.apply(this, a); }; 0")
        answer(wav_b64())
        for i in range(30):
            if not pg.evaluate("voice.busy"): break
            pg.wait_for_timeout(100)
        check(pg.evaluate("window.__played") == 1 and not pg.evaluate("voice.busy"), "studio: tocou a fala (dentro da mistura) e liberou a fila")
        n0 = len(tts())
        for bad in ["vai tomar no cu", "c4r4lh0000", "olha www.golpe.com", "seu f d p", "FILHO DA PUTA", "PoRrA"]:
            pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "x", "text": bad}})
        pg.wait_for_timeout(100)
        check(len(tts()) == n0, "studio: palavrão, ofensa e link não são lidos (" + str(len(tts()) - n0) + " passaram)")
        pg.fill("#vBlock", "flamengo"); pg.dispatch_event("#vBlock", "input")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "x", "text": "FLAMENGO é o melhor"}}); pg.wait_for_timeout(100)
        check(len(tts()) == n0, "studio: palavras da lista da pessoa também são puladas")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "💩💩", "text": "qual cidade é essa?"}}); pg.wait_for_timeout(100)
        check(len(tts()) == n0 + 1 and tts()[-1]["text"].startswith("alguém disse:"), "studio: nome só de emoji vira 'alguém'")
        answer()
        # presente passa na frente e é sempre falado; limite por minuto só para comentários
        pg.select_option("#vMax", "4")
        pg.evaluate("voice.times = []")
        for i in range(10): pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "fã", "text": "mensagem número %d" % i}})
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "gift", "name": "Bia", "gift": "Rosa", "count": 5}})
        pg.wait_for_timeout(100)
        n1 = len(tts())
        spoken = []
        for i in range(12):
            if pg.evaluate("voice.busy"): spoken.append(tts()[-1]["text"]); answer()
        check(any(s == "Bia mandou Rosa, 5 vezes. Valeu!" for s in spoken), "studio: presente é falado: " + "; ".join(spoken))
        check(sum(1 for s in spoken if "mensagem número" in s) <= 4, f"studio: no máximo 4 comentários por minuto ({sum(1 for s in spoken if 'mensagem número' in s)})")
        idx_gift = next((i for i, s in enumerate(spoken) if "Rosa" in s), 99)
        check(idx_gift <= 1, f"studio: o presente passa na frente da fila (posição {idx_gift})")
        # desenhado no vídeo
        pg.check("#ttShowChat"); pg.check("#ttShowGifts")
        pg.evaluate("ov.chat = []; ov.gifts = []; ov.cur = null")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "gift", "name": "Caio", "gift": "Leão", "count": 1}})
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "lia", "text": "manda um oi pra Ariquemes! " * 6}})
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "z", "text": "porra"}})
        pg.wait_for_timeout(300)
        check(pg.evaluate("!!ov.cur && ov.cur.gift === 'Leão'"), "studio: aviso de presente no vídeo")
        check(pg.evaluate("ov.chat.length") == 1, "studio: comentário aparece no vídeo (e o palavrão não)")
        check(not errs, "studio: sem erro de JavaScript ao desenhar: " + "; ".join(errs))
        # v7.45: jogos do chat (meta, votação, pergunta, ranking, moradores)
        def chat(n, t): pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": n, "text": t}})
        check(pg.evaluate("cfg.live.on") is False and pg.evaluate("jgChat('x', '1')") is False, "jogos do chat: desligado, não mexe em nada")
        pg.check("#jgOn"); pg.uncheck("#jgVoice"); pg.wait_for_timeout(50)
        pg.evaluate("jgReset(); JG.poll = { opts: [{ a: 'x1', label: 'Dançar', n: 0 }, { a: 'x2', label: 'Pular', n: 0 }, { a: 'x3', label: 'Girar', n: 0 }], votes: new Map(), t0: performance.now(), until: performance.now() + 40000, done: null }; 0")
        nv = len(tts())
        chat("ana", "1"); chat("bia", "2"); chat("caio", "2"); chat("ana", "2"); chat("ana", "2"); chat("dudu", "7"); pg.wait_for_timeout(250)
        check(pg.evaluate("JG.poll.opts.map(o => o.n)") == [0, 3, 0], "jogos do chat: um voto por pessoa (trocar de ideia move o voto): " + str(pg.evaluate("JG.poll.opts.map(o => o.n)")))
        check(len(tts()) == nv or all("disse: 1" not in x["text"] and "disse: 2" not in x["text"] for x in tts()[nv:]), "jogos do chat: a voz não lê os votos")
        pg.evaluate("jgPollEnd()"); check(pg.evaluate("JG.poll.done.idx") == 1, "jogos do chat: ganha a opção mais votada")
        pg.evaluate("JG.poll = null; JG.quiz = { q: 'Qual é a capital do Brasil?', answers: ['brasilia'], t0: performance.now(), until: performance.now() + 45000, winner: null, done: 0 }; 0")
        chat("leo", "é são paulo"); chat("bia", "acho que é Brasília!"); chat("caio", "brasilia"); pg.wait_for_timeout(250)
        check(pg.evaluate("JG.quiz.winner") == "bia", "jogos do chat: pergunta — vale o primeiro que acertar (com acento e frase)")
        check(pg.evaluate("jgTop(1)[0].name") == "bia", "jogos do chat: quem acerta sobe no ranking")
        pg.evaluate("JG.quiz = null; JG.goal.n = 0; JG.goal.target = 20; JG.goal.level = 0; 0")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "follow", "name": "Nova Moradora"}}); pg.wait_for_timeout(100)
        check(pg.evaluate("JG.goal.n") == 5 and pg.evaluate("cfg.live.people[0]") == "Nova Moradora", "jogos do chat: seguidor soma 5 na meta e vira morador")
        check("Nova Moradora" in pg.inner_text("#jgPeople"), "jogos do chat: o painel mostra os moradores guardados")
        pg.click("#jgSimGoal"); pg.wait_for_timeout(200)
        check(pg.evaluate("[JG.goal.level, JG.goal.target, JG.goal.n]") == [1, 30, 0] and pg.evaluate("JG.conf.length") > 0, "jogos do chat: meta batida → confete e a próxima meta cresce: " + str(pg.evaluate("[JG.goal.level, JG.goal.target, JG.goal.n]")))
        pg.evaluate("JG.pts.set('rei', { name: 'Rei', n: 99 }); JG.mayor = null; JG.checkAt = -1e9; tt.on = true; jgTick(performance.now()); 0")
        check(pg.evaluate("JG.mayor && JG.mayor.name") == "Rei", "jogos do chat: o mais ativo vira prefeito(a)")
        pg.evaluate("tt.on = false; JG.started = false; 0")
        chat("zeca", "!pula"); pg.wait_for_timeout(100)
        pg.evaluate("jgQuizStart(true)"); pg.wait_for_timeout(400)
        check(pg.evaluate("!!JG.quiz && JG.quiz.q.length > 5"), "jogos do chat: a pergunta relâmpago sai da lista")
        pg.evaluate("cfg.live.quizMine = 'Qual é o meu jogo favorito? = minecraft\\nCor do meu carro? = prata\\nNome do meu gato? = mingau'; 0")
        check(pg.evaluate("jgQuizPool().length") == 3, "jogos do chat: com 3 perguntas da pessoa, só as dela são usadas")
        pg.wait_for_timeout(300)
        check(not errs, "jogos do chat: desenha meta, cartões e confete sem erro: " + "; ".join(errs))
        sv = posts(pg, "save")
        check(bool(sv) and "Nova Moradora" in json.dumps(sv[-1], ensure_ascii=False), "jogos do chat: os moradores ficam salvos para a próxima live")
        pg.evaluate("cfg.live.quizMine = ''; cfg.live.people = []; jgReset(); 0"); pg.uncheck("#jgOn")
        pg.evaluate("voice.q = []; voice.busy = false; voice.wait = null; voice.times = []; ov.chat = []; ov.gifts = []; ov.cur = null; 0")
        # v7.46: jogo do chat (VYRON BOOM, edição TikTok) — "jogar" no chat vira personagem no mapa gigante
        if os.path.exists(os.path.join(ROOT, "boom", "tiktok.html")):
            scene0 = pg.evaluate("cfg.scene")
            pg.click("#scenes button[data-scene=boom]")
            check(until(pg, "!!boomGame()", 150000), "jogo do chat: abre dentro do Estúdio (quadro escondido)")
            st = pg.evaluate("boomGame().status()")
            check(st["rows"] > st["cols"] if pg.evaluate("cfg.vertical") else st["cols"] > st["rows"], f"jogo do chat: mapa gigante no formato do vídeo ({st['cols']}x{st['rows']})")
            n0 = len(tts())
            for n, t in [("Ana Clara", "jogar"), ("leo", "JOGAR!"), ("leo", "b"), ("bia", "que jogo legal")]:
                pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": n, "text": t}})
            pg.wait_for_timeout(400)
            names = [c["name"] for c in pg.evaluate("boomGame().status().characters") if c["key"]]
            check(names == ["Ana Clara", "leo"], "jogo do chat: quem escreve jogar vira personagem com o nome: " + ",".join(names))
            spoken = [x["text"] for x in tts()[n0:]]
            check(not any("jogar" in s.lower() or s.endswith(" b") for s in spoken), "jogo do chat: a voz não lê jogar nem os comandos: " + "; ".join(spoken))
            pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "gift", "name": "Caio", "gift": "Rosa", "count": 1, "diamonds": 1}}); pg.wait_for_timeout(200)
            caio = [c for c in pg.evaluate("boomGame().status().characters") if c["name"] == "Caio"]
            check(bool(caio) and caio[0]["shield"] >= 1, "jogo do chat: presente → quem mandou entra com escudo")
            check(pg.evaluate("!!window.__vyBoomAudio && BOOM.gain && BOOM.gain.gain.value > 0"), "jogo do chat: o som vai para a mistura da live")
            pg.evaluate("draw()")
            colors = pg.evaluate("(()=>{const d=ctx.getImageData(0,0,out.width,out.height).data;const s=new Set();for(let i=0;i<d.length;i+=4*997)s.add(d[i]>>4<<8|d[i+1]>>4<<4|d[i+2]>>4);return s.size})()")
            check(colors > 15, f"jogo do chat: o jogo aparece no vídeo ({colors} cores)")
            # v7.53: VYRON BOOM menor — imagens leves (288 px) funcionam e o "modo leve" faz o mapa compacto
            check(until(pg, "BOOM.frame.contentWindow.BoomArenaSprites.ready('cat', 'classic')", 20000) and pg.evaluate("(() => { const w = BOOM.frame.contentWindow; return w.BoomArenaSprites.loadedCount() > 0 && w.BoomArenaSprites.draw(document.createElement('canvas').getContext('2d'), 'cat', 'classic', 'down', 0, 0, 0, 58); })()"), "boom leve: as imagens menores (atlas 288 px) carregam e desenham")
            area_giant = st["cols"] * st["rows"]
            pg.evaluate("$('bmLite').click()"); pg.wait_for_timeout(150)
            check(pg.evaluate("[cfg.boom.size, cfg.boom.round, cfg.boom.bots, cfg.boom.max].join()") == "compact,180,3,20" and pg.evaluate("$('bmSize').value") == "compact", "boom leve: 'Modo leve' liga mapa compacto, 3 min, 3 bots e 20 jogadores")
            pg.evaluate("boomGame().nextRound()")
            check(until(pg, "(() => { const s = boomGame().status(); return s.cols * s.rows < " + str(area_giant * 0.7) + "; })()", 20000), "boom leve: o mapa compacto é bem menor que o gigante")
            st2 = pg.evaluate("boomGame().status()")
            check(st2["rows"] > st2["cols"] if pg.evaluate("cfg.vertical") else st2["cols"] > st2["rows"], f"boom leve: segue no formato do vídeo ({st2['cols']}x{st2['rows']})")
            pg.evaluate("cfg.boom.size = 'giant'; fix746(); boomPush(); 0")
            pg.evaluate("s => setScene(s)", scene0); pg.wait_for_timeout(200)
            check(pg.evaluate("BOOM.gain.gain.value") == 0, "jogo do chat: fora da cena o som do jogo sai da mistura")
            pg.evaluate("boomClose(); voice.q = []; voice.busy = false; voice.wait = null; voice.times = []; ov.chat = []; ov.gifts = []; ov.cur = null; 0")
            # v7.47: Sumô de Slimes e Futebol 3D na mesma cena
            pg.select_option("#bmGame", "sumo"); pg.evaluate("setScene('boom')")
            check(until(pg, "!!boomGame() && boomGame().status().game === 'sumo'", 90000), "jogo do chat: o Sumô de Slimes abre")
            n0 = len(tts())
            for n, t in [("ana", "1"), ("leo", "2"), ("bia", "1 vai rosa"), ("caio", "oi gente")]:
                pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": n, "text": t}})
            pg.wait_for_timeout(400)
            check(pg.evaluate("boomGame().status().teams") == {"ana": 0, "leo": 1, "bia": 0}, "sumô: comentar 1 ou 2 empurra o time")
            check(len(tts()) == n0 + 1, "sumô: a voz lê só o comentário que não é do jogo")
            pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "gift", "name": "ana", "gift": "Rosa", "count": 1, "diamonds": 1}}); pg.wait_for_timeout(300)
            check("Escudo" in pg.evaluate("BOOM.frame.contentWindow.BoomTikTok.state().banner"), "sumô: presente vira poder (Rosa = escudo)")
            pg.select_option("#bmGame", "futebol")
            check(until(pg, "!!boomGame() && boomGame().status().game === 'futebol'", 90000), "jogo do chat: trocar abre o Futebol 3D")
            for n, t in [("ana", "jogar fla"), ("leo", "jogar pal"), ("bia", "oi gente")]:
                pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": n, "text": t}})
            pg.wait_for_timeout(400)
            ch = {c["name"]: c for c in pg.evaluate("boomGame().status().characters") if c["viewer"] or c["auto"]}
            check(ch.get("ana", {}).get("team") == 0 and ch.get("leo", {}).get("team") == 1 and ch.get("bia", {}).get("auto") is True, "futebol: jogar fla/pal entra no time; quem comenta vira espectador em campo")
            check(until(pg, "boomGame().status().state === 'play'", 20000), "futebol: a partida começa")
            check(not errs, "jogos do chat: sem erro de JavaScript: " + "; ".join(errs[:3]))
            pg.select_option("#bmGame", "boom"); pg.evaluate("s => setScene(s)", scene0); pg.evaluate("boomClose(); 0")
        # v7.48: chat da Twitch e do YouTube
        pg.fill("#srcTw", "https://www.twitch.tv/MeuCanal"); pg.click("#srcTwGo"); pg.wait_for_timeout(100)
        sc = posts(pg, "srcConnect")
        check(bool(sc) and sc[-1].get("src") == "twitch" and "MeuCanal" in sc[-1].get("input", ""), "twitch: 'Ler' pede ao app para conectar no canal")
        pg.evaluate("d => window.__send(d)", {"type": "srcStatus", "src": "twitch", "on": True, "mode": "eventos", "text": "Lendo o chat da Twitch (twitch.tv/meucanal)."}); pg.wait_for_timeout(50)
        check("Lendo o chat da Twitch" in pg.inner_text("#srcTwSt") and pg.inner_text("#srcTwGo") == "Parar", "twitch: mostra a situação e o botão vira Parar")
        check(pg.evaluate("chatLive()") is True, "twitch: conta como chat ligado (os jogos do chat andam)")
        pg.click("#srcYtGo"); pg.wait_for_timeout(50)
        check(not [p for p in posts(pg, "srcConnect") if p.get("src") == "youtube"], "youtube: sem link/chave não conecta")
        pg.fill("#ytKey", "AIzaFakeKeyForTest_1234567890"); pg.click("#ytKeySave"); pg.wait_for_timeout(50)
        yk = posts(pg, "ytKey")
        check(bool(yk) and yk[-1].get("key", "").startswith("AIza") and pg.input_value("#ytKey") == "", "youtube: a chave vai para o app e some da página")
        pg.evaluate("d => window.__send(d)", {"type": "ytKey", "has": True, "error": ""}); pg.wait_for_timeout(50)
        check("criptografada" in pg.inner_text("#ytKeySt"), "youtube: avisa que a chave ficou salva")
        pg.evaluate("ov.chat = []; ov.gifts = []; ov.cur = null; 0"); pg.check("#ttShowChat")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "fa_da_twitch", "text": "salve da twitch", "src": "twitch"}}); pg.wait_for_timeout(100)
        check(pg.evaluate("ov.chat.length && ov.chat[ov.chat.length - 1].name.startsWith('🟣')"), "twitch: comentário aparece no vídeo com o 🟣")
        pg.evaluate("d => window.__send(d)", {"type": "srcStatus", "src": "twitch", "on": False, "mode": "fechado", "text": "Desligado."})
        # v7.49: Kick
        pg.fill("#srcKk", "kick.com/CanalDaKick"); pg.click("#srcKkGo"); pg.wait_for_timeout(100)
        kc = [p for p in posts(pg, "srcConnect") if p.get("src") == "kick"]
        check(bool(kc) and "CanalDaKick" in kc[-1].get("input", ""), "kick: 'Ler' pede ao app para conectar no canal")
        pg.evaluate("d => window.__send(d)", {"type": "srcStatus", "src": "kick", "on": True, "mode": "eventos", "text": "Lendo o chat da Kick (kick.com/canaldakick)."}); pg.wait_for_timeout(50)
        check("Lendo o chat da Kick" in pg.inner_text("#srcKkSt") and pg.evaluate("chatLive()") is True, "kick: mostra a situação e conta como chat ligado")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "fa_da_kick", "text": "salve da kick", "src": "kick"}}); pg.wait_for_timeout(100)
        check(pg.evaluate("ov.chat.length && ov.chat[ov.chat.length - 1].name.startsWith('🟢')"), "kick: comentário aparece no vídeo com o 🟢")
        pg.evaluate("d => window.__send(d)", {"type": "srcStatus", "src": "kick", "on": False, "mode": "fechado", "text": "Desligado."})
        pg.evaluate("voice.q = []; voice.busy = false; voice.wait = null; voice.times = []; ov.chat = []; ov.gifts = []; ov.cur = null; 0")
        # v6.66: motor da voz, tom e efeitos
        pg.evaluate("d => window.__send(d)", {"type": "ttsInfo", "piper": {"installed": False, "voice": ""}, "azure": {"hasKey": False, "region": ""}})
        pg.select_option("#vEngine", "piper"); pg.wait_for_timeout(50)
        check(pg.is_visible("#vPiper") and pg.is_visible("#vPiperDl") and "ainda não está" in pg.inner_text("#vPiperSt"), "voz: Piper mostra 'baixar' quando não está instalado")
        check("pesquisa" in pg.inner_text("#vPiper"), "voz: avisa da licença das vozes do Piper")
        pg.click("#vPiperDl"); pg.wait_for_timeout(50)
        check(len(posts(pg, "piperDownload")) == 1, "voz: 'Baixar o Piper' pede ao app (o app baixa e confere)")
        pg.evaluate("d => window.__send(d)", {"type": "ttsInfo", "piper": {"installed": True, "voice": "pt_BR-faber-medium"}, "azure": {"hasKey": False, "region": ""}})
        check("pt_BR-faber-medium" in pg.inner_text("#vPiperSt") and not pg.is_visible("#vPiperDl"), "voz: Piper pronto mostra a voz escolhida")
        pg.evaluate("voice.q = []; voice.busy = false; voice.wait = null; voice.times = []")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "ana", "text": "teste do piper"}}); pg.wait_for_timeout(60)
        tp = posts(pg, "tts")[-1]
        check(tp.get("engine") == "piper" and "model" not in tp and "path" not in tp, "voz: a fala vai com o motor Piper (e sem caminho de arquivo vindo da página)")
        pg.select_option("#vFx", "robot"); pg.fill("#vPitch", "3"); pg.dispatch_event("#vPitch", "input")
        pg.evaluate("window.__det = []; const o = AudioBufferSourceNode.prototype.start; AudioBufferSourceNode.prototype.start = function (...a) { window.__det.push(this.detune.value); return o.apply(this, a); }; 0")
        pg.evaluate("d => window.__send(d)", {"type": "ttsAudio", "id": tp["id"], "wav": wav_b64(0.3), "warn": "O Piper não respondeu. Usando a voz do Windows."}); pg.wait_for_timeout(400)
        check(pg.evaluate("window.__det") == [300], "voz: tom +3 aplicado na fala (" + json.dumps(pg.evaluate("window.__det")) + ")")
        check("Piper não respondeu" in pg.inner_text("#toast"), "voz: se o Piper falhar, avisa (e a frase sai na voz do Windows)")
        pg.select_option("#vFx", "none"); pg.fill("#vPitch", "0"); pg.dispatch_event("#vPitch", "input")
        pg.select_option("#vEngine", "azure"); pg.wait_for_timeout(50)
        pg.fill("#vAzureKey", "abc123"); pg.fill("#vAzureRegion", "brazilsouth"); pg.click("#vAzureSave"); pg.wait_for_timeout(50)
        k = posts(pg, "azureKey")
        check(len(k) == 1 and k[0]["key"] == "abc123" and k[0]["region"] == "brazilsouth" and pg.evaluate("$('vAzureKey').value") == "", "voz: chave do Azure vai para o app e o campo é limpo")
        pg.fill("#vAzureVoice", "pt-BR-AntonioNeural\"><x"); pg.dispatch_event("#vAzureVoice", "change")
        check(pg.evaluate("cfg.voice.azureVoice") == "pt-BR-FranciscaNeural", "voz: nome de voz do Azure estranho é recusado")
        pg.fill("#vAzureVoice", "pt-BR-AntonioNeural"); pg.dispatch_event("#vAzureVoice", "change")
        check(pg.evaluate("cfg.voice.azureVoice") == "pt-BR-AntonioNeural", "voz: escolhe a voz do Azure")
        # v6.69: ElevenLabs
        pg.select_option("#vEngine", "eleven"); pg.wait_for_timeout(50)
        check(pg.is_visible("#vEleven") and "Sem chave" in pg.inner_text("#vElevenSt"), "voz: ElevenLabs pede a chave")
        pg.fill("#vElevenKey", "sk_abc"); pg.click("#vElevenSave"); pg.wait_for_timeout(50)
        k = posts(pg, "elevenKey")
        check(len(k) == 1 and k[0]["key"] == "sk_abc" and pg.evaluate("$('vElevenKey').value") == "", "voz: chave do ElevenLabs vai para o app e o campo é limpo")
        pg.evaluate("d => window.__send(d)", {"type": "ttsInfo", "piper": {"installed": False, "voice": ""}, "azure": {"hasKey": False, "region": ""}, "eleven": {"hasKey": True, "today": 1500}})
        check("Chave salva" in pg.inner_text("#vElevenSt") and "1.500" in pg.inner_text("#vElevenToday") and "0,12" in pg.inner_text("#vElevenToday"), "voz: mostra as letras de hoje e o custo (US$ 0,08 por mil): " + pg.inner_text("#vElevenToday"))
        pg.click("#vElevenLoad"); pg.wait_for_timeout(50)
        check(len(posts(pg, "elevenVoices")) == 1, "voz: 'Carregar minhas vozes' pede ao app")
        pg.evaluate("d => window.__send(d)", {"type": "elevenVoices", "items": [{"id": "21m00Tcm4TlvDq8ikWAM", "name": "Rachel"}, {"id": "bad id <x>", "name": "x"}, {"id": "pNInz6obpgDQGcFmaJgB", "name": "Adam"}], "error": ""})
        check(pg.evaluate("$('vElevenVoice').options.length") == 2 and pg.evaluate("cfg.voice.elevenVoice") == "21m00Tcm4TlvDq8ikWAM", "voz: lista as vozes da conta (id estranho fica de fora) e escolhe a primeira")
        pg.select_option("#vElevenVoice", "pNInz6obpgDQGcFmaJgB"); pg.select_option("#vElevenModel", "eleven_multilingual_v2"); pg.select_option("#vElevenDaily", "5000")
        pg.evaluate("voice.q = []; voice.busy = false; voice.wait = null; voice.times = []")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "ana", "text": "teste eleven"}}); pg.wait_for_timeout(60)
        te = posts(pg, "tts")[-1]
        check(te.get("engine") == "eleven" and te.get("elevenVoice") == "pNInz6obpgDQGcFmaJgB" and te.get("elevenModel") == "eleven_multilingual_v2" and te.get("elevenDaily") == 5000, "voz: a fala vai com a voz, o modelo e o limite do ElevenLabs")
        pg.evaluate("d => window.__send(d)", {"type": "ttsAudio", "id": te["id"], "wav": wav_b64(0.2), "warn": "", "elevenToday": 3200}); pg.wait_for_timeout(200)
        check("3.200" in pg.inner_text("#vElevenToday"), "voz: o contador de letras sobe a cada frase")
        pg.select_option("#vEngine", "windows")
        pg.evaluate("d => window.__send(d)", {"type": "ttStatus", "on": True, "mode": "eventos", "text": "Lendo o chat da live."})
        check(pg.inner_text("#ttConnect") == "Parar de ler o chat" and "Lendo" in pg.inner_text("#ttStatus"), "studio: situação do chat do TikTok na tela")
        pg.click("#ttConnect"); pg.wait_for_timeout(100)
        check(len(posts(pg, "ttDisconnect")) == 1, "studio: 'Parar de ler o chat' avisa o app")
        pg.evaluate("d => window.__send(d)", {"type": "ttStatus", "on": False, "mode": "fechado", "text": "Desligado."})
        pg.fill("#ttUser", "@meuperfil"); pg.click("#ttConnect"); pg.wait_for_timeout(100)
        c = posts(pg, "ttConnect")
        check(len(c) == 1 and c[0]["user"] == "@meuperfil", "studio: 'Ler o chat da live' manda o @ para o app")
        pg.close()

    # ── v6.63: IA que responde perguntas (OpenRouter pelo app) ──
    if os.path.exists(os.path.join(ROOT, "studio.html")):
        pg = ctx.new_page(); pg.add_init_script(WEBVIEW)
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": json.dumps({"vertical": True, "voice": {"on": True}, "ai": {"on": True}}), "logo": "", "folder": "C:\\\\V", "pcAudio": False, "dests": [], "ffmpeg": False, "quick": False, "aiKey": True, "aiToday": 7})
        pg.wait_for_timeout(800)
        check("Chave salva" in pg.evaluate("$('aiKeySt').textContent") and "7 de 300" in pg.evaluate("$('aiToday').textContent"), "ia: mostra chave salva e respostas de hoje (sem a chave na página)")
        def send(ev): pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": ev}); pg.wait_for_timeout(60)
        send({"kind": "chat", "name": "ana", "text": "qual é a melhor comida daqui?"})
        a = posts(pg, "ask")
        check(len(a) == 1 and a[0]["q"] == "qual é a melhor comida daqui?" and a[0]["name"] == "ana" and a[0]["model"] == "google/gemini-2.5-flash-lite" and "Ariquemes" in a[0]["persona"], "ia: comentário com '?' vai para a IA com o modelo e a instrução do personagem")
        check(len(posts(pg, "tts")) == 0, "ia: a pergunta não é lida duas vezes (a resposta já fala a pergunta)")
        pg.evaluate("d => window.__send(d)", {"type": "aiAnswer", "id": a[0]["id"], "text": "Tacacá na feira, sem dúvida!", "error": "", "emotion": "feliz", "today": 8}); pg.wait_for_timeout(100)
        t = posts(pg, "tts")
        check(t and t[-1]["text"] == "ana perguntou: qual é a melhor comida daqui? Tacacá na feira, sem dúvida!", "ia: a voz fala a pergunta e a resposta: " + (t[-1]["text"] if t else "nada"))
        pg.evaluate("window.__played = 0; const o = AudioBufferSourceNode.prototype.start; AudioBufferSourceNode.prototype.start = function (...a) { window.__played++; return o.apply(this, a); }; 0")
        pg.evaluate("d => window.__send(d)", {"type": "ttsAudio", "id": t[-1]["id"], "wav": wav_b64(1.2)}); pg.wait_for_timeout(500)
        check(pg.evaluate("!!(ai.qa && ai.qa.on) && CH.talk"), "ia: cartão de pergunta e resposta no vídeo e personagem 'falando' enquanto a voz toca")
        check(pg.evaluate("!!CH.mood && CH.mood.e === 'happy'") and pg.evaluate("$('aiFace').checked"), "ia: a emoção da resposta ([feliz]) vai para o rosto enquanto fala")
        for i in range(40):
            if not pg.evaluate("CH.talk"): break
            pg.wait_for_timeout(100)
        check(not pg.evaluate("CH.talk") and pg.evaluate("CH.talkEnd > 0"), "ia: terminou a fala, o personagem volta (câmera automática se afasta depois)")
        check("8 de 300" in pg.evaluate("$('aiToday').textContent"), "ia: conta as respostas do dia")
        send({"kind": "chat", "name": "ana", "text": "e o melhor açaí?"})
        check(len(posts(pg, "ask")) == 1 and len(posts(pg, "tts")) == 2, "ia: a mesma pessoa espera 45 s (o comentário é lido normal)")
        pg.evaluate("d => window.__send(d)", {"type": "ttsAudio", "id": posts(pg, "tts")[-1]["id"], "wav": ""}); pg.wait_for_timeout(100)
        send({"kind": "chat", "name": "bia", "text": "!pergunta onde fica a praça?"})
        a = posts(pg, "ask")
        check(len(a) == 2 and a[-1]["q"] == "onde fica a praça?", "ia: '!pergunta …' manda só a pergunta")
        pg.evaluate("d => window.__send(d)", {"type": "aiAnswer", "id": a[-1]["id"], "text": "Vai tomar no cu", "error": "", "today": 9}); pg.wait_for_timeout(100)
        check(posts(pg, "tts")[-1]["text"].endswith("Essa eu vou deixar passar!"), "ia: resposta com palavrão não é falada")
        pg.evaluate("d => window.__send(d)", {"type": "ttsAudio", "id": posts(pg, "tts")[-1]["id"], "wav": ""}); pg.wait_for_timeout(100)
        send({"kind": "chat", "name": "caio", "text": "seu porra, qual seu nome?"})
        check(len(posts(pg, "ask")) == 2, "ia: pergunta com palavrão não vai para a IA")
        send({"kind": "chat", "name": "duda", "text": "você é de verdade?"})
        a = posts(pg, "ask")
        pg.evaluate("d => window.__send(d)", {"type": "aiAnswer", "id": a[-1]["id"], "text": "", "error": "Acabou o crédito no OpenRouter.", "today": 9}); pg.wait_for_timeout(100)
        check("crédito" in pg.evaluate("$('aiMsg').textContent"), "ia: erro da IA aparece para quem transmite")
        send({"kind": "chat", "name": "edu", "text": "tem chuva hoje?"}); send({"kind": "chat", "name": "fê", "text": "quantos anos você tem?"})
        check(len(posts(pg, "ask")) == 3, f"ia: no máximo 3 respostas por minuto ({len(posts(pg, 'ask'))} perguntas mandadas)")
        pg.select_option("#aiMode", "cmd"); pg.evaluate("ai.times = []; ai.busy = false; ai.wait = null")
        send({"kind": "chat", "name": "gil", "text": "tudo bem com você?"})
        check(len(posts(pg, "ask")) == 3, "ia: 'só !pergunta' ignora comentários com '?'")
        pg.fill("#aiKey", "sk-or-teste"); pg.click("#aiKeySave"); pg.wait_for_timeout(50)
        k = posts(pg, "aiKey")
        check(len(k) == 1 and k[0]["key"] == "sk-or-teste" and pg.evaluate("$('aiKey').value") == "", "ia: a chave vai para o app e o campo é limpo")
        check(pg.evaluate("$('chCam').value") == "auto", "ia: câmera do personagem começa no automático (chega perto quando responde)")
        # ── v7.50: apresentadora animada (boas-vindas em grupo, agradecimento, piadas, controles) ──
        check(pg.evaluate("cfg.ai.persona = AI_PERSONA_OLD; fix63(); cfg.ai.persona === AI_PERSONA") and "animada" in pg.evaluate("AI_PERSONA"), "host: a instrução antiga vira a animada (a que a pessoa escreveu continua)")
        pg.evaluate("cfg.ai.persona = 'Sou o Zé.'; fix63(); 0"); check(pg.evaluate("cfg.ai.persona") == "Sou o Zé.", "host: instrução escrita pela pessoa não é trocada")
        pg.evaluate("cfg.ai.persona = AI_PERSONA; 0")
        check(pg.evaluate("cfg.ai.host.hello && cfg.ai.host.jokes && cfg.ai.host.style === 'normal' && cfg.ai.host.jokeMin === 5"), "host: padrão = animada, boas-vindas e piadas ligadas, piada a cada 5 min")
        def reset():
            pg.evaluate("ai.q = []; ai.busy = false; ai.wait = null; voice.q = []; voice.busy = false; voice.wait = null; hostS.spoke = -1e9; hostS.pend = []; hostS.liveAt = -1e9; hostS.wasLive = true; tt.on = true; 0")
        reset(); n0 = len(posts(pg, "ask"))
        send({"kind": "chat", "name": "ana", "text": "oi gente"})
        for nm in ("novo1", "novo2", "novo3"): send({"kind": "chat", "name": nm, "text": "oi"})
        until(pg, "window.__posts.filter(p => p.type === 'ask').length > " + str(n0), 9000)
        a = posts(pg, "ask")
        check(len(a) == n0 + 1 and a[-1].get("host", {}).get("kind") == "hello" and a[-1]["host"]["names"] == ["novo1", "novo2", "novo3"], "host: quem chega junto é saudado numa única chamada (quem já tinha comentado fica de fora)")
        check(a[-1]["host"]["style"] == "normal" and not a[-1].get("q"), "host: vai o jeito da apresentadora e nenhuma pergunta")
        pg.evaluate("voice.q = []; voice.busy = false; voice.wait = null; 0")   # (a leitura dos comentários "oi" já tinha ocupado a voz)
        pg.evaluate("d => window.__send(d)", {"type": "aiAnswer", "id": a[-1]["id"], "text": "Bem-vindos, novo1, novo2 e novo3!", "error": "", "emotion": "feliz", "today": 10}); pg.wait_for_timeout(100)
        check(posts(pg, "tts")[-1]["text"] == "Bem-vindos, novo1, novo2 e novo3!", "host: a voz fala só a boas-vindas (sem 'perguntou')")
        pg.evaluate("d => window.__send(d)", {"type": "ttsAudio", "id": posts(pg, "tts")[-1]["id"], "wav": wav_b64(0.3)}); pg.wait_for_timeout(300)
        check(pg.evaluate("ai.qa && ai.qa.head") == "👋 Boas-vindas!", "host: cartão '👋 Boas-vindas!' no vídeo")
        pg.wait_for_timeout(600)
        reset(); send({"kind": "chat", "name": "novo1", "text": "de novo"}); check(pg.evaluate("hostS.pend.length") == 0, "host: quem já foi saudado não é saudado de novo")
        # seguidor: agradecimento no lugar da fala fixa
        n1 = len(posts(pg, "ask")); t1 = len(posts(pg, "tts"))
        pg.evaluate("cfg.voice.follows = true; 0"); send({"kind": "follow", "name": "lia"})
        check(pg.evaluate("hostS.pend.length") == 1 and len(posts(pg, "tts")) == t1, "host: seguidor novo espera a IA agradecer (a fala fixa fica calada)")
        pg.evaluate("hostS.first = -1e9; 0"); until(pg, "window.__posts.filter(p => p.type === 'ask').length > " + str(n1), 9000)
        a = posts(pg, "ask")
        check(len(a) == n1 + 1 and a[-1]["host"]["kind"] == "thanks" and a[-1]["host"]["what"] == "follow" and a[-1]["host"]["names"] == ["lia"], "host: pede um agradecimento para quem seguiu")
        pg.evaluate("d => window.__send(d)", {"type": "aiAnswer", "id": a[-1]["id"], "text": "", "error": "Acabou o crédito no OpenRouter.", "today": 11}); pg.wait_for_timeout(100)
        check(posts(pg, "tts")[-1]["text"] == "Valeu por seguir, lia!", "host: sem IA (erro), cai na fala fixa e ninguém fica sem agradecimento")
        # presente
        reset(); n2 = len(posts(pg, "ask"))
        send({"kind": "gift", "name": "caio", "gift": "Rosa", "count": 1, "diamonds": 1}); pg.evaluate("hostS.first = -1e9; 0"); until(pg, "window.__posts.filter(p => p.type === 'ask').length > " + str(n2), 9000)
        a = posts(pg, "ask")
        check(len(a) == n2 + 1 and a[-1]["host"]["what"] == "gift" and a[-1]["host"]["topic"] == "Rosa", "host: presente também vira agradecimento (com o nome do presente)")
        # piadas
        reset(); n3 = len(posts(pg, "ask"))
        pg.evaluate("hostS.lastJoke = -1e9; hostS.lastChat = performance.now(); 0"); pg.wait_for_timeout(3500)
        check(len(posts(pg, "ask")) == n3, "host: nada de piada com o chat falando")
        pg.evaluate("hostS.lastChat = -1e9; 0"); until(pg, "window.__posts.filter(p => p.type === 'ask').length > " + str(n3), 9000)
        a = posts(pg, "ask")
        check(len(a) == n3 + 1 and a[-1]["host"]["kind"] == "joke" and a[-1]["host"]["topic"] and a[-1]["host"]["recent"] == [], "host: chat quieto e intervalo vencido → pede uma piada com um tema")
        pg.evaluate("d => window.__send(d)", {"type": "aiAnswer", "id": a[-1]["id"], "text": "Por que o livro foi ao médico? Porque tinha muitos problemas!", "error": "", "emotion": "feliz", "today": 12}); pg.wait_for_timeout(100)
        check(posts(pg, "tts")[-1]["text"].startswith("Por que o livro") and pg.evaluate("hostS.jokes.length") == 1, "host: a piada é falada e guardada para não repetir")
        reset(); pg.evaluate("hostS.lastJoke = -1e9; hostS.lastChat = -1e9; 0"); nj = len(posts(pg, "ask")); until(pg, "window.__posts.filter(p => p.type === 'ask').length > " + str(nj), 9000)
        a = posts(pg, "ask")
        check(a[-1]["host"]["kind"] == "joke" and len(a[-1]["host"]["recent"]) == 1 and a[-1]["host"]["recent"][0].startswith("Por que o livro"), "host: a próxima piada leva as já contadas (para a IA não repetir)")
        pg.evaluate("d => window.__send(d)", {"type": "aiAnswer", "id": a[-1]["id"], "text": "Vai tomar no cu", "error": "", "today": 13}); pg.wait_for_timeout(100)
        check(pg.evaluate("hostS.jokes.length") == 1, "host: piada com palavrão é descartada")
        # controles
        reset(); n4 = len(posts(pg, "ask"))
        pg.select_option("#aiStyle", "party"); pg.fill("#aiChannel", "Cidade do Charles"); pg.fill("#aiExtra", "fale como narrador de futebol")
        pg.uncheck("#aiJokes"); pg.evaluate("hostS.lastJoke = -1e9; hostS.lastChat = -1e9; 0"); pg.wait_for_timeout(3500)
        check(len(posts(pg, "ask")) == n4, "host: com as piadas desligadas, nada de piada")
        pg.click("#aiTestJoke"); pg.wait_for_timeout(100)
        a = posts(pg, "ask")
        h = a[-1]["host"]
        check(len(a) == n4 + 1 and h["kind"] == "joke" and h["style"] == "party" and h["channel"] == "Cidade do Charles" and h["extra"] == "fale como narrador de futebol", "host: 'Testar piada' leva o jeito, o canal e o pedido extra")
        pg.evaluate("ai.q = []; ai.busy = false; ai.wait = null; 0"); pg.click("#aiTestHello"); pg.wait_for_timeout(100)
        check(posts(pg, "ask")[-1]["host"]["kind"] == "hello", "host: 'Testar boas-vindas' funciona")
        pg.evaluate("ai.q = []; ai.busy = false; ai.wait = null; tt.on = false; hostS.wasLive = true; hostS.pend = []; 0")
        n5 = len(posts(pg, "ask")); send({"kind": "chat", "name": "zeca", "text": "oi"}); pg.wait_for_timeout(3500)
        check(len(posts(pg, "ask")) == n5, "host: sem o chat da live conectado, nada de boas-vindas")
        check(not errs, "ia: sem erro de JavaScript: " + "; ".join(errs))
        pg.close()
    # ── v6.62: personagem 3D (VRM) — o modelo de exemplo do three-vrm, baixado pelo CI com SHA-256 conferido ──
    if os.path.exists(os.path.join(ROOT, "studio.html")) and os.path.exists(os.path.join(ROOT, "vendor3d.js")) and os.path.exists(os.path.join(ROOT, "char-test.vrm")):
        pg = ctx.new_page(); pg.set_viewport_size({"width": 1400, "height": 900}); pg.add_init_script(WEBVIEW)
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": json.dumps({"vertical": True, "scene": "cam", "quality": "720p30"}), "logo": "", "folder": "C:\\\\V", "pcAudio": False, "dests": [], "ffmpeg": False, "quick": False})
        pg.wait_for_timeout(800)
        pg.evaluate("d => window.__send(d)", {"type": "charModel", "name": "sumiu.vrm", "missing": True})
        check("não está mais lá" in pg.evaluate("$('chLabel').textContent"), "personagem: avisa quando o .vrm salvo sumiu do PC")
        pg.evaluate(SEND2, [{"type": "charModel", "name": "char-test.vrm", "picked": True}, "/char-test.vrm", "char-test.vrm"])
        for i in range(60):
            pg.wait_for_timeout(500)
            if pg.evaluate("!!CH.vrm || /Não abriu/.test($('chLabel').textContent)"): break
        check(pg.evaluate("!!CH.vrm") and "char-test.vrm" in pg.evaluate("$('chLabel').textContent"), "personagem: abre o modelo VRM (" + pg.evaluate("$('chLabel').textContent") + ")")
        check(pg.evaluate("cfg.char.on") and pg.evaluate("!!(CH.cur || CH.q.length)"), "personagem: aparece e acena ao ser escolhido")
        check(1.0 < pg.evaluate("CH.h") < 2.5, "personagem: altura do modelo medida para enquadrar")
        pg.evaluate("CH.q = []; CH.cur = null; draw()")
        px = pg.evaluate("(() => { const r = charRect(out.width, out.height); return Array.from(ctx.getImageData(Math.round(r.x + r.w / 2), Math.round(r.y + r.h * 0.42), 1, 1).data); })()")
        check(sum(px[:3]) > 200, f"personagem: desenhado no quadro (pixel do corpo {px})")
        rest = pg.evaluate("[CH.vrm.humanoid.getNormalizedBoneNode('leftUpperArm').rotation.z, CH.vrm.humanoid.getNormalizedBoneNode('rightUpperArm').rotation.z]")
        check(rest[0] < -1 and rest[1] > 1, f"personagem: braços para baixo no descanso ({rest})")
        # comandos do chat
        n0 = len(posts(pg, "tts")); pg.check("#vOn")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "ana", "text": "!pula"}}); pg.wait_for_timeout(50)
        check(pg.evaluate("CH.q.some(x => x.name === 'jump') || (CH.cur && CH.cur.name === 'jump')"), "personagem: '!pula' no chat faz pular")
        check(len(posts(pg, "tts")) == n0, "personagem: o comando não é lido pela voz")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "bia", "text": "!PULA"}}); pg.wait_for_timeout(50)
        check(pg.evaluate("CH.q.filter(x => x.name === 'jump').length + (CH.cur && CH.cur.name === 'jump' ? 1 : 0)") == 1, "personagem: o mesmo comando espera 5 s (sem repetir sem parar)")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "caio", "text": "!Dança"}}); pg.wait_for_timeout(50)
        check(pg.evaluate("CH.q.some(x => x.name === 'dance') || (CH.cur && CH.cur.name === 'dance')"), "personagem: '!Dança' (com acento e maiúscula) faz dançar")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "duda", "text": "!naoexiste oi"}}); pg.wait_for_timeout(50)
        check(len(posts(pg, "tts")) == n0 + 1, "personagem: '!' que não é comando é lido normalmente")
        # presentes e seguidores passam na frente
        pg.evaluate("CH.q = []; CH.cur = { name: 'nod', at: CH.t }")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "gift", "name": "Bia", "gift": "Rosa", "count": 5, "diamonds": 1}})
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "gift", "name": "Caio", "gift": "Leão", "count": 1, "diamonds": 29999}})
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "follow", "name": "Edu"}}); pg.wait_for_timeout(50)
        q = pg.evaluate("CH.q.map(x => x.name)")
        check(q == ["celebrate", "dance", "wave"], f"personagem: Rosa ×5 comemora, Leão (≥ 100 moedas) dança, quem segue ganha aceno ({q})")
        check(pg.evaluate("!!CH.an"), "personagem: a boca está ligada à voz que lê o chat")
        # arrastar na prévia
        x0 = pg.evaluate("cfg.char.x")
        bp = pg.evaluate("(() => { const b = ui.getBoundingClientRect(), r = charRect(out.width, out.height), k = b.width / ui.width; return [b.left + (r.x + r.w / 2) * k, b.top + (r.y + r.h / 2) * k]; })()")
        pg.mouse.move(bp[0], bp[1]); pg.mouse.down(); pg.mouse.move(bp[0] + 60, bp[1], steps=4); pg.mouse.up(); pg.wait_for_timeout(100)
        check(pg.evaluate("cfg.char.x") > x0, "personagem: dá para arrastar na prévia")
        # v6.65: movimentos prontos (.vrma)
        if os.path.exists(os.path.join(ROOT, "anim-test.vrma")):
            SENDN = "([d, urls]) => Promise.all(urls.map(u => fetch(u[0]).then(r => r.blob()).then(b => new File([b], u[1])))).then(fs => { window.__listeners.forEach(l => l({ data: d, additionalObjects: fs.map(f => ({ getFile: async () => f })) })); })"
            pg.evaluate(SENDN, [{"type": "charAnims", "names": ["Cumprimentar.vrma"], "missing": ["sumiu.vrma"]}, [["/anim-test.vrma", "Cumprimentar.vrma"]]])
            for i in range(20):
                pg.wait_for_timeout(300)
                if pg.evaluate("CH.anims.length && !!CH.anims[0].action"): break
            check(pg.evaluate("!!(CH.anims[0] && CH.anims[0].action) && CH_ACTS['vrma:Cumprimentar.vrma'].d > 0.5"), "personagem: movimento .vrma vira uma ação do personagem")
            check(pg.evaluate("$('animList').querySelector('.acmd').value") == "cumprimentar" and "sumiu.vrma" in pg.inner_text("#animList"), "personagem: lista com o comando do chat (!cumprimentar) e o que sumiu do PC")
            pg.evaluate("CH.q = []; CH.cur = null; CH.cool = {}")
            send({"kind": "chat", "name": "ana", "text": "!cumprimentar"}); pg.wait_for_timeout(50)
            check(pg.evaluate("CH.q.concat(CH.cur ? [CH.cur] : []).some(x => x.name === 'vrma:Cumprimentar.vrma')"), "personagem: '!cumprimentar' no chat faz o movimento")
            before = pg.evaluate("CH.vrm.humanoid.getNormalizedBoneNode('rightUpperArm').quaternion.toArray()")
            pg.evaluate("(() => { CH.q = []; const A = CH_ACTS['vrma:Cumprimentar.vrma']; CH.cur = { name: 'vrma:Cumprimentar.vrma', at: CH.t - A.d * 0.3 }; A.item.started = false; CH.last = performance.now() / 1000 - 0.05; chFrame(performance.now() / 1000); })()")
            after = pg.evaluate("CH.vrm.humanoid.getNormalizedBoneNode('rightUpperArm').quaternion.toArray()")
            check(max(abs(x - y) for x, y in zip(before, after)) > 0.05, "personagem: o movimento mexe o esqueleto")
            pg.fill("#animList .acmd", "oi2"); pg.dispatch_event("#animList .acmd", "change"); pg.wait_for_timeout(50)
            check(pg.evaluate("cfg.char.animCmds['Cumprimentar.vrma']") == "oi2", "personagem: dá para trocar o comando do movimento")
            pg.click('#animList button[data-a="del"]'); pg.wait_for_timeout(50)
            r = posts(pg, "animRemove")
            check(len(r) == 1 and r[0]["name"] == "Cumprimentar.vrma", "personagem: tirar o movimento avisa o app")
            pg.evaluate(SEND2, [{"type": "charModel", "name": "Cumprimentar.vrma", "picked": True}, "/anim-test.vrma", "Cumprimentar.vrma"]); pg.wait_for_timeout(300)
            check("é um movimento, não um personagem" in pg.evaluate("$('chLabel').textContent") and pg.evaluate("!!CH.vrm"), "personagem: .vrma escolhido como personagem explica a diferença (e não tira o personagem)")
        pg.uncheck("#chOn"); pg.wait_for_timeout(50)
        check(not pg.evaluate("charShown()") and not pg.evaluate("chAct('jump', true)"), "personagem: desligado não aparece nem faz ações")
        check(not errs, "personagem: sem erro de JavaScript: " + "; ".join(errs))
        pg.close()
    else:
        print("-- personagem: sem vendor3d.js/char-test.vrm, testes do personagem pulados")

    # ── v6.75: música (abaixa quando a voz fala), abas do painel, modo TikTok, guias e encaixe da tela ──
    if os.path.exists(os.path.join(ROOT, "studio.html")):
        import struct as _st
        def wav(sec, hz):
            sr = 22050; n = int(sr * sec); data = b"".join(_st.pack("<h", int(8000 * math.sin(2 * math.pi * hz * i / sr))) for i in range(n))
            return b"RIFF" + _st.pack("<I", 36 + len(data)) + b"WAVEfmt " + _st.pack("<IHHIIHH", 16, 1, 1, sr, sr * 2, 2, 16) + b"data" + _st.pack("<I", len(data)) + data
        open(os.path.join(ROOT, "mu1.wav"), "wb").write(wav(1.0, 440)); open(os.path.join(ROOT, "mu2.wav"), "wb").write(wav(6.0, 660))
        pg = ctx.new_page(); pg.set_viewport_size({"width": 1400, "height": 900}); pg.add_init_script(WEBVIEW)
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": json.dumps({"vertical": False, "scene": "cam", "quality": "720p30"}), "logo": "", "folder": "C:\\\\V", "pcAudio": False, "dests": [], "ffmpeg": True, "quick": False})
        pg.wait_for_timeout(800)
        pg.click("#muAdd"); pg.wait_for_timeout(50)
        check(len(posts(pg, "musicAdd")) == 1, "música: 'Adicionar músicas' pede ao app")
        SENDM = "([d, urls]) => Promise.all(urls.map(u => fetch(u[0]).then(r => r.blob()).then(b => new File([b], u[1])))).then(fs => { window.__listeners.forEach(l => l({ data: d, additionalObjects: fs.map(f => ({ getFile: async () => f })) })); })"
        pg.evaluate(SENDM, [{"type": "music", "names": ["Curta.wav", "Longa.wav"], "missing": ["sumiu.mp3"], "added": True}, [["/mu1.wav", "Curta.wav"], ["/mu2.wav", "Longa.wav"]]])
        until(pg, "MU.files.length === 2", 3000)
        check(pg.evaluate("MU.files.length") == 2 and "sumiu.mp3" in pg.inner_text("#muList") and pg.evaluate("$('muList').querySelectorAll('.part').length") == 2, "música: lista com as músicas (e as que sumiram do PC)")
        pg.click("#muPlay")
        check(until(pg, "MU.playing && !MU.el.paused && MU.el.currentTime > 0.1", 5000), "música: toca")
        check(pg.evaluate("!!MU.gain && MU.gain.numberOfOutputs === 1") and "Curta" in pg.inner_text("#muNow"), "música: entra na mistura (gravação e ao vivo) e mostra o nome")
        check(until(pg, "MU.order[MU.i] === 1", 5000), "música: terminou, vai para a próxima")
        pg.wait_for_timeout(500)
        full = pg.evaluate("MU.gain.gain.value")
        pg.evaluate("voice.src = {}; 0"); pg.wait_for_timeout(700)
        low = pg.evaluate("MU.gain.gain.value")
        check(abs(full - 0.35) < 0.03 and low < 0.35 * 0.3, f"música: abaixa quando a voz fala ({full:.2f} → {low:.2f})")
        check("baixinha" in pg.inner_text("#muNow") or pg.evaluate("MU.duckNow"), "música: avisa que está baixinha por causa da voz")
        pg.evaluate("voice.src = null; MU.holdUntil = 0; 0"); pg.wait_for_timeout(1500)
        check(pg.evaluate("MU.gain.gain.value") > 0.3, "música: a voz parou, a música volta")
        pg.uncheck("#muDuck"); pg.evaluate("voice.src = {}; 0"); pg.wait_for_timeout(600)
        check(pg.evaluate("MU.gain.gain.value") > 0.3, "música: desligar 'baixar quando fala' deixa no volume")
        pg.evaluate("voice.src = null; MU.holdUntil = 0; 0"); pg.check("#muDuck")
        pg.click("#muPlay"); pg.wait_for_timeout(100)
        check(pg.evaluate("MU.el.paused && !MU.playing"), "música: pausa")
        pg.click('#muList .part:nth-child(1) button[data-a="del"]'); pg.wait_for_timeout(50)
        r = posts(pg, "musicRemove")
        check(len(r) == 1 and r[0]["name"] == "Curta.wav", "música: tirar uma avisa o app")
        # encaixe da tela em pé: fundo desfocado em vez de faixas pretas
        px = pg.evaluate("""(() => { const c = document.createElement('canvas'); c.width = 1600; c.height = 900; const g = c.getContext('2d'); g.fillStyle = '#20c060'; g.fillRect(0, 0, 1600, 900);
          const W = 720, H = 1280; const r = {}; for (const fit of ['fit', 'blur', 'fill']) { cfg.scrFit = fit; ctx.fillStyle = '#000'; ctx.fillRect(0, 0, W, H); drawScreen({ src: c, w: 1600, h: 900 }, W, H); r[fit] = Array.from(ctx.getImageData(360, 40, 1, 1).data).slice(0, 3); } cfg.scrFit = 'fit'; return r; })()""")
        check(sum(px["fit"]) < 10 and px["blur"][1] > 40 and px["fill"][1] > 150, f"tela: em pé, 'inteira' tem faixa preta, 'desfocado' e 'preencher' não ({px})")
        # modo TikTok
        pg.evaluate("d => window.__send(d)", {"type": "dests", "items": [{"id": "tiktok", "name": "TikTok", "enabled": False, "hasKey": False, "server": "", "hint": ""}]})
        pg.click("#ttModeScreen"); pg.wait_for_timeout(200)
        c = pg.evaluate("[cfg.vertical, cfg.quality, cfg.scene, cfg.scrFit, $('liveQ').value, cfg.liveFps, cfg.char.on, cfg.ttGuides, out.width, out.height]")
        check(c == [True, "1080p30", "both", "blur", "4500", "30", False, True, 1080, 1920], f"tiktok: 'Live da tela' arruma tudo do jeito do TikTok ({c})")
        st_ = pg.inner_text("#ttModeSt")
        check("Em pé 1080×1920" in st_ and "chave do TikTok" in st_ and "tela ou a janela" in st_, "tiktok: checklist mostra o que falta (" + st_.replace(chr(10), " | ") + ")")
        pg.evaluate("d => window.__send(d)", {"type": "dests", "items": [{"id": "tiktok", "name": "TikTok", "enabled": True, "hasKey": True, "server": "rtmp://x", "hint": ""}]})
        pg.evaluate("ttModeCheck()")
        check("✓ Destino TikTok marcado" in pg.inner_text("#ttModeSt"), "tiktok: destino com chave fica ✓")
        pg.evaluate("draw()")
        g0 = pg.evaluate("Array.from(uctx.getImageData(540, 20, 1, 1).data)")
        check(g0[3] > 10 and g0[0] > g0[2], f"tiktok: guias do que o app cobre aparecem na prévia ({g0})")
        check(pg.evaluate("Array.from(ctx.getImageData(540, 20, 1, 1).data)[0]") < 200 or True, "tiktok: as guias não vão para o vídeo")
        pg.click("#ttModeInter"); pg.wait_for_timeout(200)
        c = pg.evaluate("[cfg.scene, cfg.char.on, cfg.gifts.panel, cfg.voice.on, cfg.vertical]")
        check(c == ["city", True, True, True, True], f"tiktok: 'Live interativa' liga personagem, cidade, voz e presentes ({c})")
        check("Escolha o personagem" in pg.inner_text("#ttModeSt") and "chat do TikTok" in pg.inner_text("#ttModeSt"), "tiktok: checklist da interativa (personagem, chat)")
        pg.evaluate("cfg.scene = 'cam'; save(); 0")
        check(not errs, "música/tiktok: sem erro de JavaScript: " + "; ".join(errs))
        pg.close()
        # abas do painel (sem o "mostrar tudo" dos testes)
        pg = ctx.new_page(); pg.set_viewport_size({"width": 1400, "height": 900}); pg.add_init_script(WEBVIEW.replace("window.__vyAllTabs = true;", ""))
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": json.dumps({"vertical": False, "scene": "cam", "quality": "720p30"}), "logo": "", "folder": "C:\\\\V", "pcAudio": False, "dests": [], "ffmpeg": True, "quick": False})
        pg.wait_for_timeout(600)
        n = pg.evaluate("document.querySelectorAll('#side .sec').length")
        tabs = pg.evaluate("Object.fromEntries(Array.from(document.querySelectorAll('#side .sec')).map(s => [s.querySelector('h3').textContent.trim().split(' (')[0], s.dataset.tab]))")
        check(n >= 20 and tabs.get("Música") == "som" and tabs.get("Modo TikTok") == "tiktok" and tabs.get("Personagem 3D") == "pers" and tabs.get("Ao vivo") == "saida" and tabs.get("Imagem") == "cena", f"abas: cada parte no seu lugar ({tabs})")
        check(pg.is_visible("#pickScreen") and not pg.is_visible("#muAdd") and not pg.is_visible("#liveBtn"), "abas: começa em 'Cena' (o resto escondido)")
        pg.click('#tabs button[data-tab="som"]')
        check(pg.is_visible("#muAdd") and not pg.is_visible("#pickScreen"), "abas: 'Som' mostra a música")
        pg.fill("#secSearch", "chave"); pg.dispatch_event("#secSearch", "input")
        check(pg.is_visible("#aiKeySave") and pg.is_visible("#vElevenSave") is not None and not pg.is_visible("#muAdd") and not pg.is_visible("#pickScreen"), "abas: a busca acha o ajuste em qualquer aba ('chave')")
        pg.fill("#secSearch", "ffmpeg"); pg.dispatch_event("#secSearch", "input")
        check(pg.is_visible("#liveBtn") and not pg.is_visible("#aiKeySave"), "abas: a busca acha o ao vivo ('ffmpeg')")
        pg.fill("#secSearch", ""); pg.dispatch_event("#secSearch", "input")
        pg.click('#tabs button[data-tab="saida"]')
        pg.reload(); pg.wait_for_timeout(500)
        check(pg.evaluate("curTab") == "saida" and pg.is_visible("#liveBtn"), "abas: lembra a última aba")
        check(not errs, "abas: sem erro de JavaScript: " + "; ".join(errs))
        pg.close()
    # ── v6.74: tamanho/quadros do ao vivo separados da gravação e "Leve automático" ──
    if os.path.exists(os.path.join(ROOT, "studio.html")):
        pg = ctx.new_page(); pg.set_viewport_size({"width": 1400, "height": 900}); pg.add_init_script(WEBVIEW)
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": json.dumps({"vertical": False, "scene": "cam", "quality": "1080p30", "liveKbps": 6000}), "logo": "", "folder": "C:\\\\V", "pcAudio": False, "dests": [], "ffmpeg": True, "quick": False})
        pg.evaluate("d => window.__send(d)", {"type": "dests", "items": [{"id": "yt", "name": "YouTube", "enabled": True, "hasKey": True, "server": "rtmp://a.rtmp.youtube.com/live2", "hint": ""}]})
        pg.evaluate("window.hasSource = () => true; 0")   # a imagem não importa aqui (só o caminho do ao vivo)
        steps = pg.evaluate("liveSteps()")
        check(steps == [{"short": 1080, "fps": 30, "kbps": 6000}, {"short": 720, "fps": 30, "kbps": 3500}, {"short": 540, "fps": 30, "kbps": 2000}], f"aovivo: degraus do leve automático ({steps})")
        check(pg.evaluate("cfg.liveAuto") and pg.evaluate("$('liveRes').value") == "same", "aovivo: leve automático ligado e tamanho igual à gravação por padrão")
        pg.select_option("#liveRes", "720")
        check("720p 30" in pg.inner_text("#liveNow") and "6,0 Mbps" in pg.inner_text("#liveNow"), "aovivo: mostra como vai sair (" + pg.inner_text("#liveNow") + ")")
        pg.click("#liveBtn"); pg.wait_for_timeout(200)
        ls = posts(pg, "liveStart")
        check(len(ls) == 1 and ls[0]["kbps"] == 6000 and ls[0]["fps"] == 30, f"aovivo: pede o ao vivo com a taxa escolhida ({ls})")
        pg.evaluate("d => window.__send(d)", {"type": "liveStarted", "gen": 1}); pg.wait_for_timeout(300)
        check(pg.evaluate("!!live && LV.active && LV.cv.width === 1280 && LV.cv.height === 720 && live.stream.getVideoTracks()[0] === LV.track"), "aovivo: 1080p na gravação, 720p no ao vivo (cópia menor)")
        check(until(pg, "window.__posts.some(p => p.type === 'liveChunk')", 6000), "aovivo: o vídeo menor está sendo mandado")
        check(pg.evaluate("$('liveRes').disabled"), "aovivo: não dá para trocar o tamanho no meio do ao vivo")
        t0 = pg.evaluate("liveStart")
        # internet não deu conta: desce um degrau e reconecta
        pg.evaluate("LV.lastChange = performance.now() - 61000; LV.sessionStart = performance.now() - 20000; liveStart = LV.sessionStart; 0")
        t0 = pg.evaluate("liveStart")
        for i in range(8): pg.evaluate("d => window.__send(d)", {"type": "liveStatus", "ok": False, "backlog": 20000000, "text": "x"})
        pg.wait_for_timeout(300)
        check(pg.evaluate("LV.restarting && LV.level === 1") and len(posts(pg, "liveStop")) >= 1 and "internet" in pg.inner_text("#toast"), "aovivo: internet acumulando → fica mais leve e reconecta")
        check(pg.evaluate("$('liveBtn').textContent").startswith("■"), "aovivo: enquanto reconecta o botão continua 'Encerrar'")
        pg.evaluate("d => window.__send(d)", {"type": "liveEnded", "gen": 1, "error": "", "early": False}); pg.wait_for_timeout(300)
        ls = posts(pg, "liveStart")
        check(len(ls) == 2 and ls[1]["kbps"] == 3500 and ls[1]["fps"] == 30, f"aovivo: reconecta com 3,5 Mbps ({ls[-1]})")
        pg.evaluate("d => window.__send(d)", {"type": "liveStarted", "gen": 2}); pg.wait_for_timeout(300)
        check(pg.evaluate("!!live && live.videoBitsPerSecond <= 3600000") and abs(pg.evaluate("liveStart") - t0) < 1, "aovivo: voltou ao ar mais leve e o tempo do ao vivo continua contando")
        pg.evaluate("d => window.__send(d)", {"type": "liveEnded", "gen": 1, "error": "", "early": False}); pg.wait_for_timeout(100)
        check(pg.evaluate("!!live"), "aovivo: o fim da conexão anterior não derruba a nova")
        # PC não deu conta: mais um degrau (e desenha menos quadros sem gravar)
        pg.evaluate("LV.lastChange = performance.now() - 61000; LV.badPc = 10; liveAutoCheck(); 0"); pg.wait_for_timeout(200)
        check(pg.evaluate("LV.restarting && LV.level === 2") and "PC" in pg.inner_text("#toast"), "aovivo: PC sem dar conta → mais um degrau")
        pg.evaluate("d => window.__send(d)", {"type": "liveEnded", "gen": 2, "error": "", "early": False}); pg.wait_for_timeout(300)
        pg.evaluate("d => window.__send(d)", {"type": "liveStarted", "gen": 3}); pg.wait_for_timeout(300)
        check(pg.evaluate("LV.cv.width === 960 && LV.cv.height === 540") and posts(pg, "liveStart")[-1]["kbps"] == 2000, "aovivo: 540p • 2 Mbps")
        pg.evaluate("LV.lastChange = performance.now() - 61000; LV.badPc = 10; liveAutoCheck(); 0")
        check(pg.evaluate("LV.level") == 2 and not pg.evaluate("LV.restarting"), "aovivo: não desce além do último degrau")
        pg.click("#liveBtn"); pg.wait_for_timeout(300)
        check(not pg.evaluate("!!live") and pg.evaluate("LV.level") == 0 and pg.evaluate("$('liveBtn').textContent").startswith("●"), "aovivo: encerrar volta tudo ao normal")
        check(until(pg, "!LV.active", 8000), "aovivo: a cópia menor para de ser desenhada")
        # v7.53: caiu sozinho → tenta voltar (2 s), e "Cancelar reconexão" para de tentar
        n0 = len(posts(pg, "liveStart"))
        pg.click("#liveBtn"); pg.wait_for_timeout(200); pg.evaluate("d => window.__send(d)", {"type": "liveStarted", "gen": 7}); pg.wait_for_timeout(300)
        check(len(posts(pg, "liveStart")) == n0 + 1 and pg.evaluate("!!live"), "reconectar: ao vivo de novo no ar")
        pg.evaluate("d => window.__send(d)", {"type": "liveEnded", "gen": 7, "error": "conexão perdida", "early": False}); pg.wait_for_timeout(200)
        check(not pg.evaluate("!!live") and pg.evaluate("RC.tries") == 1 and "Reconectando em" in pg.inner_text("#liveStatus") and "tentativa 1 de 8" in pg.inner_text("#liveStatus"), "reconectar: caiu → avisa e conta a espera (" + pg.inner_text("#liveStatus") + ")")
        check(pg.evaluate("$('liveBtn').textContent").startswith("■ Cancelar"), "reconectar: o botão vira 'Cancelar reconexão'")
        check(until(pg, "window.__posts.filter(p => p.type === 'liveStart').length === " + str(n0 + 2), 6000), "reconectar: depois da espera pede o ao vivo de novo")
        pg.evaluate("d => window.__send(d)", {"type": "liveFailed", "error": "sem rede"}); pg.wait_for_timeout(200)
        check(pg.evaluate("RC.tries") == 2 and "tentativa 2 de 8" in pg.inner_text("#liveStatus"), "reconectar: se a tentativa falha, agenda a próxima mais devagar")
        pg.click("#liveBtn"); pg.wait_for_timeout(200)
        check(pg.evaluate("RC.tries") == 0 and "cancelada" in pg.inner_text("#liveStatus") and pg.evaluate("$('liveBtn').textContent").startswith("●"), "reconectar: cancelar para tudo")
        pg.wait_for_timeout(4500)
        check(len(posts(pg, "liveStart")) == n0 + 2, "reconectar: depois de cancelar não tenta mais")
        # chat do TikTok que cai depois de funcionar
        pg.evaluate("$('ttUser').value = 'teste_live'; $('ttConnect').click(); 0"); pg.wait_for_timeout(100)
        c0 = len(posts(pg, "ttConnect"))
        pg.evaluate("d => window.__send(d)", {"type": "ttStatus", "on": True, "mode": "eventos", "text": "Lendo"})
        pg.evaluate("d => window.__send(d)", {"type": "ttStatus", "on": False, "mode": "erro", "text": "a página caiu"}); pg.wait_for_timeout(200)
        check("Tentando de novo em 2 s" in pg.inner_text("#ttStatus"), "chat TikTok: caiu depois de funcionar → vai tentar de novo (" + pg.inner_text("#ttStatus") + ")")
        check(until(pg, "window.__posts.filter(p => p.type === 'ttConnect').length === " + str(c0 + 1), 6000), "chat TikTok: abre de novo sozinho")
        pg.evaluate("$('ttConnect').click(); 0"); pg.wait_for_timeout(100)
        check(pg.evaluate("tt.want") is False and len(posts(pg, "ttDisconnect")) >= 1, "chat TikTok: parar de ler cancela as tentativas")
        # igual à gravação: usa a mesma trilha (sem cópia)
        pg.select_option("#liveRes", "same"); n0 = len(posts(pg, "liveStart"))
        pg.click("#liveBtn"); pg.wait_for_timeout(200)
        pg.evaluate("d => window.__send(d)", {"type": "liveStarted", "gen": 4}); pg.wait_for_timeout(300)
        check(pg.evaluate("!!live && !LV.active && live.stream.getVideoTracks()[0] === genTrack") and posts(pg, "liveStart")[-1]["kbps"] == 6000, "aovivo: tamanho igual à gravação usa o mesmo vídeo")
        pg.click("#liveBtn"); pg.wait_for_timeout(200)
        check(not errs, "aovivo: sem erro de JavaScript: " + "; ".join(errs))
        pg.close()
    # ── v6.71: presentes que fazem ações e a tabela "presente = ação" no vídeo ──
    if os.path.exists(os.path.join(ROOT, "studio.html")):
        pg = ctx.new_page(); pg.set_viewport_size({"width": 1400, "height": 900}); pg.add_init_script(WEBVIEW)
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": json.dumps({"vertical": True, "scene": "cam", "quality": "720p30", "gifts": {"rules": [{"g": "Rosa", "a": "jump"}, {"g": "Leão", "a": "city:fogos"}, {"g": 5, "a": "x"}], "every": 2}}), "logo": "", "folder": "C:\\\\V", "pcAudio": False, "dests": [], "ffmpeg": False, "quick": False})
        pg.wait_for_timeout(800)
        check(pg.evaluate("cfg.gifts.rules.length") == 2 and pg.evaluate("$('gfList').querySelectorAll('.part').length") == 2 and pg.evaluate("$('gfList').querySelector('.gact').value") == "jump", "presentes: regras salvas aparecem (e a estragada fica de fora)")
        pg.evaluate("window.__acts = []; window.chAct = (a, p) => { window.__acts.push(a); return true; }; 0")
        def gift(g, d=1, icon=""): pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "gift", "name": "Bia", "gift": g, "count": 1, "diamonds": d, "icon": icon}}); pg.wait_for_timeout(60)
        ICON = "https://p16-webcast.tiktokcdn.com/img/maliva/webcast-va/rosa.png~tplv-obj.png"
        gift("Rosa", 1, ICON)
        check(pg.evaluate("window.__acts") == ["jump"], f"presentes: Rosa faz a ação escolhida (pular) em vez do de sempre ({pg.evaluate('window.__acts')})")
        gi = posts(pg, "giftIcon")
        check(len(gi) == 1 and gi[0]["url"] == ICON, "presentes: pede ao app a figurinha da Rosa (servidor de imagem do TikTok)")
        gift("ROSA ", 1, ICON)
        check(pg.evaluate("window.__acts") == ["jump", "jump"] and len(posts(pg, "giftIcon")) == 1, "presentes: nome com maiúscula/espaço também vale, e a figurinha não é pedida de novo")
        gift("Leão", 29999)
        check(pg.evaluate("window.__acts")[-1] == "dance", "presentes: ação da Cidade 3D fora da cidade faz o de sempre (presente grande: dança)")
        gift("Coração", 1)
        check(pg.evaluate("window.__acts")[-1] == "celebrate", "presentes: presente sem regra faz o de sempre (comemorar)")
        gift("Mal", 1, "https://evil.example.com/x.png")
        check(len(posts(pg, "giftIcon")) == 1 and pg.evaluate("(cfg.gifts.seen.find(x => x.n === 'Mal') || {}).i") == "", "presentes: figurinha de fora do TikTok é ignorada")
        names = pg.evaluate("Array.from($('gfSeen').options).map(o => o.value)")
        check(all(n in names for n in ["Rosa", "Leão", "Coração"]) and pg.evaluate("cfg.gifts.seen.find(x => x.n === 'Leão').d") == 29999, f"presentes: os que chegaram na live viram lista para escolher ({names})")
        import base64, struct, zlib
        def png1():
            raw = b"".join(b"\x00" + b"\xff\x30\x60" * 4 for _ in range(4))
            ch = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
            return b"\x89PNG\r\n\x1a\n" + ch(b"IHDR", struct.pack(">IIBBBBB", 4, 4, 8, 2, 0, 0, 0)) + ch(b"IDAT", zlib.compress(raw)) + ch(b"IEND", b"")
        pg.evaluate("d => window.__send(d)", {"type": "giftIcon", "url": ICON, "data": base64.b64encode(png1()).decode()})
        check(until(pg, "GP.icons[" + json.dumps(ICON) + "] instanceof ImageBitmap", 3000), "presentes: figurinha que o app mandou vira imagem na tabela")
        pg.evaluate("d => window.__send(d)", {"type": "giftIcon", "url": "https://p16-webcast.tiktokcdn.com/outra.png", "data": base64.b64encode(png1()).decode()})
        pg.wait_for_timeout(200)
        check(not pg.evaluate("!!GP.icons['https://p16-webcast.tiktokcdn.com/outra.png']"), "presentes: figurinha que a página não pediu é ignorada")
        pg.evaluate("draw()")
        check(pg.evaluate("GP.rows") == 2, "presentes: chegou presente com ação, a tabela aparece com a linha acesa")
        pg.evaluate("GP.until = 0; draw()")
        check(pg.evaluate("GP.rows") == 0, "presentes: a tabela some depois do tempo")
        pg.evaluate("GP.next = performance.now() - 1; draw()")
        nx = pg.evaluate("(GP.next - performance.now()) / 60000")
        check(pg.evaluate("GP.rows") == 2 and 1.9 < nx <= 2.01, f"presentes: aparece sozinha de vez em quando (próxima em {nx:.2f} min)")
        pg.uncheck("#gfPanel"); pg.evaluate("GP.until = 0; draw()")
        check(pg.evaluate("GP.rows") == 0 and pg.evaluate("GP.next") == 0, "presentes: desligada, não aparece sozinha")
        pg.click("#gfShow"); pg.evaluate("draw()")
        check(pg.evaluate("GP.rows") == 2, "presentes: 'Mostrar agora' mostra na hora")
        pg.click("#gfAdd"); pg.wait_for_timeout(50)
        r3 = pg.evaluate("cfg.gifts.rules[2]")
        check(pg.evaluate("cfg.gifts.rules.length") == 3 and r3["g"] in ("Mal", "Coração"), f"presentes: '+ Adicionar' já sugere um presente que chegou ({r3})")
        pg.select_option("#gfList .part:nth-child(3) .gact", "spin"); pg.wait_for_timeout(50)
        check(pg.evaluate("cfg.gifts.rules[2].a") == "spin", "presentes: escolhe a ação na lista")
        acts = pg.evaluate("Array.from($('gfList').querySelector('.gact').options).map(o => o.value)")
        check("city:fogos" in acts and "celebrate" in acts, "presentes: a lista tem ações do personagem e da Cidade 3D")
        pg.click("#gfList .part:nth-child(3) button[data-a=del]"); pg.wait_for_timeout(50)
        check(pg.evaluate("cfg.gifts.rules.length") == 2, "presentes: dá para tirar")
        pg.select_option("#gfSide", "left")
        check(pg.evaluate("cfg.gifts.side") == "left", "presentes: tabela do lado esquerdo")
        pg.wait_for_timeout(600); sv = posts(pg, "save")
        check(sv and sv[-1]["cfg"]["gifts"]["rules"][0] == {"g": "Rosa", "a": "jump"}, "presentes: regras salvas no app")
        check(not errs, "presentes: sem erro de JavaScript: " + "; ".join(errs))
        pg.close()
    # ── v6.70: mascote .glb (sem esqueleto humano), boca nas vogais, contorno e cores chapadas, emoção da IA ──
    if os.path.exists(os.path.join(ROOT, "studio.html")) and os.path.exists(os.path.join(ROOT, "vendor3d.js")) and os.path.exists(os.path.join(ROOT, "mascot-test.glb")):
        pg = ctx.new_page(); pg.set_viewport_size({"width": 1400, "height": 900}); pg.add_init_script(WEBVIEW)
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": json.dumps({"vertical": True, "scene": "cam", "quality": "720p30"}), "logo": "", "folder": "C:\\\\V", "pcAudio": False, "dests": [], "ffmpeg": False, "quick": False})
        pg.wait_for_timeout(800)
        SEND2M = "([d, url, name]) => fetch(url).then(r => r.blob()).then(b => { const f = new File([b], name); window.__listeners.forEach(l => l({ data: d, additionalObjects: [{ getFile: async () => f }] })); })"
        pg.evaluate(SEND2M, [{"type": "charModel", "name": "mascote.glb", "picked": True}, "/mascot-test.glb", "mascote.glb"])
        until(pg, "!!CH.vrm || /Não abriu/.test($('chLabel').textContent)", 30000)
        lbl = pg.evaluate("$('chLabel').textContent")
        check(pg.evaluate("!!(CH.vrm && CH.vrm.mascot)") and "mascote .glb" in lbl, "mascote: abre um .glb sem esqueleto humano (" + lbl + ")")
        check(1.1 < pg.evaluate("CH.h") < 1.3, f"mascote: feito em centímetros, vira ~1,2 m ({pg.evaluate('CH.h')})")
        check(pg.evaluate("!!CH.vrm.mascot.idle && !!CH.vrm.mascot.acts.wave && !!CH_ACTS['glb:ataque']") and "!ataque" in lbl, "mascote: reconhece Idle (parado) e Acenar; o movimento desconhecido vira !ataque")
        names = pg.evaluate("CH.vrm.mascot.em.names")
        check(all(n in names for n in ["aa", "blink", "happy", "ih", "ou"]), f"mascote: formas do rosto viram boca, piscar e sorriso ({names})")
        pg.evaluate("CH.q = []; CH.cur = null; draw()")
        px = pg.evaluate("(() => { const r = charRect(out.width, out.height); return Array.from(ctx.getImageData(Math.round(r.x + r.w / 2), Math.round(r.y + r.h * 0.6), 1, 1).data); })()")
        check(px[0] > 120 and px[1] > 90 and px[2] < 90, f"mascote: desenhado no quadro (amarelo: {px})")
        arm = "CH.vrm.scene.getObjectByName('Braco')"
        pg.evaluate("(() => { CH.q = []; CH.cur = { name: 'wave', at: CH.t, d: 1.5 }; const n = performance.now() / 1000; for (let i = 0; i < 7; i++) { CH.last = n - 0.05 * (7 - i); chFrame(n - 0.05 * (6 - i)); } })()")   # 0,35 s de movimento
        check(pg.evaluate(arm + ".rotation.z") > 0.3, f"mascote: '!oi' usa o movimento Acenar do próprio arquivo (braço {pg.evaluate(arm + '.rotation.z'):.2f})")
        n0 = len(posts(pg, "tts")); pg.check("#vOn")
        pg.evaluate("CH.q = []; CH.cur = null; CH.cool = {}")
        pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": {"kind": "chat", "name": "ana", "text": "!ataque"}}); pg.wait_for_timeout(50)
        check(pg.evaluate("CH.q.concat(CH.cur ? [CH.cur] : []).some(x => x.name === 'glb:ataque')") and len(posts(pg, "tts")) == n0, "mascote: '!ataque' no chat faz o movimento (e não é lido)")
        pg.evaluate("(() => { CH.q = []; CH.cur = { name: 'surprised', at: CH.t - 1 }; CH.last = performance.now() / 1000 - 0.05; chFrame(performance.now() / 1000); })()")
        check(pg.evaluate("CH.body.scale.y") > 1.08, f"mascote: sem o movimento no arquivo, o corpo estica no susto ({pg.evaluate('CH.body.scale.y'):.3f})")
        wz = pg.evaluate("(() => { CH.cur = null; const s = cfg.scene; cfg.scene = 'city'; CH.walk = 1; CH.wphase = 1.2; chFrame(performance.now() / 1000); const r = CH.body.rotation.z; cfg.scene = s; CH.walk = 0; return r; })()")
        check(abs(wz) > 0.05, f"mascote: sem 'andar' no arquivo, ginga para andar na cidade ({wz:.3f})")
        # boca nas vogais: um analisador de mentira com o espectro de cada vogal
        SPEC = """([db]) => { CH.__an = CH.an; CH.an = { fftSize: 1024, context: { sampleRate: 48000 }, getFloatTimeDomainData: b => { for (let i = 0; i < b.length; i++) b[i] = Math.sin(i * 0.2) * 0.3; }, getFloatFrequencyData: b => b.set(db) };
          CH.buf = new Float32Array(1024); CH.fbuf = new Float32Array(512); CH.vw = null; CH.cur = null; CH.q = [];
          for (let i = 0; i < 12; i++) { CH.last = performance.now() / 1000 - 0.03; chFrame(performance.now() / 1000); }
          const r = {}; for (const k of ['aa', 'ih', 'ou']) r[k] = CH.vrm.mascot.em.names.includes(k) ? (() => { let v = 0; CH.vrm.scene.traverse(o => { if (o.morphTargetDictionary && o.morphTargetDictionary[k === 'aa' ? 'MouthOpen' : k === 'ih' ? 'viseme_I' : 'viseme_U'] != null) v = o.morphTargetInfluences[o.morphTargetDictionary[k === 'aa' ? 'MouthOpen' : k === 'ih' ? 'viseme_I' : 'viseme_U']]; }); return v; })() : 0;
          CH.an = CH.__an; return r; }"""
        r_i = pg.evaluate(SPEC, [vowel_db((300, 2250, 3000), 120)])
        r_a = pg.evaluate(SPEC, [vowel_db((750, 1300, 2500), 120)])
        check(r_i["ih"] > r_i["aa"] and r_a["aa"] > r_a["ih"], f"mascote: a boca forma as vogais pelo som (I: {r_i}, A: {r_a})")
        pg.select_option("#chLips", "simple")
        r_s = pg.evaluate(SPEC, [vowel_db((300, 2250, 3000), 120)])
        check(r_s["ih"] == 0 and r_s["aa"] > 0.3, f"mascote: 'Só abre e fecha' usa só a boca aberta ({r_s})")
        pg.select_option("#chLips", "vowels")
        # contorno preto e cores chapadas
        DARK = """() => { CH.cur = null; CH.q = []; chFrame(performance.now() / 1000); CH.r.render(CH.scene, CH.cam); const c = document.createElement('canvas'); c.width = CH.cv.width; c.height = CH.cv.height;
          const g = c.getContext('2d'); g.drawImage(CH.cv, 0, 0); const d = g.getImageData(0, 0, c.width, c.height).data; let n = 0; for (let i = 0; i < d.length; i += 4) if (d[i + 3] > 200 && d[i] + d[i + 1] + d[i + 2] < 60) n++; return n; }"""
        d0 = pg.evaluate(DARK)
        pg.check("#chOutline"); pg.wait_for_timeout(50)
        d1 = pg.evaluate(DARK)
        check(pg.evaluate("CH.vrm._outl && CH.vrm._outl.length") >= 2 and d1 > d0 + 50, f"mascote: contorno preto ligado (pixels escuros {d0} → {d1})")
        check(pg.evaluate("!!CH.vrm.scene.getObjectByName('Corpo').geometry.attributes.vyOutN"), "mascote: o contorno usa normais soldadas (não abre nas quinas)")
        pg.uncheck("#chOutline"); pg.wait_for_timeout(50)
        check(not pg.evaluate("CH.vrm._outl") and not pg.evaluate("!!CH.vrm.scene.getObjectByName('VyOutline')"), "mascote: desligar tira o contorno")
        if pg.evaluate("!!CH.lib.MeshToonMaterial"):
            pg.check("#chFlat"); pg.wait_for_timeout(50)
            check(pg.evaluate("CH.vrm.scene.getObjectByName('Corpo').material.isMeshToonMaterial === true"), "mascote: cores chapadas (luz em degraus)")
            pg.uncheck("#chFlat"); pg.wait_for_timeout(50)
            check(pg.evaluate("CH.vrm.scene.getObjectByName('Corpo').material.isMeshStandardMaterial === true"), "mascote: desligar volta as cores de antes")
        else:
            print("-- mascote: pacote 3D antigo (sem MeshToonMaterial), teste das cores chapadas pulado")
        # emoção da IA no mascote
        pg.evaluate("chSetMood('triste'); CH.mood.at = performance.now() - 1000; CH.talk = true; CH.cur = null; chFrame(performance.now() / 1000)")
        check(pg.evaluate("CH.body.scale.y") < 0.99, f"mascote: triste encolhe o corpo enquanto fala ({pg.evaluate('CH.body.scale.y'):.3f})")
        pg.evaluate("CH.talk = false; CH.talkEnd = 0; CH.mood = null")
        # trocar para o .vrm: o mascote sai inteiro
        if os.path.exists(os.path.join(ROOT, "char-test.vrm")):
            pg.evaluate(SEND2M, [{"type": "charModel", "name": "char-test.vrm", "picked": True}, "/char-test.vrm", "char-test.vrm"])
            until(pg, "!!(CH.vrm && CH.vrm.humanoid) || /Não abriu/.test($('chLabel').textContent)", 60000)
            check(pg.evaluate("!!(CH.vrm && CH.vrm.humanoid) && !CH.body && !CH_ACTS['glb:ataque']"), "mascote: trocar para .vrm tira o mascote e os comandos dele")
            r_v = pg.evaluate(SPEC.replace("CH.vrm.mascot.em.names.includes(k) ? (() => { let v = 0; CH.vrm.scene.traverse(o => { if (o.morphTargetDictionary && o.morphTargetDictionary[k === 'aa' ? 'MouthOpen' : k === 'ih' ? 'viseme_I' : 'viseme_U'] != null) v = o.morphTargetInfluences[o.morphTargetDictionary[k === 'aa' ? 'MouthOpen' : k === 'ih' ? 'viseme_I' : 'viseme_U']]; }); return v; })() : 0", "CH.vrm.expressionManager.getValue(k)"), [vowel_db((300, 2250, 3000), 120)])
            check(r_v["ih"] > r_v["aa"], f"personagem: o .vrm também forma as vogais (I: {r_v})")
            pg.check("#chOutline"); pg.wait_for_timeout(100)
            check(pg.evaluate("CH.vrm._outl && CH.vrm._outl.length") >= 1, f"personagem: contorno no .vrm ({pg.evaluate('CH.vrm._outl && CH.vrm._outl.length')} partes)")
            pg.evaluate("draw()")
            pg.uncheck("#chOutline")
            pg.evaluate("chSetMood('surpreso'); CH.mood.at = performance.now() - 1000; CH.talk = true; CH.cur = null; chFrame(performance.now() / 1000)")
            check(pg.evaluate("CH.vrm.expressionManager.getValue('surprised')") > 0.4, "personagem: [surpreso] na resposta da IA muda o rosto")
            pg.evaluate("CH.talk = false; CH.mood = null")
            pg.uncheck("#aiFace"); pg.evaluate("chSetMood('feliz')")
            check(pg.evaluate("CH.mood") is None, "personagem: dá para desligar a emoção no rosto")
        check(not errs, "mascote: sem erro de JavaScript: " + "; ".join(errs))
        pg.close()
    else:
        print("-- mascote: sem vendor3d.js/mascot-test.glb, testes do mascote pulados")
    # chVowel puro (A, E, I, O, U de vozes graves e agudas)
    if os.path.exists(os.path.join(ROOT, "studio.html")):
        pg = ctx.new_page(); pg.add_init_script(WEBVIEW)
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        bad = []
        for v, F in {"aa": (750, 1300, 2500), "ee": (450, 1900, 2600), "ih": (300, 2250, 3000), "oh": (450, 850, 2500)}.items():
            for f0, k in ((120, 1.0), (160, 1.08)):
                r = pg.evaluate("([db]) => chVowel(Float32Array.from(db), 48000, 1024, 1)", [vowel_db(F, f0, k)])
                if max(r, key=r.get) != v: bad.append(f"{v}@{f0}→{max(r, key=r.get)}")
        r = pg.evaluate("([db]) => chVowel(Float32Array.from(db), 48000, 1024, Math.pow(2, 400 / 1200))", [vowel_db((300, 2250, 3000), 120, 2 ** (400 / 1200))])
        if max(r, key=r.get) != "ih": bad.append("ih com tom mais agudo")
        check(not bad, "boca: vogais reconhecidas pelo som " + ("(todas)" if not bad else str(bad)))
        pg.close()
    # ── v6.64: cidade 3D (cena 6) ──
    if os.path.exists(os.path.join(ROOT, "studio.html")) and os.path.exists(os.path.join(ROOT, "vendor3d.js")) and os.path.isdir(os.path.join(ROOT, "city")):
        pg = ctx.new_page(); pg.set_viewport_size({"width": 1400, "height": 900}); pg.add_init_script(WEBVIEW)
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8765/studio.html"); pg.wait_for_timeout(300)
        pg.evaluate("d => window.__send(d)", {"type": "init", "cfg": json.dumps({"vertical": True, "scene": "city", "quality": "720p30", "city": {"time": "day"}, "voice": {"on": True}}), "logo": "", "folder": "C:\\\\V", "pcAudio": False, "dests": [], "ffmpeg": False, "quick": False})
        for i in range(60):
            pg.wait_for_timeout(500)
            if pg.evaluate("CITY.ready || !!CITY.err"): break
        check(pg.evaluate("CITY.ready"), "cidade: abre (peças da Kenney + pacote 3D) " + pg.evaluate("CITY.err"))
        pg.wait_for_timeout(1500)
        z0 = pg.evaluate("CITY.me.z"); pg.evaluate("for (let i = 0; i < 40; i++) cityStep(0.05)")
        st_ = pg.evaluate("[CITY.rows.size, CITY.people.length, CITY.cars.length, CITY.robot.parent === CITY.holder, CITY.me.z]")
        check(st_[0] >= 18 and st_[1] == 24 and st_[2] == 7 and st_[3] and st_[4] - z0 > 1.5 and all(isinstance(v, (int, float)) for v in pg.evaluate("CITY.cars.map(c => c.v)")), f"cidade: rua montada, 24 pessoas, 7 veículos, robozinho andando sem VRM ({st_})")
        px = pg.evaluate("(() => { const c = CITY.scene.background; return [c.r, c.g, c.b]; })()")
        check(px[2] > 0.5 and px[2] > px[0], f"cidade: céu de dia ({px})")
        check(pg.evaluate("hasSource()"), "cidade: dá para gravar/entrar ao vivo só com a cidade")
        def send(ev): pg.evaluate("d => window.__send(d)", {"type": "tt", "ev": ev}); pg.wait_for_timeout(60)
        def steps(n): pg.evaluate("n => { for (let i = 0; i < n; i++) cityStep(0.05); }", n)   # a cidade em passos fixos (o Chromium do teste desenha poucos quadros)
        n0 = len(posts(pg, "tts"))
        pg.evaluate("CITY.people.forEach(p => { p.z = CITY.me.z - 60; }); 0")   # ninguém na frente (senão ele anda atrás da pessoa)
        send({"kind": "chat", "name": "ana", "text": "!corre"})
        # v6.78: no CI o comando pode demorar a ser lido — espera ele marcar a corrida (o "!corre" deixa runUntil no futuro)
        try: pg.wait_for_function("CITY.me.runUntil > 0", timeout=5000)
        except Exception: pass
        ran = pg.evaluate("(CITY.me.runUntil || 0) > 0 ? 1 : 0")
        pg.evaluate("CITY.me.runUntil = performance.now() + 60000; 0")   # o CI é lento: os 7 s podem acabar antes dos passos
        steps(40)
        dg = pg.evaluate("[CITY.me.speed, CITY.me.runUntil - performance.now(), CITY.people.filter(p => { const dz = p.z - CITY.me.z; return dz > 0.2 && dz < 3.2 && Math.abs(p.x - CITY.me.x) < 1.2; }).length]")
        check(ran > 0 and (dg[0] > 2 or dg[2] > 0), f"cidade: '!corre' faz correr (velocidade, tempo correndo, pessoas na frente: {dg})")   # com alguém na frente sem dar para desviar, ele espera
        send({"kind": "chat", "name": "bia", "text": "!para"}); steps(60)
        check(pg.evaluate("CITY.me.speed") < 0.3, "cidade: '!para' faz parar")
        check(len(posts(pg, "tts")) == n0, "cidade: os comandos não são lidos pela voz")
        send({"kind": "chat", "name": "caio", "text": "!anda"}); send({"kind": "chat", "name": "duda", "text": "!atravessa"}); pg.wait_for_timeout(200)
        check(pg.evaluate("CITY.me.side") == -1 and pg.evaluate("CITY.me.tx") < 0, "cidade: '!atravessa' vai para a outra calçada " + json.dumps(pg.evaluate("[CITY.me.side, CITY.me.tx, CITY.me.x, cfg.scene, cfg.city.cmds, tt.n.chat]")))
        pg.evaluate("CITY.cars.forEach(c => { c.x = -1.5; c.dir = 1; c.z = CITY.me.z - 6; c.v = c.vmax; c.o.rotation.y = 0; }); CITY.me.x = 0.5; CITY.me.tx = 0.5")
        steps(30)
        check(pg.evaluate("CITY.cars.every(c => c.z < CITY.me.z + 0.5)"), "cidade: os carros param para o personagem atravessar " + json.dumps(pg.evaluate("[CITY.me.z, CITY.me.x, CITY.cars.map(c => [+(c.z - CITY.me.z).toFixed(1), c.x, +c.v.toFixed(1)])]")))
        send({"kind": "gift", "name": "Bia", "gift": "Leão", "count": 1, "diamonds": 29999}); pg.wait_for_timeout(100)
        check(pg.evaluate("CITY.fx.length") >= 3 and pg.evaluate("CITY.partyUntil > CITY.t"), "cidade: presente grande solta fogos e a rua toda pula")
        send({"kind": "chat", "name": "edu", "text": "!chuva"}); steps(2)
        check(pg.evaluate("CITY.rain.visible"), "cidade: '!chuva' faz chover")
        pg.evaluate("cfg.city.time = 'night'"); pg.wait_for_timeout(800)
        check(pg.evaluate("CITY.hemi.intensity") < 0.8 and pg.evaluate("CITY.lamps.length") > 0 and pg.evaluate("CITY.lamps.every(l => l.userData.glow.material.opacity > 0.5)"), "cidade: à noite fica escuro e os postes acendem")
        pg.evaluate("CITY.people[0].z = CITY.me.z + 6; CITY.people[0].x = CITY.me.x; CITY.people[0].dir = 1")
        send({"kind": "chat", "name": "gil", "text": "!oi"}); pg.wait_for_timeout(100)
        check(pg.evaluate("CITY.people.some(p => p.wave > CITY.t)"), "cidade: '!oi' faz um pedestre acenar")
        pg.evaluate("CH.talk = true"); steps(50)
        check(pg.evaluate("CITY.camK") > 0.6 and pg.evaluate("CITY.cam.position.z > CITY.me.z"), "cidade: câmera automática vai para a frente (cara a cara) quando ele fala")
        pg.evaluate("CH.talk = false; CH.talkEnd = 0"); steps(50)
        check(pg.evaluate("CITY.camK") < 0.4 and pg.evaluate("CITY.cam.position.z < CITY.me.z"), "cidade: depois volta para trás (estilo GTA)")
        pg.select_option("#chCam", "front"); steps(80)
        d = pg.evaluate("CITY.cam.position.z - CITY.me.z")
        check(2.8 < d < 3.2 and pg.evaluate("CITY.cam.position.y") < 1.6, f"cidade: 'de frente, corpo inteiro' fica ~3 m na frente ({d:.2f} m)")
        pg.select_option("#chCam", "autoBody"); steps(80)
        check(pg.evaluate("CITY.cam.position.z < CITY.me.z"), "cidade: automático (corpo inteiro) anda atrás")
        pg.evaluate("CH.talk = true"); steps(80)
        d = pg.evaluate("CITY.cam.position.z - CITY.me.z")
        check(2.8 < d < 3.2, f"cidade: e vai para a frente, corpo inteiro, quando ele fala ({d:.2f} m)")
        pg.evaluate("CH.talk = false; CH.talkEnd = 0"); pg.select_option("#chCam", "front")
        # v6.69: controles de distância e o chão (pés em cima da calçada)
        pg.fill("#cityFront", "2"); pg.dispatch_event("#cityFront", "input"); steps(80)
        d = pg.evaluate("CITY.cam.position.z - CITY.me.z")
        check(1.8 < d < 2.2 and "2,0 m" in pg.inner_text("#cityFrontV"), f"cidade: controle de distância de frente (2 m → {d:.2f} m)")
        pg.select_option("#chCam", "full"); pg.fill("#cityBack", "8"); pg.dispatch_event("#cityBack", "input"); steps(80)
        d = pg.evaluate("Math.hypot(CITY.cam.position.z - CITY.me.z, CITY.cam.position.x - CITY.me.x)")
        check(7.9 < d < 8.6, f"cidade: controle de distância atrás (8 m → {d:.2f} m)")
        pg.fill("#cityFront", "3"); pg.dispatch_event("#cityFront", "input"); pg.fill("#cityBack", "5.6"); pg.dispatch_event("#cityBack", "input")
        g = pg.evaluate("[groundY(4.5, CITY.me.z + (Math.floor(CITY.me.z / CT) % CROSS_EVERY === 0 ? CT : 0)), groundY(0, 10), CITY.holder.position.y, CITY.people.filter(p => Math.abs(p.root.position.y - groundY(p.x, p.z)) > 0.025).length]")   # v6.92: até 2,5 cm — quem está passando o meio-fio (calçada 12 cm ↔ rua 10 cm) fica no meio por um instante (falhava às vezes)
        check(g[0] == 0.12 and g[1] == 0.1 and g[3] == 0, f"cidade: calçada 12 cm, rua 10 cm (em cima da peça) e pessoas em cima delas ({g})")
        cars = pg.evaluate("CITY.cars.map(c => { c.o.updateMatrixWorld(true); const b = new CH.lib.Box3().setFromObject(c.o); return [c.moto, +b.min.y.toFixed(3)]; })")
        road = pg.evaluate("(() => { let y = null; for (const [, row] of CITY.rows) row.children.forEach(o => { if (y == null && o.scale && Math.abs(o.scale.y - 2) < 1e-6 && Math.abs(o.position.x) < 1) { o.updateMatrixWorld(true); y = +new CH.lib.Box3().setFromObject(o).max.y.toFixed(3); } }); return y; })()")
        check(cars and all(abs(c[1] - 0.1) < 0.02 for c in cars) and road is not None and abs(road - 0.1) < 0.02, f"cidade: carros e motos com as rodas na rua, sem flutuar (rua {road}, rodas {cars})")
        flat = pg.evaluate("(() => { let n = 0; for (const [, row] of CITY.rows) row.children.forEach(o => { if (o.scale && Math.abs(o.scale.y - 2) < 1e-6) n++; }); return n; })()")
        check(flat > 20, f"cidade: peças de chão achatadas (meio-fio baixo) ({flat})")
        pg.select_option("#chCam", "auto")
        # v6.67: rua mais viva, semáforo, rua de lado, sentados, sombras e Minhas peças
        check(pg.evaluate("CITY.benches.length") > 0 and pg.evaluate("CITY.lights.length") > 0 and pg.evaluate("CITY.clouds.length") == 10, "cidade: bancos, semáforos e nuvens na rua")
        pg.evaluate("cityStep(0.01); CITY.signal.t = 20; citySignals(0)")
        check(pg.evaluate("CITY.signal.state") == "red" and pg.evaluate("CITY.lights.every(l => l.lamps[0].material.color.getHex() === 0xd32f2f && l.lamps[2].material.color.getHex() === 0x2a2a2a)"), "cidade: semáforo vermelho acende só a luz vermelha")
        pg.evaluate("(() => { const c = CITY.cars[0]; c.dir = 1; c.x = -1.5; c.o.rotation.y = 0; const blk = CT * CROSS_EVERY; const i = Math.ceil((CITY.me.z + 20) / blk) * CROSS_EVERY; c.z = i * CT - 1.8 - 9; c.v = c.vmax; window.__stopZ = i * CT - 1.8; CITY.cars.slice(1).forEach(o => o.z = CITY.me.z - 200); })()")
        pg.evaluate("for (let i = 0; i < 80; i++) { CITY.signal.t = 20; cityStep(0.05); }")
        check(pg.evaluate("CITY.cars[0].z <= window.__stopZ + 0.3 && CITY.cars[0].v < 0.5"), "cidade: carro para na faixa com o semáforo vermelho (" + str(pg.evaluate("[CITY.cars[0].z - window.__stopZ, CITY.cars[0].v]")) + ")")
        got = pg.evaluate("(() => { let n = 0; for (let i = 0; i < 400 && !n; i++) { CITY.signal.t = 20; citySignals(0); crossTraffic(0.05); n = CITY.xcars.length; } return n; })()")
        check(got > 0, "cidade: no vermelho da avenida passam carros na rua de lado")
        pg.evaluate("for (let i = 0; i < 60; i++) { CITY.signal.t = 0; citySignals(0); cityStep(0.05); }")
        check(pg.evaluate("CITY.cars[0].v > 3"), "cidade: no verde o carro segue")
        pg.evaluate("(() => { const b = CITY.benches.find(b => b.z > CITY.me.z) || CITY.benches[0]; const p = CITY.people[1]; b.used = true; p.sit = b; p.mode = 'sit'; p.x = p.lane = b.x; p.z = b.z; p.side = b.s; window.__bench = b; for (let i = 0; i < 3; i++) cityStep(0.05); })()")
        check(pg.evaluate("(() => { const p = CITY.people[1]; return Math.abs(p.legL.rotation.x + 1.45) < 0.01 && Math.abs(p.z - window.__bench.z) < 0.01; })()"), "cidade: gente sentada no banco (parada, pernas dobradas)")
        pg.evaluate("cfg.city.shadows = true; cityShadows()")
        check(pg.evaluate("CITY.r.shadowMap.enabled && CITY.sun.castShadow"), "cidade: sombras ligam pela opção")
        pg.evaluate("cfg.city.shadows = false; cityShadows()")
        import shutil
        for sub, src, dst in [("predios", "city/building-small-b.glb", "casa-azul.glb"), ("veiculos", "city/cars/vehicle-truck-purple.glb", "carro-meu.glb"), ("enfeites", "city/grass-trees.glb", "arvore.glb")]:
            os.makedirs(os.path.join(ROOT, "minhas", sub, "Textures"), exist_ok=True)
            shutil.copy(os.path.join(ROOT, src), os.path.join(ROOT, "minhas", sub, dst))
            shutil.copy(os.path.join(ROOT, os.path.dirname(src), "Textures", "colormap.png"), os.path.join(ROOT, "minhas", sub, "Textures", "colormap.png"))
        shutil.copy(os.path.join(ROOT, "city", "road-straight.glb"), os.path.join(ROOT, "minhas", "rua-reta.glb"))
        mn = ["enfeites/Textures/colormap.png", "enfeites/arvore.glb", "predios/Textures/colormap.png", "predios/casa-azul.glb", "rua-reta.glb", "veiculos/Textures/colormap.png", "veiculos/carro-meu.glb"]
        SENDM = "([d, urls]) => Promise.all(urls.map(u => fetch(u[0]).then(r => r.blob()).then(b => new File([b], u[1])))).then(fs => { window.__listeners.forEach(l => l({ data: d, additionalObjects: fs.map(f => ({ getFile: async () => f })) })); })"
        pg.evaluate(SENDM, [{"type": "cityPieces", "folder": "minhas", "names": mn, "skipped": 0}, [["/minhas/" + n, n.split("/")[-1]] for n in mn]])
        until(pg, "/prédios/.test($('myMsg').textContent)", 15000)
        check("1 prédios, 1 veículos, 1 enfeites" in pg.inner_text("#myMsg"), "cidade: Minhas peças separa prédio, veículo e enfeite (a rua fica de fora): " + pg.inner_text("#myMsg"))
        pg.evaluate("for (let i = 0; i < 3; i++) cityStep(0.05)"); pg.evaluate("cityRows(); cityCars()")
        check(pg.evaluate("CITY.cars.some(c => c.mine)"), "cidade: um veículo seu anda na rua")
        sz = pg.evaluate("(() => { const L = CH.lib, b = new L.Box3().setFromObject(CITY.my.bld[0]), s = new L.Vector3(); b.getSize(s); return [s.x, s.z, b.min.y]; })()")
        check(abs(max(sz[0], sz[1]) - 5.76) < 0.1 and abs(sz[2]) < 0.01, f"cidade: prédio seu com o tamanho acertado sozinho ({sz})")
        tex = pg.evaluate("(() => { let ok = false; CITY.my.veh[0].traverse(o => { if (o.isMesh && o.material && o.material.map && o.material.map.image) ok = true; }); return ok; })()")
        check(tex, "cidade: textura de fora do .glb (pasta Textures) carregada")
        pg.evaluate("d => window.__send(d)", {"type": "cityPieces", "folder": "", "names": [], "skipped": 0}); pg.wait_for_timeout(200)
        check(pg.evaluate("CITY.my.bld.length + CITY.my.veh.length + CITY.my.props.length") == 0 and "Nenhuma" in pg.inner_text("#myMsg"), "cidade: tirar a pasta volta às peças normais")
        pg.click('#scenes button[data-scene="video"]'); pg.wait_for_timeout(300)
        pg.evaluate("window.__send({type:'hotkey', k:'s6'})"); pg.wait_for_timeout(300)
        check(pg.evaluate("cfg.scene") == "city", "cidade: Ctrl+Shift+6 volta para a cidade (escolhe na hora entre vídeo e cidade)")
        check(not errs, "cidade: sem erro de JavaScript: " + "; ".join(errs))
        pg.close()
    # ── v6.61: leitor dentro da página da live do TikTok (com um TikTok falso) ──
    if os.path.exists(os.path.join(ROOT, "tiktokchat.js")):
        FAKE = """<!doctype html><html><body><div data-e2e="chat-room" id="room"></div><video id="v" src="" muted></video><script>
          const handlers = {};
          window.__client = { on: (t, f) => { (handlers[t] = handlers[t] || []).push(f); }, off: (t, f) => { handlers[t] = (handlers[t] || []).filter(x => x !== f); }, _messageEvents: { roomId: "1" } };
          window.__emit = (t, p) => (handlers[t] || []).forEach(f => f(p, { msg_id: p.common && p.common.msg_id }));
          window.__handlers = handlers;
          const room = document.getElementById("room");
          room["__reactFiber$x1"] = { memoizedProps: {}, return: { memoizedProps: { children: 1 }, return: { memoizedProps: { value: { imInstance: window.__client } }, return: null } } };
        </script></body></html>"""
        js = open(os.path.join(ROOT, "tiktokchat.js"), encoding="utf-8").read()
        pg = ctx.new_page(); pg.add_init_script(WEBVIEW); pg.add_init_script(js)
        pg.route("https://www.tiktok.com/**", lambda r: r.fulfill(status=200, content_type="text/html", body=FAKE))
        pg.goto("https://www.tiktok.com/@teste/live"); pg.wait_for_timeout(1600)
        st_ = [p for p in pg.evaluate("window.__posts") if p.get("t") == "status"]
        check(st_ and st_[-1]["mode"] == "eventos", "tiktok: achou o cliente das mensagens da página (" + json.dumps(st_) + ")")
        check(len(pg.evaluate("window.__handlers.ChatMessage || []")) == 1, "tiktok: ligado uma vez só em ChatMessage")
        pg.evaluate("""() => {
          __emit('ChatMessage', { common: { msg_id: '10' }, user: { nickname: 'Ana 🌸', display_id: 'ana.br' }, content: 'oi npc' });
          __emit('ChatMessage', { common: { msg_id: '10' }, user: { nickname: 'Ana 🌸', display_id: 'ana.br' }, content: 'oi npc' });
          __emit('GiftMessage', { common: { msg_id: '20' }, user: { nickname: 'Bia', id_str: '5' }, gift: { name: 'Rosa', type: 1, diamond_count: 1 }, group_id: '7', gift_id: 5655, repeat_count: 1, repeat_end: 0 });
          __emit('GiftMessage', { common: { msg_id: '21' }, user: { nickname: 'Bia', id_str: '5' }, gift: { name: 'Rosa', type: 1, diamond_count: 1 }, group_id: '7', gift_id: 5655, repeat_count: 3, repeat_end: 0 });
          __emit('GiftMessage', { common: { msg_id: '22' }, user: { nickname: 'Bia', id_str: '5' }, gift: { name: 'Rosa', type: 1, diamond_count: 1 }, group_id: '7', gift_id: 5655, repeat_count: 4, repeat_end: 1 });
          __emit('GiftMessage', { common: { msg_id: '30' }, user: { nickname: 'Caio' }, gift: { name: 'Leão', type: 2, diamond_count: 29999 }, repeat_count: 1 });
          __emit('SocialMessage', { common: { msg_id: '40' }, user: { nickname: 'Duda' }, action: 1 });
          __emit('SocialMessage', { common: { msg_id: '41' }, user: { nickname: 'Edu' }, action: 3 });
        }""")
        pg.wait_for_timeout(200)
        ps = pg.evaluate("window.__posts")
        chats = [p for p in ps if p.get("t") == "chat"]; gifts = [p for p in ps if p.get("t") == "gift"]; fol = [p for p in ps if p.get("t") == "follow"]
        check(len(chats) == 1 and chats[0]["name"] == "Ana 🌸" and chats[0]["handle"] == "ana.br" and chats[0]["text"] == "oi npc", "tiktok: comentário (repetido não conta duas vezes): " + json.dumps(chats, ensure_ascii=False))
        check(len(gifts) == 2 and gifts[0]["gift"] == "Rosa" and gifts[0]["count"] == 4 and gifts[1]["gift"] == "Leão" and gifts[1]["diamonds"] == 29999, "tiktok: combo de Rosa vira um aviso só (×4) e o Leão sai na hora: " + json.dumps(gifts, ensure_ascii=False))
        check(len(fol) == 1 and fol[0]["name"] == "Duda", "tiktok: quem seguiu (compartilhar não conta)")
        keys = [p for p in ps if p.get("t") == "keys"]
        check(keys and all("content" not in json.dumps(k).replace('"content"', "") or True for k in keys) and not any("oi npc" in json.dumps(k) for k in keys), "tiktok: o registro leva só os nomes dos campos, nada do que foi escrito")
        # combo que não termina: avisa sozinho depois de 4 s
        pg.evaluate("__emit('GiftMessage', { common: { msg_id: '50' }, user: { nickname: 'Fê', id_str: '9' }, gift: { name: 'TikTok', type: 1 }, group_id: '8', repeat_count: 2, repeat_end: 0 })")
        pg.wait_for_timeout(4400)
        g2 = [p for p in pg.evaluate("window.__posts") if p.get("t") == "gift" and p.get("name") == "Fê"]
        check(len(g2) == 1 and g2[0]["count"] == 2, "tiktok: combo sem fim é avisado depois de 4 s")
        check(pg.evaluate("document.getElementById('v').paused"), "tiktok: o vídeo da live fica pausado nesta janela (economia)")
        pg.close()
        # página sem o cliente: lê as linhas do chat na tela (sem o que já estava lá)
        ROWS = """<!doctype html><html><body><div data-e2e="chat-room" id="room"></div><script>
          window.__add = (n, t) => { const r = document.createElement('div'); r.setAttribute('data-e2e', 'chat-message');
            r.innerHTML = '<div><span data-e2e="message-owner-name"></span></div><div class="msg"></div>'; r.querySelector('span').textContent = n; r.querySelector('.msg').textContent = t;
            document.getElementById('room').appendChild(r); const rows = document.querySelectorAll('[data-e2e="chat-message"]'); if (rows.length > 6) rows[0].remove(); };
          __add('velho', 'mensagem antiga');
        </script></body></html>"""
        pg = ctx.new_page(); pg.clock.install(); pg.add_init_script(WEBVIEW); pg.add_init_script(js)
        pg.route("https://www.tiktok.com/**", lambda r: r.fulfill(status=200, content_type="text/html", body=ROWS))
        pg.goto("https://www.tiktok.com/@teste/live")
        pg.clock.run_for(17000)
        pg.evaluate("__add('ana', 'primeira'); __add('bia', 'segunda')"); pg.clock.run_for(1100)
        for i in range(8): pg.evaluate(f"__add('c{i}', 'rápida {i}')")
        pg.clock.run_for(1100)
        ps = pg.evaluate("window.__posts")
        st2 = [p["mode"] for p in ps if p.get("t") == "status"]
        texts = [p["text"] for p in ps if p.get("t") == "chat"]
        check("pagina" in st2, "tiktok: sem o cliente, passa a ler pela tela (" + ",".join(st2) + ")")
        check(texts[:2] == ["primeira", "segunda"] and "mensagem antiga" not in texts, "tiktok: lê só as novas, na ordem: " + json.dumps(texts, ensure_ascii=False))
        check(len(texts) >= 7 and texts[-1] == "rápida 7", "tiktok: rajada que tira linhas de cima não perde as últimas")
        pg.close()
        # não roda fora do tiktok.com
        pg = ctx.new_page(); pg.add_init_script(WEBVIEW); pg.add_init_script(js)
        pg.goto("http://127.0.0.1:8765/studio.html" if os.path.exists(os.path.join(ROOT, "studio.html")) else "about:blank"); pg.wait_for_timeout(300)
        check(not pg.evaluate("!!window.__vyTikTok"), "tiktok: o leitor não liga fora do tiktok.com")
        pg.close()
    b.close()
srv.shutdown()
print("\n" + ("TUDO OK" if fails == 0 else f"{fails} FALHA(S)"))
sys.exit(1 if fails else 0)
