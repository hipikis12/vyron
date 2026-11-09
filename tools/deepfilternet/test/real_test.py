"""VYRON v7.37 — o DeepFilterNet de verdade (compilado pelo job "deepfilternet") no Chromium, pela mesma ponte da web:
ruído branco tem que cair pelo menos 10 dB, sem erros e sem "o PC não deu conta".
Uso: python3 tools/deepfilternet/test/real_test.py <pasta com df.js, df_bg.wasm e model.tar.gz>"""
import functools, http.server, os, shutil, sys, tempfile, threading
from playwright.sync_api import sync_playwright

src = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))
app = os.path.join(here, "..", "..", "..", "VYRON.Server", "wwwroot", "app")
d = tempfile.mkdtemp(); os.makedirs(os.path.join(d, "vendor", "deepfilter"))
for f in ("deepfilter.js", "df-worker.js"): shutil.copy(os.path.join(app, f), d)
for f in ("df.js", "df_bg.wasm", "model.tar.gz"): shutil.copy(os.path.join(src, f), os.path.join(d, "vendor", "deepfilter", f))
open(os.path.join(d, "index.html"), "w").write("""<!doctype html><html><body><script src="deepfilter.js"></script><script>
window.run = async () => {
  const ctx = new AudioContext({ sampleRate: 48000 });
  const t0 = performance.now();
  const node = await VyDeepFilter.create(ctx, "vendor/deepfilter/", "df-worker.js", () => { window.__slow = 1; });
  const load = performance.now() - t0;
  const N = 48000 * 4, buf = ctx.createBuffer(1, N, 48000), x = buf.getChannelData(0);
  for (let i = 0; i < N; i++) x[i] = (Math.random() - 0.5) * 0.4;
  const src = ctx.createBufferSource(); src.buffer = buf; src.loop = true;
  const a1 = ctx.createAnalyser(), a2 = ctx.createAnalyser(); a1.fftSize = a2.fftSize = 4096;
  src.connect(a1); src.connect(node); node.connect(a2); src.start();
  await new Promise(r => setTimeout(r, 4000));
  const u = new Float32Array(4096), v = new Float32Array(4096); a1.getFloatTimeDomainData(u); a2.getFloatTimeDomainData(v);
  const rms = s => Math.sqrt(s.reduce((t, y) => t + y * y, 0) / s.length);
  return { inp: rms(u), out: rms(v), load, slow: !!window.__slow };
};
</script></body></html>""")
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(http.server.SimpleHTTPRequestHandler, directory=d))
http.server.SimpleHTTPRequestHandler.log_message = lambda *a: None
threading.Thread(target=srv.serve_forever, daemon=True).start()
import math
with sync_playwright() as p:
    b = p.chromium.launch(args=["--autoplay-policy=no-user-gesture-required"]); pg = b.new_page(); errs = []
    pg.on("pageerror", lambda e: errs.append(str(e))); pg.on("console", lambda m: errs.append(m.text) if m.type == "error" else None)
    pg.goto(f"http://127.0.0.1:{srv.server_address[1]}/index.html"); r = pg.evaluate("run()"); b.close()
drop = 20 * math.log10(max(1e-9, r["inp"]) / max(1e-9, r["out"]))
ok = not errs and not r["slow"] and drop >= 10
print(("OK   " if ok else "FALHA") + f" DeepFilterNet de verdade: ruído −{drop:.1f} dB, carregou em {r['load']:.0f} ms, PC deu conta: {not r['slow']}, erros: {errs}")
sys.exit(0 if ok else 1)
