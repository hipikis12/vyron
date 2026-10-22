# v6.70 — gera um mascote .glb de teste (sem esqueleto humano): uma caixa amarela feita em centímetros, com um braço
# que se mexe, "formas" (morphs) de boca, piscar e sorriso, e três movimentos: Idle, Acenar e Ataque.
# Feito aqui mesmo (nada baixado), só para os testes de página: python3 make_mascot.py saida.glb
import json, math, struct, sys

def box(x0, y0, z0, x1, y1, z1):
    faces = [  # normal, 4 cantos
        ((1, 0, 0), [(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)]),
        ((-1, 0, 0), [(x0, y0, z1), (x0, y1, z1), (x0, y1, z0), (x0, y0, z0)]),
        ((0, 1, 0), [(x0, y1, z0), (x0, y1, z1), (x1, y1, z1), (x1, y1, z0)]),
        ((0, -1, 0), [(x0, y0, z1), (x0, y0, z0), (x1, y0, z0), (x1, y0, z1)]),
        ((0, 0, 1), [(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]),
        ((0, 0, -1), [(x1, y0, z0), (x0, y0, z0), (x0, y1, z0), (x1, y1, z0)]),
    ]
    pos, nor, idx = [], [], []
    for n, quad in faces:
        b = len(pos)
        pos += quad; nor += [n] * 4
        idx += [b, b + 1, b + 2, b, b + 2, b + 3]
    return pos, nor, idx

bin_ = bytearray(); views = []; accs = []
def add(data, fmt, comp, typ, count, target=None, minmax=None):
    while len(bin_) % 4: bin_.append(0)
    off = len(bin_)
    for d in data: bin_.extend(struct.pack(fmt, *d) if isinstance(d, tuple) else struct.pack(fmt, d))
    v = {"buffer": 0, "byteOffset": off, "byteLength": len(bin_) - off}
    if target: v["target"] = target
    views.append(v)
    a = {"bufferView": len(views) - 1, "componentType": comp, "count": count, "type": typ}
    if minmax: a["min"], a["max"] = minmax
    accs.append(a)
    return len(accs) - 1
def mm(vs): return [list(map(min, zip(*vs))), list(map(max, zip(*vs)))]

# corpo: 80 × 120 × 60 cm
pos, nor, idx = box(-40, 0, -30, 40, 120, 30)
P = add(pos, "<3f", 5126, "VEC3", len(pos), 34962, mm(pos))
N = add(nor, "<3f", 5126, "VEC3", len(nor), 34962)
I = add(idx, "<H", 5123, "SCALAR", len(idx), 34963)
def morph(f):
    d = [f(p) for p in pos]
    return add(d, "<3f", 5126, "VEC3", len(d), 34962, mm(d))
targets = [
    ("MouthOpen", morph(lambda p: (0, -8, 0) if (p[2] > 0 and p[1] < 1) else (0, 0, 0))),
    ("Blink", morph(lambda p: (0, -4, 0) if (p[2] > 0 and p[1] > 119) else (0, 0, 0))),
    ("Smile", morph(lambda p: (6 if p[0] > 0 else -6, 0, 0) if (p[2] > 0 and p[1] < 1) else (0, 0, 0))),
    ("viseme_I", morph(lambda p: (8 if p[0] > 0 else -8, -2, 0) if (p[2] > 0 and p[1] < 1) else (0, 0, 0))),
    ("viseme_U", morph(lambda p: (-6 if p[0] > 0 else 6, -4, 0) if (p[2] > 0 and p[1] < 1) else (0, 0, 0))),
]
apos, anor, aidx = box(0, -6, -6, 40, 6, 6)
AP = add(apos, "<3f", 5126, "VEC3", len(apos), 34962, mm(apos))
AN = add(anor, "<3f", 5126, "VEC3", len(anor), 34962)
AI = add(aidx, "<H", 5123, "SCALAR", len(aidx), 34963)

def quat_z(a): return (0.0, 0.0, math.sin(a / 2), math.cos(a / 2))
def clip(name, dur, angles, trans=None):
    n = len(angles); times = [dur * i / (n - 1) for i in range(n)]
    T = add(times, "<f", 5126, "SCALAR", n, None, [[0.0], [dur]])
    R = add([quat_z(a) for a in angles], "<4f", 5126, "VEC4", n)
    samplers = [{"input": T, "output": R, "interpolation": "LINEAR"}]
    channels = [{"sampler": 0, "target": {"node": 2, "path": "rotation"}}]
    if trans:
        TR = add(trans, "<3f", 5126, "VEC3", n)
        samplers.append({"input": T, "output": TR, "interpolation": "LINEAR"})
        channels.append({"sampler": 1, "target": {"node": 2, "path": "translation"}})
    return {"name": name, "samplers": samplers, "channels": channels}

anims = [
    clip("Idle", 2.0, [0.0, 0.15, 0.0]),
    clip("Acenar", 1.5, [0.0, 1.2, 0.6, 1.2, 0.0]),
    clip("Armature|Ataque", 1.2, [0.0, -0.5, 0.0], [(40, 70, 0), (60, 70, 0), (40, 70, 0)]),
]
gltf = {
    "asset": {"version": "2.0", "generator": "VYRON teste do mascote"},
    "scene": 0, "scenes": [{"nodes": [0]}],
    "nodes": [
        {"name": "Mascote", "children": [1, 2]},
        {"name": "Corpo", "mesh": 0},
        {"name": "Braco", "mesh": 1, "translation": [40, 70, 0]},
    ],
    "materials": [{"name": "Amarelo", "pbrMetallicRoughness": {"baseColorFactor": [1.0, 0.86, 0.1, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.8}}],
    "meshes": [
        {"name": "Corpo", "primitives": [{"attributes": {"POSITION": P, "NORMAL": N}, "indices": I, "material": 0, "targets": [{"POSITION": t[1]} for t in targets]}],
         "weights": [0.0] * len(targets), "extras": {"targetNames": [t[0] for t in targets]}},
        {"name": "Braco", "primitives": [{"attributes": {"POSITION": AP, "NORMAL": AN}, "indices": AI, "material": 0}]},
    ],
    "animations": anims,
    "accessors": accs, "bufferViews": views,
}
while len(bin_) % 4: bin_.append(0)
gltf["buffers"] = [{"byteLength": len(bin_)}]
js = json.dumps(gltf, separators=(",", ":")).encode()
while len(js) % 4: js += b" "
out = struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(js) + 8 + len(bin_))
out += struct.pack("<II", len(js), 0x4E4F534A) + js + struct.pack("<II", len(bin_), 0x004E4942) + bytes(bin_)
open(sys.argv[1], "wb").write(out)
print("mascote de teste:", sys.argv[1], len(out), "bytes")
