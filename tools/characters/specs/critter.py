"""The spotted four-legged critter. Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def critter_spec():
    g = Graph()
    body = g.chain(None, [((0, 0.49, -0.3), 0.13), ((0, 0.5, -0.2), 0.2), ((0, 0.5, -0.05), 0.225),
                          ((0, 0.5, 0.1), 0.215), ((0, 0.52, 0.24), 0.18)])
    nodes = g.nodes
    head = g.chain(body, [((0, 0.56, 0.37), 0.14), ((0, 0.55, 0.48), 0.115), ((0, 0.52, 0.57), 0.07),
                          ((0, 0.515, 0.615), 0.068)])
    back = 1  # node at z -0.2
    front = 3  # node at z 0.1
    for side in (1, -1):
        for at, z in ((front, 0.2), (back, -0.22)):
            g.chain(at, [((side * 0.13, 0.36, z), 0.08), ((side * 0.15, 0.22, z), 0.066),
                         ((side * 0.15, 0.08, z), 0.056), ((side * 0.15, 0.03, z + 0.01), 0.056)])
        ear_base = 5  # head node at z .37
        g.chain(ear_base, [((side * 0.075, 0.67, 0.4), 0.035), ((side * 0.12, 0.72, 0.43), 0.02)])
    bones = [
        ("body", None, (0, 0.5, 0), (0, 0.5, -0.3)),
        ("head", "body", (0, 0.62, 0.38), (0, 0.53, 0.62)),
        ("legFL", "body", (0.17, 0.35, 0.24), (0.15, 0.02, 0.2)),
        ("legFR", "body", (-0.17, 0.35, 0.24), (-0.15, 0.02, 0.2)),
        ("legBL", "body", (0.17, 0.35, -0.24), (0.15, 0.02, -0.22)),
        ("legBR", "body", (-0.17, 0.35, -0.24), (-0.15, 0.02, -0.22)),
    ]

    def deform(p):
        if abs(p.x) < 0.22 and p.y > 0.3 and -0.32 < p.z < 0.3:
            p.y = 0.5 + (p.y - 0.5) * 0.92
        if p.z > 0.6:  # flat snout disc
            p.z = 0.6 + (p.z - 0.6) * 0.3
        if p.y < 0.0:
            p.y = 0.0
        return p

    pink, pinkDark, pinkLight = hexc("#eba7a6"), hexc("#c97c80"), hexc("#f6c6c2")
    spot = hexc("#8a5a44")

    def region(t):
        p = t.p
        if t.bone.startswith("leg") and p.y < 0.06:
            return "hoof"
        return "skin"

    def paint(t):
        p, n = t.p, t.n
        if region(t) == "hoof":
            col = hexc("#4a3a32")
            if abs(p.x - math.copysign(0.15, p.x)) < 0.004 and p.z > 0:
                col = col * 0.6  # split hoof
            return col * grain(t, 0.04)
        col = pink
        col = mix(col, pinkLight, max(0.0, -n.y) * 0.5)  # lighter belly
        if t.bone == "body" and noise(p, 9) > 0.66 and n.y > -0.3:
            col = mix(col, spot, 0.8)
        # bristles
        col = col * (0.93 + 0.1 * noise(Vector((p.x * 3, p.y * 3, p.z * 60)), 4))
        if t.bone == "head":
            if p.z > 0.6:  # snout disc with nostrils
                col = hexc("#e08f93")
                if ellipse(abs(p.x) - 0.022, p.y - 0.52, 0.011, 0.016) < 1:
                    col = hexc("#6b3a3e")
                return col
            if p.z > 0.585 and n.z > 0.2:
                col = mix(col, pinkDark, 0.5)
            dx, dy = abs(p.x) - 0.072, p.y - 0.615
            if p.z > 0.42 and ellipse(dx, dy, 0.013, 0.016) < 1:
                col = hexc("#1a1210")
                if ellipse(dx + 0.004, dy - 0.006, 0.004, 0.004) < 1:
                    col = hexc("#ffffff")
            if p.z > 0.42 and 0.62 < p.y < 0.645 and 0.055 < abs(p.x) < 0.095 and abs(p.y - 0.64 + (abs(p.x) - 0.075) * 0.3) < 0.004:
                col = hexc("#5a3a34")  # brow
            if p.y > 0.66 and abs(p.x) > 0.06 and n.z > 0.2:
                col = mix(col, pinkDark, 0.6)  # inner ear
            if p.z > 0.5 and p.y < 0.5 and abs(p.x) < 0.04:
                col = mix(col, hexc("#9c5a5e"), 0.7)  # mouth line
        if t.bone == "body" and p.z < -0.3 and abs(p.x) < 0.03:
            ang = math.atan2(p.x, p.y - 0.5)
            col = mix(col, pinkDark, 0.6)  # little tail
        return col * grain(t, 0.03)

    return dict(name="critter", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin"}, target=900, headScale=1.5,
                sphereBones={"head"}, bigBones={"head"})
