"""Builds the furniture of a coffee shop: a GLB of every model, a light GLB for phones and headsets, and a picture for the catalogue.

Run it without a window:
  blender --background --factory-startup --python Blender/make_coffee_shop.py -- <folder> [id id ...]
It writes <folder>/<id>.glb, <folder>/<id>-light.glb and <folder>/<id>.jpg.

All numbers here are in the axes of VRoom, in metres: x to the side, y up, z to the front (the side a person uses). The middle of
a model is at x = 0, z = 0 and it stands on y = 0. Blender has z up, so a point (x, y, z) is written as (x, -z, y); the GLB turns
it back. Colours are calm and warm, there are no brands; the only words are on the menu board.
"""
import math
import os
import random
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

LIGHT = False                       # the light version: fewer sides, smaller pictures
rng = random.Random(3)


def srgb(hexa):
    c = [int(hexa[i:i + 2], 16) / 255 for i in (1, 3, 5)]
    return tuple(v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4 for v in c) + (1.0,)


# ------------------------------------------------------------------ materials

def noise(h, w, along, across, power, seed):
    """Smooth noise without seams (it is made of whole waves), longer along the rows than across them."""
    r = np.random.default_rng(seed)
    fy = np.fft.fftfreq(h)[:, None] * h
    fx = np.fft.rfftfreq(w)[None, :] * w
    d = np.sqrt((fy * along) ** 2 + (fx * across) ** 2)
    d[0, 0] = 1
    spec = (r.normal(size=d.shape) + 1j * r.normal(size=d.shape)) / d ** power
    spec[0, 0] = 0
    n = np.fft.irfft2(spec, s=(h, w))
    return (n - n.min()) / (n.max() - n.min())


def picture(name, rgb):
    h, w = rgb.shape[:2]
    img = bpy.data.images.new(name, w, h, alpha=False)
    px = np.ones((h, w, 4), dtype=np.float32)
    px[..., :3] = np.clip(rgb, 0, 1)
    img.pixels.foreach_set(px.ravel())
    img.pack()
    return img


def mix(a, b, k):
    a, b = (np.array([int(x[i:i + 2], 16) / 255 for i in (1, 3, 5)]) for x in (a, b))
    return a * (1 - k[..., None]) + b * k[..., None]


def wood_image(name, light, dark, seed):
    n = 512 if LIGHT else 1024
    u = np.linspace(0, 1, n, endpoint=False)[None, :]
    bend = noise(n, n, 1.0, 0.45, 2.3, seed)
    ring = (0.5 + 0.5 * np.sin(2 * np.pi * (7 * u + 5 * bend))) ** 1.6
    fibre = np.clip((noise(n, n, 0.9, 0.022, 1.05, seed + 1) - 0.5) * 2.6 + 0.5, 0, 1)
    tone = noise(n, n, 1.0, 0.6, 2.0, seed + 2)
    return picture(name, mix(light, dark, np.clip(0.55 * (0.45 * ring + 0.35 * fibre + 0.35 * tone) + 0.05, 0, 1)))


def stone_image(name, light, dark, seed):
    n = 256 if LIGHT else 512
    k = 0.45 * noise(n, n, 1, 1, 1.6, seed) + 0.55 * np.clip((noise(n, n, 1, 1, 0.35, seed + 1) - 0.62) * 6, 0, 1)
    return picture(name, mix(light, dark, np.clip(k, 0, 1)))


def material(name, color="#ffffff", rough=0.5, metal=0.0, alpha=1.0, image=None, glow=None):
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nodes = m.node_tree.nodes
    p = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
    p.inputs["Base Color"].default_value = srgb(color)
    p.inputs["Roughness"].default_value = rough
    p.inputs["Metallic"].default_value = metal
    p.inputs["Alpha"].default_value = alpha
    if alpha < 1:
        m.surface_render_method = "BLENDED"
    if glow:
        p.inputs["Emission Color"].default_value = srgb(glow)
        p.inputs["Emission Strength"].default_value = 1.0
    if image is not None:
        t = nodes.new("ShaderNodeTexImage")
        t.image = image() if callable(image) else image
        m.node_tree.links.new(t.outputs["Color"], p.inputs["Base Color"])
    return m


# not full metals: VRoom has little to mirror, so a full one looks dark
OAK = lambda: material("Oak", rough=0.55, image=lambda: wood_image("oak", "#D8B686", "#A97F4F", 11))
STONE = lambda: material("Light stone", rough=0.35, image=lambda: stone_image("stone", "#EFEAE1", "#C3BAAC", 21))
STEEL = lambda: material("Steel", "#C9CCCF", 0.30, 0.55)
CHROME = lambda: material("Chrome", "#DDE0E3", 0.16, 0.6)
BLACK = lambda: material("Black metal", "#1D1D1F", 0.45, 0.4)
RUBBER = lambda: material("Black plastic", "#202123", 0.6)
CREAM = lambda: material("Cream enamel", "#EFE6D5", 0.42)
SAGE = lambda: material("Sage enamel", "#8E9F88", 0.5)
BRASS = lambda: material("Brass", "#D0A65A", 0.28, 0.55)
GLASS = lambda: material("Clear glass", "#E4EEF0", 0.05, 0.0, 0.16)
DARK_GLASS = lambda: material("Dark glass", "#15171A", 0.08, 0.1)


# ------------------------------------------------------------------ geometry

def B(p):
    return Vector((p[0], -p[2], p[1]))


class Model:
    """Everything of one model in one mesh, with a wood mapping whose grain runs along x, y or z."""

    def __init__(self):
        self.v, self.f, self.m, self.uv, self.mats = [], [], [], [], []

    def add(self, pts, faces, mat, grain="x"):
        """Points and faces in the axes of VRoom."""
        base = len(self.v)
        self.v += [Vector(p) for p in pts]
        if mat not in self.mats:
            self.mats.append(mat)
        g = "xyz".index(grain)
        ou, ov = rng.random(), rng.random()
        for f in faces:
            n = Vector((0, 0, 0))
            for i in range(len(f)):
                a, b = Vector(pts[f[i]]), Vector(pts[f[(i + 1) % len(f)]])
                n += Vector(((a.y - b.y) * (a.z + b.z), (a.z - b.z) * (a.x + b.x), (a.x - b.x) * (a.y + b.y)))
            k = max(range(3), key=lambda i: abs(n[i]))
            if k == g:
                u, w = [i for i in range(3) if i != g]
            else:
                w, u = g, next(i for i in range(3) if i != g and i != k)
            self.f.append([base + i for i in f])
            self.m.append(self.mats.index(mat))
            self.uv += [(pts[i][u] / 0.42 + ou, pts[i][w] / 1.25 + ov) for i in f]

    def mesh(self, bm, mat, grain="x", turn=None):
        bm.verts.index_update()
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        pts = [v.co.copy() for v in bm.verts]
        faces = [[v.index for v in f.verts] for f in bm.faces]
        bm.free()
        if turn is not None:
            pts = [turn @ p for p in pts]
        self.add([tuple(p) for p in pts], faces, mat, grain)

    def box(self, x0, x1, y0, y1, z0, z1, mat, grain=None, bevel=0.002, turn=None):
        size = (x1 - x0, y1 - y0, z1 - z0)
        if grain is None:
            grain = "xyz"[max(range(3), key=lambda i: size[i])]
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        for v in bm.verts:
            v.co = Vector(((x0 + x1) / 2 + v.co.x * size[0], (y0 + y1) / 2 + v.co.y * size[1], (z0 + z1) / 2 + v.co.z * size[2]))
        bevel = min(bevel, min(size) * 0.45)
        if bevel > 0.0004:
            bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bevel, segments=1 if LIGHT else (4 if bevel > 0.008 else 2), affect="EDGES", profile=0.5)
        self.mesh(bm, mat, grain, turn)

    def slab(self, poly, y0, y1, mat, grain="x", bevel=0.003, turn=None):
        """A flat board with this outline (x, z)."""
        bm = bmesh.new()
        low = [bm.verts.new((x, y0, z)) for x, z in poly]
        high = [bm.verts.new((x, y1, z)) for x, z in poly]
        n = len(poly)
        a, b = bm.faces.new(low), bm.faces.new(high)
        for i in range(n):
            bm.faces.new((low[i], low[(i + 1) % n], high[(i + 1) % n], high[i]))
        if bevel > 0:
            edges = list({e for f in (a, b) for e in f.edges})
            bmesh.ops.bevel(bm, geom=edges, offset=min(bevel, (y1 - y0) * 0.45), segments=1 if LIGHT else 3, affect="EDGES", profile=0.5)
        self.mesh(bm, mat, grain, turn)

    def ring(self, rows, mat, cap=True, grain="y"):
        """Joins rows of points (each a closed loop of the same length) into a skin."""
        bm = bmesh.new()
        rows = [[bm.verts.new(p) for p in row] for row in rows]
        n = len(rows[0])
        for a, b in zip(rows, rows[1:]):
            for i in range(n):
                bm.faces.new((a[i], a[(i + 1) % n], b[(i + 1) % n], b[i]))
        if cap:
            bm.faces.new(rows[0])
            bm.faces.new(rows[-1])
        self.mesh(bm, mat, grain)

    def lathe(self, x, z, profile, mat, n=None, cap=True, axis="y", at=0.0):
        """A round thing: the profile is (radius, height). axis "z": lying, the height goes to the front; then z is its y."""
        n = sides(n or 32)
        rows = []
        for r, h in profile:
            loop = [(math.cos(2 * math.pi * k / n) * max(r, 0.0004), math.sin(2 * math.pi * k / n) * max(r, 0.0004)) for k in range(n)]
            rows.append([(x + a, h, z + b) if axis == "y" else (x + a, z + b, at + h) for a, b in loop])
        self.ring(rows, mat, cap)

    def tube(self, pts, r, mat, n=None, grain="y"):
        n = sides(n or 12)
        pts = [Vector(p) for p in pts]
        rs = r if isinstance(r, (list, tuple)) else [r] * len(pts)
        rows, side = [], None
        for i, p in enumerate(pts):
            d = Vector((0, 0, 0))
            if i + 1 < len(pts):
                d += (pts[i + 1] - p).normalized()
            if i > 0:
                d += (p - pts[i - 1]).normalized()
            d.normalize()
            if side is None:
                side = d.cross(Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))).normalized()
            side = (side - d * side.dot(d)).normalized()
            up = d.cross(side)
            rows.append([tuple(p + side * (math.cos(2 * math.pi * k / n) * rs[i]) + up * (math.sin(2 * math.pi * k / n) * rs[i])) for k in range(n)])
        self.ring(rows, mat, True, grain)

    def build(self, name, sharp=35):
        low = min(p.y for p in self.v)                                 # it stands right on the floor
        for p in self.v:
            p.y -= low
        me = bpy.data.meshes.new(name)
        me.from_pydata([tuple(B(p)) for p in self.v], [], self.f)
        for m in self.mats:
            me.materials.append(m)
        me.polygons.foreach_set("material_index", self.m)
        layer = me.uv_layers.new(name="UVMap")
        layer.uv.foreach_set("vector", [c for p in self.uv for c in p])
        me.polygons.foreach_set("use_smooth", [True] * len(self.f))
        me.validate()
        me.set_sharp_from_angle(angle=math.radians(sharp))
        ob = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(ob)
        return ob


def sides(n):
    return max(8, n // 2) if LIGHT else n


def rounded(w, d, r, n=8, cx=0.0, cz=0.0):
    """The outline of a rectangle with round corners."""
    n = max(3, n // 2) if LIGHT else n
    pts = []
    for sx, sz, a0 in ((1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)):
        for i in range(n + 1):
            a = math.radians(a0 + 90 * i / n)
            pts.append((cx + sx * (w / 2 - r) + math.cos(a) * r, cz + sz * (d / 2 - r) + math.sin(a) * r))
    return pts


def bend(pts, n=6):
    """A soft line through the points (Catmull-Rom)."""
    n = max(2, n // 2) if LIGHT else n
    p = [Vector(q) for q in pts]
    p = [p[0] * 2 - p[1]] + p + [p[-1] * 2 - p[-2]]
    out = []
    for i in range(1, len(p) - 2):
        for k in range(n):
            t = k / n
            out.append(0.5 * (2 * p[i] + (p[i + 1] - p[i - 1]) * t + (2 * p[i - 1] - 5 * p[i] + 4 * p[i + 1] - p[i + 2]) * t * t + (3 * p[i] - p[i - 1] - 3 * p[i + 1] + p[i + 2]) * t ** 3))
    return [tuple(q) for q in out + [p[-2]]]


def tilt(degrees, y, z):
    """Turns round a line along x at (y, z): the top goes back."""
    return Matrix.Translation((0, y, z)) @ Matrix.Rotation(math.radians(-degrees), 4, "X") @ Matrix.Translation((0, -y, -z))


def handle(m, x0, x1, y, z, mat, r=0.005, out=0.028):
    """A bar on a front, along x."""
    m.tube([(x0, y, z + out), (x1, y, z + out)], r, mat, 10, "x")
    for x in (x0 + 0.012, x1 - 0.012):
        m.tube([(x, y, z - 0.002), (x, y, z + out)], r * 0.85, mat, 8, "z")


def ribs(m, x0, x1, y0, y1, z, mat, pitch=0.05, deep=0.014):
    """Upright half-round ribs on a front that looks to +z. They fall into place when sections stand side by side."""
    n = round((x1 - x0) / pitch)
    k = 4 if LIGHT else 8
    for i in range(n):
        c, r = x0 + pitch * (i + 0.5), pitch * 0.44
        arc = [(c + r * math.cos(math.pi * a / k), z + deep * math.sin(math.pi * a / k)) for a in range(k + 1)]
        m.ring([[(x, y, q) for x, q in arc] for y in (y0, y1)], mat, True, "y")


# ------------------------------------------------------------------ the models

def counter():
    """A straight part of the counter, 1.2 x 0.7 x 1.05. Guests see oak ribs, the staff has two cupboards and a shelf."""
    m = Model()
    oak, stone, dark, cream = OAK(), STONE(), BLACK(), CREAM()
    m.box(-0.6, 0.6, 0, 0.09, -0.27, 0.27, dark, bevel=0)
    m.box(-0.6, 0.6, 0.09, 1.01, 0.285, 0.31, oak, "y", 0)
    ribs(m, -0.6, 0.6, 0.09, 1.01, 0.309, oak)
    m.box(-0.6, -0.58, 0.09, 1.01, -0.31, 0.29, cream, "y", 0.001)
    m.box(0.58, 0.6, 0.09, 1.01, -0.31, 0.29, cream, "y", 0.001)
    m.box(-0.58, 0.58, 0.09, 0.11, -0.31, 0.29, cream, bevel=0)
    m.box(-0.58, 0.58, 0.70, 0.72, -0.31, 0.29, cream, bevel=0)
    m.box(-0.6, 0.6, 1.01, 1.05, -0.35, 0.35, stone, "x", 0.004)
    for x0, x1, hx in ((-0.578, -0.003, -0.14), (0.003, 0.578, 0.14)):
        m.box(x0, x1, 0.112, 0.698, -0.330, -0.312, oak, "y", 0.0015)
        m.tube([(hx - 0.07, 0.645, -0.344), (hx + 0.07, 0.645, -0.344)], 0.005, dark, 10, "x")
        for x in (hx - 0.055, hx + 0.055):
            m.tube([(x, 0.645, -0.328), (x, 0.645, -0.344)], 0.004, dark, 8, "z")
    return m


def till():
    """A tablet on a stand that looks at the cashier, and a card reader that looks at the guests, 0.35 x 0.3 x 0.4."""
    m = Model()
    steel, dark, body = STEEL(), RUBBER(), CREAM()
    m.slab(rounded(0.22, 0.20, 0.03, cx=-0.055, cz=0.03), 0, 0.014, steel, bevel=0.004)
    m.tube(bend([(-0.055, 0.01, -0.01), (-0.055, 0.10, -0.022), (-0.055, 0.21, -0.006)]), 0.014, steel, 14)
    t = tilt(18, 0.235, 0.0)
    m.box(-0.175, 0.065, 0.085, 0.395, -0.004, 0.012, dark, bevel=0.006, turn=t)
    m.box(-0.165, 0.055, 0.097, 0.383, 0.0118, 0.0128, material("Screen", "#22303A", 0.15, glow="#1B2A33"), bevel=0, turn=t)
    tiles = ["#E0A458", "#8FB996", "#D9795D", "#7FA6B8", "#E6CFA0", "#A98BB0"]
    for i, c in enumerate(tiles):
        x, y = -0.158 + (i % 3) * 0.070, 0.315 - (i // 3) * 0.068
        m.box(x, x + 0.062, y, y + 0.058, 0.0127, 0.0137, material("Tile " + c, c, 0.3, glow=c), bevel=0, turn=t)
    m.box(-0.158, 0.048, 0.180, 0.232, 0.0127, 0.0135, material("Panel", "#33454F", 0.3, glow="#2B3B45"), bevel=0, turn=t)
    m.box(-0.158, 0.048, 0.108, 0.168, 0.0127, 0.0139, material("Tile #7DBB7A", "#7DBB7A", 0.3, glow="#6FAE6C"), bevel=0, turn=t)
    # the card reader: turned to the guests, its screen at the top
    r = Matrix.Translation((0.130, 0.016, -0.066)) @ Matrix.Rotation(math.radians(-24), 4, "X")
    m.box(-0.045, 0.045, 0.028, 0.056, -0.085, 0.085, dark, bevel=0.010, turn=r)
    m.box(-0.036, 0.036, 0.0555, 0.0570, -0.010, 0.066, material("Reader screen", "#9DB6BD", 0.2, glow="#7E979E"), bevel=0, turn=r)
    for i in range(12):
        x, z = -0.026 + (i % 3) * 0.026, -0.022 - (i // 3) * 0.0155
        m.box(x - 0.010, x + 0.010, 0.0555, 0.0590, z - 0.0055, z + 0.0055, body, bevel=0.001, turn=r)
    m.box(0.095, 0.165, 0, 0.055, -0.060, 0.000, dark, bevel=0.008)
    return m


def machine():
    """An espresso machine with two groups, 0.75 x 0.55 x 0.5. The barista stands at the front, guests see the coloured back."""
    m = Model()
    steel, chrome, dark, cream, oak = STEEL(), CHROME(), RUBBER(), CREAM(), OAK()
    for x in (-0.31, 0.31):
        for z in (-0.20, 0.20):
            m.lathe(x, z, [(0.018, 0), (0.022, 0.006), (0.016, 0.034)], dark, 20)
    m.box(-0.355, 0.355, 0.032, 0.105, -0.255, 0.255, steel, bevel=0.012)
    m.box(-0.325, 0.325, 0.104, 0.110, 0.012, 0.240, dark, bevel=0.002)
    for i in range(23):
        x = -0.308 + i * 0.028
        m.box(x - 0.004, x + 0.004, 0.109, 0.1145, 0.020, 0.232, chrome, "z", 0)
    m.box(-0.345, 0.345, 0.100, 0.345, -0.250, 0.005, steel, bevel=0.010)
    m.box(-0.300, 0.300, 0.125, 0.300, 0.003, 0.010, chrome, bevel=0.003)
    m.box(-0.375, 0.375, 0.325, 0.450, -0.262, 0.190, cream, bevel=0.022)
    m.box(-0.340, 0.340, 0.345, 0.430, 0.186, 0.194, steel, bevel=0.004)
    # the back, for the guests
    m.box(-0.330, 0.330, 0.115, 0.315, -0.262, -0.248, cream, bevel=0.005)
    m.box(-0.300, 0.300, 0.195, 0.235, -0.268, -0.258, oak, "x", 0.003)
    # the warm top for cups, with a rail
    m.box(-0.335, 0.335, 0.449, 0.455, -0.225, 0.150, steel, bevel=0.002)
    rail = [(x, 0.492, z) for x, z in rounded(0.68, 0.385, 0.03, 6, 0, -0.037)]
    m.tube(rail + [rail[0]], 0.0045, chrome, 10)
    for x in (-0.34, 0, 0.34):
        for z in (-0.2295, 0.1555):
            m.tube([(x, 0.445, z), (x, 0.492, z)], 0.004, chrome, 8)
    for i in range(6):
        for k in range(3):
            cup(m, -0.265 + i * 0.105, -0.155 + k * 0.105, 0.455, SAGE() if (i + 2 * k) % 5 == 0 else PORCELAIN(), 0.95, True, math.radians(30 + 50 * ((i + k) % 3)))
    for g in (-0.165, 0.165):
        m.box(g - 0.045, g + 0.045, 0.285, 0.340, 0.040, 0.165, steel, bevel=0.010)
        m.lathe(g, 0.110, [(0.040, 0.300), (0.043, 0.292), (0.043, 0.262), (0.039, 0.256)], chrome, 32)
        m.lathe(g, 0.110, [(0.036, 0.260), (0.037, 0.252), (0.036, 0.232), (0.028, 0.224)], steel, 32)
        m.tube([(g, 0.243, 0.140), (g, 0.240, 0.168)], 0.008, chrome, 12)
        m.tube(bend([(g, 0.240, 0.166), (g, 0.237, 0.200), (g, 0.229, 0.240), (g, 0.222, 0.272)]), [0.010 + 0.005 * math.sin(math.pi * k / 18) for k in range(19)] if not LIGHT else 0.013, dark, 14, "z")
        for s in (-1, 1):
            m.tube(bend([(g, 0.226, 0.110), (g + s * 0.012, 0.214, 0.110), (g + s * 0.017, 0.198, 0.110)], 4), 0.0055, chrome, 10)
        for i in range(4):
            m.lathe(g - 0.042 + i * 0.028, 0.388, [(0.0095, 0), (0.0095, 0.006), (0.008, 0.008)], dark, 16, axis="z", at=0.193)
    m.lathe(0, 0.388, [(0.030, 0), (0.030, 0.010), (0.027, 0.012)], chrome, 32, axis="z", at=0.192)
    m.lathe(0, 0.388, [(0.025, 0), (0.025, 0.0008)], material("Dial", "#F6F4EE", 0.4), 28, axis="z", at=0.2042)
    m.box(-0.0012, 0.0012, 0.386, 0.407, 0.2050, 0.2062, material("Needle", "#B5452F", 0.5), bevel=0, turn=Matrix.Translation((0, 0.388, 0)) @ Matrix.Rotation(math.radians(35), 4, "Z") @ Matrix.Translation((0, -0.388, 0)))
    for s in (-1, 1):
        m.lathe(s * 0.300, 0.388, [(0.010, 0), (0.010, 0.012), (0.022, 0.013), (0.023, 0.030), (0.019, 0.034)], dark, 24, axis="z", at=0.193)
        m.lathe(s * 0.322, 0.175, [(0.013, 0.335), (0.016, 0.324), (0.010, 0.312)], chrome, 20)
        m.tube(bend([(s * 0.322, 0.318, 0.175), (s * 0.326, 0.280, 0.198), (s * 0.330, 0.200, 0.215), (s * 0.326, 0.140, 0.226)]), 0.0052, chrome, 12)
        m.lathe(s * 0.326, 0.226, [(0.0075, 0.142), (0.0075, 0.130), (0.004, 0.124)], chrome, 14)
        m.tube([(s * 0.3275, 0.262, 0.2025), (s * 0.3295, 0.222, 0.2115)], 0.0095, dark, 14)
    return m


def grinder():
    """A coffee grinder, 0.22 x 0.4 x 0.55. The barista is at the front, where the fork for the holder is."""
    m = Model()
    dark, steel, cream, chrome = RUBBER(), STEEL(), CREAM(), CHROME()
    m.slab(rounded(0.20, 0.38, 0.035, cz=0.0), 0, 0.030, dark, bevel=0.008)
    m.slab(rounded(0.15, 0.17, 0.020, cz=0.105), 0.030, 0.036, steel, bevel=0.002)
    m.slab(rounded(0.170, 0.200, 0.045, cz=-0.075), 0.028, 0.330, cream, "y", 0.012)
    m.lathe(0, -0.055, [(0.078, 0.328), (0.080, 0.336), (0.080, 0.362), (0.074, 0.368)], dark, 40)
    m.lathe(0, -0.055, [(0.066, 0.366), (0.066, 0.378)], chrome, 36)
    m.lathe(0, -0.055, [(0.046, 0.379), (0.060, 0.390), (0.082, 0.445)], material("Coffee beans", "#4A2C1B", 0.6), 32)
    m.lathe(0, -0.055, [(0.050, 0.376), (0.064, 0.388), (0.106, 0.505), (0.107, 0.520)], material("Smoked glass", "#8E8478", 0.08, 0.0, 0.30), 40)
    m.lathe(0, -0.055, [(0.110, 0.516), (0.110, 0.530), (0.104, 0.536), (0.022, 0.538), (0.020, 0.550), (0.014, 0.550)], dark, 40)
    # the neck and the spout
    m.box(-0.036, 0.036, 0.255, 0.318, 0.015, 0.105, steel, bevel=0.012)
    m.lathe(0, 0.085, [(0.026, 0.258), (0.022, 0.238), (0.013, 0.205)], dark, 24)
    for s in (-1, 1):
        m.tube([(s * 0.030, 0.165, 0.010), (s * 0.030, 0.165, 0.125)], 0.0055, chrome, 10, "z")
    m.box(-0.040, 0.040, 0.150, 0.180, 0.012, 0.030, dark, bevel=0.004)
    m.box(-0.028, 0.028, 0.268, 0.306, 0.104, 0.108, DARK_GLASS(), bevel=0.002)
    m.lathe(0.055, 0.070, [(0.013, 0), (0.013, 0.012), (0.010, 0.015)], dark, 20, axis="z", at=0.022)
    return m


def display():
    """A glass case for cakes, 1.2 x 0.7 x 1.25, with empty shelves. Guests see it from the front, the staff opens the back."""
    m = Model()
    oak, dark, stone, glass, steel = OAK(), BLACK(), STONE(), GLASS(), STEEL()
    m.box(-0.6, 0.6, 0, 0.09, -0.27, 0.27, dark, bevel=0)
    m.box(-0.6, 0.6, 0.09, 0.56, -0.33, 0.29, CREAM(), "y", 0.001)
    m.box(-0.6, 0.6, 0.09, 0.56, 0.288, 0.31, oak, "y", 0)
    ribs(m, -0.6, 0.6, 0.09, 0.56, 0.309, oak)
    m.box(-0.6, 0.6, 0.56, 0.60, -0.35, 0.35, stone, "x", 0.004)
    t = 0.018
    for x in (-0.6, 0.6 - t):
        for z in (-0.34, 0.34 - t):
            m.box(x, x + t, 0.60, 1.232, z, z + t, dark, "y", 0.002)
    for y0, y1 in ((0.60, 0.612), (1.232, 1.25)):
        for z in (-0.34, 0.34 - t):
            m.box(-0.6, 0.6, y0, y1, z, z + t, dark, "x", 0.002)
        for x in (-0.6, 0.6 - t):
            m.box(x, x + t, y0, y1, -0.34, 0.34, dark, "z", 0.002)
    m.box(-0.59, 0.59, 1.238, 1.246, -0.33, 0.33, glass, bevel=0)
    m.box(-0.583, 0.583, 0.61, 1.234, 0.328, 0.334, glass, bevel=0)
    for x in (-0.594, 0.588):
        m.box(x, x + 0.006, 0.61, 1.234, -0.323, 0.323, glass, bevel=0)
    m.box(-0.583, 0.01, 0.61, 1.234, -0.330, -0.325, glass, bevel=0)
    m.box(-0.01, 0.583, 0.61, 1.234, -0.337, -0.332, glass, bevel=0)
    for x in (-0.03, 0.03):
        m.box(x - 0.006, x + 0.006, 0.80, 1.02, -0.348, -0.336, dark, "y", 0.002)
    for y in (0.815, 1.02):
        m.box(-0.578, 0.578, y, y + 0.010, -0.29, 0.27, material("Shelf glass", "#DCE9E8", 0.08, 0.0, 0.42), bevel=0)
        for x in (-0.580, 0.568):
            m.box(x, x + 0.012, y - 0.014, y, -0.32, 0.30, steel, "z", 0.001)
        m.box(-0.578, 0.578, y - 0.004, y + 0.011, 0.270, 0.276, steel, "x", 0.001)
    m.box(-0.57, 0.57, 1.222, 1.232, 0.285, 0.310, material("Warm light", "#FFF1D6", 0.5, glow="#FFE3B0"), bevel=0)
    return m


def stock():
    """An empty stock shelf, 1.2 x 0.5 x 1.8: four boards in a black frame."""
    m = Model()
    oak, dark = OAK(), BLACK()
    for x in (-0.6, 0.57):
        for z in (-0.25, 0.22):
            m.box(x, x + 0.03, 0, 1.8, z, z + 0.03, dark, "y", 0.003)
        for y in (0.115, 0.565, 1.015, 1.465, 1.77):
            m.box(x + 0.004, x + 0.026, y, y + 0.024, -0.22, 0.22, dark, "z", 0.002)
    for y in (0.135, 0.585, 1.035, 1.485):
        m.box(-0.568, 0.568, y - 0.018, y + 0.004, -0.245, -0.225, dark, "x", 0.002)
        m.box(-0.568, 0.568, y - 0.018, y + 0.004, 0.225, 0.245, dark, "x", 0.002)
        m.box(-0.568, 0.568, y + 0.004, y + 0.028, -0.245, 0.245, oak, "x", 0.003)
    m.box(-0.57, 0.57, 1.772, 1.794, -0.245, -0.225, dark, "x", 0.002)
    m.tube([(-0.575, 0.16, -0.236), (0.575, 1.48, -0.236)], 0.004, dark, 8)
    m.tube([(0.575, 0.16, -0.243), (-0.575, 1.48, -0.243)], 0.004, dark, 8)
    return m


def worktop():
    """A worktop with cupboards, 1.2 x 0.6 x 0.9: two drawers over two doors."""
    m = Model()
    stone, sage, dark, brass = STONE(), SAGE(), BLACK(), BRASS()
    m.box(-0.6, 0.6, 0, 0.10, -0.29, 0.22, dark, bevel=0)
    m.box(-0.6, 0.6, 0.10, 0.86, -0.30, 0.265, CREAM(), "y", 0.001)
    m.box(-0.6, 0.6, 0.86, 0.90, -0.30, 0.30, stone, "x", 0.004)
    for x0, x1 in ((-0.597, -0.002), (0.002, 0.597)):
        m.box(x0, x1, 0.685, 0.853, 0.266, 0.285, sage, "x", 0.002)
        m.box(x0, x1, 0.105, 0.681, 0.266, 0.285, sage, "y", 0.002)
        c = (x0 + x1) / 2
        m.box(x0 + 0.055, x1 - 0.055, 0.160, 0.626, 0.284, 0.287, sage, "y", 0.001)
        handle(m, c - 0.08, c + 0.08, 0.770, 0.285, brass, 0.0045, 0.012)
        inner = x1 - 0.028 if x1 < 0.1 else x0 + 0.028
        m.tube([(inner, 0.52, 0.2965), (inner, 0.64, 0.2965)], 0.0035, brass, 10)
        for y in (0.535, 0.625):
            m.tube([(inner, y, 0.284), (inner, y, 0.2965)], 0.003, brass, 8, "z")
    return m


def table_two():
    """A round table for two, 0.6 x 0.75: a light stone top, so it stands out on a wooden floor."""
    m = Model()
    top, dark = STONE(), BLACK()
    n = 28 if LIGHT else 64
    m.slab([(0.3 * math.cos(2 * math.pi * k / n), 0.3 * math.sin(2 * math.pi * k / n)) for k in range(n)], 0.722, 0.75, top, "x", 0.006)
    m.lathe(0, 0, [(0.11, 0.714), (0.11, 0.722)], dark, 32)
    m.lathe(0, 0, [(0.205, 0), (0.205, 0.006), (0.195, 0.012), (0.045, 0.018), (0.028, 0.030), (0.022, 0.055), (0.022, 0.690), (0.034, 0.716)], dark, 48)
    return m


def table_four():
    """A table for four, 1.2 x 0.7 x 0.75, on two legs, with the same stone top."""
    m = Model()
    top, dark = STONE(), BLACK()
    m.slab(rounded(1.2, 0.7, 0.05), 0.720, 0.75, top, "x", 0.006)
    for x in (-0.36, 0.36):
        m.slab(rounded(0.09, 0.56, 0.035, cx=x), 0, 0.016, dark, "z", 0.004)
        m.tube([(x, 0.010, 0), (x, 0.715, 0)], 0.026, dark, 24)
        m.box(x - 0.035, x + 0.035, 0.708, 0.720, -0.24, 0.24, dark, "z", 0.003)
    m.tube([(-0.36, 0.62, 0), (0.36, 0.62, 0)], 0.012, dark, 14, "x")
    return m


def chair():
    """A cafe chair, 0.45 x 0.5 x 0.85, the seat at 0.45. The person who sits looks to the front."""
    m = Model()
    oak, dark = OAK(), BLACK()
    n = 4 if LIGHT else 10
    m.slab(rounded(0.42, 0.42, 0.13, 10, cz=0.025), 0.426, 0.45, oak, "z", 0.008)
    for s in (-1, 1):
        m.tube(bend([(s * 0.150, 0.428, 0.165), (s * 0.170, 0.400, 0.185), (s * 0.186, 0.200, 0.212), (s * 0.212, 0.0, 0.236)], 5), 0.0115, dark, 14)
        m.tube(bend([(s * 0.212, 0.0, -0.236), (s * 0.186, 0.220, -0.185), (s * 0.176, 0.440, -0.172), (s * 0.180, 0.620, -0.219), (s * 0.186, 0.800, -0.2255)], 5), 0.0115, dark, 14)
        m.tube([(s * 0.176, 0.410, -0.166), (s * 0.168, 0.410, 0.180)], 0.008, dark, 10, "z")
    for z, x in ((0.180, 0.168), (-0.170, 0.176)):
        m.tube([(-x, 0.410, z), (x, 0.410, z)], 0.008, dark, 10, "x")
    # the back: a band of bent wood that embraces the person
    rows = []
    for i in range(2 * n + 1):
        t = i / n - 1
        x, z = 0.212 * t, -0.236 + 0.040 * t * t
        dx, dz = 0.212, 0.080 * t
        ln = math.hypot(dx, dz)
        nx, nz = -dz / ln * 0.007, dx / ln * 0.007
        low, high = 0.655 + 0.022 * abs(t) ** 4, 0.85 - 0.045 * abs(t) ** 4
        e = 0.0035
        rows.append([(x + nx, low + e, z + nz), (x + nx, high - e, z + nz), (x + nx * 0.4, high, z + nz * 0.4), (x - nx * 0.4, high, z - nz * 0.4),
                     (x - nx, high - e, z - nz), (x - nx, low + e, z - nz), (x - nx * 0.4, low, z - nz * 0.4), (x + nx * 0.4, low, z + nz * 0.4)])
    m.ring(rows, oak, True, "x")
    return m


def oven():
    """An oven for a worktop, 0.6 x 0.6 x 0.45: a glass door and two knobs."""
    m = Model()
    steel, dark, chrome = STEEL(), RUBBER(), CHROME()
    for x in (-0.24, 0.24):
        for z in (-0.22, 0.20):
            m.lathe(x, z, [(0.020, 0), (0.020, 0.022)], dark, 18)
    m.box(-0.30, 0.30, 0.020, 0.45, -0.30, 0.255, steel, bevel=0.010)
    m.box(-0.285, 0.150, 0.045, 0.425, 0.253, 0.278, dark, bevel=0.006)
    m.box(-0.250, 0.115, 0.085, 0.345, 0.277, 0.280, DARK_GLASS(), bevel=0.001)
    for y in (0.150, 0.225):
        m.box(-0.235, 0.100, y, y + 0.004, 0.2795, 0.2808, chrome, bevel=0)
    m.box(-0.225, 0.090, 0.318, 0.328, 0.2795, 0.2808, material("Oven light", "#FFD9A0", 0.5, glow="#D99A4E"), bevel=0)
    handle(m, -0.250, 0.115, 0.388, 0.276, chrome, 0.0055, 0.018)
    m.box(0.165, 0.285, 0.045, 0.425, 0.253, 0.262, dark, bevel=0.003)
    m.box(0.183, 0.267, 0.350, 0.395, 0.261, 0.263, material("Oven screen", "#2C4A4A", 0.2, glow="#3D7C78"), bevel=0)
    for y in (0.275, 0.185):
        m.lathe(0.225, y, [(0.028, 0), (0.028, 0.004), (0.022, 0.005), (0.021, 0.026), (0.018, 0.029)], chrome, 32, axis="z", at=0.261)
        m.box(0.2235, 0.2265, y + 0.004, y + 0.020, 0.2895, 0.2915, dark, bevel=0)
    for i in range(3):
        m.lathe(0.195 + i * 0.030, 0.095, [(0.008, 0), (0.008, 0.005)], steel, 16, axis="z", at=0.261)
    return m


def cleaning():
    """The cleaning corner, 0.6 x 0.5 x 1.5: a rail with a mop and a broom, a bucket and a box with bottles."""
    m = Model()
    oak, dark, steel = OAK(), BLACK(), STEEL()
    blue, white = material("Blue plastic", "#5E8AA0", 0.45), material("White plastic", "#EDEBE5", 0.45)
    m.slab(rounded(0.60, 0.50, 0.02), 0, 0.012, material("Grey mat", "#6C6F70", 0.9), bevel=0.003)
    m.box(-0.28, 0.28, 1.30, 1.38, -0.25, -0.228, oak, "x", 0.003)
    for x in (-0.18, 0.02, 0.20):
        m.tube(bend([(x, 1.345, -0.230), (x, 1.335, -0.205), (x, 1.350, -0.190)], 4), 0.005, dark, 10)
    # the bucket with its wringer
    bx, bz = -0.12, 0.06
    m.lathe(bx, bz, [(0.105, 0.012), (0.112, 0.020), (0.142, 0.290), (0.150, 0.292), (0.150, 0.302), (0.136, 0.302), (0.108, 0.040), (0.02, 0.036)], blue, 40)
    m.lathe(bx, bz, [(0.090, 0.200), (0.124, 0.296), (0.119, 0.296), (0.085, 0.200)], white, 32, cap=False)
    m.tube(bend([(bx - 0.147, 0.285, bz), (bx - 0.130, 0.225, bz + 0.095), (bx, 0.200, bz + 0.152), (bx + 0.130, 0.225, bz + 0.095), (bx + 0.147, 0.285, bz)]), 0.004, steel, 8)
    # the mop stands in the bucket and leans to the rail
    m.tube([(bx + 0.01, 0.13, bz), (-0.18, 1.50, -0.196)], 0.011, oak, 14)
    m.lathe(bx + 0.005, bz - 0.005, [(0.030, 0.36), (0.034, 0.34), (0.034, 0.30), (0.060, 0.20), (0.066, 0.12)], white, 24)
    # the broom
    m.tube([(0.20, 0.20, -0.120), (0.20, 1.46, -0.196)], 0.0105, oak, 14)
    m.box(0.065, 0.285, 0.150, 0.200, -0.140, -0.095, dark, "x", 0.008)
    for i in range(11 if LIGHT else 21):
        x = 0.075 + i * (0.200 / (10 if LIGHT else 20))
        m.box(x - 0.0042, x + 0.0042, 0.014, 0.155, -0.135, -0.100, blue, "y", 0.001)
    # bottles without names in a small box
    m.box(0.060, 0.270, 0.012, 0.100, 0.070, 0.082, oak, "x", 0.002)
    m.box(0.060, 0.270, 0.012, 0.100, 0.178, 0.190, oak, "x", 0.002)
    for x in (0.060, 0.258):
        m.box(x, x + 0.012, 0.012, 0.100, 0.082, 0.178, oak, "z", 0.002)
    m.box(0.070, 0.260, 0.012, 0.020, 0.080, 0.180, oak, "x", 0)
    for x, c, cap in ((0.102, "#D9A441", dark), (0.165, "#7FAE8B", white), (0.228, "#EDEBE5", blue)):
        m.lathe(x, 0.130, [(0.026, 0.020), (0.028, 0.026), (0.028, 0.150), (0.022, 0.172), (0.011, 0.182), (0.011, 0.192)], material("Bottle " + c, c, 0.35), 24)
        m.lathe(x, 0.130, [(0.014, 0.190), (0.014, 0.212), (0.011, 0.216)], cap, 18)
    m.box(0.156, 0.174, 0.214, 0.228, 0.122, 0.168, dark, "z", 0.003)
    return m


def shifts():
    """A board with the shifts for a wall, 0.8 x 0.05 x 0.6: empty rows and a few colour cards, no words."""
    m = Model()
    oak, line = OAK(), material("Grey line", "#B9B6AE", 0.7)
    m.box(-0.38, 0.38, 0.02, 0.58, -0.022, 0.006, material("White board", "#F5F3EC", 0.35), bevel=0)
    for y in (0, 0.57):
        m.box(-0.4, 0.4, y, y + 0.03, -0.025, 0.020, oak, "x", 0.003)
    for x in (-0.4, 0.37):
        m.box(x, x + 0.03, 0.03, 0.57, -0.025, 0.020, oak, "y", 0.003)
    for i in range(6):
        y = 0.085 + i * 0.080
        m.box(-0.345, 0.345, y - 0.0012, y + 0.0012, 0.0055, 0.0068, line, bevel=0)
    for i in range(8):
        x = -0.345 + i * (0.69 / 7)
        m.box(x - 0.0012, x + 0.0012, 0.085, 0.545, 0.0055, 0.0068, line, bevel=0)
    colours = ["#D9795D", "#8FB996", "#E0A458", "#7FA6B8"]
    for c, r in ((0, 4), (1, 2), (2, 3), (3, 1), (4, 4), (5, 0), (6, 2), (2, 0), (5, 3), (0, 1)):
        x, y = -0.345 + (c + 0.5) * 0.69 / 7, 0.125 + r * 0.080
        k = colours[(c + r) % 4]
        m.box(x - 0.036, x + 0.036, y - 0.026, y + 0.026, 0.006, 0.0085, material("Card " + k, k, 0.7), bevel=0)
        m.lathe(x, y + 0.017, [(0.006, 0), (0.006, 0.005), (0.004, 0.007)], BLACK(), 14, axis="z", at=0.0082)
    m.box(-0.12, 0.12, 0.022, 0.034, 0.004, 0.025, oak, "x", 0.002)
    return m


def lamp():
    """A pendant lamp, 0.35 x 0.35 x 0.9 with its cord: hang its lower edge at 2.1 m under a ceiling of 3 m."""
    m = Model()
    dark, brass = BLACK(), BRASS()
    shade = [(p[0], max(0.0, p[1])) for p in bend([(0.028, 0.215, 0), (0.060, 0.206, 0), (0.100, 0.178, 0), (0.135, 0.130, 0), (0.160, 0.068, 0), (0.175, 0.0, 0)], 6)]
    inner = [(r - 0.004, h - 0.003 if h > 0.01 else 0.0) for r, h in shade][::-1]
    m.lathe(0, 0, shade + [(0.172, 0.0)], material("Terracotta enamel", "#B9694A", 0.45), 56, cap=False)
    m.lathe(0, 0, inner[1:] + [(0.004, 0.208)], material("Warm white", "#FFF3DC", 0.6, glow="#8A6B40"), 56, cap=False)
    m.lathe(0, 0, [(0.030, 0.205), (0.030, 0.245), (0.022, 0.262), (0.008, 0.272)], brass, 32)
    m.lathe(0, 0, [(0.006, 0.066), (0.024, 0.074), (0.036, 0.098), (0.034, 0.122), (0.018, 0.150), (0.016, 0.200)], material("Bulb", "#FFF0CF", 0.4, glow="#FFDFA3"), 28)
    m.tube([(0, 0.265, 0), (0, 0.885, 0)], 0.0035, dark, 8)
    m.lathe(0, 0, [(0.010, 0.868), (0.050, 0.878), (0.052, 0.900)], dark, 32)
    return m


# ------------------------------------------------------------------ small things: dishes, sweets, decor

PORCELAIN = lambda: material("Porcelain", "#F3EFE7", 0.25)
KRAFT = lambda: material("Kraft paper", "#B58B5E", 0.85)
CHOCOLATE = lambda: material("Chocolate", "#3D2217", 0.32)
WHIPPED = lambda: material("Whipped cream", "#FBF2E2", 0.6)
CRUST = lambda: material("Golden crust", "#C6853F", 0.5)
SPONGE = lambda: material("Sponge", "#DDB373", 0.8)
BERRY = lambda: material("Berry", "#A8203A", 0.22)
BLUEBERRY = lambda: material("Blueberry", "#3B4270", 0.35)
LEAF = lambda: material("Leaf", "#4F7B4C", 0.55)
TERRACOTTA = lambda: material("Terracotta", "#B9694A", 0.6)
SLATE = lambda: material("Slate", "#34373A", 0.7)
BEANS = lambda: material("Coffee beans", "#4A2C1B", 0.6)


def turned(m, x, z, y, profile, mat, n=24, cap=True):
    """A lathe that stands at the height y."""
    m.lathe(x, z, [(r, y + h) for r, h in profile], mat, n, cap)


def ball(m, x, y, z, r, mat, n=12, flat=1.0):
    k = 3 if LIGHT else 6
    m.lathe(x, z, [(r * math.sin(math.pi * i / k), y - r * flat * math.cos(math.pi * i / k)) for i in range(k + 1)], mat, n, True)


def cup(m, x, z, y, mat, size=1.0, over=False, turn=0.0):
    """A cup with a handle; over: it stands on its rim."""
    p = [(0.021, 0), (0.024, 0.004), (0.036, 0.026), (0.041, 0.058), (0.0385, 0.058), (0.0335, 0.027), (0.018, 0.007)]
    h = 0.058 * size
    at = (lambda v: y + h - v) if over else (lambda v: y + v)
    m.lathe(x, z, [(r * size, at(v * size)) for r, v in p], mat, 28)
    c, s = math.cos(turn), math.sin(turn)
    m.tube([(x + c * r * size, at(v * size), z + s * r * size) for r, v in bend_flat([(0.036, 0.046), (0.056, 0.044), (0.056, 0.024), (0.034, 0.020)])], 0.0036 * size, mat, 8)


def bend_flat(pts):
    return [(p[0], p[1]) for p in bend([(a, b, 0) for a, b in pts], 4)]


def sector(r, a0, a1, inner=0.0):
    n = max(6, round((a1 - a0) / (15 if LIGHT else 7)))
    arc = [math.radians(a0 + (a1 - a0) * i / n) for i in range(n + 1)]
    out = [(r * math.cos(a), r * math.sin(a)) for a in arc]
    return out + ([(inner * math.cos(a), inner * math.sin(a)) for a in reversed(arc)] if inner else [(0, 0)])


def cake(m, x, z, y, r, layers, coat, top, a0=118, a1=422, side=True):
    """A cake with a slice taken out in front: layers are (height, material)."""
    y0 = y
    for h, mat in layers:
        m.slab([(x + a, z + b) for a, b in sector(r - 0.004, a0, a1)], y, y + h, mat, bevel=0)
        y += h
    if side:
        m.slab([(x + a, z + b) for a, b in sector(r, a0, a1, r - 0.0045)], y0, y + 0.004, coat, bevel=0)
    m.slab([(x + a, z + b) for a, b in sector(r, a0, a1)], y, y + 0.006, top, bevel=0.002)
    return y + 0.006


def stand(m, x, z, r=0.15):
    """A low porcelain cake stand; gives the height of its plate."""
    turned(m, x, z, 0, [(0.060, 0), (0.058, 0.005), (0.026, 0.012), (0.024, 0.024), (0.060, 0.030), (r, 0.034), (r + 0.002, 0.041), (r - 0.004, 0.041), (r - 0.010, 0.038)], PORCELAIN(), 48)
    return 0.038


def cakes():
    """Three cakes for a glass case, 1.1 x 0.32 x 0.14: chocolate, cheesecake with berries, honey cake."""
    m = Model()
    choc, cream, berry = CHOCOLATE(), WHIPPED(), BERRY()
    y = stand(m, -0.38, 0)
    dark = material("Dark sponge", "#5A3423", 0.85)
    top = cake(m, -0.38, 0, y, 0.128, [(0.018, dark), (0.007, cream), (0.018, dark), (0.007, cream), (0.018, dark)], choc, choc)
    for i in range(9):
        a = math.radians(135 + i * 34)
        px, pz = -0.38 + 0.098 * math.cos(a), 0.098 * math.sin(a)
        turned(m, px, pz, top - 0.001, [(0.014, 0), (0.0155, 0.004), (0.010, 0.010), (0.004, 0.013)], cream, 14)
        ball(m, px, top + 0.018, pz, 0.0085, berry, 12)
    y = stand(m, 0, 0)
    top = cake(m, 0, 0, y, 0.128, [(0.014, material("Biscuit base", "#A9713D", 0.9)), (0.048, material("Cheesecake", "#F6E3B4", 0.55))], WHIPPED(), material("Berry sauce", "#8E1D33", 0.15), side=False)
    r = random.Random(5)
    for i in range(26):
        a, d = math.radians(r.uniform(126, 414)), 0.108 * math.sqrt(r.uniform(0.02, 1))
        ball(m, d * math.cos(a), top + 0.006, d * math.sin(a), r.uniform(0.008, 0.011), BLUEBERRY() if i % 3 == 0 else berry, 12)
    y = stand(m, 0.38, 0)
    honey, crumb = material("Honey layer", "#B87333", 0.8), material("Honey crumbs", "#CF9A55", 0.95)
    top = cake(m, 0.38, 0, y, 0.128, [(0.0075, honey), (0.0045, cream)] * 6, crumb, crumb)
    for i in range(16):
        a = math.radians(124 + i * 19.6)
        ball(m, 0.38 + 0.112 * math.cos(a), top + 0.002, 0.112 * math.sin(a), 0.0065, CRUST(), 10)
    return m


def croissant(m, x, z, y, turn, size=1.0, glaze=None):
    n = 28 if LIGHT else 70
    pts, rs = [], []
    for i in range(n + 1):
        t = i / n
        a = math.radians(-105 + 210 * t) + turn
        thick = math.sin(math.pi * min(max(t, 0.0), 1.0)) ** 0.95
        r = (0.0050 + 0.0165 * thick * (0.80 + 0.20 * abs(math.sin(math.pi * 7 * t)) ** 0.55)) * size
        rs.append(r)
        pts.append((x + math.cos(a) * 0.045 * size - math.cos(turn) * 0.018 * size, y + 0.0180 * size, z + math.sin(a) * 0.050 * size - math.sin(turn) * 0.018 * size))
    m.tube(pts, rs, CRUST(), 16)
    if glaze:
        k = n // 4
        m.tube([(p[0], p[1] + 0.0052 * size, p[2]) for p in pts[k:-k]], [r * 0.82 for r in rs[k:-k]], glaze, 14)


def pastries():
    """Fresh pastries for a glass case, 1.1 x 0.36 x 0.1: croissants, cinnamon rolls, cupcakes."""
    m = Model()
    oak = OAK()
    m.slab(rounded(0.40, 0.34, 0.03, cx=-0.35), 0, 0.012, oak, "x", 0.003)
    for i in range(6):
        croissant(m, -0.35 + (i % 3 - 1) * 0.122, -0.08 + (i // 3) * 0.155, 0.012, math.radians(90 + (i * 37 % 26) - 13), 1.12, CHOCOLATE() if i // 3 == 0 else None)
    m.slab(rounded(0.27, 0.32, 0.03, cx=0.02), 0, 0.010, PORCELAIN(), bevel=0.003)
    sugar = WHIPPED()
    for i in range(4):
        x, z = 0.02 + (i % 2 - 0.5) * 0.120, (i // 2 - 0.5) * 0.140
        k = 24 if LIGHT else 52
        pts = [(x + math.cos(t) * r, 0.029, z + math.sin(t) * r) for t, r in ((i + 5.2 * math.pi * j / k, 0.004 + 0.044 * j / k) for j in range(k + 1))]
        m.tube(pts, 0.0125, CRUST(), 10)
        m.tube([(p[0], 0.0415, p[2]) for p in pts[::2]], 0.0042, sugar, 6)
        turned(m, x, z, 0.010, [(0.050, 0), (0.050, 0.016), (0.044, 0.020)], material("Cinnamon", "#8A5327", 0.8), 24)
    m.slab(rounded(0.34, 0.32, 0.03, cx=0.375), 0, 0.012, SLATE(), bevel=0.003)
    frost = [material("Pink cream", "#E7A9A8", 0.55), sugar, material("Mint cream", "#B5CFAE", 0.55)]
    for i in range(6):
        x, z = 0.375 + (i % 3 - 1) * 0.104, (i // 3 - 0.5) * 0.145
        turned(m, x, z, 0.012, [(0.026, 0), (0.035, 0.036), (0.037, 0.040), (0.030, 0.046)], KRAFT(), 24)
        rows = [(0.036, 0.040), (0.040, 0.046), (0.034, 0.053), (0.0345, 0.055), (0.028, 0.062), (0.0285, 0.064), (0.019, 0.072), (0.0195, 0.074), (0.004, 0.086)]
        turned(m, x, z, 0.012, rows, frost[(i + i // 3) % 3], 22)
        ball(m, x, 0.099, z, 0.0085, BERRY() if i % 2 == 0 else BLUEBERRY(), 12)
    return m


def sweets():
    """Small sweets for a glass case, 1.1 x 0.36 x 0.07: eclairs, fruit tartlets, macarons."""
    m = Model()
    choc, cream, crust = CHOCOLATE(), WHIPPED(), CRUST()
    m.slab(rounded(0.36, 0.32, 0.03, cx=-0.37), 0, 0.010, SLATE(), bevel=0.003)
    for i in range(10):
        x, z = -0.37 + (i % 5 - 2) * 0.066, (i // 5 - 0.5) * 0.148
        m.slab(rounded(0.042, 0.128, 0.0205, 6, x, z), 0.010, 0.040, crust, "z", 0.011)
        glaze = choc if i // 5 else material("Caramel", "#D79B4B", 0.25)
        m.slab(rounded(0.038, 0.120, 0.0185, 6, x, z), 0.036, 0.046, glaze, "z", 0.004)
        for k in () if LIGHT else (-0.036, -0.012, 0.012, 0.036):
            m.tube([(x - 0.013, 0.0465, z + k - 0.007), (x + 0.013, 0.0465, z + k + 0.007)], 0.0014, cream, 6, "x")
    m.slab(rounded(0.32, 0.32, 0.03, cx=0.0), 0, 0.010, PORCELAIN(), bevel=0.003)
    custard, r = material("Custard", "#F3D27C", 0.4), random.Random(8)
    for i in range(9):
        x, z = (i % 3 - 1) * 0.099, (i // 3 - 1) * 0.099
        turned(m, x, z, 0.010, [(0.030, 0), (0.040, 0.022), (0.0365, 0.022), (0.034, 0.016)], crust, 24)
        turned(m, x, z, 0.010, [(0.035, 0.014), (0.034, 0.021), (0.018, 0.0235)], custard, 20)
        fruit = (BERRY(), BLUEBERRY(), material("Kiwi", "#8DB255", 0.35))
        around = 4 if LIGHT else 6
        for k in range(around):
            a = math.radians(360 / around * k + i * 17)
            ball(m, x + 0.021 * math.cos(a), 0.039, z + 0.021 * math.sin(a), 0.0092, fruit[(k + i) % 3 if i % 2 else (i // 2) % 2], 10)
        ball(m, x, 0.042, z, 0.0098, fruit[i % 2], 10)
    m.slab(rounded(0.32, 0.32, 0.03, cx=0.37), 0, 0.012, OAK(), "z", 0.003)
    colours = ["#E3A0A5", "#A9C49A", "#EFD58C", "#B79CC4", "#8A5A3C"]
    for i in range(20 if LIGHT else 25):
        x, z, c = 0.37 + (i % 5 - 2) * 0.058, (i // 5 - 2) * 0.058, colours[i % 5]
        shell = material("Macaron " + c, c, 0.55)
        turned(m, x, z, 0.012, [(0.012, 0), (0.021, 0.003), (0.0225, 0.0095), (0.0215, 0.0105)], shell, 18)
        turned(m, x, z, 0.012, [(0.0195, 0.0100), (0.0200, 0.0135), (0.0195, 0.0160)], cream, 16)
        turned(m, x, z, 0.012, [(0.0215, 0.0155), (0.0225, 0.0165), (0.021, 0.0230), (0.012, 0.0262), (0.001, 0.0268)], shell, 18)
    return m


def jug(m, x, z, r, h, turn):
    """A steel jug for milk."""
    steel = CHROME()
    turned(m, x, z, 0, [(r * 0.94, 0), (r, 0.004), (r, h * 0.45), (r * 0.80, h * 0.82), (r * 0.86, h), (r * 0.82, h), (r * 0.76, h * 0.82), (r * 0.94, h * 0.45), (r * 0.90, h * 0.10)], steel, 32)
    turned(m, x, z, 0, [(r * 0.86, h * 0.55), (r * 0.84, h * 0.60)], WHIPPED(), 28)
    c, s = math.cos(turn), math.sin(turn)
    m.tube([(x + c * a, b, z + s * a) for a, b in bend_flat([(r * 0.82, h * 0.88), (r * 1.55, h * 0.86), (r * 1.62, h * 0.40), (r * 0.99, h * 0.24)])], 0.0045, steel, 10)
    m.tube([(x - c * r * 0.72, h * 0.88, z - s * r * 0.72), (x - c * r * 1.08, h * 1.02, z - s * r * 1.08)], [0.014, 0.004], steel, 10)


def bar_set():
    """Tools of a barista, 0.42 x 0.3 x 0.14: a mat with a tamper, a knock box, two milk jugs. The barista is at the front."""
    m = Model()
    dark, chrome, oak = RUBBER(), CHROME(), OAK()
    m.slab(rounded(0.15, 0.19, 0.012, cx=-0.130, cz=0.045), 0, 0.008, dark, bevel=0.002)
    turned(m, -0.130, 0.060, 0.008, [(0.029, 0), (0.029, 0.010), (0.010, 0.016), (0.009, 0.026)], chrome, 32)
    turned(m, -0.130, 0.060, 0.008, [(0.010, 0.026), (0.017, 0.042), (0.019, 0.064), (0.013, 0.080), (0.002, 0.083)], oak, 24)
    m.box(-0.205, -0.055, 0, 0.105, -0.150, -0.062, dark, bevel=0.008)
    m.box(-0.195, -0.065, 0.1035, 0.1062, -0.140, -0.072, material("Used coffee", "#2B1A12", 0.95), bevel=0)
    m.tube([(-0.200, 0.112, -0.106), (-0.060, 0.112, -0.106)], 0.010, chrome, 14, "x")
    jug(m, 0.030, -0.075, 0.045, 0.125, math.radians(35))
    jug(m, 0.128, 0.020, 0.038, 0.098, math.radians(20))
    # a folded cloth
    m.slab(rounded(0.105, 0.075, 0.008, cx=0.005, cz=0.085), 0, 0.008, material("Cloth", "#DAD4C6", 0.95), bevel=0.003)
    m.slab(rounded(0.105, 0.070, 0.008, cx=0.005, cz=0.083), 0.008, 0.015, material("Cloth", "#DAD4C6", 0.95), bevel=0.003)
    for x in (-0.028, -0.020):
        m.box(x - 0.0018, x + 0.0018, 0.0148, 0.0156, 0.049, 0.117, TERRACOTTA(), bevel=0)
    return m


def paper_cups(m, x, z, r, h, more, mat, y=0.0):
    """A stack of paper cups on their rims."""
    m.lathe(x, z, [(r * 1.04, y), (r * 1.06, y + 0.003), (r * 1.04, y + 0.006), (r, y + 0.007), (r * 0.72, y + h - 0.002), (r * 0.68, y + h)], mat, 32)
    for i in range(1, more + 1):
        up = y + i * 0.0125
        k = 1 - 0.28 * (0.0125 / h)
        m.lathe(x, z, [(r * k, up), (r * 1.05, up + 0.001), (r * 1.06, up + 0.0035), (r * 1.04, up + 0.006), (r * 0.99, up + 0.007)], mat, 32, cap=False)
    top = y + more * 0.0125
    m.lathe(x, z, [(r * 0.99, top + 0.006), (r * 0.72, top + h - 0.002), (r * 0.66, top + h), (r * 0.62, top + h - 0.004)], mat, 32)
    return top + h


def togo():
    """Paper cups, lids and syrups, 0.62 x 0.22 x 0.3."""
    m = Model()
    white = material("White paper", "#EFEAE0", 0.8)
    paper_cups(m, -0.250, -0.030, 0.045, 0.115, 11, KRAFT())
    paper_cups(m, -0.150, -0.045, 0.040, 0.095, 8, white)
    paper_cups(m, -0.205, 0.062, 0.033, 0.075, 6, SAGE())
    for i in range(9):
        y = i * 0.0105
        m.lathe(-0.105, 0.060, [(0.043, y), (0.0435, y + 0.004), (0.041, y + 0.006), (0.040, y + 0.0105)], RUBBER(), 28, cap=False)
    turned(m, -0.105, 0.060, 0.0945, [(0.0435, 0), (0.0435, 0.004), (0.040, 0.007), (0.039, 0.014), (0.034, 0.015), (0.033, 0.011)], RUBBER(), 28)
    syrup = ["#8F4517", "#D8A443", "#5B2F19", "#6C9468"]
    label, steel = material("Label", "#F1E7D2", 0.75), CHROME()
    for i, c in enumerate(syrup):
        x, z = 0.020 + i * 0.080, -0.030
        turned(m, x, z, 0, [(0.030, 0), (0.0335, 0.004), (0.0335, 0.150), (0.029, 0.176), (0.0135, 0.205), (0.0130, 0.226)], material("Syrup " + c, c, 0.12), 32)
        m.lathe(x, z, [(0.0339, 0.040), (0.0341, 0.042), (0.0341, 0.118), (0.0339, 0.120)], label, 32, cap=False)
        m.lathe(x, z, [(0.0342, 0.070), (0.0344, 0.071), (0.0344, 0.090), (0.0342, 0.091)], material("Band " + c, c, 0.7), 32, cap=False)
        turned(m, x, z, 0, [(0.0155, 0.222), (0.0155, 0.240), (0.006, 0.243), (0.0055, 0.268), (0.011, 0.270), (0.011, 0.280), (0.004, 0.283)], RUBBER(), 20)
        m.tube([(x, 0.274, z), (x, 0.275, z + 0.030), (x, 0.268, z + 0.046)], 0.0042, steel, 8, "z")
    return m


def guest_set():
    """Napkins, sugar and wooden sticks on a small tray, 0.3 x 0.16 x 0.15."""
    m = Model()
    oak, dark, chrome = OAK(), BLACK(), CHROME()
    m.slab(rounded(0.30, 0.16, 0.03), 0, 0.012, oak, "x", 0.003)
    m.box(-0.128, -0.022, 0.012, 0.016, -0.045, 0.045, dark, bevel=0)
    for z in (-0.034, 0.031):
        m.box(-0.128, -0.022, 0.014, 0.092, z, z + 0.003, dark, bevel=0.001)
    m.box(-0.123, -0.027, 0.016, 0.108, -0.028, 0.028, material("Napkins", "#F6F2E9", 0.95), bevel=0.002)
    turned(m, 0.032, 0, 0.012, [(0.028, 0), (0.030, 0.003), (0.030, 0.060)], material("Sugar", "#C99A5B", 0.9), 28)
    turned(m, 0.032, 0, 0.012, [(0.031, 0), (0.033, 0.003), (0.033, 0.082), (0.029, 0.090)], GLASS(), 28, cap=False)
    turned(m, 0.032, 0, 0.012, [(0.031, 0.088), (0.031, 0.102), (0.010, 0.108), (0.006, 0.120), (0.002, 0.121)], chrome, 28)
    turned(m, 0.108, 0, 0.012, [(0.024, 0), (0.029, 0.070), (0.0265, 0.070), (0.022, 0.006)], PORCELAIN(), 28)
    r = random.Random(2)
    for i in range(12):
        a, d = r.uniform(0, 6.28), r.uniform(0.004, 0.020)
        x, z = 0.108 + d * math.cos(a), d * math.sin(a)
        m.box(-0.0022, 0.0022, 0.0, 0.112, -0.0008, 0.0008, oak, "y", 0, turn=Matrix.Translation((x * 0.35 + 0.0702, 0.020, z * 0.35)) @ Matrix.Rotation(-(x - 0.108) * 7, 4, "Z") @ Matrix.Rotation(z * 7, 4, "X") @ Matrix.Rotation(a, 4, "Y"))
    return m


def dome():
    """Cookies under a glass dome on a stand, 0.26 x 0.26 x 0.3."""
    m = Model()
    turned(m, 0, 0, 0, [(0.070, 0), (0.068, 0.006), (0.020, 0.016), (0.016, 0.060), (0.030, 0.072), (0.126, 0.080), (0.130, 0.088), (0.122, 0.089)], OAK(), 48)
    cookie, chip, r = material("Cookie", "#C08A4E", 0.85), CHOCOLATE(), random.Random(4)
    places = [(0.054 * math.cos(math.radians(60 * k + 30 * f)), 0.054 * math.sin(math.radians(60 * k + 30 * f)), f) for f in range(3) for k in range(6 if f < 2 else 3)] + [(0, 0, 0), (0, 0, 1), (0, 0, 2)]
    for x, z, f in places:
        y = 0.089 + f * 0.0135
        turned(m, x, z, y, [(0.022, 0), (0.0295, 0.004), (0.028, 0.009), (0.016, 0.0125), (0.001, 0.013)], cookie, 18)
        for i in range(4):
            a, d = r.uniform(0, 6.28), r.uniform(0.006, 0.022)
            ball(m, x + d * math.cos(a), y + 0.0112, z + d * math.sin(a), 0.0036, chip, 8)
    glass = [(0.108, 0.089), (0.110, 0.092), (0.110, 0.180), (0.100, 0.215), (0.074, 0.240), (0.036, 0.252), (0.010, 0.254)]
    m.lathe(0, 0, glass, GLASS(), 48, cap=False)
    turned(m, 0, 0, 0.252, [(0.010, 0), (0.007, 0.008), (0.014, 0.020), (0.012, 0.030), (0.002, 0.034)], BRASS(), 24)
    return m


def coffee_bag(m, x, z, y, w, h, colour):
    paper = material("Bag " + colour, colour, 0.8)
    d = 0.062
    rows = []
    for t, k, q in ((0, 0.96, 1.0), (0.08, 1.0, 1.0), (0.55, 1.0, 0.96), (0.78, 0.99, 0.62), (0.90, 0.98, 0.14), (1.0, 0.98, 0.12)):
        rows.append([(a, y + h * t, b) for a, b in rounded(w * k, d * q, min(0.008, d * q * 0.45), 4, x, z)])
    m.ring(rows, paper, True, "y")
    m.box(x - w * 0.34, x + w * 0.34, y + h * 0.20, y + h * 0.52, z + d * 0.488, z + d * 0.512, material("Label", "#F1E7D2", 0.75), bevel=0)
    m.lathe(x, y + h * 0.36, [(w * 0.13, 0), (w * 0.13, 0.0012)], BEANS(), 20, axis="z", at=z + d * 0.512)
    m.box(x - w * 0.49, x + w * 0.49, y + h * 0.90, y + h * 0.93, z - 0.006, z + 0.006, BLACK(), bevel=0)


def shelf():
    """Two boards for a wall with cups, jars and bags of coffee, 1.5 x 0.2 x 0.52."""
    m = Model()
    oak, dark, porcelain = OAK(), BLACK(), PORCELAIN()
    for y in (0.0, 0.265):
        m.box(-0.75, 0.75, y, y + 0.026, -0.10, 0.10, oak, "x", 0.003)
    for x in (-0.60, 0.60):
        m.box(x - 0.012, x + 0.012, -0.012, 0.36, -0.100, -0.094, dark, "y", 0.001)
        for y in (-0.008, 0.257):
            m.box(x - 0.012, x + 0.012, y, y + 0.008, -0.098, 0.090, dark, "z", 0.001)
    y = 0.026
    for i in range(5):
        for k in range(2):
            cup(m, -0.665 + i * 0.105, -0.045 + k * 0.088, y, porcelain if (i + k) % 3 else SAGE(), 0.95, True, math.radians(20 + 40 * (i % 3)))
    for i in range(7):
        turned(m, -0.095, 0, y + i * 0.0075, [(0.030, 0), (0.062, 0.006), (0.064, 0.0085), (0.058, 0.0085)], porcelain, 32)
    cup(m, -0.095, 0, y + 0.0600, porcelain, 0.95, False, 0.6)
    for x, inside, high in ((0.060, BEANS(), 0.105), (0.190, material("Sugar", "#C99A5B", 0.9), 0.085), (0.320, material("Cocoa", "#6E432B", 0.95), 0.095)):
        turned(m, x, 0, y, [(0.043, 0), (0.046, 0.004), (0.046, high)], inside, 32)
        turned(m, x, 0, y, [(0.048, 0), (0.050, 0.004), (0.050, 0.135), (0.045, 0.145)], GLASS(), 32, cap=False)
        turned(m, x, 0, y, [(0.047, 0.143), (0.049, 0.147), (0.049, 0.166), (0.045, 0.170), (0.001, 0.170)], oak, 32)
    for i in range(3):
        cup(m, 0.470 + i * 0.100, 0.0, y, SAGE() if i % 2 else porcelain, 1.05, False, math.radians(35))
    y = 0.291
    for x, w, h, c in ((-0.655, 0.115, 0.205, "#B58B5E"), (-0.525, 0.115, 0.205, "#5E7358"), (-0.395, 0.115, 0.205, "#B9694A"), (-0.275, 0.095, 0.165, "#2C2A28"), (-0.170, 0.095, 0.165, "#B58B5E")):
        coffee_bag(m, x, 0, y, w, h, c)
    # a small plant that hangs down
    turned(m, 0.020, 0, y, [(0.040, 0), (0.050, 0.075), (0.045, 0.075), (0.042, 0.066)], TERRACOTTA(), 28)
    r = random.Random(12)
    for i in range(12 if LIGHT else 26):
        a = r.uniform(0, 6.28)
        reach, drop = r.uniform(0.05, 0.095), r.uniform(-0.03, 0.10)
        c, s = math.cos(a), math.sin(a) * 0.8
        leaf_blade(m, (0.020 + c * 0.020, y + 0.068, s * 0.020), (0.020 + c * reach, y + 0.075 + drop, s * reach), 0.017, LEAF() if i % 3 else material("Young leaf", "#7DA267", 0.55))
    for i in range(3):                                       # paper cups and a stack of plates
        paper_cups(m, 0.170 + i * 0.105, 0, 0.042, 0.105, 4 + 2 * (i % 2), (KRAFT(), material("White paper", "#EFEAE0", 0.8), SAGE())[i], y)
    for i in range(6 if LIGHT else 9):
        turned(m, 0.560, 0, y + i * 0.009, [(0.045, 0), (0.084, 0.008), (0.086, 0.0105), (0.078, 0.0105)], porcelain, 36)
    return m


def leaf_blade(m, a, b, w, mat):
    """A small leaf from a to b, thin, a little folded."""
    a, b = Vector(a), Vector(b)
    d = b - a
    side = d.cross(Vector((0, 1, 0)))
    side = (side if side.length > 1e-4 else Vector((1, 0, 0))).normalized()
    up = side.cross(d).normalized()
    rows = []
    for t, k in ((0, 0.12), (0.25, 0.75), (0.5, 1.0), (0.78, 0.68), (1.0, 0.04)):
        p, h = a + d * t + up * (0.18 * d.length * math.sin(math.pi * t)), w * k / 2
        rows.append([tuple(p - side * h + up * h * 0.5), tuple(p - up * 0.0006), tuple(p + side * h + up * h * 0.5), tuple(p + up * 0.0008)])
    m.ring(rows, mat, True)


def vase():
    """A small vase with dry twigs for a table, 0.14 x 0.14 x 0.27."""
    m = Model()
    turned(m, 0, 0, 0, [(0.024, 0), (0.030, 0.004), (0.038, 0.034), (0.032, 0.064), (0.014, 0.088), (0.013, 0.104), (0.017, 0.110), (0.013, 0.110), (0.010, 0.100)], TERRACOTTA(), 32)
    stem, r = material("Dry stem", "#9C8658", 0.9), random.Random(6)
    puff = [material("Dry flower", "#E9DCC0", 0.95), material("Sage twig", "#8E9F78", 0.8)]
    for i in range(7):
        a, reach, high = 6.28 * i / 7 + r.uniform(-0.2, 0.2), r.uniform(0.018, 0.052), r.uniform(0.19, 0.245)
        c, s = math.cos(a), math.sin(a)
        path = bend([(c * 0.003, 0.09, s * 0.003), (c * reach * 0.35, 0.15, s * reach * 0.35), (c * reach, high, s * reach)], 4)
        m.tube(path, 0.0011, stem, 6)
        if i % 2 == 0:
            x, y, z = path[-1]
            m.lathe(x, z, [(0.002, y - 0.012), (0.0085, y - 0.004), (0.0095, y + 0.008), (0.006, y + 0.020), (0.001, y + 0.027)], puff[0], 14)
        else:
            for k in range(3, len(path)):
                p = path[k]
                for q in (-1, 1):
                    leaf_blade(m, p, (p[0] - s * q * 0.019, p[1] + 0.012, p[2] + c * q * 0.019), 0.010, puff[1])
    return m


def plant():
    """A snake plant in a pot, 0.42 x 0.42 x 0.95."""
    m = Model()
    turned(m, 0, 0, 0, [(0.120, 0), (0.128, 0.006), (0.165, 0.270), (0.170, 0.285), (0.158, 0.285), (0.152, 0.255)], material("Pot", "#E9E2D4", 0.6), 48)
    turned(m, 0, 0, 0, [(0.154, 0.250), (0.150, 0.258), (0.001, 0.262)], material("Soil", "#3A2A20", 1.0), 32)
    r = random.Random(9)
    green, edge = [material("Snake leaf", "#4A7350", 0.5), material("Snake leaf light", "#6B9163", 0.5)], material("Snake edge", "#C9C584", 0.5)
    for i in range(17):
        ring = i % 3
        a = i * 2.399
        base, lean = 0.022 + 0.030 * ring, r.uniform(0.015, 0.05) + 0.035 * ring
        high = r.uniform(0.50, 0.68) - 0.075 * ring
        wide, spin = r.uniform(0.046, 0.060), a + r.uniform(-0.6, 0.6)
        n = 5 if LIGHT else 9
        c, s = math.cos(a), math.sin(a)
        for scale, thick, mat in ((1.0, 0.0022, edge), (0.76, 0.0040, green[i % 2])):
            rows = []
            for k in range(n + 1):
                t = k / n
                w = wide * scale / 2 * (0.62 + 0.75 * t - 1.33 * t ** 3.2) + 0.0008
                w = max(w, 0.0008)
                turn = spin + 0.5 * t
                px, pz, py = c * (base + lean * t * t), s * (base + lean * t * t), 0.250 + (high - (0.012 if scale < 1 else 0)) * t
                ux, uz = -math.sin(turn), math.cos(turn)
                fold = w * 0.35
                rows.append([(px + ux * w + uz * fold, py, pz + uz * w - ux * fold), (px + uz * thick, py, pz - ux * thick),
                             (px - ux * w + uz * fold, py, pz - uz * w - ux * fold), (px - uz * thick, py, pz + ux * thick)])
            m.ring(rows, mat, True)
    return m


def plate(m, pts, z0, z1, mat):
    """A flat shape that looks to the front: its outline is (x, y)."""
    m.ring([[(x, y, z) for x, y in pts] for z in (z0, z1)], mat, True, "x")


def oval(cx, cy, rx, ry, turn=0.0, a0=0, a1=360, n=40):
    n = n // 2 if LIGHT else n
    full = a1 - a0 >= 360
    c, s = math.cos(math.radians(turn)), math.sin(math.radians(turn))
    out = []
    for i in range(n if full else n + 1):
        a = math.radians(a0 + (a1 - a0) * i / n)
        x, y = rx * math.cos(a), ry * math.sin(a)
        out.append((cx + x * c - y * s, cy + x * s + y * c))
    return out


def pictures():
    """Two calm pictures in oak frames for a wall, 1.1 x 0.03 x 0.7: a cup and a coffee bean."""
    m = Model()
    oak, paper = material("Dark frame", "#3A2C22", 0.6), material("Picture paper", "#F2EADA", 0.9)
    terracotta, sage, brown = material("Paint terracotta", "#C27A58", 0.9), material("Paint sage", "#93A488", 0.9), material("Paint brown", "#5A3826", 0.9)
    for cx in (-0.29, 0.29):
        m.box(cx - 0.235, cx + 0.235, 0.02, 0.68, -0.012, 0.004, paper, bevel=0)
        for y in (0, 0.68):
            m.box(cx - 0.255, cx + 0.255, y, y + 0.02, -0.014, 0.014, oak, "x", 0.002)
        for x in (cx - 0.255, cx + 0.235):
            m.box(x, x + 0.02, 0.02, 0.68, -0.014, 0.014, oak, "y", 0.002)
    z = 0.004
    plate(m, oval(-0.29, 0.40, 0.165, 0.165), z, z + 0.0008, terracotta)
    plate(m, oval(-0.29, 0.205, 0.150, 0.022), z + 0.0008, z + 0.0016, brown)
    plate(m, oval(-0.29, 0.345, 0.100, 0.125, 0, 180, 360), z + 0.0016, z + 0.0024, material("Paint cream", "#FBF5E8", 0.9))
    plate(m, oval(-0.29, 0.345, 0.100, 0.018), z + 0.0024, z + 0.0032, brown)
    m.tube(bend([(-0.196, 0.325, z + 0.003), (-0.145, 0.325, z + 0.003), (-0.150, 0.265, z + 0.003), (-0.212, 0.258, z + 0.003)]), 0.0075, material("Paint cream", "#FBF5E8", 0.9), 8)
    for k in (-0.045, 0.0, 0.045):
        m.tube(bend([(-0.29 + k, 0.385, z + 0.002), (-0.278 + k, 0.420, z + 0.002), (-0.302 + k, 0.460, z + 0.002), (-0.29 + k, 0.500, z + 0.002)]), 0.0035, material("Paint cream", "#FBF5E8", 0.9), 8)
    plate(m, oval(0.29, 0.17, 0.200, 0.110, 0, 0, 180), z, z + 0.0008, sage)
    plate(m, oval(0.35, 0.53, 0.070, 0.070), z, z + 0.0008, material("Paint sand", "#E0B777", 0.9))
    plate(m, oval(0.285, 0.375, 0.115, 0.165, -28), z + 0.0008, z + 0.0018, brown)
    m.tube(bend([(0.215, 0.232, z + 0.002), (0.262, 0.320, z + 0.002), (0.296, 0.372, z + 0.002), (0.310, 0.440, z + 0.002), (0.357, 0.515, z + 0.002)]), 0.0065, paper, 8)
    return m


def sacks():
    """Two jute sacks of coffee, 0.85 x 0.45 x 0.62; one is open."""
    m = Model()
    jute, r = material("Jute", rough=0.95, image=lambda: jute_image()), random.Random(7)
    for x0, w, d, high, is_open in ((-0.205, 0.40, 0.36, 0.52, True), (0.215, 0.38, 0.34, 0.50, False)):
        n = 20 if LIGHT else 44
        phase = [r.uniform(0, 6.28) for _ in range(4)]
        profile = [(0, 0.90), (0.03, 0.98), (0.25, 1.05), (0.55, 1.02), (0.80, 0.93), (0.92, 0.86), (1.0, 0.86)] if is_open else [(0, 0.90), (0.03, 0.98), (0.25, 1.06), (0.55, 1.03), (0.78, 0.86), (0.90, 0.48), (0.96, 0.24), (1.02, 0.30), (1.10, 0.44)]
        rows = []
        for t, k in profile:
            row = []
            for i in range(n):
                a = 2 * math.pi * i / n
                c, s = math.cos(a), math.sin(a)
                e = 1 / (abs(c) ** 3.2 + abs(s) ** 3.2) ** (1 / 3.2)
                wave = 1 + 0.018 * math.sin(3 * a + phase[0] + 4 * t) + 0.014 * math.sin(5 * a + phase[1] - 6 * t) + (0.05 * math.sin(9 * a + phase[2]) if t > 0.75 and not is_open else 0)
                row.append((x0 + c * e * w / 2 * k * wave, high * t + 0.004 * math.sin(4 * a + phase[3]) * (t > 0.5), s * e * d / 2 * k * wave))
            rows.append(row)
        if is_open:                                           # a rolled edge, and beans inside
            m.ring(rows, jute, False)
            m.tube(rows[-1] + [rows[-1][0]], 0.016, jute, 10, "x")
            m.slab([(x0 + (p[0] - x0) * 0.97, p[2] * 0.97) for p in rows[-2]], high * 0.90, high * 0.945, BEANS(), bevel=0.008)
            for i in range(60 if LIGHT else 150):
                a, q = r.uniform(0, 6.28), math.sqrt(r.uniform(0, 1))
                ball(m, x0 + math.cos(a) * q * w * 0.38, high * 0.945 + 0.012 * (1 - q), math.sin(a) * q * d * 0.38, r.uniform(0.0065, 0.0085), BEANS() if i % 3 else CHOCOLATE(), 8, 0.65)
        else:
            m.ring(rows, jute, True)
            m.tube([(x0 + math.cos(6.283 * i / 20) * w * 0.128, high * 0.955, math.sin(6.283 * i / 20) * d * 0.128) for i in range(21)], 0.009, KRAFT(), 8, "x")
        m.lathe(x0, high * 0.50, [(0.066, 0), (0.066, 0.002)], material("Sack print", "#6A4A33", 0.95), 28, axis="z", at=d * 0.5 * 1.055)
    return m


def goods():
    """Supplies for one board of a stock shelf, 1.1 x 0.36 x 0.33: boxes, bags of coffee, cartons of milk."""
    m = Model()
    card, tape = material("Cardboard", "#B8905F", 0.9), material("Tape", "#D9C49A", 0.5)
    for x0, x1, y0, y1, z0, z1 in ((-0.55, -0.20, 0, 0.21, -0.16, 0.15), (-0.51, -0.27, 0.21, 0.325, -0.12, 0.10), (0.36, 0.55, 0, 0.15, -0.15, 0.14)):
        m.box(x0, x1, y0, y1, z0, z1, card, bevel=0.003)
        c = (z0 + z1) / 2
        m.box(x0 + 0.002, x1 - 0.002, y1, y1 + 0.0008, c - 0.022, c + 0.022, tape, bevel=0)
        m.box(x0 + 0.03, x0 + 0.03 + (x1 - x0) * 0.4, y0 + (y1 - y0) * 0.35, y0 + (y1 - y0) * 0.72, z1, z1 + 0.0008, material("Label", "#F1E7D2", 0.75), bevel=0)
    for i, c in enumerate(("#5E7358", "#B9694A", "#2C2A28")):
        coffee_bag(m, -0.115 + i * 0.128, 0.075, 0, 0.115, 0.225, c)
    for i in range(2):
        coffee_bag(m, -0.090 + i * 0.165, -0.085, 0, 0.150, 0.265, "#E6DCC6")
    white, band = material("Milk carton", "#F4F2EC", 0.5), SAGE()
    for i in range(4):
        x, z = 0.402 + (i % 2) * 0.092, (i // 2 - 0.5) * 0.115
        w = 0.036
        m.box(x - w, x + w, 0.151, 0.271, z - w, z + w, white, bevel=0.002)
        m.box(x - w - 0.0005, x + w + 0.0005, 0.180, 0.225, z - w - 0.0005, z + w + 0.0005, band, bevel=0)
        m.ring([[(x - w, 0.270, z - w), (x + w, 0.270, z - w), (x + w, 0.270, z + w), (x - w, 0.270, z + w)],
                [(x - w, 0.302, z - 0.002), (x + w, 0.302, z - 0.002), (x + w, 0.302, z + 0.002), (x - w, 0.302, z + 0.002)]], white, True, "x")
        m.box(x - w, x + w, 0.300, 0.314, z - 0.002, z + 0.002, white, bevel=0)
    return m


def jute_image():
    n = 256 if LIGHT else 512
    y, x = np.mgrid[0:n, 0:n] / n
    weave = 0.5 + 0.25 * np.sin(2 * np.pi * 64 * x) * np.sign(np.sin(2 * np.pi * 32 * y)) + 0.25 * np.sin(2 * np.pi * 64 * y)
    k = 0.55 * weave + 0.45 * noise(n, n, 1, 1, 1.2, 31)
    return picture("jute", mix("#CDB283", "#8F7448", np.clip(k, 0, 1)))


# ------------------------------------------------------------------ the menu

# Prices in hryvnias. Drinks: a menu of a place in Kamianets-Podilskyi (2026) and the average of the region; desserts are an estimate.
MENU_LEFT = [("КАВА", None), ("Еспресо", 40), ("Американо", 40), ("Капучино", 60), ("Лате", 65), ("Флет-вайт", 75)]
MENU_RIGHT = [("ЧАЙ І КАКАО", None), ("Какао", 60), ("Чай", 50), ("ДЕСЕРТИ", None), ("Круасан", 60), ("Еклер", 55), ("Чізкейк", 95), ("Торт, шматочок", 90)]
MENU_FONTS = ("C:/Windows/Fonts/segoeprb.ttf", "C:/Windows/Fonts/segoepr.ttf")


def chalk_image(w=1.74, h=0.84):
    """Draws the menu with chalk on a dark board: the words are rendered in a scene of their own."""
    wide = 1280 if LIGHT else 2048
    scene = bpy.data.scenes.new("Menu")
    font = next((bpy.data.fonts.load(f) for f in MENU_FONTS if os.path.exists(f)), None) or bpy.data.fonts.load(os.path.join(bpy.utils.system_resource("DATAFILES"), "fonts", "Inter.woff2"))

    def ink(colour):
        mat = bpy.data.materials.new("Ink")
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        nodes.clear()
        e, o = nodes.new("ShaderNodeEmission"), nodes.new("ShaderNodeOutputMaterial")
        e.inputs["Color"].default_value = srgb(colour)
        mat.node_tree.links.new(e.outputs[0], o.inputs[0])
        return mat
    chalk, warm = ink("#F4F0E6"), ink("#F0B66E")

    def write(text, x, y, size, align, mat):
        curve = bpy.data.curves.new("Words", "FONT")
        curve.body, curve.size, curve.align_x, curve.font = text, size, align, font
        curve.materials.append(mat)
        ob = bpy.data.objects.new("Words", curve)
        ob.location = (x, y, 0)
        scene.collection.objects.link(ob)
        return ob

    def line(pts, r, mat):
        curve = bpy.data.curves.new("Line", "CURVE")
        curve.dimensions, curve.bevel_depth = "3D", r
        s = curve.splines.new("POLY")
        s.points.add(len(pts) - 1)
        for p, q in zip(s.points, pts):
            p.co = (q[0], q[1], 0, 1)
        curve.materials.append(mat)
        scene.collection.objects.link(bpy.data.objects.new("Line", curve))

    write("МЕНЮ", 0, 0.310, 0.110, "CENTER", warm)
    for s in (-1, 1):
        line([(s * (0.25 + 0.50 * i / 20), 0.346 + 0.004 * math.sin(i * 0.9)) for i in range(21)], 0.0024, chalk)
        line([(s * 0.232 + 0.010 * math.cos(6.283 * i / 16), 0.346 + 0.010 * math.sin(6.283 * i / 16)) for i in range(17)], 0.0024, warm)
    pitch, size = 0.0805, 0.071
    for rows, x0, x1 in ((MENU_LEFT, -0.80, -0.075), (MENU_RIGHT, 0.075, 0.80)):
        for i, (name, price) in enumerate(rows):
            y = 0.203 - i * pitch
            if price is None:
                write(name, x0, y, size * 0.92, "LEFT", warm)
                continue
            write(name, x0, y, size, "LEFT", chalk)
            write("%d грн" % price, x1, y, size, "RIGHT", chalk)
            a, b = x0 + len(name) * size * 0.50 + 0.02, x1 - 0.225
            for k in range(int(max(0, b - a) / 0.024)):
                line([(b - k * 0.024, y + 0.006), (b - k * 0.024 + 0.0035, y + 0.006)], 0.0026, chalk)
    # a cup with steam under the coffee
    cx, cy = -0.44, -0.368
    line([(cx - 0.050 + 0.100 * i / 12, cy + 0.052 - 0.044 * math.sin(math.pi * i / 12) ** 0.6) for i in range(13)] + [(cx - 0.050, cy + 0.052)], 0.0024, warm)
    line([(cx + 0.047 + 0.020 * math.sin(math.pi * i / 10), cy + 0.046 - 0.028 * i / 10) for i in range(11)], 0.0024, warm)
    line([(cx - 0.075, cy), (cx + 0.075, cy)], 0.0024, warm)
    line([(0, 0.215), (0, -0.375)], 0.0016, chalk)

    cam = bpy.data.objects.new("Menu camera", bpy.data.cameras.new("Menu camera"))
    cam.data.type, cam.data.ortho_scale = "ORTHO", w
    cam.location = (0, 0, 2)
    scene.collection.objects.link(cam)
    scene.camera = cam
    world = bpy.data.worlds.new("Black")
    world.use_nodes = True
    next(n for n in world.node_tree.nodes if n.type == "BACKGROUND").inputs["Color"].default_value = (0, 0, 0, 1)
    scene.world = world
    for engine in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES"):
        try:
            scene.render.engine = engine
            break
        except TypeError:
            continue
    scene.view_settings.view_transform = "Standard"
    scene.render.resolution_x, scene.render.resolution_y = wide, round(wide * h / w)
    scene.render.image_settings.file_format = "PNG"
    path = os.path.join(bpy.app.tempdir, "menu.png")
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True, scene=scene.name)
    img = bpy.data.images.load(path)
    iw, ih = img.size
    px = np.empty(iw * ih * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    ink_rgb = px.reshape(ih, iw, 4)[..., :3]
    grain = np.random.default_rng(3).random((ih, iw))
    k = np.clip(ink_rgb.max(axis=2), 0, 1) * np.clip(0.84 + 0.22 * grain, 0, 1)
    dust = noise(ih, iw, 1.0, 1.0, 1.7, 41)
    board = mix("#232A28", "#3A4240", np.clip(dust * 0.9 - 0.1, 0, 1))
    tint = ink_rgb / np.maximum(ink_rgb.max(axis=2, keepdims=True), 1e-3)
    out = board * (1 - k[..., None]) + tint * 0.96 * k[..., None]
    bpy.data.scenes.remove(scene)
    bpy.data.images.remove(img)
    return picture("menu", out)


def menu():
    """A menu board for a wall, 1.8 x 0.05 x 0.9, with the drinks and desserts in Ukrainian and prices in hryvnias."""
    m = Model()
    oak = OAK()
    m.box(-0.87, 0.87, 0.03, 0.87, -0.022, 0.006, material("Chalk board", "#262C2B", 0.85), bevel=0)
    m.add([(-0.87, 0.03, 0.008), (0.87, 0.03, 0.008), (0.87, 0.87, 0.008), (-0.87, 0.87, 0.008)], [(0, 1, 2, 3)], material("Menu", rough=0.85, image=chalk_image))
    m.uv[-4:] = [(0, 0), (1, 0), (1, 1), (0, 1)]
    for y in (0, 0.86):
        m.box(-0.9, 0.9, y, y + 0.04, -0.025, 0.025, oak, "x", 0.003)
    for x in (-0.9, 0.86):
        m.box(x, x + 0.04, 0.04, 0.86, -0.025, 0.025, oak, "y", 0.003)
    return m


MODELS = {"counter": counter, "till": till, "machine": machine, "grinder": grinder, "display": display, "stock": stock, "worktop": worktop,
          "table-two": table_two, "table-four": table_four, "chair": chair, "menu": menu, "oven": oven, "cleaning": cleaning, "shifts": shifts, "lamp": lamp,
          "cakes": cakes, "pastries": pastries, "sweets": sweets, "bar-set": bar_set, "togo": togo, "guest-set": guest_set, "dome": dome,
          "shelf": shelf, "vase": vase, "plant": plant, "pictures": pictures, "sacks": sacks, "goods": goods}


# ------------------------------------------------------------------ files and pictures

def make(name, folder, light):
    global LIGHT
    LIGHT = light
    bpy.ops.wm.read_factory_settings(use_empty=True)
    rng.seed(3)
    ob = MODELS[name]().build(name)
    ob.select_set(True)
    path = os.path.join(folder, name + ("-light" if light else "") + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_image_format="JPEG",
                              export_image_quality=75 if light else 85, export_animations=False, export_apply=True)
    tris = sum(len(p.vertices) - 2 for p in ob.data.polygons)
    x, y, z = zip(*[(v.co.x, v.co.z, -v.co.y) for v in ob.data.vertices])
    print("MODEL %-11s %-5s %6d triangles %5d KB  size %.3f x %.3f x %.3f  low y %.3f  middle %.3f %.3f" % (
        name, "light" if light else "full", tris, os.path.getsize(path) // 1024, max(x) - min(x), max(z) - min(z), max(y) - min(y), min(y), (max(x) + min(x)) / 2, (max(z) + min(z)) / 2))
    return ob


def shoot(ob, path, size=1000):
    """A calm picture from the front, a little from the side and from above."""
    scene = bpy.context.scene
    lo = Vector([min(v.co[i] for v in ob.data.vertices) for i in range(3)])
    hi = Vector([max(v.co[i] for v in ob.data.vertices) for i in range(3)])
    middle, reach = (lo + hi) / 2, (hi - lo).length / 2
    world = bpy.data.worlds.new("Studio")
    world.use_nodes = True
    next(n for n in world.node_tree.nodes if n.type == "BACKGROUND").inputs["Color"].default_value = (0.52, 0.505, 0.48, 1)
    scene.world = world
    for turn, height, power, wide in ((-40, 1.6, 17, 1.6), (55, 1.0, 6, 2.2), (170, 1.8, 8, 1.2)):
        lamp_data = bpy.data.lights.new("Soft", "AREA")
        lamp_data.energy, lamp_data.size = power * reach * reach * 3.2, wide * reach
        light = bpy.data.objects.new("Soft", lamp_data)
        a = math.radians(turn)
        light.location = middle + Vector((math.sin(a) * reach * 3, -math.cos(a) * reach * 3, height * reach * 1.6))
        light.rotation_euler = (middle - light.location).to_track_quat("-Z", "Y").to_euler()
        scene.collection.objects.link(light)
    camera = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    camera.data.lens = 70
    way = Vector((0.55, -1.0, 0.42)).normalized()
    camera.location = middle + way * reach / math.sin(math.atan(18 / 70)) * 1.06
    camera.rotation_euler = (middle - camera.location).to_track_quat("-Z", "Y").to_euler()
    scene.collection.objects.link(camera)
    scene.camera = camera
    if lo.z < 0.001 and ob.name not in ("menu", "shifts", "lamp", "shelf", "pictures"):
        me = bpy.data.meshes.new("Floor")
        r = reach * 40
        me.from_pydata([(-r, -r, 0), (r, -r, 0), (r, r, 0), (-r, r, 0)], [], [(0, 1, 2, 3)])
        me.materials.append(material("Studio floor", "#DDD8CE", 0.9))
        scene.collection.objects.link(bpy.data.objects.new("Floor", me))
    for engine in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES"):
        try:
            scene.render.engine = engine
            break
        except TypeError:
            continue
    scene.render.resolution_x = scene.render.resolution_y = size
    scene.render.image_settings.file_format = "JPEG"
    scene.render.image_settings.quality = 90
    scene.view_settings.view_transform = "Standard"
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


arguments = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
if not arguments:
    raise SystemExit("Give the folder for the models: -- <folder> [id id ...]")
out = os.path.abspath(arguments[0])
os.makedirs(out, exist_ok=True)
for wanted in arguments[1:] or MODELS:
    make(wanted, out, True)
    shoot(make(wanted, out, False), os.path.join(out, wanted + ".jpg"))
