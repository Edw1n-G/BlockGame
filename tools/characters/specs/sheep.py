"""A woolly sheep with a dark face. Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def sheep_spec():
    g = Graph()
    front = g.node((0, 0.63, 0.19), 0.24)
    back = g.chain(front, [((0, 0.63, -0.06), 0.285), ((0, 0.63, -0.32), 0.24)])
    g.chain(back, [((0, 0.64, -0.47), 0.15), ((0, 0.66, -0.55), 0.075), ((0, 0.6, -0.6), 0.045), ((0, 0.52, -0.61), 0.035)])  # short tail
    crown = len(g.nodes) + 1
    g.chain(front, [((0, 0.76, 0.36), 0.16), ((0, 0.86, 0.47), 0.135), ((0, 0.8, 0.57), 0.095), ((0, 0.72, 0.66), 0.07)])
    for side in (1, -1):
        for at, z in ((front, 0.2), (back, -0.31)):
            g.chain(at, [((side * 0.125, 0.36, z), 0.08), ((side * 0.13, 0.26, z), 0.043),
                         ((side * 0.13, 0.12, z), 0.038), ((side * 0.13, 0.03, z + 0.01), 0.046)])
        g.chain(crown, [((side * 0.14, 0.87, 0.46), 0.042), ((side * 0.23, 0.82, 0.45), 0.028)])  # hanging ears
    bones = [
        ("body", None, (0, 0.62, 0.08), (0, 0.62, -0.38)),
        ("head", "body", (0, 0.76, 0.32), (0, 0.76, 0.68)),
        ("tail", "body", (0, 0.64, -0.47), (0, 0.5, -0.57)),
    ]
    for name, x, z in (("legFL", 1, 0.2), ("legFR", -1, 0.2), ("legBL", 1, -0.31), ("legBR", -1, -0.31)):
        bones.append((name, "body", (x * 0.127, 0.44, z), (x * 0.13, 0.02, z)))

    def woolly(p):
        """The fleece ends above the knees and behind the face."""
        return p.y > 0.31 and p.z < 0.47 + 0.35 * max(0.0, p.y - 0.84) + 0.015 * math.sin(p.x * 60) and not (abs(p.x) > 0.12 and p.z > 0.38 and p.y > 0.8)

    def deform(p):
        if woolly(p) and p.z < 0.4:  # lumps of wool
            lump = 1 + 0.07 * (noise(p, 9) - 0.5)
            p = Vector((p.x * lump, 0.62 + (p.y - 0.62) * lump, p.z * lump))
        p.y = max(p.y, 0.0)
        return p

    wool, shade, dark = hexc("#e8e0cf"), hexc("#b5a78f"), hexc("#3a322e")

    def region(t):
        if t.bone.startswith("leg") and t.p.y < 0.05:
            return "hoof"
        return "wool" if woolly(t.p) else "skin"

    def paint(t):
        p, n = t.p, t.n
        part = region(t)
        if part == "hoof":
            return hexc("#211c1a") * grain(t, 0.05)
        if part == "wool":
            # Curls: small round spots with a dark rim.
            curl = noise(p, 26)
            col = mix(shade, wool, min(1.0, 0.25 + 1.35 * curl))
            col = mix(col, shade, 0.35 * max(0.0, -n.y))  # dusty belly
            return col * (0.9 + 0.16 * noise(p + Vector((5, 2, 1)), 7)) * grain(t, 0.05)
        col = dark * (0.88 + 0.22 * noise(Vector((p.x * 40, p.y * 9, p.z * 14)), 2))
        if t.bone == "head":
            ax = abs(p.x)
            if p.z > 0.655:
                col = hexc("#5b4a45")
                if ellipse(ax - 0.026, p.y - 0.735, 0.01, 0.012) < 1:
                    col = hexc("#1a1312")
                elif abs(p.y - 0.695 - ax * 0.15) < 0.005:
                    col = hexc("#1f1614")  # mouth
            if ax > 0.13 and n.z > 0.2:
                col = mix(col, hexc("#a8746c"), 0.45)  # inner ear
            if 0.48 < p.z < 0.64 and ax > 0.04:
                eye = ellipse(p.z - 0.56, p.y - 0.835, 0.034, 0.027)
                if eye < 1:
                    col = hexc("#e2b858")
                    if ellipse(p.z - 0.56, p.y - 0.835, 0.021, 0.01) < 1:
                        col = hexc("#0f0b0a")  # slit pupil
                elif eye < 1.7:
                    col = hexc("#6b5a50")  # lids, so the eye shows on the dark face
        return col * grain(t, 0.035)

    return dict(name="sheep", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin", "wool"}, target=1200, headScale=1.4,
                sphereBones={"head"}, bigBones={"head"})
