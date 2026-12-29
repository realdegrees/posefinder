# A torch, and what the man of man.py does with it: carries it in one hand, takes it in both hands, swings it. All of it is calculated.
# blender -b -t 6 -P torch.py -- <man.blend> <out folder> [<folder for steps in between>]
import math
import os
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Quaternion, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bones
import fbx

SOURCE, OUT, *STEPS = sys.argv[sys.argv.index("--") + 1:]
STEPS = STEPS[0] if STEPS else OUT
RATE = 30
FINGERS = ("Index", "Middle", "Ring", "Little")
V = Vector


class Body:
    def __init__(self, rig):
        self.rig = rig
        self.found = {b.name: (np.array(b.head_local), np.array(b.tail_local), b.parent.name if b.parent else None) for b in rig.data.bones}
        self.names = [b.name for b in rig.data.bones]
        self.hands = {s: tuple(V(v) for v in bones.hand(self.found, s)) for s in ("Left", "Right")}
        self.short = 0
        self.reset()

    def reset(self):
        """How far every bone is turned in the world, from how it rests."""
        self.turn = {n: Quaternion() for n in self.names}
        self.shift = V((0, 0, 0))

    def head(self, name):
        parent = self.found[name][2]
        rest = V(self.found[name][0])
        if parent is None:
            return rest + self.shift
        return self.head(parent) + self.turn[parent] @ (rest - V(self.found[parent][0]))

    def tail(self, name):
        return self.head(name) + self.turn[name] @ V(self.found[name][1] - self.found[name][0])

    def under(self, name):
        return [n for n in self.names if self.within(n, name)]

    def within(self, name, top):
        while name:
            if name == top:
                return True
            name = self.found[name][2]
        return False

    def rotate(self, name, by):
        for n in self.under(name):
            self.turn[n] = by @ self.turn[n]

    def reach(self, side, at, up, along, elbow):
        """Puts the grip of a hand at a place, a thing in it pointing up and the hand lying along, the elbow toward its side."""
        a0, u0, p0 = self.hands[side]
        up = V(up).normalized()
        along = V(along)
        along = (along - up * along.dot(up)).normalized()
        palm = along.cross(up) if a0.cross(u0).dot(p0) > 0 else up.cross(along)
        frame = lambda x, y, z: Matrix((x, y, z)).transposed()
        want = (frame(along, up, palm) @ frame(a0, u0, p0).transposed()).to_quaternion()
        hand = side + "Hand"
        wrist = V(at) - want @ V(self.found[side + "Grip"][0] - self.found[hand][0])
        lower = side + "LowerArm"
        self.bend(side + "UpperArm", lower, hand, wrist, elbow)
        # Half of what the hand turns about the forearm is the forearm's own.
        axis = (self.head(hand) - self.head(lower)).normalized()
        left = want @ self.turn[hand].inverted()
        twist = Quaternion((left.w, *(axis * V((left.x, left.y, left.z)).dot(axis)))).normalized()
        self.rotate(lower, Quaternion().slerp(twist, .6))
        self.rotate(hand, want @ self.turn[hand].inverted())

    def bend(self, upper, lower, end, at, toward):
        """Brings the end of a limb to a place, its middle joint toward a side."""
        start = self.head(upper)
        a = np.linalg.norm(self.found[lower][0] - self.found[upper][0])
        b = np.linalg.norm(self.found[end][0] - self.found[lower][0])
        line = at - start
        far = min(line.length, (a + b) * .995)
        if line.length > far + 1e-4 and "Arm" in upper:
            self.short = max(self.short, line.length - far)
        line.normalize()
        out = V(toward)
        out = (out - line * out.dot(line)).normalized()
        cos = (a * a + far * far - b * b) / (2 * a * far)
        middle = start + (line * cos + out * math.sqrt(max(0, 1 - cos * cos))) * a
        self.rotate(upper, (self.head(lower) - start).rotation_difference(middle - start))
        self.rotate(lower, (self.head(end) - middle).rotation_difference(start + line * far - middle))

    def stand(self, side, by, heel=0, turned=0):
        """Puts a foot down this far from where it rests, its heel up by some degrees."""
        foot = side + "Foot"
        ankle, ball = V(self.found[foot][0]), V(self.found[side + "Toes"][0])
        lift = yaw(turned) @ Quaternion(X, math.radians(heel))
        toward = yaw(turned) @ V((.12 if side == "Left" else -.12, -1, 0))
        self.bend(side + "UpperLeg", side + "LowerLeg", foot, ball + lift @ (ankle - ball) + V(by), toward)
        self.rotate(foot, lift @ self.turn[foot].inverted())
        self.rotate(side + "Toes", yaw(turned) @ self.turn[side + "Toes"].inverted())

    def close(self, side):
        """Bends the fingers round the thing in the grip until they lie on it."""
        middle, up = self.head(side + "Grip"), (self.turn[side + "Grip"] @ V(self.found[side + "Grip"][1] - self.found[side + "Grip"][0])).normalized()
        a0, _, p0 = self.hands[side]
        along, palm = self.turn[side + "Hand"] @ a0, self.turn[side + "Hand"] @ p0
        off = lambda p: ((p - middle) - up * (p - middle).dot(up)).length
        lies = bones.HANDLE + bones.FLESH
        curl = up if (Quaternion(up, .1) @ along).dot(palm) > 0 else -up
        for finger in FINGERS:
            for joint in "123":
                name = f"{side}{finger}{joint}"
                kept, best = dict(self.turn), None
                for step in range(0, 100, 3):
                    self.turn = dict(kept)
                    self.rotate(name, Quaternion(curl, math.radians(step)))
                    head, tail = self.head(name), self.tail(name)
                    near = min(off(head.lerp(tail, t)) for t in (.5, .75, 1))
                    if best is None or abs(near - lies) < best[0] - 1e-5:
                        best = (abs(near - lies), step)
                    if near < lies:
                        break
                self.turn = dict(kept)
                self.rotate(name, Quaternion(curl, math.radians(best[1])))
        # The thumb lies on the thing above the first finger.
        goal = middle + up * .038 + (palm * .75 + along * .66).normalized() * lies
        for _ in range(12):
            for joint, share in ("3", .35), ("2", .5), ("1", .6):
                name = f"{side}Thumb{joint}"
                at = self.head(name)
                turn = (self.tail(f"{side}Thumb3") - at).rotation_difference(goal - at)
                self.rotate(name, Quaternion().slerp(turn, share))

    def write(self, frame):
        for name in self.names:
            bone = self.rig.pose.bones[name]
            parent = self.found[name][2]
            local = (self.turn[parent].inverted() if parent else Quaternion()) @ self.turn[name]
            rest = self.rig.data.bones[name].matrix_local.to_quaternion()
            bone.rotation_mode = "QUATERNION"
            turn = rest.inverted() @ local @ rest
            if frame > 0 and bone.rotation_quaternion.dot(turn) < 0:
                turn.negate()
            bone.rotation_quaternion = turn
            bone.keyframe_insert("rotation_quaternion", frame=frame)
            if parent is None:
                bone.location = rest.inverted() @ self.shift
                bone.keyframe_insert("location", frame=frame)


X, Y, Z = V((1, 0, 0)), V((0, 1, 0)), V((0, 0, 1))
yaw = lambda d: Quaternion(Z, math.radians(d))


def relaxed(body, side):
    s = 1 if side == "Left" else -1
    body.reach(side, (s * .265, -.09, .825), (0, -1, .15), (0, .05, -1), (s * .5, 1, 0))


def carry(body, t):
    """In the right hand, in front of the shoulder, where the light falls ahead and not into the eyes."""
    body.reach("Right", (-.285, -.355, 1.235), (-.16, -.30, 1), (.30, -1, -.25), (-.55, .55, -1))
    relaxed(body, "Left")


def both(body, t):
    """The left hand under the right one, as with a heavy one."""
    up = V((-.22, -.36, 1)).normalized()
    at = V((-.115, -.335, 1.175))
    body.rotate("UpperChest", yaw(7))
    body.reach("Right", at, up, (.75, -1, -.1), (-.8, .4, -1))
    body.reach("Left", at - up * .115, up, (-.95, -1, -.1), (.8, .4, -1))
    body.close("Left")


def through(keys, t):
    """A smooth way through values at given seconds."""
    at, to = [k[0] for k in keys], [np.array(k[1], float) for k in keys]
    if t <= at[0]:
        return to[0]
    if t >= at[-1]:
        return to[-1]
    slope = [np.zeros_like(to[0])] + [(to[i + 1] - to[i - 1]) / (at[i + 1] - at[i - 1]) for i in range(1, len(at) - 1)] + [np.zeros_like(to[0])]
    i = next(i for i in range(len(at) - 1) if t < at[i + 1])
    d = at[i + 1] - at[i]
    s = (t - at[i]) / d
    return ((1 + 2 * s) * (1 - s) ** 2 * to[i] + s * (1 - s) ** 2 * d * slope[i] + s * s * (3 - 2 * s) * to[i + 1] + s * s * (s - 1) * d * slope[i + 1])


SWING = 1.3
CARRIED = (-.285, -.355, 1.235), (-.16, -.30, 1)


def bent(body, side, at, most=.56):
    """Draws a grip in toward its shoulder, so that the elbow never locks."""
    start = body.head(side + "UpperArm")
    way = V(at) - start
    free = most - .06
    if way.length > free:
        way *= (free + .06 * (1 - math.exp((free - way.length) / .06))) / way.length
    return start + way


def swing(body, t):
    """Back over the shoulder, a step forward, and across to the left. The legs step along and come back."""
    t *= SWING
    body.shift = V(through([(0, (0, 0, 0)), (.30, (-.02, .05, -.05)), (.46, (.01, -.13, -.09)), (.60, (.03, -.23, -.13)), (.80, (.03, -.24, -.12)), (SWING, (0, 0, 0))], t))
    hips, chest, lean = through([(0, (0, 0, 0)), (.30, (-26, -34, -6)), (.46, (-2, 2, 7)), (.60, (20, 26, 14)), (.80, (24, 32, 12)), (SWING, (0, 0, 0))], t)
    body.rotate("Hips", yaw(hips) @ Quaternion(X, math.radians(lean * .3)))
    body.stand("Left", through([(0, (0, 0, 0)), (.24, (0, -.02, .02)), (.42, (.02, -.36, .07)), (.55, (.03, -.50, 0)), (.86, (.03, -.50, 0)), (1.06, (.02, -.22, .07)), (1.24, (0, 0, 0)), (SWING, (0, 0, 0))], t))
    body.stand("Right", (0, 0, 0), float(through([(0, 0), (.30, 0), (.58, 34), (.86, 36), (1.15, 4), (SWING, 0)], t)))
    for name, share in ("Spine", .35), ("Chest", .35), ("UpperChest", .3):
        body.rotate(name, yaw(chest * share) @ Quaternion(yaw(hips) @ X, math.radians(lean * .7 * share)))
    body.rotate("Head", yaw(-.7 * (hips + chest)) @ Quaternion(X, math.radians(-.6 * lean)))
    at, up = CARRIED
    at = through([(0, at), (.30, (-.43, .04, 1.50)), (.42, (-.44, -.30, 1.53)), (.50, (-.14, -.62, 1.27)), (.62, (.24, -.52, 1.03)), (.80, (.32, -.40, .99)), (SWING, at)], t)
    up = through([(0, up), (.30, (-.15, .85, .60)), (.42, (-.40, .10, 1)), (.50, (-.15, -1, .45)), (.62, (.80, -.65, .05)), (.80, (.95, -.30, -.05)), (SWING, up)], t)
    elbow = through([(0, (-.55, .55, -1)), (.30, (-1, .2, -.5)), (.50, (-1, .3, -.7)), (.80, (-.5, .1, -1)), (SWING, (-.55, .55, -1))], t)
    at = V(at) + body.shift
    along = V((.30, -1, -.25)).lerp((at - body.head("RightUpperArm")).normalized(), float(through([(0, 0), (.25, 1), (.85, 1), (SWING, 0)], t)))
    body.reach("Right", bent(body, "Right", at), up, along, elbow)
    at = through([(0, (.265, -.09, .825)), (.30, (.24, -.44, 1.12)), (.60, (.46, .12, 1.02)), (.80, (.45, .13, 1.0)), (SWING, (.265, -.09, .825))], t)
    up = through([(0, (0, -1, .15)), (.30, (.2, -.2, 1)), (.60, (.1, -1, .3)), (SWING, (0, -1, .15))], t)
    along = through([(0, (0, .05, -1)), (.30, (-.2, -1, .1)), (.60, (.6, .3, -1)), (SWING, (0, .05, -1))], t)
    body.reach("Left", bent(body, "Left", V(at) + body.shift, .60), up, along, (.5, 1, 0))


POSES = {"Torch Carried": (carry, 1.0), "Torch in Both Hands": (both, 1.0), "Torch Swung": (swing, SWING)}


def smooth(obj):
    obj.data.polygons.foreach_set("use_smooth", [True] * len(obj.data.polygons))


LOW, HIGH = -.245, .375


def lathe(name, rings, around, wobble, wound=0):
    """A round thing from its rings (height, radius), a little uneven, with a strip wound round it. All share one picture: round it and up."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    rows = []
    for z, r in rings:
        row = []
        for i in range(around):
            a = 2 * math.pi * i / around
            n = 1 + wobble * (math.sin(3 * a + 17 * z) * .6 + math.sin(5 * a - 41 * z + 1) * .4)
            r_ = r + wound * wraps(z, a)
            row.append(bm.verts.new((math.cos(a) * r_ * n, math.sin(a) * r_ * n, z)))
        rows.append(row)
    up = lambda z: (z - LOW) / (HIGH - LOW)
    for k, (a, b) in enumerate(zip(rows, rows[1:])):
        for i in range(around):
            j = (i + 1) % around
            f = bm.faces.new((a[i], a[j], b[j], b[i]))
            for loop, (u, v) in zip(f.loops, ((i, k), (i + 1, k), (i + 1, k + 1), (i, k + 1))):
                loop[uv].uv = (u / around, up(rings[v][0]))
    for row, k in (list(reversed(rows[0])), 0), (rows[-1], -1):
        f = bm.faces.new(row)
        for loop in f.loops:
            loop[uv].uv = (.5, up(rings[k][0]))
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    smooth(obj)
    return obj


def wraps(z, a):
    """How far the cloth stands out: strips wound upward, some of them crossing."""
    sin, some = (np.sin, np.abs) if isinstance(z, np.ndarray) else (math.sin, abs)
    return (.65 + .35 * sin(41 * z + a)) * (some(sin(z * math.pi / .0135 + a * .5 + .5 * sin(a + 33 * z))) ** .6 + .5 * some(sin(z * math.pi / .030 - a * 1.5)))


def picture(path, wide=1024, high=1024):
    a, z = np.meshgrid(np.arange(wide) / wide * 2 * np.pi, LOW + (np.arange(high) + .5) / high * (HIGH - LOW))
    rng = np.random.default_rng(4)
    def noise(nx, ny):
        g = rng.random((ny + 1, nx))
        x, y = np.arange(wide) / wide * nx, np.arange(high) / high * ny
        x0, y0 = x.astype(int), y.astype(int)
        s = lambda t: t * t * (3 - 2 * t)
        fx, fy = s(x - x0)[None], s(y - y0)[:, None]
        g0, g1 = g[y0], g[y0 + 1]
        x1 = (x0 + 1) % nx
        return (g0[:, x0] * (1 - fx) + g0[:, x1] * fx) * (1 - fy) + (g1[:, x0] * (1 - fx) + g1[:, x1] * fx) * fy
    grain = .5 * noise(90, 9) + .3 * noise(200, 30) + .2 * noise(20, 5)
    wood = np.array([.260, .130, .058]) * (.45 + 1.0 * grain)[..., None]
    grip = np.exp(-((z + .03) / .09) ** 2)
    wood = wood * (1 - .35 * grip)[..., None]
    weave = .5 + .5 * np.sin(a * 110) * np.sin(z * 2 * np.pi / .0022)
    folds = np.clip(wraps(z, a) / 1.2, 0, 1)
    cloth = np.array([.440, .310, .180]) * ((.35 + .65 * folds) * (.8 + .3 * weave) * (.75 + .5 * noise(12, 60)))[..., None]
    burnt = np.clip((z - .262 + .05 * (noise(9, 14) - .5)) / .045, 0, 1)[..., None]
    cloth = cloth * (1 - burnt) + np.array([.013, .010, .009]) * (.6 + .9 * noise(60, 90))[..., None] * burnt
    iron = np.array([.110, .110, .120]) * (.6 + .8 * noise(40, 80))[..., None]
    color = np.where((z < .1965)[..., None], wood, np.where((z < .2165)[..., None], iron, cloth))
    color = np.where(color < .0031308, color * 12.92, 1.055 * color ** (1 / 2.4) - .055)
    image = bpy.data.images.new("Torch Color", wide, high)
    image.pixels.foreach_set(np.dstack([color, np.ones((high, wide))]).astype(np.float32).ravel())
    image.filepath_raw, image.file_format = path, "PNG"
    image.save()
    return image


def torch():
    """Its handle runs along z through the grip at 0."""
    r = bones.HANDLE
    rings = [(-.235, r * .70), (-.232, r * 1.0), (-.215, r * 1.12)]
    rings += [(-.20 + .05 * i, r * (1 + .06 * math.sin(i * 2.1))) for i in range(9)]
    stick = lathe("Stick", rings, 20, .05)
    # Cloth, wound round and round and burnt at the top
    tall = [i / 60 for i in range(61)]
    head = lathe("Cloth", [(.2170 + .143 * t, .018 + .0165 * math.sin(math.pi * min(1, .16 + t * .95)) ** .55) for t in tall], 36, .06, .0030)
    band = lathe("Band", [(.1968, .0245), (.1975, .0275), (.2150, .0290), (.2160, .026)], 24, .015)
    alone = [stick, head, band]
    bpy.ops.object.select_all(action="DESELECT")
    for o in alone:
        o.select_set(True)
    bpy.context.view_layer.objects.active = stick
    bpy.ops.object.join()
    stick.name = stick.data.name = "Torch"
    m = bpy.data.materials.new("Torch")
    m.use_nodes = True
    main = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    take = m.node_tree.nodes.new("ShaderNodeTexImage")
    take.image = picture(os.path.join(OUT, "Torch Color.png"))
    main.inputs["Roughness"].default_value = .85
    m.node_tree.links.new(take.outputs[0], main.inputs["Base Color"])
    stick.data.materials.append(m)
    print(f"[Torch] {sum(len(p.vertices) - 2 for p in stick.data.polygons)} triangles")
    return stick


def main():
    bpy.ops.wm.open_mainfile(filepath=SOURCE)
    rig = bpy.data.objects["Skeleton"]
    bpy.context.scene.render.fps = RATE
    body = Body(rig)
    stick = torch()
    bpy.ops.object.select_all(action="DESELECT")
    stick.select_set(True)
    bpy.context.view_layer.objects.active = stick
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "Torch.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL", bake_anim=False,
                             mesh_smooth_type="OFF", path_mode="STRIP", bake_space_transform=True)
    fbx.strip_paths(os.path.join(OUT, "Torch.fbx"))
    rig.animation_data_create()
    for name, (pose, seconds) in POSES.items():
        action = bpy.data.actions.new(name)
        action.use_fake_user = True
        rig.animation_data.action = action
        count = round(seconds * RATE)
        for f in range(count + 1):
            body.reset()
            pose(body, f / count)
            body.close("Right")
            body.write(f)
        track = rig.animation_data.nla_tracks.new()
        track.name = name
        rig.animation_data.action = None
        track.strips.new(name, 0, action).name = name
        track.mute = True
    print(f"[Torch] an arm is {100 * body.short:.1f} cm short at most")
    # In the hand: along y of the grip's bone
    stick.parent, stick.parent_type, stick.parent_bone = rig, "BONE", "RightGrip"
    stick.matrix_parent_inverse = Matrix()
    stick.location = (0, -rig.data.bones["RightGrip"].length, 0)
    stick.rotation_euler = (-math.pi / 2, 0, 0)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(STEPS, "torch.blend"))
    bpy.data.objects.remove(stick)
    for o in list(bpy.data.objects):
        if o.type == "MESH":
            bpy.data.objects.remove(o)
    for track in rig.animation_data.nla_tracks:
        track.mute = False
    # Unity drops the skeleton's own object if nothing stands beside it, and the bones would not match the man's.
    beside = bpy.data.objects.new("Man", None)
    bpy.context.collection.objects.link(beside)
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    beside.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "Torch Poses.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL", add_leaf_bones=False, bake_anim=True,
                             bake_anim_use_all_actions=False, bake_anim_use_nla_strips=True, bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0)
    fbx.strip_paths(os.path.join(OUT, "Torch Poses.fbx"))


main()
