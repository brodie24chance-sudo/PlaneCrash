"""Builds the DC-9-10 in the white and red demonstrator colours. Run inside Blender with dc9.blend open
(export_jet.py does it). The shape numbers are the ones in Assets/Game/Scripts/Dc9.cs: keep them in step.
d is metres aft of the nose; nose -Y, Z up, left +X."""
import os

NAME = "dc9"
Y_OFF = 15.0
D_END = 29.3
_kit = os.path.join(r"C:\UnityProjects\PlaneCrash", "jetkit.py")
exec(compile(open(_kit, encoding="utf-8").read(), _kit, "exec"))

WHITE = (236, 237, 232)
RED = (214, 52, 40)
white = material("white", WHITE, 0.2)
belly = material("belly_grey", (176, 182, 190), 0.28, 0.45)
wing_m = material("wing_grey", (174, 180, 188), 0.26, 0.6)
flapm = material("flap_grey", (156, 162, 173), 0.3, 0.55)
nacelle = material("nacelle_grey", (218, 222, 228), 0.22, 0.55)
letters = material("engine_letters", (24, 24, 28), 0.4)

# ---------------------------------------------------------------- fuselage
_d = (0, .2, .5, 1, 1.6, 2.3, 3, 4, 5, 6.5, 20, 22, 24, 26, 28, 29.3)
_top = (2.85, 3.22, 3.48, 3.8, 4.2, 4.54, 4.7, 4.8, 4.84, 4.85, 4.85, 4.85, 4.8, 4.65, 4.35, 4.05)
_belly = (2.85, 2.5, 2.27, 2.02, 1.78, 1.57, 1.43, 1.31, 1.27, 1.25, 1.25, 1.42, 1.88, 2.52, 3.2, 3.7)
_half = (0, .34, .58, .86, 1.12, 1.35, 1.5, 1.62, 1.66, 1.67, 1.67, 1.6, 1.4, 1.05, .56, .14)
_wide = (2.85, 2.85, 2.87, 2.9, 2.93, 2.96, 3.0, 3.03, 3.04, 3.05, 3.05, 3.1, 3.25, 3.5, 3.75, 3.9)
fuselage_shape(list(zip(_d, _top, _belly, _half, _wide)), 6.5, (9.6, 11.8, 16.6, 19.0), (1.74, 1.9, .78))
openings([("Nose", 2.10, 4.35, 0.00, 0.48, 2.45), ("MainIn", 15.15, 16.45, 0.25, 1.55, 2.62)])

# ---------------------------------------------------------------- livery
lv = Livery(WHITE, 0.2)
lv.paint(lv.Z - 1.85, (186, 192, 200), rough=0.28, metal=0.4)
GLASS, FRAME = (30, 46, 70), (190, 66, 54)

# the red band: a point under the radome, along the windows, then curving up behind the engines to the fin
spine = [(19.9, 3.58, .26), (20.7, 3.62, .26), (21.4, 3.75, .26), (22.0, 3.98, .255), (22.45, 4.27, .245),
         (22.85, 4.5, .22), (23.35, 4.64, .17), (23.9, 4.72, .10)]
upper, lower = [], []
for i, (d, z, h) in enumerate(spine):
    a, b = spine[max(i - 1, 0)], spine[min(i + 1, len(spine) - 1)]
    ex, ez = b[0] - a[0], b[1] - a[1]
    k = h / math.hypot(ex, ez)
    upper.append((d - ez * k, z + ex * k))
    lower.append((d + ez * k, z - ex * k))
band = [(0.55, 2.97), (1.5, 3.24), (2.8, 3.48), (4.6, 3.84)] + upper + lower[::-1] + [(4.8, 3.32), (2.9, 3.14), (1.4, 3.0), (0.55, 2.79)]
lv.paint(lv.poly(slice(None), band), RED, rough=0.18)

# frame joints
for seam in (0.95, 3.4, 5.6, 8.2, 10.8, 13.4, 16.0, 18.6, 21.4, 24.2, 27.0):
    c = lv.cols(seam - .05, seam + .05)
    a = np.clip(0.5 - (np.abs(lv.ds[c] - seam) - 0.006) / 0.007, 0, 1)
    lv.img[:, c] *= (1 - 0.12 * a)[None, :, None].astype(np.float32)


def window(cd, cz=3.58, hw=.125, hh=.17):
    c = lv.cols(cd - .3, cd + .3)
    sd = lv.rbox(c, cd, cz, hw, hh, min(hw, hh) * .85)
    lv.paint(sd - .028, (224, 206, 204), c, rough=0.3, metal=0.5)
    lv.paint(sd, GLASS, c, rough=0.05, metal=0.45)


for i in range(27):
    window(6.0 + i * .53)

# front door, the two over-wing exits a side, and the little aft service door
for cd, hw, hh in ((4.75, .42, .88), ):
    c = lv.cols(cd - .8, cd + .8)
    lv.paint(np.abs(lv.rbox(c, cd, 3.42, hw, hh, .16)) - .022, FRAME, c)
    window(cd, 3.82, .08, .11)
for cd in (6.0 + 13 * .53, 6.0 + 14 * .53):
    c = lv.cols(cd - .6, cd + .6)
    lv.paint(np.abs(lv.rbox(c, cd, 3.55, .235, .46, .12)) - .017, FRAME, c)
c = lv.cols(19.9, 21.3)
lv.paint(np.abs(lv.rbox(c, 20.6, 3.4, .36, .68, .14)) - .018, FRAME, c, mask=(lv.X[:, c] < 0))
for cd in (7.6, 18.0):
    c = lv.cols(cd - 1.0, cd + 1.0)
    lv.paint(np.abs(lv.rbox(c, cd, 2.05, .62, .42, .12)) - .015, (156, 162, 174), c, mask=(lv.X[:, c] < 0))

# the flight deck: windscreen, two side panes and the eyebrow window each side
c = lv.cols(0.9, 3.5)
panes = [[(1.22, 3.60), (1.80, 4.05), (2.02, 4.06), (1.74, 3.60)],
         [(1.82, 3.60), (2.10, 4.08), (2.50, 4.18), (2.40, 3.63)],
         [(2.49, 3.64), (2.60, 4.18), (3.06, 4.17), (3.12, 3.70)],
         [(2.46, 4.31), (2.70, 4.46), (3.02, 4.47), (2.90, 4.31)]]
for p in panes:
    lv.paint(lv.poly(c, p) - .05, (34, 36, 42), c, rough=0.18, metal=0.2)
for p in panes:
    lv.paint(np.maximum(lv.poly(c, p), .028 - np.abs(lv.X[:, c])), (46, 70, 102), c, rough=0.04, metal=0.6)

# the black radome on the very tip
c = lv.cols(0.0, 0.8)
lv.paint(np.broadcast_to((lv.ds[c] - .42)[None, :], lv.Z[:, c].shape), (16, 17, 20), c, rough=0.35, metal=0.0)

paint_mat = textured("fuselage_paint", image("dc9_fuselage_color", lv.img, lv.w, lv.h),
                     image("dc9_fuselage_metal_rough", lv.orm, lv.w, lv.h, data=True))

SECTIONS = [("Fuselage_Nose", 0.0, 5.0), ("Fuselage_Cabin_1", 5.0, 9.2), ("Fuselage_Cabin_2", 9.2, 13.4),
            ("Fuselage_Cabin_3", 13.4, 17.6), ("Fuselage_Cabin_4", 17.6, 21.8), ("Fuselage_Tail_Cone", 21.8, 29.3)]
fuselage_mesh(paint_mat, SECTIONS, {"Nose": (0.48, -86), "MainIn": (0.25, 78)}, {"Nose": "nose", "MainIn": "main"}, step=0.36, aft=20.0)

# ---------------------------------------------------------------- wing: no leading edge slats on the short one
wing_le = lambda s: float(np.interp(s, [0, 1.67, 13.6], [10.7, 11.6, 17.9]))
wing_te = lambda s: float(np.interp(s, [1.67, 4.6, 13.6], [16.7, 16.85, 19.15]))
wing_z = lambda s: 1.9 + (s - 1.67) * .05
wing_t = lambda s: float(np.interp(s, [1.67, 4.6, 13.6], [.12, .108, .095]))
wing(wing_m, flapm,
     [("Wing_Inner", 1.4, 5.0), ("Wing_Mid", 5.0, 9.4), ("Wing_Outer", 9.4, 13.6)],
     [("Flap_Inner", 1.85, 4.6, .22), ("Flap_Outer", 4.7, 9.2, .27), ("Aileron_Outer", 9.4, 12.9, .24)],
     [(2.1, 4.4), (5.0, 8.9)], 13.6, spoiler_chord=.55, fairings=(3.3, 6.9), flap_angle=-46.0, flap_slide=(0, .45, -.14))

# ---------------------------------------------------------------- T tail
FIN_TOP = 8.05
stab_le = lambda s: 27.5 + s * .55
stab_te = lambda s: 30.45 + s * .24
tailplane(wing_m, flapm, .1, 5.6, stab_le, stab_te, lambda s: stab_te(s) - .32 * (stab_te(s) - stab_le(s)),
          lambda s: FIN_TOP + .06 - s * .006, [("Elevator", .45, 5.35)])

# the fin: white, with the red bent arrow, pointing the same way on both sides
TW = TH = 1024
FIN_D0, FIN_Z0, FIN_W, FIN_H = 22.5, 4.2, 9.0, 4.4
D = np.broadcast_to((FIN_D0 + (np.arange(TW) + .5) / TW * FIN_W)[None, :], (TH, TW)).astype(np.float32)
Z = np.broadcast_to((FIN_Z0 + (np.arange(TH) + .5) / TH * FIN_H)[:, None], (TH, TW)).astype(np.float32)
art = np.empty((TH, TW, 3), np.float32)
art[:] = np.float32(WHITE) / 255


def poly_sd(pts):
    d = np.full(D.shape, 1e9)
    sign = np.ones(D.shape)
    j = len(pts) - 1
    for i in range(len(pts)):
        ey, ez = pts[j][0] - pts[i][0], pts[j][1] - pts[i][1]
        wy, wz = D - pts[i][0], Z - pts[i][1]
        h = np.clip((wy * ey + wz * ez) / (ey * ey + ez * ez), 0, 1)
        d = np.minimum(d, (wy - ey * h) ** 2 + (wz - ez * h) ** 2)
        c1, c2, c3 = Z >= pts[i][1], Z < pts[j][1], ey * wz > ez * wy
        sign = np.where((c1 & c2 & c3) | (~c1 & ~c2 & ~c3), -sign, sign)
        j = i
    return (sign * np.sqrt(d)).astype(np.float32)


arrow = [(24.7, 5.4), (27.35, 7.5), (25.85, 5.98), (27.45, 5.62)]
a = np.clip(.5 - poly_sd(arrow) / .012, 0, 1).astype(np.float32)[..., None]
art[:] += (np.float32(RED) / 255 - art) * a

fin_mat = textured("fin_paint", image("dc9_fin_color", art, TW, TH), rough=0.2)
fin_le = lambda z: 23.0 + (z - 4.5) * .95
fin_te = lambda z: 28.4 + (z - 4.5) * .5
fin(fin_mat, 4.35, FIN_TOP - .05, FIN_TOP + .12, fin_le, fin_te, lambda z: fin_te(z) - .29 * (fin_te(z) - fin_le(z)),
    [("Rudder", 4.95, 7.75)], FIN_D0, FIN_Z0, FIN_W, FIN_H, 26.0, flip=False)
# the bullet fairing where the tailplane crosses the fin
loft("Fin_Bullet", [circle("y", (0, d - Y_OFF, FIN_TOP + .06), r, 16)
                    for d, r in ((25.9, .015), (26.4, .13), (27.2, .21), (28.6, .22), (29.8, .16), (30.7, .02))], white)

# ---------------------------------------------------------------- two JT8Ds on the rear fuselage
ENGINE_X, ENGINE_Z, INLET = 2.72, 3.55, 20.7
COWL = [(.25, .70), (.9, .75), (2.5, .745), (3.6, .68), (4.5, .61), (5.3, .55), (5.95, .50), (5.95, .43), (5.35, .45)]
for side, S in ((1, "L"), (-1, "R")):
    origin = Vector((side * ENGINE_X, INLET - Y_OFF, ENGINE_Z))
    axis = Vector((0, 1, 0))
    revolve(f"Engine_Cowl_{S}", origin, axis, COWL, nacelle)
    revolve(f"Engine_Lip_{S}", origin, axis, [(.4, .575), (.14, .585), (.03, .63), (0, .655), (.03, .68), (.25, .70)], silver)
    revolve(f"Engine_Duct_{S}", origin, axis, [(.4, .575), (1.0, .58)], duct)
    revolve(f"Engine_Fan_Back_{S}", origin, axis, [(.95, .578), (1.0, .578)], black, caps=True)
    for n, (dy, r) in enumerate(((4.4, .622), (4.95, .578))):
        revolve(f"Engine_Reverser_Seam_{n}_{S}", origin, axis, [(dy, r), (dy + .045, r - .003)], black)
    revolve(f"Engine_Core_{S}", origin, axis, [(5.3, .44), (6.1, .36), (6.1, .31)], steel)
    revolve(f"Engine_Exhaust_Cone_{S}", origin, axis, [(5.6, .20), (6.0, .18), (6.5, .02)], duct, caps=True)
    fan(S, origin, axis, .56, .72, .21, 26, titanium, white)

    # the stub wing that carries it
    rings = []
    for x in (1.15, 1.55, 1.95, 2.12):
        lead, trail = 22.0 + (x - 1.15) * .25, 24.9 + (x - 1.15) * .1
        ring = []
        for f, up in ((0, 0), (.25, 1), (.65, .7), (1, 0), (.65, -.7), (.25, -1)):
            ring.append(Vector((side * x, lead + f * (trail - lead) - Y_OFF, ENGINE_Z - .03 + up * .13)))
        rings.append(ring)
    loft(f"Pylon_Aft_{S}", rings, nacelle)

    # "DC-9" on the outer face, wrapped on to the nacelle
    tall, centre = .54, INLET + 2.2
    k = tall / 6
    left = -text_width("DC-9", tall) / 2
    verts, faces = [], []
    radius = lambda d: float(np.interp(d - INLET, [p[0] for p in COWL[:6]], [p[1] for p in COWL[:6]])) + .006

    def on_cowl(u, v):
        d = centre + side * (u + v * .18)                    # leaning, like the real lettering
        r = radius(d)
        a = math.asin(max(-1.0, min(1.0, v / r)))
        return Vector((side * (ENGINE_X + r * math.cos(a)), d - Y_OFF, ENGINE_Z + r * math.sin(a)))

    for i, ch in enumerate("DC-9"):
        x0 = left + i * 5.6 * k
        for ax, ay, bx, by in STROKES[ch]:
            p0 = Vector((x0 + ax * k, ay * k - tall / 2, 0))
            p1 = Vector((x0 + bx * k, by * k - tall / 2, 0))
            way = (p1 - p0).normalized()
            across = Vector((-way.y, way.x, 0)) * tall * .095
            p0, p1 = p0 - way * tall * .06, p1 + way * tall * .06
            base = len(verts)
            for j in range(5):
                p = p0.lerp(p1, j / 4)
                for sign in (-1, 1):
                    q = p + across * sign
                    verts.append(on_cowl(q.x, q.y))
                if j:
                    faces.append((base + 2 * j - 2, base + 2 * j - 1, base + 2 * j + 1, base + 2 * j))
    # face them outwards
    out = []
    for f in faces:
        n = (verts[f[1]] - verts[f[0]]).cross(verts[f[3]] - verts[f[0]])
        out.append(f if n.x * side > 0 else tuple(reversed(f)))
    make(f"Engine_Letters_{S}", verts, out, letters, recalc=False, sharp=0)

# ---------------------------------------------------------------- landing gear
# nose: twin wheels, folds forward
y = 3.8 - Y_OFF
objs = [tube("Gear_Nose_Strut", (0, y, 1.8), (0, y, .9), .095, steel),
        tube("Gear_Nose_Piston", (0, y, .95), (0, y, .38), .062, chrome),
        tube("Gear_Nose_Axle", (-.26, y, .38), (.26, y, .38), .05, steel),
        tube("Gear_Nose_Link_A", (0, y + .08, .96), (0, y + .27, .7), .027, steel),
        tube("Gear_Nose_Link_B", (0, y + .27, .7), (0, y + .06, .46), .027, steel),
        boxes("Gear_Nose_Plate", [((0, y + .18, 1.3), (.34, .035, .46), 0)], white)]
for side, S in ((1, "L"), (-1, "R")):
    objs += wheel(f"Gear_Nose_Wheel_{S}", (side * .23, y, .38), .38, .115)
leg_motion("nose", (0, y, 1.8), (1, 0, 0), -100.0, objs, (0, 0, .2))

# mains: twin wheels, fold inboard into the belly
for side, S in ((1, "L"), (-1, "R")):
    x, y = side * 2.5, 15.8 - Y_OFF
    objs = [tube(f"Gear_Main_Strut_{S}", (x, y, 2.05), (x, y, 1.1), .12, steel),
            tube(f"Gear_Main_Piston_{S}", (x, y, 1.15), (x, y, .52), .09, chrome),
            tube(f"Gear_Main_Brace_{S}", (x, y - .05, 1.3), (x, y - .5, 1.9), .05, steel),
            tube(f"Gear_Main_Link_A_{S}", (x, y + .13, 1.2), (x, y + .36, .9), .035, steel),
            tube(f"Gear_Main_Link_B_{S}", (x, y + .36, .9), (x, y + .1, .62), .035, steel),
            tube(f"Gear_Main_Axle_{S}", (x - .36, y, .52), (x + .36, y, .52), .07, steel)]
    pivot, slide = (x, y, 2.05), (-side * .05, 0, -.13)
    objs.append(stowed_door(f"Gear_Main_Door_{S}", side, pivot, (0, 1, 0), side * 88.0, slide, (1.75, 2.35), (15.35, 16.25), belly))
    for n, dx in (("1", -.3), ("2", .3)):
        objs += wheel(f"Gear_Main_Wheel_{n}_{S}", (x + dx, y, .52), .52, .19)
    leg_motion("main_" + S, pivot, (0, 1, 0), side * 88.0, objs, slide)

# ---------------------------------------------------------------- aerials and beacon
for n, d in enumerate((7.0, 15.5), 1):
    slab(f"Antenna_{n}", [(d - .18, 4.82), (d + .18, 4.82), (d + .24, 5.18), (d + .08, 5.18)], 0, .018, white)
slab("Antenna_Belly_1", [(8.4, 1.28), (8.75, 1.28), (8.82, .98), (8.66, .98)], 0, .018, white)
loft("Beacon_Top", [circle("z", (0, 11.5 - Y_OFF, z), r, 12) for z, r in ((4.83, .1), (4.91, .085), (4.96, .02))], red)

# ---------------------------------------------------------------- inside
FLOOR = 2.65
cabin_shell(4.3, 21.8, FLOOR, frames=(2.8, 26.2, 1.3))
seat_rows("Interior_Seats", 6.1, 20.2, .84, (1.17, .70, -.26, -.71, -1.16), FLOOR, .42)
bins = []
for d in np.arange(5.6, 19.8, 2.0):
    x = min(inner_half(float(d), 4.35, .15), inner_half(float(d) + 2, 4.35, .15)) - .22
    for side in (-1, 1):
        bins.append(((side * x, d + 1 - Y_OFF, 4.22), (.38, 1.92, .26), 0))
boxes("Interior_Panels_Bins", bins, i_panel)
blocks = []
for d, xs, size in ((5.35, (-.8,), (.7, .5, 1.5)), (21.0, (-.68, .68), (.66, .7, 1.45))):
    for x in xs:
        blocks.append(((x, d - Y_OFF, FLOOR + size[2] / 2), size, 0))
boxes("Interior_Panels_Galleys", blocks, i_panel)
flight_deck(2.35, 2.9, .82, 4.35, engineer=False, tall=1.55)
pods = []
for d0, d1 in ((6.2, 10.2), (17.4, 20.6)):
    floor_strip(f"Interior_Floor_Hold_{int(d0)}", d0, d1, 1.65, i_floor, .2)
    d = d0 + .6
    while d < d1 - .5:
        pods.append(((0, d - Y_OFF, 2.1), (1.5, .9, .66), 0))
        d += 1.1
boxes("Interior_Cargo", pods, i_cargo)

display_scene()
pose()
