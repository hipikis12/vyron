# v6.76 — testes do VyCaps (VYRON.Server/wwwroot/app/caps.js): selos de qualidade, recomendação, escada de quem
# transmite, ajuste de quem assiste e o teste de envio de verdade (contra um servidor local que lê devagar ou rápido).
# Uso: python3 test_caps.py <pasta com caps.js>
import json, os, sys, threading, time, http.server, functools
from playwright.sync_api import sync_playwright
ROOT = sys.argv[1]
SLOW_KBPS = 3000

class H(http.server.SimpleHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass
    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0); got = 0
        slow = self.path.startswith("/slow")
        if self.path.startswith("/fail"):
            self.send_response(500); self.send_header("Content-Length", "0"); self.end_headers(); self.close_connection = True; return
        t0 = time.time()
        try:
            while got < n:
                chunk = self.rfile.read(min(32768, n - got))
                if not chunk: break
                got += len(chunk)
                if slow:   # lê no ritmo de SLOW_KBPS
                    wait = got * 8 / (SLOW_KBPS * 1000) - (time.time() - t0)
                    if wait > 0: time.sleep(wait)
        except Exception: return
        body = json.dumps({"bytes": got, "auth": self.headers.get("Authorization", ""), "ver": self.headers.get("X-Vyron-Version", "")}).encode()
        self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(body))); self.end_headers(); self.wfile.write(body)
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8769), functools.partial(H, directory=ROOT))
threading.Thread(target=srv.serve_forever, daemon=True).start()
open(os.path.join(ROOT, "caps-test.html"), "w").write('<!doctype html><meta charset="utf-8"><body><script src="caps.js"></script></body>')

fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Qualidade da web::" + msg.replace("\n", " ")[:900], flush=True)

Q = [{"id": "540p30", "w": 960, "h": 540, "fps": 30, "kbps": 1500}, {"id": "720p30", "w": 1280, "h": 720, "fps": 30, "kbps": 3500},
     {"id": "1080p15", "w": 1920, "h": 1080, "fps": 15, "kbps": 4000}, {"id": "1080p30", "w": 1920, "h": 1080, "fps": 30, "kbps": 7000},
     {"id": "720p60", "w": 1280, "h": 720, "fps": 60, "kbps": 6000}, {"id": "1080p60", "w": 1920, "h": 1080, "fps": 60, "kbps": 11000}]
def rep(cores=8, h264=False, vp9=False, up=20000, sw=1920, sh=1080, hz=60):
    return {"cores": cores, "hw": {"h264": h264, "vp9": vp9}, "upKbps": up, "screen": {"w": sw, "h": sh, "hz": hz}}

with sync_playwright() as p:
    b = p.chromium.launch(args=["--enable-unsafe-swiftshader", "--use-angle=swiftshader"])
    pg = b.new_page(); pg.goto("http://127.0.0.1:8769/caps-test.html"); pg.wait_for_timeout(200)
    check(pg.evaluate("!!window.VyCaps"), "caps: módulo carregou")
    J = "([q, r, m, x]) => VyCaps.judge(q, r, m, x)"
    REC = "([qs, r, m]) => VyCaps.recommend(qs, r, m, q => false, q => 120 + (q.h > 720 || q.fps > 30 ? 1500 : 0)).id"
    # placa de vídeo + internet boa + tela 144 Hz: jogo vai em 1080p60
    check(pg.evaluate(REC, [Q, rep(cores=6, h264=True, up=30000, hz=144), "game"]) == "1080p60", "caps: placa de vídeo e internet boa → jogo em 1080p 60")
    # sem placa de vídeo, 4 núcleos: 1080p60 não aguenta; recomenda 720p30
    j = pg.evaluate(J, [Q[5], rep(cores=4, up=30000), "game", 1620])
    check(j["level"] == "no" and "processador" in j["why"], f"caps: 4 núcleos sem placa → 1080p 60 não aguenta ({j})")
    check(pg.evaluate(REC, [Q, rep(cores=4, up=30000), "game"]) == "720p30", "caps: 4 núcleos sem placa → recomenda 720p 30")
    # internet fraca (3 Mbps de envio): 1080p30 não, recomenda 540p30
    j = pg.evaluate(J, [Q[3], rep(cores=12, h264=True, up=3000), "game", 1620])
    check(j["level"] == "no" and "internet" in j["why"], f"caps: upload de 3 Mbps → 1080p 30 não aguenta ({j['why']})")
    check(pg.evaluate(REC, [Q, rep(cores=12, h264=True, up=3000), "game"]) == "540p30", "caps: upload de 3 Mbps → recomenda 540p 30")
    # tela de 60 Hz: 60 fps ok; tela de 30 Hz: 60 fps não
    check(pg.evaluate(J, [Q[4], rep(cores=12, h264=True, up=30000, hz=30), "game", 1620])["level"] == "no", "caps: tela de 30 Hz → 60 fps não aparece")
    # tela 1366×768: 1080p fica 'sem ganho' (risco), recomenda 720p
    j = pg.evaluate(J, [Q[3], rep(cores=12, h264=True, up=30000, sw=1366, sh=768), "text", 1620])
    check(j["level"] == "risk" and "tela" in j["why"], f"caps: tela 1366×768 → 1080p não fica mais nítido ({j['why']})")
    # texto prefere resolução; jogo prefere quadros
    check(pg.evaluate(REC, [Q, rep(cores=12, vp9=True, up=30000, hz=144), "text"]) == "1080p30" and pg.evaluate(REC, [Q, rep(cores=12, h264=True, up=30000, hz=144), "game"]) == "1080p60", "caps: texto prefere resolução, jogo prefere quadros")
    # sem upload medido: decide pelo PC
    check(pg.evaluate(J, [Q[1], rep(cores=8, up=None), "game", 120])["level"] == "ok", "caps: sem medir a internet, decide só pelo PC")
    # escada de quem transmite
    LAD = """() => { const st = {}, out = [];
      for (let i = 0; i < 3; i++) out.push(VyCaps.ladderStep(st, { reason: 'cpu', fps: 20, targetFps: 60, targetKbps: 11000, availKbps: 30000 }, 0));
      for (let i = 0; i < 19; i++) out.push(VyCaps.ladderStep(st, { reason: 'none', fps: 30, targetFps: 30, targetKbps: 7000, availKbps: 30000 }, 12620));
      out.push(VyCaps.ladderStep(st, { reason: 'none', fps: 30, targetFps: 30, targetKbps: 7000, availKbps: 30000 }, 12620));
      const st2 = {}; let up2 = ''; for (let i = 0; i < 25; i++) up2 = up2 || VyCaps.ladderStep(st2, { reason: 'none', fps: 30, targetFps: 30, targetKbps: 3500, availKbps: 5000 }, 7620);
      const st3 = {}, net = []; for (let i = 0; i < 3; i++) net.push(VyCaps.ladderStep(st3, { reason: 'bandwidth', fps: 30, targetFps: 30, targetKbps: 7000, availKbps: 2500 }, 0));
      return { cpu: out.slice(0, 3), up: out.slice(3).filter(Boolean), up2, net, why: st3.why }; }"""
    r = pg.evaluate(LAD)
    check(r["cpu"] == ["", "", "down"], f"caps: tela limitada pelo processador por ~9 s → desce um degrau em silêncio ({r['cpu']})")
    check(r["up"] == ["up"], f"caps: ~1 min estável e com folga → sobe um degrau ({r['up']})")
    check(r["up2"] == "", "caps: sem folga de internet para o degrau de cima → não sobe")
    check(r["net"][-1] == "down" and r["why"] == "net", "caps: internet sem dar conta → desce (motivo: internet)")
    # quem assiste
    RV = """() => { const st = {}, out = []; let t = 0;
      const s = (dec, drop, frz, loss) => out.push(VyCaps.recvStep(st, { decoded: dec, dropped: drop, freezes: frz, loss }, t += 2000));
      s(0, 0, 0, 0); s(60, 0, 0, 0); s(100, 30, 0, 0); s(140, 60, 0, 0); s(180, 90, 0, 0);
      const low = { low: st.low, why: st.why };
      t += 30000; s(240, 90, 0, 0);
      t += 70000; s(300, 90, 0, 0);
      const st2 = {}; const o2 = []; let t2 = 0; for (const l of [0, 8, 9, 10]) o2.push(VyCaps.recvStep(st2, { decoded: 60 * (o2.length + 1), dropped: 0, freezes: 0, loss: l }, t2 += 2000));
      return { out, low, net: o2, why2: st2.why }; }"""
    r = pg.evaluate(RV)
    check(r["out"][:5] == ["", "", "", "", "low"] and r["low"] == {"low": True, "why": "pc"}, f"caps: quem assiste descartando quadros → camada leve ({r['out'][:5]})")
    check(r["out"][5] == "" and r["out"][6] == "high", f"caps: tenta a melhor de novo depois de 1 min e meio ({r['out'][5:]})")
    check(r["net"][-1] == "low" and r["why2"] == "net", "caps: perdendo pacotes → camada leve (motivo: internet)")
    # teste de envio de verdade
    slow = pg.evaluate("() => VyCaps.measureUpload('/slow', { 'X-Vyron-Version': 't', Authorization: 'Bearer abc' }, { maxMs: 8000 })")
    fast = pg.evaluate("() => VyCaps.measureUpload('/fast', {}, { maxMs: 8000 })")
    fail = pg.evaluate("() => VyCaps.measureUpload('/fail', {}, { maxMs: 3000 })")
    check(slow is not None and SLOW_KBPS * 0.6 < slow < SLOW_KBPS * 1.6, f"caps: mede o envio numa internet lenta (~{SLOW_KBPS} kbit/s → {slow})")
    check(fast is not None and fast > slow, f"caps: internet rápida mede mais ({fast} > {slow})")
    check(fail is None, f"caps: servidor recusando → não mediu (resultado {fail})")
    m = pg.evaluate("() => VyCaps.measure({ upload: { url: '/slow', headers: {} } }).then(r => ({ hz: r.screen.hz, cores: r.cores, up: r.upKbps, hw: r.hw }))")
    check(m["hz"] in (30, 50, 60, 75, 90, 100, 120, 144, 165, 240) and m["cores"] >= 1 and isinstance(m["hw"]["h264"], bool), f"caps: mede tela, núcleos e placa ({m})")
    check(pg.evaluate("VyCaps.cached() !== null"), "caps: guarda a medida (não mede de novo a cada transmissão)")
    # v6.77: teste de codificação de verdade (1080p pedindo 60 quadros) e os selos usando o resultado
    pv = pg.evaluate("() => VyCaps.encodeProbe('vp8', 2000)"); p9 = pg.evaluate("() => VyCaps.encodeProbe('vp9', 2000)")
    check((pv is None or (pv["fps"] > 0 and pv["w"] == 1920 and pv["src"] >= 30)) and (p9 is None or p9["fps"] > 0), f"caps: teste de codificação mede quadros por segundo ou não conclui nada (VP8 {pv}, VP9 {p9})")
    jj = pg.evaluate("([q1, q2]) => { const r = { cores: 16, hw: { h264: false, vp9: false }, upKbps: 50000, screen: { w: 1920, h: 1080, hz: 144 }, probe: { vp8: { fps: 20 } } }; return [VyCaps.judge(q1, r, 'game', 0), VyCaps.judge(q2, r, 'game', 0)]; }", [Q[5], Q[1]])
    check(jj[0]["level"] == "no" and "teste" in jj[0]["why"] and jj[1]["level"] == "ok", f"caps: vale o que o PC codificou no teste (20 quadros/s em 1080p → 1080p 60 não, 720p 30 sim) ({jj})")
    jj = pg.evaluate("([q]) => VyCaps.judge(q, { cores: 2, hw: { h264: false, vp9: false }, upKbps: 50000, screen: { w: 1920, h: 1080, hz: 60 }, probe: { vp8: { fps: 60 } } }, 'game', 0)", [Q[5]])
    check(jj["level"] == "ok", "caps: o teste manda mais que o número de núcleos (2 núcleos, mas codificou 60 → 1080p 60 ok)")
    # v6.79: qualidade automática na web — teto do plano/tela, começo pelo teste, degrau de cima pela preferência do tipo
    FREE = "q => q.id === '1080p60'"   # plano grátis: até 720p 60
    CE = "([qs, m, r, lk]) => VyCaps.ceiling(qs, m, r, eval(lk)).id"
    ST = "([qs, m, r, lk]) => VyCaps.start(qs, m, r, eval(lk), q => 120 + (q.h > 720 || q.fps > 30 ? 1500 : 0)).id"
    UP = "([qs, c, t, m]) => { const g = id => qs.find(q => q.id === id); const r = VyCaps.stepUp(qs, g(c), g(t), m, q => false); return r && r.id; }"
    check(pg.evaluate(CE, [Q, "text", None, FREE]) == "1080p30" and pg.evaluate(CE, [Q, "game", None, FREE]) == "720p60", "auto: teto do plano grátis (texto 1080p 30, jogo 720p 60)")
    check(pg.evaluate(CE, [Q, "game", rep(hz=144), "q => false"]) == "1080p60", "auto: Premium, tela 144 Hz → teto 1080p 60")
    check(pg.evaluate(CE, [Q, "game", rep(hz=30), "q => false"]) == "1080p30", "auto: tela de 30 Hz → teto sem 60 quadros")
    check(pg.evaluate(CE, [Q, "text", rep(sw=1366, sh=768), "q => false"]) == "720p30", "auto: tela 1366×768 → teto 720p (1080p não fica mais nítido)")
    check(pg.evaluate(CE, [Q, "game", None, "q => q.id !== '540p30'"]) == "540p30", "auto: plano só com 540p → teto 540p")
    check(pg.evaluate(ST, [Q, "game", rep(cores=8, h264=True, up=40000, hz=144), "q => false"]) == "1080p60", "auto: PC e internet bons → já começa na melhor (1080p 60)")
    check(pg.evaluate(ST, [Q, "game", rep(cores=4, up=30000), "q => false"]) == "720p30", "auto: 4 núcleos sem placa → começa em 720p 30")
    check(pg.evaluate(ST, [Q, "game", rep(cores=12, h264=True, up=3000), "q => false"]) == "540p30", "auto: internet fraca → começa em 540p")
    check(pg.evaluate(ST, [Q, "game", rep(cores=8, h264=True, up=40000, hz=144), FREE]) == "720p60", "auto: grátis com PC bom → começa no teto do plano (720p 60)")
    check(pg.evaluate(ST, [Q, "text", None, "q => false"]) == "720p30", "auto: sem teste → começa em 720p 30 e sobe sozinho")
    check(pg.evaluate(UP, [Q, "720p30", "1080p60", "game"]) == "720p60" and pg.evaluate(UP, [Q, "720p60", "1080p60", "game"]) == "1080p60", "auto: jogo sobe 720p30 → 720p60 → 1080p60")
    check(pg.evaluate(UP, [Q, "1080p60", "1080p60", "game"]) is None, "auto: no teto não sobe mais")
    check(pg.evaluate(UP, [Q, "720p60", "1080p60", "game"]) != "1080p30", "auto: jogo não troca 60 por 30 quadros ao subir")
    check(pg.evaluate(UP, [Q, "720p30", "1080p30", "text"]) == "1080p15" and pg.evaluate(UP, [Q, "1080p15", "1080p30", "text"]) == "1080p30", "auto: texto sobe 720p30 → 1080p15 → 1080p30")
    b.close()
# v6.79: na web não aparece qualidade nem quadros de quem envia e de quem recebe
vfp = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../VYRON.Server/wwwroot/app/voice.js"))
if os.path.exists(vfp):
    vs = open(vfp, encoding="utf-8").read()
    check('class="outq"' not in vs and "inqHtml(id) +" not in vs and "(w ? inqHtml" not in vs, "auto: os blocos de tela da web não mostram 'Saindo'/'Chegando'")
    check('select data-q' not in vs and 'name="sq"' not in vs, "auto: a web não tem mais escolha de qualidade")
    check('A().toast("Sobrou folga' not in vs and "a transmissão foi para" not in vs, "auto: a escada da web ajusta sem avisos de qualidade")
# v6.77: a tela nunca mais é transmitida com a dica "detail" (com ela o navegador segurava os quadros: VP9 a 5–16 por segundo)
here = os.path.dirname(os.path.abspath(__file__))
for rel in ("../../VYRON.Server/wwwroot/app/voice.js", "../../VYRON/Web/room.html"):
    fp = os.path.normpath(os.path.join(here, rel))
    if os.path.exists(fp):
        src = open(fp, encoding="utf-8").read()
        check('"detail"' not in src.replace('// ', '').split("contentHint", 1)[-1] or 'hint = "motion"' in src, f"caps: {os.path.basename(fp)} transmite a tela com a dica 'motion'")
        check('? "motion" : "detail"' not in src, f"caps: {os.path.basename(fp)} não volta para 'detail' no modo texto")
print("\n" + ("TUDO OK" if fails == 0 else f"{fails} FALHA(S)"))
sys.exit(1 if fails else 0)
