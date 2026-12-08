"""Bird strike test animation: skin tears, a window breaks, structure and wiring are exposed.
Run inside Blender. Saves bird_strike.blend; the plane files are left alone."""
import math
import random

import bpy
import numpy as np
from mathutils import Quaternion, Vector

BASE = r"C:\UnityProjects\PlaneCrash"
ns = {"__name__": "build"}
path = BASE + r"\build_airliner.py"
exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
bpy.ops.wm.save_as_mainfile(filepath=BASE + r"\bird_strike.blend")

random.seed(11)
make, loft, circle, material = ns["make"], ns["loft"], ns["circle"], ns["material"]
skin, skin_normal, Y0, Y1 = ns["skin"], ns["skin_normal"], ns["Y0"], ns["Y1"]
PLANE = ns["PLANE"]
scene = bpy.context.scene
END, HIT, FPS = 120, 60, 24

IY, IZ = -4.09, 4.05                      # just under window 12, midway between two frames
IT = math.asin((IZ - 4.0) / 2.0)
ARC = 1.93                                # metres of skin per radian here
contact = skin(IY, IT)
normal = skin_normal(IY, IT)
AFT = Vector((0, 1, 0))
UP = normal.cross(AFT).normalized()
flight = Vector((-0.36, 0.93, -0.08)).normalized()
WB = (math.asin(0.42 / 2.0) - IT) * ARC   # window centre height, in skin coordinates


def dent(a, b):
    """Inward movement (negative) of the skin. a = metres aft of the hit, b = metres up."""
    th = np.arctan2(b, a)
    s = np.hypot(a / 0.34, b / 0.5) / (1 + 0.1 * np.sin(3 * th + 0.7) + 0.06 * np.sin(5 * th + 2.1))
    bowl = np.clip(1 - s ** 2.4, 0, None) ** 1.25
    ridge = (1 - np.abs(np.sin(3.5 * th + 0.4))) ** 3
    return -0.12 * bowl + 0.028 * ridge * np.exp(-((s - 0.62) / 0.25) ** 2) + 0.008 * np.exp(-((s - 1.12) / 0.1) ** 2)


def surf(a, b, lift=0.0, dented=True):
    p = skin(IY + a, IT + b / ARC)
    return p + normal * ((float(dent(a, b)) if dented else 0.0) + lift)


def tear_radius(th):
    return 0.252 * (1 + 0.13 * math.sin(3 * th + 1.0) + 0.1 * math.sin(7 * th + 0.5) + 0.05 * math.sin(17 * th))


def window_sd(a, b, hw=.115, hh=.17, r=.105):
    qa, qb = abs(a) - (hw - r), abs(b - WB) - (hh - r)
    return math.hypot(max(qa, 0), max(qb, 0)) + min(max(qa, qb), 0) - r


def show_from(o, first, last=None):
    """Visible from frame `first` (to `last`)."""
    for f, hidden in ((1, first > 1), (max(first - 1, 1), first > 1), (first, False)) + (((last + 1, True),) if last else ()):
        o.hide_render = o.hide_viewport = hidden
        o.keyframe_insert("hide_render", frame=f)
        o.keyframe_insert("hide_viewport", frame=f)


def key_values(key, frames, values):
    for f in range(1, END + 1):
        key.value = float(np.interp(f, frames, values))
        key.keyframe_insert("value", frame=f)


# ---------------------------------------------------------------- materials
primer = material("zinc_chromate_primer", (120, 124, 78), 0.5, 0.3)
bare = material("torn_aluminium", (205, 209, 214), 0.32, 1.0)
blanket_mat = material("insulation_cover", (104, 108, 92), 0.55, 0.25)
fibre = material("insulation_fibre", (198, 176, 124), 0.95)
dark = material("cabin_dark", (14, 14, 16), 0.9)
pane_mat = material("window_acrylic", (30, 48, 72), 0.04, 0.45)
edge_mat = material("acrylic_fracture_edge", (208, 232, 244), 0.18, 0.2)
copper = material("copper_strands", (206, 122, 66), 0.35, 0.9)
wire_mats = [material(f"wire_{n}", c, 0.4) for n, c in (
    ("white", (230, 230, 224)), ("grey", (150, 154, 160)), ("blue", (36, 86, 200)), ("red", (196, 40, 34)), ("yellow", (232, 190, 30)))]

# ---------------------------------------------------------------- fine skin: an intact copy and a torn one
old = bpy.data.objects["Fuselage_Cabin_2"]
bpy.data.objects.remove(old, do_unlink=True)
FINE, HALF = 0.011, 0.44
dth = HALF / ARC
stations = np.concatenate([np.linspace(-7.0, IY - HALF, 50, endpoint=False),
                           np.linspace(IY - HALF, IY + HALF, int(2 * HALF / FINE), endpoint=False),
                           np.linspace(IY + HALF, -1.0, 53)])
angles = np.concatenate([np.linspace(-math.pi / 2, IT - dth, 44, endpoint=False),
                         np.linspace(IT - dth, IT + dth, int(2 * HALF / FINE), endpoint=False),
                         np.linspace(IT + dth, 1.5 * math.pi, 142, endpoint=False)])
N = len(angles)
verts, local, vuv = [], [], []
for y in stations:
    for t in angles:
        yy, tt = float(y), float(t)
        a, b = yy - IY, ((tt - IT + math.pi) % (2 * math.pi) - math.pi) * ARC
        if abs(a) < 0.38 and abs(b) < 0.38:                  # roughen the grid so torn edges are ragged
            yy += random.uniform(-0.36, 0.36) * FINE
            tt += random.uniform(-0.36, 0.36) * FINE / ARC
            a, b = yy - IY, (tt - IT) * ARC
        verts.append(skin(yy, tt))
        local.append((a, b))
        vuv.append(((yy - Y0) / (Y1 - Y0), (tt + math.pi / 2) / (2 * math.pi)))
grid = []
for i in range(len(stations) - 1):
    for j in range(N):
        k = (j + 1) % N
        f = (i * N + j, (i + 1) * N + j, (i + 1) * N + k, i * N + k)
        uv = [vuv[v] for v in f]
        if k == 0:                                           # seam along the belly
            uv = uv[:2] + [(uv[2][0], uv[2][1] + 1), (uv[3][0], uv[3][1] + 1)]
        grid.append((f, uv))


def skin_object(name, vs, fs, uvs, mat):
    o = make(name, vs, fs, mat, recalc=False, sharp=0)
    layer = o.data.uv_layers.new(name="UVMap")
    layer.data.foreach_set("uv", np.array([c for f in uvs for c in f], np.float32).ravel())
    return o


intact = skin_object("Fuselage_Cabin_2_Intact", verts, [f for f, _ in grid], [uv for _, uv in grid], ns["paint_mat"])
show_from(intact, 1, HIT)

PETALS = 5
bounds = [-math.pi + 2 * math.pi * k / PETALS + random.uniform(-0.22, 0.22) for k in range(PETALS)]
bend = [math.radians(random.uniform(55, 95)) for _ in range(PETALS)]
aft_petal = max((k for k in range(PETALS) if bounds[k] <= 0.2), default=PETALS - 1)
bend[aft_petal] = math.radians(-122)                           # airflow peels the rear flap outward
PUNCH = 0.075
# rips running on past the hole: (angle, length)
RIPS = [(-0.55, 0.08), (2.85, 0.05), (-2.05, 0.065), (0.95, 0.045)]


def in_rip(r, th):
    for ang, length in RIPS:
        s = (r - tear_radius(ang) * 0.9) / (length + tear_radius(ang) * 0.1)
        if 0 <= s < 1:
            path_th = ang + 0.04 * math.sin(r * 45 + ang) + 0.015 * math.sin(r * 110)
            if abs((th - path_th + math.pi) % (2 * math.pi) - math.pi) * r < 0.01 * (1 - s) + 0.0035:
                return True
    return False



new_verts, new_local, owner = list(verts), list(local), [None] * len(verts)
faces, uvs, petal_faces = [], [], []
for f, uv in grid:
    a = sum(local[v][0] for v in f) / 4
    b = sum(local[v][1] for v in f) / 4
    r, th = math.hypot(a, b), math.atan2(b, a)
    if abs(a) < 0.6 and abs(b - WB) < 0.4 and window_sd(a, b) < 0.006:
        continue                                              # window opening
    if r < PUNCH * (1 + 0.35 * math.sin(5 * th)):
        continue                                              # piece punched clean out
    if in_rip(r, th):
        continue
    if r < tear_radius(th):
        jag = th + 0.07 * math.sin(r * 55) + 0.035 * math.sin(r * 131)
        jag = (jag + math.pi) % (2 * math.pi) - math.pi
        gap = min(abs((jag - bk + math.pi) % (2 * math.pi) - math.pi) for bk in bounds) * r
        if gap < 0.032 * max(1 - r / tear_radius(th), 0) + 0.002:
            continue                                          # open slit between petals
        petal = max((k for k in range(PETALS) if bounds[k] <= jag), default=PETALS - 1)
        petal_faces.append((f, uv, petal))
    else:
        faces.append(f)
        uvs.append(uv)
hinge = {v for f in faces for v in f}
copies = {}
for f, uv, k in petal_faces:
    corner = []
    for v in f:
        if v in hinge:
            corner.append(v)
            continue
        if (v, k) not in copies:
            copies[(v, k)] = len(new_verts)
            new_verts.append(verts[v])
            new_local.append(local[v])
            owner.append(k)
        corner.append(copies[(v, k)])
    faces.append(tuple(corner))
    uvs.append(uv)

struck = ns["paint_mat"].copy()
struck.name = "fuselage_paint_struck"
torn = skin_object("Fuselage_Cabin_2", new_verts, faces, uvs, struck)
torn.data.materials.append(primer)
torn.data.materials.append(bare)

la, lb = np.array(new_local).T
base = np.array([v[:] for v in new_verts])
nrm = np.array(normal[:])
dented = base + nrm[None, :] * np.where(np.hypot(la, lb) < 1.2, dent(la, lb), 0.0)[:, None]
curled = base.copy()
for i, k in enumerate(owner):
    if k is None:
        continue
    a, b = new_local[i]
    r, th = math.hypot(a, b), math.atan2(b, a)
    d = max(tear_radius(th) - r, 0.0)
    kappa = bend[k] / max(tear_radius(th) - PUNCH, 0.05)
    radial = AFT * math.cos(th) + UP * math.sin(th)
    delta = radial * (d - math.sin(kappa * d) / kappa) - normal * ((1 - math.cos(kappa * d)) / kappa)
    if bend[k] < 0:                                           # the outward flap also springs back out of the dent
        delta += normal * (-float(dent(a, b)) * min(d / 0.09, 1.0))
    curled[i] += np.array(delta[:])

torn.shape_key_add(name="Basis")
dent_key = torn.shape_key_add(name="Dent")
dent_key.data.foreach_set("co", dented.astype(np.float32).ravel())
tear_key = torn.shape_key_add(name="Tear")
tear_key.data.foreach_set("co", curled.astype(np.float32).ravel())
key_values(dent_key, [HIT, HIT + 1, HIT + 3, HIT + 6, HIT + 10], [0.0, 0.75, 1.12, 0.95, 1.0])
key_values(tear_key, [HIT, HIT + 1, HIT + 4, HIT + 7, HIT + 11], [0.0, 0.3, 1.08, 0.96, 1.0])

solid = torn.modifiers.new("Thickness", "SOLIDIFY")
solid.thickness, solid.offset = 0.007, -1.0
solid.material_offset, solid.material_offset_rim = 1, 2
solid.use_even_offset = False
crisp = torn.modifiers.new("Crisp_Edges", "EDGE_SPLIT")
crisp.split_angle = math.radians(42)
show_from(torn, HIT + 1)

# brownish smear streaked rearward from the hole, and scraped paint round the edge
r_all = np.hypot(la, lb)
streak = np.clip(1 - la / 0.85, 0, 1) * (la > 0) * np.exp(-(lb / (0.13 + 0.12 * np.clip(la, 0, 1))) ** 2)
halo = np.exp(-((r_all - 0.27) / 0.07) ** 2)
attr = torn.data.attributes.new("smear", "FLOAT", "POINT")
attr.data.foreach_set("value", np.clip(streak * 1.2 + halo * 0.3, 0, 1).astype(np.float32))
edge_r = np.array([tear_radius(math.atan2(b, a)) for a, b in zip(la, lb)])
flake = 0.4 * np.exp(-((r_all - edge_r) / 0.013) ** 2)
attr = torn.data.attributes.new("flake", "FLOAT", "POINT")
attr.data.foreach_set("value", np.clip(flake, 0, 1).astype(np.float32))
# scuffed bare metal along the free edges of every flap
scraped = np.zeros(len(new_verts), np.float32)
for i, k in enumerate(owner):
    if k is not None:
        a, b = new_local[i]
        r, th = math.hypot(a, b), math.atan2(b, a)
        jag = th + 0.07 * math.sin(r * 55) + 0.035 * math.sin(r * 131)
        gap = min(abs((jag - bk + math.pi) % (2 * math.pi) - math.pi) for bk in bounds) * r
        slit = 0.032 * max(1 - r / tear_radius(th), 0)
        scraped[i] = max(math.exp(-(max(gap - slit, 0) / 0.011) ** 2), math.exp(-(max(r - PUNCH, 0) / 0.018) ** 2))
attr = torn.data.attributes.new("scraped", "FLOAT", "POINT")
attr.data.foreach_set("value", scraped)
nt = struck.node_tree
bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
colour = bsdf.inputs["Base Color"].links[0].from_socket
att = nt.nodes.new("ShaderNodeAttribute")
att.attribute_name = "smear"
coords = nt.nodes.new("ShaderNodeTexCoord")
stretch = nt.nodes.new("ShaderNodeMapping")
stretch.inputs["Scale"].default_value = (1.0, 0.16, 1.8)
noise = nt.nodes.new("ShaderNodeTexNoise")
noise.inputs["Scale"].default_value = 11
noise.inputs["Detail"].default_value = 5
ramp = nt.nodes.new("ShaderNodeMapRange")
ramp.inputs["From Min"].default_value = 0.42
ramp.inputs["From Max"].default_value = 0.66
times = nt.nodes.new("ShaderNodeMath")
times.operation = "MULTIPLY"
mix = nt.nodes.new("ShaderNodeMix")
mix.data_type = "RGBA"
nt.links.new(coords.outputs["Object"], stretch.inputs["Vector"])
nt.links.new(stretch.outputs["Vector"], noise.inputs["Vector"])
nt.links.new(noise.outputs["Fac"], ramp.inputs["Value"])
nt.links.new(att.outputs["Fac"], times.inputs[0])
nt.links.new(ramp.outputs["Result"], times.inputs[1])
nt.links.new(times.outputs[0], mix.inputs[0])
# paint cracked off along the tear, showing primer and bare metal
chip_att = nt.nodes.new("ShaderNodeAttribute")
chip_att.attribute_name = "flake"
chip_noise = nt.nodes.new("ShaderNodeTexNoise")
chip_noise.inputs["Scale"].default_value = 75
chip_noise.inputs["Detail"].default_value = 3
chip_ramp = nt.nodes.new("ShaderNodeMapRange")
chip_ramp.inputs["From Min"].default_value = 0.5
chip_ramp.inputs["From Max"].default_value = 0.53
chip_times = nt.nodes.new("ShaderNodeMath")
chip_times.operation = "MULTIPLY"
chip_mix = nt.nodes.new("ShaderNodeMix")
chip_mix.data_type = "RGBA"
nt.links.new(coords.outputs["Object"], chip_noise.inputs["Vector"])
nt.links.new(chip_noise.outputs["Fac"], chip_ramp.inputs["Value"])
nt.links.new(chip_att.outputs["Fac"], chip_times.inputs[0])
nt.links.new(chip_ramp.outputs["Result"], chip_times.inputs[1])
nt.links.new(chip_times.outputs[0], chip_mix.inputs[0])
nt.links.new(colour, chip_mix.inputs[6])
chip_mix.inputs[7].default_value = (0.17, 0.2, 0.09, 1)
edge_att = nt.nodes.new("ShaderNodeAttribute")
edge_att.attribute_name = "scraped"
edge_mix = nt.nodes.new("ShaderNodeMix")
edge_mix.data_type = "RGBA"
nt.links.new(edge_att.outputs["Fac"], edge_mix.inputs[0])
nt.links.new(chip_mix.outputs[2], edge_mix.inputs[6])
edge_mix.inputs[7].default_value = (0.08, 0.09, 0.105, 1)
nt.links.new(edge_mix.outputs[2], mix.inputs[6])
mix.inputs[7].default_value = (0.13, 0.07, 0.045, 1)
nt.links.new(mix.outputs[2], bsdf.inputs["Base Color"])


# ---------------------------------------------------------------- what is behind the skin
def sheet(name, mat, depth, hole=0.0, wobble=0.0, follow=1.0, a_range=(-0.85, 0.85), b_range=(-0.75, 0.85), step=0.028):
    na, nb = int((a_range[1] - a_range[0]) / step), int((b_range[1] - b_range[0]) / step)
    vs, fs = [], []
    for i in range(na + 1):
        a = a_range[0] + (a_range[1] - a_range[0]) * i / na
        for j in range(nb + 1):
            b = b_range[0] + (b_range[1] - b_range[0]) * j / nb
            bumps = wobble * (math.sin(a * 23) * math.sin(b * 19) + 0.5 * math.sin(a * 57 + b * 41) + 0.3 * math.sin(a * 131 - b * 47) * math.sin(b * 103))
            if step < 0.01 and math.hypot(a, b) < 0.2:
                a += random.uniform(-0.45, 0.45) * step
                b += random.uniform(-0.45, 0.45) * step
            vs.append(skin(IY + a, IT + b / ARC) + normal * (float(dent(a, b)) * follow - depth + bumps))
    for i in range(na):
        for j in range(nb):
            a = a_range[0] + (a_range[1] - a_range[0]) * (i + .5) / na
            b = b_range[0] + (b_range[1] - b_range[0]) * (j + .5) / nb
            th = math.atan2(b, a)
            if hole and math.hypot(a / 1.25, b / 0.85) < hole * (1 + 0.24 * math.sin(3 * th + 2) + 0.16 * math.sin(7 * th + 1)):
                continue
            k = i * (nb + 1) + j
            fs.append((k, k + nb + 1, k + nb + 2, k + 1))
    return make(name, vs, fs, mat, recalc=False, sharp=0)


sheet("Insulation_Blanket", blanket_mat, 0.15, hole=0.085, wobble=0.016, follow=0.8, step=0.008)
sheet("Cabin_Void", dark, 0.32, follow=0.0)


def section_sweep(name, path_ab, cross, mat, bendf=None, along="b"):
    """Sweep a cross section (offset, depth) along a path given in skin coordinates."""
    rings = []
    for a, b in path_ab:
        ring = []
        for off, depth in cross:
            aa, bb = (a + off, b) if along == "b" else (a, b + off)
            extra = bendf(a, b) if bendf else 0.0
            ring.append(surf(aa, bb, -depth - extra))
        rings.append(ring)
    return loft(name, rings, mat)


def snap_end(o, count, last):
    verts = o.data.vertices
    ids = range(len(verts) - count, len(verts)) if last else range(count)
    for i in ids:
        verts[i].co += AFT * random.uniform(-0.035, 0.035) + normal * random.uniform(-0.01, 0.014)


Z_FRAME = [(.026, .01), (-.004, .01), (-.004, .092), (-.028, .092), (-.028, .1), (.004, .1), (.004, .018), (.026, .018)]
for n, a in enumerate((-0.795, -0.265, 0.265, 0.795), 1):
    section_sweep(f"Frame_{n}", [(a, -0.72 + 1.54 * i / 60) for i in range(61)], Z_FRAME, primer)

STRINGER = [(-.017, .01), (.017, .01), (.012, .036), (-.012, .036)]
for n, b in enumerate((-0.62, -0.43, -0.245, -0.055, 0.135, 0.62, 0.78), 1):
    full = [(-0.82 + 1.64 * i / 64, b) for i in range(65)]
    if n == 4:                                    # snapped: two stubs bent into the hole
        for tag, part_path in (("fwd", [p for p in full if p[0] <= -0.05]), ("aft", [p for p in full if p[0] >= 0.09])):
            stub = section_sweep(f"Stringer_{n}_{tag}", part_path, STRINGER, bare,
                          bendf=(lambda a, _: 0.09 * math.exp(-((a + 0.05) / 0.09) ** 2)) if tag == "fwd" else (lambda a, _: -0.055 * math.exp(-((a - 0.09) / 0.06) ** 2)), along="a")
            snap_end(stub, len(STRINGER), tag == "fwd")
    else:
        section_sweep(f"Stringer_{n}", full, STRINGER, primer,
                      bendf=(lambda a, _: 0.03 * math.exp(-(a / 0.13) ** 2)) if n == 5 else None, along="a")

# ---------------------------------------------------------------- wind-blown debris
WIND = Vector((0.12, 3.3, -0.12))


def blow(o, born, origin, vel, drag, spin, fall=0.25):
    first = Vector(o.rotation_euler)
    for f in range(born, END + 1):
        t = (f - born) / FPS
        k = (1 - math.exp(-drag * t)) / drag
        o.location = origin + WIND * t + (vel - WIND) * k + Vector((0, 0, -fall * t * t))
        o.rotation_euler = first + spin * k * 1.4
        o.keyframe_insert("location", frame=f)
        o.keyframe_insert("rotation_euler", frame=f)


def rand_vec(s):
    return Vector((random.uniform(-s, s), random.uniform(-s, s), random.uniform(-s, s)))


def chunk(name, mat, radius, flat=0.5):
    pts = []
    for k in range(5):
        ang = 2 * math.pi * k / 5 + random.uniform(-0.4, 0.4)
        rr = radius * random.uniform(0.45, 1.3)
        pts.append((math.cos(ang) * rr, math.sin(ang) * rr, 0))
    vs = pts + [(x * 0.7, y * 0.7, radius * flat) for x, y, _ in pts]
    fs = [(0, 1, 2, 3, 4), (9, 8, 7, 6, 5)] + [(k, (k + 1) % 5, (k + 1) % 5 + 5, k + 5) for k in range(5)]
    return make(name, vs, fs, mat, sharp=30)


# fibre tufts left on the torn blanket, plus loose ones sucked out
fuzz_v, fuzz_f = [], []
for k in range(140):
    root = rand_vec(0.55)
    tip = root + rand_vec(1.0)
    side = (tip - root).orthogonal().normalized() * 0.055
    fuzz_f.append((len(fuzz_v), len(fuzz_v) + 1, len(fuzz_v) + 2))
    fuzz_v += [root - side, root + side, tip]
for n in range(40):
    th = random.uniform(0, 2 * math.pi)
    loose = n >= 18
    size = random.uniform(0.008, 0.019)
    o = make(f"Tuft_{n}", [v * size for v in fuzz_v], fuzz_f, fibre, recalc=False, sharp=0)
    ta, tb = math.cos(th) * 0.115, math.sin(th) * 0.08
    spot = skin(IY + ta, IT + tb / ARC) + normal * (float(dent(ta, tb)) * 0.8 - 0.14)
    o.location = spot
    o.rotation_euler = rand_vec(3)
    if loose:
        show_from(o, HIT + 2)
        blow(o, HIT + 2, spot, normal * random.uniform(0.4, 1.6) + rand_vec(0.7), random.uniform(1.4, 3.0), rand_vec(7))

# bits of skin, some paint side out
for n in range(16):
    o = chunk(f"Skin_Fragment_{n}", bare if n % 2 else ns["white"], random.uniform(0.014, 0.045 if n else 0.065), 0.12)
    origin = contact + normal * 0.03 + rand_vec(0.07)
    show_from(o, HIT + 1)
    blow(o, HIT + 1, origin, normal * random.uniform(0.5, 2.0) + AFT * random.uniform(0.2, 1.5) + rand_vec(0.8),
         random.uniform(0.7, 1.8), rand_vec(9))

# ---------------------------------------------------------------- the window
OUTLINE = []
for k in range(72):
    ang = 2 * math.pi * k / 72
    ca, sa = math.cos(ang), math.sin(ang)
    lo, hi = 0.0, 0.4
    for _ in range(30):
        mid = (lo + hi) / 2
        lo, hi = (mid, hi) if window_sd(ca * mid, WB + sa * mid) < 0 else (lo, mid)
    OUTLINE.append((ca * lo, sa * lo, ca, sa))
rings = []
for a, b, ca, sa in OUTLINE + OUTLINE[:1]:
    rings.append([surf(a + ca * off, WB + b + sa * off, lift) for off, lift in ((-.01, .004), (.027, .004), (.027, -.016), (-.01, -.016))])
frame_ring = loft("Window_12_Frame", rings, bare, caps=False)
show_from(frame_ring, HIT + 1)


def pane_cells(step=0.0045):
    cells = []
    a = -0.12
    while a < 0.12:
        b = WB - 0.175
        while b < WB + 0.175:
            if window_sd(a + step / 2, b + step / 2) < -0.004:
                cells.append((a, b, step))
            b += step
        a += step
    return cells


def cell_mesh(name, cells, lift, mat, centre):
    index, vs, fs = {}, [], []
    for a, b, step in cells:
        quad = []
        for da, db in ((0, 0), (step, 0), (step, step), (0, step)):
            key = (round(a + da, 5), round(b + db, 5))
            if key not in index:
                index[key] = len(vs)
                vs.append(surf(key[0], key[1], lift) - centre)
            quad.append(index[key])
        fs.append(tuple(quad))
    border = {}
    count = {}
    for f in fs:
        for k in range(4):
            e = tuple(sorted((f[k], f[(k + 1) % 4])))
            count[e] = count.get(e, 0) + 1
    for (i, j), c in count.items():
        if c == 1:
            border.setdefault(i, []).append(j)
            border.setdefault(j, []).append(i)
    for _ in range(5):
        moved = {i: vs[i] * 0.5 + (vs[n[0]] + vs[n[1]]) * 0.25 for i, n in border.items() if len(n) == 2}
        for i, p in moved.items():
            vs[i] = p
    o = make(name, vs, fs, mat, recalc=False, sharp=30)
    o.location = centre
    return o


cells = pane_cells()
focus = (0.01, WB - 0.085)                  # where the pane is struck
shard_mat = material("window_shard", (74, 104, 136), 0.05, 0.55)
sectors = sorted(random.uniform(-0.17, 0.17) + 2 * math.pi * k / 11 - math.pi for k in range(11))
loose_seeds = [(focus[0] + random.uniform(-0.09, 0.09), focus[1] + random.uniform(-0.08, 0.1)) for _ in range(14)]
groups = {}
for c in cells:
    pa, pb = c[0] - focus[0], c[1] - focus[1]
    r, th = math.hypot(pa, pb), math.atan2(pb, pa)
    if r < 0.082 * (1 + 0.38 * math.sin(5 * th + 1) + 0.24 * math.sin(11 * th)):     # smashed out
        key = ("loose", min(range(len(loose_seeds)), key=lambda k: math.dist(c[:2], loose_seeds[k])))
    else:                                                                           # radial and ring cracks
        jag = (th + 0.07 * math.sin(r * 90) + math.pi) % (2 * math.pi) - math.pi
        k = max((i for i, s in enumerate(sectors) if s <= jag), default=len(sectors) - 1)
        key = ("held", k, r > 0.13 + 0.025 * math.sin(k * 2.3))
    groups.setdefault(key, []).append(c)
for n, (key, group) in enumerate(groups.items()):
    ga = sum(c[0] for c in group) / len(group)
    gb = sum(c[1] for c in group) / len(group)
    centre = surf(ga, gb, -0.01)
    o = cell_mesh(f"Window_12_Shard_{n}", group, -0.01, shard_mat, centre)
    o.data.materials.append(edge_mat)
    th_ = o.modifiers.new("Thickness", "SOLIDIFY")
    th_.thickness, th_.offset, th_.material_offset_rim = 0.01, 0.0, 1
    o.modifiers.new("Crisp_Edges", "EDGE_SPLIT").split_angle = math.radians(42)
    show_from(o, HIT + 1)
    if key[0] == "loose":
        blow(o, HIT + 1, centre, normal * random.uniform(0.35, 1.3) + AFT * random.uniform(0.1, 1.0) + rand_vec(0.45),
             random.uniform(0.5, 1.3), rand_vec(6), fall=0.35)
    else:
        tilt = rand_vec(0.07)
        for f, k in ((HIT + 1, 0.0), (HIT + 4, 1.0), (END, 1.0)):
            o.location = centre - normal * 0.005 * k
            o.rotation_euler = tilt * k
            o.scale = (1 - 0.045 * k,) * 3
            for ch in ("location", "rotation_euler", "scale"):
                o.keyframe_insert(ch, frame=f)

middle = cell_mesh("Window_12_Middle_Pane", cells, -0.058, pane_mat, Vector((0, 0, 0)))
show_from(middle, HIT + 1)
vs, fs = [], []
for ray in range(11):
    ang = 2 * math.pi * ray / 11 + random.uniform(-0.2, 0.2)
    pa, pb = focus
    for seg in range(14):
        ang += random.uniform(-0.35, 0.35)
        qa, qb = pa + math.cos(ang) * 0.019, pb + math.sin(ang) * 0.019
        if window_sd(qa, qb) > -0.008:
            break
        w = 0.0017 * (1 - seg / 15)
        oa, ob = -math.sin(ang) * w, math.cos(ang) * w
        k = len(vs)
        vs += [surf(pa + oa, pb + ob, -0.053), surf(pa - oa, pb - ob, -0.053), surf(qa - oa, qb - ob, -0.053), surf(qa + oa, qb + ob, -0.053)]
        fs.append((k, k + 1, k + 2, k + 3))
        pa, pb = qa, qb
cracks = make("Window_12_Cracks", vs, fs, edge_mat, recalc=False, sharp=0)
show_from(cracks, HIT + 2)

# ---------------------------------------------------------------- wire bundle: runs behind the skin, snaps, trails out
SIDES, RINGS = 6, 40


def spline(points, n):
    pts = [points[0]] + points + [points[-1]]
    out = []
    for i in range(n):
        s = i / (n - 1) * (len(points) - 1)
        k = min(int(s), len(points) - 2)
        t = s - k
        p0, p1, p2, p3 = pts[k], pts[k + 1], pts[k + 2], pts[k + 3]
        out.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (-p0 + 3 * p1 - 3 * p2 + p3) * t ** 3))
    return out


def tube_points(path_, radius):
    out = []
    for i, p in enumerate(path_):
        ax = (path_[min(i + 1, len(path_) - 1)] - path_[max(i - 1, 0)]).normalized()
        x = ax.orthogonal().normalized() if abs(ax.dot(normal)) > 0.95 else ax.cross(normal).normalized()
        y = ax.cross(x)
        out += [p + (x * math.cos(2 * math.pi * k / SIDES) + y * math.sin(2 * math.pi * k / SIDES)) * radius for k in range(SIDES)]
    return out


def at(a, b, lift):
    return surf(a, b, lift)


def wire(name, mat, radius, poses, flutter_from):
    flat = [tube_points(spline(p, RINGS), radius) for p in poses]
    fs = []
    for i in range(RINGS - 1):
        for k in range(SIDES):
            q = i * SIDES + k
            n = i * SIDES + (k + 1) % SIDES
            fs.append((q, n, n + SIDES, q + SIDES))
    fs.append(tuple(range(SIDES)))
    fs.append(tuple(range((RINGS - 1) * SIDES, RINGS * SIDES)))
    o = make(name, flat[0], fs, mat, sharp=0)
    o.data.materials.append(copper)
    for poly in o.data.polygons:
        if min(v // SIDES for v in poly.vertices) >= RINGS - 3:
            poly.material_index = 1
    o.shape_key_add(name="Basis")
    keys = []
    for label, pts in zip(("Yanked", "Streaming"), flat[1:]):
        key = o.shape_key_add(name=label)
        key.data.foreach_set("co", np.array([p[:] for p in pts], np.float32).ravel())
        keys.append(key)
    phase = random.uniform(0, 6)
    for label, shift, move in (("Flutter_A", 0.0, normal), ("Flutter_B", 1.7, UP)):
        key = o.shape_key_add(name=label)
        key.slider_min = -1.5
        key.slider_max = 1.5
        pts = []
        for i, p in enumerate(flat[0]):
            s = max((i // SIDES) / (RINGS - 1) - flutter_from, 0) / (1 - flutter_from)
            pts.append(p + move * (0.055 * s * math.sin(7 * s + phase + shift)))
        key.data.foreach_set("co", np.array([p[:] for p in pts], np.float32).ravel())
        keys.append(key)
    key_values(keys[0], [HIT, HIT + 4, HIT + 9, HIT + 24], [0, 1, 0.85, 0])
    key_values(keys[1], [HIT, HIT + 4, HIT + 9, HIT + 24], [0, 0, 0.15, 1])
    rate = random.uniform(6.5, 9.5)
    for f in range(1, END + 1):
        ease = min(max((f - HIT - 3) / 12, 0), 1)
        keys[2].value = ease * math.sin(2 * math.pi * f / rate + phase)
        keys[3].value = ease * math.cos(2 * math.pi * f / (rate * 1.37) + phase)
        keys[2].keyframe_insert("value", frame=f)
        keys[3].keyframe_insert("value", frame=f)
    return o


for n in range(12):
    colour_i = (0, 0, 0, 0, 0, 0, 1, 1, 2, 3, 4, 0)[n]
    ob, od = random.uniform(-0.022, 0.022), random.uniform(-0.016, 0.016)
    drop, reach, spread = random.uniform(0.8, 1.25), random.uniform(0.75, 1.2), random.uniform(-0.1, 0.09)
    run = -0.1 + ob
    lift = -0.062 + od
    forward = n < 8
    if forward:   # cut end fed from the front: pulled out through the hole, then dragged aft by the airflow
        intact_p = [at(a, run, lift) for a in (-0.82, -0.55, -0.32, -0.22, -0.14, -0.09, -0.05, -0.02)]
        yanked = [at(-0.82, run, lift), at(-0.55, run, lift), at(-0.32, run, lift), at(-0.17, run, lift + 0.01),
                  at(-0.07, -0.06 + ob, 0.03), at(0.0, -0.12 + ob, 0.11 * reach), at(0.04, -0.27 * drop, 0.14 * reach),
                  at(0.08, -0.44 * drop, 0.11 * reach)]
        stream = [at(-0.82, run, lift), at(-0.55, run, lift), at(-0.32, run, lift), at(-0.17, run, lift + 0.01),
                  at(-0.05, -0.09 + ob, 0.04), at(0.09 * reach, -0.17 + spread * 0.7, 0.09), at(0.22 * reach, -0.27 + spread, 0.08 + od * 2),
                  at(0.36 * reach, -0.37 * drop + spread * 1.3, 0.07 + od * 3)]
    else:         # aft stub: flops out of the lower edge and hangs
        intact_p = [at(a, run, lift) for a in (0.82, 0.55, 0.32, 0.22, 0.14, 0.09, 0.05, 0.02)]
        yanked = [at(0.82, run, lift), at(0.55, run, lift), at(0.32, run, lift), at(0.18, run, lift),
                  at(0.1, -0.14 + ob, 0.02), at(0.08, -0.22, 0.08 * reach), at(0.08, -0.31 * drop, 0.07), at(0.09, -0.4 * drop, 0.05)]
        stream = [at(0.82, run, lift), at(0.55, run, lift), at(0.32, run, lift), at(0.18, run, lift),
                  at(0.11, -0.15 + ob, 0.03), at(0.15, -0.23, 0.09), at(0.23 * reach, -0.29 + spread, 0.09), at(0.31 * reach, -0.33 + spread, 0.08)]
    wire(f"Wire_{n + 1}", wire_mats[colour_i], random.uniform(0.0048, 0.0072), [intact_p, yanked, stream], 0.5)

# ---------------------------------------------------------------- the bird: hits and breaks up like a splash of water
feather_white = material("bird_white", (236, 236, 232), 0.65)
feather_grey = material("bird_grey", (126, 136, 148), 0.65)
feather_black = material("bird_black", (28, 30, 34), 0.6)
beak_mat = material("bird_beak", (240, 168, 30), 0.45)
BIRD_SIZE = 1.3


def empty(name, parent=None, loc=(0, 0, 0)):
    o = bpy.data.objects.new(name, None)
    PLANE.objects.link(o)
    o.parent = parent
    o.location = loc
    o.rotation_mode = "QUATERNION" if parent is None else "XYZ"
    return o


bird = empty("Bird")
bird_parts = []


def part(o, parent=bird):
    o.parent = parent
    bird_parts.append(o)
    return o


part(loft("Bird_Body", [circle("x", (x, 0, z), rr, 24) for x, rr, z in
                        ((-.27, .015, .01), (-.19, .068, 0), (-.07, .112, -.008), (.05, .11, 0), (.14, .078, .018), (.19, .055, .032))], feather_white))
part(loft("Bird_Head", [circle("x", (x, 0, .042), rr, 20) for x, rr in
                        ((.155, .035), (.19, .062), (.235, .068), (.275, .05), (.298, .024))], feather_white))
part(loft("Bird_Beak", [circle("x", (x, 0, z), rr, 10) for x, rr, z in ((.29, .026, .036), (.34, .017, .032), (.39, .002, .018))], beak_mat))
for side in (1, -1):
    part(loft("Bird_Eye", [circle("y", (.255, side * (.058 + dy), .062), rr, 10) for dy, rr in ((-.008, .008), (0, .015), (.009, .006))], feather_black))
part(loft("Bird_Tail", [[Vector((-.2, -.035, z)), Vector((-.43, -.12, z)), Vector((-.46, 0, z)), Vector((-.43, .12, z)), Vector((-.2, .035, z))]
                        for z in (.004, .018)], feather_grey))
wings = []
span = [(0, .07, -.11), (.2, .095, -.125), (.38, .075, -.135), (.5, .035, -.14), (.62, -.025, -.14), (.7, -.1, -.12)]
for side in (1, -1):
    pivot = empty(f"Bird_Shoulder_{side}", bird, (0, side * .075, .035))
    rings = []
    for y, le, te in span:
        mid = le * 0.6 + te * 0.4
        thick = .018 * (1 - y / .78)
        rings.append([Vector((le, side * y, 0)), Vector((mid, side * y, thick)), Vector((te, side * y, 0)), Vector((mid, side * y, -thick))])
    w = loft("Bird_Wing", rings, feather_grey)
    w.data.materials.append(feather_black)
    for p in w.data.polygons:
        if abs(p.center.y) > .52:
            p.material_index = 1
    part(w, pivot)
    wings.append((side, pivot))

q_fly = flight.to_track_quat("X", "Z")
touch = contact - flight * 0.32 * BIRD_SIZE + normal * 0.07
start = touch - flight * 4.2
for f in range(1, HIT + 4):
    flap = math.sin(2 * math.pi * 1.7 * f / FPS)
    k = min(max((f - HIT) / 3.0, 0), 1)
    if f <= HIT:
        pos = start.lerp(touch, (f - 1) / (HIT - 1))
    else:
        pos = touch + (contact - normal * 0.05 - touch) * k
    bird.location = pos
    bird.rotation_quaternion = q_fly
    bird.scale = (BIRD_SIZE * (1 - 0.75 * k), BIRD_SIZE * (1 + 0.35 * k), BIRD_SIZE * (1 + 0.35 * k))
    for ch in ("location", "rotation_quaternion", "scale"):
        bird.keyframe_insert(ch, frame=f)
    for side, pivot in wings:
        pivot.rotation_euler = (side * (0.68 * flap * (1 - k) - 0.8 * k), 0, side * 0.8 * k)
        pivot.keyframe_insert("rotation_euler", frame=f)
for o in bird_parts:
    show_from(o, 1, HIT + 2)

leaf = [(-.07, 0, 0), (-.03, .017, .004), (.025, .021, .006), (.08, 0, 0), (.025, -.021, .006), (-.03, -.017, .004)]
meshes = []
for mat_ in (feather_white, feather_grey, feather_black):
    o = make("Feather_Shape", leaf, [tuple(range(6))], mat_, recalc=False, sharp=0)
    meshes.append(o.data)
    bpy.data.objects.remove(o, do_unlink=True)
side_a = normal.orthogonal().normalized()
side_b = normal.cross(side_a)
for n in range(150):
    o = bpy.data.objects.new(f"Feather_{n}", meshes[(0, 0, 0, 0, 1, 2)[n % 6]])
    PLANE.objects.link(o)
    ang = random.uniform(0, 2 * math.pi)
    vel = (side_a * math.cos(ang) + side_b * math.sin(ang)) * random.uniform(0.3, 3.0) + normal * random.uniform(0.2, 1.8) + AFT * random.uniform(0, 2.2)
    size = random.uniform(0.3, 0.95)
    o.scale = (size, size, size)
    o.rotation_euler = rand_vec(3)
    born = HIT + random.choice((1, 1, 2, 2, 3, 4))
    show_from(o, born)
    blow(o, born, contact + normal * 0.1 + rand_vec(0.08), vel, random.uniform(1.3, 3.2), rand_vec(8), fall=0.2)

# ---------------------------------------------------------------- mid-air backdrop and light
for o in bpy.data.objects:
    if o.name in ("Floor", "Taxi_Line") or o.name.startswith("Gear_"):
        o.hide_render = o.hide_viewport = True

nt = scene.world.node_tree
nt.nodes.clear()
tc = nt.nodes.new("ShaderNodeTexCoord")
xyz = nt.nodes.new("ShaderNodeSeparateXYZ")
mr = nt.nodes.new("ShaderNodeMapRange")
mr.inputs["From Min"].default_value = -1
mr.inputs["From Max"].default_value = 1
cr = nt.nodes.new("ShaderNodeValToRGB")
bg = nt.nodes.new("ShaderNodeBackground")
out = nt.nodes.new("ShaderNodeOutputWorld")
nt.links.new(tc.outputs["Generated"], xyz.inputs[0])
nt.links.new(xyz.outputs["Z"], mr.inputs["Value"])
nt.links.new(mr.outputs["Result"], cr.inputs["Fac"])
nt.links.new(cr.outputs["Color"], bg.inputs["Color"])
nt.links.new(bg.outputs[0], out.inputs["Surface"])
els = cr.color_ramp.elements
els[0].position, els[0].color = 0.0, (0.16, 0.2, 0.27, 1)
els[1].position, els[1].color = 1.0, (0.05, 0.16, 0.45, 1)
for pos_, col in ((0.40, (0.36, 0.47, 0.62, 1)), (0.50, (0.72, 0.8, 0.9, 1)), (0.64, (0.24, 0.45, 0.78, 1))):
    els.new(pos_).color = col
bg.inputs["Strength"].default_value = 0.65
sun = bpy.data.objects["Sun"]
sun.data.energy = 2.2
sun.rotation_euler = (-Vector((0.62, -0.46, 0.64)).normalized()).to_track_quat("-Z", "Y").to_euler()
scene.view_settings.exposure = -0.3
scene.eevee.use_raytracing = False

# ---------------------------------------------------------------- camera: watch it arrive, then move in on the damage
cam = scene.camera
cam.data.shift_x = cam.data.shift_y = 0
cam.rotation_mode = "XYZ"
wide = (Vector((8.3, -8.3, 6.2)), Vector((1.9, -4.42, 4.15)), 60)
close = (Vector((4.6, -5.8, 4.66)), Vector((1.85, -3.89, 4.1)), 68)
for f in range(1, END + 1):
    k = min(max((f - HIT - 6) / 36, 0), 1)
    k = k * k * (3 - 2 * k)
    drift = min(max((f - HIT - 42) / 54, 0), 1)
    loc = wide[0].lerp(close[0], k) + Vector((0.25, -0.15, 0.04)) * drift
    cam.location = loc
    cam.rotation_euler = (wide[1].lerp(close[1], k) - loc).to_track_quat("-Z", "Y").to_euler()
    cam.data.lens = wide[2] + (close[2] - wide[2]) * k
    cam.keyframe_insert("location", frame=f)
    cam.keyframe_insert("rotation_euler", frame=f)
    cam.data.keyframe_insert("lens", frame=f)

scene.frame_start, scene.frame_end = 1, END
scene.render.fps = FPS
scene.render.resolution_x, scene.render.resolution_y = 1280, 720
scene.eevee.taa_render_samples = 32
scene.frame_set(1)
bpy.ops.wm.save_as_mainfile(filepath=BASE + r"\bird_strike.blend")
print("ok; petal faces", len(petal_faces), "split verts", len(copies), "shards", len(groups))
