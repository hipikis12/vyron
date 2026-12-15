#!/usr/bin/env python3
"""v7.0 — Microfone da versão web (VYRON.Server/wwwroot/app/audiokit.js) num Chromium com microfone falso:
  • a cadeia entrega som; o corte de fundo manual no máximo cala; "aperte para falar" só transmite com a tecla;
  • microfone fechado = silêncio e a cadeia dorme; trocar opção reabre sem trocar a trilha enviada;
  • com a supressão de ruído com IA (RNNoise do servidor) — carregada sob a CSP do site ('wasm-unsafe-eval');
  • a tela Configurações › Voz e áudio abre e o medidor anda;
  • com o LiveKit de verdade: a outra pessoa recebe o som tratado, e nada quando o microfone fecha.
Uso: python3 test_audio_web.py <pasta com audiokit.js> [<pasta do @sapphi-red/web-noise-suppressor/dist> [<livekit-server> <livekit-client.umd.js>]]
"""
import base64, functools, hashlib, hmac, http.server, json, os, shutil, subprocess, sys, tempfile, threading, time
from playwright.sync_api import sync_playwright

ROOT = os.path.abspath(sys.argv[1])
WNS = os.path.abspath(sys.argv[2]) if len(sys.argv) > 2 else ""
LKS = os.path.abspath(sys.argv[3]) if len(sys.argv) > 3 else ""
LKJS = os.path.abspath(sys.argv[4]) if len(sys.argv) > 4 else ""
# v7.40: sem blob: nos scripts (o corte de fundo é o arquivo /app/gate-worklet.js), igual à página do app com o Tencent desligado
CSP = "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; connect-src 'self' ws://127.0.0.1:7880 http://127.0.0.1:7880; worker-src 'self'; media-src 'self' blob:"

d = tempfile.mkdtemp()
shutil.copy(os.path.join(ROOT, "audiokit.js"), d)
os.makedirs(os.path.join(d, "app")); shutil.copy(os.path.join(ROOT, "gate-worklet.js"), os.path.join(d, "app"))   # v7.40
os.makedirs(os.path.join(d, "vendor"))
if WNS:
    shutil.copy(os.path.join(WNS, "rnnoise", "workletProcessor.js"), os.path.join(d, "vendor", "rnnoise-worklet.js"))
    for f in ("rnnoise.wasm", "rnnoise_simd.wasm"): shutil.copy(os.path.join(WNS, f), os.path.join(d, "vendor", f))
if LKJS: shutil.copy(LKJS, os.path.join(d, "lk.js"))
open(os.path.join(d, "index.html"), "w").write('<!doctype html><meta charset="utf-8"><body><div id="box"></div>' +
    ('<script src="/lk.js"></script>' if LKJS else "") + '<script src="/audiokit.js"></script></body>')

class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
    def end_headers(self):
        self.send_header("Content-Security-Policy", CSP)
        super().end_headers()
    def guess_type(self, path): return "application/wasm" if str(path).endswith(".wasm") else super().guess_type(path)
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8783), functools.partial(H, directory=d))
threading.Thread(target=srv.serve_forever, daemon=True).start()

fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Áudio da web::" + msg, flush=True)

# pico (dB) do que sai numa trilha, medido por ~1,6 s
PEAK = """async (t) => {
  const ctx = window.__mctx || (window.__mctx = new AudioContext());
  await ctx.resume();
  const src = ctx.createMediaStreamSource(new MediaStream([t])), an = ctx.createAnalyser(); an.fftSize = 2048; src.connect(an);
  const buf = new Float32Array(an.fftSize); let peak = 0;
  const end = performance.now() + 1600;
  while (performance.now() < end) { an.getFloatTimeDomainData(buf); for (const v of buf) peak = Math.max(peak, Math.abs(v)); await new Promise(r => setTimeout(r, 30)); }
  src.disconnect(); return 20 * Math.log10(peak + 1e-9);
}"""

lk = None
try:
    with sync_playwright() as p:
        kw = {"executable_path": os.environ["CHROMIUM_PATH"]} if os.environ.get("CHROMIUM_PATH") else {}
        b = p.chromium.launch(args=["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream", "--autoplay-policy=no-user-gesture-required"], **kw)
        c = b.new_context(permissions=["microphone"]); pg = c.new_page()
        errs = []; pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto("http://127.0.0.1:8783/"); pg.wait_for_timeout(300)
        check(pg.evaluate("VyAudio.supported"), "o Chromium tem o processamento de áudio do VYRON")
        pg.evaluate("VyAudio.set({ ai: false, gate: false, ptt: false, inVol: 100 })")
        pg.evaluate("async () => { window.t1 = await VyAudio.acquire(); }")
        base = pg.evaluate(PEAK, pg.evaluate_handle("window.t1"))
        check(base > -40, f"o microfone tratado entrega som ({base:.1f} dB)")
        pg.evaluate("VyAudio.set({ gate: true, gateAuto: false, gateDb: 0 })"); pg.wait_for_timeout(200)
        shut = pg.evaluate(PEAK, pg.evaluate_handle("window.t1"))
        check(shut < base - 30, f"corte de fundo no limite máximo cala o microfone ({shut:.1f} dB)")
        pg.evaluate("VyAudio.set({ gate: false, ptt: true, pttKey: 'Backquote', pttRelease: 0 })"); pg.wait_for_timeout(200)
        idle = pg.evaluate(PEAK, pg.evaluate_handle("window.t1"))
        pg.keyboard.down("Backquote"); pg.wait_for_timeout(100)
        held = pg.evaluate(PEAK, pg.evaluate_handle("window.t1"))
        pg.keyboard.up("Backquote"); pg.wait_for_timeout(200)
        check(idle < base - 30 and held > -40, f"aperte para falar: calado sem a tecla ({idle:.1f} dB), som com a tecla ({held:.1f} dB)")
        pg.evaluate("VyAudio.set({ ptt: false })")
        pg.evaluate("VyAudio.setTransmit(false)"); pg.wait_for_timeout(300)
        st = pg.evaluate("VyAudio._state.ctx.state")
        mute = pg.evaluate(PEAK, pg.evaluate_handle("window.t1"))
        check(mute < base - 30 and st == "suspended", f"microfone fechado: silêncio ({mute:.1f} dB) e a cadeia dorme ({st})")
        pg.evaluate("VyAudio.setTransmit(true)")
        old = pg.evaluate("VyAudio._state.out.id")
        pg.evaluate("VyAudio.set({ ns: false })"); pg.wait_for_timeout(300)
        again = pg.evaluate(PEAK, pg.evaluate_handle("window.t1"))
        check(pg.evaluate("VyAudio._state.out.id") == old and again > -40, f"trocar opção reabre o microfone sem trocar a trilha enviada ({again:.1f} dB)")
        vol = pg.evaluate("() => { VyAudio.set({ outVol: 50 }); const a = new Audio(); VyAudio.applyOut(a, 0.8); return a.volume; }")
        # v7.37: o volume geral segue a curva do ouvido (50% → 0,5³ = 0,125); o 0,8 já é o ganho da pessoa
        check(abs(vol - 0.1) < 0.01, f"volume do som: ganho 0,8 × geral 50% (curva: 0,125) = {vol}")
        if WNS:
            pg.evaluate("VyAudio.set({ ai: true, outVol: 100 })"); pg.wait_for_timeout(800)
            ai = pg.evaluate("VyAudio.aiActive"); err = pg.evaluate("VyAudio._state.aiErr || ''")
            check(ai, "supressão de ruído com IA (RNNoise) carregou sob a CSP do site " + err)
            lv = pg.evaluate(PEAK, pg.evaluate_handle("window.t1"))
            check(lv == lv and lv < 10, f"com a IA o som continua saindo sem estourar ({lv:.1f} dB)")
        # tela de configurações
        pg.evaluate("VyAudio.renderSettings(document.getElementById('box'), { toast: () => {} })"); pg.wait_for_timeout(300)
        check(pg.locator("#audMic").count() == 1 and pg.locator("#audAi").count() == 1 and pg.locator("#audKey").count() == 1, "Configurações › Voz e áudio abre com microfone, IA e tecla")
        pg.evaluate("VyAudio.set({ ai: false, gate: true, gateAuto: true })"); pg.wait_for_timeout(1500)   # o bipe do microfone falso não é voz: a IA o apaga
        w = pg.evaluate("""async () => { let m = 0; for (let i = 0; i < 40; i++) { m = Math.max(m, parseFloat(document.getElementById('audLvl').style.width) || 0); await new Promise(r => setTimeout(r, 60)); } return m; }""")
        check(w > 30, f"o medidor mostra o som do microfone (até {w:.0f}%)")   # o microfone falso bipa e fica em silêncio: o maior em ~2,5 s
        pg.check("input[name=audMode][value=ptt]"); pg.click("#audKey"); pg.keyboard.press("KeyB"); pg.wait_for_timeout(100)
        check(pg.evaluate("VyAudio.prefs.pttKey") == "KeyB" and "B" in pg.inner_text("#audKey"), "escolher a tecla do aperte para falar")
        pg.evaluate("() => { VyAudio.release(window.t1); }")
        check(pg.evaluate("VyAudio._state.ctx === null"), "soltou o microfone: nada fica aberto")
        check(not errs, "sem erros na página " + "; ".join(errs[:3]))

        if LKS and LKJS:
            KEY, SECRET, ROOM = "devkey", "secret", "voz-audio"
            def b64(x): return base64.urlsafe_b64encode(x).rstrip(b"=").decode()
            def token(identity):
                now = int(time.time())
                pl = {"iss": KEY, "sub": identity, "name": identity, "nbf": now - 10, "exp": now + 3600,
                      "video": {"room": ROOM, "roomJoin": True, "canPublish": True, "canSubscribe": True, "canPublishSources": ["microphone"]}}
                h = b64(json.dumps({"alg": "HS256", "typ": "JWT"}).encode()) + "." + b64(json.dumps(pl).encode())
                return h + "." + b64(hmac.new(SECRET.encode(), h.encode(), hashlib.sha256).digest())
            lk = subprocess.Popen([LKS, "--dev", "--bind", "127.0.0.1", "--node-ip", "127.0.0.1", "--port", "7880"], stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT)
            time.sleep(3)
            ana = c.new_page(); ana.goto("http://127.0.0.1:8783/"); bob = b.new_context(permissions=["microphone"]).new_page(); bob.goto("http://127.0.0.1:8783/")
            ana.evaluate("""async (tok) => {
              VyAudio.set({ ai: false, gate: false, ptt: false });
              const LK = window.LivekitClient; const room = window.room = new LK.Room();
              await room.connect("ws://127.0.0.1:7880", tok);
              window.t = await VyAudio.acquire();
              window.pub = await room.localParticipant.publishTrack(window.t, { source: LK.Track.Source.Microphone, name: "microphone", dtx: true, red: true });
            }""", token("u1_ana"))
            bob.evaluate("""async (tok) => {
              const LK = window.LivekitClient; const room = window.room = new LK.Room();
              room.on(LK.RoomEvent.TrackSubscribed, (t) => { if (t.kind === "audio") { window.rt = t; const el = t.attach(); document.body.appendChild(el); el.play().catch(() => {}); } });
              await room.connect("ws://127.0.0.1:7880", tok);
            }""", token("u2_bob"))
            ENERGY = """async () => { if (!window.rt) return -1; let e = 0; (await window.rt.receiver.getStats()).forEach(r => { if (r.type === "inbound-rtp") e = (r.bytesReceived || 0) / 1000; }); return e; }"""   # kB recebidos
            bob.wait_for_timeout(3000)
            e1 = bob.evaluate(ENERGY); bob.wait_for_timeout(2500); e2 = bob.evaluate(ENERGY)
            check(e2 - e1 > 3, f"LiveKit: o Bruno recebe o som tratado da Ana ({e1:.1f} → {e2:.1f} kB)")
            # v7.02: o anel de fala mede o som recebido aqui mesmo (como voice.js/room.html: AnalyserNode na trilha remota)
            RMS = """async () => { if (!window.rt) return -1; const ctx = window.tctx = window.tctx || new AudioContext(); await ctx.resume().catch(() => {});
              const src = ctx.createMediaStreamSource(new MediaStream([window.rt.mediaStreamTrack])); const an = ctx.createAnalyser(); an.fftSize = 1024; src.connect(an);
              const buf = new Float32Array(1024); let m = 0;
              for (let i = 0; i < 40; i++) { an.getFloatTimeDomainData(buf); let s = 0; for (const v of buf) s += v * v; m = Math.max(m, Math.sqrt(s / buf.length)); await new Promise(r => setTimeout(r, 60)); }
              src.disconnect(); return m; }"""
            r1 = bob.evaluate(RMS)
            check(r1 > 0.0005, f"anel de fala: o som que chega pelo LiveKit é medido no navegador (maior nível {r1:.4f}; voz conta acima de 0.012)")
            print(f"     (nível do bipe do microfone falso recebido: {r1:.4f})")
            ana.evaluate("async () => { VyAudio.setTransmit(false); await window.pub.mute(); }"); bob.wait_for_timeout(1500)
            e3 = bob.evaluate(ENERGY); bob.wait_for_timeout(2500); e4 = bob.evaluate(ENERGY)
            check(e4 - e3 < max(0.5, (e2 - e1) * 0.15), f"LiveKit: microfone fechado = quase nada chega ({e3:.1f} → {e4:.1f} kB)")
            r2 = bob.evaluate(RMS)
            check(0 <= r2 < 0.012, f"anel de fala: microfone fechado não acende o anel (nível {r2:.4f})")
        b.close()
finally:
    if lk: lk.terminate()
print("\n" + ("TUDO OK" if fails == 0 else f"{fails} FALHA(S)"))
sys.exit(1 if fails else 0)
