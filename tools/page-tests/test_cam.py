# v7.54 — página da câmera do celular (VYRON.Server/wwwroot/cam): perfis de qualidade, taxa automática e informação na tela,
# num Chromium com câmera falsa e a API do servidor simulada. Uso: python3 test_cam.py <pasta wwwroot>   (CHROMIUM_PATH opcional)
import os, sys, json, threading, http.server, functools
from playwright.sync_api import sync_playwright
ROOT = sys.argv[1]
class Q(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
    def end_headers(self): self.send_header("Cache-Control", "no-store"); super().end_headers()
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8774), functools.partial(Q, directory=ROOT))
threading.Thread(target=srv.serve_forever, daemon=True).start()
fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Câmera do celular::" + msg, flush=True)

with sync_playwright() as p:
    kw = {"executable_path": os.environ["CHROMIUM_PATH"]} if os.environ.get("CHROMIUM_PATH") else {}
    b = p.chromium.launch(args=["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream"], **kw)
    c = b.new_context(permissions=["camera"]); pg = c.new_page(); errs = []
    pg.on("pageerror", lambda e: errs.append(str(e)))
    pg.route("**/api/cam/pairs/**", lambda r: r.fulfill(status=200, content_type="application/json", body=json.dumps({"iceServers": [], "seq": 1})) if "/ice" in r.request.url or "/offer" in r.request.url else r.fulfill(status=204))
    pg.add_init_script("window.__gum = []; const g = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices); navigator.mediaDevices.getUserMedia = c => { window.__gum.push(JSON.parse(JSON.stringify(c.video))); return g(c); };")
    pg.goto("http://127.0.0.1:8774/cam/index.html#abcdef123456.ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef")
    check(pg.evaluate("document.getElementById('quality').value") == "auto", "padrão: qualidade Automática")
    pg.click("#go"); pg.wait_for_timeout(800)
    g = pg.evaluate("window.__gum")
    check(len(g) >= 1 and g[0]["width"]["ideal"] == 1920 and g[0]["height"]["ideal"] == 1080 and g[0]["frameRate"]["ideal"] == 30, f"automático pede 1080p/30 ({g[:1]})")
    pg.select_option("#quality", "1080-60"); pg.wait_for_timeout(600)
    g = pg.evaluate("window.__gum"); check(g[-1]["frameRate"]["ideal"] == 60 and g[-1]["height"]["ideal"] == 1080, f"1080p 60 pede 60 quadros ({g[-1]})")
    pg.select_option("#quality", "720"); pg.wait_for_timeout(600)
    g = pg.evaluate("window.__gum"); check(g[-1]["height"]["ideal"] == 720 and g[-1]["frameRate"]["ideal"] == 30, f"720p pede 720/30 ({g[-1]})")
    # taxa automática
    nb = "(a) => VyCam.nextBitrate(...a)"
    r = pg.evaluate(nb, [6000000, 6000000, {"loss": 0.1, "rtt": 0.05, "limit": "none"}, 2]); check(r["rate"] == 4500000 and r["good"] == 0, f"perda alta → desce 25% ({r})")
    r = pg.evaluate(nb, [6000000, 6000000, {"loss": 0, "rtt": 0.5, "limit": "none"}, 0]); check(r["rate"] == 4500000, "atraso alto → desce")
    r = pg.evaluate(nb, [1300000, 6000000, {"loss": 0.2, "rtt": 0.1, "limit": "none"}, 0]); check(r["rate"] == 1200000, f"nunca abaixo de 1,2 Mbps ({r})")
    r = pg.evaluate(nb, [3000000, 6000000, {"loss": 0, "rtt": 0.05, "limit": "none"}, 2]); check(r["rate"] == 3450000 and r["good"] == 0, f"3 medições boas → sobe 15% ({r})")
    r = pg.evaluate(nb, [3000000, 6000000, {"loss": 0, "rtt": 0.05, "limit": "none"}, 0]); check(r["rate"] == 3000000 and r["good"] == 1, "uma medição boa só conta")
    r = pg.evaluate(nb, [6000000, 6000000, {"loss": 0, "rtt": 0.05, "limit": "none"}, 5]); check(r["rate"] == 6000000, "no teto não passa")
    r = pg.evaluate(nb, [6000000, 6000000, {"loss": 0, "rtt": 0.05, "limit": "cpu"}, 0]); check(r["rate"] == 4500000, "celular sem CPU → desce")
    check(pg.evaluate("Object.keys(VyCam.PROFILES).sort().join()") == "1080,1080-60,720,auto", "perfis: auto, 720, 1080, 1080-60")
    check(not errs, "sem erros de JavaScript: " + "; ".join(errs)[:200])
    b.close()
srv.shutdown()
if fails: sys.exit(1)
print("câmera do celular ok")
