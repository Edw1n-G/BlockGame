"""The vampire. Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def vampire_spec():
    spine = [((0, 1.08, 0), 0.105), ((0, 1.2, 0), 0.105), ((0, 1.32, 0.01), 0.118),
             ((0, 1.42, 0.02), 0.122), ((0, 1.5, 0.03), 0.1)]
    neck = [((0, 1.56, 0.05), 0.042), ((0, 1.61, 0.065), 0.044)]
    # A tall bald dome of a head.
    head = [((0, 1.65, 0.085), 0.058), ((0, 1.7, 0.07), 0.08), ((0, 1.77, 0.055), 0.088),
            ((0, 1.84, 0.045), 0.082), ((0, 1.89, 0.04), 0.06), ((0, 1.92, 0.038), 0.03)]
    arm, elbow, tip = a_pose_arm((0.16, 1.47, 0.03), 8, 10, 0.27, 0.27, 0.2,
                                 (0.05, 0.045, 0.038, 0.034, 0.026, 0.03, 0.012))
    robe = [((0, 0.75, 0.0), 0.15), ((0, 0.45, 0.0), 0.17), ((0, 0.15, 0.0), 0.185),
            ((0, 0.04, 0.0), 0.185), ((0, 0.0, 0.0), 0.13)]
    g, at = body_graph(spine, neck, head,
                       [(4, [((0.1, 1.5, 0.03), 0.066)] + arm), (4, [((-0.1, 1.5, 0.03), 0.066)] + mirrored_arm(arm))],
                       robe=robe, pelvis=((0, 0.97, 0), 0.115))
    # Small pointed ears.
    for s in (1, -1):
        g.chain(at["head"] + 2, [((s * 0.085, 1.78, 0.05), 0.022), ((s * 0.118, 1.81, 0.025), 0.01)])
    bones = [
        ("hips", None, (0, 0.97, 0), (0, 0.8, 0)),
        ("torso", "hips", (0, 1.08, 0), (0, 1.55, 0.04)),
        ("head", "torso", (0, 1.6, 0.06), (0, 1.92, 0.04)),
        ("armL", "torso", (0.16, 1.47, 0.03), elbow),
        ("forearmL", "armL", elbow, tip),
        ("armR", "torso", (-0.16, 1.47, 0.03), mirror(elbow)),
        ("forearmR", "armR", mirror(elbow), mirror(tip)),
        ("legL", "hips", (0.08, 0.92, 0), (0.08, 0.05, 0.02)),
        ("legR", "hips", (-0.08, 0.92, 0), (-0.08, 0.05, 0.02)),
    ]

    def deform(p):
        p = slope_shoulders(p, 1.54)
        if 0.85 < p.y < 1.53 and abs(p.x) < 0.13:
            p.z = 0.03 + (p.z - 0.03) * 0.72
        if p.y < 0.0:
            p.y = 0.0
        return p

    coat, coatDark = hexc("#22212a"), hexc("#0f0e14")
    skin, skinDark = hexc("#dcdbd0"), hexc("#9a9a8f")
    hc = Vector((0, 1.78, 0.055))

    def region(t):
        p, b = t.p, t.bone
        if b == "head" and p.y > 1.6:
            return "skin"
        if b in ("forearmL", "forearmR"):
            t_ = Vector(tip if b == "forearmL" else mirror(tip))
            return "skin" if (p - t_).length < 0.24 else "coat"
        return "coat"

    def paint(t):
        p, n = t.p, t.n
        r = region(t)
        if r == "skin":
            col = mix(skin, skinDark, abs(n.x) * 0.45)
            if t.bone == "head":
                if t.n.y > 0.5:
                    col = mix(col, hexc("#f2f1ea"), 0.4)  # shine on the bald dome
                if p.z - hc.z > 0.02:
                    col = vampire_face(p - hc, col)
            else:
                d = (p - Vector(tip if t.bone == "forearmL" else mirror(tip))).length
                if d < 0.02:
                    col = hexc("#3d3a33")  # dark claw nails
                elif d < 0.14 and ((p.x + p.z) * 120) % 1.0 < 0.2:
                    col = mix(col, skinDark, 0.7)  # long finger gaps
            return col * grain(t, 0.03)
        # long greatcoat: two rows of buttons, high collar, vertical folds
        col = coat * (0.85 + 0.3 * noise(Vector((math.atan2(p.x, p.z) * 6, p.y * 1.5, 0)), 1.5))
        if t.bone in ("torso", "hips") and p.z > 0.04:
            if 0.75 < p.y < 1.45 and abs(abs(p.x) - 0.03) < 0.008 and ((p.y * 16) % 1.0 < 0.35):
                col = hexc("#77767a")
            if abs(p.x) < 0.004:
                col = coatDark
        if 1.47 < p.y < 1.56 and t.bone == "torso":
            col = coatDark * 1.4  # raised collar
        if p.y < 0.06:
            col = coatDark
        return col * grain(t, 0.05)

    def vampire_face(l, col):
        x, y, ax = l.x, l.y, abs(l.x)
        dx, dy = ax - 0.033, y + 0.0
        if ellipse(dx, dy, 0.024, 0.022) < 1:
            col = mix(col, hexc("#4b4a52"), 0.75)  # sunken rings
        if ellipse(dx, dy, 0.013, 0.013) < 1:
            col = hexc("#f3f1e6")  # round staring eyes
            if ellipse(dx, dy, 0.005, 0.005) < 1:
                col = hexc("#111010")
        if 0.012 < ax < 0.06 and abs(y - 0.03 + (ax - 0.012) * 0.35) < 0.0045:
            col = hexc("#1b1a1d")  # heavy dark brows
        if abs(x) < 0.006 and -0.05 < y < -0.01:
            col = mix(col, skinDark, 0.55)  # hooked nose shadow
        if ax < 0.018 and abs(y + 0.075) < 0.003:
            col = hexc("#3a2f30")  # thin mouth
        if ax < 0.01 and -0.085 < y < -0.072 and ax > 0.002:
            col = hexc("#f6f4ea")  # two pointed front teeth
        return col

    return dict(name="vampire", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin"}, target=1300, headScale=1.7,
                sphereBones={"head"}, bigBones={"head"}, uprightBones={"hips", "torso"})
