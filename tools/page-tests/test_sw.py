# v6.87 — service worker da web (VYRON.Server/wwwroot/app/sw.js): guarda no aparelho só os arquivos com ?v= e nunca a
# página, a API, os anexos ou o login. Versão nova do mesmo arquivo tira a antiga.
# Uso: python3 test_sw.py <pasta com app/sw.js>   (CHROMIUM_PATH opcional: outro Chromium)
import json, os, sys, threading, http.server, functools
from playwright.sync_api import sync_playwright
ROOT = sys.argv[1]
os.makedirs(os.path.join(ROOT, "app"), exist_ok=True)
os.makedirs(os.path.join(ROOT, "shared"), exist_ok=True)
open(os.path.join(ROOT, "app", "index.html"), "w").write('<!doctype html><meta charset="utf-8"><body>ok</body>')
for f, body in [("app/x.js", "window.X=1"), ("shared/y.css", "body{}"), ("app/img.png", "png"), ("app/z.js", "z")]:
    open(os.path.join(ROOT, f), "w").write(body)
hits = {}

class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        hits[self.path] = hits.get(self.path, 0) + 1
        if self.path.startswith("/api/"):
            b = json.dumps({"ok": True}).encode()
            self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b); return
        super().do_GET()
    def do_POST(self):
        hits["POST " + self.path] = hits.get("POST " + self.path, 0) + 1
        self.send_response(303); self.send_header("Location", "/app/index.html"); self.end_headers()
    def end_headers(self):
        self.send_header("Cache-Control", "no-store")   # o teste mede o service worker, não o cache do navegador
        super().end_headers()

srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8771), functools.partial(H, directory=ROOT))
threading.Thread(target=srv.serve_forever, daemon=True).start()
BASE = "http://127.0.0.1:8771"

fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Service worker::" + msg, flush=True)

with sync_playwright() as p:
    kw = {"executable_path": os.environ["CHROMIUM_PATH"]} if os.environ.get("CHROMIUM_PATH") else {}
    b = p.chromium.launch(**kw)
    pg = b.new_page()
    pg.goto(BASE + "/app/index.html")
    pg.evaluate("navigator.serviceWorker.register('/app/sw.js', { scope: '/app/' }).then(() => navigator.serviceWorker.ready)")
    pg.reload()   # agora a página é controlada pelo service worker
    pg.wait_for_function("!!navigator.serviceWorker.controller", timeout=10000)

    def get(path):
        return pg.evaluate("p => fetch(p).then(r => r.status + ':' + (r.headers.get('content-type') || ''))", path)
    def cached():
        return pg.evaluate("caches.open('vyron-static-v1').then(c => c.keys()).then(k => k.map(r => new URL(r.url).pathname + new URL(r.url).search).sort())")
    def settle():
        pg.wait_for_timeout(300)

    def consent(all_):
        pg.evaluate("a => navigator.serviceWorker.ready.then(r => r.active.postMessage({ type: 'vyron-consent', all: a }))", all_)
        pg.wait_for_timeout(400)

    # v7.53: sem o aceite do aviso de cookies, nada vai para o cache
    get("/app/x.js?v=0"); get("/app/x.js?v=0"); settle()
    check(cached() == [] and hits.get("/app/x.js?v=0", 0) == 2, "sem aceite: nada guardado e tudo vai ao servidor")
    consent(True)

    get("/app/x.js?v=1"); get("/shared/y.css?v=1"); get("/app/img.png?v=1"); settle()
    n = hits.get("/app/x.js?v=1", 0)
    get("/app/x.js?v=1"); get("/app/x.js?v=1"); settle()
    check(hits.get("/app/x.js?v=1", 0) == n == 1, f"arquivo com ?v= sai do aparelho na 2ª vez (servidor recebeu {hits.get('/app/x.js?v=1', 0)}x)")
    c = cached()
    check(c == ["/app/img.png?v=1", "/app/x.js?v=1", "/shared/y.css?v=1"], "guardados: " + ", ".join(c))

    get("/app/x.js?v=2"); settle()
    c = cached()
    check("/app/x.js?v=2" in c and "/app/x.js?v=1" not in c, "versão nova do arquivo tira a antiga: " + ", ".join(c))

    for path in ["/api/auth/me?v=1", "/app/z.js", "/app/z.js?v=1&x=2", "/app/index.html?v=1", "/app/sw.js?v=1", "/uploads/a.js?v=1"]:
        get(path); get(path)
    settle()
    c = cached()
    check(not any(x.startswith("/api/") for x in c), "API nunca guardada")
    check("/app/z.js" not in c and "/app/z.js?v=1&x=2" not in c, "sem ?v= (ou com outros parâmetros) não é guardado")
    check(not any("index.html" in x or "sw.js" in x or "/uploads/" in x for x in c), "página, service worker e anexos não são guardados")
    check(hits.get("/api/auth/me?v=1", 0) == 2 and hits.get("/app/z.js", 0) == 2, "o que não é guardado vai sempre ao servidor")
    consent(False)
    check(cached() == [], "escolher só o essencial apaga o cache de arquivos")
    get("/app/x.js?v=3"); get("/app/x.js?v=3"); settle()
    check(cached() == [] and hits.get("/app/x.js?v=3", 0) == 2, "depois de recusar, nada volta ao cache")
    # v7.54: "Compartilhar" para o app do Chrome (share_target) — o service worker guarda no aparelho e abre o VYRON
    posts = len([k for k in hits if k.startswith("POST")])
    r = pg.evaluate("""async () => {
      const f = new FormData(); f.append('text', 'olha isso'); f.append('files', new File(['foto'], 'praia.jpg', { type: 'image/jpeg' }));
      const res = await fetch('/app/compartilhar', { method: 'POST', body: f, redirect: 'manual' });
      const c = await caches.open('vyron-share'); const m = await (await c.match('/__share/meta')).json();
      const f0 = await (await c.match('/__share/f/0')).text();
      return { type: res.type, meta: m, f0 };
    }""")
    check(r["meta"]["text"] == "olha isso" and r["meta"]["files"][0]["name"] == "praia.jpg" and r["f0"] == "foto" and r["type"] == "opaqueredirect",
          f"Compartilhar: guardado só no aparelho e abre o VYRON ({r['type']}, {r['meta']})")
    check(len([k for k in hits if k.startswith("POST")]) == posts, "Compartilhar: nada vai ao servidor antes de escolher o destino")
    b.close()

srv.shutdown()
if fails: sys.exit(1)
print("service worker ok")
