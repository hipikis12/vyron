# v7.53 — aviso de cookies e armazenamento (VYRON.Server/wwwroot/shared/consent.js + página /cookies/).
# Uso: python3 test_consent.py <cópia da pasta wwwroot>   (CHROMIUM_PATH opcional)
import os, sys, threading, http.server, functools
from playwright.sync_api import sync_playwright
ROOT = sys.argv[1]

class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
    def end_headers(self):
        self.send_header("Cache-Control", "no-store"); super().end_headers()

srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8772), functools.partial(H, directory=ROOT))
threading.Thread(target=srv.serve_forever, daemon=True).start()
BASE = "http://127.0.0.1:8772"
fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Aviso de cookies::" + msg, flush=True)

with sync_playwright() as p:
    kw = {"executable_path": os.environ["CHROMIUM_PATH"]} if os.environ.get("CHROMIUM_PATH") else {}
    b = p.chromium.launch(**kw)
    errs = []
    # 1) primeira visita: o aviso aparece em cada página pública
    ctx = b.new_context()
    for path in ["/termos/", "/ajuda/", "/cookies/", "/"]:
        pg = ctx.new_page(); pg.on("pageerror", lambda e: errs.append(str(e)))
        pg.goto(BASE + path)
        check(pg.locator(".vy-consent").count() == 1, f"{path}: aviso aparece na primeira visita")
        pg.close()
    pg = ctx.new_page(); pg.goto(BASE + "/termos/")
    check(pg.evaluate("VyronConsent.get() === null && !VyronConsent.allowed()"), "sem escolha: nada opcional liberado")
    # 2) só o essencial: localStorage vira armazenamento da aba
    pg.evaluate("localStorage.setItem('vyron.tema', 'x')")
    pg.click(".vy-consent-no")
    check(pg.locator(".vy-consent").count() == 0, "aviso some depois de escolher")
    pg.evaluate("localStorage.setItem('vyron.tema', 'escuro')")
    check(pg.evaluate("localStorage.getItem('vyron.tema')") == "escuro", "essencial: o app ainda lê o que gravou")
    check(pg.evaluate("sessionStorage.getItem('ls:vyron.tema')") == "escuro", "essencial: foi parar na aba (sessionStorage)")
    check(pg.evaluate("Object.keys(localStorage).filter(k => k !== 'vyron.consent').length") == 0, "essencial: nada de preferências no localStorage")
    pg.reload()
    check(pg.locator(".vy-consent").count() == 0 and pg.evaluate("VyronConsent.get()") == "essential", "a escolha é lembrada")
    # 3) reabrir pelo link e aceitar tudo
    pg.goto(BASE + "/cookies/")
    pg.click("a[data-consent-open]")
    check(pg.locator(".vy-consent").count() == 1, "o link da página reabre o aviso")
    pg.click(".vy-consent-ok")
    pg.evaluate("localStorage.setItem('vyron.tema', 'claro')")
    check(pg.evaluate("Object.keys(localStorage).includes('vyron.tema') && VyronConsent.allowed()"), "aceitar tudo: preferências ficam no aparelho")
    pg.reload()
    check(pg.evaluate("localStorage.getItem('vyron.tema')") == "claro" and pg.locator(".vy-consent").count() == 0, "aceite lembrado depois de recarregar")
    # 4) voltar para o essencial apaga o que era opcional
    pg.evaluate("VyronConsent.set('essential')")
    check(pg.evaluate("Object.keys(localStorage).filter(k => k !== 'vyron.consent').length") == 0, "voltar ao essencial apaga as preferências guardadas")
    # 5) a página de política lista o essencial e o opcional
    txt = pg.inner_text("article")
    check("__Host-vyron" in txt and "vyron-static-v1" in txt and "localStorage" in txt, "política cita o cookie de login, o cache e o localStorage")
    check(len(errs) == 0, "sem erros de JavaScript: " + "; ".join(errs)[:200])
    b.close()
srv.shutdown()
if fails: sys.exit(1)
print("consent ok")
