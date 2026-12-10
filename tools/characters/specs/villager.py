"""The bearded villager. Spec for build_characters.py: joint graph, bones, paint."""

from common import *  # noqa: F401,F403 (helpers, math, Vector)


def villager_spec():
    h = {
        "pelvis": 0.88, "pelvisR": 0.145,
        "spine": [((0, 0.98, 0), 0.14), ((0, 1.08, 0), 0.145), ((0, 1.2, -0.005), 0.145),
                  ((0, 1.31, -0.01), 0.14), ((0, 1.39, -0.008), 0.11)],
        "chestIndex": 4,
        "neck": [((0, 1.45, 0.012), 0.045), ((0, 1.5, 0.02), 0.048)],
        "head": [((0, 1.54, 0.04), 0.062), ((0, 1.6, 0.03), 0.1), ((0, 1.67, 0.02), 0.106),
                 ((0, 1.74, 0.012), 0.092), ((0, 1.78, 0.008), 0.05)],
        "arm": [((0.1, 1.405, -0.01), 0.068), ((0.165, 1.37, -0.005), 0.062)] + ARM_V[0],
        "leg": [((0.1, 0.82, 0), 0.085), ((0.097, 0.66, 0), 0.072), ((0.095, 0.46, 0.005), 0.056),
                ((0.095, 0.3, -0.008), 0.055), ((0.095, 0.16, 0), 0.047), ((0.095, 0.07, 0), 0.045),
                ((0.095, 0.04, 0.04), 0.046), ((0.095, 0.035, 0.11), 0.036)],
    }
    g = humanoid(h)
    bones = [
        ("hips", None, (0, 0.9, 0), (0, 0.8, 0)),
        ("torso", "hips", (0, 1.02, 0), (0, 1.42, 0)),
        ("head", "torso", (0, 1.47, 0.02), (0, 1.76, 0.01)),
        ("armL", "torso", (0.195, 1.35, 0), ARM_V[2]),
        ("armR", "torso", (-0.195, 1.35, 0), mirror(ARM_V[2])),
        ("legL", "hips", (0.095, 0.86, 0), (0.095, 0.05, 0.05)),
        ("legR", "hips", (-0.095, 0.86, 0), (-0.095, 0.05, 0.05)),
    ]

    def deform(p):
        p = slope_shoulders(p, 1.44)
        if 0.82 < p.y < 1.42 and abs(p.x) < 0.16:
            p.z *= 0.8
            if 0.95 < p.y < 1.2 and p.z > 0:  # round belly
                p.z += 0.03 * math.sin((p.y - 0.95) / 0.25 * math.pi) * max(0.0, 1 - abs(p.x) / 0.12)
        if p.y > 1.52:
            p.x *= 0.93
        if p.y < 0.0:
            p.y = 0.0
        return p

    skin, skinDark = hexc("#dba989"), hexc("#b98166")
    grey, greyDark, greyLight = hexc("#bdb9b0"), hexc("#8d8980"), hexc("#e4e1da")
    tunic, tunicDark, trim = hexc("#47744c"), hexc("#2c4a31"), hexc("#c9a55a")
    belt, trousers, shoe = hexc("#6b4626"), hexc("#8a7457"), hexc("#3e2c20")

    def region(t):
        p, b = t.p, t.bone
        if b == "head" and p.y > 1.47:
            return "hair" if is_hair(p) else "skin"
        if b in ("armL", "armR"):
            return "sleeve" if p.y > 0.91 else "skin"
        if b in ("legL", "legR"):
            if p.y < 0.13:
                return "shoe"
            return "tunic" if p.y > 0.6 else "trousers"
        if p.y > 1.43:
            return "skin" if p.z > -0.02 else "tunic"
        return "tunic"

    def is_hair(p):
        # bald on top, grey fringe around the sides and back
        if p.y > 1.7:
            return False
        if p.z > 0.06:
            return False
        if p.z > 0.035:
            return p.y > 1.6 and abs(p.x) > 0.075
        return p.y > 1.56

    def beard(p):
        """1 inside the beard on the face (painted, not modelled)."""
        ax = abs(p.x)
        if p.z < 0.0:
            return False
        top = 1.6 - max(0.0, 0.03 - ax) * 0.0
        if ax > 0.08:
            return p.y < 1.64 and p.z > 0.0
        if p.y < 1.585:
            return True
        # mustache over the mouth
        if ax < 0.045 and 1.585 <= p.y < 1.6 - ax * 0.15:
            return True
        return False

    def paint(t):
        p, n = t.p, t.bone and t.n
        r = region(t)
        if r == "hair":
            ang = math.atan2(p.x, p.z)
            v = 0.82 + 0.3 * noise(Vector((ang * 10, p.y * 25, 0)), 1.0)
            return grey * v
        if r == "skin":
            col = skin
            if t.bone == "head" and p.y > 1.5:
                col = mix(col, skinDark, abs(t.n.x) * 0.35)
                if p.y > 1.7:  # bald shine
                    col = mix(col, hexc("#ecc4a6"), 0.5 * max(0.0, t.n.y))
                if p.z > 0.0 and beard(p):
                    s = noise(Vector((p.x * 3, p.y * 40, 0)), 2)
                    col = mix(greyLight, greyDark, 0.25 + 0.5 * s)
                    if abs(p.x) < 0.012 and abs(p.y - 1.59) < 0.003:
                        col = hexc("#5a3a30")  # mouth shadow under the mustache
                    return col
                if p.z > 0.03:
                    col = face(p, col)
                return col * grain(t, 0.02)
            if t.bone == "torso":  # shirt collar
                return hexc("#d8cfb8") * grain(t, 0.03)
            if p.y < 0.86 and (p.z * 150) % 1.0 < 0.18:
                col = mix(col, skinDark, 0.5)
            return col * grain(t, 0.02)
        if r in ("tunic", "sleeve"):
            col = tunic * (0.9 + 0.15 * noise(p, 35))
            if r == "sleeve":
                if 0.91 < p.y < 0.95:
                    col = trim
                if abs(p.y - 1.15) < 0.05:
                    col = mix(col, tunicDark, 0.4 * max(0.0, math.sin((p.y - 1.15) / 0.05 * math.pi * 2)))
            else:
                if 0.94 < p.y < 0.99:
                    col = belt * (0.9 + 0.1 * noise(p, 90))
                    if abs(p.x) < 0.02 and p.z > 0:
                        col = hexc("#c9a55a")
                elif 0.6 < p.y < 0.64:
                    col = trim
                elif p.y < 0.94:
                    # vertical drape folds below the belt
                    ang = math.atan2(p.x, p.z)
                    col = mix(col, tunicDark, 0.35 * max(0.0, math.sin(ang * 7 + p.y * 3)))
                if 1.36 < p.y < 1.43 and p.z > 0 and abs(p.x) < 0.06:
                    col = trim  # collar trim
            return col * grain(t, 0.05)
        if r == "trousers":
            col = trousers * (0.9 + 0.12 * noise(p, 45))
            if abs(p.y - 0.46) < 0.04:
                col = mix(col, trousers * 0.75, 0.5 * max(0.0, math.sin(p.y * 160)))
            return col * grain(t, 0.05)
        if r == "shoe":
            col = shoe * (0.92 + 0.12 * noise(p, 60))
            if p.y < 0.025:
                col = hexc("#221812")
            return col * grain(t, 0.04)
        return Vector((255, 0, 255))

    def face(p, col):
        x, y = p.x, p.y
        ax = abs(x)
        dx, dy = ax - 0.04, y - 1.645
        if ellipse(dx, dy, 0.016, 0.011) < 1:
            col = hexc("#f4f0e6")
            if ellipse(dx + 0.001, dy, 0.008, 0.01) < 1:
                col = hexc("#5a3a22")
                if ellipse(dx + 0.001, dy, 0.004, 0.005) < 1:
                    col = hexc("#160f0b")
        if -0.017 < dx < 0.018 and 0.009 < dy < 0.014:
            col = hexc("#3a2a20")  # upper lid
        if -0.014 < dx < 0.014 and -0.018 < dy < -0.013:
            col = mix(col, skinDark, 0.6)  # bags under the eyes
        # bushy grey brows
        if 0.014 < ax < 0.07 and 0.018 < dy < 0.032 - (ax - 0.014) * 0.12:
            col = mix(greyLight, greyDark, noise(Vector((x * 300, y * 300, 0)), 1))
        # forehead wrinkles
        if ax < 0.06 and p.y > 1.675 and ((p.y - 1.675) / 0.012) % 1.0 < 0.22 and p.y < 1.71:
            col = mix(col, skinDark, 0.55)
        # nose
        if ellipse(x, y - 1.615, 0.012, 0.012) < 1:
            col = mix(col, hexc("#cf9278"), 0.6)
        if ellipse(ax - 0.008, y - 1.608, 0.004, 0.003) < 1:
            col = mix(col, skinDark, 0.8)
        return col

    return dict(name="villager", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin", "hair"}, target=1200, headScale=1.7,
                sphereBones={"head"}, bigBones={"head"}, uprightBones={"hips", "torso"})
