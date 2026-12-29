# Dresses, paints and rigs the realistic man of Blender's Human Base Meshes (CC0) for the sample.
# blender -Y -b -t 6 -P man.py -- <human_base_meshes_bundle.blend> <out folder> [<folder for steps in between>]
import os
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bones
import fbx
import paint
import shorts

SOURCE, OUT, *STEPS = sys.argv[sys.argv.index("--") + 1:]
STEPS = STEPS[0] if STEPS else OUT
SIZE = 2048
NAME = "GEO-body_male_realistic"


def points(obj, what="co"):
    at = np.empty(len(obj.data.vertices) * 3)
    obj.data.vertices.foreach_get(what, at)
    return at.reshape(-1, 3)


def alone(*objs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]


def copy(obj, name):
    new = obj.copy()
    new.data = obj.data.copy()
    new.name = name
    bpy.context.collection.objects.link(new)
    return new


def load():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    with bpy.data.libraries.load(SOURCE) as (_, to):
        to.objects = [NAME, NAME + ".eye.L", NAME + ".eye.R"]
    man, *eyes = to.objects
    for o in to.objects:
        bpy.context.collection.objects.link(o)
    man.location = (0, 0, 0)
    bpy.context.view_layer.update()
    for e in eyes:
        alone(e)
        bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
    alone(*eyes)
    bpy.ops.object.make_single_user(object=True, obdata=True)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    levels = man.modifiers[0]
    made = []
    for level, name in (0, "Skin"), (1, "Round"), (3, "Sculpt"):
        o = copy(man, name)
        m = o.modifiers[0]
        m.levels = m.render_levels = level
        alone(o)
        if level:
            bpy.ops.object.modifier_apply(modifier=m.name)
        else:
            o.modifiers.clear()
        made.append(o)
    bpy.data.objects.remove(man)
    # The points of the cage come first in every finer level. Lying on the skin they make a clean body of few faces.
    skin, round_, _ = made
    on = points(round_)[:len(skin.data.vertices)]
    if np.abs(on - points(skin)).max() > .02:
        raise ValueError("The finer level orders its points another way")
    skin.data.vertices.foreach_set("co", on.ravel())
    skin.data.update()
    return (*made, *eyes)


def skeleton(cage):
    edges = np.empty(len(cage.data.edges) * 2, int)
    cage.data.edges.foreach_get("vertices", edges)
    found = bones.joints(points(cage), edges.reshape(-1, 2))
    rig = bpy.data.objects.new("Skeleton", bpy.data.armatures.new("Skeleton"))
    bpy.context.collection.objects.link(rig)
    alone(rig)
    bpy.ops.object.mode_set(mode="EDIT")
    for name, (head, tail, _) in found.items():
        bone = rig.data.edit_bones.new(name)
        bone.head, bone.tail = head, tail
    for name, (_, _, parent) in found.items():
        if parent:
            rig.data.edit_bones[name].parent = rig.data.edit_bones[parent]
    for name, (at, up) in {side: bones.grip(found, side) for side in ("Left", "Right")}.items():
        # Where a thing lies in the closed hand. Its y points out of the hand on the side of the thumb.
        bone = rig.data.edit_bones.new(name + "Grip")
        bone.head, bone.tail, bone.use_deform = at, at + up * .06, False
        bone.parent = rig.data.edit_bones[name + "Hand"]
    bpy.ops.object.mode_set(mode="OBJECT")
    return rig, found


def dress(skin):
    file = os.path.join(STEPS, "shorts.blend")
    if os.path.exists(file):
        with bpy.data.libraries.load(file) as (_, to):
            to.objects = ["Shorts"]
        cloth = to.objects[0]
        bpy.context.collection.objects.link(cloth)
        return cloth
    cloth = shorts.make(skin)
    bpy.data.libraries.write(file, {cloth})
    return cloth


def hems(cloth):
    """Turns the cut edges inward, so that the cloth has a thickness where one can see into it."""
    bm = bmesh.new()
    bm.from_mesh(cloth.data)
    bm.normal_update()
    for depth, up in ((.0016, .0002), (.0004, .010)):
        rim = [e for e in bm.edges if e.is_boundary]
        for e in rim:
            e.smooth = False
        middle = {v: v.normal.copy() for e in rim for v in e.verts}
        high = {v: v.co.z > (shorts.WAIST + shorts.INSEAM) / 2 for v in middle}
        made = bmesh.ops.extrude_edge_only(bm, edges=rim)["geom"]
        new = [v for v in made if isinstance(v, bmesh.types.BMVert)]
        for v in new:
            old = min((e.other_vert(v) for e in v.link_edges if e.other_vert(v) in middle), key=lambda o: (o.co - v.co).length)
            v.co += -middle[old] * depth + Vector((0, 0, -up if high[old] else up))
        bm.normal_update()
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(cloth.data)
    bm.free()


def layout(skin, cloth, eyes):
    """One picture for everything: the body keeps its own cut, the shorts are cut at the sides."""
    bm = bmesh.new()
    bm.from_mesh(cloth.data)
    front = {f: f.calc_center_median().y < -0.012 for f in bm.faces}
    for e in bm.edges:
        e.seam = len(e.link_faces) == 2 and front[e.link_faces[0]] != front[e.link_faces[1]]
    bm.to_mesh(cloth.data)
    bm.free()
    if not cloth.data.uv_layers:
        cloth.data.uv_layers.new(name="UVMap")
    alone(cloth)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.unwrap(method="ANGLE_BASED", margin=0.002)
    bpy.ops.object.mode_set(mode="OBJECT")
    for o in (skin, cloth, *eyes):
        o.data.uv_layers[0].name = "UVMap"
    alone(skin, cloth, *eyes)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.average_islands_scale()
    bpy.ops.object.mode_set(mode="OBJECT")
    # Face and hands are looked at more closely than a shin.
    for o in (skin, *eyes):
        mesh, uv = o.data, o.data.uv_layers[0].data
        for p in mesh.polygons:
            z, x = p.center.z, abs(p.center.x)
            more = 1.7 if z > 1.455 else 1.35 if x > .365 and .6 < z < .9 else 1
            if o in eyes:
                more = 1.7
            for i in p.loop_indices:
                uv[i].uv *= more
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.pack_islands(rotate=True, scale=True, margin_method="ADD", margin=0.0042, shape_method="CONCAVE")
    bpy.ops.object.mode_set(mode="OBJECT")


def weights(skin, cloth, eyes, rig):
    for v in list(skin.vertex_groups):
        skin.vertex_groups.remove(v)
    alone(rig, skin)
    bpy.context.view_layer.objects.active = rig
    skin.select_set(True)
    bpy.ops.object.parent_set(type="ARMATURE_AUTO")
    skin.modifiers.clear()
    skin.parent = None
    bare = [v.index for v in skin.data.vertices if not v.groups]
    if bare:
        raise ValueError(f"{len(bare)} points of the skin follow no bone")
    ease(skin)
    for g in skin.vertex_groups:
        cloth.vertex_groups.new(name=g.name)
    m = cloth.modifiers.new("Take", "DATA_TRANSFER")
    m.object, m.use_vert_data, m.data_types_verts, m.vert_mapping = skin, True, {"VGROUP_WEIGHTS"}, "POLYINTERP_NEAREST"
    m.layers_vgroup_select_src, m.layers_vgroup_select_dst = "ALL", "NAME"
    alone(cloth)
    bpy.ops.object.modifier_apply(modifier=m.name)
    bpy.ops.object.mode_set(mode="WEIGHT_PAINT")
    bpy.ops.object.vertex_group_smooth(group_select_mode="ALL", factor=.5, repeat=10)
    bpy.ops.object.mode_set(mode="OBJECT")
    for e in eyes:
        e.vertex_groups.clear()
        e.vertex_groups.new(name="Head").add(range(len(e.data.vertices)), 1, "REPLACE")
    for o in skin, cloth:
        alone(o)
        bpy.ops.object.vertex_group_clean(group_select_mode="ALL", limit=.01)
        bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
        bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)


def ease(skin, rounds=200):
    """Spreads the weights round the armpits, where a raised arm would else fold the skin into itself."""
    mesh, names = skin.data, [g.name for g in skin.vertex_groups]
    w = np.zeros((len(mesh.vertices), len(names)))
    for v in mesh.vertices:
        for g in v.groups:
            w[v.index, g.group] = g.weight
    p = points(skin)
    far = np.linalg.norm((np.column_stack([np.abs(p[:, 0]), p[:, 1], p[:, 2]]) - (.185, .0, 1.315)) / (.128, .195, .172), axis=1)
    share = np.clip(1.6 - far * 1.2, 0, 1)[:, None] * .8
    a, b = np.array([e.vertices[:] for e in mesh.edges]).T
    count = np.bincount(np.r_[a, b], minlength=len(p))[:, None]
    for _ in range(rounds):
        near = np.zeros_like(w)
        np.add.at(near, a, w[b])
        np.add.at(near, b, w[a])
        w += (near / np.maximum(count, 1) - w) * share
    for i in np.where(share[:, 0] > 0)[0]:
        for g, much in enumerate(w[i]):
            if much > .001:
                skin.vertex_groups[g].add([int(i)], much, "REPLACE")


def lighten(skin):
    """Drops what the shorts hide."""
    bm = bmesh.new()
    bm.from_mesh(skin.data)
    def hidden(c):
        top = shorts.WAIST + .10 * c.y - .022
        low = shorts.INSEAM - .10 * (abs(c.x) - .13) - .06 * c.y + .028
        return low < c.z < top and abs(c.x) < .26 and not (abs(c.x) > .30)
    trunk = [f for f in bm.faces if hidden(f.calc_center_median()) and not hand(f.calc_center_median())]
    bmesh.ops.delete(bm, geom=trunk, context="FACES")
    bm.to_mesh(skin.data)
    bm.free()


def hand(c):
    return abs(c.x) > .245 + max(0, .80 - c.z) * .2


def nodes(name, rough):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    tree = m.node_tree
    main = next(n for n in tree.nodes if n.type == "BSDF_PRINCIPLED")
    main.inputs["Roughness"].default_value = rough
    return m, tree, main


def painted(obj, color, name, rough, bump=None):
    layer = obj.data.color_attributes.new("Paint", "FLOAT_COLOR", "POINT")
    layer.data.foreach_set("color", np.column_stack([color, np.ones(len(color))]).ravel())
    m, tree, main = nodes(name, rough)
    take = tree.nodes.new("ShaderNodeVertexColor")
    take.layer_name = "Paint"
    glow = tree.nodes.new("ShaderNodeEmission")
    tree.links.new(take.outputs[0], main.inputs["Base Color"])
    tree.links.new(take.outputs[0], glow.inputs[0])
    if bump:
        bump(tree, main)
    obj.data.materials.clear()
    obj.data.materials.append(m)
    return m


def pores(tree, main):
    where = tree.nodes.new("ShaderNodeTexCoord")
    noise = tree.nodes.new("ShaderNodeTexVoronoi")
    noise.inputs["Scale"].default_value = 620
    noise.feature = "SMOOTH_F1"
    b = tree.nodes.new("ShaderNodeBump")
    b.inputs["Strength"].default_value, b.inputs["Distance"].default_value = .35, .0004
    tree.links.new(where.outputs["Object"], noise.inputs["Vector"])
    tree.links.new(noise.outputs[0], b.inputs["Height"])
    tree.links.new(b.outputs[0], main.inputs["Normal"])


def fabric(cloth):
    """Fine knit, a band that is a little darker, and two rows of stitches along the hems."""
    p = points(cloth)
    x, y, z = p.T
    top = shorts.WAIST + .10 * y
    base, dark, thread = np.array([.030, .052, .090]), np.array([.011, .016, .026]), np.array([.10, .15, .22])
    color = np.tile(base, (len(p), 1))
    layer = cloth.data.attributes.new("Height", "FLOAT", "POINT")
    hem = z - (shorts.INSEAM - .10 * (np.abs(x) - .13) - .06 * y)
    layer.data.foreach_set("value", hem)
    layer = cloth.data.attributes.new("Down", "FLOAT", "POINT")
    layer.data.foreach_set("value", top - z)
    m = painted(cloth, color, "Shorts", .88)
    tree = m.node_tree
    main = next(n for n in tree.nodes if n.type == "BSDF_PRINCIPLED")
    new, link = tree.nodes.new, tree.links.new
    def maths(op, a, b=None, c=None):
        n = new("ShaderNodeMath")
        n.operation = op
        for i, v in enumerate((a, b, c)):
            if v is None:
                continue
            if isinstance(v, (int, float)):
                n.inputs[i].default_value = v
            else:
                link(v, n.inputs[i])
        return n.outputs[0]
    uv = new("ShaderNodeTexCoord").outputs["Object"]
    split = new("ShaderNodeSeparateXYZ")
    link(uv, split.inputs[0])
    sx, sy, sz = split.outputs
    across = maths("MULTIPLY", maths("ADD", sx, maths("MULTIPLY", sy, .7)), 2 * np.pi / .0022)
    down = maths("MULTIPLY", sz, 2 * np.pi / .0022)
    knit = maths("MULTIPLY", maths("SINE", across), maths("SINE", down))
    get = lambda name: next(iter([setattr(n, "attribute_name", name) or n.outputs["Fac"] for n in [new("ShaderNodeAttribute")]]))
    height, below = get("Height"), get("Down")
    def row(value, at):
        near = maths("SUBTRACT", 1, maths("MINIMUM", maths("DIVIDE", maths("ABSOLUTE", maths("SUBTRACT", value, at)), .0009), 1))
        dash = maths("GREATER_THAN", maths("SINE", maths("MULTIPLY", maths("ADD", sx, sy), 2 * np.pi / .0042)), -.35)
        return maths("MULTIPLY", near, dash)
    stitch = maths("MAXIMUM", maths("MAXIMUM", row(height, .0170), row(height, .0205)), maths("MAXIMUM", row(below, shorts.BAND + .0030), row(below, .0045)))
    # The band stands out, with fine upright ribs. The sewn hem sinks at its stitches.
    is_band = maths("LESS_THAN", below, shorts.BAND)
    ribs = maths("SINE", maths("MULTIPLY", maths("ADD", sx, maths("MULTIPLY", sy, .7)), 2 * np.pi / .0030))
    tall = maths("ADD", maths("MULTIPLY", is_band, maths("ADD", 1.6, maths("MULTIPLY", ribs, .35))), maths("MULTIPLY", maths("SUBTRACT", 1, is_band), maths("MULTIPLY", knit, .28)))
    sewn = maths("LESS_THAN", height, .0188)
    tall = maths("ADD", tall, maths("MULTIPLY", sewn, .55))
    tall = maths("ADD", tall, maths("MULTIPLY", stitch, .5))
    b = new("ShaderNodeBump")
    b.inputs["Strength"].default_value, b.inputs["Distance"].default_value = .8, .0009
    link(tall, b.inputs["Height"])
    link(b.outputs[0], main.inputs["Normal"])
    mix = new("ShaderNodeMix")
    mix.data_type = "RGBA"
    take = next(n for n in tree.nodes if n.type == "VERTEX_COLOR")
    glow = next(n for n in tree.nodes if n.type == "EMISSION")
    link(stitch, mix.inputs[0])
    plain = new("ShaderNodeMix")
    plain.data_type = "RGBA"
    link(is_band, plain.inputs[0])
    link(take.outputs[0], plain.inputs[6])
    plain.inputs[7].default_value = (*dark, 1)
    link(plain.outputs[2], mix.inputs[6])
    mix.inputs[7].default_value = (*thread, 1)
    shade = new("ShaderNodeMix")
    shade.data_type, shade.blend_type = "RGBA", "MULTIPLY"
    shade.inputs[0].default_value = 1
    link(mix.outputs[2], shade.inputs[6])
    tone = maths("ADD", .92, maths("MULTIPLY", knit, .16))
    grey = new("ShaderNodeCombineColor")
    for i in range(3):
        link(tone, grey.inputs[i])
    link(grey.outputs[0], shade.inputs[7])
    link(shade.outputs[2], main.inputs["Base Color"])
    link(shade.outputs[2], glow.inputs[0])


def bake(kind, pairs, picture, samples):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device, scene.cycles.samples, scene.cycles.use_denoising = "CPU", samples, False
    for low, high in pairs:
        for o in {low, high}:
            for m in o.data.materials:
                tree = m.node_tree
                end = next(n for n in tree.nodes if n.type == "OUTPUT_MATERIAL")
                main = next(n for n in tree.nodes if n.type == "BSDF_PRINCIPLED")
                glow = next((n for n in tree.nodes if n.type == "EMISSION"), None)
                tree.links.new((glow if kind == "EMIT" and glow else main).outputs[0], end.inputs[0])
        for m in low.data.materials:
            target = m.node_tree.nodes.get("Target") or m.node_tree.nodes.new("ShaderNodeTexImage")
            target.name, target.image = "Target", picture
            m.node_tree.nodes.active = target
        if low is high:
            alone(low)
        else:
            alone(low, high)
        others = [o for o in bpy.context.scene.objects if o not in (low, high)]
        if kind != "AO":
            for o in others:
                o.hide_render = True
        bpy.ops.object.bake(type=kind, use_clear=False, margin=4, use_selected_to_active=low is not high, cage_extrusion=.003, max_ray_distance=.008, normal_space="TANGENT")
        for o in others:
            o.hide_render = False


def picture(name, color, data):
    p = bpy.data.images.new(name, SIZE, SIZE, alpha=False, float_buffer=not data)
    p.colorspace_settings.name = "Non-Color" if data else "Linear Rec.709"
    p.generated_color = (*color, 1)
    return p


def main():
    os.makedirs(OUT, exist_ok=True)
    skin, round_, sculpt, *eyes = load()
    rig, found = skeleton(skin)
    cloth = dress(round_)
    bpy.data.objects.remove(round_)
    hems(cloth)
    weights(skin, cloth, eyes, rig)
    layout(skin, cloth, eyes)
    lighten(skin)
    for o in (skin, cloth, sculpt, *eyes):
        o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons))
    for layer in list(sculpt.data.uv_layers):
        sculpt.data.uv_layers.remove(layer)
    painted(sculpt, paint.body(points(sculpt), points(sculpt, "normal"), found), "Sculpt", .5, pores)
    painted(skin, paint.body(points(skin), points(skin, "normal"), found), "Skin", .55)
    for e in eyes:
        p = points(e)
        painted(e, paint.eye(p, (p.min(0) + p.max(0)) / 2), "Eyes", .12)
    fabric(cloth)
    pairs = [(skin, sculpt), (cloth, cloth), *((e, e) for e in eyes)]
    normal, color, shade = picture("Man Normal", (.5, .5, 1), True), picture("Man Color", (.2, .12, .08), False), picture("Shade", (1, 1, 1), True)
    bake("NORMAL", pairs, normal, 4)
    # First from the points of the light mesh, for places such as the armpits where the sculpted one is out of reach.
    bake("EMIT", [(skin, skin)], color, 1)
    bake("EMIT", pairs, color, 4)
    sculpt.hide_render = True
    bpy.context.scene.world = bpy.data.worlds.new("World")
    bpy.context.scene.world.light_settings.distance = .12
    bake("AO", [(skin, skin), (cloth, cloth), *((e, e) for e in eyes)], shade, 24)
    a, b = (np.empty(SIZE * SIZE * 4, np.float32) for _ in range(2))
    color.pixels.foreach_get(a)
    shade.pixels.foreach_get(b)
    a, b = a.reshape(-1, 4), b.reshape(-1, 4)
    rgb = a[:, :3] * (1 - .45 * (1 - np.clip(b[:, :1], 0, 1)))
    rgb = np.where(rgb < .0031308, rgb * 12.92, 1.055 * np.clip(rgb, 1e-6, 1) ** (1 / 2.4) - .055)
    done = bpy.data.images.new("Man Color.srgb", SIZE, SIZE, alpha=False)
    a[:, :3], a[:, 3] = rgb, 1
    done.pixels.foreach_set(a.ravel())
    for image, name, kind in ((done, "Man Color.png", "PNG"), (normal, "Man Normal.png", "PNG")):
        image.filepath_raw, image.file_format = os.path.join(OUT, name), kind
        image.save()
    bpy.data.objects.remove(sculpt)
    # One picture each for all three materials
    pictures = {n: bpy.data.images.load(os.path.join(OUT, n)) for n in ("Man Color.png", "Man Normal.png")}
    pictures["Man Normal.png"].colorspace_settings.name = "Non-Color"
    for o, name, rough in ((skin, "Man Skin", .55), (cloth, "Man Shorts", .9), (eyes[0], "Man Eyes", .12), (eyes[1], "Man Eyes", .12)):
        m = bpy.data.materials.get(name)
        if not m:
            m, tree, principled = nodes(name, rough)
            for n, slot in (("Man Color.png", "Base Color"), ("Man Normal.png", "Normal")):
                t = tree.nodes.new("ShaderNodeTexImage")
                t.image = pictures[n]
                if slot == "Normal":
                    turn = tree.nodes.new("ShaderNodeNormalMap")
                    tree.links.new(t.outputs[0], turn.inputs["Color"])
                    tree.links.new(turn.outputs[0], principled.inputs[slot])
                else:
                    tree.links.new(t.outputs[0], principled.inputs[slot])
        o.data.materials.clear()
        o.data.materials.append(m)
        for layer in list(o.data.color_attributes):
            o.data.color_attributes.remove(layer)
    alone(skin, cloth, *eyes)
    bpy.ops.object.join()
    skin.name = skin.data.name = "Man"
    skin.parent = rig
    skin.modifiers.new("Skeleton", "ARMATURE").object = rig
    print(f"[Man] {len(skin.data.vertices)} points, {sum(len(p.vertices) - 2 for p in skin.data.polygons)} triangles, {len(rig.data.bones)} bones")
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(STEPS, "man.blend"))
    # The sample gives him his pictures, in whichever render pipeline.
    for m in skin.data.materials:
        for n in [n for n in m.node_tree.nodes if n.type == "TEX_IMAGE"]:
            m.node_tree.nodes.remove(n)
    alone(rig, skin)
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "Man.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL", add_leaf_bones=False, bake_anim=False,
                             mesh_smooth_type="OFF", use_tspace=False, path_mode="STRIP")
    fbx.strip_paths(os.path.join(OUT, "Man.fbx"))


main()
