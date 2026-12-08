"""Builds the airliner from scratch. Run inside Blender. Nose points to -Y, Z is up.
The aircraft's own LEFT side is +X."""
import math
import os

import bmesh
import bpy
import numpy as np
from mathutils import Vector

BASE = r"C:\UnityProjects\PlaneCrash"
TEXDIR = os.path.join(BASE, "textures_v2")
os.makedirs(TEXDIR, exist_ok=True)

# ---------------------------------------------------------------- reset
for o in list(bpy.data.objects):
    bpy.data.objects.remove(o, do_unlink=True)
for c in list(bpy.data.collections):
    bpy.data.collections.remove(c)
for group in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.cameras, bpy.data.lights):
    for item in list(group):
        if item.users == 0 and item.name not in ("Render Result", "Viewer Node"):
            group.remove(item)


def collection(name):
    c = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(c)
    return c


PLANE = collection("Airliner")
DISPLAY = collection("Display")


# ---------------------------------------------------------------- materials
def linear(rgb):
    return tuple(((c / 255 + 0.055) / 1.055) ** 2.4 if c > 10 else c / 255 / 12.92 for c in rgb)


def material(name, rgb, rough=0.3, metal=0.0, emit=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*linear(rgb), 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if emit:
        b.inputs["Emission Color"].default_value = (*linear(rgb), 1)
        b.inputs["Emission Strength"].default_value = emit
    return m


NAVY = (18, 56, 122)
ORANGE = (236, 112, 34)
BELLY = (180, 187, 196)
white = material("white", (238, 240, 243), 0.22)
belly = material("belly_grey", BELLY, 0.28)
navy = material("navy", NAVY, 0.2, 0.1)
wing = material("wing_grey", (172, 180, 191), 0.3, 0.35)
flapm = material("flap_grey", (152, 160, 172), 0.34, 0.35)
silver = material("polished_metal", (212, 216, 222), 0.18, 0.95)
steel = material("gear_steel", (150, 156, 165), 0.38, 0.8)
chrome = material("chrome", (230, 232, 236), 0.08, 1.0)
titanium = material("fan_titanium", (120, 126, 138), 0.28, 0.9)
duct = material("duct_dark", (42, 46, 54), 0.5, 0.4)
black = material("black", (10, 11, 14), 0.6)
rubber = material("tyre_rubber", (24, 25, 28), 0.8)
red = material("nav_red", (235, 30, 25), 0.2, emit=1.5)
green = material("nav_green", (20, 230, 90), 0.2, emit=1.5)


# ---------------------------------------------------------------- mesh helpers
def make(name, verts, faces, mat, coll=PLANE, recalc=True, sharp=38):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], faces)
    me.update()
    if recalc:
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.to_mesh(me)
        bm.free()
    me.materials.append(mat)
    for p in me.polygons:
        p.use_smooth = True
    if sharp:
        me.set_sharp_from_angle(angle=math.radians(sharp))
    o = bpy.data.objects.new(name, me)
    coll.objects.link(o)
    return o


def loft(name, rings, mat, caps=True, **kw):
    n = len(rings[0])
    verts = [v for r in rings for v in r]
    faces = []
    for i in range(len(rings) - 1):
        for j in range(n):
            a, b = i * n + j, i * n + (j + 1) % n
            faces.append((a, b, b + n, a + n))
    if caps:
        faces.append(tuple(range(n)))
        faces.append(tuple(range((len(rings) - 1) * n, len(rings) * n)))
    return make(name, verts, faces, mat, **kw)


def circle(axis, c, r, n=40):
    c = Vector(c)
    out = []
    for k in range(n):
        a = 2 * math.pi * k / n
        u, v = r * math.cos(a), r * math.sin(a)
        out.append(c + Vector({"x": (0, u, v), "y": (u, 0, v), "z": (u, v, 0)}[axis]))
    return out


def tube(name, a, b, r, mat, n=18):
    a, b = Vector(a), Vector(b)
    ax = (b - a).normalized()
    u = ax.orthogonal().normalized()
    v = ax.cross(u)
    ring = lambda p: [p + (u * math.cos(2 * math.pi * k / n) + v * math.sin(2 * math.pi * k / n)) * r for k in range(n)]
    return loft(name, [ring(a), ring(b)], mat)


def slab(name, pts_yz, x, half, mat):
    """Flat plate drawn in side view and given a thickness along X."""
    rings = [[Vector((x + s * half, y, z)) for y, z in pts_yz] for s in (-1, 1)]
    return loft(name, rings, mat)


def pchip(xs, ys, m0=None, m1=None):
    xs, ys = np.array(xs, float), np.array(ys, float)
    h = np.diff(xs)
    d = np.diff(ys) / h
    m = np.zeros_like(ys)
    for i in range(1, len(ys) - 1):
        if d[i - 1] * d[i] > 0:
            w1, w2 = 2 * h[i] + h[i - 1], h[i] + 2 * h[i - 1]
            m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i])
    m[0] = d[0] if m0 is None else m0
    m[-1] = d[-1] if m1 is None else m1

    def f(x):
        x = np.clip(np.asarray(x, float), xs[0], xs[-1])
        i = np.clip(np.searchsorted(xs, x, side="right") - 1, 0, len(xs) - 2)
        t = (x - xs[i]) / h[i]
        return ((2 * t**3 - 3 * t**2 + 1) * ys[i] + (t**3 - 2 * t**2 + t) * h[i] * m[i]
                + (-2 * t**3 + 3 * t**2) * ys[i + 1] + (t**3 - t**2) * h[i] * m[i + 1])
    return f


# ---------------------------------------------------------------- fuselage shape
Y0, Y1 = -18.0, 18.6
nose_s = np.sqrt([0, .15, .5, 1.0, 1.9, 2.5, 3.1, 4.0, 5.0, 6.5])
NOSE = [pchip(nose_s, v, m1=0) for v in (
    [3.45, 3.83, 4.16, 4.46, 4.86, 5.24, 5.57, 5.82, 5.95, 6.0],   # top line
    [3.45, 3.07, 2.78, 2.55, 2.30, 2.20, 2.12, 2.07, 2.05, 2.05],  # belly line
    [0.0, .40, .74, 1.04, 1.43, 1.60, 1.72, 1.83, 1.88, 1.90],     # half width
    [3.45, 3.46, 3.50, 3.57, 3.72, 3.81, 3.89, 3.96, 3.99, 4.0])]  # widest height
tail_y = [6.5, 8.5, 10.5, 12.5, 14.5, 16.5, 17.8, 18.6]
TAIL = [pchip(tail_y, v, m0=0) for v in (
    [6.0, 6.0, 5.98, 5.93, 5.86, 5.74, 5.62, 5.50],
    [2.05, 2.22, 2.72, 3.40, 4.10, 4.75, 5.05, 5.20],
    [1.9, 1.85, 1.65, 1.35, .98, .58, .34, .17],
    [4.0, 4.08, 4.32, 4.65, 4.95, 5.22, 5.34, 5.35])]
BARREL = (6.0, 2.05, 1.9, 4.0)


def profile(y):
    """top, belly, half width, widest height at station y."""
    y = np.asarray(y, float)
    out = []
    for k in range(4):
        v = np.full(y.shape, BARREL[k])
        v = np.where(y < -11.5, NOSE[k](np.sqrt(np.clip(y - Y0, 0, None))), v)
        v = np.where(y > 6.5, TAIL[k](y), v)
        out.append(v)
    return out


def skin(y, t):
    top, bot, w, zc = (float(v) for v in profile(y))
    s = math.sin(t)
    return Vector((w * math.cos(t), y, zc + s * ((top - zc) if s >= 0 else (zc - bot))))


def skin_normal(y, t):
    e = 1e-4
    dy = skin(min(y + e, Y1), t) - skin(max(y - e, Y0), t)
    dt = skin(y, t + e) - skin(y, t - e)
    n = dy.cross(dt)
    return n.normalized() if n.length > 1e-12 else Vector((0, -1, 0))


# ---------------------------------------------------------------- painted livery
W, H = 4096, 2048
ys = Y0 + (np.arange(W) + 0.5) / W * (Y1 - Y0)
ts = -math.pi / 2 + (np.arange(H) + 0.5) / H * 2 * math.pi
top, bot, wid, zc = profile(ys)
st = np.sin(ts)[:, None]
X = (np.cos(ts)[:, None] * wid[None, :]).astype(np.float32)
Z = (zc[None, :] + st * np.where(st >= 0, (top - zc)[None, :], (zc - bot)[None, :])).astype(np.float32)

IMG = np.empty((H, W, 3), np.float32)
IMG[:] = np.float32((238, 240, 243)) / 255
ORM = np.zeros((H, W, 3), np.float32)
ORM[..., 1] = 0.22


def cols(y0, y1):
    f = lambda y: int((y - Y0) / (Y1 - Y0) * W)
    return slice(max(0, f(y0)), min(W, f(y1) + 1))


def paint(sd, color, c=slice(None), rough=None, metal=None, mask=None, aa=0.01):
    a = np.clip(0.5 - sd / aa, 0, 1).astype(np.float32)
    if mask is not None:
        a = a * mask
    IMG[:, c] += (np.float32(color) / 255 - IMG[:, c]) * a[..., None]
    if rough is not None:
        ORM[:, c, 1] += (rough - ORM[:, c, 1]) * a
    if metal is not None:
        ORM[:, c, 0] += (metal - ORM[:, c, 0]) * a


def rbox(c, cy, cz, hw, hh, r):
    qy = np.abs(ys[c][None, :] - cy) - (hw - r)
    qz = np.abs(Z[:, c] - cz) - (hh - r)
    return np.hypot(np.maximum(qy, 0), np.maximum(qz, 0)) + np.minimum(np.maximum(qy, qz), 0) - r


def poly(c, pts):
    py, pz = np.broadcast_to(ys[c][None, :], Z[:, c].shape), Z[:, c]
    d = np.full(pz.shape, 1e9)
    sign = np.ones(pz.shape)
    j = len(pts) - 1
    for i in range(len(pts)):
        ey, ez = pts[j][0] - pts[i][0], pts[j][1] - pts[i][1]
        wy, wz = py - pts[i][0], pz - pts[i][1]
        h = np.clip((wy * ey + wz * ez) / (ey * ey + ez * ez), 0, 1)
        d = np.minimum(d, (wy - ey * h) ** 2 + (wz - ez * h) ** 2)
        c1, c2, c3 = pz >= pts[i][1], pz < pts[j][1], ey * wz > ez * wy
        sign = np.where((c1 & c2 & c3) | (~c1 & ~c2 & ~c3), -sign, sign)
        j = i
    return sign * np.sqrt(d)


def line_dist(c, a, b):
    py, pz = ys[c][None, :], Z[:, c]
    ey, ez = b[0] - a[0], b[1] - a[1]
    return np.abs((py - a[0]) * ez - (pz - a[1]) * ey) / math.hypot(ey, ez)


# grey belly that fades in behind the nose
k = np.clip((ys - Y0 - 2.0) / 7.0, 0, 1)
paint(Z - (1.95 + 0.77 * k * k * (3 - 2 * k))[None, :], BELLY, rough=0.28)

# tail colour sweeping down from the fin, with two accent bands ahead of it
edge = 11.4 + (Z - 6.0) * 0.9
along = ys[None, :] - edge
paint(-along / 1.345, NAVY, rough=0.2, metal=0.1)
paint(np.maximum(-0.72 - along, along + 0.34) / 1.345, ORANGE)
paint(np.maximum(-1.02 - along, along + 0.90) / 1.345, NAVY)

# panel seams
for yl in (-16.35, -12.5, -7.0, -1.0, 5.0, 10.5):
    c = cols(yl - .05, yl + .05)
    a = np.clip(0.5 - (np.abs(ys[c] - yl) - 0.007) / 0.008, 0, 1)
    IMG[:, c] *= (1 - 0.17 * a)[None, :, None].astype(np.float32)

GLASS = (34, 52, 76)
FRAME = (120, 130, 144)


def window(cy, cz=4.42, hw=.115, hh=.17):
    c = cols(cy - .3, cy + .3)
    sd = rbox(c, cy, cz, hw, hh, min(hw, hh) * .92)
    paint(sd - .032, (168, 176, 187), c, rough=0.3, metal=0.7)
    paint(sd, GLASS, c, rough=0.05, metal=0.45)
    glint = np.maximum(sd + .035, cz + .02 - Z[:, c])
    paint(glint, (70, 98, 132), c, aa=0.06)


i = 0
while -10.45 + i * .53 < 6.9:
    window(-10.45 + i * .53)
    i += 1

# over-wing exits, drawn around two of the windows
for n in (17, 19):
    cy = -10.45 + n * .53
    c = cols(cy - .5, cy + .5)
    paint(np.abs(rbox(c, cy, 4.27, .25, .55, .12)) - .013, FRAME, c)

# passenger doors
for cy in (-11.5, 8.0):
    c = cols(cy - .8, cy + .8)
    paint(np.abs(rbox(c, cy, 4.2, .43, .94, .2)) - .018, FRAME, c)
    window(cy, 4.62, .085, .12)
    paint(rbox(c, cy + .2, 4.08, .1, .026, .025), (70, 78, 92), c, metal=0.6)

# cargo doors, right side only
for cy in (-8.4, 4.4):
    c = cols(cy - 1.2, cy + 1.2)
    paint(np.abs(rbox(c, cy, 2.95, .85, .52, .16)) - .015, (110, 119, 133), c, mask=(X[:, c] < 0))

# cockpit glazing, drawn in side view: (distance from nose tip, height)
P = lambda d, z: (Y0 + d, z)
c = cols(Y0, Y0 + 5.2)
outline = poly(c, [P(1.45, 4.76), P(3.2, 4.72), P(4.35, 4.90), P(4.12, 5.42), P(3.55, 5.63), P(2.8, 5.74)])
paint(outline - .085, (20, 24, 32), c, rough=0.18, metal=0.2)
panes = np.maximum.reduce([
    outline,
    .042 - line_dist(c, P(2.45, 4.73), P(3.45, 5.55)),
    .042 - line_dist(c, P(3.45, 4.74), P(3.78, 5.47)),
    .036 - np.abs(X[:, c])])
paint(panes, (44, 68, 98), c, rough=0.04, metal=0.6)


def image(name, arr, w, h, data=False):
    img = bpy.data.images.new(name, w, h, alpha=True)
    if data:
        img.colorspace_settings.name = "Non-Color"
    rgba = np.ones((h, w, 4), np.float32)
    rgba[..., :3] = arr
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = os.path.join(TEXDIR, name + ".png")
    img.file_format = "PNG"
    img.save()
    img.pack()
    return img


def textured(name, img, orm=None, rough=0.2, metal=0.1):
    m = material(name, (255, 255, 255), rough, metal)
    nt = m.node_tree
    b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    tex.extension = "EXTEND"  # stops the tail colour wrapping round onto the nose tip
    nt.links.new(tex.outputs["Color"], b.inputs["Base Color"])
    if orm:
        t2 = nt.nodes.new("ShaderNodeTexImage")
        t2.image = orm
        t2.extension = "EXTEND"
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(t2.outputs["Color"], sep.inputs[0])
        nt.links.new(sep.outputs[0], b.inputs["Metallic"])
        nt.links.new(sep.outputs[1], b.inputs["Roughness"])
    return m


paint_mat = textured("fuselage_paint", image("fuselage_color", IMG, W, H),
                     image("fuselage_metal_rough", ORM, W, H, data=True))

# ---------------------------------------------------------------- fuselage mesh, split where it should break
N = 96
SECTIONS = [("Fuselage_Nose", Y0, -12.5), ("Fuselage_Cabin_1", -12.5, -7.0), ("Fuselage_Cabin_2", -7.0, -1.0),
            ("Fuselage_Cabin_3", -1.0, 5.0), ("Fuselage_Cabin_4", 5.0, 10.5), ("Fuselage_Tail_Cone", 10.5, Y1)]
for name, a, b in SECTIONS:
    if a == Y0:
        stations = [Y0 + s * s for s in np.linspace(0.025, math.sqrt(b - Y0), 56)]
    else:
        stations = list(np.linspace(a, b, int(math.ceil((b - a) / 0.35)) + 1))
    verts, normals, faces, uvs = [], [], [], []
    for y in stations:
        for j in range(N):
            t = -math.pi / 2 + 2 * math.pi * j / N
            verts.append(skin(float(y), t))
            normals.append(skin_normal(float(y), t))
    u = [(float(y) - Y0) / (Y1 - Y0) for y in stations]
    for i in range(len(stations) - 1):
        for j in range(N):
            k = (j + 1) % N
            faces.append((i * N + j, (i + 1) * N + j, (i + 1) * N + k, i * N + k))
            uvs.append([(u[i], j / N), (u[i + 1], j / N), (u[i + 1], (j + 1) / N), (u[i], (j + 1) / N)])
    if a == Y0:
        faces.append(tuple(range(N)))
        uvs.append([(0.0, j / N) for j in range(N)])
    o = make(name, verts, faces, paint_mat, recalc=False, sharp=0)
    layer = o.data.uv_layers.new(name="UVMap")
    for p, fu in zip(o.data.polygons, uvs):
        for li, uv in zip(p.loop_indices, fu):
            layer.data[li].uv = uv
    o.data.normals_split_custom_set_from_vertices(normals)

# APU exhaust at the very back
end = (profile(Y1)[0] + profile(Y1)[1]) / 2
loft("APU_Ring", [circle("y", (0, Y1 - .02, float(end)), .17), circle("y", (0, Y1 + .12, float(end)), .13)], silver, caps=False)
loft("APU_Hole", [circle("y", (0, Y1 + .02, float(end)), .128), circle("y", (0, Y1 + .03, float(end)), .128)], black)

# belly fairing where the wings join
rings = []
for i in range(37):
    s = i / 36
    e = max(0.0, 1 - abs(2 * s - 1) ** 2.4) ** 0.55
    a, b = 0.9 + 1.27 * e, 0.22 + 0.7 * e
    ring = []
    for k in range(48):
        t = 2 * math.pi * k / 48
        cx, cz = math.cos(t), math.sin(t)
        ring.append(Vector((a * math.copysign(abs(cx) ** .75, cx), -6.4 + 11.4 * s, 2.66 + b * math.copysign(abs(cz) ** .8, cz))))
    rings.append(ring)
loft("Belly_Fairing", rings, belly)


# ---------------------------------------------------------------- aerofoil surfaces
def aerofoil(a, b, thick, camber=0.0, n=14):
    xs = [max(a + (b - a) * (1 - math.cos(math.pi * i / n)) / 2, 0.0006) for i in range(n + 1)]
    t = lambda x: 5 * thick * (.2969 * math.sqrt(x) - .126 * x - .3516 * x**2 + .2843 * x**3 - .1015 * x**4)
    c = lambda x: camber * 4 * x * (1 - x)
    return [(x, c(x) + t(x)) for x in reversed(xs)] + [(x, c(x) - t(x)) for x in xs]


def span_stations(a, b, changes=(), step=0.7):
    s = {a, b}
    s.update(a + (b - a) * i / max(1, int((b - a) / step)) for i in range(max(1, int((b - a) / step))))
    for x in changes:
        if a < x < b:
            s.update((x - .006, x + .006))
    return sorted(s)


lerp = lambda x, xs, v: float(np.interp(x, xs, v))


def wing_at(x):
    return (lerp(x, [1.2, 1.7, 17.2], [-4.46, -4.2, 3.86]),            # leading edge y
            lerp(x, [1.2, 1.7, 6.5, 17.2], [6.66, 6.4, 3.95, 1.55]),   # chord
            2.85 + (x - 1.7) * .09,                                    # height
            lerp(x, [1.7, 6.5, 17.2], [.14, .115, .10]))               # thickness


SLATS = [(2.5, 5.35), (6.2, 11.4), (11.52, 16.8)]
FLAPS = [("Flap_Inner", 2.2, 6.44), ("Flap_Outer", 6.56, 12.5), ("Aileron", 12.65, 16.4)]
within = lambda x, spans: any(a <= x <= b for a, b in spans)


def wing_part(name, side, x0, x1, cut, mat, changes=()):
    rings = []
    for x in span_stations(x0, x1, changes):
        le, chord, z, th = wing_at(x)
        a, b = cut(x)
        rings.append([Vector((side * x, le + f * chord, z + h * chord)) for f, h in aerofoil(a, b, th, .012)])
    return loft(name, rings, mat)


box_cut = lambda x: (.145 if within(x, SLATS) else 0.0, .735 if within(x, [f[1:] for f in FLAPS]) else 1.0)
edges = [v for s in SLATS for v in s] + [v for f in FLAPS for v in f[1:]]

for side, S in ((1, "L"), (-1, "R")):
    wing_part(f"Wing_Inner_{S}", side, 1.2, 6.5, box_cut, wing, edges)
    wing_part(f"Wing_Outer_{S}", side, 6.5, 17.2, box_cut, wing, edges)
    for n, (a, b) in enumerate(SLATS, 1):
        wing_part(f"Slat_{n}_{S}", side, a, b, lambda x: (0.0, .135), silver)
    for fname, a, b in FLAPS:
        wing_part(f"{fname}_{S}", side, a, b, lambda x: (.748, 1.0), flapm)

    # blended winglet: (span, leading edge y, height, chord)
    pts = [(17.2, 3.86, 4.245, 1.55), (17.55, 4.13, 4.33, 1.47), (17.9, 4.47, 4.57, 1.30),
           (18.12, 4.86, 4.98, 1.10), (18.24, 5.28, 5.52, .92), (18.45, 6.10, 6.65, .44)]
    rings = []
    for i, (x, le, z, chord) in enumerate(pts):
        a, b = pts[max(i - 1, 0)], pts[min(i + 1, len(pts) - 1)]
        up = Vector((-(b[2] - a[2]), 0, b[0] - a[0])).normalized()
        if i == 0:
            up = Vector((0, 0, 1))
        rings.append([Vector((side * (x + up.x * h * chord), le + f * chord, z + up.z * h * chord))
                      for f, h in aerofoil(0, 1, .09)])
    loft(f"Winglet_{S}", rings, navy)

    # flap track fairings
    for n, x in enumerate((3.6, 8.3, 11.5), 1):
        le, chord, z, th = wing_at(x)
        y0, y1 = le + .5 * chord, le + chord + .55
        rings = []
        for i in range(21):
            s = i / 20
            r = max(.012, math.sin(math.pi * s ** .8) ** .7)
            c = Vector((side * x, y0 + (y1 - y0) * s, z - th * chord * .42 - .08 - .06 * s))
            rings.append([c + Vector((.13 * r * math.cos(2 * math.pi * k / 20), 0, .2 * r * math.sin(2 * math.pi * k / 20))) for k in range(20)])
        loft(f"Flap_Track_{n}_{S}", rings, wing)

    # wingtip light: red on the aircraft's left, green on its right
    rings = [circle("y", (side * 17.22, 3.86 + dy, 4.25), r, 12) for dy, r in ((-.02, .02), (.06, .075), (.2, .07), (.3, .02))]
    loft(f"Nav_Light_{S}", rings, red if side > 0 else green)

    # horizontal stabiliser and elevator
    def stab(name, x0, x1, cut, mat, changes=()):
        rings = []
        for x in span_stations(x0, x1, changes, .55):
            le = lerp(x, [.4, 6.3], [13.3, 17.2])
            chord = lerp(x, [.4, 5.9, 6.3], [3.7, 1.55, 1.2])
            z = lerp(x, [.4, 6.3], [5.02, 5.55])
            th = lerp(x, [.4, 6.3], [.11, .09])
            a, b = cut(x)
            rings.append([Vector((side * x, le + f * chord, z + h * chord)) for f, h in aerofoil(a, b, th)])
        loft(name, rings, mat)

    stab(f"Stabilizer_{S}", .4, 6.3, lambda x: (0.0, .69 if 1.25 <= x <= 5.95 else 1.0), wing, (1.25, 5.95))
    stab(f"Elevator_{S}", 1.27, 5.93, lambda x: (.705, 1.0), flapm)

# ---------------------------------------------------------------- fin and rudder (own painted texture)
FY0, FZ0, FW, FH = 8.0, 5.0, 11.5, 7.5
fw, fh = 1536, 1024
gy = (FY0 + (np.arange(fw) + .5) / fw * FW)[None, :]
gz = (FZ0 + (np.arange(fh) + .5) / fh * FH)[:, None]
fin_img = np.empty((fh, fw, 3), np.float32)
fin_img[:] = np.float32(NAVY) / 255
rad = np.hypot(gy - 19.6, gz - 5.0)
for r, half, col in ((5.75, .30, ORANGE), (4.95, .12, (92, 160, 232))):
    a = np.clip(0.5 - (np.abs(rad - r) - half) / .015, 0, 1).astype(np.float32)[..., None]
    fin_img += (np.float32(col) / 255 - fin_img) * a
fin_mat = textured("fin_paint", image("fin_color", fin_img, fw, fh))


def fin_part(name, z0, z1, cut, changes=()):
    rings = []
    for z in span_stations(z0, z1, changes, .55):
        le = lerp(z, [5.55, 11.7], [10.7, 16.55])
        chord = lerp(z, [5.55, 11.35, 11.7], [5.6, 2.08, 1.55])
        th = lerp(z, [5.55, 11.7], [.10, .085])
        a, b = cut(z)
        rings.append([Vector((h * chord, le + f * chord, z)) for f, h in aerofoil(a, b, th)])
    o = loft(name, rings, fin_mat)
    layer = o.data.uv_layers.new(name="UVMap")
    for loop in o.data.loops:
        co = o.data.vertices[loop.vertex_index].co
        layer.data[loop.index].uv = ((co.y - FY0) / FW, (co.z - FZ0) / FH)


fin_part("Fin", 5.55, 11.7, lambda z: (0.0, .69 if 5.9 <= z <= 11.3 else 1.0), (5.9, 11.3))
fin_part("Rudder", 5.92, 11.28, lambda z: (.705, 1.0))

rings = []
for z, le, chord in ((5.85, 8.7, 3.6), (6.1, 10.0, 2.4), (6.55, 11.4, 1.3)):
    rings.append([Vector((h * chord, le + f * chord, z)) for f, h in aerofoil(0, 1, .06)])
loft("Fin_Fillet", rings, navy)


# ---------------------------------------------------------------- engines
def revolve(name, ex, ez, prof, mat, n=56, caps=False):
    return loft(name, [circle("y", (ex, -5.6 + dy, ez), r, n) for dy, r in prof], mat, caps=caps)


for side, S in ((1, "L"), (-1, "R")):
    ex, ez = side * 5.75, 1.66
    revolve(f"Engine_Cowl_{S}", ex, ez, [(.3, 1.19), (.8, 1.26), (1.5, 1.275), (2.3, 1.22), (3.0, 1.07), (3.4, .93), (3.4, .89), (2.7, .9)], navy)
    revolve(f"Engine_Lip_{S}", ex, ez, [(.5, .93), (.2, .94), (.06, .975), (0, 1.035), (.02, 1.085), (.1, 1.13), (.3, 1.19)], silver)
    revolve(f"Engine_Duct_{S}", ex, ez, [(.5, .93), (1.2, .945)], duct)
    revolve(f"Engine_Fan_Back_{S}", ex, ez, [(1.12, .944), (1.2, .944)], black, caps=True)
    revolve(f"Engine_Reverser_Seam_{S}", ex, ez, [(2.12, 1.249), (2.15, 1.246)], black)
    revolve(f"Engine_Core_{S}", ex, ez, [(2.7, .84), (3.4, .74), (4.15, .54), (4.15, .46)], steel)
    revolve(f"Engine_Exhaust_Cone_{S}", ex, ez, [(3.7, .36), (4.2, .33), (4.95, .03)], duct, caps=True)
    sp = [(.16, .012), (.24, .11), (.38, .2), (.56, .27), (.76, .31), (1.12, .32)]
    revolve(f"Engine_Spinner_{S}", ex, ez, sp, titanium, caps=True)
    verts, faces = [], []
    for i in range(33):
        s = i / 32
        dy = .19 + .52 * s
        r = lerp(dy, [p[0] for p in sp], [p[1] for p in sp]) + .006
        a, half = s * 2.1 * math.pi, .32 * math.sin(math.pi * s) + .01
        for da in (-half, half):
            verts.append(Vector((ex + r * math.cos(a + da), -5.6 + dy, ez + r * math.sin(a + da))))
        if i:
            faces.append((2 * i - 2, 2 * i - 1, 2 * i + 1, 2 * i))
    make(f"Engine_Spiral_{S}", verts, faces, white)
    for k in range(22):
        base = 2 * math.pi * k / 22
        rings = []
        for j in range(8):
            s = j / 7
            r = .29 + .625 * s
            a = base + side * .28 * s * s
            d = Vector((math.cos(a), 0, math.sin(a)))
            tang = Vector((-d.z, 0, d.x)) * side
            pitch = math.radians(32 + 28 * s)
            chord = tang * math.sin(pitch) + Vector((0, 1, 0)) * math.cos(pitch)
            wdt = .09 + .065 * s
            c = Vector((ex, -5.6 + .78, ez)) + d * r
            nrm = d.cross(chord).normalized() * (.014 - .008 * s)
            rings.append([c + chord * wdt, c + nrm, c - chord * wdt, c - nrm])
        loft(f"Engine_Fan_Blade_{S}_{k + 1}", rings, titanium)
    slab(f"Pylon_{S}", [(-4.45, 2.86), (-2.15, 3.2), (0.45, 3.06), (-0.5, 2.74), (-2.4, 2.45), (-4.3, 2.66)], ex, .13, wing)


# ---------------------------------------------------------------- landing gear
def wheel(name, c, r, w):
    x, y, z = c
    prof = ((-w, .6), (-w * .98, .8), (-w * .84, .94), (-w * .5, 1.0), (w * .5, 1.0), (w * .84, .94), (w * .98, .8), (w, .6))
    loft(name, [circle("x", (x + dx, y, z), r * k, 32) for dx, k in prof], rubber, caps=False)
    tube(name + "_Hub", (x - w * .86, y, z), (x + w * .86, y, z), r * .61, steel, 28)
    tube(name + "_Cap", (x - w * 1.04, y, z), (x + w * 1.04, y, z), r * .2, silver, 16)


tube("Gear_Nose_Strut", (0, -13.4, 2.4), (0, -13.4, 1.15), .14, steel)
tube("Gear_Nose_Piston", (0, -13.4, 1.2), (0, -13.4, .45), .085, chrome)
tube("Gear_Nose_Axle", (-.32, -13.4, .45), (.32, -13.4, .45), .08, steel)
tube("Gear_Nose_Brace", (0, -14.35, 2.2), (0, -13.45, 1.3), .065, steel)
tube("Gear_Nose_Link_A", (0, -13.3, 1.25), (0, -13.05, .9), .035, steel)
tube("Gear_Nose_Link_B", (0, -13.05, .9), (0, -13.32, .58), .035, steel)
for s, S in ((1, "L"), (-1, "R")):
    wheel(f"Gear_Nose_Wheel_{S}", (s * .31, -13.4, .45), .45, .15)
    slab(f"Gear_Nose_Door_{S}", [(-14.35, 2.2), (-13.05, 2.2), (-13.15, 1.55), (-14.2, 1.55)], s * .52, .022, white)

    x, y = s * 3.15, .95
    tube(f"Gear_Main_Strut_{S}", (x, y, 2.9), (x, y, 1.4), .19, steel)
    tube(f"Gear_Main_Piston_{S}", (x, y, 1.45), (x, y, .68), .125, chrome)
    tube(f"Gear_Main_Axle_{S}", (x - .55, y, .68), (x + .55, y, .68), .1, steel)
    tube(f"Gear_Main_Brace_{S}", (s * 1.85, y, 2.45), (x - s * .1, y, 1.55), .08, steel)
    tube(f"Gear_Main_Link_A_{S}", (x, y + .17, 1.5), (x, y + .48, 1.08), .045, steel)
    tube(f"Gear_Main_Link_B_{S}", (x, y + .48, 1.08), (x, y + .14, .74), .045, steel)
    for t, dx in (("A", -.5), ("B", .5)):
        wheel(f"Gear_Main_Wheel_{t}_{S}", (x + dx, y, .68), .68, .25)
    slab(f"Gear_Main_Door_{S}", [(.35, 2.7), (1.55, 2.7), (1.45, 1.5), (.45, 1.5)], x + s * .3, .03, belly)

# antennae and beacon
for n, y in enumerate((-7.8, 2.6), 1):
    slab(f"Antenna_{n}", [(y - .25, 5.98), (y + .25, 5.98), (y + .3, 6.38), (y + .08, 6.38)], 0, .02, white)
loft("Beacon_Top", [circle("z", (0, -1.8, z), r, 14) for z, r in ((5.98, .11), (6.06, .09), (6.11, .02))], red)

# ---------------------------------------------------------------- display scene
make("Floor", [(-400, -400, 0), (400, -400, 0), (400, 400, 0), (-400, 400, 0)], [(0, 1, 2, 3)],
     material("concrete", (138, 142, 148), 0.8), coll=DISPLAY, sharp=0)
make("Taxi_Line", [(-.14, -120, .006), (.14, -120, .006), (.14, 120, .006), (-.14, 120, .006)], [(0, 1, 2, 3)],
     material("taxi_yellow", (222, 176, 42), 0.7), coll=DISPLAY, sharp=0)

to_sun = Vector((0.55, -0.42, 0.72)).normalized()
sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
DISPLAY.objects.link(sun)
sun.data.energy = 2.9
sun.data.angle = math.radians(3)
sun.data.color = (1.0, 0.95, 0.88)
sun.rotation_euler = (-to_sun).to_track_quat("-Z", "Y").to_euler()

scene = bpy.context.scene
world = scene.world or bpy.data.worlds.new("World")
scene.world = world
world.use_nodes = True
nt = world.node_tree
bg = next(n for n in nt.nodes if n.type == "BACKGROUND")
for n in [n for n in nt.nodes if n.type == "TEX_SKY"]:
    nt.nodes.remove(n)
sky = nt.nodes.new("ShaderNodeTexSky")
kinds = [i.identifier for i in sky.bl_rna.properties["sky_type"].enum_items]
sky.sky_type = "HOSEK_WILKIE" if "HOSEK_WILKIE" in kinds else "PREETHAM"
sky.sun_direction = to_sun
sky.turbidity = 2.6
sky.ground_albedo = 0.35
nt.links.new(sky.outputs["Color"], bg.inputs["Color"])
bg.inputs["Strength"].default_value = 1.15

cam = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
DISPLAY.objects.link(cam)
cam.location = (38, -50, 11.5)
cam.data.lens = 66
cam.rotation_euler = (Vector((0, -0.8, 4.5)) - cam.location).to_track_quat("-Z", "Y").to_euler()
scene.camera = cam
scene.render.resolution_x, scene.render.resolution_y = 1920, 1080
try:
    scene.view_settings.view_transform = "Standard"
except TypeError as err:
    print(err)
for attr, val in (("taa_render_samples", 64), ("use_raytracing", True), ("use_shadows", True)):
    if hasattr(scene.eevee, attr):
        setattr(scene.eevee, attr, val)

parts = [o for o in PLANE.objects]
print("parts:", len(parts), "verts:", sum(len(o.data.vertices) for o in parts), "sky:", sky.sky_type)
