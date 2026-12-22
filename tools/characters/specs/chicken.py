"""A white hen. Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def chicken_spec():
    g = Graph()
    body = g.chain(None, [((0, 0.31, -0.14), 0.09), ((0, 0.275, -0.01), 0.15), ((0, 0.3, 0.11), 0.105)])
    g.chain(body, [((0, 0.385, 0.155), 0.062), ((0, 0.46, 0.16), 0.045), ((0, 0.53, 0.165), 0.064),
                   ((0, 0.525, 0.225), 0.026), ((0, 0.515, 0.268), 0.012)])  # neck, head, beak
    crown = 5
    g.chain(crown, [((0, 0.6, 0.165), 0.018), ((0, 0.605, 0.135), 0.014)])  # comb
    g.chain(0, [((0, 0.385, -0.2), 0.055), ((0, 0.44, -0.23), 0.035)])  # tail
    for side in (1, -1):
        g.chain(1, [((side * 0.14, 0.315, 0.01), 0.055), ((side * 0.15, 0.28, -0.07), 0.05), ((side * 0.135, 0.265, -0.13), 0.026)])
        leg = g.chain(1, [((side * 0.062, 0.17, 0.0), 0.042), ((side * 0.065, 0.1, -0.005), 0.018), ((side * 0.065, 0.025, 0.0), 0.017)])
        g.chain(leg, [((side * 0.068, 0.013, 0.055), 0.013)])
        g.chain(leg, [((side * 0.105, 0.013, 0.04), 0.011)])
        g.chain(leg, [((side * 0.03, 0.013, 0.04), 0.011)])
    bones = [
        ("body", None, (0, 0.29, 0.04), (0, 0.31, -0.15)),
        ("head", "body", (0, 0.37, 0.12), (0, 0.55, 0.17)),
    ]
    for name, side in (("L", 1), ("R", -1)):
        bones.append(("wing" + name, "body", (side * 0.11, 0.34, 0.03), (side * 0.135, 0.25, -0.15)))
        bones.append(("leg" + name, "body", (side * 0.062, 0.2, 0.0), (side * 0.065, 0.01, 0.01)))

    def deform(p):
        # A slim neck between the full breast and the head.
        slim = 1 - 0.3 * max(0.0, 1 - abs(p.y - 0.435) / 0.075)
        if p.z > 0.02:
            p.x, p.z = p.x * slim, 0.155 + (p.z - 0.155) * slim
        if p.y > 0.57 and abs(p.x) < 0.05 and p.z > 0.1:
            p.x *= 0.5  # thin comb
        if p.y > 0.4 and p.z < -0.14:
            p.x *= 0.6  # upright tail fan
        if abs(p.x) > 0.13 and p.y > 0.2:  # wings folded flat against the body
            p.x = math.copysign(0.13 + (abs(p.x) - 0.13) * 0.25, p.x)
        p.y = max(p.y, 0.0)
        return p

    feather, shade, red, yellow = hexc("#efe9dc"), hexc("#b9ab97"), hexc("#c2302b"), hexc("#dc9a35")

    def region(t):
        return "shank" if t.bone.startswith("leg") and t.p.y < 0.125 else "skin"

    def paint(t):
        p, n = t.p, t.n
        if region(t) == "shank":
            scales = 0.82 if math.sin(p.y * 420) > 0.55 else 1.0
            return yellow * scales * grain(t, 0.05)
        if t.bone == "head":
            ax = abs(p.x)
            if p.y > 0.583:
                return red * (0.8 + 0.3 * noise(p, 60)) * grain(t)
            if p.z > 0.185 and p.y < 0.503 and ax < 0.03 and p.y > 0.462:
                return red * grain(t)
            if p.z > 0.214:
                return (yellow * 0.6 if abs(p.y - 0.514) < 0.004 else yellow) * grain(t)
            if ellipse(p.z - 0.18, p.y - 0.548, 0.015, 0.014) < 1 and ax > 0.015:
                return hexc("#ffffff") if ellipse(p.z - 0.188, p.y - 0.553, 0.0045, 0.0045) < 1 else hexc("#14100e")
            if p.z > 0.165 and p.y > 0.505 and ax > 0.02:
                return mix(red, feather, 0.25) * grain(t)  # bare cheek
        # Rows of overlapping feathers: a dark rim under each scallop.
        size = 0.05 if t.bone.startswith("wing") else 0.034
        along, around = (p.z - p.y * 0.4) / size, (p.x if abs(n.y) > 0.7 else p.y) / size
        row = math.floor(along)
        cell = around + (0.5 if row % 2 else 0.0)
        dx, dz = cell - math.floor(cell) - 0.5, along - row
        col = mix(feather, shade, 0.75 if dz < 0.55 * dx * dx * 4 * 0.45 + 0.08 else 0.12 * dz)
        if t.bone == "body" and p.z < -0.17:
            col = mix(col, hexc("#6f6155"), 0.35 + 0.3 * (math.sin(p.x * 160) > 0.3))  # tail feathers
        return col * (0.95 + 0.08 * noise(p, 30)) * grain(t, 0.03)

    return dict(name="chicken", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin"}, target=1000, headScale=1.6,
                sphereBones={"head"}, bigBones={"head"})
