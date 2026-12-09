"""Rebuilds the DC-8, the Comet or the DC-9 and exports it for the Unity game. Run inside Blender with
dc8.blend, comet.blend or dc9.blend open: the file's name says which plane. Same output and PLN1 layout as export_dc10.py.
Blender (nose -Y, Z up, left +X) becomes Unity (nose +Z, Y up, left -X). That swap mirrors space,
so every rotation angle changes sign on the way across."""
import json
import math
import os
import shutil
import struct

import bmesh
import bpy
from mathutils import Matrix, Vector

BASE = r"C:\UnityProjects\PlaneCrash"
OUT = os.path.join(BASE, "Assets", "Resources", "Plane")

NAME = os.path.splitext(os.path.basename(bpy.data.filepath))[0]
assert NAME in ("dc8", "comet", "dc9"), "open dc8.blend, comet.blend or dc9.blend first: the build clears every object"
ns = {"__name__": NAME}
path = os.path.join(BASE, "build_" + NAME + ".py")
exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
bpy.app.driver_namespace[NAME] = ns
bpy.ops.wm.save_mainfile()


def to_unity(v):
    return (-v[0], v[2], -v[1])


def srgb(c):
    return c * 12.92 if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055


def subdivide(me, limit):
    """Long triangles cannot bend or tear, so cut them up. Works on a copy of the mesh."""
    bm = bmesh.new()
    bm.from_mesh(me)
    for _ in range(4):
        long_edges = [e for e in bm.edges if e.calc_length() > limit]
        if not long_edges:
            break
        bmesh.ops.subdivide_edges(bm, edges=long_edges, cuts=1, use_grid_fill=True)
    bm.to_mesh(me)
    bm.free()
    me.update()


# already fine enough, rigid, or tiny
KEEP = ("Fuselage_", "GearDoor_", "Interior_", "Gear_", "Engine_Fan_Blade", "Engine_Spinner", "Engine_Spiral", "Engine_Letters", "Nav_", "Beacon")

materials, mat_index = [], {}


def material_id(m):
    name = m.name.split(".")[0]
    if name in mat_index:
        return mat_index[name]
    b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    tex = ""
    col = (1.0, 1.0, 1.0)
    if b.inputs["Base Color"].links:
        node = b.inputs["Base Color"].links[0].from_node
        if node.type == "TEX_IMAGE":
            tex = node.image.name.split(".")[0]
    else:
        col = tuple(srgb(c) for c in b.inputs["Base Color"].default_value[:3])
    mat_index[name] = len(materials)
    materials.append((name, col, b.inputs["Roughness"].default_value, b.inputs["Metallic"].default_value,
                      b.inputs["Emission Strength"].default_value if name.startswith("nav") else 0.0, tex))
    return mat_index[name]


# ---------------------------------------------------------------- motion
def posed(m, p, k):
    h = Vector(m["hinge"])
    return Vector(m["slide"]) * k + h + Matrix.Rotation(math.radians(m["angle"]) * k, 3, Vector(m["axis"])) @ (p - h)


def drive_sign(channel, m, verts):
    """Which way round `k` has to run so that a positive control does the right thing."""
    want = {"aileron_L": (0, 0, -1), "aileron_R": (0, 0, 1), "elevator_L": (0, 0, 1), "elevator_R": (0, 0, 1),
            "rudder": (-1, 0, 0), "flap": (0, 0, -1), "spoiler": (0, 0, 1)}.get(channel)
    if not want:
        return 1
    h, ax = Vector(m["hinge"]), Vector(m["axis"])
    far = max(verts, key=lambda p: ((p - h) - ax * (p - h).dot(ax)).length)      # the trailing edge
    turn = dict(m, slide=[0, 0, 0])
    return 1 if (posed(turn, far, 1.0) - far).dot(Vector(want)) > 0 else -1


slots, slot_of_key, part_slot = [], {}, {}
for o in sorted(ns["PLANE"].objects, key=lambda o: o.name):
    if "motion" not in o:
        continue
    m = json.loads(o["motion"])
    key = o["motion"]
    verts = [v.co.copy() for v in o.data.vertices]
    if key not in slot_of_key:
        sign = drive_sign(m["channel"], m, verts)
        slot = {"channel": m["channel"], "hinge": list(to_unity(m["hinge"])), "axis": list(to_unity(m["axis"])),
                "angle": -m["angle"], "slide": list(to_unity(m["slide"])), "drive": sign, "checkRest": [], "checkPosed": []}
        for p in (verts[0], verts[len(verts) // 2], verts[-1]):
            slot["checkRest"] += [round(c, 4) for c in to_unity(p)]
            slot["checkPosed"] += [round(c, 4) for c in to_unity(posed(m, p, 1.0))]
        slot_of_key[key] = len(slots)
        slots.append(slot)
    part_slot[o.name.split(".")[0]] = slot_of_key[key]

# ---------------------------------------------------------------- meshes
exported = []
total_v = total_t = 0
for o in sorted(ns["PLANE"].objects, key=lambda o: o.name):
    me = o.data.copy()
    if not o.name.startswith(KEEP):
        subdivide(me, 0.62)
    me.calc_loop_triangles()
    normals = me.corner_normals
    uv = me.uv_layers.active.uv if me.uv_layers.active else None
    index, pos, nrm, uvs, tris = {}, [], [], [], []
    for lt in me.loop_triangles:
        corner = []
        for li in lt.loops:
            vi = me.loops[li].vertex_index
            n = normals[li].vector
            t = tuple(uv[li].vector) if uv else (0.0, 0.0)
            key = (vi, round(n.x, 3), round(n.y, 3), round(n.z, 3), round(t[0], 5), round(t[1], 5))
            if key not in index:
                index[key] = len(pos)
                pos.append(to_unity(me.vertices[vi].co))
                nrm.append(to_unity(n))
                uvs.append(t)
            corner.append(index[key])
        tris.append((corner[0], corner[2], corner[1]))    # mirrored axes flip the winding
    exported.append((o.name.split(".")[0], material_id(o.data.materials[0]), pos, nrm, uvs, tris))
    total_v += len(pos)
    total_t += len(tris)
    bpy.data.meshes.remove(me)


def text(f, s):
    b = s.encode("utf-8")
    f.write(struct.pack("<i", len(b)))
    f.write(b)


with open(os.path.join(OUT, NAME + ".bytes"), "wb") as f:
    f.write(b"PLN1")
    f.write(struct.pack("<i", len(materials)))
    for name, col, rough, metal, emit, tex in materials:
        text(f, name)
        f.write(struct.pack("<6f", *col, rough, metal, emit))
        text(f, tex)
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

with open(os.path.join(OUT, NAME + "_motion.json"), "w", encoding="utf-8") as f:
    names = sorted(part_slot)
    json.dump({"slots": slots, "parts": names, "partSlots": [part_slot[n] for n in names]}, f)

for file in os.listdir(os.path.join(BASE, "textures_" + NAME)):
    if file.endswith(".png"):
        shutil.copyfile(os.path.join(BASE, "textures_" + NAME, file), os.path.join(OUT, file))

print("parts", len(exported), "verts", total_v, "tris", total_t, "slots", len(slots))
print("materials", [(m[0], m[5]) for m in materials])
zs = [p[2] for e in exported for p in e[2]]
ys = [p[1] for e in exported for p in e[2]]
xs = [p[0] for e in exported for p in e[2]]
print("length z", round(min(zs), 2), round(max(zs), 2), "height y", round(min(ys), 2), round(max(ys), 2), "span x", round(min(xs), 2), round(max(xs), 2))
for s in slots:
    if s["channel"].startswith("gear:") or s["channel"] in ("rudder", "aileron_L", "aileron_R"):
        print(s["channel"], "axis", [round(v, 2) for v in s["axis"]], "angle", s["angle"], "drive", s["drive"])
