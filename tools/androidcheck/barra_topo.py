"""VYRON v7.28 — confere no emulador se a janela do app tem só a área do VYRON embaixo da barra de status.

Até a v7.27 a janela era montada antes do Capacitor trocar o tema de abertura e ganhava uma barra de título nativa
("VYRON", com a imagem da abertura de fundo) — a faixa grande embaixo do relógio. Uso (no emulador da CI):
    adb shell dumpsys activity top > top.txt ; python3 tools/androidcheck/barra_topo.py top.txt API
Lê a árvore de telas do dumpsys e falha se houver barra de título visível; avisa onde ficou o WebView.
"""
import re, sys

txt = open(sys.argv[1], encoding="utf-8", errors="replace").read()
api = sys.argv[2] if len(sys.argv) > 2 else "?"
# só a atividade do VYRON (o dumpsys pode listar mais de uma)
i = txt.find("br.com.vyronbr.app/.MainActivity")
nativo = txt.find("br.com.vyronbr.app/.HomeActivity")   # v7.59: telas nativas por cima da página
if nativo >= 0 and (i < 0 or nativo < i): i = nativo
if i < 0: i = txt.find("br.com.vyronbr.app")
part = txt[i:] if i >= 0 else txt
# linha de view: Classe{hash FLAGS ........ l,t-r,b #id pacote:id/nome}
view = re.compile(r"([\w.$]+)\{[0-9a-f]+ ([VIG])[^ ]* [^ ]* (-?\d+),(-?\d+)-(-?\d+),(-?\d+)(?: #[0-9a-f]+ ([\w.:/]+))?")
bars, web = [], None
for m in view.finditer(part):
    cls, vis, l, t, r, b, rid = m.group(1), m.group(2), *map(int, m.group(3, 4, 5, 6)), m.group(7) or ""
    h = b - t
    if web is None and ("WebView" in cls): web = (l, t, r, b)
    if vis == "V" and h > 0 and (re.search(r":id/(action_bar|action_bar_container|toolbar)$", rid) or cls.endswith(("ActionBarContainer", "ActionBarView", ".Toolbar"))):
        bars.append(f"{cls.split('.')[-1]} {rid} {l},{t}-{r},{b}")
if nativo >= 0 and i == nativo and not bars:
    print(f"::notice::Android {api}: telas nativas (HomeActivity) na frente, sem barra de título")
    sys.exit(0)
if not part.strip() or (web is None and not bars):
    print(f"::warning::Android {api}: não consegui ler a árvore de telas do VYRON (dumpsys activity top)")
    sys.exit(0)
print(f"::notice::Android {api}: WebView em {web} (relativo ao pai) • barras de título visíveis: {bars or 'nenhuma'}")
if bars:
    print(f"::error::Android {api}: barra de título nativa aparecendo em cima do VYRON (a faixa com o logo) — {bars}")
    sys.exit(1)
