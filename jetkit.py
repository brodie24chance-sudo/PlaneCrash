"""The parts of a jet airliner builder shared by build_dc8.py and build_comet.py (cut down from build_dc10.py).

A builder sets NAME, Y_OFF and D_END, then exec's this file into its own namespace, so every function here
reads the builder's globals. Nose points to -Y, Z is up, the aircraft's own LEFT side is +X, ground Z = 0.
`d` is metres aft of the nose; Blender Y = d - Y_OFF. Moving parts carry a "motion" custom property."""
import json
import math
import os

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

BASE = r"C:\UnityProjects\PlaneCrash"
TEXDIR = os.path.join(BASE, "textures_" + NAME)
os.makedirs(TEXDIR, exist_ok=True)

# ---------------------------------------------------------------- reset
assert bpy.data.filepath.endswith(NAME + ".blend"), "open " + NAME + ".blend first: the build clears every object"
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


PLANE = collection(NAME.upper())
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


silver = material("polished_metal", (212, 216, 222), 0.18, 0.95)
steel = material("gear_steel", (150, 156, 165), 0.38, 0.8)
chrome = material("chrome", (230, 232, 236), 0.08, 1.0)
titanium = material("fan_titanium", (118, 124, 136), 0.28, 0.9)
duct = material("duct_dark", (42, 46, 54), 0.5, 0.4)
black = material("black", (10, 11, 14), 0.6)
rubber = material("tyre_rubber", (24, 25, 28), 0.8)
red = material("nav_red", (235, 30, 25), 0.2, emit=1.5)
green = material("nav_green", (20, 230, 90), 0.2, emit=1.5)
i_frames = material("Interior_Frames", (150, 158, 92), 0.6, 0.3)
i_lining = material("Interior_Insulation", (214, 208, 192), 0.9)
i_floor = material("Interior_Floor", (58, 62, 74), 0.8, 0.1)
i_seats = material("Interior_Seats", (38, 58, 108), 0.85)
i_panel = material("Interior_Panels", (218, 216, 208), 0.6)
i_well = material("Interior_Well", (104, 112, 98), 0.65, 0.35)
i_cargo = material("Interior_Cargo", (160, 166, 174), 0.45, 0.8)
i_cockpit = material("Interior_Cockpit", (52, 58, 66), 0.65, 0.2)


# ---------------------------------------------------------------- mesh helpers
def make(name, verts, faces, mat, coll=None, recalc=True, sharp=38):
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
    (coll or PLANE).objects.link(o)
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
def fuselage_shape(table, split, fair_span, fair_shape):
    """table rows: d, top, belly, half width, widest height. Must match the numbers in the game's skeleton."""
    global NOSE, AFT, SPLIT, FAIR_SPAN, FAIR_SHAPE
    SPLIT, FAIR_SPAN, FAIR_SHAPE = split, fair_span, fair_shape
    nose = [r for r in table if r[0] <= split]
    aft = [r for r in table if r[0] >= split]
    NOSE = [pchip([math.sqrt(r[0]) for r in nose], [r[k] for r in nose], m1=0) for k in range(1, 5)]
    AFT = [pchip([r[0] for r in aft], [r[k] for r in aft], m0=0) for k in range(1, 5)]


def profile(d):
    d = np.asarray(d, float)
    return [np.where(d <= SPLIT, NOSE[k](np.sqrt(np.clip(d, 0, None))), AFT[k](d)) for k in range(4)]


def fairing_amount(d):
    d = np.asarray(d, float)
    smooth = lambda t: t * t * (3 - 2 * t)
    rise = np.clip((d - FAIR_SPAN[0]) / (FAIR_SPAN[1] - FAIR_SPAN[0]), 0, 1)
    fall = np.clip((FAIR_SPAN[3] - d) / (FAIR_SPAN[3] - FAIR_SPAN[2]), 0, 1)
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
        fw, fz, fh = FAIR_SHAPE
        ux, uz = x[need] / r[need], dz[need] / r[need]
        z0 = zc[need]
        lo, hi = np.zeros(ux.shape), np.full(ux.shape, 10.0)
        for _ in range(34):
            mid = (lo + hi) / 2
            inside = (np.abs(mid * ux / fw) ** 3.0 + np.abs((z0 + mid * uz - fz) / fh) ** 3.0) < 1
            lo = np.where(inside, mid, lo)
            hi = np.where(inside, hi, mid)
        k = 0.3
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
OPENINGS, RANGES = [], {}


def openings(rows):
    """rows: name, d0, d1, x0, x1, ceiling."""
    OPENINGS[:] = rows
    RANGES.clear()
    for name, d0, d1, x0, x1, ceil in rows:
        ref = (d0 + d1) / 2
        a0 = -math.pi / 2 if x0 == 0 else lower_angle(ref, x0)
        RANGES[name] = (a0, lower_angle(ref, x1))


def opening_at(d, a):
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
class Livery:
    """A picture of the fuselage skin, laid out as station (across) by angle round the body (up)."""

    def __init__(self, base, rough, metal=0.0, w=4096, h=2048):
        self.w, self.h = w, h
        self.ds = (np.arange(w) + 0.5) / w * D_END
        angs = -math.pi / 2 + (np.arange(h) + 0.5) / h * 2 * math.pi
        self.X = np.empty((h, w), np.float32)
        self.Z = np.empty((h, w), np.float32)
        for j0 in range(0, h, 256):
            xx, zz = skin_np(self.ds[None, :], angs[j0:j0 + 256, None])
            self.X[j0:j0 + 256] = xx
            self.Z[j0:j0 + 256] = zz
        self.img = np.empty((h, w, 3), np.float32)
        self.img[:] = np.float32(base) / 255
        self.orm = np.zeros((h, w, 3), np.float32)
        self.orm[..., 0] = metal
        self.orm[..., 1] = rough

    def cols(self, d0, d1):
        f = lambda d: int(d / D_END * self.w)
        return slice(max(0, f(d0)), min(self.w, f(d1) + 1))

    def paint(self, sd, color, c=slice(None), rough=None, metal=None, mask=None, aa=0.012):
        a = np.clip(0.5 - sd / aa, 0, 1).astype(np.float32)
        if mask is not None:
            a = a * mask
        a = np.broadcast_to(a, self.img[:, c].shape[:2])
        self.img[:, c] += (np.float32(color) / 255 - self.img[:, c]) * a[..., None]
        if rough is not None:
            self.orm[:, c, 1] += (rough - self.orm[:, c, 1]) * a
        if metal is not None:
            self.orm[:, c, 0] += (metal - self.orm[:, c, 0]) * a

    def rbox(self, c, cd, cz, hw, hh, r):
        qd = np.abs(self.ds[c][None, :] - cd) - (hw - r)
        qz = np.abs(self.Z[:, c] - cz) - (hh - r)
        return np.hypot(np.maximum(qd, 0), np.maximum(qz, 0)) + np.minimum(np.maximum(qd, qz), 0) - r

    def poly(self, c, pts):
        py, pz = np.broadcast_to(self.ds[c][None, :], self.Z[:, c].shape), self.Z[:, c]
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

    def words(self, text, d, z, tall, color, weight=.14, **kw):
        """Lettering centred at (d, z) that reads the right way from either side."""
        wide = text_width(text, tall)
        c = self.cols(d - wide / 2 - .3, d + wide / 2 + .3)
        for side in (1, -1):
            u = (self.ds[c][None, :] - d) * side
            sd = text_sd(text, np.broadcast_to(u, self.Z[:, c].shape), self.Z[:, c] - z, tall, weight)
            self.paint(sd, color, c, mask=(self.X[:, c] * side > 0), **kw)


# a stroke font just big enough for the markings: letters on a 4 wide, 6 tall grid
STROKES = {
    "A": [(0, 0, 0, 4), (0, 4, 2, 6), (2, 6, 4, 4), (4, 4, 4, 0), (0, 2.4, 4, 2.4)],
    "B": [(0, 0, 0, 6), (0, 6, 3, 6), (3, 6, 4, 5), (4, 5, 3, 3.2), (3, 3.2, 0, 3.2), (3, 3.2, 4, 1.8), (4, 1.8, 3, 0), (3, 0, 0, 0)],
    "C": [(4, 5, 3, 6), (3, 6, 1, 6), (1, 6, 0, 5), (0, 5, 0, 1), (0, 1, 1, 0), (1, 0, 3, 0), (3, 0, 4, 1)],
    "D": [(0, 0, 0, 6), (0, 6, 2.6, 6), (2.6, 6, 4, 4.4), (4, 4.4, 4, 1.6), (4, 1.6, 2.6, 0), (2.6, 0, 0, 0)],
    "E": [(4, 6, 0, 6), (0, 6, 0, 0), (0, 0, 4, 0), (0, 3, 3, 3)],
    "G": [(4, 5, 3, 6), (3, 6, 1, 6), (1, 6, 0, 5), (0, 5, 0, 1), (0, 1, 1, 0), (1, 0, 3, 0), (3, 0, 4, 1), (4, 1, 4, 2.8), (4, 2.8, 2.4, 2.8)],
    "H": [(0, 0, 0, 6), (4, 0, 4, 6), (0, 3, 4, 3)],
    "I": [(2, 0, 2, 6), (.8, 0, 3.2, 0), (.8, 6, 3.2, 6)],
    "L": [(0, 6, 0, 0), (0, 0, 4, 0)],
    "M": [(0, 0, 0, 6), (0, 6, 2, 3), (2, 3, 4, 6), (4, 6, 4, 0)],
    "N": [(0, 0, 0, 6), (0, 6, 4, 0), (4, 0, 4, 6)],
    "O": [(1, 0, 3, 0), (3, 0, 4, 1), (4, 1, 4, 5), (4, 5, 3, 6), (3, 6, 1, 6), (1, 6, 0, 5), (0, 5, 0, 1), (0, 1, 1, 0)],
    "S": [(4, 5, 3, 6), (3, 6, 1, 6), (1, 6, 0, 5), (0, 5, 0, 4), (0, 4, 1, 3.1), (1, 3.1, 3, 2.9), (3, 2.9, 4, 2), (4, 2, 4, 1), (4, 1, 3, 0), (3, 0, 1, 0), (1, 0, 0, 1)],
    "T": [(0, 6, 4, 6), (2, 6, 2, 0)],
    "V": [(0, 6, 2, 0), (2, 0, 4, 6)],
    "1": [(2, 0, 2, 6), (2, 6, .8, 4.8), (.8, 0, 3.2, 0)],
    "7": [(0, 6, 4, 6), (4, 6, 1.4, 0)],
    "8": [(1, 0, 3, 0), (3, 0, 4, 1), (4, 1, 4, 2.2), (4, 2.2, 3, 3.1), (3, 3.1, 1, 3.1), (1, 3.1, 0, 2.2), (0, 2.2, 0, 1), (0, 1, 1, 0),
          (1, 3.1, 0, 4), (0, 4, 0, 5), (0, 5, 1, 6), (1, 6, 3, 6), (3, 6, 4, 5), (4, 5, 4, 4), (4, 4, 3, 3.1)],
    "9": [(4, 3, 1, 3), (1, 3, 0, 4), (0, 4, 0, 5), (0, 5, 1, 6), (1, 6, 3, 6), (3, 6, 4, 5), (4, 5, 4, 1), (4, 1, 3, 0), (3, 0, 1, 0)],
    "-": [(.6, 3, 3.4, 3)],
    " ": [],
}


def text_width(text, tall):
    return (len(text) * 5.6 - 1.6) * tall / 6


def text_sd(text, u, v, tall, weight=.14):
    """Signed distance to the strokes of `text`, centred on u = v = 0. weight: stroke width over height."""
    k = tall / 6
    left = -text_width(text, tall) / 2
    best = np.full(u.shape, 1e9, np.float32)
    for i, ch in enumerate(text):
        x0 = left + i * 5.6 * k
        for ax, ay, bx, by in STROKES[ch]:
            px, py = u - (x0 + ax * k), v - (ay * k - tall / 2)
            ex, ey = (bx - ax) * k, (by - ay) * k
            h = np.clip((px * ex + py * ey) / (ex * ex + ey * ey), 0, 1)
            best = np.minimum(best, np.hypot(px - ex * h, py - ey * h).astype(np.float32))
    return best - tall * weight / 2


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


# ---------------------------------------------------------------- fuselage mesh, with real gear openings
def fuselage_mesh(paint_mat, sections, door_hinge, leg_of, step=0.42, aft=36.0):
    """sections: (name, d0, d1). door_hinge: kind -> (hinge x, degrees). leg_of: kind -> leg name."""
    exact = [a for _, a, _ in sections[1:]] + [v for o in OPENINGS for v in o[1:3]]
    first = sections[0][2]
    s = [r * r for r in np.linspace(0.17, math.sqrt(first), 48)]
    s += list(np.arange(first + step, aft, step)) + list(np.arange(aft, D_END - 0.1, 0.34)) + [D_END]
    s = [v for v in s if all(abs(v - e) > 0.13 for e in exact)]
    stations = sorted(set(round(float(v), 4) for v in s + exact))

    edges = []
    for lo, hi in RANGES.values():
        edges += [lo, hi, math.pi - hi, math.pi - lo]
    base = [-math.pi / 2 + 2 * math.pi * j / 80 for j in range(80)]
    base = [a for a in base if all(abs(a - e) > math.radians(1.0) for e in edges)]
    angles = []
    for a in sorted(base + edges):
        if not angles or a - angles[-1] > 1e-3:
            angles.append(a)
    na = len(angles)

    gx, gz = skin_np(np.array(stations)[:, None], np.array(angles)[None, :])
    grid = [[Vector((float(gx[i, j]), stations[i] - Y_OFF, float(gz[i, j]))) for j in range(na)] for i in range(len(stations))]
    gn = skin_normals_np(np.array(stations)[:, None], np.array(angles)[None, :])
    normals_all = [[Vector(gn[i, j].tolist()) for j in range(na)] for i in range(len(stations))]

    def skin_piece(name, cells, mat, cap_nose=False):
        index, verts, normals, faces, uvs = {}, [], [], [], []

        def vert(i, j):
            key = (i, j % na)
            if key not in index:
                index[key] = len(verts)
                verts.append(grid[key[0]][key[1]])
                normals.append(normals_all[key[0]][key[1]])
            return index[key]

        def uv(i, j):
            a = angles[j % na] + (2 * math.pi if j >= na else 0)
            return (stations[i] / D_END, (a + math.pi / 2) / (2 * math.pi))

        for i, j in cells:
            faces.append((vert(i, j), vert(i + 1, j), vert(i + 1, j + 1), vert(i, j + 1)))
            uvs.append([uv(i, j), uv(i + 1, j), uv(i + 1, j + 1), uv(i, j + 1)])
        if cap_nose:
            faces.append(tuple(vert(0, j) for j in range(na)))
            uvs.append([(0.0, uv(0, j)[1]) for j in range(na)])
        o = make(name, verts, faces, mat, recalc=False, sharp=0)
        layer = o.data.uv_layers.new(name="UVMap")
        for p, fu in zip(o.data.polygons, uvs):
            for li, t in zip(p.loop_indices, fu):
                layer.data[li].uv = t
        o.data.normals_split_custom_set_from_vertices(normals)
        return o

    shell = {name: [] for name, _, _ in sections}
    doors = {}
    for i in range(len(stations) - 1):
        dm = (stations[i] + stations[i + 1]) / 2
        for j in range(na):
            am = (angles[j] + angles[(j + 1) % na] + (2 * math.pi if j == na - 1 else 0)) / 2
            door = opening_at(dm, am)
            if door:
                doors.setdefault(door, []).append((i, j))
            else:
                shell[next(n for n, a, b in sections if a <= dm < b)].append((i, j))
    for name, a, b in sections:
        skin_piece(name, shell[name], paint_mat, cap_nose=a == 0.0)

    for (kind, side), cells in doors.items():
        S = "L" if side > 0 else "R"
        o = skin_piece(f"GearDoor_{kind}_{S}", cells, paint_mat)
        op = next(v for v in OPENINGS if v[0] == kind)
        hx, ang = door_hinge[kind]
        mid = (op[1] + op[2]) / 2
        hz = skin(mid, lower_angle(mid, hx)).z
        leg = leg_of[kind] + ("_" + S if leg_of[kind] == "main" else "")
        motion(o, "door:" + leg, (side * hx, mid - Y_OFF, hz), (0, 1, 0), side * ang)

    # the wells behind the openings: walls up to a roof, with ribs and pipes
    for kind, d0, d1, x0, x1, ceil in OPENINGS:
        for side in (1, -1):
            S = "L" if side > 0 else "R"
            if x0 == 0 and side < 0:
                continue
            lo_x, hi_x = (-x1, x1) if x0 == 0 else sorted((side * x0, side * x1))
            xs = list(np.linspace(lo_x, hi_x, 7))
            dd = list(np.linspace(d0, d1, 8))
            floor_z = lambda d, x: skin(d, lower_angle(d, abs(x))).z + 0.012
            ring = [(d0, x) for x in xs] + [(d, hi_x) for d in dd[1:]] + [(d1, x) for x in reversed(xs[:-1])] + [(d, lo_x) for d in reversed(dd[1:-1])]
            wall = [[Vector((x, d - Y_OFF, floor_z(d, x))) for d, x in ring], [Vector((x, d - Y_OFF, ceil)) for d, x in ring]]
            loft(f"Interior_Well_{kind}_{S}", wall, i_well, caps=False, sharp=25)
            loft(f"Interior_Well_{kind}_Roof_{S}", [[Vector((x, d - Y_OFF, ceil)) for x in xs] for d in dd], i_well, closed=False, sharp=25)
            for n, d in enumerate(np.linspace(d0 + .25, d1 - .25, 3)):
                boxes(f"Interior_Well_{kind}_Rib_{n}_{S}", [(((lo_x + hi_x) / 2, d - Y_OFF, ceil - .07), (hi_x - lo_x - .04, .07, .12), 0)], i_frames)
            for n, f in enumerate((.2, .8)):
                x = lo_x + (hi_x - lo_x) * f
                tube(f"Interior_Well_{kind}_Pipe_{n}_{S}", (x, d0 + .05 - Y_OFF, ceil - .18), (x, d1 - .05 - Y_OFF, ceil - .18), .028 + .012 * n, steel, 8)


# ---------------------------------------------------------------- wing
def half_thickness(x, t):
    return 5 * t * (.2969 * math.sqrt(max(x, 0)) - .126 * x - .3516 * x**2 + .2843 * x**3 - .1015 * x**4)


def wing_point(side, s, f, upper, drop=0.0):
    le, te = wing_le(s), wing_te(s)
    chord = te - le
    h = .014 * 4 * f * (1 - f) + (1 if upper else -1) * half_thickness(max(f, 6e-4), wing_t(s))
    return Vector((side * s, le + f * chord - Y_OFF, wing_z(s) + h * chord - drop))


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


def wing(skin_mat, flap_mat, pieces, trailing, spoilers, tip, spoiler_chord=.7, fairings=(), flap_angle=-36.0, flap_slide=(0, .75, -.22)):
    """trailing: (name, span from, to, chord fraction behind the hinge). pieces: (name, from, to)."""
    hinges = [(a, b, wing_te(a) - f * (wing_te(a) - wing_le(a)), wing_te(b) - f * (wing_te(b) - wing_le(b))) for _, a, b, f in trailing]
    hs = [v for a, b, _, _ in hinges for v in (a, b)]
    hd = [v for _, _, a, b in hinges for v in (a, b)]
    hinge_d = lambda s: float(np.interp(s, hs, hd)) if hs and hs[0] <= s <= hs[-1] else None

    def box_section(side, s):
        le, chord = wing_le(s), wing_te(s) - wing_le(s)
        h = hinge_d(s)
        b = (h - le) / chord if h else 1.0
        spoiled = h and any(p <= s <= q for p, q in spoilers)
        sp0 = (h - spoiler_chord - le) / chord if spoiled else .6 * b
        sp1 = b - .02 / chord if spoiled else .8 * b
        drop = .06 if spoiled else 0.0
        front = [((sp0 - .001) * (1 - math.cos(math.pi / 2 * i / 9)), 0.0) for i in range(10)]
        upper = front + [(sp0, drop), ((sp0 + sp1) / 2, drop), (sp1, drop), (sp1 + .001, 0.0), ((sp1 + b) / 2, 0.0), (b, 0.0)]
        return ([wing_point(side, s, f, True, d) for f, d in reversed(upper)]
                + [wing_point(side, s, f, False) for f, _ in upper])

    changes = [v for t in trailing for v in t[1:3]] + [v for s in spoilers for v in s]
    for side, S in ((1, "L"), (-1, "R")):
        for name, a, b in pieces:
            loft(f"{name}_{S}", [box_section(side, s) for s in span_stations(a, b, changes)], skin_mat, sharp=32)

        for name, a, b, _ in trailing:
            rings = [section(side, s, (hinge_d(s) - wing_le(s)) / (wing_te(s) - wing_le(s)) + .003, 1.0, 7) for s in span_stations(a + .004, b - .004)]
            o = loft(f"{name}_{S}", rings, flap_mat)
            p = Vector((side * a, hinge_d(a) - Y_OFF, wing_z(a)))
            q = Vector((side * b, hinge_d(b) - Y_OFF, wing_z(b)))
            axis = (q - p) if side > 0 else (p - q)
            if name.startswith("Flap"):
                motion(o, "flap", (p + q) / 2, axis, flap_angle, flap_slide)
            else:
                motion(o, "aileron_" + S, (p + q) / 2, axis, 20.0)

        for n, (a, b) in enumerate(spoilers, 1):
            rings = []
            for s in span_stations(a + .012, b - .012):
                le, chord = wing_le(s), wing_te(s) - wing_le(s)
                fs = [(hinge_d(s) - spoiler_chord + (spoiler_chord - .03) * i / 4 - le) / chord for i in range(5)]
                top = [wing_point(side, s, f, True, -.006) for f in fs]
                rings.append(list(reversed(top)) + [v - Vector((0, 0, .045)) for v in top])
            o = loft(f"Spoiler_{n}_{S}", rings, flap_mat, sharp=30)
            p, q = rings[0][4], rings[-1][4]
            motion(o, "spoiler", (p + q) / 2, (q - p) if side > 0 else (p - q), 55.0)

        for n, x in enumerate(fairings, 1):
            h = hinge_d(x)
            y0, y1 = h - 1.8, wing_te(x) + .55
            rings = []
            for i in range(15):
                t = i / 14
                r = max(.012, math.sin(math.pi * t ** .8) ** .7)
                c = Vector((side * x, y0 + (y1 - y0) * t - Y_OFF, wing_z(x) - .26 - .18 * t + .09 * (1 - t)))
                rings.append([c + Vector((.14 * r * math.cos(2 * math.pi * k / 12), 0, .2 * r * math.sin(2 * math.pi * k / 12))) for k in range(12)])
            loft(f"Wing_Fairing_{n}_{S}", rings, skin_mat)

        # wingtip light: red on the aircraft's left, green on its right
        point = wing_point(side, tip, .08, True)
        rings = [circle("y", (side * (tip + .02), point.y + dy, wing_z(tip)), r, 10) for dy, r in ((-.05, .02), (.05, .08), (.25, .07), (.4, .02))]
        loft(f"Nav_Light_{S}", rings, red if side > 0 else green)
    return hinge_d


# ---------------------------------------------------------------- tail
def tailplane(skin_mat, flap_mat, root, tip, le, te, hinge, height, elevators):
    def sect(side, s, d0, d1, n=9):
        lead, chord = le(s), te(s) - le(s)
        t = float(np.interp(s, [root, tip], [.10, .085]))
        f0, f1 = (d0 - lead) / chord, (d1 - lead) / chord
        fs = [f0 + (f1 - f0) * (1 - math.cos(math.pi * i / n)) / 2 for i in range(n + 1)]
        pt = lambda f, u: Vector((side * s, lead + f * chord - Y_OFF, height(s) + u * half_thickness(max(f, 6e-4), t) * chord))
        return [pt(f, 1) for f in reversed(fs)] + [pt(f, -1) for f in fs]

    for side, S in ((1, "L"), (-1, "R")):
        spanned = lambda s: any(a <= s <= b for _, a, b in elevators)
        marks = [v for e in elevators for v in e[1:]]
        loft(f"Stabilizer_{S}", [sect(side, s, le(s), hinge(s) if spanned(s) else te(s)) for s in span_stations(root, tip, marks, .7)], skin_mat)
        for name, a, b in elevators:
            o = loft(f"{name}_{S}", [sect(side, s, hinge(s) + .02, te(s), 6) for s in span_stations(a + .004, b - .004, step=.7)], flap_mat)
            p = Vector((side * a, hinge(a) - Y_OFF, height(a)))
            q = Vector((side * b, hinge(b) - Y_OFF, height(b)))
            motion(o, "elevator_" + S, (p + q) / 2, (q - p) if side > 0 else (p - q), 24.0)


def fin(fin_mat, bottom, top, cap, le, te, hinge, rudders, tex_d0, tex_z0, tex_w, tex_h, mirror_d, fine=(), flip=True):
    """The fin's picture is projected from the side; on the right-hand face it is mirrored about mirror_d
    so that lettering reads correctly from both sides. flip=False keeps a shape pointing the same way."""
    def sect(z, d0, d1, n=9):
        lead, chord = le(z), te(z) - le(z)
        t = float(np.interp(z, [bottom, cap], [.10, .08]))
        f0, f1 = (d0 - lead) / chord, (d1 - lead) / chord
        fs = [f0 + (f1 - f0) * (1 - math.cos(math.pi * i / n)) / 2 for i in range(n + 1)]
        pt = lambda f, u: Vector((u * half_thickness(max(f, 6e-4), t) * chord, lead + f * chord - Y_OFF, z))
        return [pt(f, 1) for f in reversed(fs)] + [pt(f, -1) for f in fs]

    def uv(o):
        layer = o.data.uv_layers.new(name="UVMap")
        o.data.update()
        for face in o.data.polygons:
            right = sum(o.data.vertices[i].co.x for i in face.vertices) < 0
            for li in face.loop_indices:
                co = o.data.vertices[o.data.loops[li].vertex_index].co
                d = co.y + Y_OFF
                if right and flip:
                    d = 2 * mirror_d - d
                layer.data[li].uv = ((d - tex_d0) / tex_w, (co.z - tex_z0) / tex_h)

    spanned = lambda z: any(a <= z <= b for _, a, b in rudders)
    marks = [v for r in rudders for v in r[1:]]
    rings = [sect(z, le(z), hinge(z) if spanned(z) else te(z)) for z in sorted(set(span_stations(bottom, top, marks, .6)) | set(fine))]
    rings.append(sect(cap, le(cap) + .35, te(cap) - .15))
    uv(loft("Fin", rings, fin_mat))
    for name, a, b in rudders:
        o = loft(name, [sect(z, hinge(z) + .02, te(z), 6) for z in span_stations(a, b, step=.6)], fin_mat)
        uv(o)
        p = Vector((0, hinge(a) - Y_OFF, a))
        q = Vector((0, hinge(b) - Y_OFF, b))
        motion(o, "rudder", (p + q) / 2, q - p, 24.0)


# ---------------------------------------------------------------- engines
def revolve(name, origin, axis, prof, mat, n=40, caps=False):
    axis = axis.normalized()
    u = Vector((1, 0, 0))
    v = axis.cross(u).normalized()
    ring = lambda dy, r: [origin + axis * dy + (u * math.cos(2 * math.pi * k / n) + v * math.sin(2 * math.pi * k / n)) * r for k in range(n)]
    return loft(name, [ring(dy, r) for dy, r in prof], mat, caps=caps)


def fan(S, origin, axis, tip, at, hub, blades, spinner_mat, swirl_mat):
    """A fan or compressor face: blades on a spinner, `at` metres behind `origin`, turning as channel fan_S."""
    axis = axis.normalized()
    u = Vector((1, 0, 0))
    v = axis.cross(u).normalized()
    sp = [(at - .55 * hub / .35, .012), (at - .45 * hub / .35, hub * .35), (at - .3 * hub / .35, hub * .65), (at - .1 * hub / .35, hub * .88), (at + .16, hub)]
    centre = origin + axis * at
    objs = [revolve(f"Engine_Spinner_{S}", origin, axis, sp, spinner_mat, caps=True)]
    if swirl_mat:
        verts, faces = [], []
        for i in range(21):
            s = i / 20
            dy = sp[1][0] + (sp[3][0] - sp[1][0]) * s
            r = float(np.interp(dy, [p[0] for p in sp], [p[1] for p in sp])) + .006
            a, half = s * 2.1 * math.pi, .30 * math.sin(math.pi * s) + .01
            for da in (-half, half):
                verts.append(origin + axis * dy + (u * math.cos(a + da) + v * math.sin(a + da)) * r)
            if i:
                faces.append((2 * i - 2, 2 * i - 1, 2 * i + 1, 2 * i))
        objs.append(make(f"Engine_Spiral_{S}", verts, faces, swirl_mat))
    for k in range(blades):
        base = 2 * math.pi * k / blades
        rings = []
        for j in range(5):
            s = j / 4
            r = hub * .94 + (tip - hub * .94) * s
            a = base + .3 * s * s
            radial = u * math.cos(a) + v * math.sin(a)
            tangent = axis.cross(radial)
            pitch = math.radians(30 + 32 * s)
            chord = tangent * math.sin(pitch) + axis * math.cos(pitch)
            width = tip * (.048 + .04 * s)
            c = centre + radial * r
            nrm = radial.cross(chord).normalized() * (.01 - .006 * s)
            rings.append([c + chord * width, c + nrm, c - chord * width, c - nrm])
        objs.append(loft(f"Engine_Fan_Blade_{S}_{k + 1}", rings, titanium))
    for o in objs:
        motion(o, "fan_" + S, centre, axis, 360.0)


# ---------------------------------------------------------------- landing gear
def wheel(name, c, r, w):
    x, y, z = c
    prof = ((-w, .6), (-w * .98, .8), (-w * .84, .94), (-w * .5, 1.0), (w * .5, 1.0), (w * .84, .94), (w * .98, .8), (w, .6))
    return [loft(name, [circle("x", (x + dx, y, z), r * k, 22) for dx, k in prof], rubber, caps=False),
            tube(name + "_Hub", (x - w * .86, y, z), (x + w * .86, y, z), r * .6, steel, 18),
            tube(name + "_Cap", (x - w * 1.05, y, z), (x + w * 1.05, y, z), r * .2, silver, 12)]


def leg_motion(leg, pivot, axis, angle, objs, slide=(0, 0, 0)):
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
        ring = [top[0], top[1], top[1] + Vector((0, 0, -.045)), top[0] + Vector((0, 0, -.045))]
        rings.append([h + back @ (v - Vector(slide) - h) for v in ring])
    return loft(name, rings, mat, sharp=30)


# ---------------------------------------------------------------- inside
def inner_half(d, z, margin=.16):
    top, bot, w, zc = (float(v) for v in profile(d))
    h = (top - zc) if z >= zc else (zc - bot)
    k = 1 - ((z - zc) / h) ** 2 if h > 1e-6 else 0
    return max(w * math.sqrt(max(k, 0)) - margin, .05)


def floor_strip(name, d0, d1, z, mat, margin=.18, thick=.07):
    rings = []
    for d in np.linspace(d0, d1, max(2, int((d1 - d0) / .5) + 1)):
        h = inner_half(float(d), z, margin)
        xs = np.linspace(-h, h, 7)
        rings.append([Vector((x, d - Y_OFF, z)) for x in xs] + [Vector((x, d - Y_OFF, z - thick)) for x in reversed(xs)])
    return loft(name, rings, mat, sharp=40)


def sweep_ring(name, d, inner, outer, width, mat):
    """A structural frame following the skin, left open where a wheel well breaks through."""
    segments, run = [], []
    for k in range(97):
        a = -math.pi / 2 + 2 * math.pi * k / 96
        if opening_at(d, a) or opening_at(d, a + .07) or opening_at(d, a - .07):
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


def cabin_shell(d0, d1, floor, frames=(3.0, None, 1.5), stringers=14):
    """Floor, wall lining, frames and stringers."""
    floor_strip("Interior_Floor", d0, d1, floor, i_floor)
    rings = []
    for d in np.arange(d0 + .05, d1 + .1, .65):
        row = []
        for k in range(21):
            a = math.radians(-4 + 188 * k / 20)
            row.append(skin(float(d), a) - skin_normal(float(d), a) * .13)
        rings.append(row)
    loft("Interior_Insulation", rings, i_lining, closed=False, recalc=False, sharp=0)
    first, last, step = frames
    last = last or D_END - 3.0
    for n, d in enumerate(np.arange(first, last, step)):
        sweep_ring(f"Interior_Frames_{n}", float(d), .115, .045, .04, i_frames)
    for n in range(stringers):
        a = -math.pi / 2 + 2 * math.pi * (n + .5) / stringers
        rows, runs = [], []
        for d in np.arange(first, last, .75):
            d = float(d)
            if opening_at(d, a) or opening_at(d + .4, a) or opening_at(d - .4, a):
                if len(rows) > 1:
                    runs.append(rows)
                rows = []
                continue
            p, nrm = skin(d, a), skin_normal(d, a)
            side_way = nrm.cross(Vector((0, 1, 0))).normalized() * .022
            rows.append([p - nrm * .028 + side_way, p - nrm * .028 - side_way, p - nrm * .072 - side_way, p - nrm * .072 + side_way])
        if len(rows) > 1:
            runs.append(rows)
        for i, seg in enumerate(runs):
            loft(f"Interior_Frames_Stringer_{n}_{i}", seg, i_frames, sharp=30)


def seat_rows(name, first, last, pitch, xs, floor, wide=.44, skip=()):
    items = []
    d = first
    while d < last:
        if all(abs(d - z) > .8 for z in skip):
            y = d - Y_OFF
            for x in xs:
                if abs(x) + wide / 2 > inner_half(d, floor + 1.1, .12):
                    continue
                items.append(((x, y, floor + .42), (wide, .46, .12), 0))
                items.append(((x, y + .25, floor + .8), (wide, .12, .72), -.14))
                items.append(((x, y, floor + .19), (wide * .7, .28, .34), 0))
        d += pitch
    boxes(name, items, i_seats)


def flight_deck(d_panel, deck, half, back, engineer=True, tall=1.7):
    """Two pilots behind a panel at station d_panel, `half` wide, with the bulkhead at station `back`."""
    floor_strip("Interior_Cockpit_Floor", d_panel - .2, back, deck, i_cockpit, .12, .05)
    y = lambda d: d - Y_OFF
    kit = []
    for x in (half * .46, -half * .46):
        kit += [((x, y(d_panel + .85), deck + .42), (.46, .46, .12), 0), ((x, y(d_panel + 1.12), deck + .84), (.46, .12, .76), -.12),
                ((x, y(d_panel + .85), deck + .18), (.18, .28, .34), 0), ((x, y(d_panel + .36), deck + .5), (.045, .045, .52), .5),
                ((x, y(d_panel + .24), deck + .78), (.3, .045, .14), 0)]
    if engineer:
        kit += [((-half * .5, y(d_panel + 1.7), deck + .42), (.44, .44, .12), 0), ((-half * .22, y(d_panel + 1.7), deck + .82), (.12, .44, .74), 0),
                ((-half * .5, y(d_panel + 1.7), deck + .18), (.26, .18, .34), 0)]
    boxes("Interior_Seats_Crew", kit, i_seats)
    panels = [((0, y(d_panel), deck + .58), (half * 1.7, .12, .42), .18), ((0, y(d_panel + .07), deck + .84), (half * 1.7, .28, .08), 0),
              ((0, y(d_panel + .6), deck + .28), (.3, .8, .5), 0)]
    for x in (-.065, 0, .065):
        panels.append(((x, y(d_panel + .5), deck + .62), (.04, .06, .2), -.4))
    boxes("Interior_Cockpit_Panels", panels, i_cockpit)
    boxes("Interior_Cockpit_Gauges", [((half * f, y(d_panel + .075), deck + .62 + dz), (.13, .02, .12), .18)
                                      for f in (-.68, -.46, -.18, .02, .22, .46, .68) for dz in (-.08, .09)], black)
    side = min(inner_half(back, deck + tall + .02, .12), 1.4)
    boxes("Interior_Panels_Cockpit_Wall", [((-side * .58, y(back), deck + tall / 2 + .01), (side * .78, .07, tall), 0),
                                           ((side * .58, y(back), deck + tall / 2 + .01), (side * .78, .07, tall), 0)], i_panel)


# ---------------------------------------------------------------- posing and checks
def pose(gear=1.0, doors=0.0, flaps=0.0, spoilers=0.0, aileron=0.0, elevator=0.0, rudder=0.0):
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
        elif ch == "flap":
            k = flaps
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


def _poke(x, d, z, spread=101):
    zc = float(profile(d)[3])
    a = math.atan2(z - zc, x)
    angles = np.linspace(a - .5, a + .5, spread)
    xs, zs = skin_np(np.full(angles.shape, d), angles)
    k = int(np.argmin(np.abs(np.angle(np.exp(1j * (np.arctan2(zs - zc, xs) - a))))))
    return math.hypot(x, z - zc) - math.hypot(float(xs[k]), float(zs[k]) - zc)


def stowed_check():
    """With the gear up, which gear parts poke out through the skin or the wing, and by how much?"""
    pose(gear=0.0)
    out = {}
    for o in PLANE.objects:
        if not o.name.startswith("Gear_"):
            continue
        for v in o.data.vertices:
            p = o.matrix_world @ v.co
            d = p.y + Y_OFF
            poke = _poke(p.x, d, p.z, 201)
            s = abs(p.x)
            if poke > 0 and s > 1.5:                      # hidden inside the wing counts as stowed
                f = (d - wing_le(s)) / (wing_te(s) - wing_le(s))
                if 0 < f < 1:
                    low, high = wing_point(1, s, f, False).z, wing_point(1, s, f, True).z
                    poke = min(poke, max(low - p.z, p.z - high, 0))
            if poke > out.get(o.name, 0.02):
                out[o.name] = round(poke, 3)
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
        for x, y, z in np.concatenate([co, mids]):
            poke = _poke(x, y + Y_OFF, z)
            if poke > out.get(o.name, 0.005):
                out[o.name] = round(poke, 3)
    return out


# ---------------------------------------------------------------- display scene
def display_scene():
    global cam, scene
    make("Floor", [(-600, -600, 0), (600, -600, 0), (600, 600, 0), (-600, 600, 0)], [(0, 1, 2, 3)],
         material("concrete", (138, 142, 148), 0.8), coll=DISPLAY, sharp=0)
    to_sun = Vector((0.55, -0.42, 0.72)).normalized()
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
    DISPLAY.objects.link(sun)
    sun.data.energy = 2.9
    sun.data.angle = math.radians(3)
    sun.data.color = (1.0, 0.95, 0.88)
    sun.rotation_euler = (-to_sun).to_track_quat("-Z", "Y").to_euler()
    scene = bpy.context.scene
    cam = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    DISPLAY.objects.link(cam)
    cam.data.lens = 60
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = 1600, 900


def shoot(path, eye, target, lens=60):
    cam.location = Vector(eye)
    cam.data.lens = lens
    cam.rotation_euler = (Vector(target) - Vector(eye)).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
