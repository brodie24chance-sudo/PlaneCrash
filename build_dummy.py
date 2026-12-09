"""Models the crash test dummy and exports it for the game, in the same PLN1 layout as the planes.

    blender --background --python build_dummy.py -- [folder for dummy.bytes] [preview.png]

Points are written here in game axes (X right, Y up, Z forward, metres). Each segment is built round its
own joint, standing with the arms down, so the ragdoll only has to place and turn it."""
import math
import os
import struct
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

BASE = r"C:\UnityProjects\PlaneCrash"
args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = args[0] if args else os.path.join(BASE, "Assets", "Resources", "Plane")
PREVIEW = args[1] if len(args) > 1 else ""


def to_blender(p):
    return Vector((-p[0], -p[2], p[1]))


def to_unity(v):
    return (-v[0], v[2], -v[1])


def srgb(c):
    return c * 12.92 if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055


def linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


bpy.ops.wm.read_factory_settings(use_empty=True)


def material(name, rgb, rough):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = [linear(c / 255) for c in rgb] + [1.0]
    b.inputs["Roughness"].default_value = rough
    return m


YELLOW = material("dummy_yellow", (255, 206, 0), 0.42)
BLACK = material("dummy_black", (24, 24, 26), 0.6)

SIDES = 20
# segment name -> material name -> (points, faces)
segments = {}


def add(segment, mat, points, faces):
    pts, fcs = segments.setdefault(segment, {}).setdefault(mat.name, ([], []))
    start = len(pts)
    pts.extend(Vector(p) for p in points)
    fcs.extend([[start + i for i in f] for f in faces])


def loft(segment, mat, rings, power=2.0):
    """Skins a stack of cross sections. Each ring is (y, half width, half depth, forward offset, side offset);
    a power above 2 squares the section off."""
    points, faces = [], []
    for y, w, d, z, x in rings:
        for k in range(SIDES):
            a = 2 * math.pi * k / SIDES
            c, s = math.cos(a), math.sin(a)
            points.append((x + w * math.copysign(abs(c) ** (2 / power), c), y,
                           z + d * math.copysign(abs(s) ** (2 / power), s)))
    for r in range(len(rings) - 1):
        for k in range(SIDES):
            a, b = r * SIDES + k, r * SIDES + (k + 1) % SIDES
            faces.append([a, b, b + SIDES, a + SIDES])
    faces.append(list(range(SIDES)))
    faces.append([(len(rings) - 1) * SIDES + k for k in range(SIDES)])
    add(segment, mat, points, faces)


def capsule(segment, mat, y0, y1, r0, r1, z=0.0, x=0.0):
    """A rounded, tapering length from y0 (radius r0) down to y1 (radius r1)."""
    down = -1 if y1 < y0 else 1
    rings = []
    for t in (80, 55, 30, 0):
        a = math.radians(t)
        rings.append((y0 - down * r0 * math.sin(a) * 0.8, r0 * math.cos(a), r0 * math.cos(a), z, x))
    for t in (0, 30, 55, 80):
        a = math.radians(t)
        rings.append((y1 + down * r1 * math.sin(a) * 0.8, r1 * math.cos(a), r1 * math.cos(a), z, x))
    loft(segment, mat, rings)


def disc(segment, mat, centre, axis, radius, thick, sides=SIDES):
    """A joint cap: a short fat drum with its axis along 'axis'."""
    axis = Vector(axis).normalized()
    u = axis.orthogonal().normalized()
    v = axis.cross(u)
    points, faces = [], []
    for end in (-0.5, 0.5):
        for k in range(sides):
            a = 2 * math.pi * k / sides
            points.append(Vector(centre) + axis * (end * thick) + (u * math.cos(a) + v * math.sin(a)) * radius)
    for k in range(sides):
        faces.append([k, (k + 1) % sides, (k + 1) % sides + sides, k + sides])
    faces.append(list(range(sides)))
    faces.append(list(range(sides, 2 * sides)))
    add(segment, mat, points, faces)


def target(segment, centre, normal, radius):
    """The quartered black and yellow marker the cameras track."""
    normal = Vector(normal).normalized()
    up = Vector((0, 1, 0)) if abs(normal.y) < 0.9 else Vector((0, 0, 1))
    u = normal.cross(up).normalized()
    v = u.cross(normal)
    c = Vector(centre)
    disc(segment, BLACK, c, normal, radius * 1.22, 0.006)
    for quarter in range(4):
        mat = BLACK if quarter % 2 else YELLOW
        pts = [c + normal * 0.0042]
        for k in range(7):
            a = math.pi / 2 * (quarter + k / 6)
            pts.append(c + normal * 0.0042 + (u * math.cos(a) + v * math.sin(a)) * radius)
        add(segment, mat, pts, [[0, k, k + 1] for k in range(1, 7)])


# pelvis: origin midway between the hip joints
loft("Pelvis", YELLOW, [(-0.075, 0.10, 0.075, 0.0, 0), (-0.045, 0.15, 0.105, 0.0, 0), (0.03, 0.158, 0.11, -0.004, 0),
                        (0.085, 0.14, 0.098, -0.006, 0), (0.105, 0.10, 0.07, -0.006, 0)], 2.8)
for s in (-1, 1):
    disc("Pelvis", BLACK, (s * 0.157, 0.0, 0.0), (1, 0, 0), 0.048, 0.022)
    target("Pelvis", (s * 0.171, 0.0, 0.0), (s, 0, 0), 0.03)

# the ribbed rubber lumbar between pelvis and chest: origin at the pelvis
loft("Abdomen", BLACK, [(y, w, w * 0.72, 0.0, 0) for y, w in
                        ((0.085, 0.105), (0.11, 0.118), (0.13, 0.098), (0.15, 0.118), (0.17, 0.098), (0.19, 0.118),
                         (0.215, 0.108), (0.245, 0.095))], 2.6)

# chest: origin at the waist, 0.22 above the pelvis
loft("Chest", YELLOW, [(-0.005, 0.12, 0.085, 0.0, 0), (0.03, 0.14, 0.10, 0.006, 0), (0.11, 0.165, 0.118, 0.012, 0),
                       (0.20, 0.188, 0.112, 0.006, 0), (0.255, 0.18, 0.095, -0.002, 0), (0.295, 0.12, 0.07, -0.008, 0),
                       (0.312, 0.055, 0.045, -0.008, 0)], 2.7)
target("Chest", (0.0, 0.15, 0.128), (0, 0.05, 1), 0.045)
disc("Chest", BLACK, (0.0, 0.055, 0.108), (0, 0, 1), 0.018, 0.012)
for s in (-1, 1):
    disc("Chest", BLACK, (s * 0.178, 0.228, 0.0), (1, 0, 0), 0.052, 0.03)

# head and neck: origin at the base of the neck
loft("Head", BLACK, [(y, r, r, 0.0, 0) for y, r in
                     ((-0.01, 0.052), (0.01, 0.045), (0.025, 0.055), (0.04, 0.043), (0.055, 0.055), (0.075, 0.045))])
loft("Head", YELLOW, [(0.062, 0.040, 0.052, 0.018, 0), (0.085, 0.066, 0.084, 0.018, 0), (0.12, 0.079, 0.098, 0.012, 0),
                      (0.17, 0.088, 0.104, 0.0, 0), (0.22, 0.083, 0.098, -0.006, 0), (0.255, 0.064, 0.076, -0.008, 0),
                      (0.275, 0.032, 0.040, -0.008, 0)], 2.2)
for s in (-1, 1):
    target("Head", (s * 0.0895, 0.168, 0.0), (s, 0, 0), 0.034)
    disc("Head", BLACK, (s * 0.032, 0.168, 0.100), (0, 0, 1), 0.012, 0.012, 10)
target("Head", (0.0, 0.222, 0.092), (0, 0.4, 1), 0.024)

# upper arm: origin at the shoulder, 0.30 to the elbow
disc("UpperArm", YELLOW, (0, 0, 0), (1, 0, 0), 0.050, 0.075)
capsule("UpperArm", YELLOW, -0.025, -0.275, 0.050, 0.037)
disc("UpperArm", BLACK, (0, -0.30, 0), (1, 0, 0), 0.036, 0.082)

# forearm and hand: origin at the elbow, 0.34 to the finger tips
capsule("Forearm", YELLOW, -0.028, -0.235, 0.039, 0.027)
disc("Forearm", BLACK, (0, -0.252, 0), (0, 1, 0), 0.026, 0.022)
loft("Forearm", YELLOW, [(-0.262, 0.018, 0.028, 0.0, 0), (-0.29, 0.024, 0.044, 0.004, 0), (-0.32, 0.022, 0.040, 0.006, 0),
                         (-0.345, 0.012, 0.024, 0.006, 0)], 3.0)
loft("Forearm", YELLOW, [(-0.272, 0.012, 0.012, 0.042, 0), (-0.31, 0.011, 0.011, 0.052, 0)])

# thigh: origin at the hip, 0.43 to the knee
capsule("Thigh", YELLOW, -0.02, -0.395, 0.078, 0.052)
for s in (-1, 1):
    disc("Thigh", BLACK, (s * 0.048, -0.43, 0), (1, 0, 0), 0.044, 0.016)
disc("Thigh", YELLOW, (0, -0.43, 0), (1, 0, 0), 0.046, 0.082)

# shin: origin at the knee, 0.42 to the ankle
capsule("Shin", YELLOW, -0.035, -0.39, 0.055, 0.035)
disc("Shin", BLACK, (0, -0.42, 0), (1, 0, 0), 0.030, 0.076)
target("Shin", (0, -0.075, 0.056), (0, 0, 1), 0.022)

# foot: origin at the ankle
loft("Foot", BLACK, [(-0.07, 0.048, 0.125, 0.055, 0), (-0.045, 0.054, 0.128, 0.055, 0), (-0.02, 0.048, 0.105, 0.04, 0),
                     (0.01, 0.038, 0.052, 0.0, 0)], 3.2)

# ---------------------------------------------------------------- into Blender
objects = {}
for segment, by_material in segments.items():
    for name, (points, faces) in by_material.items():
        me = bpy.data.meshes.new(f"Dummy_{segment}_{name}")
        me.from_pydata([to_blender(p) for p in points], [], faces)
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.to_mesh(me)
        bm.free()
        me.materials.append(bpy.data.materials[name])
        me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
        me.set_sharp_from_angle(angle=math.radians(48))
        o = bpy.data.objects.new(f"Dummy_{segment}_{name.split('_')[1]}", me)
        bpy.context.scene.collection.objects.link(o)
        objects.setdefault(segment, []).append(o)

# ---------------------------------------------------------------- export
materials = [YELLOW, BLACK]
exported = []
for segment, parts in objects.items():
    for o in parts:
        me = o.data
        me.calc_loop_triangles()
        normals = me.corner_normals
        index, pos, nrm, tris = {}, [], [], []
        for lt in me.loop_triangles:
            corner = []
            for li in lt.loops:
                vi = me.loops[li].vertex_index
                n = normals[li].vector
                key = (vi, round(n.x, 3), round(n.y, 3), round(n.z, 3))
                if key not in index:
                    index[key] = len(pos)
                    pos.append(to_unity(me.vertices[vi].co))
                    nrm.append(to_unity(n))
                corner.append(index[key])
            tris.append((corner[0], corner[2], corner[1]))
        exported.append((o.name, materials.index(me.materials[0]), pos, nrm, [(0.0, 0.0)] * len(pos), tris))


def text(f, s):
    b = s.encode("utf-8")
    f.write(struct.pack("<i", len(b)))
    f.write(b)


os.makedirs(OUT, exist_ok=True)
with open(os.path.join(OUT, "dummy.bytes"), "wb") as f:
    f.write(b"PLN1")
    f.write(struct.pack("<i", len(materials)))
    for m in materials:
        b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
        text(f, m.name)
        f.write(struct.pack("<6f", *[srgb(c) for c in b.inputs["Base Color"].default_value[:3]],
                            b.inputs["Roughness"].default_value, 0.0, 0.0))
        text(f, "")
    f.write(struct.pack("<i", len(exported)))
    for name, mat, pos, nrm, uvs, tris in exported:
        text(f, name)
        f.write(struct.pack("<ii", mat, len(pos)))
        for arr in (pos, nrm, uvs):
            flat = [c for v in arr for c in v]
            f.write(struct.pack(f"<{len(flat)}f", *flat))
        f.write(struct.pack("<i", len(tris)))
        flat = [i for t in tris for i in t]
        f.write(struct.pack(f"<{len(flat)}i", *flat))
print("parts", len(exported), "triangles", sum(len(e[5]) for e in exported))

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BASE, "dummy.blend"))

# ---------------------------------------------------------------- a picture: one standing, one sitting
if PREVIEW:
    def place(segment, at, turn, shift):
        """A copy of a segment at joint 'at' (game axes), turned about the left-right axis, moved sideways."""
        for o in objects[segment]:
            c = o.copy()
            bpy.context.scene.collection.objects.link(c)
            c.location = to_blender((at[0] + shift, at[1], at[2]))
            c.rotation_euler = (math.radians(-turn), 0, 0)    # a positive turn swings it forwards

    def dummy(shift, sitting):
        hip = 0.50 if sitting else 0.92
        place("Pelvis", (0, hip, 0), 0, shift)
        place("Abdomen", (0, hip, 0), 0, shift)
        place("Chest", (0, hip + 0.22, 0), 0, shift)
        place("Head", (0, hip + 0.52, 0), 0, shift)
        for s in (-1, 1):
            shoulder = (s * 0.218, hip + 0.448, 0)
            place("UpperArm", shoulder, 12 if sitting else 0, shift)
            elbow = (s * 0.218, shoulder[1] - 0.30 * math.cos(math.radians(12 if sitting else 0)), 0.062 if sitting else 0)
            place("Forearm", elbow, 62 if sitting else 6, shift)
            leg = (s * 0.092, hip, 0)
            if sitting:
                place("Thigh", leg, 90, shift)
                knee = (s * 0.092, hip, 0.43)
                place("Shin", knee, -4, shift)
                place("Foot", (s * 0.092, hip - 0.42, 0.40), 0, shift)
            else:
                place("Thigh", leg, 0, shift)
                place("Shin", (s * 0.092, hip - 0.43, 0), 0, shift)
                place("Foot", (s * 0.092, hip - 0.85, 0), 0, shift)

    originals = [o for parts in objects.values() for o in parts]
    dummy(-0.45, False)
    dummy(0.45, True)
    for o in originals:
        o.hide_render = True
    scene = bpy.context.scene
    camera = bpy.data.objects.new("camera", bpy.data.cameras.new("camera"))
    scene.collection.objects.link(camera)
    camera.data.lens = 70
    eye, look = to_blender((-1.9, 1.35, 3.9)), to_blender((0, 0.85, 0.1))
    camera.location = eye
    camera.rotation_euler = (look - eye).to_track_quat("-Z", "Y").to_euler()
    scene.camera = camera
    for angle, energy in ((35, 3.0), (-60, 1.2), (150, 2.0)):
        sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
        sun.data.energy = energy
        sun.rotation_euler = (math.radians(52), 0, math.radians(angle))
        scene.collection.objects.link(sun)
    world = bpy.data.worlds.new("sky")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.22, 0.26, 0.32, 1)
    scene.world = world
    scene.view_settings.view_transform = "Standard"
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 48
    scene.render.resolution_x, scene.render.resolution_y = 900, 900
    scene.render.filepath = PREVIEW
    bpy.ops.render.render(write_still=True)
    print("preview", PREVIEW)
