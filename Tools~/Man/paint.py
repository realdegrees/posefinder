"""Colors for the points of the sculpted body: skin that is not one flat tone, short hair, brows and lips. Everything is placed by where it
lies on the body, in metres."""
import numpy as np
from mathutils import Vector, noise

SKIN, WARM, DEEP = np.array([0.470, 0.262, 0.175]), np.array([0.50, 0.165, 0.110]), np.array([0.245, 0.105, 0.065])
HAIR, LIPS = np.array([0.030, 0.019, 0.013]), np.array([0.400, 0.135, 0.105])
smooth = lambda t: np.clip(t, 0, 1) ** 2 * (3 - 2 * np.clip(t, 0, 1))


def grain(p, size, seed=0):
    off = Vector((seed * 7.1, seed * 3.3, seed * 1.7))
    return np.fromiter((noise.noise(Vector(q) / size + off) for q in p), float, len(p))


def spot(p, at, reach):
    return np.exp(-(((p - np.array(at)) / np.array(reach)) ** 2).sum(1))


def skin(p, joints):
    x, y, z = np.abs(p[:, 0]), p[:, 1], p[:, 2]
    q = np.column_stack([x, y, z])
    blotch, fine = grain(p, 0.035, 1), grain(p, 0.006, 2)
    warm = 0.10 + 0.10 * blotch
    for at, reach, much in (((.046, -.105, 1.535), (.022, .03, .020), .55), ((0, -.165, 1.540), (.014, .03, .013), .55), ((.085, -.005, 1.553), (.014, .03, .034), .60),
                            ((0, -.15, 1.462), (.02, .03, .012), .25), ((0, -.10, 1.36), (.07, .05, .05), .22)):
        warm += much * spot(q, at, reach)
    for name, (head, tail, _) in joints.items():
        if not name.startswith("Left"):
            continue
        short = name[4:]
        if short[:-1] in ("Thumb", "Index", "Middle", "Ring", "Little"):
            warm += .30 * spot(q, head, (.010,) * 3) + (.35 * spot(q, tail, (.012,) * 3) if short[-1] == "3" else 0)
        elif short in ("LowerArm", "LowerLeg"):
            warm += .30 * spot(q, np.array(head) + (0, .035 if short == "LowerArm" else -.045, 0), (.04, .035, .04))
        elif short == "Toes":
            warm += .45 * spot(q, tail, (.05, .035, .03))
        elif short == "Foot":
            warm += .35 * spot(q, (head[0], head[1] + .045, .02), (.035, .03, .03))
    color = SKIN * (1 + .045 * blotch + .02 * fine)[:, None]
    mix = lambda c, to, w: c * (1 - np.clip(w, 0, 1))[:, None] + to * np.clip(w, 0, 1)[:, None]
    color = mix(color, WARM, .55 * warm)
    chest = (y < -.06) & (x > .06) & (x < .16) & (z > 1.14) & (z < 1.26)
    return color, mix, chest, blotch, fine


def head(p, color, mix, fine):
    x, y, z = np.abs(p[:, 0]), p[:, 1], p[:, 2]
    # Lips
    middle = 1.5015 + .0015 * smooth(x / .02)
    tall = np.where(z > middle, .0088, .0098) * np.sqrt(np.clip(1 - (x / .0262) ** 2, 0, 1))
    lips = smooth((tall - np.abs(z - middle)) / .0028) * (y < -.125) * (x < .0262)
    color = mix(color, LIPS, .62 * lips)
    strands = grain(np.column_stack([p[:, 0] * 1.0, y, z * .35]), .0016, 5)
    # Brows: thick near the nose, thin outward, highest at two thirds
    along = (x - .013) / .041
    line = 1.5868 + .0050 * np.sin(np.clip(along, 0, 1) * 2.35)
    thick = np.interp(along, [0, .12, .5, 1], [.0040, .0056, .0046, .0014])
    brow = smooth((thick - np.abs(z - line)) / .0036 + .45 * strands) * smooth((along + .10) / .16) * smooth((1.06 - along) / .12) * (y < -.075)
    color = mix(color, HAIR * 1.25, .80 * brow)
    # Cropped hair, its edge over the forehead, down before the ear and round to the neck
    edge = np.interp(y, [-.125, -.105, -.088, -.076, -.066, -.056, -.046, -.036, -.006, .018, .040, .070, .11], [1.627, 1.626, 1.621, 1.608, 1.590, 1.566, 1.540, 1.536, 1.585, 1.560, 1.522, 1.500, 1.494])
    ear = (x > .0775) & (z < 1.588) & (z > 1.505) & (y > -.036) & (y < .040)
    hairs = grain(np.column_stack([p[:, 0], y, z * .22]), .0011, 9)
    crop = smooth((z - edge) / .020 + .22 * hairs) * ~ear * (z > 1.48)
    color = mix(color, HAIR * 1.4, crop * (.80 + .22 * hairs))
    # Shaved, but not this morning
    beard = smooth((1.522 - z) / .02) * smooth((z - 1.432) / .025) * smooth((.004 - y) / .03) * smooth((np.hypot(x, (z - 1.505) * .9) - .030) / .02 + .25) * (1 - np.clip(lips * 2, 0, 1)) * ~ear
    lip = spot(np.column_stack([x, y, z]), (0, -.15, 1.519), (.020, .03, .0050)) * (1 - lips)
    color = mix(color, np.array([.17, .115, .095]), .30 * beard * (1 + .4 * fine) + .20 * lip)
    lids = spot(np.column_stack([x, y, z]), (.0335, -.13, 1.574), (.020, .03, .0085))
    color = mix(color, DEEP, .30 * lids)
    return color


def body(p, normals, joints):
    color, mix, chest, blotch, fine = skin(p, joints)
    at = np.where(chest)[0]
    if len(at):
        # The one place on the chest that stands out most from what is round it
        from mathutils.kdtree import KDTree
        tree = KDTree(len(at))
        for i, k in enumerate(at):
            tree.insert(p[k], i)
        tree.balance()
        for sign in 1, -1:
            side = at[p[at, 0] * sign > 0][::3]
            out = [np.dot(p[k] - np.mean([f[0] for f in tree.find_range(p[k], .011)], axis=0), normals[k]) for k in side]
            peak = p[side[int(np.argmax(out))]]
            far = np.linalg.norm(p - peak, axis=1)
            color = mix(color, DEEP * 1.15, .55 * smooth((.0135 - far) / .004))
            print("[Man] nipple at", peak.round(3))
    up = p[:, 2] > 1.40
    color[up] = head(p[up], color[up], mix, fine[up])
    return np.clip(color, 0, 1)


def eye(p, middle, ahead=(0, -1, 0)):
    way = (p - middle) / np.linalg.norm(p - middle, axis=1)[:, None]
    a = np.degrees(np.arccos(np.clip(way @ np.array(ahead), -1, 1)))
    white, iris, dark = np.array([.62, .57, .53]), np.array([.115, .065, .030]), np.array([.006, .005, .005])
    ring = smooth((29 - a) / 3)[:, None]
    light = np.interp(a, [10, 20, 28], [1.5, 1.0, .45])[:, None]
    color = white * (1 - .25 * smooth((a - 45) / 40))[:, None] * (1 - ring) + iris * light * ring
    pupil = smooth((12 - a) / 2)[:, None]
    return color * (1 - pupil) + dark * pupil
