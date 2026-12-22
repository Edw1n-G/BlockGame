"""A spotted dairy cow. Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def cow_spec():
    g = Graph()
    # The skin starts at the shoulders: starting mid-body cuts the trunk into pieces.
    front = g.node((0, 0.86, 0.26), 0.245)
    back = g.chain(front, [((0, 0.83, -0.06), 0.28), ((0, 0.85, -0.38), 0.25)])
    # The rump tapers into the tail; a sudden step in radius leaves the skin open.
    g.chain(back, [((0, 0.88, -0.6), 0.17), ((0, 0.92, -0.71), 0.075), ((0, 0.9, -0.77), 0.036), ((0, 0.74, -0.79), 0.024),
                   ((0, 0.56, -0.79), 0.038), ((0, 0.48, -0.79), 0.022)])
    crown = len(g.nodes) + 1
    g.chain(front, [((0, 1.0, 0.47), 0.16), ((0, 1.13, 0.6), 0.14), ((0, 1.1, 0.72), 0.13),
                    ((0, 1.03, 0.84), 0.098), ((0, 0.98, 0.93), 0.095)])
    for side in (1, -1):
        for at, z in ((front, 0.27), (back, -0.42)):
            g.chain(at, [((side * 0.165, 0.6, z), 0.1), ((side * 0.175, 0.38, z), 0.066),
                         ((side * 0.175, 0.16, z), 0.055), ((side * 0.175, 0.04, z + 0.015), 0.066)])
        g.chain(crown, [((side * 0.16, 1.17, 0.57), 0.05), ((side * 0.25, 1.14, 0.56), 0.036)])  # ears
        g.chain(crown, [((side * 0.075, 1.27, 0.61), 0.034), ((side * 0.11, 1.35, 0.64), 0.018)])  # horns
    bones = [
        ("body", None, (0, 0.84, 0.1), (0, 0.84, -0.5)),
        ("head", "body", (0, 0.98, 0.4), (0, 1.02, 0.95)),
        ("tail", "body", (0, 0.95, -0.72), (0, 0.48, -0.79)),
    ]
    for name, x, z in (("legFL", 1, 0.27), ("legFR", -1, 0.27), ("legBL", 1, -0.42), ("legBR", -1, -0.42)):
        bones.append((name, "body", (x * 0.17, 0.64, z), (x * 0.175, 0.03, z)))

    def deform(p):
        if p.z > 0.93:  # blunt muzzle
            p.z = 0.93 + (p.z - 0.93) * 0.5
        if p.y > 1.06 and -0.6 < p.z < 0.3:  # flat back
            p.y = 1.06 + (p.y - 1.06) * 0.5
        if p.y < 0.66 and abs(p.x) < 0.13:  # the udder bulges out of the belly
            r = math.hypot(p.x / 0.13, (p.z + 0.2) / 0.14)
            if r < 1:
                p.y -= 0.09 * (1 - r * r)
        p.y = max(p.y, 0.0)
        return p

    white, black, pink = hexc("#e9e2d6"), hexc("#2c2624"), hexc("#d99a95")

    def region(t):
        return "hoof" if t.bone.startswith("leg") and t.p.y < 0.075 else "skin"

    def paint(t):
        p, n = t.p, t.n
        if region(t) == "hoof":
            col = hexc("#463c36")
            if abs(abs(p.x) - 0.175) < 0.007 and n.z > 0.2:
                col = col * 0.55  # split hoof
            return col * grain(t, 0.05)
        # Large patches with ragged edges.
        patch = noise(p + Vector((3.1, 0, 1.7)), 3.1) + 0.12 * (noise(p, 22) - 0.5)
        col = black if patch > 0.54 and not (t.bone.startswith("leg") and p.y < 0.56) else white
        if t.bone == "tail":
            col = black if p.y < 0.63 else white
        col = col * (0.9 + 0.14 * noise(Vector((p.x * 45, p.y * 7, p.z * 12)), 2))  # short hair
        if t.bone == "body" and n.y < -0.2 and math.hypot(p.x / 0.13, (p.z + 0.2) / 0.14) < 0.95:
            return pink * grain(t, 0.03)  # udder
        if t.bone == "head":
            ax = abs(p.x)
            if p.y > 1.23 and ax > 0.045:
                return mix(hexc("#cdbf9d"), hexc("#5b5044"), (p.y - 1.27) / 0.08) * grain(t)  # horns
            if p.z > 0.68:
                col = white if ax < 0.05 or p.z > 0.8 else black  # blaze between dark cheeks
            if p.z > 0.875:
                col = pink
                if ellipse(ax - 0.045, p.y - 1.0, 0.016, 0.02) < 1:
                    col = hexc("#5c3133")
                elif abs(p.y - 0.935 - ax * 0.15) < 0.006:
                    col = hexc("#8a4f50")  # mouth
            if ax > 0.15 and 1.08 < p.y < 1.2 and n.z > 0.2:
                col = mix(col, pink, 0.6)  # inner ear
            if p.z > 0.66 and p.z < 0.8 and ax > 0.06:
                eye = ellipse(p.z - 0.735, p.y - 1.135, 0.026, 0.024)
                if eye < 1:
                    col = hexc("#120d0c")
                    if ellipse(p.z - 0.742, p.y - 1.144, 0.008, 0.008) < 1:
                        col = hexc("#ffffff")
                elif eye < 1.9:
                    col = hexc("#8b7466")  # lids, so the eye shows on black hair
        return col * grain(t, 0.035)

    return dict(name="cow", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin"}, target=1300, headScale=1.4,
                sphereBones={"head"}, bigBones={"head"})
