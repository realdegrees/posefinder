"""Cuts a pair of running shorts and lets them fall onto a standing body."""
import bmesh
import bpy
import numpy as np
from mathutils import Vector

WAIST, BAND, INSEAM = 0.948, 0.034, 0.640


def cut(bm, sel, at, normal):
    """Cuts and drops what lies on the side the normal points to."""
    faces = [f for f in bm.faces if sel(f.calc_center_median())]
    geom = faces + list({e for f in faces for e in f.edges}) + list({v for f in faces for v in f.verts})
    bmesh.ops.bisect_plane(bm, geom=geom, plane_co=at, plane_no=normal, dist=1e-5)
    at, normal = Vector(at), Vector(normal).normalized()
    drop = [f for f in bm.faces if sel(f.calc_center_median()) and (f.calc_center_median() - at).dot(normal) > 0]
    bmesh.ops.delete(bm, geom=drop, context="FACES")


def pattern(body):
    bm = bmesh.new()
    bm.from_mesh(body.data)
    # The hands hang beside the hips and are islands once the arms are cut off.
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if not 0.55 < f.calc_center_median().z < 1.0], context="FACES")
    seen, islands = set(), []
    for start in bm.faces:
        if start in seen:
            continue
        seen.add(start)
        stack, island = [start], []
        while stack:
            f = stack.pop()
            island.append(f)
            for e in f.edges:
                for g in e.link_faces:
                    if g not in seen:
                        seen.add(g)
                        stack.append(g)
        islands.append(island)
    keep = max(islands, key=lambda i: sum(f.calc_area() for f in i))
    bmesh.ops.delete(bm, geom=[f for i in islands if i is not keep for f in i], context="FACES")
    everything = lambda c: True
    cut(bm, everything, (0, 0, WAIST), (0, -0.10, 1))
    for sign in 1, -1:
        cut(bm, lambda c, sign=sign: c.x * sign > 0, (0.13 * sign, 0, INSEAM), (-0.10 * sign, -0.06, -1))
    bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 4])
    mesh = bpy.data.meshes.new("Shorts")
    bm.to_mesh(mesh)
    bm.free()
    cloth = bpy.data.objects.new("Shorts", mesh)
    bpy.context.collection.objects.link(cloth)
    return cloth


def apply(obj, kind, **values):
    mod = obj.modifiers.new(kind, kind)
    for name, value in values.items():
        setattr(mod, name, value)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.modifier_apply(modifier=mod.name)


def open_loops(bm):
    left, loops = {e for e in bm.edges if e.is_boundary}, []
    while left:
        stack, loop = [left.pop()], []
        while stack:
            e = stack.pop()
            loop.append(e)
            for v in e.verts:
                for n in v.link_edges:
                    if n in left:
                        left.remove(n)
                        stack.append(n)
        loops.append(loop)
    return loops


def even(obj):
    """Small faces of one size, and edges that run exactly along the cut."""
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.subdivide_edges(bm, edges=[e for e in bm.edges if e.calc_length() > 0.011], cuts=1, use_grid_fill=True)
    for _ in range(2):
        edge = {v for e in bm.edges if e.is_boundary for v in e.verts}
        short = [e for e in bm.edges if e.calc_length() < 0.004 and not (e.verts[0] in edge) == (e.verts[1] in edge) or e.calc_length() < 0.0025]
        # What lies close to a cut moves onto it.
        targets = {}
        for e in short:
            a, b = e.verts
            if (b in edge) and a not in edge:
                a, b = b, a
            if a not in targets and b not in targets and b not in targets.values():
                targets[b] = a
        bmesh.ops.weld_verts(bm, targetmap=targets)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0004)
    # Three openings and no more: a slit left between two faces would gape once the cloth falls.
    loops = open_loops(bm)
    for loop in sorted(loops, key=lambda l: sum(e.calc_length() for e in l))[:-3]:
        bmesh.ops.holes_fill(bm, edges=loop, sides=0)
    bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 4])
    print("[Man] openings of the shorts:", [round(sum(e.calc_length() for e in l), 3) for l in open_loops(bm)])
    bm.to_mesh(obj.data)
    bm.free()


def clear_of(cloth, body, off):
    """Nothing of the cloth lies closer to the skin than this."""
    apply(cloth, "SHRINKWRAP", target=body, wrap_method="NEAREST_SURFACEPOINT", wrap_mode="OUTSIDE", offset=off)


def fall(cloth, body, frames=60):
    scene = bpy.context.scene
    hit = body.modifiers.new("Collision", "COLLISION")
    body.collision.thickness_outer, body.collision.cloth_friction = 0.0025, 12
    pin = cloth.vertex_groups.new(name="Pin")
    for v in cloth.data.vertices:
        top = WAIST + 0.10 * v.co.y
        w = 1.0 if v.co.z > top - BAND * 0.9 else 0.0
        pin.add([v.index], w, "REPLACE")
    sim = cloth.modifiers.new("Cloth", "CLOTH")
    s = sim.settings
    s.quality, s.mass, s.air_damping = 8, 0.22, 2
    s.tension_stiffness = s.compression_stiffness = 14
    s.shear_stiffness, s.bending_stiffness = 6, 0.35
    s.vertex_group_mass = "Pin"
    c = sim.collision_settings
    c.collision_quality, c.distance_min, c.use_self_collision, c.self_distance_min = 4, 0.0025, True, 0.002
    sim.point_cache.frame_end = frames
    for f in range(1, frames + 1):
        scene.frame_set(f)
    bpy.context.view_layer.objects.active = cloth
    bpy.ops.object.modifier_apply(modifier=sim.name)
    body.modifiers.remove(hit)
    cloth.vertex_groups.clear()
    scene.frame_set(1)


def make(body):
    cloth = pattern(body)
    even(cloth)
    # Cloth bridges what the skin dips into.
    group = cloth.vertex_groups.new(name="Inside")
    rim = {v for e in edges_of(cloth) for v in e}
    group.add([v.index for v in cloth.data.vertices if v.index not in rim], 1, "REPLACE")
    for _ in range(5):
        apply(cloth, "SMOOTH", factor=0.5, iterations=12, vertex_group="Inside")
        clear_of(cloth, body, 0.003)
    n = len(cloth.data.vertices)
    at, out = np.empty(n * 3), np.empty(n * 3)
    cloth.data.vertices.foreach_get("co", at)
    cloth.data.vertices.foreach_get("normal", out)
    at, out = at.reshape(-1, 3), out.reshape(-1, 3)
    low = np.clip((WAIST - BAND - at[:, 2]) / (WAIST - BAND - INSEAM), 0, 1)
    at += out * (0.0005 + 0.0065 * low)[:, None]
    cloth.data.vertices.foreach_set("co", at.ravel())
    cloth.data.update()
    fall(cloth, body)
    clear_of(cloth, body, 0.0022)
    return cloth


def edges_of(obj):
    count = {}
    for p in obj.data.polygons:
        for key in p.edge_keys:
            count[key] = count.get(key, 0) + 1
    return [key for key, n in count.items() if n == 1]
