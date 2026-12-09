"""Builds the DC-8-72, NASA's flying laboratory N817NA. Run inside Blender with dc8.blend open
(export_jet.py does it). The shape numbers are the ones in Assets/Game/Scripts/Dc8.cs: keep them in step.
d is metres aft of the nose; nose -Y, Z up, left +X."""
import os

NAME = "dc8"
Y_OFF = 22.5
D_END = 47.0
_kit = os.path.join(r"C:\UnityProjects\PlaneCrash", "jetkit.py")
exec(compile(open(_kit, encoding="utf-8").read(), _kit, "exec"))

WHITE = (238, 238, 234)
NAVY = (22, 48, 112)
white = material("white", WHITE, 0.2)
belly = material("belly_grey", (172, 178, 188), 0.28, 0.35)
wing_m = material("wing_grey", (170, 176, 186), 0.3, 0.4)
flapm = material("flap_grey", (150, 156, 169), 0.34, 0.4)

# ---------------------------------------------------------------- fuselage
_d = (0, .2, .5, 1, 1.6, 2.3, 3, 4, 5, 6.5, 8, 32, 35, 38, 41, 43.5, 45.5, 47)
_top = (3.75, 4.15, 4.42, 4.75, 5.15, 5.55, 5.82, 6, 6.08, 6.14, 6.15, 6.15, 6.14, 6.1, 6, 5.85, 5.65, 5.35)
_belly = (3.75, 3.4, 3.15, 2.9, 2.68, 2.5, 2.36, 2.22, 2.14, 2.07, 2.05, 2.05, 2.2, 2.65, 3.35, 4, 4.55, 5.1)
_half = (0, .34, .6, .9, 1.17, 1.39, 1.55, 1.7, 1.79, 1.85, 1.87, 1.87, 1.82, 1.62, 1.25, .85, .48, .12)
_wide = (3.75, 3.75, 3.78, 3.82, 3.88, 3.95, 4.02, 4.08, 4.12, 4.15, 4.15, 4.15, 4.2, 4.35, 4.6, 4.85, 5.05, 5.22)
fuselage_shape(list(zip(_d, _top, _belly, _half, _wide)), 8.0, (13.5, 17.5, 25.5, 30.0), (2.15, 2.75, .95))
openings([("Nose", 3.40, 6.40, 0.00, 0.62, 3.58), ("MainIn", 22.15, 24.85, 0.25, 1.75, 3.74)])

# ---------------------------------------------------------------- livery
lv = Livery(WHITE, 0.2)
lv.paint(lv.Z - 3.05, (176, 182, 192), rough=0.3, metal=0.35)
GLASS, FRAME = (30, 46, 70), (122, 132, 146)

# the blue cheatline: up from under the radome, through the windows, to a point under the fin
stripe = [(0.35, 3.98), (1.4, 4.52), (3.2, 4.70), (4.8, 5.18), (37.5, 5.18), (43.6, 5.50), (37.5, 4.52), (4.8, 4.52), (2.6, 4.28), (0.8, 3.80)]
lv.paint(lv.poly(slice(None), stripe), NAVY, rough=0.18)
c = lv.cols(3.6, 38.4)
lv.paint(lv.rbox(c, 21.0, 4.41, 16.3, .035, .03), (64, 122, 200), c)

# frame joints
for seam in (1.0, 4.2, 7.0, 10.5, 14.0, 17.5, 21.0, 24.5, 28.0, 31.5, 36.0, 40.0):
    c = lv.cols(seam - .05, seam + .05)
    a = np.clip(0.5 - (np.abs(lv.ds[c] - seam) - 0.007) / 0.008, 0, 1)
    lv.img[:, c] *= (1 - 0.14 * a)[None, :, None].astype(np.float32)


def window(cd, cz=4.85, hw=.17, hh=.215):
    c = lv.cols(cd - .35, cd + .35)
    sd = lv.rbox(c, cd, cz, hw, hh, min(hw, hh) * .8)
    lv.paint(sd - .035, (196, 203, 214), c, rough=0.3, metal=0.7)
    lv.paint(sd, GLASS, c, rough=0.05, metal=0.45)


# the DC-8's big, widely spaced windows
for i in range(31):
    window(7.1 + i * 1.02)

# passenger doors fore and aft, over-wing exits, and the main-deck cargo door on the left
for cd, hw in ((5.55, .45), (39.3, .43)):
    c = lv.cols(cd - .9, cd + .9)
    lv.paint(np.abs(lv.rbox(c, cd, 4.75, hw, .92, .15)) - .022, FRAME, c)
    window(cd, 5.18, .09, .12)
for cd in (18.65, 20.7):
    c = lv.cols(cd - .6, cd + .6)
    lv.paint(np.abs(lv.rbox(c, cd, 4.84, .3, .52, .12)) - .016, FRAME, c)
c = lv.cols(9.0, 13.6)
lv.paint(np.abs(lv.rbox(c, 11.3, 4.78, 1.7, 1.12, .2)) - .02, FRAME, c, mask=(lv.X[:, c] > 0))
for cd in (10.2, 30.2):
    c = lv.cols(cd - 1.3, cd + 1.3)
    lv.paint(np.abs(lv.rbox(c, cd, 3.05, .8, .55, .16)) - .016, (150, 158, 172), c, mask=(lv.X[:, c] < 0))

# flight deck glazing, as (d, height) in side view: three panes and an eyebrow a side
c = lv.cols(0.9, 3.8)
panes = [[(1.28, 4.80), (1.80, 5.23), (2.03, 5.22), (1.74, 4.80)],
         [(1.82, 4.80), (2.12, 5.24), (2.56, 5.37), (2.44, 4.82)],
         [(2.54, 4.83), (2.66, 5.38), (3.22, 5.36), (3.24, 4.85)],
         [(2.72, 5.50), (2.96, 5.68), (3.30, 5.69), (3.18, 5.50)]]
for p in panes:
    lv.paint(lv.poly(c, p) - .055, (22, 26, 34), c, rough=0.18, metal=0.2)
for p in panes:
    lv.paint(np.maximum(lv.poly(c, p), .03 - np.abs(lv.X[:, c])), (46, 70, 102), c, rough=0.04, metal=0.6)

# the two air-conditioning scoops under the chin
c = lv.cols(0.7, 2.0)
lv.paint(lv.rbox(c, 1.32, 2.96, .36, .13, .12), (188, 194, 204), c, rough=0.25, metal=0.8, mask=(np.abs(lv.X[:, c]) > .12))
lv.paint(lv.rbox(c, 1.28, 2.96, .26, .07, .065), (18, 20, 26), c, rough=0.5, mask=(np.abs(lv.X[:, c]) > .16))

lv.words("N817NA", 34.9, 5.60, .44, (28, 38, 72))

paint_mat = textured("fuselage_paint", image("dc8_fuselage_color", lv.img, lv.w, lv.h),
                     image("dc8_fuselage_metal_rough", lv.orm, lv.w, lv.h, data=True))

SECTIONS = [("Fuselage_Nose", 0.0, 7.0), ("Fuselage_Cabin_1", 7.0, 14.0), ("Fuselage_Cabin_2", 14.0, 21.0),
            ("Fuselage_Cabin_3", 21.0, 28.0), ("Fuselage_Cabin_4", 28.0, 36.0), ("Fuselage_Tail_Cone", 36.0, 47.0)]
fuselage_mesh(paint_mat, SECTIONS, {"Nose": (0.62, -86), "MainIn": (0.25, 78)}, {"Nose": "nose", "MainIn": "main"}, aft=32.0)

# ---------------------------------------------------------------- wing
wing_le = lambda s: float(np.interp(s, [0, 1.87, 22.6], [13.9, 15.2, 28.9]))
wing_te = lambda s: float(np.interp(s, [1.87, 8, 22.6], [24.6, 25.6, 31.5]))
wing_z = lambda s: 2.75 + (s - 1.87) * .11
wing_t = lambda s: float(np.interp(s, [1.87, 8, 22.6], [.12, .105, .095]))
wing(wing_m, flapm,
     [("Wing_Inner", 1.6, 9.4), ("Wing_Mid", 9.4, 17.6), ("Wing_Outer", 17.6, 22.6)],
     [("Flap_Inner", 2.1, 7.2, .24), ("Aileron_Inner", 7.3, 9.4, .23), ("Flap_Outer", 9.5, 15.0, .24), ("Aileron_Outer", 15.2, 21.0, .22)],
     [(2.4, 6.9), (10.0, 14.8)], 22.6, fairings=(4.6, 11.6, 16.4), flap_angle=-40.0, flap_slide=(0, .6, -.18))

# ---------------------------------------------------------------- tail
stab_le = lambda s: 40.2 + (s - .8) * .83
stab_te = lambda s: 45.0 + (s - .8) * .45
tailplane(wing_m, flapm, .6, 7.2, stab_le, stab_te, lambda s: stab_te(s) - .3 * (stab_te(s) - stab_le(s)),
          lambda s: 4.95 + (s - .8) * .17, [("Elevator_In", 1.15, 4.2), ("Elevator_Out", 4.3, 6.9)])

# the fin: white, with the round blue NASA badge
TW = TH = 1024
FIN_D0, FIN_Z0, FIN_W, FIN_H = 36.0, 5.5, 11.5, 7.8
BADGE_D, BADGE_Z = 42.5, 9.55
D = np.broadcast_to((FIN_D0 + (np.arange(TW) + .5) / TW * FIN_W)[None, :], (TH, TW)).astype(np.float32)
Z = np.broadcast_to((FIN_Z0 + (np.arange(TH) + .5) / TH * FIN_H)[:, None], (TH, TW)).astype(np.float32)
art = np.empty((TH, TW, 3), np.float32)
art[:] = np.float32(WHITE) / 255


def ink(sd, color):
    a = np.clip(.5 - sd / .014, 0, 1).astype(np.float32)[..., None]
    art[:] += (np.float32(color) / 255 - art) * a


u, v = D - BADGE_D, Z - BADGE_Z
ink(np.hypot(u, v) - 1.18, (16, 62, 148))
for du, dv in ((-.62, .62), (.35, .78), (.72, .22), (-.25, -.72), (.45, -.55), (-.8, -.2), (0, .92)):
    ink(np.hypot(u - du, v - dv) - .028, WHITE)
ink(text_sd("NASA", u, v + .02, .54, .13), WHITE)
# the red swoosh, thin at the ends
path = [(-1.5, -.55), (-.9, -.5), (-.2, -.28), (.5, .1), (1.1, .55), (1.55, .95)]
swoosh = np.full(u.shape, 1e9, np.float32)
for i, ((ax, ay), (bx, by)) in enumerate(zip(path, path[1:])):
    px, py, ex, ey = u - ax, v - ay, bx - ax, by - ay
    h = np.clip((px * ex + py * ey) / (ex * ex + ey * ey), 0, 1)
    wide = .012 + .085 * np.sin(np.pi * np.clip((i + h) / (len(path) - 1), .02, .98))
    swoosh = np.minimum(swoosh, (np.hypot(px - ex * h, py - ey * h) - wide).astype(np.float32))
ink(swoosh, (214, 44, 36))

fin_mat = textured("fin_paint", image("dc8_fin_color", art, TW, TH), rough=0.2)
fin_le = lambda z: 36.8 + (z - 6.0)
fin_te = lambda z: 44.6 + (z - 6.0) * .324
fin(fin_mat, 5.6, 12.7, 13.0, fin_le, fin_te, lambda z: fin_te(z) - .3 * (fin_te(z) - fin_le(z)),
    [("Rudder_Lower", 6.15, 9.3), ("Rudder_Upper", 9.4, 12.3)], FIN_D0, FIN_Z0, FIN_W, FIN_H, BADGE_D)

# ---------------------------------------------------------------- four CFM56 pods
for side, S in ((1, "L"), (-1, "R")):
    for tag, x, z, inlet in (("", 7.9, 1.65, 15.9), ("_O", 13.9, 2.3, 19.9)):
        E = S + tag
        origin = Vector((side * x, inlet - Y_OFF, z))
        axis = Vector((0, 1, 0))
        revolve(f"Engine_Cowl_{E}", origin, axis, [(.3, 1.08), (.8, 1.13), (1.6, 1.14), (2.6, 1.08), (3.4, .96), (4.2, .80), (4.2, .74), (3.5, .78)], white)
        revolve(f"Engine_Lip_{E}", origin, axis, [(.5, .89), (.2, .90), (.05, .94), (0, .99), (.02, 1.03), (.12, 1.06), (.3, 1.08)], silver)
        revolve(f"Engine_Duct_{E}", origin, axis, [(.5, .89), (1.15, .90)], duct)
        revolve(f"Engine_Fan_Back_{E}", origin, axis, [(1.08, .899), (1.15, .899)], black, caps=True)
        revolve(f"Engine_Reverser_Seam_{E}", origin, axis, [(2.45, 1.095), (2.5, 1.091)], black)
        revolve(f"Engine_Core_{E}", origin, axis, [(3.5, .64), (4.2, .57), (4.95, .43), (4.95, .37)], steel)
        revolve(f"Engine_Exhaust_Cone_{E}", origin, axis, [(4.4, .30), (4.95, .27), (5.55, .03)], duct, caps=True)
        fan(E, origin, axis, .87, .85, .27, 30, titanium, white)
        le, wz = wing_le(x), wing_z(x)
        slab(f"Pylon_{E}", [(inlet + .9, z + 1.07), (le + .15, wz - .03), (le + 2.7, wz - .2), (inlet + 4.8, z + .55), (inlet + 3.0, z + .92)],
             side * x, .13, wing_m)

# ---------------------------------------------------------------- landing gear
# nose: twin wheels, folds forward
y = 6.0 - Y_OFF
objs = [tube("Gear_Nose_Strut", (0, y, 2.45), (0, y, 1.05), .13, steel),
        tube("Gear_Nose_Piston", (0, y, 1.1), (0, y, .45), .085, chrome),
        tube("Gear_Nose_Axle", (-.34, y, .45), (.34, y, .45), .07, steel),
        tube("Gear_Nose_Link_A", (0, y + .1, 1.12), (0, y + .34, .84), .035, steel),
        tube("Gear_Nose_Link_B", (0, y + .34, .84), (0, y + .08, .55), .035, steel),
        boxes("Gear_Nose_Plate", [((0, y + .24, 1.6), (.46, .04, .66), 0)], white)]
for side, S in ((1, "L"), (-1, "R")):
    objs += wheel(f"Gear_Nose_Wheel_{S}", (side * .3, y, .45), .45, .15)
leg_motion("nose", (0, y, 2.45), (1, 0, 0), -101.0, objs, (0, 0, .2))

# mains: four wheels on a bogie, fold inboard
for side, S in ((1, "L"), (-1, "R")):
    x, y = side * 3.18, 23.5 - Y_OFF
    objs = [tube(f"Gear_Main_Strut_{S}", (x, y, 2.65), (x, y, 1.4), .15, steel),
            tube(f"Gear_Main_Piston_{S}", (x, y, 1.45), (x, y, .62), .115, chrome),
            tube(f"Gear_Main_Bogie_{S}", (x, y - .8, .56), (x, y + .8, .56), .105, steel),
            tube(f"Gear_Main_Brace_{S}", (x, y - .1, 1.65), (x, y - .55, 2.55), .07, steel),
            tube(f"Gear_Main_Link_A_{S}", (x, y + .17, 1.55), (x, y + .46, 1.12), .045, steel),
            tube(f"Gear_Main_Link_B_{S}", (x, y + .46, 1.12), (x, y + .13, .7), .045, steel)]
    pivot, slide = (x, y, 2.65), (-side * .1, 0, .25)
    objs.append(stowed_door(f"Gear_Main_Door_{S}", side, pivot, (0, 1, 0), side * 94.0, slide, (2.2, 3.25), (22.95, 24.05), belly))
    for t, dy in (("A", -.72), ("B", .72)):
        objs.append(tube(f"Gear_Main_Axle_{t}_{S}", (x - .46, y + dy, .56), (x + .46, y + dy, .56), .08, steel))
        for n, dx in (("1", -.4), ("2", .4)):
            objs += wheel(f"Gear_Main_Wheel_{t}{n}_{S}", (x + dx, y + dy, .56), .56, .19)
    leg_motion("main_" + S, pivot, (0, 1, 0), side * 94.0, objs, slide)

# ---------------------------------------------------------------- aerials and the research probes
for n, d in enumerate((9.5, 19.0, 29.0), 1):
    slab(f"Antenna_{n}", [(d - .25, 6.12), (d + .25, 6.12), (d + .32, 6.55), (d + .1, 6.55)], 0, .022, white)
for n, d in enumerate((9.0, 31.0), 1):
    slab(f"Antenna_Belly_{n}", [(d - .2, 2.09), (d + .2, 2.09), (d + .28, 1.7), (d + .1, 1.7)], 0, .022, white)
for n, d in enumerate((11.8, 28.4), 1):
    loft(f"Antenna_Radome_{n}", [circle("y", (0, d + off - Y_OFF, 2.0), r, 14) for off, r in ((-.9, .03), (-.5, .2), (0, .27), (.5, .2), (.9, .03))], belly)
loft("Beacon_Top", [circle("z", (0, 17.0 - Y_OFF, z), r, 12) for z, r in ((6.12, .12), (6.21, .1), (6.27, .02))], red)

# ---------------------------------------------------------------- inside
FLOOR = 3.85
cabin_shell(5.0, 40.5, FLOOR, frames=(3.0, 43.2, 1.5))
ABREAST = (-1.30, -.86, -.42, .42, .86, 1.30)
seat_rows("Interior_Seats", 7.2, 16.0, .87, ABREAST, FLOOR, .42)
seat_rows("Interior_Seats_Aft", 33.0, 38.4, .87, ABREAST, FLOOR, .42)
# amidships it is a laboratory: instrument racks down both walls
racks, faces = [], []
for d in np.arange(17.4, 32.0, 1.55):
    for side in (-1, 1):
        racks.append(((side * 1.12, float(d) - Y_OFF, FLOOR + .66), (.62, 1.0, 1.32), 0))
        for z in (.55, .85, 1.13):
            faces.append(((side * .80, float(d) - Y_OFF, FLOOR + z), (.02, .74, .2), 0))
boxes("Interior_Cargo_Racks", racks, i_cargo)
boxes("Interior_Cockpit_Gauges_Racks", faces, black)
bins = []
for d in np.arange(6.6, 38.0, 2.0):
    x = min(inner_half(float(d), 5.65, .15), inner_half(float(d) + 2, 5.65, .15)) - .24
    for side in (-1, 1):
        bins.append(((side * x, d + 1 - Y_OFF, 5.45), (.44, 1.92, .34), 0))
boxes("Interior_Panels_Bins", bins, i_panel)
blocks = []
for d, xs, size in ((6.3, (-.82, .82), (.78, .5, 1.7)), (39.9, (-.66, .66), (.72, .7, 1.55))):
    for x in xs:
        blocks.append(((x, d - Y_OFF, FLOOR + size[2] / 2), size, 0))
boxes("Interior_Panels_Galleys", blocks, i_panel)
flight_deck(2.5, 3.95, .95, 4.9)
pods = []
for d0, d1 in ((8.0, 13.6), (27.0, 33.0)):
    floor_strip(f"Interior_Floor_Hold_{int(d0)}", d0, d1, 2.75, i_floor, .22)
    d = d0 + .8
    while d < d1 - .6:
        pods.append(((0, d - Y_OFF, 3.2), (1.9, 1.2, .8), 0))
        d += 1.4
boxes("Interior_Cargo", pods, i_cargo)

display_scene()
pose()
