"""The player figure. Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def player_spec():
    h = {
        "pelvis": 0.93, "pelvisR": 0.142,
        "spine": [((0, 1.02, 0), 0.128), ((0, 1.12, 0), 0.118), ((0, 1.23, 0.005), 0.137),
                  ((0, 1.33, 0.0), 0.146), ((0, 1.41, 0), 0.118)],
        "chestIndex": 4,
        "neck": [((0, 1.46, 0), 0.05), ((0, 1.5, 0.006), 0.052)],
        "head": [((0, 1.55, 0.028), 0.084), ((0, 1.6, 0.014), 0.12), ((0, 1.67, 0.0), 0.127),
                 ((0, 1.74, -0.01), 0.11), ((0, 1.79, -0.014), 0.05)],
        # sloping trapezius from the neck to the shoulder, then a relaxed A-pose arm
        "arm": [((0.1, 1.43, -0.005), 0.064), ((0.165, 1.395, 0), 0.06)] + ARM_P[0],
        "leg": [((0.1, 0.86, 0), 0.09), ((0.097, 0.7, 0), 0.076), ((0.095, 0.48, 0.005), 0.054),
                ((0.095, 0.34, -0.012), 0.06), ((0.095, 0.2, -0.005), 0.046), ((0.095, 0.08, 0), 0.044),
                ((0.095, 0.04, 0.035), 0.046), ((0.095, 0.035, 0.11), 0.036)],
        "ponytail": [((0, 1.73, -0.12), 0.05), ((0, 1.67, -0.175), 0.052), ((0, 1.56, -0.195), 0.042),
                     ((0, 1.45, -0.185), 0.026), ((0, 1.38, -0.175), 0.012)],
    }
    g = humanoid(h)
    # The ponytail hangs from the back of the head (the "1.80" head node).
    head_node = next(i for i, (p, r) in enumerate(g.nodes) if abs(p.y - 1.74) < 1e-6 and p.x == 0)
    g.chain(head_node, h["ponytail"])

    bones = [
        ("hips", None, (0, 0.95, 0), (0, 0.84, 0)),
        ("torso", "hips", (0, 1.05, 0), (0, 1.48, 0)),
        ("head", "torso", (0, 1.49, 0), (0, 1.8, 0)),
        ("ponytail", "head", (0, 1.71, -0.14), (0, 1.39, -0.175)),
        ("armL", "torso", (0.195, 1.375, 0), ARM_P[1]),
        ("forearmL", "armL", ARM_P[1], ARM_P[2]),
        ("armR", "torso", (-0.195, 1.375, 0), mirror(ARM_P[1])),
        ("forearmR", "armR", mirror(ARM_P[1]), mirror(ARM_P[2])),
        ("thighL", "hips", (0.095, 0.9, 0), (0.095, 0.48, 0)),
        ("shinL", "thighL", (0.095, 0.48, 0), (0.095, 0.05, 0.06)),
        ("thighR", "hips", (-0.095, 0.9, 0), (-0.095, 0.48, 0)),
        ("shinR", "thighR", (-0.095, 0.48, 0), (-0.095, 0.05, 0.06)),
    ]

    def deform(p):
        p = slope_shoulders(p, 1.47)
        # Torso and hips are wider than deep.
        if 0.85 < p.y < 1.48 and abs(p.x) < 0.15:
            p.z *= 0.78
            if 1.2 < p.y < 1.38 and p.z > 0:  # chest
                p.z += 0.022 * math.sin((p.y - 1.2) / 0.18 * math.pi) * max(0.0, 1 - abs(abs(p.x) - 0.055) / 0.07)
        if p.y < 0.0:
            p.y = 0.0
        return p

    skin, skinDark = hexc("#f2cfb3"), hexc("#d9a688")
    hair, hairDark, hairHi = hexc("#5a3322"), hexc("#3a1f14"), hexc("#8c5a3c")
    shirt, jacket, jacketDark = hexc("#ece6d6"), hexc("#2f5597"), hexc("#1d3666")
    scarf, tights = hexc("#c23b3b"), hexc("#2c2f3d")
    boot, sole = hexc("#6b4428"), hexc("#2e221a")
    iris, irisDark = hexc("#4a7a3a"), hexc("#1f3a1c")

    def region(t):
        p, b = t.p, t.bone
        if b == "ponytail":
            return "hair"
        if 1.405 < p.y < 1.49 and math.hypot(p.x, p.z) < 0.1:
            return "scarf"
        if p.y > 1.49 or b == "head":
            if is_hair(p):
                return "hair"
            return "skin"
        if b in ("forearmL", "forearmR"):
            return "sleeve" if p.y > 1.0 else "skin"
        if b in ("armL", "armR"):
            return "sleeve"
        if b in ("shinL", "shinR"):
            return "boot" if p.y < 0.4 else "tights"
        if b in ("thighL", "thighR", "hips") or p.y < 1.0:
            return "tights"
        opening = 0.035 + (1.42 - p.y) * 0.09
        if p.z > 0 and abs(p.x) < opening:
            return "shirt"
        return "jacket"

    def is_hair(p):
        front = p.z > 0.04
        if not front:
            return p.y > 1.55
        ax = abs(p.x)
        if ax > 0.074:  # side locks frame the face
            return p.y > 1.55
        # bangs: jagged strands down to the brows
        phase = (p.x / 0.034) % 1.0
        tip = 1.0 - abs(phase - 0.5) * 2
        return p.y > 1.708 - 0.028 * tip

    def face(p, col):
        x, y = p.x, p.y
        ax = abs(x)
        # blush
        if ellipse(ax - 0.06, y - 1.606, 0.02, 0.008) < 1:
            col = mix(col, hexc("#eb9a92"), 0.45)
        # eyes
        dx, dy = ax - 0.045, y - 1.645
        e = ellipse(dx, dy, 0.019, 0.023)
        if e < 1:
            col = hexc("#fbf8f2")
            if ellipse(dx + 0.002, dy + 0.002, 0.013, 0.02) < 1:
                col = mix(irisDark, iris, (0.02 - dy) / 0.036)
                if ellipse(dx + 0.002, dy, 0.0055, 0.008) < 1:
                    col = hexc("#120c0a")
                if ellipse(dx - 0.004, dy - 0.008, 0.0045, 0.0055) < 1:
                    col = hexc("#ffffff")
        # upper lash line with a flick at the outer corner
        if -0.021 < dx < 0.023 and 0.016 < dy < 0.027 - abs(dx) * 0.2:
            col = hexc("#1a0f0c")
        if 0.016 < dx < 0.028 and 0.01 < dy < 0.018 + (dx - 0.016) * 0.4:
            col = hexc("#1a0f0c")
        # lower lid hint
        if -0.012 < dx < 0.014 and -0.027 < dy < -0.022:
            col = mix(col, skinDark, 0.6)
        # brows
        by = 1.684 + 0.006 * math.cos((ax - 0.043) / 0.03)
        if 0.022 < ax < 0.068 and abs(y - by) < 0.004:
            col = hairDark
        # nose shade and mouth
        if ellipse(x - 0.005, y - 1.612, 0.004, 0.004) < 1:
            col = mix(col, skinDark, 0.7)
        if ax < 0.016 and abs(y - 1.576 + ax * ax * 6) < 0.0045:
            col = hexc("#9c4a4a")
        return col

    def paint(t):
        p, n = t.p, t.n
        r = region(t)
        if r == "hair":
            if t.bone == "ponytail":
                ang = math.atan2(p.x, p.z + 0.17)
                v = 0.82 + 0.3 * noise(Vector((ang * 4, p.y * 3, 0)), 3)
            else:
                ang = math.atan2(p.x, p.z)
                v = 0.8 + 0.32 * noise(Vector((ang * 9, p.y * 6, 0)), 1.0)
            col = hair * v
            if abs(p.y - 1.745) < 0.011 and t.bone == "head":  # glossy ring
                col = mix(col, hairHi, 0.6)
            if p.z > 0.04 and abs(p.x) < 0.074 and p.y < 1.725:  # bangs tips darker
                col = mix(col, hairDark, 0.35)
            return col
        if r == "skin":
            col = skin
            # simple muscle and form shading: darker on the sides and under forms
            side = abs(n.x) if t.bone in ("head", "torso") else 0.0
            col = mix(col, skinDark, side * 0.35)
            if t.bone in ("head",) and p.z > 0.03 and p.y > 1.54:
                col = face(p, col)
            if t.bone in ("forearmL", "forearmR") and p.y < 0.9:  # knuckles and finger lines
                if (p.z * 160) % 1.0 < 0.18 and p.y < 0.86:
                    col = mix(col, skinDark, 0.5)
            return col * grain(t, 0.02)
        if r == "sleeve" or r == "jacket":
            col = jacket
            if r == "sleeve":
                # two bunched folds inside the elbow, shifted a little by noise
                f = (p.y - 1.16 + 0.01 * noise(p, 30)) / 0.05
                if abs(f) < 1 and n.z > -0.3:
                    col = mix(col, jacketDark, 0.4 * max(0.0, math.sin(f * math.pi * 2)))
                if 1.0 < p.y < 1.035:  # cuff
                    col = mix(jacket, hexc("#d9d4c2"), 0.85)
            else:
                # lapels and a seam line
                opening = 0.035 + (1.42 - p.y) * 0.09
                if p.z > 0 and opening < abs(p.x) < opening + 0.016:
                    col = mix(col, jacketDark, 0.5)
                if abs(p.y - 1.08) < 0.04:  # waist folds
                    col = mix(col, jacketDark, 0.35 * max(0.0, math.sin(p.x * 90)))
                if p.z < 0 and abs(p.x) < 0.006:
                    col = mix(col, jacketDark, 0.6)
            return col * grain(t, 0.05) * (0.92 + 0.08 * noise(p, 40))
        if r == "shirt":
            col = shirt
            if abs(p.x) < 0.004:
                col = mix(col, hexc("#b9b2a0"), 0.6)  # buttons line
            if ((p.y - 1.3) / 0.06) % 1.0 < 0.12 and abs(p.x) < 0.012:
                col = hexc("#a59f8d")
            col = mix(col, hexc("#c9c2ae"), 0.4 * max(0.0, math.sin((p.x + p.y) * 70)))
            return col * grain(t, 0.03)
        if r == "scarf":
            col = scarf * (0.85 + 0.2 * noise(Vector((math.atan2(p.x, p.z) * 5, p.y * 60, 0)), 1))
            if abs(p.y - 1.49) < 0.004:
                col = col * 0.75
            return col * grain(t, 0.05)
        if r == "tights":
            # dark leggings: knee and hip creases, seams down the sides
            col = tights * (0.9 + 0.15 * max(0.0, n.z))
            if abs(p.y - 0.49) < 0.035:
                col = col * (1.0 + 0.18 * math.sin((p.y - 0.49) / 0.035 * math.pi * 2))
            if 0.83 < p.y < 0.9 and p.z > 0 and t.bone != "hips":
                col = col * 0.8
            if t.bone != "hips" and abs(abs(p.x) - 0.095 - 0.06) < 0.006 * 0 + 0.004:
                col = col * 0.85
            if 0.97 < p.y < 1.01:  # waistband
                col = hexc("#4a3426")
                if abs(p.x) < 0.015 and p.z > 0:
                    col = hexc("#c9a55a")
            return col * grain(t, 0.04)
        if r == "boot":
            col = boot * (0.9 + 0.15 * noise(p, 60))
            if p.y > 0.37:
                col = mix(boot, hexc("#8a6040"), 0.7)  # folded top
            if 0.2 < p.y < 0.36 and ((p.y * 70) % 1.0 < 0.15) and p.z > 0:
                col = col * 0.7  # laces
            if p.y < 0.028:
                col = sole
            return col * grain(t, 0.04)
        return Vector((255, 0, 255))

    return dict(name="player", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin", "hair"}, target=1300, headScale=1.7,
                sphereBones={"head"}, bigBones={"head"}, uprightBones={"hips", "torso"})
