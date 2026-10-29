# v6.86 — Configurações no celular (v6.88: + janela larga em tela cheia e esqueletos) (VYRON.Server/wwwroot/app/app.css): a lista de seções ocupa a tela toda e a página
# de uma seção usa a largura inteira (antes a lista ficava de um lado e o texto espremido no canto). No PC continua igual.
# Uso: python3 test_settings_mobile.py <pasta com vyron.css e app.css>
import os, sys
from playwright.sync_api import sync_playwright
ROOT = sys.argv[1]

HTML = """<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<link rel="stylesheet" href="vyron.css"><link rel="stylesheet" href="app.css"></head><body>
<div class="modal-back"><div class="modal wide settings-modal"><div class="modal-head"><div><h2>Configurações</h2></div><button class="icon-btn" data-x>✕</button></div>
<div class="modal-body"><div class="settings" id="st"><nav>
<button data-sec="account" class="active">Minha conta</button><button data-sec="profile">Perfil</button><button data-sec="messages">Mensagens</button>
<button data-sec="notify">Notificações</button><button data-sec="look">💎 Visual</button><button data-sec="help">Ajuda e termos</button>
<hr style="border:0;border-top:1px solid var(--sep)"><button data-sec="logout">Sair</button></nav>
<button class="set-back" type="button">‹ Configurações</button>
<section id="setSec"><h3>Minha conta</h3><div class="card" id="card"><div class="row"><div><div class="lbl">E-mail</div>
<div class="val">um.email.bem.comprido.para.testar@exemplo-de-dominio-grande.com.br</div></div><button class="btn sm">Trocar e-mail</button></div>
<div class="row"><div><div class="lbl">Senha</div><div class="val">Troque a senha da sua conta e desconecte os outros aparelhos ao mesmo tempo.</div></div><button class="btn sm">Trocar senha</button></div></div>
</section></div></div></div></div></body></html>"""
open(os.path.join(ROOT, "settings-test.html"), "w", encoding="utf-8").write(HTML)

fails = 0
def check(cond, msg):
    global fails
    print(("OK   " if cond else "FAIL ") + msg)
    if not cond:
        fails += 1
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Configurações no celular::" + msg, flush=True)

def box(page, sel):
    return page.evaluate("s => { const e = document.querySelector(s); if (!e) return null; const r = e.getBoundingClientRect(); const st = getComputedStyle(e); return { w: r.width, h: r.height, x: r.x, shown: st.display !== 'none' && r.width > 0, sw: e.scrollWidth, cw: e.clientWidth }; }", sel)

with sync_playwright() as p:
    b = p.chromium.launch(**({"executable_path": os.environ["CHROMIUM_PATH"]} if os.environ.get("CHROMIUM_PATH") else {}))
    url = "file://" + os.path.join(os.path.abspath(ROOT), "settings-test.html")

    # celular (390 × 844)
    pg = b.new_page(viewport={"width": 390, "height": 844}, device_scale_factor=2, has_touch=True, is_mobile=True)
    pg.goto(url)
    m, nav, sec, bk = box(pg, ".modal"), box(pg, ".settings nav"), box(pg, "#setSec"), box(pg, ".set-back")
    check(m["w"] >= 388, f"celular: Configurações na tela toda (largura {m['w']:.0f})")
    check(nav["shown"] and nav["w"] >= 380, f"celular: lista das seções na largura toda ({nav['w']:.0f})")
    check(not sec["shown"], "celular: a página da seção só aparece ao tocar")
    check(not bk["shown"], "celular: sem botão de voltar na lista")
    pg.evaluate("document.getElementById('st').classList.add('m-page')")
    nav, sec, bk, card = box(pg, ".settings nav"), box(pg, "#setSec"), box(pg, ".set-back"), box(pg, "#card")
    check(not nav["shown"], "celular: na página da seção a lista some")
    check(sec["shown"] and sec["w"] >= 370, f"celular: a seção usa a largura toda ({sec['w']:.0f}, antes ~170)")
    check(bk["shown"], "celular: botão '‹ Configurações' aparece na página")
    check(card["sw"] <= card["cw"] + 1, f"celular: nada vaza para o lado no cartão ({card['sw']} > {card['cw']})")
    pg.screenshot(path=os.path.join(ROOT, "settings-celular.png"))

    # v6.88: janela larga comum (Planos, webhooks...) em tela cheia, botões grandes; esqueletos no lugar de "Carregando..."
    pg.goto(url)   # mesmos CSS; troca só o conteúdo
    pg.evaluate("""() => { document.body.innerHTML = `<div class="modal-back"><div class="modal wide" id="wm"><div class="modal-head"><div><h2>Planos do VYRON</h2></div><button class="icon-btn" data-x>✕</button></div>
<div class="modal-body"><div class="skel" id="sk"><div class="skel-msg"><i class="sk c"></i><div class="tx"><i class="sk h" style="width:40%"></i><i class="sk l" style="width:80%"></i></div></div></div></div>
<div class="modal-foot"><button class="btn link">Cancelar</button><button class="btn primary" id="ok">Assinar</button></div></div></div>`; }""")
    wm, ok = box(pg, "#wm"), box(pg, "#ok")
    check(wm["w"] >= 388 and wm["h"] >= 800, f"celular: janela larga em tela cheia ({wm['w']:.0f}×{wm['h']:.0f})")
    check(ok["h"] >= 43, f"celular: botão do rodapé fácil de tocar (altura {ok['h']:.0f})")
    sk = pg.evaluate("() => { const e = document.querySelector('#sk .sk.l'); const r = e.getBoundingClientRect(); return { w: r.width, h: r.height, anim: getComputedStyle(e).animationName }; }")
    check(sk["w"] > 100 and sk["h"] >= 8 and sk["anim"] == "vy-sk", f"esqueleto aparece com o brilho ({sk})")
    pg.screenshot(path=os.path.join(ROOT, "janela-celular.png"))

    # PC (1280 × 800): igual a antes
    pc = b.new_page(viewport={"width": 1280, "height": 800})
    pc.goto(url)
    nav, sec, bk = box(pc, ".settings nav"), box(pc, "#setSec"), box(pc, ".set-back")
    check(nav["shown"] and 170 <= nav["w"] <= 190, f"PC: lista ao lado com ~180px ({nav['w']:.0f})")
    check(sec["shown"] and sec["x"] > nav["x"], "PC: a seção ao lado da lista")
    check(not bk["shown"], "PC: sem botão de voltar")
    b.close()

if fails: sys.exit(1)
print("configurações no celular ok")
