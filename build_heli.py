"""Models a light utility helicopter and exports it for the game, in the same PLN1 layout as the planes.

    blender --background --factory-startup --python build_heli.py -- [folder for heli.bytes] [preview.png] [save.blend]

Points are written here in game axes (X right, Y up, Z forward, metres, skid bottoms on Y = 0). The
dimensions match the skeleton in Assets/Game/Scripts/Heli.cs. The skid tubes are drawn by the game."""
import math
import os
import struct
import sys

import bpy
from mathutils import Vector

BASE = r"C:\UnityProjects\PlaneCrash"
args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = args[0] if args else os.path.join(BASE, "Assets", "Resources", "Plane")
PREVIEW = args[1] if len(args) > 1 else ""
SAVE = args[2] if len(args) > 2 else os.path.join(BASE, "heli.blend")

HUB = Vector((0.0, 2.68, 0.0))
TAIL_HUB = Vector((-0.36, 2.35, -6.5))

# name: (colour, roughness, metallic, glow)
MATERIALS = {
    "white_paint": ((236, 238, 240), 0.26, 0.08, 0), "red_paint": ((190, 22, 28), 0.28, 0.1, 0),
    "black_metal": ((24, 25, 28), 0.42, 0.55, 0), "skid_metal": ((52, 56, 63), 0.3, 0.8, 0),
    "hub_metal": ((88, 93, 102), 0.3, 0.9, 0), "exhaust_metal": ((92, 82, 72), 0.34, 0.9, 0), "intake": ((16, 17, 20), 0.75, 0.0, 0),
    "blade_dark": ((34, 36, 41), 0.62, 0.05, 0), "glass": ((14, 30, 38), 0.05, 0.0, 0),
    "seam_grey": ((166, 171, 178), 0.4, 0.2, 0), "Interior_Trim": ((84, 88, 94), 0.7, 0.0, 0),
    "Interior_Seats": ((44, 50, 64), 0.75, 0.0, 0), "Interior_Floor": ((62, 64, 68), 0.8, 0.0, 0),
    "Interior_Panel": ((20, 21, 23), 0.55, 0.2, 0), "Interior_Screen": ((34, 96, 90), 0.2, 0.0, 0),
    "nav_red": ((255, 30, 20), 0.3, 0.0, 1), "nav_green": ((30, 255, 90), 0.3, 0.0, 1), "nav_white": ((255, 250, 235), 0.3, 0.0, 1),
}

# (part name, material) -> points, normals, triangles
parts = {}


def add(name, mat, points, normals, tris):
    p, n, t = parts.setdefault((name, mat), ([], [], []))
    start = len(p)
    p.extend(Vector(v) for v in points)
    n.extend(Vector(v).normalized() for v in normals)
    for a, b, c in tris:
        a, b, c = a + start, b + start, c + start
        face = (p[b] - p[a]).cross(p[c] - p[a])
        if face.length < 1e-10:
            continue
        # the front of a triangle is the side its normals point to
        t.append((a, b, c) if face.dot(n[a] + n[b] + n[c]) > 0 else (a, c, b))


def flat(name, mat, corners, outward=None):
    """A flat polygon with its own normal, facing `outward`."""
    c = [Vector(v) for v in corners]
    middle = sum(c, Vector()) / len(c)
    normal = (c[1] - c[0]).cross(c[2] - c[0]).normalized()
    if outward is not None and normal.dot(middle - Vector(outward)) < 0:
        normal = -normal
    add(name, mat, c, [normal] * len(c), [(0, i, i + 1) for i in range(1, len(c) - 1)])


def box(name, mat, centre, size):
    cx, cy, cz = centre
    hx, hy, hz = (s / 2 for s in size)

    def P(i, j, k):
        return (cx + i * hx, cy + j * hy, cz + k * hz)

    for face in ([(-1, 1, -1), (-1, 1, 1), (1, 1, 1), (1, 1, -1)], [(-1, -1, -1), (1, -1, -1), (1, -1, 1), (-1, -1, 1)],
                 [(1, -1, -1), (1, 1, -1), (1, 1, 1), (1, -1, 1)], [(-1, -1, -1), (-1, -1, 1), (-1, 1, 1), (-1, 1, -1)],
                 [(-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1)], [(-1, -1, -1), (-1, 1, -1), (1, 1, -1), (1, -1, -1)]):
        flat(name, mat, [P(*f) for f in face], centre)


def rod(name, mat, a, b, radius, sides=10, end=None):
    a, b = Vector(a), Vector(b)
    axis = (b - a).normalized()
    one = axis.orthogonal().normalized()
    two = axis.cross(one)
    r2 = radius if end is None else end
    points, normals, tris = [], [], []
    for ring, (at, r) in enumerate(((a, radius), (b, r2))):
        for k in range(sides):
            angle = 2 * math.pi * k / sides
            out = one * math.cos(angle) + two * math.sin(angle)
            points.append(at + out * r)
            normals.append(out)
    for k in range(sides):
        i, j = k, (k + 1) % sides
        tris += [(i, j, j + sides), (i, j + sides, i + sides)]
    add(name, mat, points, normals, tris)
    for at, r, sign in ((a, radius, -1), (b, r2, 1)):
        ring = [at + (one * math.cos(2 * math.pi * k / sides) + two * math.sin(2 * math.pi * k / sides)) * r for k in range(sides)]
        add(name, mat, ring, [axis * sign] * sides, [(0, i, i + 1) for i in range(1, sides - 1)])


def rounded_box(name, mat, centre, size, r):
    """A padded box: flat faces joined by quarter-round edges, all one welded piece."""
    centre = Vector(centre)
    half = [v / 2 for v in size]
    r = min(r, min(half) * 0.98)
    axis_points = [[-h, -h + r * 0.3, -h + r, h - r, h - r * 0.3, h] for h in half]
    for axis in range(3):
        u, v = (axis + 1) % 3, (axis + 2) % 3
        for sign in (-1, 1):
            points, normals, tris = [], [], []
            for a in axis_points[u]:
                for b in axis_points[v]:
                    q = [0.0, 0.0, 0.0]
                    q[axis], q[u], q[v] = sign * half[axis], a, b
                    core = Vector([max(-half[i] + r, min(half[i] - r, q[i])) for i in range(3)])
                    n = (Vector(q) - core).normalized()
                    points.append(centre + core + n * r)
                    normals.append(n)
            m = len(axis_points[v])
            for i in range(len(axis_points[u]) - 1):
                for j in range(m - 1):
                    k = i * m + j
                    tris += [(k, k + 1, k + m + 1), (k, k + m + 1, k + m)]
            add(name, mat, points, normals, tris)


def lathe(name, mat, start, direction, profile, sides=32):
    """A turned part: profile is (distance along, radius). Smooth round, crisp at each step of the profile."""
    start, axis = Vector(start), Vector(direction).normalized()
    one = axis.orthogonal().normalized()
    two = axis.cross(one)
    rim = [one * math.cos(2 * math.pi * k / sides) + two * math.sin(2 * math.pi * k / sides) for k in range(sides)]
    for (d0, r0), (d1, r1) in zip(profile, profile[1:]):
        slope = Vector((d1 - d0, r1 - r0)).normalized()
        normals = [out * slope.x - axis * slope.y for out in rim] * 2
        points = [start + axis * d0 + out * r0 for out in rim] + [start + axis * d1 + out * r1 for out in rim]
        tris = []
        for k in range(sides):
            j = (k + 1) % sides
            tris += [(k, j, j + sides), (k, j + sides, k + sides)]
        p, n, t = parts.setdefault((name, mat), ([], [], []))
        base = len(p)
        p.extend(points)
        n.extend(v.normalized() for v in normals)
        for a, b, c in tris:
            face = (points[b] - points[a]).cross(points[c] - points[a])
            if face.length > 1e-10:
                good = face.dot(normals[a] + normals[b] + normals[c]) > 0
                t.append((base + a, base + b, base + c) if good else (base + a, base + c, base + b))
    for (d, r), sign in ((profile[0], -1), (profile[-1], 1)):
        if r > 0.004:
            ring = [start + axis * d + out * r for out in rim]
            add(name, mat, ring, [axis * sign] * sides, [(0, i, i + 1) for i in range(1, sides - 1)])


class Curve:
    """A smooth line through the points given, without overshooting between them."""

    def __init__(self, pairs):
        pairs = sorted(pairs)
        self.x = [p[0] for p in pairs]
        self.y = [p[1] for p in pairs]
        n = len(pairs)
        d = [(self.y[i + 1] - self.y[i]) / (self.x[i + 1] - self.x[i]) for i in range(n - 1)]
        h = [self.x[i + 1] - self.x[i] for i in range(n - 1)]
        self.m = [d[0]] + [0.0] * (n - 2) + [d[-1]]
        for i in range(1, n - 1):
            if d[i - 1] * d[i] > 0:
                w1, w2 = 2 * h[i] + h[i - 1], h[i] + 2 * h[i - 1]
                self.m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i])

    def __call__(self, v):
        v = min(max(v, self.x[0]), self.x[-1])
        i = 0
        while i < len(self.x) - 2 and v >= self.x[i + 1]:
            i += 1
        h = self.x[i + 1] - self.x[i]
        t = (v - self.x[i]) / h
        return ((2 * t**3 - 3 * t**2 + 1) * self.y[i] + (t**3 - 2 * t**2 + t) * h * self.m[i]
                + (-2 * t**3 + 3 * t**2) * self.y[i + 1] + (t**3 - t**2) * h * self.m[i + 1])


# ---------------------------------------------------------------- the fuselage
Z = [3.4, 3.33, 3.16, 2.8, 2.4, 2.0, 1.5, 1.1, 0.5, 0.0, -0.5, -0.9, -1.3, -1.7, -2.1, -2.5, -3.0, -3.5, -4.4, -5.3, -6.2, -6.7, -6.82]
CY = Curve(zip(Z, [1.09, 1.10, 1.16, 1.28, 1.35, 1.41, 1.45, 1.47, 1.47, 1.47, 1.48, 1.50, 1.57, 1.66, 1.73, 1.77, 1.80, 1.82, 1.86, 1.90, 1.94, 1.97, 1.98]))
HW = Curve(zip(Z, [0.01, 0.17, 0.35, 0.57, 0.68, 0.75, 0.79, 0.81, 0.82, 0.82, 0.80, 0.77, 0.69, 0.56, 0.41, 0.30, 0.255, 0.23, 0.195, 0.17, 0.14, 0.09, 0.01]))
HH = Curve(zip(Z, [0.01, 0.14, 0.30, 0.52, 0.64, 0.74, 0.81, 0.84, 0.85, 0.85, 0.84, 0.82, 0.75, 0.62, 0.46, 0.33, 0.275, 0.24, 0.20, 0.18, 0.165, 0.10, 0.01]))
SQUARE = Curve([(-6.8, 2.0), (-2.5, 2.0), (-1.2, 2.8), (0.0, 3.0), (1.8, 2.9), (2.7, 2.5), (3.4, 2.2)])
SAG = Curve([(-6.8, 0.0), (-2.0, 0.0), (-0.9, 0.04), (1.5, 0.05), (2.6, 0.03), (3.4, 0.0)])


def squircle(a, n):
    c, s = math.cos(a), math.sin(a)
    d = (abs(c) ** n + abs(s) ** n) ** (1 / n)
    return c / d, s / d


def skin(z, a):
    x, y = squircle(a, SQUARE(z))
    return Vector((HW(z) * x, CY(z) + HH(z) * y - SAG(z) * min(y, 0) ** 2, z))


def skin_normal(z, a):
    z = min(max(z, Z[-1] + 0.02), Z[0] - 0.02)
    p = skin(z, a)
    across = skin(z, a + 0.01) - skin(z, a - 0.01)
    along = skin(z + 0.015, a) - skin(z - 0.015, a)
    n = across.cross(along)
    if n.dot(p - Vector((0, CY(z), p.z))) < 0:
        n = -n
    return n


def rounded(z, y, z0, z1, y0, y1, r):
    """Signed distance to a rounded rectangle on the side of the cabin; below zero inside."""
    qz = abs(z - (z0 + z1) / 2) - (z1 - z0) / 2 + r
    qy = abs(y - (y0 + y1) / 2) - (y1 - y0) / 2 + r
    return math.hypot(max(qz, 0), max(qy, 0)) + min(max(qz, qy), 0) - r


SIDE_WINDOWS = [(1.36, 2.08, 1.47, 2.10, 0.14), (0.42, 1.18, 1.50, 2.08, 0.13), (-0.62, 0.22, 1.50, 2.08, 0.13)]
DOORS = [(1.28, 2.17, 0.78, 2.19, 0.12), (0.32, 1.25, 0.78, 2.17, 0.1), (-0.72, 0.31, 0.78, 2.17, 0.1)]
UPPER = Curve([(-6.8, 1.99), (-3.5, 1.86), (-2.5, 1.77), (-1.7, 1.56), (-1.0, 1.30), (0.0, 1.17), (1.0, 1.17), (2.0, 1.23), (2.8, 1.31), (3.4, 1.28)])
LOWER = Curve([(-6.8, 1.93), (-3.5, 1.74), (-2.5, 1.62), (-1.7, 1.37), (-1.0, 1.09), (0.0, 0.95), (1.0, 0.95), (2.0, 0.98), (2.3, 0.92), (2.5, 0.2), (3.4, 0.2)])


def corners(fields, r):
    """Several straight limits joined with rounded corners; below zero inside all of them."""
    return math.hypot(*[max(f + r, 0) for f in fields]) + min(max(fields) + r, 0) - r


def glazing(p):
    d = min(max(0.34 - abs(p.x), rounded(p.z, p.y, *w)) for w in SIDE_WINDOWS)
    screen = max(corners([2.2 - p.z + max(1.62 - p.y, 0) * 0.5, 1.37 - p.y, p.z - 3.22], 0.09), 0.028 - abs(p.x))
    chin = max((math.hypot((abs(p.x) - 0.25) / 0.13, (p.z - 2.83) / 0.2) - 1) * 0.12, p.y - 1.05)
    return min(d, screen, chin)


def window_frame(p):
    return glazing(p) - 0.026


def red(p):
    if LOWER(p.z) <= p.y <= UPPER(p.z):
        return True
    return -1.6 < p.z < 2.35 and LOWER(p.z) - 0.11 <= p.y <= LOWER(p.z) - 0.06


PAINT_EDGES = (lambda p: p.y - UPPER(p.z), lambda p: p.y - LOWER(p.z),
               lambda p: p.y - (LOWER(p.z) - 0.06), lambda p: p.y - (LOWER(p.z) - 0.11))


def clip(tris, value_at):
    """Cuts triangles (in surface coordinates) exactly along the line where the value changes sign."""
    cache = {}

    def value(v):
        if v not in cache:
            cache[v] = value_at(v)
        return cache[v]

    def cut(u, v):
        if v < u:
            u, v = v, u
        low, high, sign = 0.0, 1.0, value(u) > 0
        for _ in range(20):
            mid = (low + high) / 2
            if (value_at((u[0] + (v[0] - u[0]) * mid, u[1] + (v[1] - u[1]) * mid)) > 0) == sign:
                low = mid
            else:
                high = mid
        k = (low + high) / 2
        return (u[0] + (v[0] - u[0]) * k, u[1] + (v[1] - u[1]) * k)

    out = []
    for t in tris:
        f = [value(v) for v in t]
        if all(x > 0 for x in f) or all(x <= 0 for x in f):
            out.append(t)
            continue
        lone = next(i for i in range(3) if (f[i] > 0) != (f[(i + 1) % 3] > 0) and (f[i] > 0) != (f[(i + 2) % 3] > 0))
        a, b, c = t[lone], t[(lone + 1) % 3], t[(lone + 2) % 3]
        ab, ac = cut(a, b), cut(a, c)
        out += [(a, ab, ac), (ab, b, c), (ab, c, ac)]
    return out


def surface(point, normal, us, vs, fields, classify):
    """Meshes point(u, v) over a grid, trimmed along each field; classify(middle) gives (part, material)."""
    tris = []
    for u0, u1 in zip(us, us[1:]):
        for v0, v1 in zip(vs, vs[1:]):
            q = ((u0, v0), (u0, v1), (u1, v1), (u1, v0))
            tris += [(q[0], q[1], q[2]), (q[0], q[2], q[3])]
    for field in fields:
        tris = clip(tris, lambda v: field(point(*v)))
    for t in tris:
        mid = (sum(v[0] for v in t) / 3, sum(v[1] for v in t) / 3)
        name, mat = classify(point(*mid))
        add(name, mat, [point(*v) for v in t], [normal(*v) for v in t], [(0, 1, 2)])


def spread(a, b, step):
    n = max(1, int(math.ceil(abs(b - a) / step)))
    return [a + (b - a) * i / n for i in range(n + 1)]


def fuselage():
    stations = spread(Z[0], 3.0, 0.028)[:-1] + spread(3.0, -1.9, 0.05)[:-1] + spread(-1.9, Z[-1], 0.15)

    def classify(p):
        if glazing(p) < 0:
            return "Glass_Windows", "glass"
        if window_frame(p) < 0:
            return "Fuselage_Frames", "black_metal"
        return ("Fuselage_Red", "red_paint") if red(p) else ("Fuselage_White", "white_paint")

    surface(skin, skin_normal, stations, spread(-math.pi / 2, 1.5 * math.pi, 2 * math.pi / 112),
            (glazing, window_frame) + PAINT_EDGES, classify)


def side_angle(z, y, hand):
    """The angle round the skin at which the side of the cabin is at height y."""
    low, high = -math.pi / 2, math.pi / 2
    for _ in range(40):
        mid = (low + high) / 2
        if skin(z, mid).y < y:
            low = mid
        else:
            high = mid
    return low if hand > 0 else math.pi - low


def door_seams():
    for z0, z1, y0, y1, r in DOORS:
        path = []
        for cz, cy, start in ((z1 - r, y1 - r, 0), (z0 + r, y1 - r, 90), (z0 + r, y0 + r, 180), (z1 - r, y0 + r, 270)):
            path += [(cz + r * math.cos(math.radians(start + k * 15)), cy + r * math.sin(math.radians(start + k * 15))) for k in range(7)]
        path.append(path[0])
        line = []
        for (az, ay), (bz, by) in zip(path, path[1:]):
            steps = max(1, int(math.hypot(bz - az, by - ay) / 0.06))
            line += [(az + (bz - az) * k / steps, ay + (by - ay) * k / steps) for k in range(steps)]
        line.append(line[0])
        for hand in (1, -1):
            points, normals, tris = [], [], []
            for i, (z, y) in enumerate(line):
                pz, py = line[i - 1] if i else line[-2]
                nz, ny = line[i + 1] if i + 1 < len(line) else line[1]
                length = math.hypot(nz - pz, ny - py) or 1.0
                oz, oy = -(ny - py) / length * 0.0045, (nz - pz) / length * 0.0045
                for sign in (-1, 1):
                    za, ya = z + oz * sign, y + oy * sign
                    top = CY(za) + HH(za) - 0.02
                    angle = side_angle(za, min(ya, top), hand)
                    n = skin_normal(za, angle).normalized()
                    points.append(skin(za, angle) + n * 0.003)
                    normals.append(n)
            for i in range(len(line) - 1):
                a = i * 2
                tris += [(a, a + 1, a + 3), (a, a + 3, a + 2)]
            add("Fuselage_Seams", "seam_grey", points, normals, tris)


def details():
    for z in (-2.55, -4.0, -5.45):
        points, normals, tris = [], [], []
        for k in range(49):
            a = 2 * math.pi * k / 48
            for dz in (-0.006, 0.006):
                n = skin_normal(z + dz, a).normalized()
                points.append(skin(z + dz, a) + n * 0.0025)
                normals.append(n)
        for k in range(48):
            i = k * 2
            tris += [(i, i + 1, i + 3), (i, i + 3, i + 2)]
        add("Fuselage_Seams", "seam_grey", points, normals, tris)
    for z, y in ((1.42, 1.33), (0.45, 1.33), (-0.58, 1.33)):
        for hand in (1, -1):
            at = skin(z, side_angle(z, y, hand))
            rounded_box("Fuselage_Handles", "hub_metal", (at.x + hand * 0.006, at.y, at.z), (0.03, 0.035, 0.14), 0.014)


# ---------------------------------------------------------------- the mast (the engine is inside the roof)
def engine():
    lathe("Mast_Boot", "black_metal", (0, 2.28, 0), (0, 1, 0), [(0, 0.24), (0.055, 0.21), (0.1, 0.13), (0.135, 0.085)])
    lathe("Mast_Shaft", "hub_metal", (0, 2.38, 0), (0, 1, 0), [(0, 0.072), (0.245, 0.064)])
    lathe("Mast_Swashplate", "black_metal", (0, 2.45, 0), (0, 1, 0), [(0, 0.09), (0.004, 0.15), (0.018, 0.168), (0.042, 0.168), (0.056, 0.15), (0.06, 0.09)])
    for x, z in ((0.17, 0.17), (-0.17, 0.17), (0.0, -0.24)):
        low, high = Vector((x * 1.15, 2.30, z * 1.15)), Vector((x * 0.62, 2.46, z * 0.62))
        rod("Mast_Links", "hub_metal", low, high, 0.017, 10)
        lathe("Mast_Links", "black_metal", high - Vector((0, 0.022, 0)), (0, 1, 0), [(0, 0.012), (0.01, 0.03), (0.034, 0.03), (0.044, 0.012)], 12)


# ---------------------------------------------------------------- rotors
def section(count=10):
    """Round a blade section: (chord position from -0.3 at the nose to 0.7, half thickness in -0.5..0.5)."""
    out = []
    for k in range(count * 2 + 1):
        t = math.pi * k / count
        x = (1 + math.cos(t)) / 2
        th = 5 * (0.2969 * math.sqrt(x) - 0.126 * x - 0.3516 * x**2 + 0.2843 * x**3 - 0.1036 * x**4)
        out.append((x - 0.3, math.copysign(th * 0.5, math.sin(t)) if 0 < k < count * 2 and k != count else 0.0))
    return out


def aerofoil(name, mat, stations, along, chord_axis, thick_axis):
    """A blade: stations are (hub, distance out, chord, thickness). Smooth round, closed at both ends."""
    sec = section()
    n = len(sec)
    rings = [[o + along * r + chord_axis * (c * chord) + thick_axis * (t * thick) for c, t in sec] for o, r, chord, thick in stations]
    normals = []
    for ring, (o, r, chord, thick) in zip(rings, stations):
        middle = o + along * r + chord_axis * (0.1 * chord)
        row = []
        for k in range(n):
            edge = ring[(k + 1) % (n - 1)] - ring[(k - 1) % (n - 1)] if 0 < k < n - 1 else Vector()
            v = edge.cross(along)
            if v.length < 1e-9:
                v = chord_axis
            if v.dot(ring[k] - middle) < 0:
                v = -v
            row.append(v.normalized())
        normals.append(row)
    for i in range(len(rings) - 1):
        points = rings[i] + rings[i + 1]
        tris = []
        for k in range(n - 1):
            tris += [(k, k + 1, k + 1 + n), (k, k + 1 + n, k + n)]
        add(name, mat, points, normals[i] + normals[i + 1], tris)
    for i, sign in ((0, -1), (len(rings) - 1, 1)):
        add(name, mat, rings[i][:-1], [along * sign] * (n - 1), [(0, k, k + 1) for k in range(1, n - 2)])


def rotors():
    z, x, y = Vector((0, 0, 1)), Vector((1, 0, 0)), Vector((0, 1, 0))

    def run(stations):
        return [(HUB, r, c, t) for r, c, t in stations]

    aerofoil("Rotor_Blade", "blade_dark", run([(0.6, 0.1, 0.07), (0.82, 0.11, 0.058), (1.02, 0.2, 0.042), (1.28, 0.3, 0.036),
                                               (2.4, 0.3, 0.034), (3.6, 0.3, 0.032), (4.78, 0.3, 0.03)]), z, x, y)
    aerofoil("Rotor_Blade_Band", "white_paint", run([(4.78, 0.3, 0.03), (4.93, 0.3, 0.03)]), z, x, y)
    aerofoil("Rotor_Blade_Tip", "red_paint", run([(4.93, 0.3, 0.03), (5.1, 0.295, 0.027), (5.17, 0.26, 0.022), (5.2, 0.18, 0.012)]), z, x, y)

    lathe("Rotor_Hub", "hub_metal", (0, HUB.y - 0.075, 0), (0, 1, 0), [(0, 0.08), (0.006, 0.14), (0.03, 0.165), (0.115, 0.165), (0.14, 0.14), (0.148, 0.09)])
    lathe("Rotor_Hub_Cap", "black_metal", (0, HUB.y + 0.07, 0), (0, 1, 0), [(0, 0.09), (0.035, 0.082), (0.062, 0.062), (0.08, 0.036), (0.088, 0.002)])
    for k in range(4):
        a = k * math.pi / 2
        out = Vector((math.sin(a), 0, math.cos(a)))
        side = Vector((math.cos(a), 0, -math.sin(a)))
        lathe("Rotor_Hub", "black_metal", HUB + out * 0.13, out, [(0, 0.05), (0.05, 0.068), (0.28, 0.062), (0.34, 0.048), (0.5, 0.036)], 20)
        lathe("Rotor_Hub_Grips", "hub_metal", HUB + out * 0.43, out, [(0, 0.052), (0.06, 0.052)], 20)
        horn = HUB + out * 0.34 + side * 0.12
        rod("Rotor_Hub_Grips", "hub_metal", HUB + out * 0.34, horn, 0.016, 10)
        rod("Rotor_Hub_Grips", "hub_metal", Vector((0, 2.49, 0)) + out * 0.13 + side * 0.07, horn, 0.013, 10)
        lathe("Rotor_Hub_Grips", "black_metal", horn - Vector((0, 0.022, 0)), (0, 1, 0), [(0, 0.012), (0.01, 0.027), (0.034, 0.027), (0.044, 0.012)], 12)

    def small(stations):
        return [(TAIL_HUB, r, c, t) for r, c, t in stations]

    aerofoil("Rotor_TailBlade", "white_paint", small([(0.07, 0.07, 0.03), (0.18, 0.15, 0.022), (0.6, 0.15, 0.018)]), y, -z, x)
    aerofoil("Rotor_TailBlade_Band", "red_paint", small([(0.6, 0.15, 0.018), (0.72, 0.15, 0.017)]), y, -z, x)
    aerofoil("Rotor_TailBlade_Tip", "white_paint", small([(0.72, 0.15, 0.017), (0.79, 0.138, 0.014), (0.82, 0.09, 0.008)]), y, -z, x)
    lathe("Rotor_TailHub", "hub_metal", TAIL_HUB + x * 0.06, -x, [(0, 0.045), (0.02, 0.062), (0.085, 0.062), (0.11, 0.042), (0.135, 0.002)], 24)
    lathe("Rotor_TailHub", "black_metal", TAIL_HUB - y * 0.13, y, [(0, 0.012), (0.02, 0.028), (0.24, 0.028), (0.26, 0.012)], 12)


# ---------------------------------------------------------------- tail surfaces
def wing(name, stations, place, thick_axis, red_if):
    """A fin or tailplane: stations are (span, front z, back z, thickness); place(span, z) gives the middle point."""
    span = [s[0] for s in stations]
    order = 1 if span[-1] > span[0] else -1
    front = Curve([(s[0] * order, s[1]) for s in stations])
    back = Curve([(s[0] * order, s[2]) for s in stations])
    thick = Curve([(s[0] * order, s[3]) for s in stations])

    def point(v, t):
        x = (1 + math.cos(t)) / 2
        th = 5 * (0.2969 * math.sqrt(max(x, 0)) - 0.126 * x - 0.3516 * x**2 + 0.2843 * x**3 - 0.1036 * x**4)
        z = front(v * order) + (back(v * order) - front(v * order)) * x
        return place(v, z) + thick_axis * math.copysign(th * thick(v * order), math.sin(t))

    def normal(v, t):
        v = min(max(v, min(span) + 0.004), max(span) - 0.004)
        t2 = min(max(t, 0.03), 2 * math.pi - 0.03)
        if abs(t2 - math.pi) < 0.02:
            t2 = math.pi + 0.02
        n = (point(v, t2 + 0.015) - point(v, t2 - 0.015)).cross(point(v + 0.003, t2) - point(v - 0.003, t2))
        middle = place(v, (front(v * order) + back(v * order)) / 2)
        if n.dot(point(v, t2) - middle) < 0:
            n = -n
        return n

    ts = spread(0.0, math.pi, math.pi / 14)[:-1] + spread(math.pi, 2 * math.pi, math.pi / 14)
    surface(point, normal, spread(span[0], span[-1], 0.07), ts, (red_if,),
            lambda p: (name, "red_paint" if red_if(p) < 0 else "white_paint"))
    for end, sign in ((span[0], -1), (span[-1], 1)):
        ring = [point(end, t) for t in ts[:-1]]
        along = place(end + 0.1 * order, 0) - place(end, 0)
        colour = "red_paint" if red_if(sum(ring, Vector()) / len(ring)) < 0 else "white_paint"
        add(name, colour, ring, [along.normalized() * sign] * len(ring), [(0, i, i + 1) for i in range(1, len(ring) - 1)])


def tail():
    x, y = Vector((1, 0, 0)), Vector((0, 1, 0))
    upright = lambda v, z: Vector((0, v, z))
    wing("Fin", [(1.9, -5.55, -6.76, 0.12), (2.2, -5.98, -6.8, 0.105), (2.55, -6.26, -6.85, 0.09), (2.9, -6.5, -6.92, 0.075),
                 (3.12, -6.67, -6.97, 0.062), (3.22, -6.79, -6.99, 0.045), (3.26, -6.88, -6.98, 0.02)], upright, x, lambda p: 2.82 - p.y)
    wing("Fin_Lower", [(1.92, -5.95, -6.72, 0.09), (1.65, -6.18, -6.7, 0.07), (1.42, -6.38, -6.69, 0.05), (1.32, -6.5, -6.65, 0.02)],
         upright, x, lambda p: p.y - 1.47)
    lathe("Fin", "white_paint", (0.02, TAIL_HUB.y, TAIL_HUB.z), (-1, 0, 0), [(0, 0.13), (0.1, 0.12), (0.2, 0.095), (0.28, 0.065), (0.31, 0.04)], 28)
    lathe("Light_Beacon", "nav_red", (0, 3.245, -6.92), (0, 1, 0), [(0, 0.032), (0.025, 0.027), (0.045, 0.004)], 16)

    for sign, hand in ((-1, "L"), (1, "R")):
        level = lambda v, z, sign=sign: Vector((sign * v, 1.87, z))
        wing("Stabilizer_" + hand, [(0.14, -4.12, -4.66, 0.07), (0.6, -4.21, -4.65, 0.055), (1.1, -4.31, -4.63, 0.04)], level, y, lambda p: 1.0)
        plate = lambda v, z, sign=sign: Vector((sign * 1.1, v, z))
        wing("Stabilizer_" + hand, [(1.6, -4.42, -4.66, 0.015), (1.66, -4.34, -4.67, 0.04), (1.87, -4.2, -4.67, 0.05),
                                    (2.16, -4.42, -4.72, 0.035), (2.25, -4.55, -4.73, 0.014)], plate, x, lambda p: -1.0)


# ---------------------------------------------------------------- the cabin inside
def seat(name, x, z):
    rounded_box(name, "Interior_Seats", (x, 1.14, z), (0.44, 0.1, 0.46), 0.045)     # the cushion: a dummy sits on its top
    rounded_box(name, "Interior_Seats", (x, 1.50, z - 0.26), (0.44, 0.62, 0.09), 0.044)
    rounded_box(name, "Interior_Seats", (x, 1.90, z - 0.27), (0.22, 0.18, 0.08), 0.038)
    for dx in (-0.15, 0.15):
        rod(name, "Interior_Seats", (x + dx, 0.71, z + 0.1), (x + dx, 1.1, z + 0.12), 0.022, 8)
        rod(name, "Interior_Seats", (x + dx, 0.71, z - 0.14), (x + dx, 1.1, z - 0.18), 0.022, 8)


def interior():
    stations = [2.75, 2.45, 2.0, 1.5, 1.0, 0.5, 0.0, -0.5, -0.9, -1.1]

    def floor(z):
        return max(0.71, CY(z) - HH(z) - SAG(z) + 0.05)

    def half(z, y):
        s = min(abs(y - CY(z)) / (HH(z) + SAG(z)), 0.999)
        return HW(z) * (1 - s ** SQUARE(z)) ** (1 / SQUARE(z)) - 0.02

    for a, b in zip(stations, stations[1:]):
        fa, fb = floor(a), floor(b)
        wa, wb = half(a, fa + 0.01), half(b, fb + 0.01)
        flat("Interior_Floor", "Interior_Floor", [(-wa, fa, a), (wa, fa, a), (wb, fb, b), (-wb, fb, b)], (0, 0, (a + b) / 2))
    for x in (-0.36, 0.36):
        seat("Interior_Seats_Crew", x, 1.75)
        rod("Interior_Controls", "Interior_Panel", (x, 0.72, 2.2), (x, 1.27, 2.08), 0.018, 6)
        rod("Interior_Controls", "Interior_Panel", (x, 1.27, 2.08), (x, 1.36, 2.07), 0.032, 8)
    for x in (-0.4, 0.4):
        seat("Interior_Seats", x, 0.62)
    for x in (-0.4, 0.4):
        seat("Interior_Seats", x, -0.4)

    # instrument panel with its two screens under a hood, and the console running back between the pilots
    rounded_box("Interior_Dash", "Interior_Panel", (0.0, 1.21, 2.62), (0.86, 0.34, 0.14), 0.065)
    rounded_box("Interior_Dash", "Interior_Panel", (0.0, 1.395, 2.58), (0.92, 0.045, 0.22), 0.022)
    rounded_box("Interior_Dash", "Interior_Panel", (0.0, 0.93, 2.56), (0.2, 0.24, 0.14), 0.05)
    rounded_box("Interior_Dash", "Interior_Panel", (0.0, 0.86, 2.0), (0.18, 0.26, 0.8), 0.06)
    for x in (-0.24, 0.24):
        box("Interior_Dash", "Interior_Screen", (x, 1.23, 2.545), (0.24, 0.19, 0.008))
    for i in range(4):
        rod("Interior_Dash", "Interior_Trim", (-0.075 + i * 0.05, 1.31, 2.55), (-0.075 + i * 0.05, 1.31, 2.535), 0.018, 8)

    back = -1.12
    outline = [(math.cos(a), math.sin(a)) for a in (2 * math.pi * k / 24 for k in range(24))]
    e = 2 / SQUARE(back)
    ring = [(0.95 * HW(back) * math.copysign(abs(c) ** e, c), CY(back) + 0.95 * HH(back) * math.copysign(abs(s) ** e, s), back) for c, s in outline]
    flat("Interior_Bulkhead", "Interior_Trim", ring, (0, 1.5, back - 1))

    edge = skin(0.9, side_angle(0.9, 1.0, 1)).x
    rod("Light_L", "nav_red", (-edge + 0.005, 1.0, 0.9), (-edge - 0.02, 1.0, 0.9), 0.03, 8)
    rod("Light_R", "nav_green", (edge - 0.005, 1.0, 0.9), (edge + 0.02, 1.0, 0.9), 0.03, 8)
    rod("Light_Tail", "nav_white", (0, 1.98, -6.81), (0, 1.98, -6.85), 0.025, 8)
    rod("Light_Aerial", "black_metal", (0, 2.02, -3.4), (0, 2.34, -3.52), 0.012, 6)
    rod("Light_Aerial", "black_metal", (0, 0.74, -0.9), (0, 0.45, -1.05), 0.012, 6)


fuselage()
door_seams()
details()
engine()
rotors()
tail()
interior()


# ---------------------------------------------------------------- export
def weld(points, normals, tris):
    index, p, n, remap = {}, [], [], []
    for v, m in zip(points, normals):
        key = (round(v.x, 4), round(v.y, 4), round(v.z, 4), round(m.x, 2), round(m.y, 2), round(m.z, 2))
        if key not in index:
            index[key] = len(p)
            p.append(v)
            n.append(m)
        remap.append(index[key])
    out = [tuple(remap[i] for i in t) for t in tris]
    out = [t for t in out if len(set(t)) == 3]
    used = sorted({i for t in out for i in t})
    at = {old: new for new, old in enumerate(used)}
    return [p[i] for i in used], [n[i] for i in used], [tuple(at[i] for i in t) for t in out]


for key in list(parts):
    parts[key] = weld(*parts[key])
    if not parts[key][2]:
        del parts[key]

names = ["skid_metal"]                      # the game draws the skid tubes itself, in this
for _, mat in parts:
    if mat not in names:
        names.append(mat)


def text(f, s):
    b = s.encode("utf-8")
    f.write(struct.pack("<i", len(b)))
    f.write(b)


os.makedirs(OUT, exist_ok=True)
with open(os.path.join(OUT, "heli.bytes"), "wb") as f:
    f.write(b"PLN1")
    f.write(struct.pack("<i", len(names)))
    for name in names:
        rgb, rough, metal, glow = MATERIALS[name]
        text(f, name)
        f.write(struct.pack("<6f", *(c / 255 for c in rgb), rough, metal, float(glow)))
        text(f, "")
    f.write(struct.pack("<i", len(parts)))
    for (name, mat), (p, n, t) in parts.items():
        text(f, name)
        f.write(struct.pack("<ii", names.index(mat), len(p)))
        for flat_ in ([c for v in p for c in v], [c for v in n for c in v], [0.0] * (len(p) * 2)):
            f.write(struct.pack(f"<{len(flat_)}f", *flat_))
        f.write(struct.pack("<i", len(t)))
        flat_ = [i for tri in t for i in tri]
        f.write(struct.pack(f"<{len(flat_)}i", *flat_))
print("parts", len(parts), "verts", sum(len(v[0]) for v in parts.values()), "tris", sum(len(v[2]) for v in parts.values()))


# ---------------------------------------------------------------- the same thing as a Blender file, and a picture
def linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def to_blender(v):
    return Vector((-v[0], -v[2], v[1]))


bpy.ops.wm.read_factory_settings(use_empty=True)
made = {}
for name, (rgb, rough, metal, glow) in MATERIALS.items():
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(x for x in m.node_tree.nodes if x.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = [linear(c / 255) for c in rgb] + [1.0]
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if name == "glass":
        b.inputs["Alpha"].default_value = 0.4
    made[name] = m


def make(name, mat, p, n, t, spin=0.0, about=None):
    me = bpy.data.meshes.new(name)
    pts = []
    if about is not None:
        c, s = math.cos(spin), math.sin(spin)
        turn = lambda d: Vector((d.x * c + d.z * s, d.y, -d.x * s + d.z * c))
        n = [turn(v) for v in n]
    for v in p:
        if about is not None:
            v = about + turn(v - about)
        pts.append(to_blender(v))
    me.from_pydata(pts, [], [(a, c, b) for a, b, c in t])
    me.materials.append(made[mat])
    for poly in me.polygons:
        poly.use_smooth = True
    me.normals_split_custom_set_from_vertices([to_blender(v) for v in n])
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    return o


for (name, mat), (p, n, t) in parts.items():
    make(name, mat, p, n, t)
    if name.startswith("Rotor_Blade"):
        for k in range(1, 4):
            make(name, mat, p, n, t, k * math.pi / 2, HUB)
    if name.startswith("Rotor_TailBlade"):
        make(name, mat, [Vector((v.x, 2 * TAIL_HUB.y - v.y, 2 * TAIL_HUB.z - v.z)) for v in p], [Vector((v.x, -v.y, -v.z)) for v in n], t)

# skids as the game draws them, for the picture
def rounded_path(points, times=3):
    for _ in range(times):
        out = [points[0]]
        for a, b in zip(points, points[1:]):
            out += [a.lerp(b, 0.25), a.lerp(b, 0.75)]
        points = out + [points[-1]]
    return points


def pipe(path, radius, sides=16):
    points, normals, tris = [], [], []
    side = None
    for i, at in enumerate(path):
        way = (path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]).normalized()
        side = way.orthogonal().normalized() if side is None else (side - way * side.dot(way)).normalized()
        up = way.cross(side)
        for k in range(sides):
            a = 2 * math.pi * k / sides
            out = side * math.cos(a) + up * math.sin(a)
            points.append(at + out * radius)
            normals.append(out)
    for i in range(len(path) - 1):
        for k in range(sides):
            a, b = i * sides + k, i * sides + (k + 1) % sides
            tris += [(a, b, b + sides), (a, b + sides, a + sides)]
    before = dict(parts)
    parts.clear()
    add("Skids", "skid_metal", points, normals, tris)
    p, n, t = parts[("Skids", "skid_metal")]
    make("Skids", "skid_metal", p, n, t)
    parts.clear()
    parts.update(before)


V = Vector
for sx in (-1.08, 1.08):
    pipe(rounded_path([V((sx, 0.34, 2.42)), V((sx, 0.12, 2.22)), V((sx, 0.09, 1.95)), V((sx, 0.09, 0.95)), V((sx, 0.09, -0.35)), V((sx, 0.09, -1.53))]), 0.055)
for z in (0.95, -0.35):
    pipe(rounded_path([V((-1.08, 0.09, z)), V((-0.86, 0.5, z)), V((-0.52, 0.7, z)), V((0.52, 0.7, z)), V((0.86, 0.5, z)), V((1.08, 0.09, z))]), 0.046)

if SAVE:
    bpy.ops.wm.save_as_mainfile(filepath=SAVE)

if PREVIEW:
    scene = bpy.context.scene
    world = bpy.data.worlds.new("w")
    scene.world = world
    world.use_nodes = True
    bg = next(x for x in world.node_tree.nodes if x.type == "BACKGROUND")
    bg.inputs["Color"].default_value = (0.55, 0.68, 0.85, 1)
    bg.inputs["Strength"].default_value = 0.8
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy = 3.2
    sun.rotation_euler = (math.radians(42), math.radians(-28), 0)
    scene.collection.objects.link(sun)
    ground = bpy.data.meshes.new("g")
    ground.from_pydata([(-60, -60, 0), (60, -60, 0), (60, 60, 0), (-60, 60, 0)], [], [(0, 1, 2, 3)])
    m = bpy.data.materials.new("ground")
    m.use_nodes = True
    next(x for x in m.node_tree.nodes if x.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = (0.12, 0.13, 0.12, 1)
    ground.materials.append(m)
    scene.collection.objects.link(bpy.data.objects.new("g", ground))
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.lens = 55
    scene.collection.objects.link(cam)
    scene.camera = cam
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.render.resolution_x, scene.render.resolution_y = 1280, 780
    stem, ext = os.path.splitext(PREVIEW)
    for tag, eye, look in (("front", (-12.5, 5.2, 10.5), (0, 1.7, -1.0)), ("side", (-21, 2.4, -1.6), (0, 1.8, -1.6))):
        e, l = to_blender(eye), to_blender(look)
        cam.location = e
        cam.rotation_euler = (l - e).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = stem + "_" + tag + ext
        bpy.ops.render.render(write_still=True)
        print("rendered", scene.render.filepath)
