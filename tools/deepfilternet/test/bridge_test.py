"""VYRON v7.37 — a ponte da IA forte (processador de áudio ↔ Worker) com um DeepFilterNet de mentira que só baixa o volume
pela metade: confere que o som passa pelo Worker em quadros de 480 e volta inteiro. Uso: python3 tools/deepfilternet/test/bridge_test.py"""
import functools, http.server, os, shutil, sys, tempfile, threading
from playwright.sync_api import sync_playwright

here = os.path.dirname(os.path.abspath(__file__))
app = os.path.join(here, "..", "..", "..", "VYRON.Server", "wwwroot", "app")
d = tempfile.mkdtemp(); os.makedirs(os.path.join(d, "vendor", "deepfilter"))
shutil.copy(os.path.join(here, "page.html"), os.path.join(d, "index.html"))
for f in ("deepfilter.js", "df-worker.js", "df-bridge-worklet.js"): shutil.copy(os.path.join(app, f), d)
shutil.copy(os.path.join(here, "vendor", "deepfilter", "fake-df.js"), os.path.join(d, "vendor", "deepfilter", "df.js"))
open(os.path.join(d, "vendor", "deepfilter", "df_bg.wasm"), "w").write("wasm")
open(os.path.join(d, "vendor", "deepfilter", "model.tar.gz"), "w").write("model")
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(http.server.SimpleHTTPRequestHandler, directory=d))
http.server.SimpleHTTPRequestHandler.log_message = lambda *a: None
threading.Thread(target=srv.serve_forever, daemon=True).start()
with sync_playwright() as p:
    b = p.chromium.launch(args=["--autoplay-policy=no-user-gesture-required"]); pg = b.new_page(); errs = []
    pg.on("pageerror", lambda e: errs.append(str(e)))
    pg.goto(f"http://127.0.0.1:{srv.server_address[1]}/index.html"); r = pg.evaluate("run()"); b.close()
ratio = r["out"] / max(1e-9, r["inp"])
ok = not errs and not r["slow"] and 0.45 <= ratio <= 0.55
print(("OK   " if ok else "FALHA") + f" ponte da IA forte: saída/entrada = {ratio:.2f} (esperado 0,5), erros: {errs}")
sys.exit(0 if ok else 1)
