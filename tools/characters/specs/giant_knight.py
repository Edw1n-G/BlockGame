"""The giant knight (docs/giants.md): an empty suit of rusty plate armour. Spec for build_characters.py: joint graph, bones, paint.

The game turns "thigh", "shin" and "foot" itself, so that the feet stand on the ground."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def giant_knight_spec():
    arm, elbow, tip = a_pose_arm((0.31, 1.36, 0), 16, 18, 0.3, 0.27, 0.15,
                                 (0.105, 0.078, 0.07, 0.078, 0.066, 0.088, 0.062))
    h = {
        "pelvis": 0.86, "pelvisR": 0.17,
        "spine": [((0, 0.97, 0), 0.165), ((0, 1.09, 0.01), 0.195), ((0, 1.22, 0.015), 0.225), ((0, 1.34, 0.005), 0.21), ((0, 1.43, 0), 0.14)],
        "chestIndex": 3,
        "neck": [((0, 1.49, 0.0), 0.085)],
        "head": [((0, 1.55, 0.015), 0.115), ((0, 1.63, 0.015), 0.128), ((0, 1.71, 0.005), 0.12), ((0, 1.79, 0), 0.065)],
        "arm": [((0.2, 1.37, 0), 0.1)] + arm,
        "leg": [((0.13, 0.79, 0), 0.115), ((0.14, 0.64, 0), 0.105), ((0.145, 0.47, 0.012), 0.088), ((0.145, 0.32, 0), 0.085),
                ((0.145, 0.16, 0), 0.075), ((0.145, 0.075, 0), 0.074), ((0.145, 0.05, 0.08), 0.068), ((0.145, 0.04, 0.17), 0.045)],
    }
    g = humanoid(h)
    bones = [
        ("hips", None, (0, 0.88, 0), (0, 0.76, 0)),
        ("torso", "hips", (0, 0.98, 0), (0, 1.42, 0)),
        ("head", "torso", (0, 1.49, 0), (0, 1.8, 0)),
        ("armL", "torso", (0.31, 1.36, 0), elbow),
        ("forearmL", "armL", elbow, tip),
        ("armR", "torso", (-0.31, 1.36, 0), mirror(elbow)),
        ("forearmR", "armR", mirror(elbow), mirror(tip)),
    ]
    for side, letter in ((1, "L"), (-1, "R")):
        hip, knee, ankle = (side * 0.135, 0.8, 0), (side * 0.145, 0.45, 0.012), (side * 0.145, 0.09, 0)
        bones += [("thigh" + letter, "hips", hip, knee), ("shin" + letter, "thigh" + letter, knee, ankle),
                  ("foot" + letter, "shin" + letter, ankle, (side * 0.145, 0.04, 0.17))]

    def deform(p):
        ax = abs(p.x)
        # Pauldrons: wide bowls over the shoulders.
        d = (Vector((ax, p.y, p.z)) - Vector((0.32, 1.4, 0))).length
        if d < 0.17 and p.y > 1.34:
            p.y += 0.035
            p.x *= 1.06
        if p.y > 1.5 and p.z > 0.05 and ax < 0.1:
            p.z += 0.035 * (1 - ax / 0.1)  # the visor comes to an edge
        if p.y > 1.74 and ax < 0.045:
            p.y += 0.05  # a comb on the helmet
        p.y = max(p.y, 0.0)
        return p

    steel, lit, rust, gap, cloth, gold = (hexc(c) for c in ("#6f747a", "#a3a9ad", "#7a4a2c", "#1b191b", "#6e1c1c", "#a58440"))

    def tabard(t):
        ax = abs(t.p.x)
        return t.bone in ("torso", "hips") and ax < 0.12 and t.p.y < 1.3 and abs(t.n.z) > 0.35

    def region(t):
        return "cloth" if tabard(t) else "steel"

    def paint(t):
        p, n = t.p, t.n
        ax = abs(p.x)
        if tabard(t):
            col = cloth * (0.72 + 0.35 * noise(Vector((p.x * 30, p.y * 3, 0)), 1.7))
            if ax > 0.105:
                col = gold * 0.8
            # The badge: a tower.
            y = p.y - 1.13
            if t.n.z > 0 and (ax < 0.035 and -0.09 < y < 0.05 or ax < 0.052 and 0.05 <= y < 0.085 and not 0.015 < ax < 0.034):
                col = gold
            if 0.93 < p.y < 0.97:
                col = hexc("#3a2718") if ax > 0.03 else gold  # belt
            return col * grain(t, 0.06)
        # Brushed steel with rust that gathers in the noise.
        col = mix(steel, lit, 0.35 * noise(Vector((p.x * 12, p.y * 55, p.z * 12)), 1) + 0.35 * max(0, n.y))
        r = noise(p + Vector((5, 2, 9)), 8) + 0.35 * noise(p, 30)
        col = mix(col, rust, (r - 0.72) * 3.2)
        seams, soft = [], []
        if t.bone == "head":
            if p.z > 0.04:
                if abs(p.y - 1.655) < 0.017 and ax < 0.1:
                    return hexc("#ff7a1e") if 0.022 < ax < 0.07 and abs(p.y - 1.655) < 0.011 else hexc("#0a0808")
                if p.y < 1.62 and p.y > 1.53 and ax < 0.085 and math.sin(ax * 220) > 0.25 and math.sin(p.y * 210) > -0.2:
                    return gap  # breathing holes
                if ax < 0.008:
                    col = lit
            if p.y > 1.76 and ax < 0.03:
                col = cloth
            seams = [1.695, 1.52]
        elif t.bone == "torso":
            seams, soft = [1.33, 1.06], [1.45]
        elif t.bone == "hips":
            seams = [0.93, 0.87, 0.81]
        elif t.bone.startswith("thigh"):
            seams, soft = [0.72, 0.6], [0.51]
        elif t.bone.startswith("shin"):
            seams, soft = [0.41, 0.18], [0.1]
        elif t.bone.startswith("foot"):
            if math.sin(p.z * 150) > 0.85:
                col = col * 0.5
        elif t.bone.startswith("arm"):
            seams, soft = [1.3, 1.22], [1.1]
        elif t.bone.startswith("forearm"):
            seams = [0.98]
            if p.y < 0.83 and math.sin(p.x * 170) > 0.6:
                col = col * 0.5  # fingers
        for y in seams:
            if abs(p.y - y) < 0.007:
                col = col * 0.38
            elif 0 < p.y - y < 0.018:
                col = mix(col, lit, 0.6)
            elif abs(p.y - y - 0.03) < 0.008 and math.sin(math.atan2(p.x, p.z) * 14 + p.x * 60) > 0.8:
                col = gold * 0.7  # rivets
        for y in soft:
            if abs(p.y - y) < 0.02:
                col = gap * (1.6 if math.sin(p.x * 260) * math.sin(p.y * 260 + p.z * 200) > 0 else 1)  # mail between the plates
        return col * grain(t, 0.06)

    return dict(name="giant_knight", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"steel"}, target=1450, headScale=1.7, sphereBones={"head"}, bigBones={"head"},
                outDir=GIANTS_DIR)
