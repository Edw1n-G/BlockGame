"""Shared helpers for the character builder: coordinate conversion, paint helpers (noise, colours,
texels) and the joint graphs that the character specs are made from. See build_characters.py."""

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
GIANTS_DIR = os.path.join(ROOT, "EdwinCraft", "Content", "Core", "Giants")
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


def dist_segment(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.length_squared, 1e-9)))
    return (a + ab * t - p).length


def near_segment(p, a, b, r):
    return dist_segment(p, Vector(a), Vector(b)) < r


# ---------------------------------------------------------------------------------------------
# Arm and shoulder shapes shared by several characters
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
