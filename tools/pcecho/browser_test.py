"""VYRON v7.37 — anti-vazamento no AudioWorklet de verdade (Chromium): a música que "vaza" para o microfone
precisa cair pelo menos 25 dB, sem erros na página. Uso: python3 tools/pcecho/browser_test.py"""
import functools, http.server, os, shutil, sys, tempfile, threading
from playwright.sync_api import sync_playwright

root = os.path.dirname(os.path.abspath(__file__))
web = os.path.join(root, "..", "..", "VYRON", "Web")
d = tempfile.mkdtemp()
shutil.copy(os.path.join(root, "page.html"), os.path.join(d, "index.html"))
for f in ("pcecho.js", "pcecho-worklet.js", "deepfilter.js"):
    shutil.copy(os.path.join(web, f), d)
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(http.server.SimpleHTTPRequestHandler, directory=d))
http.server.SimpleHTTPRequestHandler.log_message = lambda *a: None
threading.Thread(target=srv.serve_forever, daemon=True).start()
with sync_playwright() as p:
    b = p.chromium.launch(args=["--autoplay-policy=no-user-gesture-required"])
    pg = b.new_page(); errs = []
    pg.on("pageerror", lambda e: errs.append(str(e)))
    pg.goto(f"http://127.0.0.1:{srv.server_address[1]}/index.html")
    r = pg.evaluate("run()")
    b.close()
early = sorted(r["early"])[len(r["early"]) // 2]
late = sorted(r["late"])[len(r["late"]) // 2]
drop = early - late
ok = not errs and r["stats"] and r["stats"]["active"] and drop >= 25
print(("OK   " if ok else "FALHA") + f" anti-vazamento no Chromium: eco {early:.1f} dB → {late:.1f} dB (−{drop:.1f} dB), erros: {errs}")
sys.exit(0 if ok else 1)
