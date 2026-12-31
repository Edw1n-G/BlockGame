#!/usr/bin/env python3
"""Builds the 3D models of the lantern and the torch and paints what shines on them (see docs/block-models.md).

    python3 tools/blocks/build_light_models.py [content folder]

A sixteenth of a block is the unit here, y is up and (8, 0, 8) the middle of the floor. Models for a wall have it at z = 0. The iron, wood and cloth come from
make_materials.py (lantern_iron, torch_wood, torch_cloth).
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image

from build_crop_models import CONTENT, SIZE, Model, vec

IRON, GLASS, WOOD, CLOTH, FLAME, EMBER = ("core:" + name for name in ("lantern_iron", "lantern_light", "torch_wood", "torch_cloth", "torch_flame", "torch_ember"))
WHOLE = (0, 0, 1, 1)


def rings(model, texture, levels, region=None, start=(0, 0), cap=None, floor=None):
    """A square tower: levels are (middle, half width, brightness) from below. Its picture is as large as the shape itself, unless a region is given."""
    corners = [[m + vec(x, 0, z) * half for x, z in ((-1, 1), (1, 1), (1, -1), (-1, -1))] for m, half, _ in levels]
    v = start[1]
    for i in range(len(levels) - 1):
        (low, a, dark), (high, b, light) = levels[i], levels[i + 1]
        tall = max(np.linalg.norm(high - low), abs(a - b)) / 16
        for s in range(4):
            n, u = (s + 1) % 4, start[0]
            wide = max(a, b) / 8
            box = region or (u, v, u + wide, v + tall)
            middle, inset = (box[0] + box[2]) / 2, (box[2] - box[0]) / 2
            la, lb = inset * a / max(a, b), inset * b / max(a, b)
            face(model, texture, [corners[i][s], corners[i][n], corners[i + 1][n], corners[i + 1][s]],
                 [(middle - la, box[1]), (middle + la, box[1]), (middle + lb, box[3]), (middle - lb, box[3])], [dark, dark, light, light], (low + high) / 2)
        v += tall
    for at, ring in ((floor, 0), (cap, -1)):
        if at is not None:
            middle, half, _ = levels[ring]
            wide = half / 8
            u, w = start
            face(model, texture, corners[ring], [(u, w), (u + wide, w), (u + wide, w + wide), (u, w + wide)], [at] * 4, middle + vec(0, 1 if ring == 0 else -1, 0))


def face(model, texture, corners, uvs, shades, inside):
    model.outward(texture, [c / 16 for c in corners], np.clip(uvs, 0, 1), shades, inside / 16)


def box(model, texture, low, high, start=(0, 0), shade=1.0, skip=()):
    """An upright box; skip names sides nobody sees: x-, x+, y-, y+, z-, z+."""
    low, high = np.array(low, float), np.array(high, float)
    middle = (low + high) / 2
    for axis, name in enumerate("xyz"):
        a, b = [i for i in range(3) if i != axis]
        if axis == 0:
            a, b = 2, 1
        for end, sign in ((low, "-"), (high, "+")):
            if name + sign in skip:
                continue
            points = []
            for p, q in ((0, 0), (1, 0), (1, 1), (0, 1)):
                corner = end.copy()
                corner[a], corner[b] = (low, high)[p][a], (low, high)[q][b]
                points.append(corner)
            wide, tall = (high - low)[a] / 16, (high - low)[b] / 16
            u, v = start
            face(model, texture, points, [(u, v), (u + wide, v), (u + wide, v + tall), (u, v + tall)], [shade * (0.8 if name + sign == "y-" else 1)] * 4, middle)


def rod(model, points, radius, sides=4, shade=1.0, texture=IRON, start=0.0):
    model.tube(texture, [p / 16 for p in points], [radius / 16] * len(points), sides, (0.1, 0.1, 0.1 + 3 * radius / 16, 0.6), [shade] * len(points), start)


def lantern(model, middle, size=1.0):
    """A lantern on four posts with a pointed roof; middle is that of its floor. Returns the top of its handle."""
    def at(y):
        return middle + vec(0, y * size, 0)
    s = size
    rings(model, IRON, [(at(0), 3.6 * s, 0.7), (at(1), 3.6 * s, 0.9), (at(1.5), 3.0 * s, 1.0)], start=(0.05, 0.05), cap=1.0, floor=0.6)
    rings(model, GLASS, [(at(1.4), 2.35 * s, 1), (at(8.1), 2.35 * s, 1)], region=WHOLE)
    for x in (-1, 1):
        for z in (-1, 1):
            foot = middle + vec(x, 0, z) * 2.65 * s
            box(model, IRON, foot + vec(-0.5, 1.4, -0.5) * s, foot + vec(0.5, 8.1, 0.5) * s, start=(0.3, 0.1), skip=("y-", "y+"))
    rings(model, IRON, [(at(8), 3.9 * s, 0.75), (at(8.8), 3.9 * s, 0.95), (at(10.9), 1.4 * s, 1.0), (at(11.7), 1.4 * s, 1.0)], start=(0.1, 0.35), cap=1.0, floor=0.55)
    model.detail = True
    for side in range(4):  # A bar across each pane.
        turn = side * np.pi / 2
        out, along = vec(np.cos(turn), 0, np.sin(turn)), vec(-np.sin(turn), 0, np.cos(turn))
        a, b = at(5) + out * 2.6 * s - along * 2.2 * s, at(5) + out * 2.6 * s + along * 2.2 * s
        rod(model, [a, b], 0.35 * s, start=np.pi / 4)
    angles = np.linspace(0, np.pi, 6)
    rod(model, [at(11.5) + vec(np.cos(a) * 1.5, np.sin(a) * 1.9, 0) * s for a in angles], 0.32 * s)
    model.detail = False
    return at(13.4)


def chain(model, low, high):
    """Links that stand crosswise in each other."""
    count = max(1, round((high[1] - low[1]) / 1.3))
    tall = (high[1] - low[1]) / count
    for i in range(count):
        side = vec(0.45, 0, 0) if i % 2 else vec(0, 0, 0.45)
        foot = low + vec(0, tall * i - 0.2, 0)
        for sign in (-1, 1):
            rod(model, [foot + side * sign, foot + side * sign + vec(0, tall + 0.4, 0)], 0.25)


def standing_lantern():
    model = Model()
    lantern(model, vec(8, 0, 8))
    return model


def hanging_lantern():
    model = Model()
    top = lantern(model, vec(8, 0, 8))
    chain(model, top - vec(0, 0.3, 0), vec(8, 15.6, 8))
    box(model, IRON, (6.5, 15.4, 6.5), (9.5, 16, 9.5), start=(0.5, 0.5), skip=("y+",))
    return model


def wall_lantern():
    model = Model()
    top = lantern(model, vec(8, 1.2, 7), 0.8)
    box(model, IRON, (6.4, 7, 0), (9.6, 15, 0.8), start=(0.5, 0.2), skip=("z-",))
    rod(model, [vec(8, 13.4, 0.5), vec(8, 13.4, 8)], 0.6, start=np.pi / 4)
    model.tube(IRON, [p / 16 for p in (vec(8, 13.4, 8), vec(8, 13.4, 8.6))], [0.6 / 16, 0.05 / 16], 4, (0.1, 0.1, 0.2, 0.2), [1, 1], np.pi / 4)
    rod(model, [vec(8, 8.6, 0.6), vec(8, 10.6, 1.5), vec(8, 13.1, 4.4)], 0.4, start=np.pi / 4)
    rod(model, [top - vec(0, 0.2, 0), vec(8, 13.4, 7)], 0.3)
    return model


def flame(model, foot):
    """A pointed flame with smaller tongues around it, on a head whose middle is foot."""
    def at(x, y, z):
        return (foot + vec(x, y, z)) / 16
    model.tube(FLAME, [at(0, -0.3, 0), at(0.1, 1.2, 0), at(0, 2.7, 0.1), at(0, 3.4, 0)], [1.15 / 16, 1.6 / 16, 1.15 / 16, 0.5 / 16], 6, (0, 0, 1, 0.6), [1, 1, 1, 1])
    model.tube(EMBER, [at(0, 2.2, 0.05), at(-0.25, 4.0, 0), at(0.1, 5.3, -0.1)], [1.35 / 16, 0.68 / 16, 0.05 / 16], 6, (0, 0, 1, 0.5), [1, 1, 1])
    model.detail = True
    for turn, tall in ((0.6, 3.1), (2.7, 2.6), (4.6, 3.5)):
        out = vec(np.cos(turn), 0, np.sin(turn))
        points = [foot + out * 1.0, foot + out * 1.75 + vec(0, tall * 0.45, 0), foot + out * 1.45 + vec(0, tall, 0)]
        model.tube(EMBER, [p / 16 for p in points], [0.5 / 16, 0.6 / 16, 0.04 / 16], 4, (0, 0, 0.5, 0.4), [1, 1, 1])
    model.detail = False


def torch(foot, along):
    """A stick from foot, with a burning head at its end."""
    model = Model()
    along = along / np.linalg.norm(along)
    head = foot + along * 8
    model.tube(WOOD, [p / 16 for p in (foot, head)], [0.95 / 16, 1.25 / 16], 5, (0, 0, 0.45, 0.5), [0.75, 1.0], 0.4)
    model.tube(CLOTH, [p / 16 for p in (foot + along * 7.2, foot + along * 7.9, foot + along * 9.6, foot + along * 10.1)], [1.3 / 16, 1.75 / 16, 1.7 / 16, 1.2 / 16], 6, (0, 0, 0.65, 0.25), [0.7, 0.95, 1.0, 0.8])
    flame(model, foot + along * 10)
    return model


def wall_torch():
    model = torch(vec(8, 1.6, 1.4), vec(0, 1, 0.42))
    # An iron holder: a plate on the wall and a cup around the stick.
    box(model, IRON, (6.8, 2.6, 0), (9.2, 7.4, 0.6), start=(0.5, 0.2), skip=("z-",))
    rod(model, [vec(8, 5.4, 0.4), vec(8, 5.4, 2.4)], 0.5, start=np.pi / 4)
    along = vec(0, 1, 0.42) / np.linalg.norm(vec(0, 1, 0.42))
    foot = vec(8, 1.6, 1.4)
    model.tube(IRON, [p / 16 for p in (foot + along * 3.4, foot + along * 4.8)], [1.5 / 16, 1.6 / 16], 6, (0.1, 0.1, 0.7, 0.2), [0.85, 1.0], 0.4)
    return model


# ---- What shines. The flames move up all the time, so their pictures repeat from top to bottom and have no light end.
def fire(rng, dark, light):
    y, x = np.mgrid[:SIZE, :SIZE] / SIZE * 2 * np.pi
    waves = sum(np.sin(a * x + b * y + rng.uniform(0, 6.3)) / (0.6 + 0.25 * b) for a, b in ((1, 1), (2, 1), (3, 2), (-2, 3), (4, 1), (-5, 2)))
    share = np.round(np.clip((waves - waves.min()) / np.ptp(waves), 0, 1) * 5)[..., None] / 5
    return np.array(dark, float) * (1 - share) + np.array(light, float) * share


def pane(rng):
    """Old glass with the flame behind it: brightest around the wick, golden towards the edges."""
    y, x = np.mgrid[:SIZE, :SIZE]
    off, up = (x - 15.5) / 16, (SIZE - 1 - y) / SIZE
    away = np.sqrt((off * 1.25) ** 2 + ((up - 0.42) * 1.05) ** 2)
    share = np.clip(1 - away * 1.25, 0, 1)[..., None] ** 0.8
    img = np.array((214, 128, 40), float) * (1 - share) + np.array((255, 226, 148), float) * share
    wide = 0.26 * np.clip(np.sin(np.clip((up - 0.16) / 0.52, 0, 1) ** 0.7 * np.pi), 0, 1)
    img[np.abs(off) < wide] = (255, 246, 208)
    img[(up < 0.18) & (np.abs(off) < 0.07)] = (120, 70, 34)
    return img * rng.uniform(0.96, 1.03, (SIZE, SIZE, 1))


def main():
    content = Path(sys.argv[1]) if len(sys.argv) > 1 else CONTENT
    pictures = {
        "lantern_light": pane(np.random.default_rng(1)),
        "torch_flame": fire(np.random.default_rng(2), (255, 176, 54), (255, 236, 150)),
        "torch_ember": fire(np.random.default_rng(3), (222, 84, 22), (255, 168, 56)),
    }
    for name, img in pictures.items():
        Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).convert("RGBA").save(content / "Textures" / f"{name}.png", optimize=True)
    models = {
        "lantern": standing_lantern(),
        "lantern_hanging": hanging_lantern(),
        "lantern_wall": wall_lantern(),
        "torch": torch(vec(8, 0, 8), vec(0, 1, 0)),
        "torch_wall": wall_torch(),
    }
    for name, model in models.items():
        model.write(content / "Models" / f"{name}.glb")


if __name__ == "__main__":
    main()
