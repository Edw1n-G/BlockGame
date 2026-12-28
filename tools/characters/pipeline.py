"""Turns a character spec into a .glb: skin mesh, armature, weights, UVs, painted texture, export.
See build_characters.py."""

import math
import os

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from PIL import Image

from common import B, M, OUT_DIR, TEX, TMP_DIR, Texel, dist_segment

# ---------------------------------------------------------------------------------------------
# Building
# ---------------------------------------------------------------------------------------------

def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def build_mesh(spec):
    g = spec["graph"]
    me = bpy.data.meshes.new(spec["name"] + "Skin")
    me.from_pydata([B(*p) for p, r in g.nodes], g.edges, [])
    ob = bpy.data.objects.new(spec["name"], me)
    bpy.context.scene.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)

    skin = ob.modifiers.new("skin", "SKIN")
    skin.branch_smoothing = 0.6
    skin.use_smooth_shade = True
    for i, (p, r) in enumerate(g.nodes):
        sv = me.skin_vertices[0].data[i]
        sv.radius = (r, r)
        sv.use_root = i == 0
    sub = ob.modifiers.new("sub", "SUBSURF")
    sub.levels = 2
    sub.render_levels = 2
    bpy.ops.object.modifier_apply(modifier="skin")
    bpy.ops.object.modifier_apply(modifier="sub")

    # Shape: deform in model space, then relax a little.
    for v in me.vertices:
        v.co = B(*spec["deform"](M(v.co)))
    sm = ob.modifiers.new("smooth", "SMOOTH")
    sm.factor = 0.4
    sm.iterations = 2
    bpy.ops.object.modifier_apply(modifier="smooth")

    # Weld anything the skin hulls left apart, then decimate to the triangle budget.
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-4)
    bm.to_mesh(me)
    bm.free()

    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    dec = ob.modifiers.new("dec", "DECIMATE")
    dec.ratio = spec["target"] / tris
    dec.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier="dec")
    tri = ob.modifiers.new("tri", "TRIANGULATE")
    bpy.ops.object.modifier_apply(modifier="tri")
    for p in me.polygons:
        p.use_smooth = True
    # Smoothing lifts the soles a little: put the feet back on the ground.
    lowest = min(v.co.z for v in me.vertices)
    for v in me.vertices:
        v.co.z -= lowest
    return ob


def build_armature(spec, ob):
    arm = bpy.data.armatures.new(spec["name"] + "Rig")
    rig = bpy.data.objects.new(spec["name"] + "Rig", arm)
    bpy.context.scene.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    made = {}
    for name, parent, head, tail in spec["bones"]:
        b = arm.edit_bones.new(name)
        b.head = B(*head)
        b.tail = B(*tail)
        if parent:
            b.parent = made[parent]
        made[name] = b
    bpy.ops.object.mode_set(mode="OBJECT")

    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.parent_set(type="ARMATURE_AUTO")

    # Any vertex the heat solver missed goes to the nearest bone.
    segs = [(n, B(*h), B(*t)) for n, _, h, t in spec["bones"]]
    groups = {vg.name: vg for vg in ob.vertex_groups}
    missed = 0
    for v in ob.data.vertices:
        if sum(g.weight for g in v.groups) > 1e-3:
            continue
        missed += 1
        best = min(segs, key=lambda s: dist_segment(v.co, s[1], s[2]))
        groups[best[0]].add([v.index], 1.0, "REPLACE")
    if missed:
        print(f"  {missed} vertices had no weights; gave them the nearest bone")
    return rig


def vertex_weights(ob):
    names = {vg.index: vg.name for vg in ob.vertex_groups}
    out = []
    for v in ob.data.vertices:
        w = {names[g.group]: g.weight for g in v.groups if g.weight > 0}
        out.append(w)
    return out


def unwrap(spec, ob, weights):
    """Lays the UVs out like a hand-made PS1 atlas: one upright strip per bone.

    Faces go to their dominant bone. Limbs and the torso are unrolled as cylinders around the bone
    with the seam at the back, heads as spheres (latitude/longitude), so the texel grid stays
    upright on the body and the face sits undistorted in the middle of the head island. Island
    sizes follow the real surface size, except heads, which get spec["headScale"] times more.
    """
    me = ob.data
    bones = {n: (B(*h), B(*t)) for n, _, h, t in spec["bones"]}
    up = Vector((0, 0, 1))
    forward = Vector((0, -1, 0))
    faces = {}
    for poly in me.polygons:
        w = {}
        for vi in poly.vertices:
            for k, x in weights[vi].items():
                w[k] = w.get(k, 0) + x
        faces.setdefault(dominant(w), []).append(poly)

    uv = me.uv_layers.new(name="UVMap").data
    for bone, polys in faces.items():
        head, tail = bones[bone]
        sphere = bone in spec.get("sphereBones", ())
        if sphere:
            centre = (head + tail) / 2 + spec.get("sphereOffset", {}).get(bone, Vector())
            axis = up
        else:
            centre = head
            axis = (tail - head).normalized()
            if bone in spec.get("uprightBones", ()):
                axis = -up if axis.z < 0 else up
        # Angle 0 faces forward; for bones that run forward, it faces up.
        ref = forward if abs(axis.dot(forward)) < 0.8 else up
        front = (ref - axis * ref.dot(axis)).normalized()
        side = axis.cross(front)
        verts = {vi for p in polys for vi in p.vertices}
        radius = sum(((me.vertices[vi].co - centre) - axis * (me.vertices[vi].co - centre).dot(axis)).length
                     for vi in verts) / max(1, len(verts))
        scale = spec["headScale"] if bone in spec.get("bigBones", ()) else 1.0
        vsign = -1.0 if axis.z < -0.3 else 1.0  # model up stays up in the texture
        for poly in polys:
            cap = 0 if sphere else int(poly.normal.dot(axis) / 0.8)  # end caps get a planar island
            if cap:
                for li in poly.loop_indices:
                    d = me.vertices[me.loops[li].vertex_index].co - centre
                    uv[li].uv = (d.dot(side) * scale + 3.0 * cap, d.dot(front) * scale + 3.0)
                continue
            coords = []
            for li in poly.loop_indices:
                d = me.vertices[me.loops[li].vertex_index].co - centre
                ang = math.atan2(d.dot(side), d.dot(front))
                if sphere:
                    lat = math.asin(max(-1.0, min(1.0, d.dot(axis) / max(d.length, 1e-6))))
                    v = lat * radius
                else:
                    v = d.dot(axis) * vsign
                coords.append([li, ang, v])
            angs = [c[1] for c in coords]
            if max(angs) - min(angs) > math.pi:
                for c in coords:
                    if c[1] < 0:
                        c[1] += 2 * math.pi
            for li, ang, v in coords:
                uv[li].uv = (ang * radius * scale, v * scale)
    # Offset bones so islands do not overlap, then let Blender pack them without rotating.
    for i, (bone, polys) in enumerate(faces.items()):
        for poly in polys:
            for li in poly.loop_indices:
                uv[li].uv = (uv[li].uv.x + i * 10.0, uv[li].uv.y)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.pack_islands(rotate=False, margin=0.01)
    bpy.ops.object.mode_set(mode="OBJECT")


def dominant(w):
    return max(w.items(), key=lambda kv: kv[1])[0] if w else ""


def mark_sharp(spec, ob, weights):
    """Hard edges only where clothing meets something else (spec point 5)."""
    me = ob.data
    me.use_auto_smooth = True
    me.auto_smooth_angle = math.pi
    region = {}
    for poly in me.polygons:
        c = Vector((0, 0, 0))
        n = Vector((0, 0, 0))
        w = {}
        for vi in poly.vertices:
            c += me.vertices[vi].co
            for k, x in weights[vi].items():
                w[k] = w.get(k, 0) + x
        c /= len(poly.vertices)
        region[poly.index] = spec["region"](Texel(M(c), M(poly.normal), dominant(w), w))
    edge_faces = {}
    for poly in me.polygons:
        for ek in poly.edge_keys:
            edge_faces.setdefault(ek, []).append(poly.index)
    soft = spec["skinRegions"]
    sharp = 0
    for e in me.edges:
        fs = edge_faces.get(e.key, [])
        rs = {region[f] for f in fs}
        hard = len(rs) > 1 and any(r not in soft for r in rs)
        e.use_edge_sharp = hard
        sharp += hard
    print(f"  {sharp} sharp edges at clothing borders")


def paint_texture(spec, ob, weights, path):
    me = ob.data
    me.calc_normals_split()
    me.calc_loop_triangles()
    uv = me.uv_layers.active.data  # fetch after calc_normals_split, which reallocates loop data
    bvh = BVHTree.FromPolygons([v.co.copy() for v in me.vertices], [tuple(p.vertices) for p in me.polygons])

    img = [[None] * TEX for _ in range(TEX)]
    for lt in me.loop_triangles:
        loops = lt.loops
        verts = lt.vertices
        uvs = [Vector((uv[l].uv.x * TEX, (1 - uv[l].uv.y) * TEX)) for l in loops]
        cos = [me.vertices[v].co for v in verts]
        nos = [Vector(me.loops[l].normal) for l in loops]
        ws = [weights[v] for v in verts]
        minx = max(0, int(math.floor(min(u.x for u in uvs))) - 1)
        maxx = min(TEX - 1, int(math.ceil(max(u.x for u in uvs))) + 1)
        miny = max(0, int(math.floor(min(u.y for u in uvs))) - 1)
        maxy = min(TEX - 1, int(math.ceil(max(u.y for u in uvs))) + 1)
        a, b, c = uvs
        den = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y)
        if abs(den) < 1e-12:
            continue
        for py in range(miny, maxy + 1):
            for px in range(minx, maxx + 1):
                x, y = px + 0.5, py + 0.5
                l0 = ((b.y - c.y) * (x - c.x) + (c.x - b.x) * (y - c.y)) / den
                l1 = ((c.y - a.y) * (x - c.x) + (a.x - c.x) * (y - c.y)) / den
                l2 = 1 - l0 - l1
                eps = -0.02
                if l0 < eps or l1 < eps or l2 < eps:
                    continue
                if img[py][px] is not None and min(l0, l1, l2) < 0:
                    continue
                co = cos[0] * l0 + cos[1] * l1 + cos[2] * l2
                no = (nos[0] * l0 + nos[1] * l1 + nos[2] * l2).normalized()
                w = {}
                for k, wt in zip((0, 1, 2), (l0, l1, l2)):
                    for name, x2 in ws[k].items():
                        w[name] = w.get(name, 0) + x2 * wt
                t = Texel(M(co), M(no), dominant(w), w, px, py)
                col = spec["paint"](t) * ambient_occlusion(bvh, co, no)
                img[py][px] = col

    # Bleed colours into the empty texels so nearest sampling never picks the background.
    for _ in range(6):
        grow = []
        for y in range(TEX):
            for x in range(TEX):
                if img[y][x] is not None:
                    continue
                near = [img[y2][x2] for x2, y2 in ((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1))
                        if 0 <= x2 < TEX and 0 <= y2 < TEX and img[y2][x2] is not None]
                if near:
                    grow.append((x, y, sum(near, Vector((0, 0, 0))) / len(near)))
        for x, y, c in grow:
            img[y][x] = c
    out = Image.new("RGB", (TEX, TEX))
    out.putdata([tuple(max(0, min(255, int(round(ch)))) for ch in (img[y][x] or Vector((0, 0, 0))))
                 for y in range(TEX) for x in range(TEX)])
    out.save(path)


AO_DIRS = []


def ambient_occlusion(bvh, co, no):
    """Baked ambient occlusion: share of short rays that hit the body."""
    if not AO_DIRS:
        n = 24
        for i in range(n):
            z = 1 - (i + 0.5) / n
            r = math.sqrt(max(0.0, 1 - z * z))
            a = i * 2.399963
            AO_DIRS.append(Vector((r * math.cos(a), r * math.sin(a), z)))
    # Build a basis around the normal.
    up = Vector((0, 0, 1)) if abs(no.z) < 0.9 else Vector((1, 0, 0))
    tx = no.cross(up).normalized()
    ty = no.cross(tx)
    origin = co + no * 0.004
    hits = 0.0
    for d in AO_DIRS:
        ray = tx * d.x + ty * d.y + no * d.z
        loc, _, _, dist = bvh.ray_cast(origin, ray, 0.16)
        if loc is not None:
            hits += 1.0 - dist / 0.16
    occ = hits / len(AO_DIRS)
    return 1.0 - min(0.55, occ * 1.1)


def material(spec, ob, png):
    mat = bpy.data.materials.new(spec["name"])
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    bsdf = nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = 1.0
    bsdf.inputs["Metallic"].default_value = 0.0
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.0
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(png)
    tex.image.pack()
    tex.interpolation = "Closest"
    mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    ob.data.materials.clear()
    ob.data.materials.append(mat)


def build(spec):
    print(f"Building {spec['name']}")
    reset()
    ob = build_mesh(spec)
    rig = build_armature(spec, ob)
    weights = vertex_weights(ob)
    unwrap(spec, ob, weights)
    mark_sharp(spec, ob, weights)
    png = os.path.join(TMP_DIR, spec["name"] + ".png")
    paint_texture(spec, ob, weights, png)
    material(spec, ob, png)
    tris = sum(len(p.vertices) - 2 for p in ob.data.polygons)
    print(f"  {tris} triangles, {len(ob.data.vertices)} vertices")
    glb = os.path.join(spec.get("outDir", OUT_DIR), spec["name"] + ".glb")
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.gltf(filepath=glb, export_format="GLB", use_selection=True, export_skins=True,
                              export_animations=False, export_yup=True, export_texcoords=True,
                              export_normals=True, export_colors=False, export_materials="EXPORT",
                              export_image_format="AUTO", export_def_bones=False,
                              export_all_influences=False)
    print(f"  wrote {glb}")
