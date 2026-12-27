"""The giant spider (docs/giants.md). Spec for build_characters.py: joint graph, bones, paint.

Every leg has two bones, which the game turns itself so that the tip stands on the ground: "leg<n><side>" from the
hip to the knee and "shin<n><side>" from the knee to the tip."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)

# Front to back: hip height along the body, direction from the side towards the front in degrees, reach of knee and tip.
LEGS = [(0.23, 52, 0.62, 1.3), (0.09, 18, 0.6, 1.22), (-0.05, -16, 0.6, 1.24), (-0.19, -48, 0.66, 1.42)]


def leg_points(i, side):
    z, angle, knee, tip = LEGS[i]
    a = math.radians(angle)
    dx, dz = side * math.cos(a), math.sin(a)
    hip = (side * 0.17, 0.66, z)
    return hip, (hip[0] + dx * knee, 1.12, z + dz * knee), (hip[0] + dx * tip, 0.0, z + dz * tip)


def giant_spider_spec():
    g = Graph()
    first = g.node((0, 0.68, LEGS[0][0]), 0.17)
    trunk = [first]
    for z, r in ((LEGS[1][0], 0.19), (LEGS[2][0], 0.185), (LEGS[3][0], 0.14)):
        trunk.append(g.chain(trunk[-1], [((0, 0.68, z), r)]))
    g.chain(trunk[3], [((0, 0.7, -0.31), 0.09), ((0, 0.76, -0.45), 0.2), ((0, 0.84, -0.66), 0.33), ((0, 0.86, -0.9), 0.35),
                       ((0, 0.8, -1.12), 0.24), ((0, 0.74, -1.26), 0.1)])
    head = g.chain(first, [((0, 0.66, 0.38), 0.14), ((0, 0.65, 0.5), 0.135)])
    for side in (1, -1):
        g.chain(head, [((side * 0.075, 0.58, 0.6), 0.055), ((side * 0.085, 0.45, 0.65), 0.035), ((side * 0.06, 0.34, 0.64), 0.014)])
        for i in range(4):
            hip, knee, tip = (Vector(p) for p in leg_points(i, side))
            g.chain(trunk[i], [(tuple(hip), 0.075), (tuple(hip.lerp(knee, 0.5)), 0.062), (tuple(knee), 0.06),
                               (tuple(knee.lerp(tip, 0.35)), 0.045), (tuple(knee.lerp(tip, 0.75)), 0.03), (tuple(tip), 0.014)])
    bones = [
        ("body", None, (0, 0.68, 0.1), (0, 0.68, -0.25)),
        ("abdomen", "body", (0, 0.71, -0.32), (0, 0.8, -1.2)),
        ("head", "body", (0, 0.66, 0.34), (0, 0.6, 0.62)),
    ]
    for side, letter in ((1, "L"), (-1, "R")):
        for i in range(4):
            hip, knee, tip = leg_points(i, side)
            bones.append((f"leg{i + 1}{letter}", "body", hip, knee))
            bones.append((f"shin{i + 1}{letter}", f"leg{i + 1}{letter}", knee, tip))

    def deform(p):
        p.y = max(p.y, 0.0)
        return p

    dark, brown, pale, red = hexc("#241c1c"), hexc("#4a3428"), hexc("#a08a6c"), hexc("#8e1f1a")

    def region(t):
        return "skin"

    def paint(t):
        p, n = t.p, t.n
        ax = abs(p.x)
        fur = 0.78 + 0.4 * noise(Vector((p.x * 60, p.y * 14, p.z * 60)), 1.6)
        col = mix(dark, brown, 0.25 + 0.6 * noise(p, 9))
        if t.bone.startswith(("leg", "shin")):
            i = int(t.bone[-2]) - 1
            hip, knee, tip = (Vector(v) for v in leg_points(i, 1 if p.x > 0 else -1))
            if t.bone.startswith("leg"):
                along = (p - hip).length / (knee - hip).length
            else:
                along = 1 + (p - knee).length / (tip - knee).length
            band = math.sin(along * 14)
            col = mix(col, pale, 0.55 if band > 0.55 else 0.0)
            if abs(along - 1) < 0.07:
                col = dark * 0.8  # knee joint
            if along > 1.88:
                col = hexc("#120e0e")  # claw
            return col * fur * grain(t, 0.05)
        if t.bone == "abdomen":
            # A pale marking like a skull with a red hourglass below it.
            if n.y > 0.1:
                z = p.z + 0.82
                bone = ellipse(p.x, z, 0.17, 0.2) < 1 or ellipse(p.x, z + 0.17, 0.1, 0.13) < 1
                if bone:
                    col = mix(pale, hexc("#cbb894"), noise(p, 14))
                    if ellipse(ax - 0.075, z - 0.0, 0.045, 0.06) < 1 or ellipse(p.x, z + 0.1, 0.02, 0.035) < 1:
                        col = dark * 0.6
                    if z < -0.17 and math.sin(p.x * 95) > 0.35:
                        col = dark * 0.7
                elif abs(math.sin(p.z * 19 + ax * 9)) > 0.93:
                    col = mix(col, pale, 0.35)
            elif n.y < -0.5 and ax < 0.03 + abs(p.z + 0.85) * 0.6 and abs(p.z + 0.85) < 0.2:
                col = red
            return col * fur * grain(t, 0.05)
        if t.bone == "head":
            if p.y < 0.56 and p.z > 0.5:
                col = mix(red * 0.55, hexc("#0e0b0b"), (0.52 - p.y) / 0.16)  # fangs
                return col * grain(t, 0.05)
            for ex, ey, er in ((0.04, 0.665, 0.032), (0.105, 0.69, 0.023), (0.035, 0.735, 0.018), (0.085, 0.752, 0.014)):
                e = ellipse(ax - ex, p.y - ey, er, er)
                if p.z > 0.42 and e < 1:
                    return hexc("#ffd9a0") if e < 0.12 else hexc("#d8260f")
                if p.z > 0.42 and e < 1.7:
                    return hexc("#0c0808")
        elif n.y > 0.4 and ax < 0.03:
            col = mix(col, pale, 0.5)  # stripe on the back
        return col * fur * grain(t, 0.05)

    return dict(name="giant_spider", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin"}, target=1480, headScale=1.8, sphereBones={"head", "abdomen"}, bigBones={"head"},
                outDir=GIANTS_DIR)
