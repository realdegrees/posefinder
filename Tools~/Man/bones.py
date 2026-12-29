"""Finds the joints of a standing body from its shape alone and gives them the names Unity's Humanoid expects."""
import heapq
import math

import numpy as np


def section(points, edges, at, along, reach):
    """Middle of the cut through a limb: where its edges cross the plane, near the given place."""
    at, along = np.array(at, float), np.array(along, float) / np.linalg.norm(along)
    high = (points - at) @ along
    a, b = high[edges[:, 0]], high[edges[:, 1]]
    cut = (a < 0) != (b < 0)
    t = (a[cut] / (a[cut] - b[cut]))[:, None]
    ring = points[edges[cut, 0]] * (1 - t) + points[edges[cut, 1]] * t
    ring = ring[np.linalg.norm(ring - at, axis=1) < reach]
    if len(ring) < 6:
        raise ValueError(f"No limb at {at}")
    return (ring.min(0) + ring.max(0)) / 2


def follow(points, edges, at, along, reach):
    for _ in range(4):
        at = section(points, edges, at, along, reach)
    return at


def distances(points, near, start, allowed):
    far = np.full(len(points), np.inf)
    heap = [(0.0, i) for i in start]
    far[list(start)] = 0
    while heap:
        d, i = heapq.heappop(heap)
        if d > far[i]:
            continue
        for k in near[i]:
            to = d + np.linalg.norm(points[k] - points[i])
            if allowed[k] and to < far[k]:
                far[k] = to
                heapq.heappush(heap, (to, k))
    return far


def fingers(points, edges, near, wrist, along):
    """The five fingers of the left hand, thumb first: from the knuckle to the tip."""
    hand = ((points - wrist) @ along > -0.005) & (np.linalg.norm(points - wrist, axis=1) < 0.24)
    start = [i for i in np.where(hand)[0] if (points[i] - wrist) @ along < 0.004]
    far = distances(points, near, start, hand)
    far[~np.isfinite(far)] = -1
    tips = []
    for i in np.argsort(-far):
        if far[i] < 0.07:
            break
        if all(far[k] <= far[i] for k in near[i]) and all(np.linalg.norm(points[i] - points[t]) > 0.017 for t in tips):
            tips.append(i)
    if len(tips) != 5:
        raise ValueError(f"Found {len(tips)} fingers, tips {[tuple(points[t].round(3)) for t in tips]}")
    # The thumb's tip is the one nearest to the wrist, the others follow from the front backward.
    thumb = min(tips, key=lambda t: np.linalg.norm(points[t] - wrist))
    tips = [thumb] + sorted((t for t in tips if t != thumb), key=lambda t: points[t][1])
    apart = [distances(points, near, [t], hand) for t in tips]
    shows = [[] for _ in tips]
    for i in range(4):
        # The way over the skin from one tip to the next goes through the web between them.
        at, web = tips[i + 1], tips[i + 1]
        while at != tips[i]:
            at = min(near[at], key=lambda k: apart[i][k] + np.linalg.norm(points[k] - points[at]))
            if far[at] < far[web]:
                web = at
        shows[i].append(apart[i][web])
        shows[i + 1].append(apart[i + 1][web])
    lines = []
    for tip, d, show in zip(tips, apart, shows):
        # Beside the thumb the web lies deep in the palm, so the other side of the index finger counts.
        length = show[-1] if tip == tips[1] else np.mean(show)
        line = [points[tip]]
        for back in np.linspace(0.008, length * 0.9, 16):
            ring = points[np.abs(d - back) < 0.004]
            line.append((ring.min(0) + ring.max(0)) / 2)
        lines.append((np.array(line), length))
    out = {}
    for name, (line, shown) in zip(("Thumb", "Index", "Middle", "Ring", "Little"), lines):
        steps = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(line, axis=0), axis=1))])
        inward = line[-1] - line[-8]
        inward /= np.linalg.norm(inward)
        def place(s):
            return np.array([np.interp(s, steps, line[:, k]) for k in range(3)]) if s <= steps[-1] else line[-1] + inward * (s - steps[-1])
        if name == "Thumb":
            knuckle = place(shown * 0.98)
            out[name] = [knuckle * 0.42 + wrist * 0.58, knuckle, place(shown * 0.47), line[0]]
        else:
            whole = shown / 0.80
            out[name] = [place(whole), place(whole * 0.52), place(whole * 0.26), line[0]]
    return out


def joints(points, edges):
    """name -> (head, tail, parent), the left at +x, facing -y. Symmetric about x = 0."""
    near = [[] for _ in points]
    for a, b in edges:
        near[a].append(b)
        near[b].append(a)
    find = lambda at, along, reach: follow(points, edges, at, along, reach)
    elbow = find((0.300, 0.02, 1.10), (0.42, 0, -1), 0.075)
    wrist = find((0.371, -0.01, 0.875), (0.30, -0.12, -1), 0.05)
    upper = find((0.235, 0.02, 1.25), (0.42, 0, -1), 0.085)
    # The shoulder's joint lies on the line of the upper arm, a hand's width inside the top of the arm.
    way = (upper - elbow) / np.linalg.norm(upper - elbow)
    shoulder = elbow + way * 0.285
    shoulder[0] = max(shoulder[0], 0.178)
    knee = find((0.158, 0.0, 0.452), (0, 0, 1), 0.10)
    ankle = find((0.180, 0.05, 0.088), (0, 0, 1), 0.06)
    hip = np.array([0.092, find((0.0, 0.0, 0.86), (0, 0, 1), 0.25)[1] - 0.004, 0.862])
    trunk = lambda z: find((0, 0, z), (0, 0, 1), 0.19)
    middle = lambda z, share: np.array([0, trunk(z)[1] + share, z])
    foot = points[(points[:, 2] < 0.05) & (points[:, 0] > 0.05)]
    tip = foot[foot[:, 1].argmin()]
    heel = foot[foot[:, 1].argmax()]
    forward = (tip - heel) * np.array([1, 1, 0])
    ball = heel + forward * 0.70
    ball[2] = 0.018
    toe = heel + forward * 0.98
    toe[2] = 0.014
    crown = points[:, 2].max()
    neck = find((0, 0.02, 1.415), (0, 0.35, 1), 0.10)
    skull = np.array([0, neck[1] - 0.012, 1.505])
    arm = (wrist - elbow) / np.linalg.norm(wrist - elbow)
    found = fingers(points, edges, near, wrist, arm)
    knuckle = found["Middle"][0]
    hand = wrist + (knuckle - wrist) * 0.95
    one = {
        "Hips": (middle(0.905, 0.010), middle(0.985, 0.012), None),
        "Spine": (middle(0.985, 0.012), middle(1.095, 0.014), "Hips"),
        "Chest": (middle(1.095, 0.014), middle(1.215, 0.022), "Spine"),
        "UpperChest": (middle(1.215, 0.022), neck, "Chest"),
        "Neck": (neck, skull, "UpperChest"),
        "Head": (skull, np.array([0, skull[1], crown]), "Neck"),
    }
    left = {
        "Shoulder": (np.array([0.022, shoulder[1] - 0.012, 1.352]), shoulder, "UpperChest"),
        "UpperArm": (shoulder, elbow, "Shoulder"),
        "LowerArm": (elbow, wrist, "UpperArm"),
        "Hand": (wrist, hand, "LowerArm"),
        "UpperLeg": (hip, knee, "Hips"),
        "LowerLeg": (knee, ankle, "UpperLeg"),
        "Foot": (ankle, ball, "LowerLeg"),
        "Toes": (ball, toe, "Foot"),
    }
    for finger, at in found.items():
        for i in range(3):
            left[f"{finger}{i + 1}"] = (at[i], at[i + 1], f"{finger}{i}" if i else "Hand")
    bones = dict(one)
    for side, sign in ("Left", 1), ("Right", -1):
        for name, (head, tail, parent) in left.items():
            turn = np.array([sign, 1, 1])
            bones[side + name] = (head * turn, tail * turn, parent if parent in one else side + parent)
    return bones


HANDLE, FLESH = 0.0165, 0.0085


def hand(found, side):
    """Along the hand, out of it past the thumb, and out of its palm."""
    at = lambda name, end=0: np.array(found[side + name][end])
    along = np.mean([at(f + "1") for f in ("Index", "Middle", "Ring", "Little")], axis=0) - at("Hand")
    along /= np.linalg.norm(along)
    up = at("Index1") - at("Little1")
    up -= along * (up @ along)
    up /= np.linalg.norm(up)
    palm = np.cross(along, up)
    # Relaxed fingers already bend toward the palm.
    bent = sum((at(f + "3", 1) - at(f + "1")) for f in ("Index", "Middle", "Ring", "Little"))
    return along, up, palm if bent @ palm > 0 else -palm


def grip(found, side):
    along, up, palm = hand(found, side)
    knuckles = np.mean([found[side + f + "1"][0] for f in ("Index", "Middle", "Ring", "Little")], axis=0)
    return knuckles - along * .010 + palm * (HANDLE + FLESH + .001), up
