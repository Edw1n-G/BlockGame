"""The court jester. Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def jester_spec():
    spine = [((0, 1.05, 0), 0.095), ((0, 1.16, 0), 0.09), ((0, 1.27, 0.005), 0.108),
             ((0, 1.37, 0), 0.115), ((0, 1.44, 0), 0.095)]
    neck = [((0, 1.5, 0.005), 0.04), ((0, 1.56, 0.01), 0.042)]
    head = [((0, 1.6, 0.03), 0.058), ((0, 1.65, 0.015), 0.085), ((0, 1.72, 0.0), 0.09),
            ((0, 1.78, -0.01), 0.075), ((0, 1.81, -0.012), 0.04)]
    arm, elbow, tip = a_pose_arm((0.17, 1.42, 0), 18, 15, 0.27, 0.27, 0.15,
                                 (0.045, 0.04, 0.034, 0.03, 0.024, 0.034, 0.016))
    legs = [((0.075, 0.93, 0), 0.068), ((0.078, 0.72, 0), 0.056), ((0.08, 0.5, 0.005), 0.042),
            ((0.08, 0.34, -0.01), 0.046), ((0.08, 0.2, -0.005), 0.034), ((0.08, 0.07, 0), 0.032),
            ((0.08, 0.035, 0.03), 0.036), ((0.08, 0.03, 0.12), 0.026), ((0.08, 0.06, 0.2), 0.014)]
    g, at = body_graph(spine, neck, head,
                       [(4, [((0.1, 1.45, 0), 0.06)] + arm), (4, [((-0.1, 1.45, 0), 0.06)] + mirrored_arm(arm))],
                       legs=legs, pelvis=((0, 0.97, 0), 0.105))
    # A three-pointed cap: the points curl out and down and end in bells (painted gold).
    crown = at["head"] + 3
    for d in ((1, 0), (-1, 0), (0, -1)):
        sx, sz = d
        g.chain(crown, [((sx * 0.07, 1.84, sz * 0.07), 0.045), ((sx * 0.15, 1.88, sz * 0.15), 0.028),
                        ((sx * 0.21, 1.84, sz * 0.21), 0.018), ((sx * 0.235, 1.79, sz * 0.235), 0.026)])
    bones = [
        ("hips", None, (0, 0.98, 0), (0, 0.88, 0)),
        ("torso", "hips", (0, 1.07, 0), (0, 1.5, 0)),
        ("head", "torso", (0, 1.53, 0), (0, 1.82, 0)),
        ("armL", "torso", (0.17, 1.42, 0), elbow),
        ("forearmL", "armL", elbow, tip),
        ("armR", "torso", (-0.17, 1.42, 0), mirror(elbow)),
        ("forearmR", "armR", mirror(elbow), mirror(tip)),
        ("thighL", "hips", (0.075, 0.93, 0), (0.08, 0.5, 0)),
        ("shinL", "thighL", (0.08, 0.5, 0), (0.08, 0.05, 0.1)),
        ("thighR", "hips", (-0.075, 0.93, 0), (-0.08, 0.5, 0)),
        ("shinR", "thighR", (-0.08, 0.5, 0), (-0.08, 0.05, 0.1)),
    ]

    def deform(p):
        p = slope_shoulders(p, 1.5)
        if 0.9 < p.y < 1.48 and abs(p.x) < 0.13:
            p.z *= 0.8
        if p.y < 0.0:
            p.y = 0.0
        return p

    red, redDark = hexc("#c4352b"), hexc("#7d1b16")
    crimson = hexc("#8e2235")
    skin, skinDark = hexc("#e2b78f"), hexc("#b9876a")
    glove = hexc("#c9a56a")
    gold = hexc("#e0b84a")
    ruff = hexc("#ebe6d8")
    hc = Vector((0, 1.7, 0.0))

    def region(t):
        p, b = t.p, t.bone
        if b == "head":
            l = p - hc
            if p.y > 1.8 or math.hypot(p.x, p.z) > 0.13:
                return "bell" if math.hypot(p.x, p.z) > 0.21 and p.y < 1.83 else "cap"
            if l.y > 0.04 or l.z < -0.01 or abs(l.x) > 0.075:
                return "cap"
            return "skin"
        if b == "torso" and 1.47 < p.y < 1.56:
            return "ruff"
        if b in ("forearmL", "forearmR"):
            t_ = Vector(tip if b == "forearmL" else mirror(tip))
            return "glove" if (p - t_).length < 0.2 else "suit"
        return "suit"

    def paint(t):
        p, n = t.p, t.n
        r = region(t)
        left = p.x >= 0
        if r == "bell":
            return gold * (0.8 + 0.4 * max(0.0, n.y)) * grain(t, 0.04)
        if r == "cap":
            ang = math.atan2(p.x, p.z)
            col = red if (ang > 0) != (ang > 2.4 or ang < -2.4) else crimson  # two-tone panels
            if p.y < 1.75 and abs(p.y - 1.745) < 0.012:
                col = gold  # brim band
            return col * (0.9 + 0.15 * noise(p, 40)) * grain(t, 0.05)
        if r == "ruff":
            ang = math.atan2(p.x, p.z)
            pleat = (ang / (2 * math.pi) * 24) % 1.0
            col = ruff * (0.75 + 0.35 * pleat)
            if p.y < 1.48:
                col = col * 0.7
            return col * grain(t, 0.04)
        if r == "skin":
            l = p - hc
            col = mix(skin, skinDark, abs(n.x) * 0.3)
            return jester_face(l, col) * grain(t, 0.03)
        if r == "glove":
            col = glove
            if ((p.x + p.z) * 140) % 1.0 < 0.15:
                col = mix(col, hexc("#8c6a3a"), 0.5)
            return col * grain(t, 0.04)
        # tight suit: one side red, the other crimson; folds at joints; a gold diamond on the chest
        col = red if left else crimson
        if t.bone in ("thighL", "thighR", "shinL", "shinR"):
            col = crimson if left else red
        if t.bone in ("shinL", "shinR") and p.y < 0.09:
            col = gold if p.y > 0.075 else col * 0.85  # pointed shoes with a gold trim
        if t.bone == "torso" and p.z > 0 and ellipse(abs(p.x) * 1.0, p.y - 1.28, 0.045, 0.07) < 1 \
                and abs(p.x) + abs(p.y - 1.28) * 0.65 < 0.045:
            col = gold
        for joint_y in (1.15, 0.5):
            if abs(p.y - joint_y) < 0.05 and t.bone not in ("torso", "hips"):
                col = mix(col, redDark, 0.35 * max(0.0, math.sin((p.y - joint_y) / 0.05 * math.pi * 2)))
        return col * (0.9 + 0.12 * noise(p, 30)) * grain(t, 0.04)

    def jester_face(l, col):
        x, y, ax = l.x, l.y, abs(l.x)
        if ellipse(ax - 0.05, y + 0.045, 0.016, 0.009) < 1:
            col = mix(col, hexc("#e0786a"), 0.55)  # rosy cheeks
        dx, dy = ax - 0.034, y + 0.002
        if ellipse(dx, dy, 0.016, 0.009) < 1:  # sly, half-closed almond eyes
            col = hexc("#f1ece0")
            if ellipse(dx + 0.002, dy - 0.002, 0.007, 0.007) < 1:
                col = hexc("#3b2a1a")
        if -0.016 < dx < 0.018 and 0.006 < dy < 0.012:
            col = hexc("#3b2416")  # heavy lids
        if 0.015 < ax < 0.06 and abs(y - 0.032 - (ax - 0.015) * 0.5) < 0.0035:
            col = hexc("#5a3a24")  # brows arched high
        if abs(x) < 0.004 and -0.04 < y < -0.008:
            col = mix(col, skinDark, 0.6)  # long thin nose
        if ax < 0.026 and abs(y + 0.07 - ax * ax * 30 + 0.003) < 0.003:
            col = hexc("#9a3a34")  # wide smirk
        return col

    return dict(name="jester", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin"}, target=1400, headScale=1.7,
                sphereBones={"head"}, bigBones={"head"}, uprightBones={"hips", "torso"})
