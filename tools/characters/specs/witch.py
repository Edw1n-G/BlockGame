"""The swamp witch. Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def witch_spec():
    # Hunched over: the spine curves forward, the head hangs in front of the chest.
    spine = [((0, 0.97, 0.01), 0.15), ((0, 1.09, 0.04), 0.15), ((0, 1.19, 0.09), 0.145),
             ((0, 1.27, 0.15), 0.12)]
    neck = [((0, 1.31, 0.2), 0.052), ((0, 1.35, 0.24), 0.056)]
    head = [((0, 1.385, 0.285), 0.07), ((0, 1.44, 0.3), 0.098), ((0, 1.5, 0.3), 0.104),
            ((0, 1.56, 0.29), 0.088), ((0, 1.6, 0.28), 0.045)]
    robe = [((0, 0.7, 0.0), 0.19), ((0, 0.45, -0.01), 0.23), ((0, 0.2, -0.01), 0.26),
            ((0, 0.05, 0.0), 0.27), ((0, 0.0, 0.0), 0.2)]
    # Left arm hangs bony and bent; the right hand grips a walking staff in front of her.
    armL, elbowL, tipL = a_pose_arm((0.17, 1.2, 0.12), 14, 35, 0.22, 0.21, 0.1,
                                    (0.05, 0.044, 0.036, 0.032, 0.025, 0.033, 0.02))
    armR, elbowR, tipR = a_pose_arm((0.17, 1.2, 0.12), 10, 70, 0.22, 0.2, 0.08,
                                    (0.05, 0.044, 0.036, 0.032, 0.025, 0.034, 0.024))
    armR = mirrored_arm(armR)
    elbowR, tipR = mirror(elbowR), mirror(tipR)
    hand = Vector(armR[5][0])
    g, at = body_graph(spine, neck, head,
                       [(2, [((0.1, 1.24, 0.09), 0.08)] + armL), (2, [((-0.1, 1.24, 0.09), 0.08)] + armR)],
                       robe=robe, pelvis=((0, 0.85, 0), 0.16))
    grip = min(range(len(g.nodes)), key=lambda i: (g.nodes[i][0] - hand).length)  # right mid-hand node
    staff_x, staff_z = hand.x - 0.01, hand.z + 0.01
    staff_top = hand.y + 0.42
    g.chain(grip, [((staff_x, hand.y + 0.12, staff_z), 0.022), ((staff_x, hand.y + 0.3, staff_z), 0.022),
                   ((staff_x, staff_top - 0.04, staff_z), 0.034), ((staff_x, staff_top, staff_z), 0.05),
                   ((staff_x, staff_top + 0.05, staff_z), 0.03)])
    g.chain(grip, [((staff_x, hand.y - 0.15, staff_z), 0.024), ((staff_x, 0.45, staff_z), 0.024),
                   ((staff_x, 0.03, staff_z), 0.02), ((staff_x, 0.0, staff_z), 0.012)])
    # Long white hair falls over her back.
    g.chain(at["head"] + 3, [((0, 1.5, 0.2), 0.1), ((0, 1.4, 0.13), 0.09), ((0, 1.26, -0.06), 0.07),
                             ((0, 1.1, -0.12), 0.05), ((0, 0.98, -0.14), 0.022)])

    bones = [
        ("hips", None, (0, 0.85, 0), (0, 0.7, 0)),
        ("torso", "hips", (0, 0.95, 0.01), (0, 1.3, 0.18)),
        ("head", "torso", (0, 1.33, 0.22), (0, 1.6, 0.29)),
        ("hair", "head", (0, 1.5, 0.2), (0, 1.0, -0.13)),
        ("armL", "torso", (0.17, 1.2, 0.12), elbowL),
        ("forearmL", "armL", elbowL, tipL),
        ("armR", "torso", (-0.17, 1.2, 0.12), elbowR),
        ("forearmR", "armR", elbowR, tipR),
        ("legL", "hips", (0.09, 0.8, 0), (0.09, 0.05, 0.02)),
        ("legR", "hips", (-0.09, 0.8, 0), (-0.09, 0.05, 0.02)),
    ]

    def deform(p):
        if 0.7 < p.y < 1.3 and abs(p.x) < 0.16:
            p.z = 0.08 * (p.y - 0.85) + (p.z - 0.08 * (p.y - 0.85)) * 0.85
        if p.y < 0.0:
            p.y = 0.0
        return p

    skin, skinDark = hexc("#b9b79c"), hexc("#7f7d62")
    hair, hairDark = hexc("#dcd9cf"), hexc("#8f8c84")
    robe_c, robeDark = hexc("#2d2b30"), hexc("#151418")
    wood, woodDark = hexc("#4b3522"), hexc("#2a1c12")
    bone_c = hexc("#e2dcc6")
    hc = Vector((0, 1.5, 0.3))

    def is_staff(p):
        return math.hypot(p.x - staff_x, p.z - staff_z) < 0.06 and (p.y > hand.y + 0.06 or p.y < hand.y - 0.07)

    def region(t):
        p, b = t.p, t.bone
        if b == "forearmR" and is_staff(p):
            return "skull" if p.y > staff_top - 0.07 else "staff"
        if b == "hair":
            return "hair"
        if b == "head":
            l = p - hc
            if l.y > 0.05 or l.z < -0.02 or (abs(l.x) > 0.07 and l.y > -0.07):
                return "hair"
            return "skin"
        if b in ("forearmL", "forearmR"):
            tip = Vector(tipL if b == "forearmL" else tipR)
            return "skin" if (p - tip).length < 0.16 else "robe"
        return "robe"

    def paint(t):
        p, n = t.p, t.n
        r = region(t)
        if r == "staff":
            col = wood * (0.8 + 0.35 * noise(Vector((p.x * 40, p.y * 4, p.z * 40)), 2))
            if (p.y * 13) % 1.0 < 0.06:
                col = woodDark  # knots and twine
            return col * grain(t, 0.05)
        if r == "skull":
            col = bone_c
            l = Vector((p.x - staff_x, p.y - staff_top, p.z - staff_z))
            if l.z > 0.01 and ellipse(abs(l.x) - 0.018, l.y - 0.005, 0.013, 0.014) < 1:
                col = hexc("#1b1612")  # eye sockets
            if l.z > 0.01 and abs(l.x) < 0.02 and -0.04 < l.y < -0.03 and (l.x * 300) % 2 < 1:
                col = hexc("#3a3128")  # teeth
            return col * grain(t, 0.06)
        if r == "hair":
            ang = math.atan2(p.x, p.z - 0.2)
            v = 0.72 + 0.4 * noise(Vector((ang * 12, p.y * 4, 0)), 1.2)
            return mix(hairDark, hair, v - 0.3) * grain(t, 0.05)
        if r == "skin":
            col = mix(skin, skinDark, abs(n.x) * 0.3)
            if t.bone == "head":
                col = witch_face(p - hc, col)
            elif ((p.x + p.z) * 150) % 1.0 < 0.15:
                col = mix(col, skinDark, 0.6)  # bony knuckles
            return col * grain(t, 0.03)
        # robe: rags with vertical tears and a frayed hem
        ang = math.atan2(p.x, p.z)
        streak = noise(Vector((ang * 9, p.y * 2, 0)), 1.5)
        col = mix(robeDark, robe_c, 0.3 + 0.9 * streak)
        if p.y < 0.12 and ((ang * 14) % 1.0 < 0.35):
            col = robeDark * 0.7  # frayed hem
        if t.bone == "torso" and abs(p.y - 0.95) < 0.025:
            col = hexc("#4a3b2a")  # rope belt
        return col * grain(t, 0.06)

    def witch_face(l, col):
        x, y, ax = l.x, l.y, abs(l.x)
        # wrinkles across the forehead and cheeks
        if ax < 0.06 and 0.02 < y < 0.05 and ((y / 0.011) % 1.0 < 0.25):
            col = mix(col, skinDark, 0.5)
        # dark hollow sockets with pale staring eyes
        dx, dy = ax - 0.036, y + 0.005
        if ellipse(dx, dy, 0.024, 0.02) < 1:
            col = hexc("#2b2924")
            if ellipse(dx, dy, 0.012, 0.009) < 1:
                col = hexc("#e9e6d4")
                if ellipse(dx, dy, 0.004, 0.005) < 1:
                    col = hexc("#3c4a2a")
        # long crooked nose drawn as a shadow and a lit ridge
        if abs(x - 0.004 + y * 0.1) < 0.006 and -0.06 < y < -0.005:
            col = mix(col, skinDark, 0.7)
        if abs(x - 0.012) < 0.004 and -0.06 < y < -0.01:
            col = mix(col, hexc("#d6d3b7"), 0.6)
        # gaping mouth
        if ellipse(x, y + 0.085, 0.02, 0.009) < 1:
            col = hexc("#2a1815")
        if ellipse(x, y + 0.085, 0.024, 0.013) < 1 and col != hexc("#2a1815"):
            col = mix(col, skinDark, 0.6)
        # warts
        if ellipse(x + 0.045, y + 0.05, 0.005, 0.005) < 1:
            col = hexc("#6f6b4a")
        return col

    return dict(name="witch", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin", "hair"}, target=1300, headScale=1.7,
                sphereBones={"head"}, bigBones={"head"}, uprightBones={"hips"})
