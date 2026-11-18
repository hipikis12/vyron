# v6.92 — abrir a câmera com tentativas (VYRON.Server/wwwroot/app/mediakit.js → VyMedia.openCamera), num Chromium com
# câmera falsa. Simula o erro do celular ("Could not start video source" = NotReadableError), câmera esquecida aberta e
# falta de permissão. Uso: python3 test_camera.py <pasta com mediakit.js>   (CHROMIUM_PATH opcional)
import os, sys, threading, http.server, functools
from playwright.sync_api import sync_playwright
ROOT = sys.argv[1]
open(os.path.join(ROOT, "cam-test.html"), "w").write('<!doctype html><meta charset="utf-8"><body><script src="mediakit.js"></script></body>')
class Q(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8773), functools.partial(Q, directory=ROOT))
threading.Thread(target=srv.serve_forever, daemon=True).start()

fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Câmera::" + msg, flush=True)

FAIL_N = """([n, name]) => { const real = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices); window.__gum = [];
  navigator.mediaDevices.getUserMedia = async c => { window.__gum.push(JSON.stringify(c.video)); if (window.__gum.length <= n) { const e = new Error('Could not start video source'); e.name = name; throw e; } return real(c); }; }"""

with sync_playwright() as p:
    kw = {"executable_path": os.environ["CHROMIUM_PATH"]} if os.environ.get("CHROMIUM_PATH") else {}
    b = p.chromium.launch(args=["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream"], **kw)
    def page():
        c = b.new_context(permissions=["camera"]); pg = c.new_page(); pg.goto("http://127.0.0.1:8773/cam-test.html"); return pg

    pg = page()
    r = pg.evaluate("VyMedia.openCamera({ facingMode: 'user' }).then(t => ({ ok: t.readyState, kind: t.kind }))")
    check(r == {"ok": "live", "kind": "video"}, f"abre a câmera normal ({r})")

    r = pg.evaluate("""async () => { const a = await VyMedia.openCamera({}); const b = await VyMedia.openCamera({}); return [a.readyState, b.readyState]; }""")
    check(r == ["ended", "live"], f"câmera esquecida aberta é fechada antes de abrir de novo ({r})")

    pg = page(); pg.evaluate(FAIL_N, [2, "NotReadableError"])
    r = pg.evaluate("VyMedia.openCamera({ facingMode: 'environment' }).then(t => t.readyState)")
    n = pg.evaluate("window.__gum.length")
    check(r == "live" and n == 3, f"'Could not start video source' 2x → tenta de novo e abre ({r}, {n} tentativas)")

    pg = page(); pg.evaluate(FAIL_N, [99, "NotReadableError"])
    r = pg.evaluate("VyMedia.openCamera({ facingMode: 'user' }).then(() => 'abriu', e => e.name + '|' + e.message)")
    check(r.startswith("NotReadableError|") and "outro app" in r, f"sempre falhando → mensagem em português ({r[:90]})")

    pg = page(); pg.evaluate(FAIL_N, [99, "NotAllowedError"])
    r = pg.evaluate("VyMedia.openCamera({}).then(() => 'abriu', e => e.name)")
    n = pg.evaluate("window.__gum.length")
    check(r == "NotAllowedError" and n == 1, f"sem permissão → não insiste ({r}, {n} tentativa)")

    # v7.54: qualidade da câmera pelo aparelho e foto antes de enviar
    pg = page()
    r = pg.evaluate("VyMedia.cameraProfile()")
    check(r.get("height") in (540, 720, 1080) and r.get("width") in (960, 1280, 1920) and r.get("fps") == 30, f"perfil da câmera pelo aparelho ({r})")
    r = pg.evaluate("[VyMedia.cameraKbps({ getSettings: () => ({ height: 1080 }) }), VyMedia.cameraKbps({ getSettings: () => ({ height: 720 }) }), VyMedia.cameraKbps({ getSettings: () => ({ height: 360 }) })]")
    check(r == [4000, 2500, 800], f"bitrate pela resolução de verdade ({r})")
    r = pg.evaluate("""async () => {
      const cv = document.createElement('canvas'); cv.width = 4000; cv.height = 3000;
      const g = cv.getContext('2d'); g.fillStyle = '#c33'; g.fillRect(0, 0, 4000, 3000); g.fillStyle = '#3c3'; g.fillRect(0, 0, 2000, 1500);
      const big = await new Promise(r => cv.toBlob(r, 'image/jpeg', 0.95));
      const f = await VyMedia.prepareImage(new File([big], 'IMG_0001.JPG', { type: 'image/jpeg' }));
      const bmp = await createImageBitmap(f);
      const small = new File([await new Promise(r => { const c2 = document.createElement('canvas'); c2.width = 40; c2.height = 40; c2.toBlob(r, 'image/png'); })], 'icone.png', { type: 'image/png' });
      const same = (await VyMedia.prepareImage(small)) === small;
      const pdf = new File(['%PDF-1.4'], 'a.pdf', { type: 'application/pdf' });
      return { w: bmp.width, h: bmp.height, type: f.type, name: f.name, same, pdf: (await VyMedia.prepareImage(pdf)) === pdf, heic: VyMedia.isPhoto(new File(['x'], 'a.HEIC')) };
    }""")
    check(r["w"] == 2560 and r["h"] == 1920 and r["type"] == "image/jpeg" and r["name"] == "IMG_0001.jpg", f"foto grande vira JPEG de 2560 px ({r})")
    check(r["same"] and r["pdf"] and r["heic"], f"PNG pequeno e PDF vão como estão; HEIC é foto ({r})")
    b.close()
srv.shutdown()
if fails: sys.exit(1)
print("câmera ok")
