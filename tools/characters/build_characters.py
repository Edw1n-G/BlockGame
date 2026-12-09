"""Builds the PSX-style character meshes (player, villager, critter) as .glb files.

Run headless from the repository root:

    blender -b --python tools/characters/build_characters.py -- [names...]

Each character is one closed, welded low-poly mesh (about 800 to 1,500 triangles) made with
Blender's Skin modifier from a graph of joints, smoothed and decimated. Details such as eyes,
brows, lips, beards, hair strands, clothing folds and ambient occlusion are painted into one
256x256 texture (no geometry). The texture is painted procedurally: every texel is mapped back
to its point on the body, and the paint functions below decide its colour from that point.

Model space (as in docs/characters.md): +Y up, +Z forward, +X is the character's left,
1 unit = 1 block, feet at the origin. Blender space is (x, -z, y); the glTF exporter turns it
back. Bone names must match the part names that the character's clips animate.
"""

import bpy
import bmesh
import math
import os
import sys
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(ROOT, "EdwinCraft", "Content", "Core", "Characters")
TEX = 256
TMP_DIR = os.environ.get("TMPDIR", "/tmp")  # the painted PNG is also left here for inspection


def B(x, y, z):
    """Model space -> Blender space."""
    return Vector((x, -z, y))


def M(v):
    """Blender space -> model space."""
    return Vector((v.x, v.z, -v.y))


# ---------------------------------------------------------------------------------------------
# Small helpers for painting
# ---------------------------------------------------------------------------------------------

def hash3(x, y, z):
    h = math.sin(x * 127.1 + y * 311.7 + z * 74.7) * 43758.5453
    return h - math.floor(h)


def noise(p, scale):
    """Value noise in [0, 1) at a 3D point."""
    x, y, z = p.x * scale, p.y * scale, p.z * scale
    ix, iy, iz = math.floor(x), math.floor(y), math.floor(z)
    fx, fy, fz = x - ix, y - iy, z - iz
    fx, fy, fz = fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy), fz * fz * (3 - 2 * fz)

    def c(a, b, d):
        return hash3(ix + a, iy + b, iz + d)

    x00 = c(0, 0, 0) + (c(1, 0, 0) - c(0, 0, 0)) * fx
    x10 = c(0, 1, 0) + (c(1, 1, 0) - c(0, 1, 0)) * fx
    x01 = c(0, 0, 1) + (c(1, 0, 1) - c(0, 0, 1)) * fx
    x11 = c(0, 1, 1) + (c(1, 1, 1) - c(0, 1, 1)) * fx
    y0 = x00 + (x10 - x00) * fy
    y1 = x01 + (x11 - x01) * fy
    return y0 + (y1 - y0) * fz


def hexc(s):
    s = s.lstrip("#")
    return Vector((int(s[0:2], 16), int(s[2:4], 16), int(s[4:6], 16)))


def mix(a, b, t):
    t = max(0.0, min(1.0, t))
    return a + (b - a) * t


def ellipse(dx, dy, rx, ry):
    """< 1 inside the ellipse."""
    return (dx / rx) ** 2 + (dy / ry) ** 2


def grain(t, amount=0.05):
    """Per-texel brightness jitter: the grainy look of hand-painted PS1 textures."""
    return 1.0 + (hash3(t.px, t.py, 7) - 0.5) * 2 * amount


class Texel:
    """What a paint function knows about one texel: model-space point, normal and bone."""

    def __init__(self, p, n, bone, weights, px=0, py=0):
        self.p = p
        self.n = n
        self.bone = bone
        self.weights = weights
        self.px = px
        self.py = py


# ---------------------------------------------------------------------------------------------
# Humanoid joint graph shared by the player and the villager
# ---------------------------------------------------------------------------------------------

class Graph:
    def __init__(self):
        self.nodes = []  # (model position, radius)
        self.edges = []

    def node(self, pos, r):
        self.nodes.append((Vector(pos), r))
        return len(self.nodes) - 1

    def chain(self, start, points):
        """Adds nodes along points (pos, r), linked from start. Returns the last node."""
        last = start
        for pos, r in points:
            n = self.node(pos, r)
            if last is not None:
                self.edges.append((last, n))
            last = n
        return last


def a_pose_arm(shoulder, abduct, bend, upper, fore, hand, radii):
    """A relaxed A-pose arm for the left side (+X).

    The upper arm hangs `abduct` degrees out from the body, the forearm bends `bend` degrees
    forward at the elbow. Returns (nodes, elbow, tip), nodes as (position, radius) pairs for the
    shoulder, mid upper arm, elbow, mid forearm, wrist, mid hand and finger tips.
    """
    a, b = math.radians(abduct), math.radians(bend)
    s = Vector(shoulder)
    d1 = Vector((math.sin(a), -math.cos(a), 0))
    d2 = Vector((math.sin(a) * math.cos(b), -math.cos(a) * math.cos(b), math.sin(b)))
    elbow = s + d1 * upper
    wrist = elbow + d2 * fore
    tip = wrist + d2 * hand
    points = [s, s + d1 * upper * 0.45, elbow, elbow + d2 * fore * 0.5, wrist, wrist + d2 * hand * 0.5, tip]
    return [(tuple(p), r) for p, r in zip(points, radii)], tuple(elbow), tuple(tip)


def mirror(p):
    return (-p[0], p[1], p[2])


def humanoid(h):
    """Joint graph for a humanoid. h holds the proportions."""
    g = Graph()
    pelvis = g.node((0, h["pelvis"], 0), h["pelvisR"])
    spine = g.chain(pelvis, h["spine"])
    chest = h["chestIndex"] + 1  # node index of the chest node in the spine chain (after pelvis)
    neckTop = g.chain(spine, h["neck"])
    headTop = g.chain(neckTop, h["head"])
    for side in (1, -1):
        arm = [((side * x, y, z), r) for (x, y, z), r in h["arm"]]
        g.chain(chest, arm)
        leg = [((side * x, y, z), r) for (x, y, z), r in h["leg"]]
        g.chain(pelvis, leg)
    return g


# ---------------------------------------------------------------------------------------------
# Characters
# ---------------------------------------------------------------------------------------------

ARM_P = a_pose_arm((0.195, 1.375, 0), 17, 15, 0.235, 0.235, 0.12,
                   (0.054, 0.048, 0.041, 0.037, 0.03, 0.037, 0.024))
ARM_V = a_pose_arm((0.195, 1.35, 0), 15, 15, 0.245, 0.235, 0.12,
                   (0.058, 0.052, 0.046, 0.042, 0.033, 0.038, 0.025))


def slope_shoulders(p, top):
    """Shaves the square shoulder corner into a sloping trapezius line (no coat-hanger shoulders)."""
    ax = abs(p.x)
    if 0.05 < ax < 0.26 and 1.25 < p.y < top + 0.04:
        line = top - 0.42 * (ax - 0.05)
        if p.y > line:
            p.y = line + (p.y - line) * 0.3
    return p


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


# ---------------------------------------------------------------------------------------------
# More NPCs: swamp witch, jester, vampire, town official (original designs on common archetypes)
# ---------------------------------------------------------------------------------------------

def body_graph(spine, neck, head, arms, legs=None, robe=None, pelvis=None):
    """A humanoid joint graph from explicit node lists.

    spine/neck/head/robe: [(pos, r)] chains (robe hangs from the pelvis down to the ground and
    replaces the legs); arms: [(attach index in spine, [(pos, r)...])]; legs: [(pos, r)] for the
    left leg, mirrored for the right. Returns (graph, {name: node index}).
    """
    g = Graph()
    p = g.node(pelvis[0], pelvis[1])
    first_spine = len(g.nodes)
    top = g.chain(p, spine)
    neck_top = g.chain(top, neck)
    head_first = len(g.nodes)
    g.chain(neck_top, head)
    for attach, arm in arms:
        g.chain(first_spine + attach, arm)
    if legs:
        for side in (1, -1):
            g.chain(p, [((side * x, y, z), r) for (x, y, z), r in legs])
    if robe:
        g.chain(p, robe)
    return g, {"pelvis": p, "head": head_first, "spine": first_spine}


def mirrored_arm(nodes):
    return [((-x, y, z), r) for (x, y, z), r in nodes]


def near_segment(p, a, b, r):
    return dist_segment(p, Vector(a), Vector(b)) < r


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


def official_spec():
    arm, elbow, tip = a_pose_arm((0.2, 1.37, 0), 15, 15, 0.24, 0.235, 0.12,
                                 (0.058, 0.052, 0.046, 0.042, 0.033, 0.04, 0.026))
    h = {
        "pelvis": 0.9, "pelvisR": 0.15,
        "spine": [((0, 1.0, 0.005), 0.152), ((0, 1.1, 0.012), 0.158), ((0, 1.21, 0.005), 0.15),
                  ((0, 1.32, 0), 0.145), ((0, 1.41, 0), 0.115)],
        "chestIndex": 4,
        "neck": [((0, 1.47, 0.005), 0.056), ((0, 1.51, 0.012), 0.058)],
        "head": [((0, 1.56, 0.03), 0.09), ((0, 1.62, 0.018), 0.115), ((0, 1.69, 0.008), 0.118),
                 ((0, 1.76, 0.0), 0.1), ((0, 1.8, -0.004), 0.05)],
        "arm": [((0.1, 1.43, -0.005), 0.068), ((0.17, 1.39, 0), 0.064)] + arm,
        "leg": [((0.1, 0.84, 0), 0.088), ((0.098, 0.68, 0), 0.075), ((0.097, 0.47, 0.005), 0.058),
                ((0.097, 0.31, -0.008), 0.056), ((0.097, 0.16, 0), 0.047), ((0.097, 0.07, 0), 0.045),
                ((0.097, 0.04, 0.04), 0.047), ((0.097, 0.035, 0.12), 0.036)],
    }
    g = humanoid(h)
    bones = [
        ("hips", None, (0, 0.92, 0), (0, 0.8, 0)),
        ("torso", "hips", (0, 1.02, 0), (0, 1.45, 0)),
        ("head", "torso", (0, 1.49, 0.01), (0, 1.8, 0.0)),
        ("armL", "torso", (0.2, 1.37, 0), elbow),
        ("forearmL", "armL", elbow, tip),
        ("armR", "torso", (-0.2, 1.37, 0), mirror(elbow)),
        ("forearmR", "armR", mirror(elbow), mirror(tip)),
        ("legL", "hips", (0.1, 0.86, 0), (0.097, 0.05, 0.06)),
        ("legR", "hips", (-0.1, 0.86, 0), (-0.097, 0.05, 0.06)),
    ]

    def deform(p):
        p = slope_shoulders(p, 1.46)
        if 0.82 < p.y < 1.44 and abs(p.x) < 0.17:
            p.z *= 0.8
            if 0.95 < p.y < 1.22 and p.z > 0:  # paunch
                p.z += 0.035 * math.sin((p.y - 0.95) / 0.27 * math.pi) * max(0.0, 1 - abs(p.x) / 0.13)
        if p.y < 0.0:
            p.y = 0.0
        return p

    suit, suitDark = hexc("#2a3247"), hexc("#151a28")
    shirt, tie = hexc("#eceae4"), hexc("#9b2a2a")
    skin, skinDark = hexc("#e3b597"), hexc("#bd8a70")
    hair = hexc("#7a6f63")
    shoe = hexc("#151515")
    hc = Vector((0, 1.66, 0.012))

    def region(t):
        p, b = t.p, t.bone
        if b == "head" and p.y > 1.5:
            l = p - hc
            if l.y < 0.06 and (l.z < -0.03 or (abs(l.x) > 0.095 and l.y > -0.03)) and l.y > -0.06:
                return "hair"
            return "skin"
        if b in ("forearmL", "forearmR"):
            t_ = Vector(tip if b == "forearmL" else mirror(tip))
            return "skin" if (p - t_).length < 0.13 else "suit"
        if b in ("legL", "legR") and p.y < 0.1:
            return "shoe"
        if b == "torso" and p.z > 0.02:
            opening = max(0.0, (p.y - 1.13) * 0.35)
            if abs(p.x) < opening:
                return "shirt"
        if b in ("torso", "head") and 1.43 < p.y < 1.5:
            return "shirt"
        if b in ("torso", "head") and p.y >= 1.5:
            return "skin"
        return "suit"

    def paint(t):
        p, n = t.p, t.n
        r = region(t)
        if r == "hair":
            v = 0.75 + 0.35 * noise(Vector((math.atan2(p.x, p.z) * 14, p.y * 50, 0)), 1)
            return hair * v * grain(t, 0.05)
        if r == "skin":
            col = mix(skin, skinDark, abs(n.x) * 0.35)
            if t.bone == "head":
                l = p - hc
                if l.y > 0.05:
                    col = mix(col, hexc("#f1cdb2"), 0.4 * max(0.0, t.n.y))  # bald crown shine
                if l.z > 0.02:
                    col = official_face(l, col)
            return col * grain(t, 0.03)
        if r == "shirt":
            col = shirt
            if abs(p.x) < 0.02 and p.z > 0 and 1.1 < p.y < 1.44:
                w = 0.012 + (1.42 - p.y) * 0.03
                if abs(p.x) < w:
                    col = tie * (0.85 + 0.2 * (((p.y + p.x) * 60) % 1.0 < 0.5))  # striped tie
            return col * grain(t, 0.03)
        if r == "shoe":
            col = shoe * (1.0 + 0.6 * max(0.0, n.y))
            return col * grain(t, 0.04)
        col = suit * (0.9 + 0.15 * noise(p, 40))
        if t.bone == "torso" and p.z > 0:
            opening = max(0.0, (p.y - 1.13) * 0.35)
            if opening < abs(p.x) < opening + 0.02:
                col = suitDark  # lapels
            if abs(p.x) < 0.006 and p.y < 1.13 and ((p.y * 12) % 1.0 < 0.3):
                col = hexc("#8a8778")  # buttons
        if t.bone in ("legL", "legR") and abs(p.x - math.copysign(0.097, p.x)) < 0.004 and p.z > 0:
            col = col * 0.8  # trouser crease
        if 0.86 < p.y < 0.9 and t.bone in ("hips", "torso"):
            col = hexc("#111111")  # belt
        return col * grain(t, 0.04)

    def official_face(l, col):
        x, y, ax = l.x, l.y, abs(l.x)
        # round glasses with thin dark frames
        dx, dy = ax - 0.04, y + 0.0
        ring = ellipse(dx, dy, 0.024, 0.02)
        if 0.72 < ring < 1.0 or (ax < 0.017 and abs(y - 0.004) < 0.003):
            col = hexc("#2a2624")
        elif ring < 0.72:
            col = mix(col, hexc("#cfe0e8"), 0.25)
            if ellipse(dx, dy, 0.01, 0.006) < 1:
                col = hexc("#f2eee6")
                if ellipse(dx, dy, 0.0045, 0.0055) < 1:
                    col = hexc("#3a4a5c")
        if 0.018 < ax < 0.062 and abs(y - 0.03) < 0.004:
            col = hexc("#6b6157")  # straight brows
        if ellipse(x, y + 0.035, 0.013, 0.014) < 1:
            col = mix(col, hexc("#d49c80"), 0.55)  # round nose
        if ax < 0.04 and -0.068 < y < -0.054 - ax * 0.1:
            col = mix(hexc("#8d8274"), hexc("#5c544c"), noise(Vector((x * 300, y * 300, 0)), 1))  # mustache
        if ax < 0.02 and abs(y + 0.078) < 0.0028:
            col = hexc("#8a4c44")
        if ax < 0.06 and abs(y + 0.105) < 0.006:
            col = mix(col, skinDark, 0.5)  # double chin
        return col

    return dict(name="official", graph=g, bones=bones, deform=deform, paint=paint, region=region,
                skinRegions={"skin", "hair"}, target=1250, headScale=1.7,
                sphereBones={"head"}, bigBones={"head"}, uprightBones={"hips", "torso"})



# ---------------------------------------------------------------------------------------------
# Building
# ---------------------------------------------------------------------------------------------

def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def build_mesh(spec):
    g = spec["graph"]
    me = bpy.data.meshes.new(spec["name"] + "Skin")
    me.from_pydata([B(*p) for p, r in g.nodes], g.edges, [])
    ob = bpy.data.objects.new(spec["name"], me)
    bpy.context.scene.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)

    skin = ob.modifiers.new("skin", "SKIN")
    skin.branch_smoothing = 0.6
    skin.use_smooth_shade = True
    for i, (p, r) in enumerate(g.nodes):
        sv = me.skin_vertices[0].data[i]
        sv.radius = (r, r)
        sv.use_root = i == 0
    sub = ob.modifiers.new("sub", "SUBSURF")
    sub.levels = 2
    sub.render_levels = 2
    bpy.ops.object.modifier_apply(modifier="skin")
    bpy.ops.object.modifier_apply(modifier="sub")

    # Shape: deform in model space, then relax a little.
    for v in me.vertices:
        v.co = B(*spec["deform"](M(v.co)))
    sm = ob.modifiers.new("smooth", "SMOOTH")
    sm.factor = 0.4
    sm.iterations = 2
    bpy.ops.object.modifier_apply(modifier="smooth")

    # Weld anything the skin hulls left apart, then decimate to the triangle budget.
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-4)
    bm.to_mesh(me)
    bm.free()

    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    dec = ob.modifiers.new("dec", "DECIMATE")
    dec.ratio = spec["target"] / tris
    dec.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier="dec")
    tri = ob.modifiers.new("tri", "TRIANGULATE")
    bpy.ops.object.modifier_apply(modifier="tri")
    for p in me.polygons:
        p.use_smooth = True
    # Smoothing lifts the soles a little: put the feet back on the ground.
    lowest = min(v.co.z for v in me.vertices)
    for v in me.vertices:
        v.co.z -= lowest
    return ob


def build_armature(spec, ob):
    arm = bpy.data.armatures.new(spec["name"] + "Rig")
    rig = bpy.data.objects.new(spec["name"] + "Rig", arm)
    bpy.context.scene.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    made = {}
    for name, parent, head, tail in spec["bones"]:
        b = arm.edit_bones.new(name)
        b.head = B(*head)
        b.tail = B(*tail)
        if parent:
            b.parent = made[parent]
        made[name] = b
    bpy.ops.object.mode_set(mode="OBJECT")

    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.parent_set(type="ARMATURE_AUTO")

    # Any vertex the heat solver missed goes to the nearest bone.
    segs = [(n, B(*h), B(*t)) for n, _, h, t in spec["bones"]]
    groups = {vg.name: vg for vg in ob.vertex_groups}
    missed = 0
    for v in ob.data.vertices:
        if sum(g.weight for g in v.groups) > 1e-3:
            continue
        missed += 1
        best = min(segs, key=lambda s: dist_segment(v.co, s[1], s[2]))
        groups[best[0]].add([v.index], 1.0, "REPLACE")
    if missed:
        print(f"  {missed} vertices had no weights; gave them the nearest bone")
    return rig


def dist_segment(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.length_squared, 1e-9)))
    return (a + ab * t - p).length


def vertex_weights(ob):
    names = {vg.index: vg.name for vg in ob.vertex_groups}
    out = []
    for v in ob.data.vertices:
        w = {names[g.group]: g.weight for g in v.groups if g.weight > 0}
        out.append(w)
    return out


def unwrap(spec, ob, weights):
    """Lays the UVs out like a hand-made PS1 atlas: one upright strip per bone.

    Faces go to their dominant bone. Limbs and the torso are unrolled as cylinders around the bone
    with the seam at the back, heads as spheres (latitude/longitude), so the texel grid stays
    upright on the body and the face sits undistorted in the middle of the head island. Island
    sizes follow the real surface size, except heads, which get spec["headScale"] times more.
    """
    me = ob.data
    bones = {n: (B(*h), B(*t)) for n, _, h, t in spec["bones"]}
    up = Vector((0, 0, 1))
    forward = Vector((0, -1, 0))
    faces = {}
    for poly in me.polygons:
        w = {}
        for vi in poly.vertices:
            for k, x in weights[vi].items():
                w[k] = w.get(k, 0) + x
        faces.setdefault(dominant(w), []).append(poly)

    uv = me.uv_layers.new(name="UVMap").data
    for bone, polys in faces.items():
        head, tail = bones[bone]
        sphere = bone in spec.get("sphereBones", ())
        if sphere:
            centre = (head + tail) / 2 + spec.get("sphereOffset", {}).get(bone, Vector())
            axis = up
        else:
            centre = head
            axis = (tail - head).normalized()
            if bone in spec.get("uprightBones", ()):
                axis = -up if axis.z < 0 else up
        # Angle 0 faces forward; for bones that run forward, it faces up.
        ref = forward if abs(axis.dot(forward)) < 0.8 else up
        front = (ref - axis * ref.dot(axis)).normalized()
        side = axis.cross(front)
        verts = {vi for p in polys for vi in p.vertices}
        radius = sum(((me.vertices[vi].co - centre) - axis * (me.vertices[vi].co - centre).dot(axis)).length
                     for vi in verts) / max(1, len(verts))
        scale = spec["headScale"] if bone in spec.get("bigBones", ()) else 1.0
        vsign = -1.0 if axis.z < -0.3 else 1.0  # model up stays up in the texture
        for poly in polys:
            cap = 0 if sphere else int(poly.normal.dot(axis) / 0.8)  # end caps get a planar island
            if cap:
                for li in poly.loop_indices:
                    d = me.vertices[me.loops[li].vertex_index].co - centre
                    uv[li].uv = (d.dot(side) * scale + 3.0 * cap, d.dot(front) * scale + 3.0)
                continue
            coords = []
            for li in poly.loop_indices:
                d = me.vertices[me.loops[li].vertex_index].co - centre
                ang = math.atan2(d.dot(side), d.dot(front))
                if sphere:
                    lat = math.asin(max(-1.0, min(1.0, d.dot(axis) / max(d.length, 1e-6))))
                    v = lat * radius
                else:
                    v = d.dot(axis) * vsign
                coords.append([li, ang, v])
            angs = [c[1] for c in coords]
            if max(angs) - min(angs) > math.pi:
                for c in coords:
                    if c[1] < 0:
                        c[1] += 2 * math.pi
            for li, ang, v in coords:
                uv[li].uv = (ang * radius * scale, v * scale)
    # Offset bones so islands do not overlap, then let Blender pack them without rotating.
    for i, (bone, polys) in enumerate(faces.items()):
        for poly in polys:
            for li in poly.loop_indices:
                uv[li].uv = (uv[li].uv.x + i * 10.0, uv[li].uv.y)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.pack_islands(rotate=False, margin=0.01)
    bpy.ops.object.mode_set(mode="OBJECT")


def dominant(w):
    return max(w.items(), key=lambda kv: kv[1])[0] if w else ""


def mark_sharp(spec, ob, weights):
    """Hard edges only where clothing meets something else (spec point 5)."""
    me = ob.data
    me.use_auto_smooth = True
    me.auto_smooth_angle = math.pi
    region = {}
    for poly in me.polygons:
        c = Vector((0, 0, 0))
        n = Vector((0, 0, 0))
        w = {}
        for vi in poly.vertices:
            c += me.vertices[vi].co
            for k, x in weights[vi].items():
                w[k] = w.get(k, 0) + x
        c /= len(poly.vertices)
        region[poly.index] = spec["region"](Texel(M(c), M(poly.normal), dominant(w), w))
    edge_faces = {}
    for poly in me.polygons:
        for ek in poly.edge_keys:
            edge_faces.setdefault(ek, []).append(poly.index)
    soft = spec["skinRegions"]
    sharp = 0
    for e in me.edges:
        fs = edge_faces.get(e.key, [])
        rs = {region[f] for f in fs}
        hard = len(rs) > 1 and any(r not in soft for r in rs)
        e.use_edge_sharp = hard
        sharp += hard
    print(f"  {sharp} sharp edges at clothing borders")


def paint_texture(spec, ob, weights, path):
    me = ob.data
    me.calc_normals_split()
    me.calc_loop_triangles()
    uv = me.uv_layers.active.data  # fetch after calc_normals_split, which reallocates loop data
    bvh = BVHTree.FromPolygons([v.co.copy() for v in me.vertices], [tuple(p.vertices) for p in me.polygons])

    img = [[None] * TEX for _ in range(TEX)]
    for lt in me.loop_triangles:
        loops = lt.loops
        verts = lt.vertices
        uvs = [Vector((uv[l].uv.x * TEX, (1 - uv[l].uv.y) * TEX)) for l in loops]
        cos = [me.vertices[v].co for v in verts]
        nos = [Vector(me.loops[l].normal) for l in loops]
        ws = [weights[v] for v in verts]
        minx = max(0, int(math.floor(min(u.x for u in uvs))) - 1)
        maxx = min(TEX - 1, int(math.ceil(max(u.x for u in uvs))) + 1)
        miny = max(0, int(math.floor(min(u.y for u in uvs))) - 1)
        maxy = min(TEX - 1, int(math.ceil(max(u.y for u in uvs))) + 1)
        a, b, c = uvs
        den = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y)
        if abs(den) < 1e-12:
            continue
        for py in range(miny, maxy + 1):
            for px in range(minx, maxx + 1):
                x, y = px + 0.5, py + 0.5
                l0 = ((b.y - c.y) * (x - c.x) + (c.x - b.x) * (y - c.y)) / den
                l1 = ((c.y - a.y) * (x - c.x) + (a.x - c.x) * (y - c.y)) / den
                l2 = 1 - l0 - l1
                eps = -0.02
                if l0 < eps or l1 < eps or l2 < eps:
                    continue
                if img[py][px] is not None and min(l0, l1, l2) < 0:
                    continue
                co = cos[0] * l0 + cos[1] * l1 + cos[2] * l2
                no = (nos[0] * l0 + nos[1] * l1 + nos[2] * l2).normalized()
                w = {}
                for k, wt in zip((0, 1, 2), (l0, l1, l2)):
                    for name, x2 in ws[k].items():
                        w[name] = w.get(name, 0) + x2 * wt
                t = Texel(M(co), M(no), dominant(w), w, px, py)
                col = spec["paint"](t) * ambient_occlusion(bvh, co, no)
                img[py][px] = col

    # Bleed colours into the empty texels so nearest sampling never picks the background.
    for _ in range(6):
        grow = []
        for y in range(TEX):
            for x in range(TEX):
                if img[y][x] is not None:
                    continue
                near = [img[y2][x2] for x2, y2 in ((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1))
                        if 0 <= x2 < TEX and 0 <= y2 < TEX and img[y2][x2] is not None]
                if near:
                    grow.append((x, y, sum(near, Vector((0, 0, 0))) / len(near)))
        for x, y, c in grow:
            img[y][x] = c
    out = Image.new("RGB", (TEX, TEX))
    out.putdata([tuple(max(0, min(255, int(round(ch)))) for ch in (img[y][x] or Vector((0, 0, 0))))
                 for y in range(TEX) for x in range(TEX)])
    out.save(path)


AO_DIRS = []


def ambient_occlusion(bvh, co, no):
    """Baked ambient occlusion: share of short rays that hit the body."""
    if not AO_DIRS:
        n = 24
        for i in range(n):
            z = 1 - (i + 0.5) / n
            r = math.sqrt(max(0.0, 1 - z * z))
            a = i * 2.399963
            AO_DIRS.append(Vector((r * math.cos(a), r * math.sin(a), z)))
    # Build a basis around the normal.
    up = Vector((0, 0, 1)) if abs(no.z) < 0.9 else Vector((1, 0, 0))
    tx = no.cross(up).normalized()
    ty = no.cross(tx)
    origin = co + no * 0.004
    hits = 0.0
    for d in AO_DIRS:
        ray = tx * d.x + ty * d.y + no * d.z
        loc, _, _, dist = bvh.ray_cast(origin, ray, 0.16)
        if loc is not None:
            hits += 1.0 - dist / 0.16
    occ = hits / len(AO_DIRS)
    return 1.0 - min(0.55, occ * 1.1)


def material(spec, ob, png):
    mat = bpy.data.materials.new(spec["name"])
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    bsdf = nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = 1.0
    bsdf.inputs["Metallic"].default_value = 0.0
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.0
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(png)
    tex.image.pack()
    tex.interpolation = "Closest"
    mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    ob.data.materials.clear()
    ob.data.materials.append(mat)


def build(spec):
    print(f"Building {spec['name']}")
    reset()
    ob = build_mesh(spec)
    rig = build_armature(spec, ob)
    weights = vertex_weights(ob)
    unwrap(spec, ob, weights)
    mark_sharp(spec, ob, weights)
    png = os.path.join(TMP_DIR, spec["name"] + ".png")
    paint_texture(spec, ob, weights, png)
    material(spec, ob, png)
    tris = sum(len(p.vertices) - 2 for p in ob.data.polygons)
    print(f"  {tris} triangles, {len(ob.data.vertices)} vertices")
    glb = os.path.join(OUT_DIR, spec["name"] + ".glb")
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.gltf(filepath=glb, export_format="GLB", use_selection=True, export_skins=True,
                              export_animations=False, export_yup=True, export_texcoords=True,
                              export_normals=True, export_colors=False, export_materials="EXPORT",
                              export_image_format="AUTO", export_def_bones=False,
                              export_all_influences=False)
    print(f"  wrote {glb}")


SPECS = {"player": player_spec, "villager": villager_spec, "critter": critter_spec, "witch": witch_spec,
         "jester": jester_spec, "vampire": vampire_spec, "official": official_spec}

if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for name in args or list(SPECS):
        build(SPECS[name]())
