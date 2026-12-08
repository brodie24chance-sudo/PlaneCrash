"""Rebuilds the airliner and exports it for the Unity game. Run inside Blender.
Output: Assets/Resources/Plane/airliner.bytes plus the paint textures.
Blender (nose -Y, Z up, left +X) becomes Unity (nose +Z, Y up, left -X)."""
import math
import os
import shutil
import struct

import bmesh
import bpy

BASE = r"C:\UnityProjects\PlaneCrash"
OUT = os.path.join(BASE, "Assets", "Resources", "Plane")
os.makedirs(OUT, exist_ok=True)

ns = {"__name__": "build"}
path = os.path.join(BASE, "build_airliner.py")
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BASE, "airliner_unity.blend"))
exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
bpy.ops.wm.save_mainfile()

parts = sorted(ns["PLANE"].objects, key=lambda o: o.name)


def to_unity(v):
    return (-v[0], v[2], -v[1])


def srgb(c):
    return c * 12.92 if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055


def subdivide(me, limit=0.45):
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
                      b.inputs["Emission Strength"].default_value if "emit" in name or name.startswith("nav") else 0.0, tex))
    return mat_index[name]


exported = []
total_v = total_t = 0
for o in parts:
    me = o.data
    if not o.name.startswith("Fuselage_"):
        subdivide(me)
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
    exported.append((o.name.split(".")[0], material_id(me.materials[0]), pos, nrm, uvs, tris))
    total_v += len(pos)
    total_t += len(tris)


def text(f, s):
    b = s.encode("utf-8")
    f.write(struct.pack("<i", len(b)))
    f.write(b)


with open(os.path.join(OUT, "airliner.bytes"), "wb") as f:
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

for name in ("fuselage_color", "fuselage_metal_rough", "fin_color"):
    shutil.copyfile(os.path.join(BASE, "textures_v2", name + ".png"), os.path.join(OUT, name + ".png"))

print("parts", len(exported), "verts", total_v, "tris", total_t)
print("materials", [(m[0], m[5]) for m in materials])
zs = [p[2] for e in exported for p in e[2]]
ys = [p[1] for e in exported for p in e[2]]
print("length z", round(min(zs), 2), round(max(zs), 2), "height y", round(min(ys), 2), round(max(ys), 2))
