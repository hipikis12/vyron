#!/usr/bin/env python3
"""v6.93 — Ícones do pacote MSIX (Microsoft Store) a partir do VYRON/app.ico. Rode de novo se o ícone mudar:
   python3 tools/msix/make_assets.py"""
import os
from PIL import Image
here = os.path.dirname(os.path.abspath(__file__))
root = os.path.normpath(os.path.join(here, "..", ".."))
ico = Image.open(os.path.join(root, "VYRON", "app.ico")); ico.size = (256, 256); ico.load()
src = ico.convert("RGBA")
out = os.path.join(root, "msix", "Assets"); os.makedirs(out, exist_ok=True)

def square(name, size, pad=0.0):
    c = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    s = max(1, round(size * (1 - 2 * pad)))
    c.alpha_composite(src.resize((s, s), Image.LANCZOS), ((size - s) // 2, (size - s) // 2))
    c.save(os.path.join(out, name)); print(name, size)

def wide(name, w, h):
    c = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    s = round(h * 0.8)
    c.alpha_composite(src.resize((s, s), Image.LANCZOS), ((w - s) // 2, (h - s) // 2))
    c.save(os.path.join(out, name)); print(name, w, h)

square("StoreLogo.png", 50)
square("Square44x44Logo.png", 44)
square("Square71x71Logo.png", 71, 0.08)
square("Square150x150Logo.png", 150, 0.12)
square("Square310x310Logo.png", 310, 0.12)
wide("Wide310x150Logo.png", 310, 150)
