"""The balding town official (generic archetype, original face). Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def official_spec():
    arm, elbow, tip = a_pose_arm((0.2, 1.37, 0), 15, 15, 0.24, 0.235, 0.12,
                                 (0.058, 0.052, 0.046, 0.042, 0.033, 0.04, 0.026))
    h = {
        "pelvis": 0.9, "pelvisR": 0.15,
        "spine": [((0, 1.0, 0.005), 0.152), ((0, 1.1, 0.012), 0.158), ((0, 1.21, 0.005), 0.15),
                  ((0, 1.32, 0), 0.145), ((0, 1.41, 0), 0.115)],
        "chestIndex": 4,
        "neck": [((0, 1.47, 0.005), 0.056), ((0, 1.51, 0.012), 0.058)],
        "head": [((0, 1.56, 0.03), 0.09), ((0, 1.62, 0.018), 0.115), ((0, 1.69, 0.008), 0.118),
                 ((0, 1.76, 0.0), 0.1), ((0, 1.8, -0.004), 0.05)],
        "arm": [((0.1, 1.43, -0.005), 0.068), ((0.17, 1.39, 0), 0.064)] + arm,
        "leg": [((0.1, 0.84, 0), 0.088), ((0.098, 0.68, 0), 0.075), ((0.097, 0.47, 0.005), 0.058),
                ((0.097, 0.31, -0.008), 0.056), ((0.097, 0.16, 0), 0.047), ((0.097, 0.07, 0), 0.045),
                ((0.097, 0.04, 0.04), 0.047), ((0.097, 0.035, 0.12), 0.036)],
    }
    g = humanoid(h)
    bones = [
        ("hips", None, (0, 0.92, 0), (0, 0.8, 0)),
        ("torso", "hips", (0, 1.02, 0), (0, 1.45, 0)),
        ("head", "torso", (0, 1.49, 0.01), (0, 1.8, 0.0)),
        ("armL", "torso", (0.2, 1.37, 0), elbow),
        ("forearmL", "armL", elbow, tip),
        ("armR", "torso", (-0.2, 1.37, 0), mirror(elbow)),
        ("forearmR", "armR", mirror(elbow), mirror(tip)),
        ("legL", "hips", (0.1, 0.86, 0), (0.097, 0.05, 0.06)),
        ("legR", "hips", (-0.1, 0.86, 0), (-0.097, 0.05, 0.06)),
    ]

    def deform(p):
        p = slope_shoulders(p, 1.46)
        if 0.82 < p.y < 1.44 and abs(p.x) < 0.17:
            p.z *= 0.8
            if 0.95 < p.y < 1.22 and p.z > 0:  # paunch
                p.z += 0.035 * math.sin((p.y - 0.95) / 0.27 * math.pi) * max(0.0, 1 - abs(p.x) / 0.13)
        if p.y < 0.0:
            p.y = 0.0
        return p

    suit, suitDark = hexc("#2a3247"), hexc("#151a28")
    shirt, tie = hexc("#eceae4"), hexc("#9b2a2a")
    skin, skinDark = hexc("#e3b597"), hexc("#bd8a70")
    hair = hexc("#7a6f63")
    shoe = hexc("#151515")
    hc = Vector((0, 1.66, 0.012))

    def region(t):
        p, b = t.p, t.bone
        if b == "head" and p.y > 1.5:
            l = p - hc
            if l.y < 0.06 and (l.z < -0.03 or (abs(l.x) > 0.095 and l.y > -0.03)) and l.y > -0.06:
                return "hair"
            return "skin"
        if b in ("forearmL", "forearmR"):
            t_ = Vector(tip if b == "forearmL" else mirror(tip))
            return "skin" if (p - t_).length < 0.13 else "suit"
        if b in ("legL", "legR") and p.y < 0.1:
            return "shoe"
        if b == "torso" and p.z > 0.02:
            opening = max(0.0, (p.y - 1.13) * 0.35)
            if abs(p.x) < opening:
                return "shirt"
        if b in ("torso", "head") and 1.43 < p.y < 1.5:
            return "shirt"
        if b in ("torso", "head") and p.y >= 1.5:
            return "skin"
        return "suit"

    def paint(t):
        p, n = t.p, t.n
        r = region(t)
        if r == "hair":
            v = 0.75 + 0.35 * noise(Vector((math.atan2(p.x, p.z) * 14, p.y * 50, 0)), 1)
            return hair * v * grain(t, 0.05)
        if r == "skin":
            col = mix(skin, skinDark, abs(n.x) * 0.35)
            if t.bone == "head":
                l = p - hc
                if l.y > 0.05:
                    col = mix(col, hexc("#f1cdb2"), 0.4 * max(0.0, t.n.y))  # bald crown shine
                if l.z > 0.02:
                    col = official_face(l, col)
            return col * grain(t, 0.03)
        if r == "shirt":
            col = shirt
            if abs(p.x) < 0.02 and p.z > 0 and 1.1 < p.y < 1.44:
                w = 0.012 + (1.42 - p.y) * 0.03
                if abs(p.x) < w:
                    col = tie * (0.85 + 0.2 * (((p.y + p.x) * 60) % 1.0 < 0.5))  # striped tie
            return col * grain(t, 0.03)
        if r == "shoe":
            col = shoe * (1.0 + 0.6 * max(0.0, n.y))
            return col * grain(t, 0.04)
        col = suit * (0.9 + 0.15 * noise(p, 40))
        if t.bone == "torso" and p.z > 0:
            opening = max(0.0, (p.y - 1.13) * 0.35)
            if opening < abs(p.x) < opening + 0.02:
                col = suitDark  # lapels
            if abs(p.x) < 0.006 and p.y < 1.13 and ((p.y * 12) % 1.0 < 0.3):
                col = hexc("#8a8778")  # buttons
        if t.bone in ("legL", "legR") and abs(p.x - math.copysign(0.097, p.x)) < 0.004 and p.z > 0:
            col = col * 0.8  # trouser crease
        if 0.86 < p.y < 0.9 and t.bone in ("hips", "torso"):
            col = hexc("#111111")  # belt
        return col * grain(t, 0.04)

    def official_face(l, col):
        x, y, ax = l.x, l.y, abs(l.x)
        # round glasses with thin dark frames
        dx, dy = ax - 0.04, y + 0.0
        ring = ellipse(dx, dy, 0.024, 0.02)
        if 0.72 < ring < 1.0 or (ax < 0.017 and abs(y - 0.004) < 0.003):
            col = hexc("#2a2624")
        elif ring < 0.72:
            col = mix(col, hexc("#cfe0e8"), 0.25)
            if ellipse(dx, dy, 0.01, 0.006) < 1:
                col = hexc("#f2eee6")
                if ellipse(dx, dy, 0.0045, 0.0055) < 1:
                    col = hexc("#3a4a5c")
        if 0.018 < ax < 0.062 and abs(y - 0.03) < 0.004:
            col = hexc("#6b6157")  # straight brows
        if ellipse(x, y + 0.035, 0.013, 0.014) < 1:
            col = mix(col, hexc("#d49c80"), 0.55)  # round nose
        if ax < 0.04 and -0.068 < y < -0.054 - ax * 0.1:
            col = mix(hexc("#8d8274"), hexc("#5c544c"), noise(Vector((x * 300, y * 300, 0)), 1))  # mustache
        if ax < 0.02 and abs(y + 0.078) < 0.0028:
            col = hexc("#8a4c44")
        if ax < 0.06 and abs(y + 0.105) < 0.006:
            col = mix(col, skinDark, 0.5)  # double chin
        return col

    return dict(name="official", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin", "hair"}, target=1250, headScale=1.7,
                sphereBones={"head"}, bigBones={"head"}, uprightBones={"hips", "torso"})
