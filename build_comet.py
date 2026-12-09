"""Builds the de Havilland Comet 1 prototype G-ALVG in bare polished metal. Run inside Blender with
comet.blend open (export_jet.py does it). The shape numbers are the ones in Assets/Game/Scripts/Comet.cs:
keep them in step. d is metres aft of the nose; nose -Y, Z up, left +X."""
import os

NAME = "comet"
Y_OFF = 13.5
D_END = 28.4
_kit = os.path.join(r"C:\UnityProjects\PlaneCrash", "jetkit.py")
exec(compile(open(_kit, encoding="utf-8").read(), _kit, "exec"))

METAL = (196, 202, 212)
INK = (24, 28, 40)
wing_m = material("wing_grey", (190, 196, 206), 0.24, 0.9)
flapm = material("flap_grey", (172, 178, 190), 0.3, 0.9)

# ---------------------------------------------------------------- fuselage
_d = (0, .15, .4, .8, 1.3, 2, 2.8, 3.8, 5, 6, 17, 19.5, 22, 24.5, 26.5, 28.4)
_top = (2.8, 3.17, 3.48, 3.82, 4.12, 4.4, 4.58, 4.68, 4.7, 4.7, 4.7, 4.68, 4.58, 4.4, 4.15, 3.85)
_belly = (2.8, 2.45, 2.2, 1.98, 1.82, 1.69, 1.6, 1.56, 1.55, 1.55, 1.55, 1.68, 2.08, 2.65, 3.15, 3.6)
_half = (0, .38, .65, .93, 1.15, 1.34, 1.47, 1.54, 1.56, 1.56, 1.56, 1.48, 1.22, .84, .48, .1)
_wide = (2.8, 2.8, 2.82, 2.86, 2.92, 2.99, 3.05, 3.1, 3.12, 3.12, 3.12, 3.16, 3.3, 3.5, 3.65, 3.73)
fuselage_shape(list(zip(_d, _top, _belly, _half, _wide)), 6.0, (8.5, 11.0, 17.5, 20.0), (1.75, 2.1, .66))
openings([("Nose", 3.15, 5.85, 0.00, 0.55, 2.70)])

# ---------------------------------------------------------------- bare metal
lv = Livery(METAL, 0.2, 0.92)
# no two sheets of polished aluminium shine alike
rng = np.random.default_rng(7)
edges_d = [0, 1.2, 2.6, 4.2, 5.8, 7.4, 9.0, 10.6, 12.2, 13.8, 15.4, 17.0, 18.6, 20.2, 21.8, 23.4, 25.0, 26.6, D_END]
for d0, d1 in zip(edges_d, edges_d[1:]):
    c = lv.cols(d0, d1 - .001)
    for r0 in range(0, lv.h, lv.h // 8):
        rows = slice(r0, r0 + lv.h // 8)
        lv.img[rows, c] = np.float32(METAL) / 255 * float(rng.uniform(.93, 1.04))
        lv.orm[rows, c, 1] = float(rng.uniform(.15, .27))
for seam in edges_d[1:-1]:
    c = lv.cols(seam - .04, seam + .04)
    a = np.clip(0.5 - (np.abs(lv.ds[c] - seam) - 0.006) / 0.006, 0, 1)
    lv.img[:, c] *= (1 - 0.22 * a)[None, :, None].astype(np.float32)
for r in range(lv.h // 16, lv.h, lv.h // 8):
    lv.img[r:r + 2] *= .84

GLASS, FRAME = (26, 38, 58), (84, 92, 108)


def window(cd, cz=3.70, hw=.17, hh=.175):
    c = lv.cols(cd - .35, cd + .35)
    sd = lv.rbox(c, cd, cz, hw, hh, .055)
    lv.paint(sd - .035, FRAME, c, rough=0.35, metal=0.7)
    lv.paint(sd, GLASS, c, rough=0.05, metal=0.45)


# the small square windows whose corners did for it
for i in range(14):
    window(5.9 + i * .95)

for cd, side in ((19.0, 1), (5.0, -1)):
    c = lv.cols(cd - .8, cd + .8)
    mask = lv.X[:, c] * side > 0
    lv.paint(np.abs(lv.rbox(c, cd, 3.45, .4, .76, .1)) - .018, FRAME, c, mask=mask)
    lv.paint(lv.rbox(c, cd, 3.82, .11, .13, .04), GLASS, c, mask=mask, rough=0.05)

# the windscreen, flush with the curve of the nose, as (d, height) in side view
c = lv.cols(0.7, 3.4)
panes = [[(0.98, 3.52), (1.28, 4.00), (1.76, 4.10), (1.62, 3.52)],
         [(1.72, 3.53), (1.88, 4.12), (2.40, 4.22), (2.42, 3.56)],
         [(2.52, 3.58), (2.52, 4.21), (3.00, 4.19), (3.06, 3.62)],
         [(1.92, 4.25), (2.18, 4.40), (2.62, 4.45), (2.55, 4.30)]]
for p in panes:
    lv.paint(lv.poly(c, p) - .05, (40, 44, 54), c, rough=0.3, metal=0.4)
for p in panes:
    lv.paint(np.maximum(lv.poly(c, p), .03 - np.abs(lv.X[:, c])), (38, 58, 86), c, rough=0.04, metal=0.6)

lv.words("DE HAVILLAND COMET", 8.3, 4.16, .38, INK, weight=.19, rough=0.45, metal=0.1)
lv.words("G-ALVG", 21.3, 3.98, .52, INK, weight=.17, rough=0.45, metal=0.1)

paint_mat = textured("fuselage_paint", image("comet_fuselage_color", lv.img, lv.w, lv.h),
                     image("comet_fuselage_metal_rough", lv.orm, lv.w, lv.h, data=True), metal=0.9)

SECTIONS = [("Fuselage_Nose", 0.0, 4.5), ("Fuselage_Cabin_1", 4.5, 9.0), ("Fuselage_Cabin_2", 9.0, 13.5),
            ("Fuselage_Cabin_3", 13.5, 18.0), ("Fuselage_Cabin_4", 18.0, 22.0), ("Fuselage_Tail_Cone", 22.0, 28.4)]
fuselage_mesh(paint_mat, SECTIONS, {"Nose": (0.55, -86)}, {"Nose": "nose"}, step=0.36, aft=17.0)

# ---------------------------------------------------------------- wing
wing_le = lambda s: float(np.interp(s, [0, 1.56, 6.5, 17.5], [9.4, 10.0, 11.9, 17.0]))
wing_te = lambda s: float(np.interp(s, [1.56, 6.5, 17.5], [18.2, 18.3, 19.3]))
wing_z = lambda s: 2.15 + (s - 1.56) * .07
wing_t = lambda s: float(np.interp(s, [1.56, 4.5, 8, 17.5], [.145, .135, .11, .095]))
wing(wing_m, flapm,
     [("Wing_Inner", 1.35, 8.0), ("Wing_Mid", 8.0, 12.5), ("Wing_Outer", 12.5, 17.5)],
     [("Flap_Inner", 4.7, 10.3, .2), ("Aileron_Inner", 10.4, 13.5, .22), ("Aileron_Outer", 13.6, 16.8, .22)],
     [(5.0, 9.8)], 17.5, spoiler_chord=.6, flap_angle=-50.0, flap_slide=(0, .15, -.08))
for side, S in ((1, "L"), (-1, "R")):
    tube(f"Wing_Probe_{S}", (side * 17.45, wing_le(17.45) - Y_OFF + .1, wing_z(17.45)),
         (side * 17.45, wing_le(17.45) - Y_OFF - 1.3, wing_z(17.45)), .028, steel, 8)

# ---------------------------------------------------------------- tail
stab_le = lambda s: 22.6 + (s - .5) * .55 + max(0.0, s - 6.5) ** 2 * .6
stab_te = lambda s: 26.0 + (s - .5) * .2 - max(0.0, s - 6.6) ** 2 * .35
tailplane(wing_m, flapm, .45, 7.25, stab_le, stab_te, lambda s: stab_te(s) - .32 * (stab_te(s) - stab_le(s)),
          lambda s: 3.55 + (s - .5) * .1, [("Elevator_In", 1.0, 4.0), ("Elevator_Out", 4.1, 6.8)])

# the tall fin with its round top
TW = TH = 512
FIN_D0, FIN_Z0, FIN_W, FIN_H = 20.5, 4.0, 7.8, 5.2
art = np.empty((TH, TW, 3), np.float32)
art[:] = np.float32(METAL) / 255
for r in range(40, TH, 74):
    art[r:r + 2] *= .9
for k in range(62, TW, 96):
    art[:, k:k + 2] *= .93
fin_mat = textured("fin_paint", image("comet_fin_color", art, TW, TH), rough=0.42, metal=0.7)
fin_le = lambda z: 21.3 + (z - 4.7) * .75 + max(0.0, z - 8.0) ** 2 * 1.1
fin_te = lambda z: 27.2 + (z - 4.7) * .1 - max(0.0, z - 8.1) ** 2 * .9
fin(fin_mat, 4.2, 8.75, 8.98, fin_le, fin_te, lambda z: fin_te(z) - .3 * (fin_te(z) - fin_le(z)),
    [("Rudder_Lower", 4.8, 6.6), ("Rudder_Upper", 6.7, 8.35)], FIN_D0, FIN_Z0, FIN_W, FIN_H, 24.5, fine=(8.05, 8.2, 8.35, 8.5, 8.65))


# ---------------------------------------------------------------- four Ghosts, buried in the wing roots
def oval(side, x, d, z, a, b, n=36):
    return [Vector((side * x + a * math.cos(2 * math.pi * k / n), d - Y_OFF, z + b * math.sin(2 * math.pi * k / n))) for k in range(n)]


for side, S in ((1, "L"), (-1, "R")):
    for tag, x in (("", 2.6), ("_O", 3.95)):
        E = S + tag
        le, te, z = wing_le(x), wing_te(x), wing_z(x)
        # the oval mouth in the leading edge
        loft(f"Engine_Lip_{E}", [oval(side, x, le + off, z, a, b) for off, a, b in
             ((.0, .46, .22), (-.2, .48, .24), (-.25, .53, .29), (-.15, .59, .35), (.14, .62, .37), (.6, .56, .27))], silver, caps=False)
        loft(f"Engine_Fan_Back_{E}", [oval(side, x, le + off, z, .46, .22) for off in (-.04, .0)], black)
        fan(E, Vector((side * x, le - .31 - Y_OFF, z)), Vector((0, 1, 0)), .205, .2, .085, 17, titanium, None)
        # the engine itself, hidden in the wing until something opens it up
        chord = te - le
        revolve(f"Engine_Cowl_{E}", Vector((side * x, le + .5 - Y_OFF, z)), Vector((0, 1, 0)),
                [(0, .22), (.8, .36), (chord - 3.4, .36), (chord - 2.4, .26)], duct, caps=True)
        # the jet pipe out of the trailing edge
        pipe = Vector((side * x, te - .85 - Y_OFF, z - .02))
        revolve(f"Engine_Core_{E}", pipe, Vector((0, 1, 0)), [(0, .20), (.55, .29), (1.4, .28), (1.4, .23), (.85, .23)], steel)
        revolve(f"Engine_Exhaust_Cone_{E}", pipe, Vector((0, 1, 0)), [(.85, .22), (1.05, .15), (1.3, .02)], duct, caps=True)

# ---------------------------------------------------------------- landing gear
# nose: twin wheels, folds back
y = 3.6 - Y_OFF
objs = [tube("Gear_Nose_Strut", (0, y, 1.95), (0, y, .95), .11, steel),
        tube("Gear_Nose_Piston", (0, y, 1.0), (0, y, .42), .07, chrome),
        tube("Gear_Nose_Axle", (-.3, y, .42), (.3, y, .42), .06, steel),
        tube("Gear_Nose_Link_A", (0, y - .09, 1.02), (0, y - .3, .76), .03, steel),
        tube("Gear_Nose_Link_B", (0, y - .3, .76), (0, y - .07, .5), .03, steel)]
for side, S in ((1, "L"), (-1, "R")):
    objs += wheel(f"Gear_Nose_Wheel_{S}", (side * .26, y, .42), .42, .13)
leg_motion("nose", (0, y, 1.95), (1, 0, 0), 96.0, objs, (0, 0, .15))

# mains: one big wheel in a fork, folding outwards into the wing
for side, S in ((1, "L"), (-1, "R")):
    x, y = side * 4.6, 15.2 - Y_OFF
    objs = [tube(f"Gear_Main_Strut_{S}", (x, y, 2.2), (x, y, 1.48), .14, steel),
            tube(f"Gear_Main_Piston_Crown_{S}", (x - .32, y, 1.48), (x + .32, y, 1.48), .09, chrome),
            tube(f"Gear_Main_Piston_A_{S}", (x - .29, y, 1.48), (x - .29, y, .68), .062, steel),
            tube(f"Gear_Main_Piston_B_{S}", (x + .29, y, 1.48), (x + .29, y, .68), .062, steel),
            tube(f"Gear_Main_Axle_{S}", (x - .34, y, .68), (x + .34, y, .68), .07, steel),
            tube(f"Gear_Main_Brace_{S}", (x, y - .1, 1.6), (x, y - .6, 2.15), .06, steel)]
    objs += wheel(f"Gear_Main_Wheel_{S}", (x, y, .68), .68, .21)
    pivot, slide = (x, y, 2.2), (0, 0, .31)
    objs.append(stowed_door(f"Gear_Main_Door_{S}", side, pivot, (0, 1, 0), -side * 92.0, slide, (4.75, 5.5), (14.75, 15.65), wing_m))
    leg_motion("main_" + S, pivot, (0, 1, 0), -side * 92.0, objs, slide)

# ---------------------------------------------------------------- aerials
for n, d in enumerate((7.0, 14.0), 1):
    slab(f"Antenna_{n}", [(d - .2, 4.68), (d + .2, 4.68), (d + .26, 5.02), (d + .08, 5.02)], 0, .018, silver)
loft("Beacon_Top", [circle("z", (0, 11.0 - Y_OFF, z), r, 12) for z, r in ((4.68, .09), (4.75, .07), (4.8, .015))], red)

# ---------------------------------------------------------------- inside
FLOOR = 2.75
cabin_shell(3.6, 22.6, FLOOR, frames=(2.0, 25.6, 1.3), stringers=12)
seat_rows("Interior_Seats", 6.0, 18.4, 1.0, (-1.03, -.60, .60, 1.03), FLOOR, .40)
bins = []
for d in np.arange(5.2, 19.5, 1.9):
    x = min(inner_half(float(d), 4.18, .14), inner_half(float(d) + 1.9, 4.18, .14)) - .18
    for side in (-1, 1):
        bins.append(((side * x, d + .95 - Y_OFF, 4.06), (.3, 1.82, .1), 0))
boxes("Interior_Panels_Racks", bins, i_panel)
blocks = []
for d in (4.35, 20.6):
    for x in (-.62, .62):
        blocks.append(((x, d - Y_OFF, FLOOR + .72), (.55, .6, 1.44), 0))
boxes("Interior_Panels_Galleys", blocks, i_panel)
flight_deck(1.95, 2.95, .78, 3.55, tall=1.4)
floor_strip("Interior_Floor_Hold", 6.0, 8.6, 1.98, i_floor, .2)
boxes("Interior_Cargo", [((0, d - Y_OFF, 2.35), (1.4, 1.0, .62), 0) for d in (6.7, 7.9)], i_cargo)

display_scene()
pose()
