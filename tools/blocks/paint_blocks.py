#!/usr/bin/env python3
"""Paints the textures of the building blocks (32x32, tiling, no two neighbouring stones alike).

    python3 tools/blocks/paint_blocks.py [output folder]

For textures named in materials.json, give tools/blocks/painted as the folder and run make_materials.py afterwards.
Needs Pillow and numpy. The same seeds give the same pictures, so a changed colour changes only that block.
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image

SIZE = 32
TEXTURES = Path(__file__).resolve().parents[2] / "EdwinCraft/Content/Core/Textures"


def noise(rng, cell):
    """Tiling noise in [-1, 1] with patches of `cell` pixels, softened once."""
    n = SIZE // cell
    grid = np.kron(rng.uniform(-1, 1, (n, n)), np.ones((cell, cell)))
    return (grid + np.roll(grid, 1, 0) + np.roll(grid, 1, 1)) / 3


def surface(rng, colour, rough=0.10):
    """A flat colour with fine and coarse grain."""
    grain = rough * (0.5 * noise(rng, 1) + 0.6 * noise(rng, 4) + 0.4 * noise(rng, 8))
    return np.array(colour, float)[None, None] * (1 + grain[..., None])


def masonry(rng, colour, joint, rows, width, spread=0.10, rough=0.12, shine=0.18):
    """Courses of stones with sunken joints, lit from the top left. Every other course is shifted by half a stone."""
    img = surface(rng, colour, rough)
    joints = surface(rng, joint, 0.08)
    height = SIZE // rows
    for row in range(rows):
        shift = width // 2 if row % 2 else 0
        for col in range(SIZE // width):
            tone = 1 + rng.uniform(-spread, spread)
            for y in range(height):
                for x in range(width):
                    py, px = row * height + y, (col * width + x + shift) % SIZE
                    if y == height - 1 or x == width - 1:
                        img[py, px] = joints[py, px]
                        continue
                    edge = shine if y == 0 or x == 0 else -shine if y == height - 2 or x == width - 2 else 0
                    img[py, px] *= tone * (1 + edge)
    return img


def framed(img, width, light, dark):
    """A raised border: lit at the top and left, shaded at the bottom and right."""
    for i in range(width):
        j = SIZE - 1 - i
        img[i, i:j + 1] *= light
        img[i:j + 1, i] *= light
        img[j, i:j + 1] *= dark
        img[i:j + 1, j] *= dark
    return img


def stone_bricks(rng):
    return masonry(rng, (112, 112, 116), (52, 52, 56), 4, 16)


def polished_stone(rng):
    return framed(surface(rng, (126, 127, 131), 0.09), 2, 1.18, 0.72)


def bricks(rng):
    return masonry(rng, (146, 78, 62), (172, 162, 148), 4, 16, spread=0.16)


def snow_bricks(rng):
    return masonry(rng, (222, 230, 242), (168, 184, 208), 2, 16, spread=0.03, rough=0.05, shine=0.05)


def sandstone_side(rng):
    img = surface(rng, (214, 190, 130), 0.08)
    # Layers of the old sea floor, wavy but closed at the picture's edges.
    for y, tone in ((0, 1.10), (1, 1.10), (9, 0.86), (10, 0.93), (17, 0.88), (24, 0.84), (25, 0.92), (31, 0.72)):
        for x in range(SIZE):
            wave = 0 if y in (0, 1, 31) else round(np.sin((x / SIZE + y * 0.13) * 2 * np.pi))
            img[(y + wave) % SIZE, x] *= tone
    return img


def sandstone_top(rng):
    return framed(surface(rng, (220, 198, 140), 0.07), 2, 1.08, 0.82)


def charred_planks(rng):
    img = surface(rng, (66, 56, 52), 0.10)
    for row in range(4):
        tone = 1 + rng.uniform(-0.14, 0.14)
        img[row * 8:row * 8 + 8] *= tone
        for y in rng.choice(range(1, 6), 2, replace=False):  # grain along the plank
            start, length = rng.integers(SIZE), rng.integers(10, 24)
            img[row * 8 + y, [(start + i) % SIZE for i in range(length)]] *= 0.80
        img[row * 8] *= 1.22
        img[row * 8 + 7] = (24, 20, 20)
        img[row * 8:row * 8 + 8, (5, 21, 13, 28)[row]] = (24, 20, 20)
    return img


def plaster(rng):
    img = surface(rng, (228, 220, 202), 0.045)
    for _ in range(7):  # strokes of the trowel
        y, x, length = rng.integers(SIZE), rng.integers(SIZE), rng.integers(6, 14)
        for i in range(length):
            img[(y + i // 4) % SIZE, (x + i) % SIZE] *= 0.94
            img[(y + i // 4 + 1) % SIZE, (x + i) % SIZE] *= 1.03
    return img


def roof_tiles(rng):
    img = surface(rng, (172, 82, 52), 0.10)
    joint = np.array((70, 32, 24), float)
    for row in range(4):
        shift = 4 if row % 2 else 0
        for col in range(4):
            tone = 1 + rng.uniform(-0.14, 0.14)
            for y in range(8):
                for x in range(8):
                    py, px = row * 8 + y, (col * 8 + x + shift) % SIZE
                    # Round lower ends; what they leave open is the dark gap above the next course.
                    gap = x == 7 or (y == 7 and not 2 <= x <= 4) or (y == 6 and x in (0, 6))
                    bulge = 1.16 - 0.10 * abs(x - 2)
                    img[py, px] = joint if gap else img[py, px] * tone * bulge * (0.74 + 0.05 * y)
    return img


def thatch(rng):
    img = surface(rng, (186, 156, 82), 0.08)
    for x in range(SIZE):
        for part in range(2):  # stalks of two overlapping layers
            top = part * 16
            tone = 1 + rng.uniform(-0.24, 0.20)
            end = 16 - rng.integers(0, 4)
            img[top:top + end, x] *= tone * np.linspace(0.86, 1.10, end)[:, None]
            img[top + end:top + 16, x] *= 0.48
    return img


def iron_lamp(rng):
    img = surface(rng, (255, 226, 150), 0.04)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    img *= (1.06 - 0.30 * np.clip(np.hypot(x, y) / 18, 0, 1))[..., None]
    iron = surface(rng, (92, 94, 100), 0.10)
    bars = np.zeros((SIZE, SIZE), bool)
    bars[:3] = bars[-3:] = bars[:, :3] = bars[:, -3:] = True
    bars[15:17] = bars[:, 15:17] = True
    img[bars] = iron[bars]
    img[2, 3:-3] *= 1.3
    img[-1] *= 0.7
    img[:, -1] *= 0.7
    return img


def iron_grate(rng):
    iron = surface(rng, (146, 148, 154), 0.10)
    img = np.zeros((SIZE, SIZE, 4))
    for start in (10, 20):
        for i, tone in ((0, 1.18), (1, 0.80)):
            for px in (np.s_[start + i, :], np.s_[:, start + i]):
                img[px][..., :3] = iron[px] * tone
                img[px][..., 3] = 255
    for i, tone in ((0, 1.2), (1, 0.9), (30, 1.05), (31, 0.7)):
        for px in (np.s_[i, :], np.s_[:, i]):
            img[px][..., :3] = iron[px] * tone
            img[px][..., 3] = 255
    return img


def path(rng):
    img = surface(rng, (150, 126, 98), 0.12)
    for _ in range(16):  # pebbles trodden into the earth
        y, x, size = rng.integers(SIZE), rng.integers(SIZE), rng.integers(2, 5)
        stone = np.array((146, 142, 134), float) * rng.uniform(0.86, 1.12)
        for dy in range(size):
            for dx in range(size + 1):
                if (dy in (0, size - 1)) and (dx in (0, size)) and size > 2:
                    continue
                light = 1.14 if dy == 0 else 0.74 if dy == size - 1 else 1
                img[(y + dy) % SIZE, (x + dx) % SIZE] = stone * light
    return img


def cobblestone(rng):
    """Round stones set close together, no two alike, with dark joints."""
    points = [((row + 0.5) * 8 + rng.uniform(-1.4, 1.4), (col + 0.5 + 0.5 * (row % 2)) * 8 + rng.uniform(-1.4, 1.4)) for row in range(4) for col in range(4)]
    tones = [rng.uniform(0.82, 1.14) for _ in points]
    img = surface(rng, (128, 126, 124), 0.10)
    for y in range(SIZE):
        for x in range(SIZE):
            off = [((y - py + 16) % SIZE - 16, (x - px + 16) % SIZE - 16) for py, px in points]
            far = [np.hypot(*o) for o in off]
            first, second = np.argsort(far)[:2]
            if far[second] - far[first] < 1.3:
                img[y, x] = np.array((62, 60, 60), float) * rng.uniform(0.9, 1.1)
            else:
                img[y, x] *= tones[first] * (1.04 - 0.035 * (off[first][0] + off[first][1]))
    return img


def awning(rng):
    img = surface(rng, (226, 214, 190), 0.05)
    red = surface(rng, (176, 52, 44), 0.07)
    for x in range(SIZE):
        if x // 8 % 2:
            img[:, x] = red[:, x]
        if x % 8 == 7:
            img[:, x] *= 0.86
    return img


def whole_door(rng):
    """Both halves above each other, 32x64: upright planks between two rails, a small window and a handle."""
    img = np.vstack([surface(rng, (134, 96, 58), 0.10), surface(rng, (134, 96, 58), 0.10)])
    for col in range(4):
        img[:, col * 8:col * 8 + 8] *= 1 + rng.uniform(-0.10, 0.10)
        img[:, col * 8] *= 1.14
        img[:, col * 8 + 7] *= 0.62
    for y in (5, 33, 54):
        rail = np.vstack([surface(rng, (104, 72, 42), 0.08)] * 2)
        img[y:y + 6, 1:31] = rail[y:y + 6, 1:31]
        img[y, 1:31] *= 1.25
        img[y + 5, 1:31] *= 0.65
    img[14:28, 9:23] = np.array((74, 50, 30), float)
    img[15:27, 10:22] = surface(rng, (150, 184, 196), 0.06)[15:27, 10:22]
    img[20:22, 10:22] = img[15:27, 15:17] = np.array((86, 60, 36), float)
    img[41:45, 26:29] = np.array((70, 70, 76), float)
    img[41, 26:29] = np.array((150, 150, 158), float)
    img[:, (0, 31)] *= 0.72
    img[(0, 63), :] *= 0.72
    return img


def door_top(rng):
    return whole_door(np.random.default_rng(7))[:32]


def door_bottom(rng):
    return whole_door(np.random.default_rng(7))[32:]


def door(rng):
    return whole_door(np.random.default_rng(7)).reshape(32, 2, 32, 3).mean(1)


def dripstone(rng):
    img = surface(rng, (158, 132, 112), 0.12)
    for x in range(SIZE):  # runs of water, one lime layer over the other
        img[:, x] *= 1 + 0.12 * np.sin(x * 2 * np.pi / 8) + rng.uniform(-0.05, 0.05)
    for y in (3, 12, 18, 27):
        for x in range(SIZE):
            img[(y + round(1.4 * np.sin((x / SIZE + y * 0.21) * 2 * np.pi))) % SIZE, x] *= 0.87
    return img


def crystal(rng, colour):
    """Facets: bright edges between flat panes that each catch the light differently."""
    corners = rng.uniform(0, SIZE, (9, 2))
    tones = rng.uniform(0.62, 1.12, 9)
    img = np.zeros((SIZE, SIZE, 3))
    for y in range(SIZE):
        for x in range(SIZE):
            off = np.abs(corners - (y, x))
            far = np.sort(np.hypot(*np.minimum(off, SIZE - off).T))
            pane = np.argmin(np.hypot(*np.minimum(off, SIZE - off).T))
            tone = 1.3 if far[1] - far[0] < 0.6 else tones[pane] * (1.06 - 0.012 * far[0])
            img[y, x] = np.array(colour, float) * tone
    return img


def violet_crystal(rng):
    return crystal(rng, (176, 104, 232))


def teal_crystal(rng):
    return crystal(rng, (78, 206, 214))


def ice(rng):
    img = surface(rng, (164, 204, 236), 0.05)
    for _ in range(5):  # cracks
        y, x, dy, dx = rng.uniform(0, SIZE), rng.uniform(0, SIZE), rng.uniform(-1, 1), rng.choice((-1, 1))
        for _ in range(rng.integers(8, 20)):
            img[int(y) % SIZE, int(x) % SIZE] *= 1.18
            y, x = y + dy + rng.uniform(-0.5, 0.5), x + dx
    return img


def mossy_stone_bricks(rng):
    """The same bricks with moss that starts in the joints and creeps over some of them."""
    img = masonry(rng, (112, 112, 116), (52, 52, 56), 4, 16)
    green = surface(rng, (86, 122, 52), 0.16)
    patches = noise(rng, 8) + 0.6 * noise(rng, 4) + 0.3 * noise(rng, 1)
    joint = img.mean(axis=2) < 75
    grown = (patches > 0.22) | (joint & (patches > -0.25))
    return np.where(grown[..., None], green, img)


def moss(rng):
    img = surface(rng, (86, 122, 52), 0.16)
    for _ in range(90):  # little tufts
        y, x = rng.integers(SIZE), rng.integers(SIZE)
        img[y, x] *= 1.28
        img[(y + 1) % SIZE, x] *= 0.74
    return img


def mushroom_stem(rng):
    img = surface(rng, (214, 202, 178), 0.06)
    for x in range(SIZE):
        img[:, x] *= rng.uniform(0.88, 1.05)
    return img


def glowing_mushroom(rng):
    img = surface(rng, (52, 128, 156), 0.10)
    for _ in range(7):  # spots that shine
        y, x, size = rng.integers(SIZE), rng.integers(SIZE), rng.uniform(1.5, 3.4)
        for dy in range(-4, 5):
            for dx in range(-4, 5):
                if np.hypot(dy, dx) <= size:
                    img[(y + dy) % SIZE, (x + dx) % SIZE] = np.array((158, 246, 232), float) * (1.05 - 0.08 * np.hypot(dy, dx))
    return img


def litter(rng, ground, bits, count):
    """Ground strewn with small bits in several colours."""
    img = surface(rng, ground, 0.14)
    for _ in range(count):
        y, x, turn = rng.integers(SIZE), rng.integers(SIZE), rng.integers(2)
        colour = np.array(bits[rng.integers(len(bits))], float) * rng.uniform(0.86, 1.12)
        for i in range(3):
            img[(y + (i if turn else i % 2)) % SIZE, (x + (i % 2 if turn else i)) % SIZE] = colour * (1.08 - 0.10 * i)
    return img


def on_dirt(rng, top):
    """The side of a block of earth with an uneven fringe of what lies on it."""
    img = np.asarray(Image.open(TEXTURES / "dirt.png").convert("RGB"), float).copy()
    for x in range(SIZE):
        depth = 5 + round(1.5 * np.sin(x * 2 * np.pi / 16) + rng.uniform(-1.6, 1.6))
        img[:depth, x] = top[:depth, x]
        img[depth, x] *= 0.72
    return img


def dry_grass(rng):
    img = surface(rng, (178, 148, 86), 0.14)
    for _ in range(70):  # stalks lying over each other
        y, x, tone = rng.integers(SIZE), rng.integers(SIZE), rng.uniform(0.78, 1.24)
        for i in range(rng.integers(2, 5)):
            img[(y + i) % SIZE, (x + i // 2) % SIZE] *= tone
    return img


def dry_grass_side(rng):
    return on_dirt(rng, dry_grass(np.random.default_rng(5)))


def tundra_grass(rng):
    """Short, pale turf with lichen and a few red leaves of dwarf shrubs."""
    img = surface(rng, (138, 138, 102), 0.18)
    for _ in range(46):
        y, x = rng.integers(SIZE), rng.integers(SIZE)
        spot = ((176, 178, 158), (110, 118, 78), (142, 92, 66))[rng.choice(3, p=(0.4, 0.45, 0.15))]
        for dy, dx in ((0, 0), (0, 1), (1, 0)):
            img[(y + dy) % SIZE, (x + dx) % SIZE] = np.array(spot, float) * rng.uniform(0.88, 1.1)
    return img


def tundra_grass_side(rng):
    return on_dirt(rng, tundra_grass(np.random.default_rng(6)))


def dusk_grass(rng):
    """Dark, cold turf of the far lands, with black moss and a few pale blades."""
    img = surface(rng, (52, 68, 62), 0.2)
    for _ in range(46):
        y, x = rng.integers(SIZE), rng.integers(SIZE)
        spot = ((30, 40, 44), (66, 88, 78), (104, 112, 118))[rng.choice(3, p=(0.45, 0.4, 0.15))]
        for dy, dx in ((0, 0), (1, 0), (0, 1)):
            img[(y + dy) % SIZE, (x + dx) % SIZE] = np.array(spot, float) * rng.uniform(0.88, 1.1)
    return img


def dusk_grass_side(rng):
    return on_dirt(rng, dusk_grass(np.random.default_rng(7)))


def fallen_leaves(rng):
    return litter(rng, (122, 112, 58), ((206, 104, 38), (222, 152, 50), (174, 58, 36), (150, 92, 44)), 110)


def fallen_leaves_side(rng):
    return on_dirt(rng, fallen_leaves(np.random.default_rng(5)))


def petals(rng):
    return litter(rng, (120, 150, 62), ((246, 188, 208), (252, 216, 226), (232, 152, 184)), 62)


def petals_side(rng):
    return on_dirt(rng, petals(np.random.default_rng(5)))


def mud(rng):
    img = surface(rng, (92, 74, 56), 0.16)
    for _ in range(6):  # puddles
        y, x, w, h = rng.integers(SIZE), rng.integers(SIZE), rng.integers(3, 8), rng.integers(2, 4)
        for dy in range(h):
            for dx in range(w):
                img[(y + dy) % SIZE, (x + dx) % SIZE] *= 0.72 if dy else 1.30
    return img


def red_sand(rng):
    return surface(rng, (196, 108, 62), 0.09)


def layered_rock(rng, colour):
    img = surface(rng, colour, 0.09)
    for y in range(SIZE):  # thin bands of the old sea floor
        img[y] *= 1 + 0.07 * np.sin(y * 2 * np.pi * 3 / SIZE) + rng.uniform(-0.05, 0.05)
    return img


def red_rock(rng):
    return layered_rock(rng, (164, 72, 48))


def orange_rock(rng):
    return layered_rock(rng, (198, 116, 60))


def pale_rock(rng):
    return layered_rock(rng, (222, 188, 148))


def brown_rock(rng):
    return layered_rock(rng, (112, 66, 52))


def hard_rock(rng):
    return layered_rock(rng, (60, 63, 70))


# Fruits show only the middle of their pictures: rows and columns 9 to 22, on the sides the lower rows 19 to 31.
def round_side(rng, colour, shine):
    img = surface(rng, colour, 0.10)
    for y in range(18, 32):
        for x in range(9, 23):
            across, down = (x - 15.5) / 6.5, (y - 25) / 6.5
            img[y, x] *= 1.12 - 0.42 * max(0, across * 0.5 + down * 0.8) - 0.22 * across * across
    img[21:23, 11:13] = shine
    return img


def apple_side(rng):
    img = round_side(rng, (190, 38, 34), (244, 150, 138))
    img[19:21, 9:23] *= (1.0, 1.35, 1.1)
    return img


def apple_top(rng):
    img = surface(rng, (200, 48, 38), 0.10)
    img[13:19, 13:19] *= 0.72
    img[14:18, 15:17] = (84, 56, 32)  # stalk
    img[11:14, 17:21] = (88, 150, 52)  # leaf
    img[12, 18:21] = (62, 112, 38)
    return img


def berries_side(rng):
    img = surface(rng, (52, 92, 40), 0.12)
    for y in range(18, 32, 5):
        for x in range(8 if y % 2 else 10, 24, 5):
            berry(img, y, x, rng)
    return img


def berries_top(rng):
    img = surface(rng, (62, 108, 46), 0.12)
    for y in range(8, 24, 5):
        for x in range(8 if y % 2 else 10, 24, 5):
            berry(img, y, x, rng)
    return img


def berry(img, y, x, rng):
    tone = rng.uniform(0.85, 1.15)
    for dy in range(4):
        for dx in range(4):
            if dy in (0, 3) and dx in (0, 3) or y + dy >= SIZE:
                continue
            img[y + dy, x + dx] = np.array((74, 66, 176), float) * tone * (1.5 if (dy, dx) == (1, 1) else 1.1 - 0.12 * dy)


def furnace(lit):
    """Rough stones with an arched mouth and bars in front of it; the same stones cold and burning."""
    rng = np.random.default_rng(23)
    img = masonry(rng, (118, 116, 114), (58, 56, 56), 4, 16)
    for y in range(12, 29):
        half = 8 if y > 14 else 5 + (y - 12)
        for x in range(16 - half - 2, 16 + half + 2):
            rim = y < 13 or y > 27 or not 16 - half <= x < 16 + half
            if rim:
                img[y, x] = np.array((86, 84, 84), float) * (1.25 if y < 15 else 0.9)
                continue
            depth = (y - 13) / 15
            if lit:
                flame = depth * 1.5 - 0.35 * abs(x - 15.5) / 8 + rng.uniform(-0.25, 0.25)
                img[y, x] = np.array((255, 214, 110) if flame > 0.85 else (250, 140, 40) if flame > 0.45 else (150, 52, 20), float)
            else:
                img[y, x] = np.array((30, 27, 27), float) * (1 + depth * 0.5)
    img[25:28, 9:23:4] = img[25:28, 10:23:4] = (44, 42, 44)
    img[24, 8:24] = (64, 62, 64)
    return img


def furnace_side(rng):
    return furnace(False)


def furnace_side_lit(rng):
    return furnace(True)


def furnace_top(rng):
    img = framed(surface(rng, (112, 110, 108), 0.10), 2, 1.15, 0.72)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    distance = np.hypot(x, y)
    img[distance < 8] *= 0.62  # the flue
    img[distance < 6] = (32, 29, 29)
    return img


def boards(rng, colour, width):
    """Boards beside each other, running from top to bottom."""
    img = surface(rng, colour, 0.10)
    for col in range(SIZE // width):
        img[:, col * width:(col + 1) * width] *= 1 + rng.uniform(-0.09, 0.09)
        img[:, col * width] *= 1.14
        img[:, (col + 1) * width - 1] *= 0.66
    return img


def workbench_top(rng):
    img = framed(boards(rng, (176, 132, 82), 8), 2, 1.12, 0.70)
    for line in (9, 16, 23):  # cuts of the saw
        img[line, 5:27] *= 0.74
    img[6:8, 6:20] = (150, 154, 162)  # saw blade and its handle
    img[8, 6:20:2] = (96, 98, 106)
    img[5:9, 20:25] = (104, 66, 38)
    img[19:26, 21:23] = (120, 80, 46)  # hammer
    img[18:21, 18:26] = (128, 130, 138)
    img[18, 18:26] = (176, 178, 186)
    return img


def workbench_side(rng):
    img = boards(rng, (150, 108, 66), 8)
    img[:6] = surface(rng, (182, 138, 88), 0.08)[:6]
    img[0] *= 1.15
    img[5] *= 0.6
    for x in (0, 28):  # legs
        img[6:, x:x + 4] = surface(rng, (118, 82, 48), 0.10)[6:, x:x + 4]
    img[6:, 4] *= 0.6
    img[6:, 27] *= 0.8
    for row in range(3):  # square
        img[10:23, 8 + row] = np.array((150, 154, 162), float) * (1.15 - 0.2 * row)
        img[20 + row, 8:18] = np.array((150, 154, 162), float) * (1.15 - 0.2 * row)
    img[10:14, 20:26] = np.array((140, 142, 150), float)  # hammer on a nail
    img[10, 20:26] *= 1.25
    img[14:26, 22:24] = np.array((96, 60, 34), float)
    return img


def lost_block(rng):
    """Crossed out on purpose: it should look like nothing that belongs there."""
    img = framed(surface(rng, (92, 88, 104), 0.08), 2, 1.25, 0.65)
    mark = ("..####..", ".##..##.", ".....##.", "....##..", "...##...", "...##...", "........", "...##...")
    for y, line in enumerate(mark):
        for x, dot in enumerate(line):
            if dot == "#":
                img[4 + y * 3:7 + y * 3, 4 + x * 3:7 + x * 3] = np.array((206, 132, 226), float) * rng.uniform(0.94, 1.06)
    return img


PICTURES = [lost_block, workbench_side, workbench_top, furnace_side, furnace_side_lit, furnace_top, apple_side, apple_top, berries_side, berries_top, stone_bricks, polished_stone, bricks, snow_bricks, sandstone_side, sandstone_top, charred_planks, plaster,
            roof_tiles, thatch, iron_lamp, iron_grate, path, cobblestone, awning, door_top, door_bottom, door,
            dripstone, violet_crystal, teal_crystal, ice, moss, mossy_stone_bricks, mushroom_stem, glowing_mushroom,
            dry_grass, dry_grass_side, tundra_grass, tundra_grass_side, dusk_grass, dusk_grass_side, fallen_leaves, fallen_leaves_side, petals, petals_side, mud,
            red_sand, red_rock, orange_rock, pale_rock, brown_rock, hard_rock]


def main():
    folder = Path(sys.argv[1]) if len(sys.argv) > 1 else TEXTURES
    folder.mkdir(parents=True, exist_ok=True)
    for paint in PICTURES:
        img = paint(np.random.default_rng(sum(paint.__name__.encode())))
        if img.shape[2] == 3:
            img = np.dstack([img, np.full((SIZE, SIZE), 255.0)])
        Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGBA").save(folder / f"{paint.__name__}.png")


if __name__ == "__main__":
    main()
