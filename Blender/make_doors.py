"""Builds the room doors of VRoom, each in its own style, and writes a GLB of every one.

Run it without a window:  blender --background --factory-startup --python Blender/make_doors.py [-- id id ...]
It writes Assets/StreamingAssets/Doors/<id>.glb (without ids: all of them). The pictures of the catalogue are taken in Unity, with
the paint the apartment shows the doors with: VRoom > Door Pictures (Assets/VRoom/Editor/DoorPictures.cs).

A door is three objects, and VRoom finds them by name (DoorModels.cs):
  Door_Leaf    the leaf. The hinge is at x = 0, the leaf runs along +X, is 0.87 m long and 2.07 m high, 0.04 m thick round y = 0;
  Door_Handle  the handles of both faces, in the same axes. It keeps its size and its distance to the free edge;
  Door_Frame   the box in the wall and the casings, for an opening of 0.90 x 2.10 m in a wall of 0.15 m.
VRoom stretches only the middle of the leaf and of the frame to fit another opening, so whatever lies within EDGE of a side
(stiles, mouldings) keeps its shape.
"""
import math
import os
import random
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

PROJECT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(PROJECT, "Assets", "StreamingAssets", "Doors")

L, H, T = 0.87, 2.07, 0.02          # the leaf: length, height, half of the thickness
GAP = 0.015                         # between the leaf and the side of the opening
X0, X1, TOP = -GAP, L + GAP, 2.10   # the opening
WALL = 0.075                        # half of the thickness of the wall
LOCK = L - 0.06                     # the middle of the handle
GRIP = 1.0                          # its height

rng = random.Random(7)


# ------------------------------------------------------------------ materials

def srgb(hexa):
    c = [int(hexa[i:i + 2], 16) / 255 for i in (1, 3, 5)]
    return tuple(v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4 for v in c) + (1.0,)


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


def wood_image(name, light, dark, pore, rings=9, contrast=0.55, knots=0.10, seed=1, size=1024):
    """A board with the grain along the height of the picture: year rings, fine fibres and pores."""
    h = w = size
    u = np.linspace(0, 1, w, endpoint=False)[None, :]
    bend = noise(h, w, 1.0, 0.45, 2.3, seed)
    ring = 0.5 + 0.5 * np.sin(2 * np.pi * (rings * u + (rings * 0.55 + knots * 10) * bend))
    ring = ring ** 1.6
    fibre = noise(h, w, 0.9, 0.022, 1.05, seed + 1)
    fibre = np.clip((fibre - 0.5) * 2.6 + 0.5, 0, 1)
    tone = noise(h, w, 1.0, 0.6, 2.0, seed + 2)
    pores = noise(h, w, 1.0, 0.03, 0.55, seed + 3)
    pores = np.clip((pores - 0.62) * 7, 0, 1)
    k = np.clip(contrast * (0.45 * ring + 0.35 * fibre + 0.35 * tone) + 0.05, 0, 1)[..., None]
    a, b, c = (np.array([int(x[i:i + 2], 16) / 255 for i in (1, 3, 5)]) for x in (light, dark, pore))
    rgb = a * (1 - k) + b * k
    rgb = rgb * (1 - 0.45 * pores[..., None]) + c * 0.45 * pores[..., None]
    img = bpy.data.images.new(name, w, h, alpha=False)
    px = np.ones((h, w, 4), dtype=np.float32)
    px[..., :3] = rgb
    img.pixels.foreach_set(px.ravel())
    img.pack()
    return img


def material(name, color="#ffffff", rough=0.5, metal=0.0, alpha=1.0, image=None, clear=0.0):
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
    if image is not None:
        t = nodes.new("ShaderNodeTexImage")
        t.image = image
        m.node_tree.links.new(t.outputs["Color"], p.inputs["Base Color"])
    return m


def brass(name="Brass", rough=0.28):
    return material(name, "#D8B062", rough, 0.55)   # not a full metal: VRoom has little to mirror, so a full one looks dark


def black_metal(name="Black metal"):
    return material(name, "#1B1B1D", 0.45, 0.6)


# ------------------------------------------------------------------ geometry

class Part:
    """One object: points and faces with a material and a wood mapping of their own (the grain along x, y or z)."""

    def __init__(self, name):
        self.name, self.v, self.f, self.m, self.uv, self.mats = name, [], [], [], [], []

    def add(self, pts, faces, mat, grain="z", both=False):
        g = "xyz".index(grain)
        for side in ((1, -1) if both else (1,)):
            base = len(self.v)
            q = [Vector((p[0], p[1] * side, p[2])) for p in pts]
            self.v += q
            if mat not in self.mats:
                self.mats.append(mat)
            ou, ov = rng.random(), rng.random()
            for f in faces:
                idx = list(f) if side == 1 else list(f)[::-1]
                n = Vector((0, 0, 0))
                for i in range(len(idx)):
                    a, b = q[idx[i]], q[idx[(i + 1) % len(idx)]]
                    n += Vector(((a.y - b.y) * (a.z + b.z), (a.z - b.z) * (a.x + b.x), (a.x - b.x) * (a.y + b.y)))
                k = max(range(3), key=lambda i: abs(n[i]))
                if k == g:
                    u, w = [i for i in range(3) if i != g]          # the end of a board
                else:
                    w = g
                    u = next(i for i in range(3) if i != g and i != k)
                self.f.append([base + i for i in idx])
                self.m.append(self.mats.index(mat))
                self.uv += [(q[i][u] / 0.42 + ou, q[i][w] / 1.25 + ov) for i in idx]

    def box(self, x0, x1, y0, y1, z0, z1, mat, grain=None, bevel=0.0012, both=False, turn=None):
        """A box with softened edges. turn = (angle round y, centre x, centre z): turned in the plane of the leaf."""
        if grain is None:
            grain = "z" if z1 - z0 >= x1 - x0 else "x"
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        for v in bm.verts:
            v.co = Vector(((x0 + x1) / 2 + v.co.x * (x1 - x0), (y0 + y1) / 2 + v.co.y * (y1 - y0), (z0 + z1) / 2 + v.co.z * (z1 - z0)))
        if bevel > 0:
            bmesh.ops.bevel(bm, geom=list(bm.edges), offset=min(bevel, (y1 - y0) * 0.4, (x1 - x0) * 0.4, (z1 - z0) * 0.4), segments=2, affect="EDGES", profile=0.5)
        bm.verts.index_update()
        pts = [v.co.copy() for v in bm.verts]
        faces = [[v.index for v in f.verts] for f in bm.faces]
        bm.free()
        if turn is None:
            self.add(pts, faces, mat, grain, both)
            return
        angle, cx, cz = turn
        base = len(self.uv)
        self.add(pts, faces, mat, grain, both)                      # the grain is laid before the turn, so it turns with the board
        c, s = math.cos(angle), math.sin(angle)
        for v in self.v[-len(pts) * (2 if both else 1):]:
            x, z = v.x - cx, v.z - cz
            v.x, v.z = cx + x * c - z * s, cz + x * s + z * c
        assert base < len(self.uv)

    def sweep(self, poly, profile, mat, cap=None, grain="z", both=True, cap_grain="z"):
        """A moulding round a polygon (x, z), counter-clockwise: the profile is (inwards, off the middle of the leaf)."""
        n = len(poly)
        rings = []
        for d, h in profile:
            for i in range(n):
                p, a, b = Vector(poly[i]), Vector(poly[i - 1]), Vector(poly[(i + 1) % n])
                e1, e2 = (p - a).normalized(), (b - p).normalized()
                n1, n2 = Vector((-e1.y, e1.x)), Vector((-e2.y, e2.x))
                q = p + (n1 + n2) * (d / max(0.2, 1 + n1.dot(n2)))
                rings.append((q.x, -h, q.y))
        faces = []
        for k in range(len(profile) - 1):
            for i in range(n):
                j = (i + 1) % n
                faces.append([k * n + i, k * n + j, (k + 1) * n + j, (k + 1) * n + i])
        self.add(rings, faces, mat, grain, both)
        if cap is not None:
            self.add(rings[-n:], [list(range(n))], cap, cap_grain, both)

    def tube(self, pts, r, mat, n=14, both=False, flat=1.0):
        """A round bar along points (x, off the leaf, z); flat < 1 presses it."""
        pts = [Vector((p[0], -p[1], p[2])) for p in pts]
        v, faces = [], []
        side = None
        for i, p in enumerate(pts):
            d = ((pts[min(i + 1, len(pts) - 1)] - p).normalized() + (p - pts[max(i - 1, 0)]).normalized()).normalized()
            if side is None:
                side = d.cross(Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))).normalized()
            side = (side - d * side.dot(d)).normalized()
            up = d.cross(side)
            for k in range(n):
                a = 2 * math.pi * k / n
                v.append(p + side * (math.cos(a) * r) + up * (math.sin(a) * r * flat))
        for i in range(len(pts) - 1):
            for k in range(n):
                j = (k + 1) % n
                faces.append([i * n + k, i * n + j, (i + 1) * n + j, (i + 1) * n + k])
        faces.append(list(range(n))[::-1])
        faces.append([(len(pts) - 1) * n + k for k in range(n)])
        self.add(v, faces, mat, "x", both)

    def lathe(self, x, z, profile, mat, n=28, both=True):
        """A round thing on the face: the profile is (radius, off the middle of the leaf)."""
        v = []
        for r, h in profile:
            v += [(x + math.cos(2 * math.pi * k / n) * r, -h, z + math.sin(2 * math.pi * k / n) * r) for k in range(n)]
        faces = []
        for i in range(len(profile) - 1):
            for k in range(n):
                j = (k + 1) % n
                faces.append([i * n + k, i * n + j, (i + 1) * n + j, (i + 1) * n + k])
        faces.append([(len(profile) - 1) * n + k for k in range(n)])
        self.add(v, faces, mat, "x", both)

    def build(self, sharp=32):
        me = bpy.data.meshes.new(self.name)
        me.from_pydata([tuple(p) for p in self.v], [], self.f)
        for m in self.mats:
            me.materials.append(m)
        me.polygons.foreach_set("material_index", self.m)
        layer = me.uv_layers.new(name="UVMap")
        layer.uv.foreach_set("vector", [c for p in self.uv for c in p])
        me.polygons.foreach_set("use_smooth", [True] * len(self.f))
        me.validate()
        me.set_sharp_from_angle(angle=math.radians(sharp))
        ob = bpy.data.objects.new(self.name, me)
        bpy.context.scene.collection.objects.link(ob)
        return ob


def rect(x0, x1, z0, z1):
    return [(x0, z0), (x1, z0), (x1, z1), (x0, z1)]


def arched(x0, x1, z0, spring, rise, n=24):
    """A cell with an arched top: from the bottom corners up to `spring`, then an arc that rises by `rise`."""
    half = (x1 - x0) / 2
    r = (half * half + rise * rise) / (2 * rise)
    cx, cz = (x0 + x1) / 2, spring + rise - r
    a = math.asin(min(1.0, half / r))
    if rise > half:
        a = math.pi - a
    arc = [(cx + r * math.sin(a - 2 * a * i / n), cz + r * math.cos(a - 2 * a * i / n)) for i in range(n + 1)]
    return [(x0, z0), (x1, z0)] + arc


def over_arch(part, poly, z1, mat):
    """The face of the leaf between an arch and the straight line above it."""
    arc = poly[2:]
    pts = [(x, -T, z) for x, z in arc] + [(x, -T, z1) for x, z in arc]
    n = len(arc)
    part.add(pts, [[i, n + i, n + i + 1, i + 1] for i in range(n - 1)], mat, "x", True)


def frame(mat, casing, liner=None, top_casing=None):
    """The box in the wall and the casing on both faces of it: the profile is (outwards from the opening, off the wall)."""
    part = Part("Door_Frame")
    liner = liner or mat
    y = WALL + 0.001
    part.box(X0, -0.0015, -y, y, 0, TOP, liner, "z", 0.0008)
    part.box(L + 0.0015, X1, -y, y, 0, TOP, liner, "z", 0.0008)
    part.box(X0, X1, -y, y, H + 0.004, TOP, liner, "x", 0.0008)
    pts, faces = [], []
    n = len(casing)
    up, across = [], []
    for d, h in casing:
        pts += [(X0 - d, -WALL - h, 0), (X0 - d, -WALL - h, TOP + d), (X1 + d, -WALL - h, TOP + d), (X1 + d, -WALL - h, 0)]
    for k in range(n - 1):
        a, b = k * 4, (k + 1) * 4
        up += [[a, a + 1, b + 1, b], [a + 2, a + 3, b + 3, b + 2]]
        across.append([a + 1, a + 2, b + 2, b + 1])
    part.add(pts, up, mat, "z", True)
    part.add(pts, across, mat, "x", True)
    return part


FLAT = lambda w, t: [(-0.009, 0), (-0.009, t - 0.001), (-0.008, t), (w - 0.001, t), (w, t - 0.001), (w, 0)]
# no upright steps of a millimetre or two in the mouldings: from a few metres they are thinner than a pixel and look like dashes
RAISED = [(-0.013, T), (-0.008, T + 0.003), (-0.003, T + 0.0055), (0.002, T + 0.0055), (0.008, T + 0.002), (0.014, T - 0.004),
          (0.020, T - 0.008), (0.026, T - 0.0095), (0.034, T - 0.0095), (0.036, T - 0.0085), (0.072, T - 0.003), (0.076, T - 0.002)]
RIM = lambda w, h: [(0, T), (w * 0.10, T + h * 0.6), (w * 0.3, T + h), (w * 0.55, T + h * 0.9), (w * 0.75, T + h * 0.45), (w * 0.9, T + h * 0.35), (w, T)]


def lever(mat, plate=None, square=False):
    """A lever that points to the hinge, on a round or a square plate."""
    p = Part("Door_Handle")
    plate = plate or mat
    if square:
        p.box(LOCK - 0.026, LOCK + 0.026, -T - 0.008, -T + 0.001, GRIP - 0.026, GRIP + 0.026, plate, bevel=0.0015, both=True)
        p.lathe(LOCK, GRIP, [(0.0095, T + 0.007), (0.0095, T + 0.043)], mat)
        p.box(LOCK - 0.125, LOCK + 0.011, -T - 0.055, -T - 0.041, GRIP - 0.0105, GRIP + 0.0105, mat, bevel=0.002, both=True)
        p.box(LOCK - 0.022, LOCK + 0.022, -T - 0.006, -T + 0.001, GRIP - 0.105, GRIP - 0.061, plate, bevel=0.0015, both=True)
        p.box(LOCK - 0.003, LOCK + 0.003, -T - 0.0065, -T, GRIP - 0.092, GRIP - 0.074, black_metal("Keyhole"), bevel=0, both=True)
    else:
        p.lathe(LOCK, GRIP, [(0.027, T - 0.001), (0.027, T + 0.005), (0.025, T + 0.008), (0.014, T + 0.010), (0.010, T + 0.014), (0.0095, T + 0.04)], plate)
        pts = [(LOCK, T + 0.036, GRIP), (LOCK - 0.002, T + 0.046, GRIP), (LOCK - 0.010, T + 0.051, GRIP), (LOCK - 0.030, T + 0.052, GRIP + 0.001),
               (LOCK - 0.070, T + 0.051, GRIP + 0.003), (LOCK - 0.105, T + 0.049, GRIP + 0.001), (LOCK - 0.122, T + 0.046, GRIP - 0.003)]
        p.tube(pts, 0.0095, mat, both=True, flat=0.8)
        p.lathe(LOCK, GRIP - 0.085, [(0.022, T - 0.001), (0.022, T + 0.004), (0.020, T + 0.006)], plate)
        p.box(LOCK - 0.0025, LOCK + 0.0025, -T - 0.0068, -T, GRIP - 0.095, GRIP - 0.075, black_metal("Keyhole"), bevel=0, both=True)
    return p


# ------------------------------------------------------------------ the doors

def classic():
    """White, four raised panels, a cornice over the casing, a brass lever on a long plate."""
    white = material("White enamel", "#F1EEE6", 0.38)
    gold = brass()
    p = Part("Door_Leaf")
    s, m = 0.115, 0.10
    rows = [(0.0, 0.20), (0.86, 1.02), (H - 0.13, H)]               # the rails
    p.box(0, s, -T, T, 0, H, white, bevel=0)
    p.box(L - s, L, -T, T, 0, H, white, bevel=0)
    for z0, z1 in rows:
        p.box(s, L - s, -T, T, z0, z1, white, bevel=0)
    for (_, z0), (z1, _) in zip(rows, rows[1:]):
        p.box(L / 2 - m / 2, L / 2 + m / 2, -T, T, z0, z1, white, bevel=0)
        for x0, x1 in ((s, L / 2 - m / 2), (L / 2 + m / 2, L - s)):
            p.sweep(rect(x0, x1, z0, z1), RAISED, white, white)

    f = frame(white, [(-0.009, 0), (-0.009, 0.009), (-0.006, 0.012), (0.010, 0.012), (0.014, 0.015), (0.022, 0.015), (0.034, 0.018),
                      (0.052, 0.020), (0.060, 0.024), (0.070, 0.024), (0.075, 0.020), (0.075, 0)])
    for y in (-1, 1):
        for z0, z1, out, deep in ((0.075, 0.120, 0.075, 0.018), (0.120, 0.132, 0.083, 0.028), (0.132, 0.150, 0.094, 0.042), (0.150, 0.160, 0.104, 0.052)):
            f.box(X0 - out, X1 + out, *sorted((y * (WALL - 0.002), y * (WALL + deep))), TOP + z0, TOP + z1, white, "x", 0.003)
        for x0, x1 in ((X0 - 0.079, X0 + 0.004), (X1 - 0.004, X1 + 0.079)):    # the plinth blocks
            f.box(x0, x1, *sorted((y * (WALL - 0.002), y * (WALL + 0.027))), 0, 0.16, white, "z", 0.002)

    h = Part("Door_Handle")
    h.box(LOCK - 0.019, LOCK + 0.019, -T - 0.006, -T + 0.001, GRIP - 0.15, GRIP + 0.085, gold, bevel=0.003, both=True)
    h.lathe(LOCK, GRIP + 0.085, [(0.019, T - 0.001), (0.019, T + 0.004), (0.017, T + 0.006)], gold)
    h.lathe(LOCK, GRIP - 0.15, [(0.019, T - 0.001), (0.019, T + 0.004), (0.017, T + 0.006)], gold)
    h.lathe(LOCK, GRIP, [(0.015, T + 0.005), (0.013, T + 0.010), (0.009, T + 0.014), (0.009, T + 0.035)], gold)
    h.tube([(LOCK, T + 0.032, GRIP), (LOCK - 0.003, T + 0.045, GRIP), (LOCK - 0.014, T + 0.051, GRIP + 0.002), (LOCK - 0.040, T + 0.052, GRIP + 0.008),
            (LOCK - 0.070, T + 0.051, GRIP + 0.006), (LOCK - 0.095, T + 0.050, GRIP - 0.004), (LOCK - 0.112, T + 0.048, GRIP - 0.006), (LOCK - 0.121, T + 0.046, GRIP + 0.002)],
           0.0085, gold, both=True)
    h.box(LOCK - 0.0025, LOCK + 0.0025, -T - 0.0066, -T, GRIP - 0.095, GRIP - 0.072, black_metal("Keyhole"), bevel=0, both=True)
    return p, h, f


def notched(x0, x1, z0, z1, r, n=6):
    """A rectangle whose corners are cut by quarter circles, like the panels of a Paris flat."""
    pts = []
    for cx, cz, a0 in ((x0, z0, 90), (x1, z0, 180), (x1, z1, 270), (x0, z1, 0)):
        for i in range(n + 1):
            a = math.radians(a0 - 90 * i / n)
            pts.append((cx + r * math.cos(a), cz + r * math.sin(a)))
    return pts


def neoclassic():
    """Deep blue, thin applied mouldings with cut corners and a fine brass line, brass lever."""
    blue = material("Blue enamel", "#2F4A5A", 0.42)
    gold = brass()
    p = Part("Door_Leaf")
    p.box(0, L, -T, T, 0, H, blue, "z", 0.0015)
    for z0, z1 in ((0.16, 0.78), (0.90, H - 0.13)):
        p.sweep(notched(0.105, L - 0.105, z0, z1, 0.055), RIM(0.022, 0.009), blue)
        p.sweep(notched(0.150, L - 0.150, z0 + 0.045, z1 - 0.045, 0.045), [(0, T + 0.0016), (0.005, T + 0.0016)], gold)
    f = frame(blue, [(-0.009, 0), (-0.009, 0.010), (-0.006, 0.013), (0.030, 0.013), (0.033, 0.017), (0.040, 0.019), (0.062, 0.019), (0.066, 0.023), (0.074, 0.023), (0.078, 0.019), (0.078, 0)])
    return p, lever(gold), f


def scandi():
    """Light oak: a ribbed middle between two plain boards, black fittings."""
    oak = material("Oak", rough=0.55, image=wood_image("oak", "#D9BB8E", "#B08B5C", "#8A683F", 7, 0.55, 0.12, 11))
    dark = black_metal()
    p = Part("Door_Leaf")
    p.box(0, 0.150, -T, T, 0, H, oak, bevel=0)
    p.box(L - 0.150, L, -T, T, 0, H, oak, bevel=0)
    p.box(0.150, L - 0.150, -T + 0.007, T - 0.007, 0, H, oak)
    n = 19
    w = (L - 0.30) / n
    for i in range(n):                                             # the ribs: half round, a shadow between them
        c = 0.150 + w * (i + 0.5)
        r = w * 0.42
        ring = [(c + r * math.cos(a), -(T - 0.0075) - 0.0105 * math.sin(a)) for a in [math.pi * k / 8 for k in range(9)]]
        pts = [(x, y, z) for z in (0.0005, H - 0.0005) for x, y in ring]
        faces = [[k + 1, k, 9 + k, 10 + k] for k in range(8)] + [list(range(9)), [17 - k for k in range(9)]]
        p.add(pts, faces, oak, "z", True)
    f = frame(oak, FLAT(0.060, 0.012))
    return p, lever(dark, square=True), f


def modern():
    """Graphite, flush, with fine brass lines and a long bar, a slim black frame."""
    graphite = material("Graphite", "#3B3D41", 0.62)
    gold = brass(rough=0.3)
    dark = black_metal()
    p = Part("Door_Leaf")
    p.box(0, L, -T, T, 0, H, graphite, "z", 0.001)
    e = 0.0013
    x = 0.27
    p.sweep(rect(x - 0.003, x + 0.003, 0, H), [(0, T + e)], gold, gold)
    for z in (0.52, 1.04, 1.56):
        p.sweep(rect(x + 0.003, L, z - 0.003, z + 0.003), [(0, T + e)], gold, gold)
    f = frame(dark, FLAT(0.026, 0.007))
    h = Part("Door_Handle")
    h.box(LOCK - 0.008, LOCK + 0.008, -T - 0.052, -T - 0.036, GRIP - 0.36, GRIP + 0.36, gold, bevel=0.002, both=True)
    for z in (GRIP - 0.26, GRIP + 0.26):
        h.box(LOCK - 0.006, LOCK + 0.006, -T - 0.037, -T + 0.001, z - 0.006, z + 0.006, gold, bevel=0.001, both=True)
    return p, h, f


def loft():
    """Black steel and clear glass in small panes, a steel panel below, a long pipe for a handle."""
    steel = material("Black steel", "#18191B", 0.42, 0.75)
    glass = material("Clear glass", "#DCE9EC", 0.05, 0.0, 0.16)
    p = Part("Door_Leaf")
    s, t = 0.050, 0.030
    z0, z1 = 0.46, H - s
    p.box(0, s, -T, T, 0, H, steel)
    p.box(L - s, L, -T, T, 0, H, steel)
    p.box(s, L - s, -T, T, H - s, H, steel)
    p.box(s, L - s, -T, T, 0, 0.055, steel)
    p.box(s, L - s, -T, T, z0 - 0.045, z0, steel)
    p.box(s, L - s, -0.004, 0.004, 0.055, z0 - 0.045, steel, bevel=0)
    p.sweep(rect(s, L - s, 0.055, z0 - 0.045), [(0, 0.004), (0.0, 0.011), (0.012, 0.011), (0.012, 0.004)], steel)
    p.box(s - 0.004, L - s + 0.004, -0.003, 0.003, z0 - 0.004, z1 + 0.004, glass, bevel=0)
    cols, rows = 3, 4
    for i in range(1, cols):
        x = s + (L - 2 * s) * i / cols
        p.box(x - t / 2 + 0.005, x + t / 2 - 0.005, -0.014, 0.014, z0, z1, steel)
    for i in range(1, rows):
        z = z0 + (z1 - z0) * i / rows
        p.box(s, L - s, -0.014, 0.014, z - t / 2 + 0.005, z + t / 2 - 0.005, steel)
    for i in range(cols):                                          # the beads that hold the panes
        for j in range(rows):
            a = s + (L - 2 * s) * i / cols + (0.010 if i else 0)
            b = s + (L - 2 * s) * (i + 1) / cols - (0.010 if i < cols - 1 else 0)
            c = z0 + (z1 - z0) * j / rows + (0.010 if j else 0)
            d = z0 + (z1 - z0) * (j + 1) / rows - (0.010 if j < rows - 1 else 0)
            p.sweep(rect(a, b, c, d), [(0, 0.011), (0.007, 0.0035)], steel)
    for x in (s / 2, L - s / 2):                                    # rivets
        for z in (0.03, z0 - 0.022, H - s / 2):
            p.lathe(x, z, [(0.0085, T - 0.0005), (0.0075, T + 0.0025), (0.004, T + 0.0042)], steel, 12)
    f = frame(steel, FLAT(0.040, 0.008))
    h = Part("Door_Handle")
    x = L - 0.025
    h.tube([(x, T + 0.045, GRIP - 0.32), (x, T + 0.045, GRIP + 0.32)], 0.0115, steel, 16, True)
    for z in (GRIP - 0.24, GRIP + 0.24):
        h.lathe(x, z, [(0.017, T - 0.001), (0.017, T + 0.004), (0.009, T + 0.005), (0.009, T + 0.040)], steel, 16)
    return p, h, f


def provence():
    """Cream with an arched window in small panes, a raised panel below, rosettes on the casing, a china knob."""
    cream = material("Cream paint", "#F0E4C8", 0.55)
    glass = material("Frosted glass", "#DDE6E8", 0.55)
    gold = brass("Old brass", 0.38)
    china = material("China", "#F7F4EC", 0.15)
    p = Part("Door_Leaf")
    s = 0.115
    p.box(0, s, -T, T, 0, H, cream, bevel=0)
    p.box(L - s, L, -T, T, 0, H, cream, bevel=0)
    p.box(s, L - s, -T, T, 0, 0.20, cream, bevel=0)
    p.box(s, L - s, -T, T, 0.76, 0.90, cream, bevel=0)
    p.box(s, L - s, -T, T, H - 0.09, H, cream, bevel=0)
    p.sweep(rect(s, L - s, 0.20, 0.76), RAISED, cream, cream)
    spring, rise, z0 = 1.68, 0.22, 0.90
    win = arched(s, L - s, z0, spring, rise)
    over_arch(p, win, H - 0.09, cream)
    p.sweep(win, [(-0.013, T), (-0.008, T + 0.003), (-0.003, T + 0.0055), (0.003, T + 0.0055), (0.010, T + 0.001), (0.018, T - 0.012), (0.021, 0.003)], cream, glass)
    half = (L - 2 * s) / 2
    r = (half * half + rise * rise) / (2 * rise)
    arch = lambda x: spring + rise - r + math.sqrt(max(0, r * r - (x - L / 2) ** 2))
    for i in (1, 2):
        x = s + (L - 2 * s) * i / 3
        p.box(x - 0.009, x + 0.009, -0.013, 0.013, z0 + 0.012, arch(x) - 0.012, cream, bevel=0.004)
    for i in (1, 2, 3):
        z = z0 + (spring - z0 + 0.02) * i / 3
        p.box(s + 0.012, L - s - 0.012, -0.013, 0.013, z - 0.009, z + 0.009, cream, bevel=0.004)

    w = 0.078
    f = frame(cream, [(-0.009, 0), (-0.009, 0.012), (-0.005, 0.015), (0.008, 0.015), (0.012, 0.012), (0.020, 0.011), (0.024, 0.014), (0.045, 0.014),
                      (0.049, 0.011), (0.057, 0.012), (0.061, 0.015), (w - 0.004, 0.015), (w, 0.012), (w, 0)])
    for y in (-1, 1):
        for x0, x1 in ((X0 - w - 0.004, X0 + 0.006), (X1 - 0.006, X1 + w + 0.004)):
            f.box(x0, x1, *sorted((y * (WALL - 0.002), y * (WALL + 0.021))), TOP - 0.006, TOP + w + 0.004, cream, "z", 0.0025)
            f.box(x0, x1, *sorted((y * (WALL - 0.002), y * (WALL + 0.021))), 0, 0.15, cream, "z", 0.0025)
    for x in (X0 - w / 2 + 0.001, X1 + w / 2 - 0.001):
        f.lathe(x, TOP + w / 2 - 0.001, [(0.034, WALL + 0.020), (0.032, WALL + 0.025), (0.026, WALL + 0.026), (0.023, WALL + 0.0225), (0.013, WALL + 0.0225), (0.010, WALL + 0.027), (0.005, WALL + 0.029)], cream)

    h = Part("Door_Handle")
    h.lathe(LOCK, GRIP, [(0.030, T - 0.001), (0.030, T + 0.003), (0.026, T + 0.007), (0.016, T + 0.009), (0.011, T + 0.013), (0.010, T + 0.026), (0.013, T + 0.030)], gold)
    h.lathe(LOCK, GRIP, [(0.012, T + 0.028), (0.020, T + 0.031), (0.0265, T + 0.038), (0.028, T + 0.046), (0.0255, T + 0.054), (0.018, T + 0.060), (0.008, T + 0.0625)], china)
    h.lathe(LOCK, GRIP - 0.085, [(0.020, T - 0.001), (0.020, T + 0.003), (0.017, T + 0.005)], gold)
    h.box(LOCK - 0.0025, LOCK + 0.0025, -T - 0.0058, -T, GRIP - 0.095, GRIP - 0.075, black_metal("Keyhole"), bevel=0, both=True)
    return p, h, f


def artdeco():
    """Dark walnut with a brass sun: rays from the bottom of the leaf, stepped lines, a half-round plate."""
    walnut = material("Walnut", rough=0.32, image=wood_image("walnut", "#6B452D", "#382115", "#1E110A", 8, 0.75, 0.16, 41))
    gold = brass(rough=0.24)
    p = Part("Door_Leaf")
    p.box(0, L, -T, T, 0, H, walnut, "z", 0.0015)
    e = 0.0016
    m = 0.075

    def strip(ax, az, bx, bz, w):
        d = Vector((bx - ax, bz - az))
        n = Vector((-d.y, d.x)).normalized() * (w / 2)
        pts = [(ax - n.x, -T - e, az - n.y), (ax + n.x, -T - e, az + n.y), (bx + n.x, -T - e, bz + n.y), (bx - n.x, -T - e, bz - n.y)]
        p.add(pts, [[3, 2, 1, 0]], gold, "x", True)

    p.sweep(rect(m, L - m, m, H - m), [(0, T + e), (0.0065, T + e)], gold)
    p.sweep(rect(m + 0.018, L - m - 0.018, m + 0.018, H - m - 0.018), [(0, T + e), (0.003, T + e)], gold)
    cx, cz = L / 2, 0.62
    x0, x1, z0, z1 = m + 0.02, L - m - 0.02, cz, H - m - 0.02
    for i in range(13):                                            # the rays run to the inner line
        a = math.pi * i / 12
        dx, dz = math.cos(a), math.sin(a)
        reach = min([(x1 - cx) / dx if dx > 1e-6 else 9, (x0 - cx) / dx if dx < -1e-6 else 9, (z1 - cz) / dz if dz > 1e-6 else 9])
        strip(cx + dx * 0.125, cz + dz * 0.125, cx + dx * reach, cz + dz * reach, 0.0042)
    for r0, r1 in ((0.118, 0.126), (0.085, 0.0885)):                # the sun
        n = 36
        ring = [(cx + r * math.cos(math.pi * k / n), -T - e, cz + r * math.sin(math.pi * k / n)) for r in (r0, r1) for k in range(n + 1)]
        p.add(ring, [[k, n + 1 + k, n + 2 + k, k + 1] for k in range(n)], gold, "x", True)
    n = 30
    sun = [(cx + 0.068 * math.cos(math.pi * k / n), -T - 0.004, cz + 0.068 * math.sin(math.pi * k / n)) for k in range(n + 1)]
    p.add(sun + [(x, -T, z) for x, _, z in sun], [list(range(n + 1))] + [[(k + 1) % (n + 1), k, n + 1 + k, n + 1 + (k + 1) % (n + 1)] for k in range(n + 1)], gold, "x", True)
    for i in range(1, 6):                                          # the steps under the sun
        z = cz - 0.075 * i
        q = 0.062 * (i - 1)
        strip(m + 0.02 + q, z, L - m - 0.02 - q, z, 0.0042)
    f = frame(walnut, [(-0.009, 0), (-0.009, 0.010), (-0.008, 0.011), (0.022, 0.011), (0.023, 0.017), (0.050, 0.017), (0.051, 0.023), (0.079, 0.023), (0.080, 0.022), (0.080, 0)])
    line = [(0.0205, 0.0105), (0.0205, 0.0125), (0.0235, 0.0125), (0.0235, 0.0105)]
    pts, up, across = [], [], []
    for d, h in line:
        pts += [(X0 - d, -WALL - h, 0), (X0 - d, -WALL - h, TOP + d), (X1 + d, -WALL - h, TOP + d), (X1 + d, -WALL - h, 0)]
    for k in range(3):
        a, b = k * 4, k * 4 + 4
        up += [[a, a + 1, b + 1, b], [a + 2, a + 3, b + 3, b + 2], [a + 1, a + 2, b + 2, b + 1]]
    f.add(pts, up, gold, "z", True)

    h = Part("Door_Handle")
    x, r = L - 0.018, 0.085                                        # a half round plate at the free edge and a fan-shaped pull
    n = 28
    arc = [(x - r * math.sin(math.pi * k / n), GRIP + r * math.cos(math.pi * k / n)) for k in range(n + 1)]
    pts = [(a, -T - 0.005, b) for a, b in arc] + [(a, -T + 0.001, b) for a, b in arc]
    k1 = n + 1
    h.add(pts, [list(range(k1))] + [[(k + 1) % k1, k, k1 + k, k1 + (k + 1) % k1] for k in range(k1)], gold, "x", True)
    h.box(x - 0.020, x - 0.006, -T - 0.047, -T - 0.034, GRIP - 0.075, GRIP + 0.075, gold, bevel=0.003, both=True)
    for z in (GRIP - 0.055, GRIP + 0.055):
        h.box(x - 0.018, x - 0.008, -T - 0.036, -T - 0.003, z - 0.006, z + 0.006, gold, bevel=0.001, both=True)
    return p, h, f


def japandi():
    """A light lattice over milky panes, like a paper screen, with a low board and a small black pull."""
    ash = material("Ash", rough=0.6, image=wood_image("ash", "#E2CBA4", "#C2A277", "#A5835A", 6, 0.5, 0.08, 51))
    paper = material("Milky glass", "#FBF7EC", 0.7)
    dark = black_metal()
    p = Part("Door_Leaf")
    s = 0.075
    z0, z1 = 0.50, H - s
    p.box(0, s, -T, T, 0, H, ash, bevel=0)
    p.box(L - s, L, -T, T, 0, H, ash, bevel=0)
    p.box(s, L - s, -T, T, H - s, H, ash, bevel=0)
    p.box(s, L - s, -T, T, 0, 0.09, ash, bevel=0)
    p.box(s, L - s, -T, T, z0 - 0.06, z0, ash, bevel=0)
    p.box(s, L - s, -T + 0.009, T - 0.009, 0.09, z0 - 0.06, ash, "x", 0)
    p.box(s - 0.004, L - s + 0.004, -0.0035, 0.0035, z0 - 0.004, z1 + 0.004, paper, bevel=0)
    cols, rows = 4, 7
    for i in range(1, cols):
        x = s + (L - 2 * s) * i / cols
        p.box(x - 0.007, x + 0.007, -0.0165, 0.0165, z0, z1, ash, "z", 0.001)
    for i in range(1, rows):
        z = z0 + (z1 - z0) * i / rows
        p.box(s, L - s, -0.0150, 0.0150, z - 0.006, z + 0.006, ash, "x", 0.001)
    f = frame(ash, FLAT(0.048, 0.011))
    h = Part("Door_Handle")
    x = L - s / 2
    h.box(x - 0.014, x + 0.014, -T - 0.004, -T + 0.001, GRIP - 0.10, GRIP + 0.10, dark, bevel=0.0015, both=True)
    h.box(x - 0.012, x + 0.002, -T - 0.034, -T - 0.026, GRIP - 0.085, GRIP + 0.085, dark, bevel=0.0015, both=True)
    h.box(x - 0.006, x + 0.002, -T - 0.028, -T - 0.002, GRIP - 0.085, GRIP + 0.085, dark, bevel=0.001, both=True)
    return p, h, f


DOORS = {"classic": classic, "neoclassic": neoclassic, "provence": provence, "artdeco": artdeco, "scandi": scandi,
         "japandi": japandi, "modern": modern, "loft": loft}


# ------------------------------------------------------------------ files

def make(name):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    rng.seed(7)
    parts = [p.build() for p in DOORS[name]()]
    bpy.ops.object.select_all(action="DESELECT")
    for ob in parts:
        ob.select_set(True)
    path = os.path.join(OUT, name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_image_format="JPEG", export_image_quality=82,
                              export_animations=False, export_apply=True)
    tris = sum(len(p.vertices) - 2 for ob in parts for p in ob.data.polygons)
    print("DOOR", name, "triangles", tris, "KB", os.path.getsize(path) // 1024)


os.makedirs(OUT, exist_ok=True)
wanted = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
for door in wanted or DOORS:
    make(door)
