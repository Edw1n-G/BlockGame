#!/usr/bin/env python3
"""Builds the 3D models of the crops and what they give, and paints their textures (see docs/block-models.md).

    python3 tools/blocks/build_crop_models.py [content folder]

Everything is real geometry without see-through texels. One unit is a block, y is up, the plant stands in the cell from
(0, 0, 0) to (1, 1, 1). What is only seen from near goes into a node named "detail" (Model.detail): far away flat cards,
which near by are hidden inside the stalks and ears, stand for them. Each model has one texture for each kind of colour, so that nothing bleeds into it far away.
"""
import json
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image

SIZE = 32
T = 1 / SIZE  # a texel, on a block as well as in a picture
CONTENT = Path(__file__).resolve().parents[2] / "EdwinCraft/Content/Core"
UP = np.array([0.0, 1.0, 0.0])


def vec(x, y, z):
    return np.array([x, y, z], float)


def around(angle):
    return vec(np.cos(angle), 0, np.sin(angle))


def unit(v):
    return v / max(np.linalg.norm(v), 1e-9)


class Model:
    """Collects quads: four corners, texture coordinates from the lower left and brightness, by material."""

    def __init__(self):
        self.parts = {}
        self.detail = False

    def quad(self, texture, corners, uvs, shades, two_sided=True):
        self.parts.setdefault((texture, two_sided, self.detail), []).append((np.array(corners, float), np.array(uvs, float), np.array(shades, float)))

    def outward(self, texture, corners, uvs, shades, middle):
        """One side of a closed shape, turned so that it is seen from outside."""
        c = np.array(corners, float)
        order = [0, 1, 2, 3] if np.dot(np.cross(c[2] - c[0], c[3] - c[1]), c.mean(0) - middle) >= 0 else [3, 2, 1, 0]
        self.quad(texture, c[order], np.array(uvs, float)[order], np.array(shades, float)[order], False)

    def strip(self, texture, points, widths, side, region, shades):
        """A blade along points. region: (u0, v0, u1, v1) of the picture, from the foot to the tip."""
        u0, v0, u1, v1 = region
        middle = (u0 + u1) / 2
        for i in range(len(points) - 1):
            low, high = i / (len(points) - 1), (i + 1) / (len(points) - 1)
            a, b = widths[i] / max(widths), widths[i + 1] / max(widths)
            half = (u1 - u0) / 2
            va, vb = v0 + (v1 - v0) * low, v0 + (v1 - v0) * high
            self.quad(texture, [points[i] - side * widths[i] / 2, points[i] + side * widths[i] / 2, points[i + 1] + side * widths[i + 1] / 2, points[i + 1] - side * widths[i + 1] / 2],
                      [(middle - half * a, va), (middle + half * a, va), (middle + half * b, vb), (middle - half * b, vb)],
                      [shades[i], shades[i], shades[i + 1], shades[i + 1]])

    def tube(self, texture, points, radii, sides, region, shades, start=0.0, cap=False):
        """A closed stalk, ear or root along points."""
        u0, v0, u1, v1 = region
        rings = []
        for i, point in enumerate(points):
            along = unit(points[min(i + 1, len(points) - 1)] - points[max(i - 1, 0)])
            across = unit(np.cross(along, vec(0.31, 0.2, 0.93) if abs(along[2]) < 0.9 else vec(1, 0, 0)))
            other = np.cross(along, across)
            rings.append([point + radii[i] * (np.cos(a) * across + np.sin(a) * other) for a in start + np.arange(sides) / sides * 2 * np.pi])
        for i in range(len(points) - 1):
            va, vb = v0 + (v1 - v0) * i / (len(points) - 1), v0 + (v1 - v0) * (i + 1) / (len(points) - 1)
            for s in range(sides):
                n = (s + 1) % sides
                ua, ub = u0 + (u1 - u0) * s / sides, u0 + (u1 - u0) * (s + 1) / sides
                self.outward(texture, [rings[i][s], rings[i][n], rings[i + 1][n], rings[i + 1][s]], [(ua, va), (ub, va), (ub, vb), (ua, vb)],
                             [shades[i], shades[i], shades[i + 1], shades[i + 1]], (points[i] + points[i + 1]) / 2)
        if cap and sides == 4:
            self.outward(texture, rings[-1], [(u0, v0), (u1, v0), (u1, v1), (u0, v1)], [shades[-1]] * 4, points[-2])

    def write(self, path):
        data, views, accessors, primitives, materials = bytearray(), [], [], {}, []

        def add(array, kind, target):
            while len(data) % 4:
                data.append(0)
            views.append({"buffer": 0, "byteOffset": len(data), "byteLength": array.nbytes, "target": target})
            accessor = {"bufferView": len(views) - 1, "componentType": 5126 if array.dtype == np.float32 else 5123, "count": len(array), "type": kind}
            if kind == "VEC3" and not any("min" in a and a["bufferView"] == len(views) - 1 for a in accessors):
                accessor |= {"min": array.min(0).tolist(), "max": array.max(0).tolist()}
            accessors.append(accessor)
            data.extend(array.tobytes())
            return len(accessors) - 1

        for (texture, two_sided, detail), quads in self.parts.items():
            positions = np.concatenate([q[0] for q in quads]).astype(np.float32)
            uvs = np.concatenate([q[1] for q in quads]).astype(np.float32)
            uvs[:, 1] = 1 - uvs[:, 1]
            shades = np.repeat(np.concatenate([q[2] for q in quads])[:, None], 3, 1).astype(np.float32)
            indices = np.concatenate([np.array([0, 1, 2, 0, 2, 3]) + 4 * i for i in range(len(quads))]).astype(np.uint16)
            materials.append({"name": texture, "doubleSided": two_sided, "pbrMetallicRoughness": {"metallicFactor": 0, "roughnessFactor": 1}})
            primitives.setdefault(detail, []).append({"attributes": {"POSITION": add(positions, "VEC3", 34962), "TEXCOORD_0": add(uvs, "VEC2", 34962), "COLOR_0": add(shades, "VEC3", 34962)},
                               "indices": add(indices, "SCALAR", 34963), "material": len(materials) - 1})
        while len(data) % 4:
            data.append(0)
        text = json.dumps({"asset": {"version": "2.0", "generator": "build_crop_models.py"}, "scene": 0, "scenes": [{"nodes": list(range(len(primitives)))}],
                           "nodes": [{"mesh": i, "name": "detail" if detail else "body"} for i, detail in enumerate(primitives)],
                           "meshes": [{"primitives": p} for p in primitives.values()], "materials": materials,
                           "accessors": accessors, "bufferViews": views, "buffers": [{"byteLength": len(data)}]}, separators=(",", ":")).encode()
        text += b" " * (-len(text) % 4)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(struct.pack("<III", 0x46546C67, 2, 28 + len(text) + len(data)) + struct.pack("<II", len(text), 0x4E4F534A) + text
                         + struct.pack("<II", len(data), 0x004E4942) + bytes(data))
        print(f"{path.name}: {sum(map(len, self.parts.values()))} quads, {sum(len(q) for key, q in self.parts.items() if not key[2])} of them far away")


# ---- Textures: columns of different parts, each running from the foot (bottom) to the tip.
STALK, LEAF, EAR, GRAIN = (0, 0, 4 * T, 1), (4 * T, 0, 12 * T, 1), (12 * T, 0, 24 * T, 1), (24 * T, 0, 1, 1)


def grass_like(rng, foot, tip, ear_dark, ear_light):
    """Stalk, leaf, ear and single grain of wheat."""
    img = np.zeros((SIZE, SIZE, 3))
    foot, tip, ear_dark, ear_light = (np.array(c, float) for c in (foot, tip, ear_dark, ear_light))
    for y in range(SIZE):
        t = 1 - y / (SIZE - 1)
        base = foot + (tip - foot) * t
        for x in range(4):
            img[y, x] = base * (0.82, 1.08, 1.0, 0.78)[x] * (0.72 if y % 11 == 5 else 1)  # knots
        for x in range(8):
            img[y, 4 + x] = base * (0.80, 0.92, 1.04, 1.26, 0.86, 1.06, 0.95, 0.80)[x]  # a light midrib
        for x in range(12):  # kernels in a braid, with dark gaps between them
            row, column = (y + (2 if x % 6 >= 3 else 0)) % 4, x % 3
            img[y, 12 + x] = ear_dark if row == 3 else ear_light * (0.92, 1.12, 0.84)[column] * (1.08, 1.0, 0.88, 1)[row]
        for x in range(8):
            img[y, 24 + x] = ear_dark if x == 4 else ear_light * (0.86 + 0.05 * min(x, 7 - x))
    return img * rng.uniform(0.93, 1.07, (SIZE, SIZE, 1))


def leafy(rng, dark, light, rib):
    """The left half: a leaf with veins, folded along the middle of the picture. The right half: stems."""
    img = np.zeros((SIZE, SIZE, 3))
    dark, light, rib = (np.array(c, float) for c in (dark, light, rib))
    for y in range(SIZE):
        t = 1 - y / (SIZE - 1)
        for x in range(24):
            off = abs(x - 11.5)
            colour = dark + (light - dark) * (0.35 + 0.45 * t + 0.02 * off)
            if (y + int(off)) % 6 == 0:
                colour = colour * 1.16
            elif (y + int(off)) % 6 == 1:
                colour = colour * 0.88
            img[y, x] = rib if off < 1 else colour
        for x in range(8):
            img[y, 24 + x] = (dark * 0.55 + rib * 0.45) * (0.8, 0.92, 1.05, 1.15, 1.1, 1.0, 0.9, 0.78)[x]
    return img * rng.uniform(0.92, 1.08, (SIZE, SIZE, 1))


BLADE, STEM = (0, 0, 24 * T, 1), (24 * T, 0, 1, 1)


def root(rng):
    """The skin of a carrot, from the tip (bottom) to the crown."""
    img = np.zeros((SIZE, SIZE, 3))
    for y in range(SIZE):
        img[y] = np.array((226, 112, 30), float) * (1.0 - 0.10 * y / SIZE)
    for _ in range(26):  # rings that go part of the way around
        y, x, length = rng.integers(SIZE), rng.integers(SIZE), rng.integers(3, 9)
        for i in range(length):
            img[y, (x + i) % SIZE] *= 0.78
            img[(y - 1) % SIZE, (x + i) % SIZE] *= 1.08
    return img * rng.uniform(0.95, 1.05, (SIZE, SIZE, 1))


def blossom(rng):
    """Left half: petals, white and violet at the edge. Right half: the yellow middle."""
    img = np.zeros((SIZE, SIZE, 3))
    for y in range(SIZE):
        for x in range(16):
            edge = max(abs(x - 7.5), abs(y % 16 - 7.5)) / 7.5
            img[y, x] = np.array((244, 240, 250), float) * (1 - edge ** 2) + np.array((186, 158, 214), float) * edge ** 2
    img[:, 16:] = (236, 186, 52)
    return img * rng.uniform(0.96, 1.04, (SIZE, SIZE, 1))


def skin(rng):
    img = np.ones((SIZE, SIZE, 3)) * np.array((184, 144, 88), float)
    for _ in range(6):
        y, x = rng.integers(SIZE), rng.integers(SIZE)
        yy, xx = np.mgrid[:SIZE, :SIZE]
        dy, dx = (yy - y + 16) % SIZE - 16, (xx - x + 16) % SIZE - 16
        img[dy ** 2 + dx ** 2 < 30] *= rng.choice([0.93, 1.06])
    for _ in range(16):  # eyes
        y, x = rng.integers(SIZE), rng.integers(SIZE)
        img[y, x] *= 0.6
        img[y, (x + 1) % SIZE] *= 0.72
        img[(y - 1) % SIZE, x] *= 1.12
    return img * rng.uniform(0.95, 1.05, (SIZE, SIZE, 1))


# ---- Plants
def places(rng, columns, rows, jitter):
    """Spread over the cell so that the plants of neighbouring cells keep the same distance."""
    for i in range(columns):
        for j in range(rows):
            shift = 0.25 / columns if j % 2 else -0.25 / columns
            yield vec((i + 0.5) / columns + shift + rng.uniform(-jitter, jitter), 0, (j + 0.5) / rows + rng.uniform(-jitter, jitter))


def curve(foot, heading, length, rise, droop, steps):
    """Points of a leaf that first rises and then hangs over."""
    points = [foot]
    for i in range(steps):
        t = (i + 0.5) / steps
        points.append(points[-1] + unit(heading * (1 - rise + droop * t) + UP * (rise - droop * t * 1.4)) * length / steps)
    return points


def shade(height, full):
    return 0.5 + 0.5 * min(max(height / full, 0), 1)


def keep_inside(points):
    return [np.clip(p, (-0.2, 0, -0.2), (1.2, 1.2, 1.2)) for p in points]


def wheat(seed, texture, plants, height, leaves, leaf_length, ear=None, nod=0.0, thick=1.9, awns=0, stalk=0.6 * T):
    rng, model = np.random.default_rng(seed), Model()
    for foot in places(rng, *plants, 0.05):
        tall, lean = height * rng.uniform(0.84, 1.0), around(rng.uniform(0, 2 * np.pi)) * rng.uniform(0.02, 0.09)
        turn = rng.uniform(0, 2 * np.pi)
        top = foot + UP * tall + lean
        if ear or height > 0.3:
            stem_end = top - UP * (ear * 0.95 if ear else 0)
            model.detail = True
            model.tube(texture, [foot, stem_end], [stalk, stalk * 0.8], 3, STALK, [shade(0, height), shade(tall, height)], turn)
            model.detail = False
            model.strip(texture, [foot, stem_end], [stalk, stalk], around(turn), STALK, [shade(0, height), shade(tall, height)])
        for i in range(leaves):
            heading = around(turn + i * 2.4 + rng.uniform(-0.4, 0.4))
            start = foot + (top - foot) * (0.12 + 0.5 * i / max(leaves, 1)) if height > 0.3 else foot
            model.detail = i > 0 if height < 0.5 else True
            points = keep_inside(curve(start, heading, leaf_length * rng.uniform(0.8, 1.1), 0.86, 0.62, 3 if height > 0.3 else 2))
            widths = ([1.3, 1.9, 1.3, 0.2] if height > 0.3 else [1.1, 1.3, 0.2])
            model.strip(texture, points, [w * T for w in widths], np.cross(heading, UP), LEAF, [shade(p[1], height) for p in points])
        if ear:
            # Thickest below the middle, a little flat, nodding when it is ripe.
            hang = unit(lean) * nod
            base = top - UP * ear
            points = [base, base + UP * ear * 0.35 + hang * 0.02, base + UP * ear * (1 - nod * 0.5) + hang * 0.09]
            model.detail = False
            for i in range(2):
                model.strip(texture, [points[0], points[1], points[2]], [w * thick * T for w in (0.5, 1.3, 0.3)], around(turn + i * np.pi / 2), EAR, [0.86, 1, 1])
            model.detail = True
            model.tube(texture, points, [0.42 * thick * T, thick * T, 0.3 * thick * T], 4, EAR, [0.86, 1, 1], turn)
            for i in range(awns):  # the long hairs on it
                heading = around(turn + 0.8 + i * 2.1)
                start = points[1] + (points[2] - points[1]) * (0.35 + 0.25 * i)
                model.strip(texture, [start, start + UP * 0.12 + heading * 0.05], [0.6 * T, 0.15 * T], np.cross(heading, UP), STALK, [1, 1.0])
    return model


def frond(model, texture, foot, heading, length, rise, leaflets, width, full, near=False):
    """A feathery leaf: a bent rib with pairs of leaflets that get smaller towards the tip."""
    points = keep_inside(curve(foot, heading, length, rise, 0.5, 3))
    side = np.cross(heading, UP)
    model.detail = True
    model.strip(texture, points, [0.9 * T, 0.8 * T, 0.6 * T, 0.2 * T], side, STEM, [shade(p[1], full) for p in points])
    for i in range(leaflets):
        model.detail = near or leaflets > 1 and i == leaflets - 1
        t = 0.38 + 0.62 * (i + 0.4) / leaflets
        at = t * 3
        k = min(int(at), 2)
        middle, along = points[k] + (points[k + 1] - points[k]) * (at - k), unit(points[k + 1] - points[k])
        reach = width * (1.15 - 0.75 * t)
        up = np.cross(side, along) * (0.25 * reach)
        for sign in (-1, 1):
            tip = middle + side * sign * reach + along * reach * 0.55 + up
            back, front = middle - along * reach * 0.12, middle + along * reach * 0.62
            u = 0.5 * 24 * T
            model.quad(texture, [back, middle + side * sign * reach * 0.62 - along * reach * 0.05 + up * 0.6, tip, front],
                       [(u, 0.1), (u + sign * u * 0.7, 0.3), (u + sign * u * 0.95, 0.9), (u, 0.8)], [shade(middle[1], full) * 0.9, shade(tip[1], full), shade(tip[1], full), shade(front[1], full)])


def carrots(seed, plants, fronds, length, leaflets, width, crown):
    rng, model = np.random.default_rng(seed), Model()
    full = length * 0.8
    for foot in places(rng, *plants, 0.04):
        turn = rng.uniform(0, 2 * np.pi)
        if crown:
            model.detail = True
            model.tube("core:carrot_root", [foot - UP * 0.01, foot + UP * crown * 0.7, foot + UP * crown], [crown, crown * 0.95, crown * 0.5], 6, (0, 0.7, 1, 1), [0.65, 0.95, 1], turn)
        for i in range(fronds):
            heading = around(turn + i * 2 * np.pi / fronds + rng.uniform(-0.3, 0.3))
            frond(model, "core:carrot_leaf", foot + UP * crown * 0.8 + heading * crown * 0.25, heading, length * rng.uniform(0.82, 1.08), rng.uniform(0.78, 0.95), leaflets, width, full, near=i % 3 == 2)
    return model


def leaf(model, texture, foot, heading, tilt, length, width, full, near=False):
    """A broad leaf folded along its rib, four corners on each side."""
    along = unit(heading * np.cos(tilt) + UP * np.sin(tilt))
    side = np.cross(heading, UP)
    up = np.cross(side, along)
    middle, tip = foot + along * length * 0.55 + up * length * 0.05, foot + along * length - UP * length * 0.12
    for sign in (-1, 1):
        low, high = foot + along * length * 0.28 + side * sign * width / 2 + up * width * 0.22, foot + along * length * 0.7 + side * sign * width * 0.40 + up * width * 0.16
        u = 12 * T
        model.detail = near
        model.quad(texture, [foot, low, high, middle], [(u, 0), (u + sign * u * 0.97, 0.28), (u + sign * u * 0.8, 0.7), (u, 0.55)], [shade(p[1], full) for p in (foot, low, high, middle)])
        model.detail = True
        model.quad(texture, [middle, high, tip, tip], [(u, 0.55), (u + sign * u * 0.8, 0.7), (u, 1), (u, 1)], [shade(p[1], full) for p in (middle, high, tip, tip)])


def potatoes(seed, bushes, height, stems, tiers, size, flowers=0, tubers=0):
    rng, model = np.random.default_rng(seed), Model()
    texture = "core:potato_leaf"
    for foot in places(rng, *bushes, 0.03):
        turn = rng.uniform(0, 2 * np.pi)
        for s in range(stems):
            heading = around(turn + s * 2 * np.pi / stems + rng.uniform(-0.25, 0.25))
            top = foot + UP * height * rng.uniform(0.75, 0.95) + heading * height * 0.42
            model.detail = True
            model.tube(texture, [foot, top], [0.7 * T, 0.5 * T], 3, STEM, [0.5, 0.95])
            for k in range(tiers):
                t = (k + 1) / tiers
                at = foot + (top - foot) * t
                for side in ((-1, 1) if k < tiers - 1 else (-1, 0, 1)):
                    way = unit(heading + np.cross(heading, UP) * side * 1.3)
                    leaf(model, texture, at, way, rng.uniform(0.05, 0.45) + 0.25 * t, size * rng.uniform(0.8, 1.1), size * 0.62, height, near=tiers > 1 and (k + s) % 2 == 1 and side != 0)
            if s < flowers:
                model.detail = True
                neck = top + UP * height * 0.22
                model.strip(texture, [top, neck], [0.7 * T, 0.6 * T], np.cross(heading, UP), STEM, [0.9, 1])
                model.detail = False
                for i in range(5):
                    a, b = around(i * 2 * np.pi / 5), around((i + 1) * 2 * np.pi / 5)
                    out = around((i + 0.5) * 2 * np.pi / 5)
                    model.quad("core:potato_blossom", [neck, neck + a * 0.022 + UP * 0.012, neck + out * 0.062 + UP * 0.016, neck + b * 0.022 + UP * 0.012],
                               [(0.25, 0.25), (0.08, 0.3), (0.02, 0.02), (0.3, 0.08)], [0.95, 1, 1, 1])
                model.tube("core:potato_blossom", [neck, neck + UP * 0.035], [0.014, 0.006], 3, (0.55, 0, 0.95, 0.4), [1, 1])
        for i in range(tubers):  # Ripe ones push out of the earth.
            model.detail = True
            at = foot + around(turn + 1 + i * 2.6) * rng.uniform(0.17, 0.23)
            lump(model, at, vec(0.075, 0.055, 0.06) * rng.uniform(0.85, 1.1), rng, 5, (0.0, 0.75, 1.0))
    return model


def lump(model, middle, size, rng, sides, heights):
    """A potato: rings around an uneven ball. heights: from -1 (lowest) to 1."""
    rings = []
    turn = rng.uniform(0, 1)
    for h in heights:
        reach = np.sqrt(max(1 - h * h, 0.0))
        rings.append([middle + size * (around(turn + s / sides * 2 * np.pi) * reach * rng.uniform(0.92, 1.06) + UP * h) for s in range(sides)])
    for i in range(len(rings) - 1):
        for s in range(sides):
            n = (s + 1) % sides
            a, b, va, vb = s / sides, (s + 1) / sides, i / (len(rings) - 1), (i + 1) / (len(rings) - 1)
            light = [0.62 + 0.38 * (heights[k] + 1) / 2 for k in (i, i, i + 1, i + 1)]
            model.outward("core:potato_skin", [rings[i][s], rings[i][n], rings[i + 1][n], rings[i + 1][s]], [(a, va), (b, va), (b, vb), (a, vb)], light, middle)


# ---- What is carried
def sheaf():
    rng, model = np.random.default_rng(5), Model()
    texture, tie = "core:wheat_straw", vec(0.5, 0.36, 0.5)
    for i in range(13):
        ring = 0 if i == 0 else 1 if i < 6 else 2
        out = around(i * 2.4) * ring
        foot, top = tie + out * 0.075 - UP * 0.36, tie + out * 0.12 + UP * rng.uniform(0.40, 0.48) - UP * 0.05 * ring
        model.tube(texture, [foot, tie + out * 0.032, top], [0.7 * T] * 3, 3, STALK, [0.8, 0.75, 1])
        along = unit(top - tie)
        model.tube(texture, [top - along * 0.05, top + along * 0.05, top + along * 0.17], [0.9 * T, 2 * T, 0.5 * T], 4, EAR, [0.9, 1, 1], i, cap=True)
    model.tube(texture, [tie - UP * 0.035, tie + UP * 0.035], [0.105, 0.105], 8, (24 * T, 0.1, 1, 0.3), [0.8, 0.95])
    return model


def carrot():
    model = Model()
    way = unit(vec(1, 0, -0.35))
    crown, tip = vec(0.5, 0.085, 0.5) + way * 0.16, vec(0.5, 0.02, 0.5) - way * 0.36
    points = [tip + (crown - tip) * t for t in (0, 0.3, 0.65, 0.93, 1)]
    model.tube("core:carrot_root", points, [0.006, 0.04, 0.066, 0.08, 0.05], 7, (0, 0, 1, 1), [0.9, 1, 1, 1, 0.8])
    model.tube("core:carrot_root", [crown - way * 0.002, crown + way * 0.004], [0.05, 0.001], 7, (0, 0.8, 1, 1), [0.7, 0.6])
    for i, turn in enumerate((-0.5, -0.15, 0.2, 0.55)):
        heading = unit(way + np.cross(way, UP) * turn)
        frond(model, "core:carrot_leaf", crown + heading * 0.0, heading, 0.27, 0.35 + 0.12 * (i % 2), 3, 0.075, 0.1)
    return model


def potato():
    model = Model()
    lump(model, vec(0.5, 0.115, 0.5), vec(0.19, 0.115, 0.14), np.random.default_rng(4), 8, (-1.0, -0.72, -0.1, 0.55, 0.9, 1.0))
    return model


def seeds():
    rng, model = np.random.default_rng(8), Model()
    for i in range(15):
        out = 0.05 * np.sqrt(i)
        at, along = vec(0.5, 0.022 + max(0.0, 0.055 - out * 0.35), 0.5) + around(i * 2.4) * out, around(rng.uniform(0, 6.3))
        model.tube("core:wheat_straw", [at - along * 0.045, at, at + along * 0.045 + UP * 0.006], [0.004, 0.02, 0.004], 4, GRAIN, [0.8, 1, 1], 0.6)
    return model


def main():
    content = Path(sys.argv[1]) if len(sys.argv) > 1 else CONTENT
    pictures = {
        "wheat_blade": grass_like(np.random.default_rng(1), (66, 108, 40), (138, 186, 72), (92, 122, 48), (166, 196, 92)),
        "wheat_straw": grass_like(np.random.default_rng(2), (164, 128, 58), (218, 180, 90), (150, 102, 38), (236, 192, 92)),
        "carrot_leaf": leafy(np.random.default_rng(3), (42, 96, 34), (104, 168, 62), (128, 176, 84)),
        "carrot_root": root(np.random.default_rng(4)),
        "potato_leaf": leafy(np.random.default_rng(5), (38, 84, 38), (92, 146, 62), (134, 170, 92)),
        "potato_blossom": blossom(np.random.default_rng(6)),
        "potato_skin": skin(np.random.default_rng(7)),
    }
    for name, img in pictures.items():
        Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).convert("RGBA").save(content / "Textures" / f"{name}.png", optimize=True)
    green, straw = "core:wheat_blade", "core:wheat_straw"
    models = {
        "wheat_sprouts": wheat(11, green, (4, 4), 0.17, 2, 0.19),
        "wheat_young": wheat(12, green, (3, 3), 0.46, 4, 0.32),
        "wheat_green": wheat(13, green, (3, 3), 0.86, 3, 0.36, ear=0.21, thick=1.15, awns=1),
        "wheat_ripe": wheat(14, straw, (3, 3), 0.97, 2, 0.32, ear=0.25, nod=0.6, thick=1.6, awns=2),
        "carrot_sprouts": carrots(21, (3, 3), 3, 0.15, 1, 0.045, 0),
        "carrot_young": carrots(22, (2, 2), 5, 0.32, 2, 0.085, 0.03),
        "carrot_ripe": carrots(23, (2, 2), 6, 0.52, 3, 0.115, 0.062),
        "potato_sprouts": potatoes(31, (2, 2), 0.13, 2, 1, 0.11),
        "potato_young": potatoes(32, (2, 2), 0.32, 3, 1, 0.19),
        "potato_ripe": potatoes(33, (2, 1), 0.50, 4, 2, 0.23, flowers=2, tubers=2),
        "wheat": sheaf(),
        "carrot": carrot(),
        "potato": potato(),
        "wheat_seeds": seeds(),
    }
    for name, model in models.items():
        model.write(content / "Models" / f"{name}.glb")


if __name__ == "__main__":
    main()
