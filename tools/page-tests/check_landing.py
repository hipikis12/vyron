#!/usr/bin/env python3
"""v7.11 — Confere a página inicial (wwwroot/index.html) para buscadores e IAs: título, descrição, canônico, Open Graph,
JSON-LD válido (SoftwareApplication + FAQPage com as mesmas perguntas da página), robots/sitemap/llms.txt e versões ?v iguais."""
import json, os, re, sys
root = sys.argv[1]
h = open(os.path.join(root, "index.html"), encoding="utf-8").read()
fails = []
def check(c, m):
    print(("ok   " if c else "::error::FAIL ") + m)
    if not c: fails.append(m)
check(re.search(r"<title>[^<]{20,70}</title>", h) is not None, "título entre 20 e 70 caracteres")
d = re.search(r'name="description" content="([^"]+)"', h)
check(d is not None and 80 <= len(d.group(1)) <= 300, "descrição")
check('rel="canonical" href="https://' in h and 'property="og:image"' in h and 'name="twitter:card"' in h, "canônico, Open Graph e Twitter")
check(h.count("<h1") == 1, "um <h1> só")
m = re.search(r'<script type="application/ld\+json">(.*?)</script>', h, re.S)
data = json.loads(m.group(1)) if m else {}
types = [x.get("@type") for x in data.get("@graph", [])]
check("SoftwareApplication" in types and "FAQPage" in types and "Organization" in types, f"JSON-LD ({types})")
faq = next((x for x in data.get("@graph", []) if x.get("@type") == "FAQPage"), {"mainEntity": []})
for q in faq["mainEntity"]:
    check("<summary>" + q["name"] + "</summary>" in h, "pergunta do JSON-LD está visível na página: " + q["name"])
check(len(set(re.findall(r"\?v=(\d+)", h))) == 1, "mesma versão ?v em todos os arquivos")
for f, needle in [("robots.txt", "Sitemap:"), ("sitemap.xml", "<urlset"), ("llms.txt", "# VYRON"), ("site/site.css", ".hero"), ("site/site.js", "VyItems")]:
    p = os.path.join(root, f)
    check(os.path.exists(p) and needle in open(p, encoding="utf-8").read(), f)
check(os.path.getsize(os.path.join(root, "shared", "og-vyron.png")) > 10000, "imagem de prévia (og-vyron.png)")
sys.exit(1 if fails else 0)
