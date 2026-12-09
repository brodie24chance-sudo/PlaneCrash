"""Builds a DC-10-30 from scratch. Run inside Blender (it clears the open file's objects).
Nose points to -Y, Z is up, the aircraft's own LEFT side is +X, the ground is Z = 0.
Shapes are measured off a dimensioned three-view; every station below is `d`, metres aft of the nose,
and Blender Y = d - Y_OFF.

Parts that move carry a "motion" custom property (hinge, axis, angle, slide) in Blender space."""
import json
import math
import os

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

BASE = r"C:\UnityProjects\PlaneCrash"
TEXDIR = os.path.join(BASE, "textures_dc10")
os.makedirs(TEXDIR, exist_ok=True)

Y_OFF = 29.0
D_END = 53.4

# ---------------------------------------------------------------- reset
for o in list(bpy.data.objects):
    bpy.data.objects.remove(o, do_unlink=True)
for c in list(bpy.data.collections):
    bpy.data.collections.remove(c)
for group in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.cameras, bpy.data.lights, bpy.data.curves):
    for item in list(group):
        if item.users == 0 and item.name not in ("Render Result", "Viewer Node"):
            group.remove(item)


def collection(name):
    c = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(c)
    return c


PLANE = collection("DC10")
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


WHITE = (236, 236, 232)
BLUEGREY = (92, 108, 134)
GOLD = (190, 160, 108)
RED = (172, 78, 58)

white = material("white", WHITE, 0.22)
belly = material("belly_grey", BLUEGREY, 0.26, 0.25)
wing = material("wing_grey", (166, 174, 186), 0.3, 0.4)
flapm = material("flap_grey", (148, 156, 170), 0.34, 0.4)
silver = material("polished_metal", (212, 216, 222), 0.18, 0.95)
steel = material("gear_steel", (150, 156, 165), 0.38, 0.8)
chrome = material("chrome", (230, 232, 236), 0.08, 1.0)
titanium = material("fan_titanium", (118, 124, 136), 0.28, 0.9)
duct = material("duct_dark", (42, 46, 54), 0.5, 0.4)
black = material("black", (10, 11, 14), 0.6)
rubber = material("tyre_rubber", (24, 25, 28), 0.8)
red = material("nav_red", (235, 30, 25), 0.2, emit=1.5)
green = material("nav_green", (20, 230, 90), 0.2, emit=1.5)
lettering = material("lettering", (40, 46, 62), 0.4)
i_frames = material("Interior_Frames", (150, 158, 92), 0.6, 0.3)
i_lining = material("Interior_Insulation", (214, 208, 192), 0.9)
i_floor = material("Interior_Floor", (58, 62, 74), 0.8, 0.1)
i_seats = material("Interior_Seats", (38, 58, 108), 0.85)
i_panel = material("Interior_Panels", (218, 216, 208), 0.6)
i_well = material("Interior_Well", (104, 112, 98), 0.65, 0.35)
i_cargo = material("Interior_Cargo", (160, 166, 174), 0.45, 0.8)
i_cockpit = material("Interior_Cockpit", (52, 58, 66), 0.65, 0.2)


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


def loft(name, rings, mat, caps=True, closed=True, **kw):
    n = len(rings[0])
    verts = [v for r in rings for v in r]
    faces = []
    for i in range(len(rings) - 1):
        for j in range(n if closed else n - 1):
            a, b = i * n + j, i * n + (j + 1) % n
            faces.append((a, b, b + n, a + n))
    if caps and closed:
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


def tube(name, a, b, r, mat, n=14):
    a, b = Vector(a), Vector(b)
    ax = (b - a).normalized()
    u = ax.orthogonal().normalized()
    v = ax.cross(u)
    ring = lambda p: [p + (u * math.cos(2 * math.pi * k / n) + v * math.sin(2 * math.pi * k / n)) * r for k in range(n)]
    return loft(name, [ring(a), ring(b)], mat)


def slab(name, pts_yz, x, half, mat):
    """Flat plate drawn in side view (d, z) and given a thickness along X."""
    rings = [[Vector((x + s * half, d - Y_OFF, z)) for d, z in pts_yz] for s in (-1, 1)]
    return loft(name, rings, mat)


BOX_FACES = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]


def boxes(name, items, mat):
    """Many boxes in one mesh. Each item: (centre, size, tilt about X in radians)."""
    verts, faces = [], []
    for c, size, tilt in items:
        c = Vector(c)
        rot = Matrix.Rotation(tilt, 3, "X")
        base = len(verts)
        for sx in (-.5, .5):
            for sy in (-.5, .5):
                for sz in (-.5, .5):
                    verts.append(c + rot @ Vector((sx * size[0], sy * size[1], sz * size[2])))
        faces += [tuple(base + i for i in f) for f in BOX_FACES]
    return make(name, verts, faces, mat, sharp=30)


def motion(o, channel, hinge=(0, 0, 0), axis=(1, 0, 0), angle=0.0, slide=(0, 0, 0)):
    o["motion"] = json.dumps({"channel": channel, "hinge": [round(float(v), 4) for v in hinge],
                              "axis": [round(float(v), 5) for v in Vector(axis).normalized()],
                              "angle": angle, "slide": list(slide)})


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
#        d,    top,   belly, half width, widest height
TABLE = [(0.00, 4.56, 4.56, 0.00, 4.56), (0.20, 4.98, 4.14, 0.34, 4.56), (0.40, 5.24, 3.88, 0.58, 4.57),
         (0.70, 5.43, 3.67, 0.82, 4.58), (1.00, 5.62, 3.53, 1.00, 4.60), (1.50, 5.99, 3.31, 1.27, 4.66),
         (2.00, 6.42, 3.13, 1.48, 4.74), (2.50, 6.68, 2.99, 1.65, 4.80), (3.00, 6.93, 2.84, 1.81, 4.84),
         (3.50, 7.12, 2.75, 1.96, 4.87), (4.00, 7.31, 2.66, 2.10, 4.90), (5.00, 7.59, 2.47, 2.35, 4.93),
         (6.00, 7.80, 2.33, 2.55, 4.96), (7.00, 7.92, 2.21, 2.70, 4.98), (8.00, 7.99, 2.14, 2.82, 4.99),
         (10.0, 8.02, 2.03, 2.93, 5.00), (12.0, 8.02, 2.00, 2.99, 5.00), (14.0, 8.02, 1.99, 3.01, 5.00),
         (34.0, 8.01, 1.99, 3.01, 5.00), (36.0, 7.95, 2.00, 2.97, 5.00), (38.0, 7.86, 2.02, 2.88, 5.00),
         (40.0, 7.75, 2.12, 2.74, 5.05), (42.0, 7.63, 2.30, 2.55, 5.15), (44.0, 7.49, 2.55, 2.22, 5.30),
         (46.0, 7.32, 2.95, 1.80, 5.48), (48.0, 7.15, 3.50, 1.35, 5.68), (50.0, 6.92, 4.12, 0.95, 5.82),
         (51.5, 6.68, 4.62, 0.65, 5.88), (52.6, 6.42, 5.10, 0.40, 5.90), (53.4, 6.05, 5.62, 0.12, 5.85)]
_nose = [r for r in TABLE if r[0] <= 10]
_aft = [r for r in TABLE if r[0] >= 10]
NOSE = [pchip([math.sqrt(r[0]) for r in _nose], [r[k] for r in _nose], m1=0) for k in range(1, 5)]
AFT = [pchip([r[0] for r in _aft], [r[k] for r in _aft], m0=0) for k in range(1, 5)]

# the wing-to-body fairing: a flat-bottomed bulge under the wing that holds the main gear
FAIR_W, FAIR_Z, FAIR_H, FAIR_P = 3.55, 3.55, 1.75, 3.0


def profile(d):
    d = np.asarray(d, float)
    return [np.where(d <= 10, NOSE[k](np.sqrt(np.clip(d, 0, None))), AFT[k](d)) for k in range(4)]


def fairing_amount(d):
    d = np.asarray(d, float)
    rise = np.clip((d - 19.0) / 6.5, 0, 1)
    fall = np.clip((41.5 - d) / 6.5, 0, 1)
    smooth = lambda t: t * t * (3 - 2 * t)
    return smooth(rise) * smooth(fall)


def skin_np(d, a):
    """x and z of the outer skin at station d and angle a (radians; -pi/2 is the keel, 0 the left side)."""
    d, a = np.broadcast_arrays(np.asarray(d, float), np.asarray(a, float))
    top, bot, w, zc = profile(d)
    s, c = np.sin(a), np.cos(a)
    x = w * c
    dz = s * np.where(s >= 0, top - zc, zc - bot)
    e = fairing_amount(d)
    r = np.hypot(x, dz)
    need = (e > 0) & (s < -0.02) & (r > 1e-6)
    if np.any(need):
        ux, uz = x[need] / r[need], dz[need] / r[need]
        z0 = zc[need]
        lo, hi = np.zeros(ux.shape), np.full(ux.shape, 10.0)
        for _ in range(34):
            mid = (lo + hi) / 2
            inside = (np.abs(mid * ux / FAIR_W) ** FAIR_P + np.abs((z0 + mid * uz - FAIR_Z) / FAIR_H) ** FAIR_P) < 1
            lo = np.where(inside, mid, lo)
            hi = np.where(inside, hi, mid)
        k = 0.4
        h = np.maximum(k - np.abs(lo - r[need]), 0) / k
        grown = r[need] + (np.maximum(r[need], lo) + h**3 * k / 6 - r[need]) * e[need]
        x = np.array(x)
        dz = np.array(dz)
        x[need] = ux * grown
        dz[need] = uz * grown
    return x, zc + dz


def skin(d, a):
    x, z = skin_np(np.array([d]), np.array([a]))
    return Vector((float(x[0]), d - Y_OFF, float(z[0])))


def skin_normals_np(d, a):
    """Outward unit normals for arrays of (d, a)."""
    d, a = np.broadcast_arrays(np.asarray(d, float), np.asarray(a, float))
    e = 1e-4
    d1, d0 = np.minimum(d + e, D_END), np.maximum(d - e, 0.001)
    x1, z1 = skin_np(d1, a)
    x0, z0 = skin_np(d0, a)
    along = np.stack([x1 - x0, d1 - d0, z1 - z0], axis=-1)
    x1, z1 = skin_np(d, a + e)
    x0, z0 = skin_np(d, a - e)
    around = np.stack([x1 - x0, np.zeros_like(x1), z1 - z0], axis=-1)
    n = np.cross(along, around)
    length = np.linalg.norm(n, axis=-1, keepdims=True)
    return np.where(length > 1e-12, n / np.maximum(length, 1e-12), np.array([0.0, -1.0, 0.0]))


def skin_normal(d, a):
    return Vector(skin_normals_np(np.array([d]), np.array([a]))[0].tolist())


def lower_angle(d, x):
    """Angle on the left lower quadrant where the skin is x metres off the centreline."""
    lo, hi = -math.pi / 2, 0.0
    for _ in range(50):
        mid = (lo + hi) / 2
        if skin(d, mid).x < x:
            lo = mid
        else:
            hi = mid
    return lo


# ---------------------------------------------------------------- wheel well openings (left side; mirrored)
#          name,      d0,   d1,    x0,   x1,  ceiling
OPENINGS = [("Nose", 6.70, 8.85, 0.00, 0.72, 3.55),
            ("NoseAft", 8.85, 9.40, 0.00, 0.72, 3.55),
            ("MainIn", 29.20, 32.80, 0.95, 2.20, 4.65),
            ("MainOut", 29.20, 32.80, 2.20, 3.30, 4.65),
            ("Center", 28.60, 32.40, 0.00, 0.85, 4.05)]
RANGES = {}
for name, d0, d1, x0, x1, ceil in OPENINGS:
    ref = (d0 + d1) / 2
    a0 = -math.pi / 2 if x0 == 0 else lower_angle(ref, x0)
    RANGES[name] = (a0, lower_angle(ref, x1))


def opening_at(d, a):
    """Which gear door, if any, covers this spot: (name, side) with side +1 left, -1 right."""
    for name, d0, d1, x0, x1, ceil in OPENINGS:
        if not d0 < d < d1:
            continue
        lo, hi = RANGES[name]
        if lo < a < hi:
            return name, 1
        if math.pi - hi < a < math.pi - lo:
            return name, -1
    return None


# ---------------------------------------------------------------- painted livery
W, H = 4096, 2048
ds = (np.arange(W) + 0.5) / W * D_END
angs = -math.pi / 2 + (np.arange(H) + 0.5) / H * 2 * math.pi
X = np.empty((H, W), np.float32)
Z = np.empty((H, W), np.float32)
for j0 in range(0, H, 256):
    xx, zz = skin_np(ds[None, :], angs[j0:j0 + 256, None])
    X[j0:j0 + 256] = xx
    Z[j0:j0 + 256] = zz

IMG = np.empty((H, W, 3), np.float32)
IMG[:] = np.float32(WHITE) / 255
ORM = np.zeros((H, W, 3), np.float32)
ORM[..., 1] = 0.22


def cols(d0, d1):
    f = lambda d: int(d / D_END * W)
    return slice(max(0, f(d0)), min(W, f(d1) + 1))


def paint(sd, color, c=slice(None), rough=None, metal=None, mask=None, aa=0.012):
    a = np.clip(0.5 - sd / aa, 0, 1).astype(np.float32)
    if mask is not None:
        a = a * mask
    IMG[:, c] += (np.float32(color) / 255 - IMG[:, c]) * a[..., None]
    if rough is not None:
        ORM[:, c, 1] += (rough - ORM[:, c, 1]) * a
    if metal is not None:
        ORM[:, c, 0] += (metal - ORM[:, c, 0]) * a


def rbox(c, cd, cz, hw, hh, r):
    qd = np.abs(ds[c][None, :] - cd) - (hw - r)
    qz = np.abs(Z[:, c] - cz) - (hh - r)
    return np.hypot(np.maximum(qd, 0), np.maximum(qz, 0)) + np.minimum(np.maximum(qd, qz), 0) - r


def poly(c, pts):
    py, pz = np.broadcast_to(ds[c][None, :], Z[:, c].shape), Z[:, c]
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


# blue-grey underside that lifts towards the tail, with a gold line along its edge
edge = np.interp(ds, [0, 3, 9, 40, 48, D_END], [3.6, 4.0, 4.55, 4.55, 5.3, 6.0])[None, :]
paint(Z - edge, BLUEGREY, rough=0.26, metal=0.25)
paint(np.abs(Z - edge - 0.05) - 0.055, GOLD, rough=0.25, metal=0.6, mask=(ds[None, :] > 0.5).astype(np.float32))

# panel seams
for dl in (3.9, 8.5, 12.4, 16.0, 20.0, 24.0, 28.6, 33.0, 37.0, 41.0, 45.0, 49.0):
    c = cols(dl - .05, dl + .05)
    a = np.clip(0.5 - (np.abs(ds[c] - dl) - 0.007) / 0.008, 0, 1)
    IMG[:, c] *= (1 - 0.15 * a)[None, :, None].astype(np.float32)

GLASS = (30, 46, 70)
FRAME = (122, 132, 146)


def window(cd, cz=5.67, hw=.115, hh=.175):
    c = cols(cd - .3, cd + .3)
    sd = rbox(c, cd, cz, hw, hh, min(hw, hh) * .9)
    paint(sd - .03, (168, 176, 187), c, rough=0.3, metal=0.7)
    paint(sd, GLASS, c, rough=0.05, metal=0.45)
    paint(np.maximum(sd + .035, cz + .02 - Z[:, c]), (66, 94, 130), c, aa=0.06)


for first, last in ((6.70, 13.85), (17.30, 26.30), (28.45, 42.10)):
    count = int(round((last - first) / 0.52)) + 1
    for i in range(count):
        window(first + (last - first) * i / (count - 1))

# four passenger doors a side
for cd, hw in ((5.08, .47), (15.05, .50), (27.30, .52), (43.35, .54)):
    c = cols(cd - .9, cd + .9)
    paint(np.abs(rbox(c, cd, 5.63, hw, .98, .16)) - .02, FRAME, c)
    window(cd, 6.15, .08, .11)
    paint(rbox(c, cd + .18, 5.45, .11, .028, .026), (70, 78, 92), c, metal=0.6)

# lower hold doors, right side only
for cd, cz, hw, hh in ((19.0, 3.25, 1.35, .92), (39.9, 3.45, 1.0, .85)):
    c = cols(cd - 1.8, cd + 1.8)
    paint(np.abs(rbox(c, cd, cz, hw, hh, .2)) - .018, (190, 196, 208), c, mask=(X[:, c] < 0))

# flight deck glazing: three panes a side, as (d, height) in side view
c = cols(0.9, 3.8)
panes = [[(1.31, 5.76), (1.92, 6.31), (2.02, 6.25), (1.71, 5.81)],
         [(1.74, 5.81), (2.04, 6.28), (2.57, 6.35), (2.13, 5.56)],
         [(2.21, 5.53), (2.63, 6.37), (3.27, 6.37), (3.23, 5.52)]]
for p in panes:
    sd = poly(c, p)
    paint(sd - .06, (22, 26, 34), c, rough=0.18, metal=0.2)
for p in panes:
    paint(np.maximum(poly(c, p), .03 - np.abs(X[:, c])), (46, 70, 102), c, rough=0.04, metal=0.6)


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
    tex.extension = "EXTEND"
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


paint_mat = textured("fuselage_paint", image("dc10_fuselage_color", IMG, W, H),
                     image("dc10_fuselage_metal_rough", ORM, W, H, data=True))


# ---------------------------------------------------------------- fuselage mesh, with real gear openings
def station_list():
    exact = [8.5, 16.0, 24.0, 33.0, 41.0] + [v for o in OPENINGS for v in o[1:3]]
    s = [r * r for r in np.linspace(0.17, math.sqrt(10), 52)]
    s += list(np.arange(10.4, 41.0, 0.42)) + list(np.arange(41.0, D_END - 0.1, 0.34)) + [D_END]
    s = [v for v in s if all(abs(v - e) > 0.13 for e in exact)]
    return sorted(set(round(float(v), 4) for v in s + exact))


def angle_list():
    edges = []
    for lo, hi in RANGES.values():
        edges += [lo, hi, math.pi - hi, math.pi - lo]
    base = [-math.pi / 2 + 2 * math.pi * j / 96 for j in range(96)]
    base = [a for a in base if all(abs(a - e) > math.radians(0.9) for e in edges)]
    out = []
    for a in sorted(base + edges):
        if not out or a - out[-1] > 1e-3:
            out.append(a)
    return out


STATIONS = station_list()
ANGLES = angle_list()
NA = len(ANGLES)
_gx, _gz = skin_np(np.array(STATIONS)[:, None], np.array(ANGLES)[None, :])
GRID = [[Vector((float(_gx[i, j]), STATIONS[i] - Y_OFF, float(_gz[i, j]))) for j in range(NA)] for i in range(len(STATIONS))]
_gn = skin_normals_np(np.array(STATIONS)[:, None], np.array(ANGLES)[None, :])
NORMALS = [[Vector(_gn[i, j].tolist()) for j in range(NA)] for i in range(len(STATIONS))]


def skin_piece(name, cells, mat, cap_nose=False):
    index, verts, normals, faces, uvs = {}, [], [], [], []

    def vert(i, j):
        key = (i, j % NA)
        if key not in index:
            index[key] = len(verts)
            verts.append(GRID[key[0]][key[1]])
            normals.append(NORMALS[key[0]][key[1]])
        return index[key]

    def uv(i, j):
        a = ANGLES[j % NA] + (2 * math.pi if j >= NA else 0)
        return (STATIONS[i] / D_END, (a + math.pi / 2) / (2 * math.pi))

    for i, j in cells:
        faces.append((vert(i, j), vert(i + 1, j), vert(i + 1, j + 1), vert(i, j + 1)))
        uvs.append([uv(i, j), uv(i + 1, j), uv(i + 1, j + 1), uv(i, j + 1)])
    if cap_nose:
        faces.append(tuple(vert(0, j) for j in range(NA)))
        uvs.append([(0.0, uv(0, j)[1]) for j in range(NA)])
    o = make(name, verts, faces, mat, recalc=False, sharp=0)
    layer = o.data.uv_layers.new(name="UVMap")
    for p, fu in zip(o.data.polygons, uvs):
        for li, t in zip(p.loop_indices, fu):
            layer.data[li].uv = t
    o.data.normals_split_custom_set_from_vertices(normals)
    return o


SECTIONS = [("Fuselage_Nose", 0.0, 8.5), ("Fuselage_Cabin_1", 8.5, 16.0), ("Fuselage_Cabin_2", 16.0, 24.0),
            ("Fuselage_Cabin_3", 24.0, 33.0), ("Fuselage_Cabin_4", 33.0, 41.0), ("Fuselage_Tail_Cone", 41.0, D_END)]
shell = {name: [] for name, _, _ in SECTIONS}
doors = {}
for i in range(len(STATIONS) - 1):
    dm = (STATIONS[i] + STATIONS[i + 1]) / 2
    for j in range(NA):
        am = (ANGLES[j] + ANGLES[(j + 1) % NA] + (2 * math.pi if j == NA - 1 else 0)) / 2
        door = opening_at(dm, am)
        if door:
            doors.setdefault(door, []).append((i, j))
        else:
            shell[next(n for n, a, b in SECTIONS if a <= dm < b)].append((i, j))
for name, a, b in SECTIONS:
    skin_piece(name, shell[name], paint_mat, cap_nose=a == 0.0)

# gear doors: the exact pieces of skin that were cut out, hinged on one edge
#            hinge at which x, how far it opens (degrees, for the left side)
DOOR_HINGE = {"Nose": (0.72, -86), "NoseAft": (0.72, -80), "MainIn": (0.95, 76), "MainOut": (3.30, -68), "Center": (0.85, -78)}
LEG_OF = {"Nose": "nose", "NoseAft": "nose", "MainIn": "main", "MainOut": "main", "Center": "center"}
for (kind, side), cells in doors.items():
    S = "L" if side > 0 else "R"
    o = skin_piece(f"GearDoor_{kind}_{S}", cells, paint_mat)
    op = next(v for v in OPENINGS if v[0] == kind)
    hx, ang = DOOR_HINGE[kind]
    mid = (op[1] + op[2]) / 2
    hz = skin(mid, lower_angle(mid, hx)).z
    leg = LEG_OF[kind] + ("_" + S if kind.startswith("Main") else "")
    # "door:" doors only open while the leg travels; the small aft nose doors stay open with the leg down
    channel = "legdoor:" if kind == "NoseAft" else "door:"
    motion(o, channel + leg, (side * hx, mid - Y_OFF, hz), (0, 1, 0), side * ang)

# the wells behind the openings: walls up to a roof, with ribs and pipes
for kind, d0, d1, x0, x1, ceil in OPENINGS:
    if kind in ("MainOut", "NoseAft"):
        continue
    if kind == "MainIn":
        x1 = 3.30
    if kind == "Nose":
        d1 = 9.40
    for side in (1, -1):
        S = "L" if side > 0 else "R"
        if x0 == 0 and side < 0:
            continue
        lo_x, hi_x = (-x1, x1) if x0 == 0 else sorted((side * x0, side * x1))
        xs = list(np.linspace(lo_x, hi_x, 9))
        dd = list(np.linspace(d0, d1, 10))
        floor_z = lambda d, x: skin(d, lower_angle(d, abs(x))).z + 0.012
        ring = [(d0, x) for x in xs] + [(d, hi_x) for d in dd[1:]] + [(d1, x) for x in reversed(xs[:-1])] + [(d, lo_x) for d in reversed(dd[1:-1])]
        roof_z = lambda x: float(np.interp(abs(x), [2.45, 3.30], [ceil, 3.92])) if kind == "MainIn" else ceil
        wall = [[Vector((x, d - Y_OFF, floor_z(d, x))) for d, x in ring], [Vector((x, d - Y_OFF, roof_z(x))) for d, x in ring]]
        loft(f"Interior_Well_{kind}_{S}", wall, i_well, caps=False, sharp=25)
        loft(f"Interior_Well_{kind}_Roof_{S}", [[Vector((x, d - Y_OFF, roof_z(x))) for x in xs] for d in dd], i_well, closed=False, sharp=25)
        for n, d in enumerate(np.linspace(d0 + .25, d1 - .25, 4)):
            rib_lo, rib_hi = max(lo_x, -2.45), min(hi_x, 2.45)
            boxes(f"Interior_Well_{kind}_Rib_{n}_{S}", [(((rib_lo + rib_hi) / 2, d - Y_OFF, ceil - .07), (rib_hi - rib_lo - .04, .08, .13), 0)], i_frames)
        for n, f in enumerate((.18, .34, .8)):
            x = lo_x + (hi_x - lo_x) * f
            tube(f"Interior_Well_{kind}_Pipe_{n}_{S}", (x, d0 + .05 - Y_OFF, ceil - .19), (x, d1 - .05 - Y_OFF, ceil - .19), .03 + .012 * n, steel, 8)

# APU exhaust
tail_end = skin(D_END, math.pi / 2).z / 2 + skin(D_END, -math.pi / 2).z / 2
loft("APU_Ring", [circle("y", (0, D_END - Y_OFF - .02, tail_end), .2), circle("y", (0, D_END - Y_OFF + .16, tail_end), .15)], silver, caps=False)
loft("APU_Hole", [circle("y", (0, D_END - Y_OFF + .02, tail_end), .148), circle("y", (0, D_END - Y_OFF + .03, tail_end), .148)], black)


# ---------------------------------------------------------------- wing
def half_thickness(x, t):
    return 5 * t * (.2969 * math.sqrt(max(x, 0)) - .126 * x - .3516 * x**2 + .2843 * x**3 - .1015 * x**4)


def camber(x, c=.014):
    return c * 4 * x * (1 - x)


wing_le = lambda s: float(np.interp(s, [2.0, 3.4, 25.2], [21.26, 22.36, 39.40]))
wing_te = lambda s: float(np.interp(s, [2.0, 3.4, 9.5, 25.2], [33.93, 34.11, 35.00, 42.35]))
wing_z = lambda s: 3.45 + (s - 5) * .083
wing_t = lambda s: float(np.interp(s, [2.0, 9.5, 25.2], [.118, .100, .090]))
slat_chord = lambda s: float(np.interp(s, [3.4, 15, 23, 25.2], [1.43, 1.13, .90, .80]))


def wing_point(side, s, f, upper, drop=0.0):
    le, te = wing_le(s), wing_te(s)
    chord = te - le
    h = camber(f) + (1 if upper else -1) * half_thickness(max(f, 6e-4), wing_t(s))
    return Vector((side * s, le + f * chord - Y_OFF, wing_z(s) + h * chord - drop))


#            name,         span from, to,  hinge d at each end
TRAILING = [("Flap_Inner", 3.05, 7.35, 31.90, 32.55), ("Aileron_Inner", 7.45, 9.90, 32.62, 33.42),
            ("Flap_Outer", 10.00, 17.35, 33.62, 37.12), ("Aileron_Outer", 17.55, 23.60, 37.42, 40.72)]
SLATS = [(3.40, 5.55), (5.60, 7.72), (8.66, 11.36), (11.40, 14.10), (14.14, 16.84), (16.88, 19.58), (19.62, 22.32), (22.36, 25.05)]
SPOILERS = [(3.80, 5.35), (5.45, 7.00), (10.60, 11.82), (11.88, 13.10), (13.16, 14.38), (14.80, 16.02), (16.08, 17.28)]
SPOILER_CHORD = .78


HINGE_S = [v for _, a, b, _, _ in TRAILING for v in (a, b)]
HINGE_D = [v for _, _, _, da, db in TRAILING for v in (da, db)]


def hinge_d(s):
    if HINGE_S[0] <= s <= HINGE_S[-1]:
        return float(np.interp(s, HINGE_S, HINGE_D))
    return None


def slatted(s):
    """Slats run the whole leading edge apart from the root and the engine pylon."""
    return SLATS[0][0] <= s <= SLATS[1][1] or SLATS[2][0] <= s <= SLATS[-1][1]


def box_section(side, s):
    """Cross-section of the fixed wing: slat cut in front, flap cut behind, spoiler recess on top."""
    le, te = wing_le(s), wing_te(s)
    chord = te - le
    a = slat_chord(s) / chord if slatted(s) else 0.0
    h = hinge_d(s)
    b = (h - le) / chord if h else 1.0
    spoiled = h and any(p <= s <= q for p, q in SPOILERS)
    sp0 = (h - SPOILER_CHORD - le) / chord if spoiled else a + .6 * (b - a)
    sp1 = b - .02 / chord if spoiled else a + .8 * (b - a)
    drop = .075 if spoiled else 0.0
    front = [(a + (sp0 - .001 - a) * (1 - math.cos(math.pi / 2 * i / 9)), 0.0) for i in range(10)]
    middle = [(sp0, drop), ((sp0 + sp1) / 2, drop), (sp1, drop)]
    back = [(sp1 + .001, 0.0), ((sp1 + b) / 2, 0.0), (b, 0.0)]
    upper = front + middle + back
    lower = [(f, 0.0) for f, _ in upper]
    return ([wing_point(side, s, f, True, d) for f, d in reversed(upper)]
            + [wing_point(side, s, f, False) for f, _ in lower])


def section(side, s, f0, f1, n=9):
    fs = [f0 + (f1 - f0) * (1 - math.cos(math.pi * i / n)) / 2 for i in range(n + 1)]
    return [wing_point(side, s, f, True) for f in reversed(fs)] + [wing_point(side, s, f, False) for f in fs]


def span_stations(a, b, changes=(), step=0.8):
    n = max(1, int(math.ceil((b - a) / step)))
    s = {round(a + (b - a) * i / n, 4) for i in range(n + 1)}
    for x in changes:
        if a < x < b:
            s.update((round(x - .006, 4), round(x + .006, 4)))
    return sorted(s)


CHANGES = [v for s in SLATS for v in s] + [v for t in TRAILING for v in t[1:3]] + [v for s in SPOILERS for v in s] + [9.5]

for side, S in ((1, "L"), (-1, "R")):
    for name, a, b in (("Wing_Inner", 2.2, 9.5), ("Wing_Mid", 9.5, 17.45), ("Wing_Outer", 17.45, 25.2)):
        loft(f"{name}_{S}", [box_section(side, s) for s in span_stations(a, b, CHANGES)], wing, sharp=32)

    for n, (a, b) in enumerate(SLATS, 1):
        rings = [section(side, s, 0.0, slat_chord(s) / (wing_te(s) - wing_le(s)) - .004) for s in span_stations(a, b)]
        o = loft(f"Slat_{n}_{S}", rings, silver)
        p, q = wing_point(side, a, 0, True), wing_point(side, b, 0, True)
        axis = (q - p) if side > 0 else (p - q)
        motion(o, "slat", (p + q) / 2, axis, 19.0, (0, -.62, -.28))

    for name, a, b, da, db in TRAILING:
        rings = [section(side, s, (hinge_d(s) - wing_le(s)) / (wing_te(s) - wing_le(s)) + .003, 1.0, 7) for s in span_stations(a + .004, b - .004)]
        o = loft(f"{name}_{S}", rings, flapm)
        p = Vector((side * a, da - Y_OFF, wing_z(a)))
        q = Vector((side * b, db - Y_OFF, wing_z(b)))
        axis = (q - p) if side > 0 else (p - q)
        if name.startswith("Flap"):
            motion(o, "flap", (p + q) / 2, axis, -38.0, (0, .95, -.28))
        else:
            motion(o, "aileron_" + S, (p + q) / 2, axis, 20.0)

    for n, (a, b) in enumerate(SPOILERS, 1):
        rings = []
        for s in span_stations(a + .012, b - .012):
            le, chord = wing_le(s), wing_te(s) - wing_le(s)
            fs = [(hinge_d(s) - SPOILER_CHORD + (SPOILER_CHORD - .03) * i / 4 - le) / chord for i in range(5)]
            top = [wing_point(side, s, f, True, -.006) for f in fs]
            rings.append(list(reversed(top)) + [v - Vector((0, 0, .05)) for v in top])
        o = loft(f"Spoiler_{n}_{S}", rings, flapm, sharp=30)
        p, q = rings[0][4], rings[-1][4]
        axis = (q - p) if side > 0 else (p - q)
        motion(o, "spoiler", (p + q) / 2, axis, 55.0)

    # flap track fairings
    for n, x in enumerate((5.3, 12.0, 15.7), 1):
        h = hinge_d(x)
        y0, y1 = h - 2.6, wing_te(x) + .75
        rings = []
        for i in range(17):
            t = i / 16
            r = max(.012, math.sin(math.pi * t ** .8) ** .7)
            c = Vector((side * x, y0 + (y1 - y0) * t - Y_OFF, wing_z(x) - .34 - .24 * t + .12 * (1 - t)))
            rings.append([c + Vector((.19 * r * math.cos(2 * math.pi * k / 14), 0, .27 * r * math.sin(2 * math.pi * k / 14))) for k in range(14)])
        loft(f"Wing_Fairing_{n}_{S}", rings, wing)

    # wingtip light: red on the aircraft's left, green on its right
    tip = wing_point(side, 25.2, .08, True)
    rings = [circle("y", (side * 25.22, tip.y + dy, wing_z(25.2)), r, 10) for dy, r in ((-.05, .02), (.05, .085), (.25, .075), (.4, .02))]
    loft(f"Nav_Light_{S}", rings, red if side > 0 else green)


# ---------------------------------------------------------------- horizontal tail
stab_le = lambda s: 46.19 + (s - 3.4) * .806
stab_te = lambda s: 52.37 + (s - 3.4) * .342
stab_hinge = lambda s: 50.68 + (s - 3.4) * .454
stab_z = lambda s: 5.45 + (s - 1.5) * .172
ELEVATORS = [("Elevator_In", 1.75, 6.40), ("Elevator_Out", 6.50, 10.55)]


def stab_section(side, s, d0, d1, n=9):
    le, chord = stab_le(s), stab_te(s) - stab_le(s)
    t = float(np.interp(s, [.5, 10.85], [.10, .085]))
    f0, f1 = (d0 - le) / chord, (d1 - le) / chord
    fs = [f0 + (f1 - f0) * (1 - math.cos(math.pi * i / n)) / 2 for i in range(n + 1)]
    pt = lambda f, u: Vector((side * s, le + f * chord - Y_OFF, stab_z(s) + u * half_thickness(max(f, 6e-4), t) * chord))
    return [pt(f, 1) for f in reversed(fs)] + [pt(f, -1) for f in fs]


for side, S in ((1, "L"), (-1, "R")):
    elevator_span = lambda s: any(a <= s <= b for _, a, b in ELEVATORS)
    marks = [v for e in ELEVATORS for v in e[1:]]
    loft(f"Stabilizer_{S}", [stab_section(side, s, stab_le(s), stab_hinge(s) if elevator_span(s) else stab_te(s))
                             for s in span_stations(.5, 10.85, marks, .7)], wing)
    for name, a, b in ELEVATORS:
        o = loft(f"{name}_{S}", [stab_section(side, s, stab_hinge(s) + .02, stab_te(s), 6) for s in span_stations(a + .004, b - .004, step=.7)], flapm)
        p = Vector((side * a, stab_hinge(a) - Y_OFF, stab_z(a)))
        q = Vector((side * b, stab_hinge(b) - Y_OFF, stab_z(b)))
        motion(o, "elevator_" + S, (p + q) / 2, (q - p) if side > 0 else (p - q), 24.0)

# ---------------------------------------------------------------- fin and two-part rudder (own painted texture)
fin_le = lambda z: 46.6 + (z - 11.0) * .98
fin_te = lambda z: 52.7 + (z - 11.05) * .496
fin_hinge = lambda z: fin_te(z) - float(np.interp(z, [10.9, 17.2], [1.75, 1.05]))
RUDDERS = [("Rudder_Lower", 11.12, 14.32), ("Rudder_Upper", 14.42, 17.22)]

FD0, FZ0, FW, FH = 44.0, 9.5, 13.0, 8.5
fw, fh = 1536, 1024
gd = (FD0 + (np.arange(fw) + .5) / fw * FW)[None, :]
gz = (FZ0 + (np.arange(fh) + .5) / fh * FH)[:, None]
fin_img = np.empty((fh, fw, 3), np.float32)
fin_img[:] = np.float32(WHITE) / 255
for z0, z1, col in ((15.35, 16.45, RED), (15.12, 15.24, GOLD)):
    a = np.clip(0.5 - (np.maximum(z0 - gz, gz - z1)) / .015, 0, 1).astype(np.float32)
    a = np.broadcast_to(a, (fh, fw))[..., None]
    fin_img += (np.float32(col) / 255 - fin_img) * a
fin_mat = textured("fin_paint", image("dc10_fin_color", fin_img.astype(np.float32), fw, fh))


def fin_section(z, d0, d1, n=9):
    le, chord = fin_le(z), fin_te(z) - fin_le(z)
    t = float(np.interp(z, [10.3, 17.45], [.105, .082]))
    f0, f1 = (d0 - le) / chord, (d1 - le) / chord
    fs = [f0 + (f1 - f0) * (1 - math.cos(math.pi * i / n)) / 2 for i in range(n + 1)]
    pt = lambda f, u: Vector((u * half_thickness(max(f, 6e-4), t) * chord, le + f * chord - Y_OFF, z))
    return [pt(f, 1) for f in reversed(fs)] + [pt(f, -1) for f in fs]


def fin_uv(o):
    layer = o.data.uv_layers.new(name="UVMap")
    for loop in o.data.loops:
        co = o.data.vertices[loop.vertex_index].co
        layer.data[loop.index].uv = ((co.y + Y_OFF - FD0) / FW, (co.z - FZ0) / FH)


rudder_span = lambda z: any(a <= z <= b for _, a, b in RUDDERS)
marks = [v for r in RUDDERS for v in r[1:]]
rings = [fin_section(z, fin_le(z), fin_hinge(z) if rudder_span(z) else fin_te(z)) for z in span_stations(10.3, 17.25, marks, .6)]
rings.append(fin_section(17.45, fin_le(17.45) + .35, fin_te(17.45) - .15))
fin_uv(loft("Fin", rings, fin_mat))
for name, a, b in RUDDERS:
    o = loft(name, [fin_section(z, fin_hinge(z) + .02, fin_te(z), 6) for z in span_stations(a, b, step=.6)], fin_mat)
    fin_uv(o)
    p = Vector((0, fin_hinge(a) - Y_OFF, a))
    q = Vector((0, fin_hinge(b) - Y_OFF, b))
    motion(o, "rudder", (p + q) / 2, q - p, 24.0)


# ---------------------------------------------------------------- engines
def revolve(name, origin, axis, prof, mat, n=48, caps=False):
    axis = axis.normalized()
    u = Vector((1, 0, 0))
    v = axis.cross(u).normalized()
    ring = lambda dy, r: [origin + axis * dy + (u * math.cos(2 * math.pi * k / n) + v * math.sin(2 * math.pi * k / n)) * r for k in range(n)]
    return loft(name, [ring(dy, r) for dy, r in prof], mat, caps=caps)


def fan(S, origin, axis, tip):
    """CF6: 38 titanium blades on a spinner with the usual white swirl."""
    axis = axis.normalized()
    u = Vector((1, 0, 0))
    v = axis.cross(u).normalized()
    sp = [(.42, .012), (.52, .12), (.68, .22), (.88, .30), (1.18, .35)]
    centre = origin + axis * 1.0
    objs = [revolve(f"Engine_Spinner_{S}", origin, axis, sp, titanium, caps=True)]
    verts, faces = [], []
    for i in range(29):
        s = i / 28
        dy = .46 + .5 * s
        r = float(np.interp(dy, [p[0] for p in sp], [p[1] for p in sp])) + .007
        a, half = s * 2.1 * math.pi, .30 * math.sin(math.pi * s) + .01
        for da in (-half, half):
            verts.append(origin + axis * dy + (u * math.cos(a + da) + v * math.sin(a + da)) * r)
        if i:
            faces.append((2 * i - 2, 2 * i - 1, 2 * i + 1, 2 * i))
    objs.append(make(f"Engine_Spiral_{S}", verts, faces, white))
    for k in range(38):
        base = 2 * math.pi * k / 38
        rings = []
        for j in range(6):
            s = j / 5
            r = .33 + (tip - .33) * s
            a = base + .3 * s * s
            radial = u * math.cos(a) + v * math.sin(a)
            tangent = axis.cross(radial)
            pitch = math.radians(30 + 32 * s)
            chord = tangent * math.sin(pitch) + axis * math.cos(pitch)
            width = .055 + .045 * s
            c = centre + radial * r
            nrm = radial.cross(chord).normalized() * (.012 - .007 * s)
            rings.append([c + chord * width, c + nrm, c - chord * width, c - nrm])
        objs.append(loft(f"Engine_Fan_Blade_{S}_{k + 1}", rings, titanium))
    for o in objs:
        motion(o, "fan_" + S, centre, axis, 360.0)


for side, S in ((1, "L"), (-1, "R")):
    origin = Vector((side * 8.17, 20.8 - Y_OFF, 1.95))
    axis = Vector((0, 1, 0))
    revolve(f"Engine_Cowl_{S}", origin, axis, [(.36, 1.36), (.9, 1.43), (1.8, 1.44), (2.8, 1.38), (3.9, 1.24), (4.9, 1.05), (4.9, .99), (4.1, 1.01)], white)
    revolve(f"Engine_Lip_{S}", origin, axis, [(.58, 1.08), (.22, 1.10), (.06, 1.14), (0, 1.20), (.02, 1.26), (.13, 1.32), (.36, 1.36)], silver)
    revolve(f"Engine_Duct_{S}", origin, axis, [(.58, 1.08), (1.28, 1.10)], duct)
    revolve(f"Engine_Fan_Back_{S}", origin, axis, [(1.2, 1.099), (1.28, 1.099)], black, caps=True)
    revolve(f"Engine_Reverser_Seam_{S}", origin, axis, [(2.95, 1.368), (3.0, 1.363)], black)
    revolve(f"Engine_Core_{S}", origin, axis, [(4.1, .92), (4.9, .83), (6.0, .60), (6.0, .52)], steel)
    revolve(f"Engine_Exhaust_Cone_{S}", origin, axis, [(5.3, .42), (6.0, .38), (6.9, .04)], duct, caps=True)
    fan(S, origin, axis, 1.07)
    slab(f"Pylon_{S}", [(22.1, 3.30), (24.4, 3.62), (26.2, 3.80), (29.9, 3.55), (28.7, 3.18), (26.3, 2.92), (23.0, 3.10)], side * 8.17, .17, wing)

# number two, straight through the base of the fin
tail_origin = Vector((0, 42.9 - Y_OFF, 9.55))
tail_axis = Vector((0, 52.3 - 42.9, 9.05 - 9.55)).normalized()
revolve("Engine_Cowl_C", tail_origin, tail_axis, [(.45, 1.47), (2.0, 1.51), (5.0, 1.49), (7.5, 1.43), (9.4, 1.36), (9.4, 1.30), (8.6, 1.31)], white)
revolve("Engine_Lip_C", tail_origin, tail_axis, [(.62, 1.11), (.24, 1.13), (.06, 1.18), (0, 1.26), (.02, 1.33), (.15, 1.41), (.45, 1.47)], silver)
revolve("Engine_Duct_C", tail_origin, tail_axis, [(.62, 1.11), (1.32, 1.12)], duct)
revolve("Engine_Fan_Back_C", tail_origin, tail_axis, [(1.24, 1.119), (1.32, 1.119)], black, caps=True)
revolve("Engine_Reverser_Seam_C", tail_origin, tail_axis, [(6.4, 1.468), (6.45, 1.466)], black)
revolve("Engine_Core_C", tail_origin, tail_axis, [(8.6, 1.12), (9.6, .98), (11.5, .66), (11.5, .57)], steel)
revolve("Engine_Exhaust_Cone_C", tail_origin, tail_axis, [(10.7, .47), (11.5, .42), (12.7, .04)], duct, caps=True)
fan("C", tail_origin, tail_axis, 1.09)

# the "banjo" that carries it on the fuselage roof
rings = []
for i in range(25):
    t = i / 24
    d = 43.7 + 7.9 * t
    low = skin(d, math.pi / 2).z - .35
    high = 9.55 - .5 * (d - 42.9) / 9.4 - 1.30
    half = .62 * max(.05, math.sin(math.pi * min(max(t, .03), .97)) ** .35)
    rings.append([Vector((half, d - Y_OFF, low)), Vector((half * .75, d - Y_OFF, (low + high) / 2)), Vector((half * .9, d - Y_OFF, high)),
                  Vector((-half * .9, d - Y_OFF, high)), Vector((-half * .75, d - Y_OFF, (low + high) / 2)), Vector((-half, d - Y_OFF, low))])
loft("Pylon_C", rings, white)


# "DC-10" wrapped onto both sides of the tail nacelle
def nacelle_letters(side):
    curve = bpy.data.curves.new("txt", "FONT")
    curve.body = "DC-10"
    curve.size = .92
    curve.align_x = "CENTER"
    curve.align_y = "CENTER"
    curve.offset = .008
    temp = bpy.data.objects.new("txt", curve)
    PLANE.objects.link(temp)
    me = bpy.data.meshes.new_from_object(temp.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    bpy.data.objects.remove(temp)
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.subdivide_edges(bm, edges=[e for e in bm.edges if e.calc_length() > .12], cuts=2, use_grid_fill=True)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    verts, faces = [], []
    bm.verts.index_update()
    for v in bm.verts:
        along = 8.0 + side * v.co.x * .9          # reads left to right from either side
        radius = 1.50
        phi = v.co.y / radius
        centre = tail_origin + tail_axis * along
        verts.append(centre + Vector((side * radius * math.cos(phi), 0, radius * math.sin(phi))))
    for f in bm.faces:
        faces.append(tuple(v.index for v in f.verts))
    bm.free()
    bpy.data.meshes.remove(me)
    make(f"Engine_Letters_C_{'L' if side > 0 else 'R'}", verts, faces, lettering, recalc=False, sharp=0)


for side in (1, -1):
    nacelle_letters(side)


# ---------------------------------------------------------------- landing gear
def wheel(name, c, r, w):
    x, y, z = c
    prof = ((-w, .6), (-w * .98, .8), (-w * .84, .94), (-w * .5, 1.0), (w * .5, 1.0), (w * .84, .94), (w * .98, .8), (w, .6))
    return [loft(name, [circle("x", (x + dx, y, z), r * k, 24) for dx, k in prof], rubber, caps=False),
            tube(name + "_Hub", (x - w * .86, y, z), (x + w * .86, y, z), r * .6, steel, 20),
            tube(name + "_Cap", (x - w * 1.05, y, z), (x + w * 1.05, y, z), r * .2, silver, 12)]


LEGS = {}


def leg_motion(leg, pivot, axis, angle, objs, slide=(0, 0, 0)):
    LEGS[leg] = {"pivot": pivot, "axis": axis, "angle": angle, "slide": slide}
    for o in objs:
        motion(o, "gear:" + leg, pivot, axis, angle, slide)


def stowed_door(name, side, pivot, axis, angle, slide, s_range, d_range, mat):
    """The plate that rides on a main leg: drawn where it has to end up (flush under the wing),
    then swung back to where it hangs with the leg down."""
    h = Vector(pivot)
    back = Matrix.Rotation(-math.radians(angle), 3, Vector(axis))

    def under(s, d):
        le, chord = wing_le(s), wing_te(s) - wing_le(s)
        return wing_point(side, s, (d - le) / chord, False)

    rings = []
    for s in np.linspace(*s_range, 5):
        top = [under(float(s), d) + Vector((0, 0, -.012)) for d in d_range]
        ring = [top[0], top[1], top[1] + Vector((0, 0, -.05)), top[0] + Vector((0, 0, -.05))]
        rings.append([h + back @ (v - Vector(slide) - h) for v in ring])
    return loft(name, rings, mat, sharp=30)


# nose: folds forward
y = 9.1 - Y_OFF
objs = [tube("Gear_Nose_Strut", (0, y, 2.6), (0, y, 1.25), .17, steel),
        tube("Gear_Nose_Piston", (0, y, 1.3), (0, y, .55), .105, chrome),
        tube("Gear_Nose_Axle", (-.42, y, .55), (.42, y, .55), .09, steel),
        tube("Gear_Nose_Link_A", (0, y + .12, 1.35), (0, y + .42, 1.0), .045, steel),
        tube("Gear_Nose_Link_B", (0, y + .42, 1.0), (0, y + .1, .66), .045, steel),
        boxes("Gear_Nose_Plate", [((0, y + .3, 1.82), (.58, .045, .82), 0)], white)]
for side, S in ((1, "L"), (-1, "R")):
    objs += wheel(f"Gear_Nose_Wheel_{S}", (side * .33, y, .55), .55, .19)
leg_motion("nose", (0, y, 2.6), (1, 0, 0), -101.0, objs)

# mains: four wheels on a bogie, fold inboard
for side, S in ((1, "L"), (-1, "R")):
    x, y = side * 5.33, 31.0 - Y_OFF
    objs = [tube(f"Gear_Main_Strut_{S}", (x, y, 3.25), (x, y, 1.65), .23, steel),
            tube(f"Gear_Main_Piston_{S}", (x, y, 1.7), (x, y, .72), .15, chrome),
            tube(f"Gear_Main_Bogie_{S}", (x, y - .95, .66), (x, y + .95, .66), .13, steel),
            tube(f"Gear_Main_Brace_{S}", (x - side * .1, y, 1.9), (x - side * .55, y, 3.1), .09, steel),
            tube(f"Gear_Main_Link_A_{S}", (x, y + .2, 1.85), (x, y + .55, 1.35), .055, steel),
            tube(f"Gear_Main_Link_B_{S}", (x, y + .55, 1.35), (x, y + .16, .82), .055, steel)]
    pivot, slide = (x, y, 3.25), (-side * .24, 0, .13)
    objs.append(stowed_door(f"Gear_Main_Door_{S}", side, pivot, (0, 1, 0), side * 99.0, slide, (3.62, 4.95), (30.35, 31.65), belly))
    for t, dy in (("A", -.82), ("B", .82)):
        objs.append(tube(f"Gear_Main_Axle_{t}_{S}", (x - .70, y + dy, .66), (x + .70, y + dy, .66), .1, steel))
        for n, dx in (("1", -.62), ("2", .62)):
            objs += wheel(f"Gear_Main_Wheel_{t}{n}_{S}", (x + dx, y + dy, .66), .66, .25)
    leg_motion("main_" + S, pivot, (0, 1, 0), side * 99.0, objs, slide)

# the -30's extra centre leg: folds forward into the keel
y = 31.8 - Y_OFF
objs = [tube("Gear_Center_Strut", (0, y, 3.05), (0, y, 1.55), .2, steel),
        tube("Gear_Center_Piston", (0, y, 1.6), (0, y, .66), .13, chrome),
        tube("Gear_Center_Axle", (-.78, y, .66), (.78, y, .66), .1, steel),
        tube("Gear_Center_Brace", (0, y - .15, 1.7), (0, y - 1.05, 2.6), .08, steel)]
for side, S in ((1, "L"), (-1, "R")):
    objs += wheel(f"Gear_Center_Wheel_{S}", (side * .66, y, .66), .66, .25)
leg_motion("center", (0, y, 3.05), (1, 0, 0), -96.0, objs)

# antennae and beacons
for n, d in enumerate((11.5, 22.0), 1):
    slab(f"Antenna_{n}", [(d - .28, 7.98), (d + .28, 7.98), (d + .34, 8.46), (d + .1, 8.46)], 0, .022, white)
loft("Beacon_Top", [circle("z", (0, 18.0 - Y_OFF, z), r, 12) for z, r in ((7.98, .12), (8.07, .1), (8.13, .02))], red)

# ---------------------------------------------------------------- inside: cabin, flight deck, hold
FLOOR = 4.62


def inner_half(d, z, margin=.16):
    top, bot, w, zc = (float(v) for v in profile(d))
    h = (top - zc) if z >= zc else (zc - bot)
    k = 1 - ((z - zc) / h) ** 2 if h > 1e-6 else 0
    return max(w * math.sqrt(max(k, 0)) - margin, .05)


def floor_strip(name, d0, d1, z, mat, margin=.18, thick=.07):
    rings = []
    for d in np.linspace(d0, d1, max(2, int((d1 - d0) / .5) + 1)):
        h = inner_half(float(d), z, margin)
        xs = np.linspace(-h, h, 9)
        rings.append([Vector((x, d - Y_OFF, z)) for x in xs] + [Vector((x, d - Y_OFF, z - thick)) for x in reversed(xs)])
    return loft(name, rings, mat, sharp=40)


floor_strip("Interior_Floor", 4.35, 44.6, FLOOR, i_floor)

# wall and ceiling lining
rings = []
for d in np.arange(4.4, 44.8, .65):
    row = []
    for k in range(23):
        a = math.radians(-4 + 188 * k / 22)
        row.append(skin(float(d), a) - skin_normal(float(d), a) * .15)
    rings.append(row)
loft("Interior_Insulation", rings, i_lining, closed=False, recalc=False, sharp=0)


def sweep_ring(name, d, inner, outer, width, mat):
    """A structural frame following the skin, left open where a wheel well breaks through."""
    segments, run = [], []
    for k in range(65):
        a = -math.pi / 2 + 2 * math.pi * k / 64
        if opening_at(d, a) or opening_at(d, a + .06) or opening_at(d, a - .06):
            if len(run) > 1:
                segments.append(run)
            run = []
            continue
        p, n = skin(d, a), skin_normal(d, a)
        run.append([p - n * outer + Vector((0, -width, 0)), p - n * outer + Vector((0, width, 0)),
                    p - n * inner + Vector((0, width, 0)), p - n * inner + Vector((0, -width, 0))])
    if len(run) > 1:
        segments.append(run)
    for i, seg in enumerate(segments):
        loft(f"{name}_{i}", seg, mat, sharp=30)


for n, d in enumerate(np.arange(3.2, 49.0, 1.5)):
    sweep_ring(f"Interior_Frames_{n}", float(d), .135, .05, .045, i_frames)
for n in range(16):
    a = -math.pi / 2 + 2 * math.pi * (n + .5) / 16
    rows, runs = [], []
    for d in np.arange(3.2, 49.0, .75):
        d = float(d)
        if opening_at(d, a) or opening_at(d + .4, a) or opening_at(d - .4, a):
            if len(rows) > 1:
                runs.append(rows)
            rows = []
            continue
        p, nrm = skin(d, a), skin_normal(d, a)
        side_way = nrm.cross(Vector((0, 1, 0))).normalized() * .025
        rows.append([p - nrm * .03 + side_way, p - nrm * .03 - side_way, p - nrm * .08 - side_way, p - nrm * .08 + side_way])
    if len(rows) > 1:
        runs.append(rows)
    for i, seg in enumerate(runs):
        loft(f"Interior_Frames_Stringer_{n}_{i}", seg, i_frames, sharp=30)

# seats: first class 2-2-2 forward, economy 2-5-2 behind, twin aisle throughout
seats = []


def seat(x, d, wide, depth=.46):
    y = d - Y_OFF
    if abs(x) + wide / 2 > inner_half(d, FLOOR + 1.2, .13):       # the cabin narrows: drop the seat
        return
    seats.append(((x, y, FLOOR + .42), (wide, depth, .13), 0))
    seats.append(((x, y + depth / 2 + .02, FLOOR + .82), (wide, .13, .74), -.14))
    seats.append(((x, y, FLOOR + .19), (wide * .7, depth * .6, .34), 0))


DOOR_ZONES = (5.08, 15.05, 27.3, 43.35)
d = 7.3
while d < 13.6:
    for x in (-2.35, -1.68, -.36, .36, 1.68, 2.35):
        seat(x, d, .58, .52)
    d += 1.05
d = 16.4
while d < 42.2:
    if all(abs(d - z) > .95 for z in DOOR_ZONES):
        for x in (-2.44, -1.95, -.96, -.48, 0, .48, .96, 1.95, 2.44):
            seat(x, d, .45)
    d += .86
boxes("Interior_Seats", seats, i_seats)

# overhead bins: one run down each wall, one down the middle
bins = []
for d in np.arange(7.0, 42.0, 2.0):
    if all(abs(d + 1 - z) > 1.2 for z in DOOR_ZONES):
        x = min(inner_half(float(d), 6.8, .16), inner_half(float(d) + 2, 6.8, .16)) - .29
        for side in (-1, 1):
            bins.append(((side * x, d + 1 - Y_OFF, 6.55), (.56, 1.92, .42), 0))
        bins.append(((0, d + 1 - Y_OFF, 6.74), (1.3, 1.92, .42), 0))
boxes("Interior_Panels_Bins", bins, i_panel)

# galleys, lavatories and cabin dividers beside the doors
blocks = []
for d, xs, size in ((4.65, (-1.1, 1.1), (.75, .48, 1.8)), (14.2, (0,), (2.1, .75, 2.15)), (26.3, (0,), (2.3, .9, 2.15)),
                    (28.4, (0,), (2.3, .75, 2.15)), (43.9, (-.85, .85), (1.05, .9, 1.85))):
    for x in xs:
        blocks.append(((x, d - Y_OFF, FLOOR + size[2] / 2), size, 0))
boxes("Interior_Panels_Galleys", blocks, i_panel)

# flight deck: two pilots, and the flight engineer's station on the right wall
DECK = 4.78
floor_strip("Interior_Cockpit_Floor", 1.85, 4.35, DECK, i_cockpit, .14, .06)
kit = []
for x in (.52, -.52):
    kit += [((x, 2.85 - Y_OFF, DECK + .46), (.52, .5, .14), 0), ((x, 3.13 - Y_OFF, DECK + .92), (.52, .14, .84), -.12),
            ((x, 2.85 - Y_OFF, DECK + .2), (.2, .3, .38), 0), ((x, 2.35 - Y_OFF, DECK + .55), (.05, .05, .6), .5),
            ((x, 2.22 - Y_OFF, DECK + .86), (.34, .05, .16), 0)]
kit += [((-.55, 3.75 - Y_OFF, DECK + .46), (.5, .5, .14), 0), ((-.27, 3.75 - Y_OFF, DECK + .92), (.13, .5, .84), 0),
        ((-.55, 3.75 - Y_OFF, DECK + .2), (.3, .2, .38), 0)]
boxes("Interior_Seats_Crew", kit, i_seats)
panels = [((0, 2.03 - Y_OFF, DECK + .62), (2.05, .14, .5), .18), ((0, 2.1 - Y_OFF, DECK + .93), (2.15, .34, .09), 0),
          ((0, 2.65 - Y_OFF, DECK + .3), (.36, .9, .55), 0), ((0, 2.8 - Y_OFF, 6.40), (.7, .6, .08), -.2),
          ((-1.34, 3.72 - Y_OFF, DECK + .85), (.14, 1.0, 1.2), 0), ((-1.12, 3.72 - Y_OFF, DECK + .5), (.36, .95, .07), 0)]
for i, x in enumerate((-.07, 0, .07)):
    panels.append(((x, 2.52 - Y_OFF, DECK + .68), (.045, .07, .22), -.4))
boxes("Interior_Cockpit_Panels", panels, i_cockpit)
boxes("Interior_Panels_Cockpit_Wall", [((-.9, 4.32 - Y_OFF, DECK + .9), (1.14, .08, 1.8), 0),
                                      ((.9, 4.32 - Y_OFF, DECK + .9), (1.14, .08, 1.8), 0)], i_panel)
screens = [((x, 2.11 - Y_OFF, DECK + .66 + dz), (.17, .02, .15), .18) for x in (-.72, -.5, -.18, .02, .22, .5, .72) for dz in (-.09, .1)]
screens += [((-1.26, y - Y_OFF, DECK + z), (.02, .16, .14), 0) for y in (3.35, 3.58, 3.81, 4.04) for z in (.65, .9, 1.15, 1.34)]
boxes("Interior_Cockpit_Gauges", screens, black)

# lower hold: floor and LD3 containers fore and aft of the wing
pods = []
for d0, d1 in ((10.6, 21.8), (35.2, 40.6)):
    floor_strip(f"Interior_Floor_Hold_{int(d0)}", d0, d1, 2.72, i_floor, .24)
    d = d0 + .85
    while d < d1 - .7:
        for x in (-.8, .8):
            pods.append(((x, d - Y_OFF, 3.52), (1.52, 1.45, 1.52), 0))
        d += 1.62
boxes("Interior_Cargo", pods, i_cargo)


# ---------------------------------------------------------------- posing and checks
def pose(gear=1.0, doors=0.0, flaps=0.0, slats=0.0, spoilers=0.0, aileron=0.0, elevator=0.0, rudder=0.0):
    """gear 1 = down, 0 = up. doors 1 = open. The rest 0..1 (ailerons etc. -1..1)."""
    for o in PLANE.objects:
        if "motion" not in o:
            continue
        m = json.loads(o["motion"])
        ch = m["channel"]
        if ch.startswith("gear:"):
            k = 1.0 - gear
        elif ch.startswith("door:"):
            k = doors
        elif ch.startswith("legdoor:"):
            k = min(1.0, gear * 4)
        elif ch == "flap":
            k = flaps
        elif ch == "slat":
            k = slats
        elif ch == "spoiler":
            k = spoilers
        elif ch.startswith("aileron"):
            k = aileron * (1 if ch.endswith("L") else -1)
        elif ch.startswith("elevator"):
            k = elevator
        elif ch == "rudder":
            k = rudder
        else:
            k = 0.0
        h = Vector(m["hinge"])
        o.matrix_world = (Matrix.Translation(Vector(m["slide"]) * k) @ Matrix.Translation(h)
                          @ Matrix.Rotation(math.radians(m["angle"]) * k, 4, Vector(m["axis"])) @ Matrix.Translation(-h))
    bpy.context.view_layer.update()


def stowed_check():
    """With the gear up, which gear parts poke out through the skin, and by how much?"""
    pose(gear=0.0)
    out = {}
    for o in PLANE.objects:
        if not o.name.startswith("Gear_"):
            continue
        for v in o.data.vertices:
            p = o.matrix_world @ v.co
            d = p.y + Y_OFF
            zc = float(profile(d)[3])
            a = math.atan2(p.z - zc, p.x)
            # search the skin for the point in the same direction from the centre
            angles = np.linspace(a - .5, a + .5, 201)
            xs, zs = skin_np(np.full(angles.shape, d), angles)
            k = int(np.argmin(np.abs(np.arctan2(zs - zc, xs) - a)))
            poke = math.hypot(p.x, p.z - zc) - math.hypot(float(xs[k]), float(zs[k]) - zc)
            s = abs(p.x)
            if poke > 0 and s > 2.2:                      # hidden inside the wing counts as stowed
                f = (d - wing_le(s)) / (wing_te(s) - wing_le(s))
                if 0 < f < 1:
                    low, high = wing_point(1, s, f, False).z, wing_point(1, s, f, True).z
                    poke = min(poke, max(low - p.z, p.z - high, 0))
            if poke > out.get(o.name, 0.02):
                out[o.name] = poke
    pose()
    return out


def interior_check():
    """Which inside parts stick out through the skin, and by how much?"""
    out = {}
    for o in PLANE.objects:
        if not o.name.startswith("Interior_") or o.name.startswith(("Interior_Well", "Interior_Insulation")):
            continue
        co = np.array([v.co[:] for v in o.data.vertices])
        mids = np.array([(co[e.vertices[0]] + co[e.vertices[1]]) / 2 for e in o.data.edges])
        pts = np.concatenate([co, mids])
        for x, y, z in pts:
            d = y + Y_OFF
            zc = float(profile(d)[3])
            a = math.atan2(z - zc, x)
            angles = np.linspace(a - .5, a + .5, 101)
            xs, zs = skin_np(np.full(angles.shape, d), angles)
            k = int(np.argmin(np.abs(np.angle(np.exp(1j * (np.arctan2(zs - zc, xs) - a))))))
            poke = math.hypot(x, z - zc) - math.hypot(float(xs[k]), float(zs[k]) - zc)
            if poke > out.get(o.name, 0.0):
                out[o.name] = poke
    return out


# ---------------------------------------------------------------- display scene
make("Floor", [(-600, -600, 0), (600, -600, 0), (600, 600, 0), (-600, 600, 0)], [(0, 1, 2, 3)],
     material("concrete", (138, 142, 148), 0.8), coll=DISPLAY, sharp=0)
make("Taxi_Line", [(-.18, -160, .006), (.18, -160, .006), (.18, 160, .006), (-.18, 160, .006)], [(0, 1, 2, 3)],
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
cam.data.lens = 60
scene.camera = cam
scene.render.resolution_x, scene.render.resolution_y = 1920, 1080
if hasattr(scene.render.image_settings, "media_type"):
    scene.render.image_settings.media_type = "IMAGE"
scene.render.image_settings.file_format = "PNG"
try:
    scene.view_settings.view_transform = "Standard"
except TypeError as err:
    print(err)
for attr, val in (("taa_render_samples", 48), ("use_raytracing", True), ("use_shadows", True)):
    if hasattr(scene.eevee, attr):
        setattr(scene.eevee, attr, val)


def cutaway(on):
    """Display only: slice the left-hand top off the body so the inside shows."""
    names = [o.name for o in PLANE.objects if o.name.startswith(("Fuselage_", "Interior_Insulation", "Interior_Frames"))]
    for name in names:
        o = bpy.data.objects[name]
        cut = bpy.data.objects.get("CUT_" + name)
        if cut:
            bpy.data.objects.remove(cut, do_unlink=True)
        o.hide_render = o.hide_viewport = False
        if not on:
            continue
        cut = o.copy()
        cut.data = o.data.copy()
        cut.name = "CUT_" + name
        DISPLAY.objects.link(cut)
        bm = bmesh.new()
        bm.from_mesh(cut.data)
        gone = [f for f in bm.faces if f.calc_center_median().x > 0.15 and f.calc_center_median().z > 4.0]
        bmesh.ops.delete(bm, geom=gone, context="FACES")
        bm.to_mesh(cut.data)
        bm.free()
        o.hide_render = o.hide_viewport = True


def shoot(path, eye, target, lens=60):
    cam.location = Vector(eye)
    cam.data.lens = lens
    cam.rotation_euler = (Vector(target) - Vector(eye)).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


parts = [o for o in PLANE.objects]
print("parts:", len(parts), "verts:", sum(len(o.data.vertices) for o in parts))
