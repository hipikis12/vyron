#!/usr/bin/env python3
"""v6.93 — Artes da página do VYRON na Microsoft Store (pôster 9:16 e caixa 1:1), desenhadas em vetor (nítidas em
qualquer tamanho). Saem em msix/StoreArt. Rode de novo se mudar o visual:  python3 tools/msix/make_store_art.py"""
import os, math
from PIL import Image, ImageDraw, ImageFilter, ImageFont

here = os.path.dirname(os.path.abspath(__file__))
root = os.path.normpath(os.path.join(here, "..", ".."))
out = os.path.join(root, "msix", "StoreArt"); os.makedirs(out, exist_ok=True)
FONT_CANDIDATES = ["/usr/share/fonts/opentype/inter/Inter-Black.otf", "/usr/share/fonts/opentype/inter/Inter-ExtraBold.otf",
                   "C:/Windows/Fonts/seguibl.ttf", "C:/Windows/Fonts/arialbd.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"]
SUB_CANDIDATES = ["/usr/share/fonts/opentype/inter/Inter-SemiBold.otf", "C:/Windows/Fonts/seguisb.ttf", "C:/Windows/Fonts/arial.ttf",
                  "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"]
def font(cands, size):
    for c in cands:
        if os.path.exists(c): return ImageFont.truetype(c, size)
    return ImageFont.load_default()

RED = (226, 30, 48); RED_DARK = (120, 10, 20); STEEL_TOP = (205, 210, 220); STEEL_BOT = (120, 126, 140)
# o "V" do ícone (caixa 1 × 0.86): asa vermelha por fora, V cinza metálico por dentro
OUTER = [(0.00, 0.00), (0.30, 0.17), (0.50, 0.60), (0.70, 0.17), (1.00, 0.00), (0.80, 0.33), (0.565, 0.86), (0.435, 0.86), (0.20, 0.33)]
INNER = [(0.27, 0.27), (0.38, 0.27), (0.50, 0.56), (0.62, 0.27), (0.73, 0.27), (0.545, 0.76), (0.455, 0.76)]

def poly(pts, x, y, w):
    return [(x + px * w, y + py * w) for px, py in pts]

def gradient(size, top, bot):
    w, h = size; g = Image.new("RGB", (1, h))
    for i in range(h):
        t = i / max(1, h - 1); g.putpixel((0, i), tuple(int(top[k] + (bot[k] - top[k]) * t) for k in range(3)))
    return g.resize((w, h))

def logo(canvas, cx, cy, w):
    W, H = canvas.size
    x, y = cx - w / 2, cy - w * 0.43
    # brilho vermelho atrás (neon)
    glow = Image.new("L", (W, H), 0); ImageDraw.Draw(glow).polygon(poly(OUTER, x, y, w), fill=255)
    glow = glow.filter(ImageFilter.GaussianBlur(w * 0.06))
    canvas.paste(Image.new("RGB", (W, H), RED), (0, 0), glow.point(lambda v: int(v * 0.85)))
    # asa vermelha (degradê) e o V metálico
    m = Image.new("L", (W, H), 0); ImageDraw.Draw(m).polygon(poly(OUTER, x, y, w), fill=255)
    canvas.paste(gradient((W, H), RED, RED_DARK), (0, 0), m)
    m2 = Image.new("L", (W, H), 0); ImageDraw.Draw(m2).polygon(poly(INNER, x, y, w), fill=255)
    steel = gradient((W, H), STEEL_TOP, STEEL_BOT)
    canvas.paste(steel, (0, 0), m2)

def background(size):
    W, H = size
    bg = Image.new("RGB", size, (10, 10, 14))
    # luz vermelha suave no meio e uma grade bem discreta (como no ícone)
    halo = Image.new("L", size, 0)
    r = int(min(W, H) * 0.55)
    ImageDraw.Draw(halo).ellipse((W / 2 - r, H * 0.42 - r, W / 2 + r, H * 0.42 + r), fill=110)
    halo = halo.filter(ImageFilter.GaussianBlur(r * 0.45))
    bg.paste(Image.new("RGB", size, (90, 8, 18)), (0, 0), halo)
    grid = ImageDraw.Draw(bg); step = max(24, W // 30)
    for gx in range(0, W, step): grid.line([(gx, 0), (gx, H)], fill=(18, 16, 22), width=1)
    for gy in range(0, H, step): grid.line([(0, gy), (W, gy)], fill=(18, 16, 22), width=1)
    return bg

def text_center(img, text, f, y, fill, spacing=0):
    d = ImageDraw.Draw(img)
    w = d.textlength(text, font=f) + spacing * (len(text) - 1)
    x = (img.width - w) / 2
    for ch in text:
        d.text((x, y), ch, font=f, fill=fill); x += d.textlength(ch, font=f) + spacing

def poster(w, h, name):
    img = background((w, h))
    logo(img, w / 2, h * 0.40, w * 0.62)
    f = font(FONT_CANDIDATES, int(w * 0.165))
    text_center(img, "VYRON", f, h * 0.64, (245, 245, 248), spacing=int(w * 0.012))
    s = font(SUB_CANDIDATES, int(w * 0.046))
    text_center(img, "Chat, voz e tela com seus amigos", s, h * 0.785, (200, 200, 210))
    img.save(os.path.join(out, name)); print(name, img.size)

def box(sz, name):
    img = background((sz, sz))
    logo(img, sz / 2, sz * 0.41, sz * 0.54)
    f = font(FONT_CANDIDATES, int(sz * 0.14))
    text_center(img, "VYRON", f, sz * 0.70, (245, 245, 248), spacing=int(sz * 0.01))
    img.save(os.path.join(out, name)); print(name, img.size)

poster(720, 1080, "poster-720x1080.png")
poster(1440, 2160, "poster-1440x2160.png")
box(1080, "caixa-1080x1080.png")
box(2160, "caixa-2160x2160.png")
