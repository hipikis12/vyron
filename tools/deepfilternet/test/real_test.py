"""VYRON v7.37 — o DeepFilterNet de verdade (compilado pelo job "deepfilternet") no Chromium, pela mesma ponte da web:
ruído branco tem que cair pelo menos 10 dB, sem erros e sem "o PC não deu conta".
Uso: python3 tools/deepfilternet/test/real_test.py <pasta com df.js, df_bg.wasm e model.tar.gz>"""
import functools, http.server, os, shutil, sys, tempfile, threading
from playwright.sync_api import sync_playwright

src = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))
app = os.path.join(here, "..", "..", "..", "VYRON.Server", "wwwroot", "app")
d = tempfile.mkdtemp(); os.makedirs(os.path.join(d, "vendor", "deepfilter"))
for f in ("deepfilter.js", "df-worker.js", "df-bridge-worklet.js"): shutil.copy(os.path.join(app, f), d)   # v7.40: ponte em arquivo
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
  const reports = []; node.port.addEventListener("message", e => reports.push(e.data)); node.port.start();
  src.connect(a1); src.connect(node); node.connect(a2); src.start();
  await new Promise(r => setTimeout(r, 6500));
  const u = new Float32Array(4096), v = new Float32Array(4096); a1.getFloatTimeDomainData(u); a2.getFloatTimeDomainData(v);
  const rms = s => Math.sqrt(s.reduce((t, y) => t + y * y, 0) / s.length);
  // o Worker direto: 50 quadros de ruído e 50 de "voz" (harmônicos com envelope de sílabas) — todos voltam, com números válidos
  const w = new Worker("df-worker.js"), ch = new MessageChannel();
  const ready = new Promise(r => w.onmessage = e => r(e.data));
  w.postMessage({ init: true, base: "vendor/deepfilter/", port: ch.port1 }, [ch.port1]);
  const info = await ready;
  const back = []; ch.port2.onmessage = e => back.push(e.data);
  let ein = 0, eout = 0;
  for (let f = 0; f < 100; f++) {
    const fr = new Float32Array(info.frame);
    for (let i = 0; i < fr.length; i++) { const t = (f * fr.length + i) / 48000; fr[i] = f < 50 ? (Math.random() - 0.5) * 0.3 : 0.3 * (0.5 + 0.5 * Math.sin(2 * Math.PI * 4 * t)) * (Math.sin(2 * Math.PI * 140 * t) + 0.6 * Math.sin(2 * Math.PI * 280 * t) + 0.4 * Math.sin(2 * Math.PI * 700 * t) + 0.3 * Math.sin(2 * Math.PI * 1200 * t)); }
    if (f >= 50) for (const s of fr) ein += s * s;
    ch.port2.postMessage(fr, [fr.buffer]);
  }
  await new Promise(r => setTimeout(r, 3000));
  for (let f = 55; f < back.length; f++) for (const s of back[f]) eout += s * s;
  const finite = back.every(b => b.length === info.frame && b.every(Number.isFinite));
  w.terminate();
  return { inp: rms(u), out: rms(v), load, slow: !!window.__slow, reports, frame: info.frame, back: back.length, finite, voiceKeptDb: 10 * Math.log10((eout + 1e-12) / (ein + 1e-12)) };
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
backlog = max([x.get("backlog", 0) for x in r["reports"]] or [999])
ok = not errs and not r["slow"] and drop >= 10 and r["reports"] and backlog <= 5 and r["back"] == 100 and r["finite"] and r["frame"] == 480
print(("OK   " if ok else "FALHA") + f" DeepFilterNet de verdade: ruído −{drop:.1f} dB, carregou em {r['load']:.0f} ms, ponte {r['reports']}, "
      f"Worker {r['back']}/100 quadros de {r['frame']} (válidos: {r['finite']}), 'voz' sintética {r['voiceKeptDb']:+.1f} dB, erros: {errs}")
sys.exit(0 if ok else 1)
