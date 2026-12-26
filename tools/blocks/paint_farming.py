#!/usr/bin/env python3
"""Paints the textures of fields, plants, food and the stove (32x32; see paint_blocks.py).

    python3 tools/blocks/paint_farming.py [output folder]

Plants fill their cell from side to side, so their pictures tile. Young ones show only the lower half of the side picture.
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image

from paint_blocks import SIZE, TEXTURES, apple_side, apple_top, masonry, surface

GAP = (58, 74, 30)  # colour of the cut out texels, seen with see-through water off


def empty():
    img = np.zeros((SIZE, SIZE, 4))
    img[..., :3] = GAP
    return img


def dot(img, y, x, colour):
    img[y % SIZE, x % SIZE] = (*np.clip(colour, 0, 255), 255)


def stalks(rng, count, low, high, foot, tip, ear=None, ear_length=0, leaves=0.25):
    """Upright stalks of random height; colour runs from foot to tip, with an ear on top if wanted."""
    img = empty()
    foot, tip = np.array(foot, float), np.array(tip, float)
    for x in rng.permutation(np.linspace(0, SIZE, count, endpoint=False).astype(int)):
        height, tone = int(rng.integers(low, high + 1)), rng.uniform(0.80, 1.18)
        lean = rng.choice([-1, 0, 0, 1])
        for i in range(height):
            px = x + (lean if i > height * 0.6 else 0)
            dot(img, SIZE - 1 - i, px, (foot + (tip - foot) * i / height) * tone)
            if i > 2 and i < height - ear_length and rng.random() < leaves:
                side = rng.choice([-1, 1])
                dot(img, SIZE - 1 - i, px + side, (foot + (tip - foot) * i / height) * tone * 0.86)
                dot(img, SIZE - 2 - i, px + 2 * side, (foot + (tip - foot) * i / height) * tone * 1.08)
        if ear is not None:
            for i in range(ear_length):
                y, px = SIZE - height + i, x + lean
                dot(img, y, px, np.array(ear, float) * tone * (1.12 - 0.05 * i))
                if 0 < i < ear_length - 1:
                    dot(img, y, px + 1, np.array(ear, float) * tone * (0.84 if i % 2 else 1.1))
    return img


def tufts(rng, count, colours, length):
    """Plants from above: short strokes in all directions."""
    img = empty()
    for _ in range(count):
        y, x, angle = rng.integers(SIZE), rng.integers(SIZE), rng.uniform(0, 2 * np.pi)
        colour = np.array(colours[rng.integers(len(colours))], float) * rng.uniform(0.82, 1.15)
        for i in range(length):
            dot(img, round(y + np.sin(angle) * i), round(x + np.cos(angle) * i), colour * (0.9 + 0.06 * i))
    return img


def wheat_sprouts(rng):
    return stalks(rng, 11, 3, 7, (70, 118, 40), (134, 190, 70), leaves=0.1)


def wheat_sprouts_top(rng):
    return empty()


def wheat_young(rng):
    return stalks(rng, 18, 9, 15, (56, 102, 36), (122, 178, 62))


def wheat_young_top(rng):
    return tufts(rng, 26, [(104, 158, 54), (122, 178, 62)], 3)


def wheat_green(rng):
    return stalks(rng, 20, 19, 27, (58, 100, 36), (128, 172, 66), (146, 180, 82), 6)


def wheat_green_top(rng):
    return empty()


def wheat_ripe(rng):
    return stalks(rng, 21, 25, 32, (150, 122, 52), (206, 168, 78), (232, 190, 88), 8, leaves=0.15)


def wheat_ripe_top(rng):
    return tufts(rng, 95, [(232, 190, 88), (214, 170, 72), (244, 208, 112)], 2)


def furrows(rng, colour):
    img = surface(rng, colour, 0.14)
    for y in range(SIZE):
        img[y] *= (1.16, 1.10, 1.0, 0.86, 0.68, 0.60, 0.74, 0.98)[y % 8]
    for _ in range(14):  # clods
        y, x = rng.integers(SIZE), rng.integers(SIZE)
        img[y, x] *= 1.25
        img[(y + 1) % SIZE, x] *= 0.8
    return img


def field(rng):
    return furrows(rng, (128, 90, 60))


def wet_field(rng):
    return furrows(rng, (80, 55, 38))


def compost(rng):
    img = surface(rng, (66, 46, 32), 0.18)
    for _ in range(46):  # bits of leaves, straw and egg shell
        y, x = rng.integers(SIZE), rng.integers(SIZE)
        bit = ((104, 92, 40), (132, 98, 52), (84, 60, 40), (150, 136, 104))[rng.integers(4)]
        img[y, x] = np.array(bit, float) * rng.uniform(0.7, 1.05)
        img[y, (x + 1) % SIZE] = np.array(bit, float) * rng.uniform(0.6, 0.9)
    return img


def compost_top(rng):
    img = compost(rng)
    for y in range(SIZE):
        img[y] *= (1.16, 1.10, 1.0, 0.86, 0.68, 0.60, 0.74, 0.98)[y % 8]
    return img


def wet_compost(rng):
    return compost_top(rng) * 0.66


def compost_heap(rng):
    img = surface(rng, (74, 84, 40), 0.18)
    for _ in range(150):  # leaves lying across each other
        y, x = rng.integers(SIZE), rng.integers(SIZE)
        leaf = np.array(((92, 116, 48), (128, 104, 44), (110, 74, 38), (74, 96, 42))[rng.integers(4)], float) * rng.uniform(0.75, 1.15)
        for i in range(3):
            img[y, (x + i) % SIZE] = leaf * (1.1 - 0.1 * i)
        img[(y + 1) % SIZE, (x + 1) % SIZE] = leaf * 0.7
    return img


# Small blocks show the middle of their pictures: rows and columns 9 to 22, on the sides the lower rows 19 to 31.
def wheat_seeds(rng):
    img = surface(rng, (150, 118, 62), 0.10)
    for _ in range(90):
        y, x = rng.integers(SIZE), rng.integers(SIZE)
        tone = rng.uniform(0.85, 1.2)
        img[y, x] = np.array((222, 190, 112), float) * tone
        img[y, (x + 1) % SIZE] = np.array((196, 158, 84), float) * tone
        img[(y + 1) % SIZE, x] = (112, 84, 42)
    return img


def wheat(rng):
    img = surface(rng, (206, 166, 78), 0.06)
    for x in range(SIZE):
        img[:, x] *= rng.uniform(0.78, 1.16)
    img[18:22] *= 1.12
    img[25:27] = np.array((132, 88, 44), float)  # the band around the sheaf
    img[27] *= 0.7
    return img


def wheat_top(rng):
    img = surface(rng, (196, 152, 66), 0.10)
    for y in range(8, 24, 3):
        for x in range(8 + y % 2, 24, 3):
            img[y:y + 2, x:x + 2] = np.array((238, 200, 104), float) * rng.uniform(0.86, 1.1)
            img[y + 1, x + 1] *= 0.78
    return img


def stove_side(rng):
    img = masonry(rng, (150, 80, 62), (92, 66, 58), 4, 16, spread=0.14)
    img[:3] = surface(rng, (74, 74, 80), 0.08)[:3]  # edge of the iron plate
    img[3] *= 0.6
    for y in range(10, 29):  # the arch of the fire hole
        half = 9 if y > 14 else (4, 6, 7, 8, 8)[y - 10]
        img[y, 16 - half - 1:16 + half + 1] = (50, 46, 46)
        img[y, 16 - half:16 + half] = (34, 18, 14)
    for x in range(8, 24):  # flames over embers
        height = int(6 + 5 * abs(np.sin(x * 0.9)) + rng.integers(0, 3))
        for i in range(height):
            heat = 1 - i / height
            img[27 - i, x] = np.array((255, 96 + 140 * heat, 28 + 90 * heat * heat))
    for x in range(7, 25):
        img[28, x] = np.array((232, 84, 30), float) * rng.uniform(0.6, 1.1)
    return img


def stove_top(rng):
    img = surface(rng, (62, 62, 68), 0.10)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    r = np.hypot(x, y)
    img[(r > 11.5) & (r < 13)] = (34, 34, 38)
    img[(r > 5) & (r < 11)] *= np.array((1.9, 0.95, 0.72))  # hot iron
    img[(r > 7.5) & (r < 9)] *= np.array((1.35, 1.0, 0.8))
    for i, tone in ((0, 1.4), (31, 0.6)):
        img[i, :] *= tone
        img[:, i] *= tone
    return img


def dough(rng):
    img = surface(rng, (232, 214, 176), 0.05)
    img[28:] *= 0.86
    return img


def dough_top(rng):
    img = surface(rng, (240, 224, 188), 0.05)
    for i in range(6):
        img[12 + i, 13 + i] *= 0.88
    return img


def bread(rng):
    img = surface(rng, (188, 122, 58), 0.08)
    img[18:22] *= 1.14
    img[28:] *= np.array((1.14, 1.2, 1.3))
    return img


def bread_top(rng):
    img = surface(rng, (202, 136, 66), 0.08)
    for start in (11, 15, 19):  # cuts in the crust
        for i in range(8):
            img[start + i // 4, 12 + i] = (236, 200, 138)
            img[start + i // 4 + 1, 12 + i] *= 0.74
    return img


def baked_apple(rng):
    img = apple_side(rng)
    img[..., 0] *= 0.82
    img[..., 1] = img[..., 1] * 1.15 + 34
    img[27:30, 9:23] *= 0.8
    return img


def baked_apple_top(rng):
    img = apple_top(rng)
    img[..., 0] *= 0.82
    img[..., 1] = img[..., 1] * 1.1 + 30
    img[14:18, 14:18] = (232, 176, 84)  # honey where the stalk was
    img[14, 14:18] = (252, 220, 140)
    return img


def bush_row(rng, count, low, high, flowers=0):
    """Leafy plants side by side: round heaps of leaves on short stems."""
    img = empty()
    for x in np.linspace(0, SIZE, count, endpoint=False).astype(int):
        height, half = int(rng.integers(low, high + 1)), SIZE // count // 2 + 1
        for i in range(height):
            for dx in range(-half, half + 1):
                if abs(dx) > half * np.sin(np.pi * (i + 1.5) / (height + 2)) + 0.5 or rng.random() < 0.16:
                    continue
                leaf = np.array((74, 122, 48), float) * (0.62 + 0.55 * i / height) * rng.uniform(0.82, 1.2)
                dot(img, SIZE - 1 - i, x + dx, leaf)
        for _ in range(flowers):
            y, px = SIZE - height + rng.integers(0, 4), x + rng.integers(-half + 1, half)
            dot(img, y, px, (240, 236, 246))
            dot(img, y, px + 1, (222, 210, 236))
            dot(img, y + 1, px, (236, 196, 84))
    return img


def bushes_top(rng, count, radius, flowers=0):
    img = empty()
    for cy in range(count):
        for cx in range(count):
            step = SIZE // count
            y0, x0 = cy * step + step // 2, cx * step + step // 2
            for _ in range(radius * radius * 2):
                angle, r = rng.uniform(0, 2 * np.pi), radius * np.sqrt(rng.random())
                leaf = np.array((84, 136, 54), float) * rng.uniform(0.72, 1.18)
                dot(img, round(y0 + np.sin(angle) * r), round(x0 + np.cos(angle) * r), leaf)
            for _ in range(flowers):
                y, x = y0 + rng.integers(-3, 4), x0 + rng.integers(-3, 4)
                for dy, dx in ((0, 1), (1, 0), (0, -1), (-1, 0)):
                    dot(img, y + dy, x + dx, (240, 236, 246))
                dot(img, y, x, (236, 196, 84))
    return img


def potato_sprouts(rng):
    return bush_row(rng, 4, 3, 6)


def potato_sprouts_top(rng):
    return empty()


def potato_young(rng):
    return bush_row(rng, 3, 10, 14)


def potato_young_top(rng):
    return bushes_top(rng, 2, 6)


def potato_ripe(rng):
    return bush_row(rng, 3, 13, 16, flowers=3)


def potato_ripe_top(rng):
    return bushes_top(rng, 2, 8, flowers=1)


def potato(rng):
    img = surface(rng, (176, 134, 82), 0.12)
    for y, x in ((20, 12), (23, 19), (27, 14), (29, 21), (21, 22)):  # eyes
        img[y, x:x + 2] *= 0.62
        img[y - 1, x:x + 2] *= 1.14
    return img


def potato_top(rng):
    img = surface(rng, (186, 144, 90), 0.12)
    for y, x in ((11, 12), (14, 19), (19, 13), (21, 20)):
        img[y, x:x + 2] *= 0.64
    return img


def baked_potato(rng):
    img = surface(rng, (142, 92, 48), 0.16)
    img[19:21] *= 1.18
    return img


def baked_potato_top(rng):
    img = surface(rng, (150, 98, 52), 0.14)
    img[14:18, 11:21] = np.array((246, 220, 130), float)  # split open
    img[15:17, 14:18] = (255, 240, 176)
    img[13, 11:21] *= 0.7
    return img


def carrot_leaves(rng, count, low, high, roots=False):
    """Bunches of thin feathery leaves; ripe carrots look out of the ground below them."""
    img = empty()
    for x in np.linspace(0, SIZE, count, endpoint=False).astype(int):
        for lean in (-0.45, -0.2, 0.0, 0.2, 0.45):
            height, tone = int(rng.integers(low, high + 1)), rng.uniform(0.82, 1.18)
            for i in range(height):
                px = round(x + lean * i)
                leaf = np.array((86, 150, 52), float) * (0.62 + 0.5 * i / height) * tone
                dot(img, SIZE - 1 - i, px, leaf)
                if i > height * 0.35 and i % 2:
                    dot(img, SIZE - 1 - i, px - 1, leaf * 1.1)
                    dot(img, SIZE - 1 - i, px + 1, leaf * 0.86)
        if roots:
            for dx, tone in ((-1, 1.12), (0, 1.0), (1, 0.8)):
                for i in range(3):
                    dot(img, SIZE - 1 - i, x + dx, np.array((232, 122, 38), float) * tone * (1.08 if i == 2 else 1))
    return img


def carrot_sprouts(rng):
    return carrot_leaves(rng, 4, 3, 5)


def carrot_sprouts_top(rng):
    return empty()


def carrot_young(rng):
    return carrot_leaves(rng, 4, 8, 12)


def carrot_young_top(rng):
    return tufts(rng, 34, [(86, 150, 52), (104, 168, 62)], 5)


def carrot_ripe(rng):
    return carrot_leaves(rng, 4, 12, 16, roots=True)


def carrot_ripe_top(rng):
    return tufts(rng, 60, [(86, 150, 52), (104, 168, 62), (72, 130, 44)], 5)


def carrot(rng):
    img = surface(rng, (230, 120, 36), 0.06)
    for y in (20, 23, 26, 30):
        x = rng.integers(9, 17)
        img[y, x:x + 5] *= 0.74
    img[19, 9:23] = (96, 156, 56)
    return img


def carrot_top(rng):
    img = surface(rng, (224, 116, 36), 0.08)
    img[9:12, 9:23] = surface(rng, (96, 156, 56), 0.2)[9:12, 9:23]  # where the leaves were
    for x in (12, 16, 19):
        img[12:23, x] *= 0.8
    return img


def pie(rng, crust, filling):
    """From the side: a crust with a rim, and what is in it looks over the rim."""
    img = surface(rng, crust, 0.06)
    img[19] = np.array(filling, float) * 1.05
    img[20:22] *= 1.15
    img[22] *= 0.72
    for x in range(9, 23, 3):
        img[23:, x] *= 0.84
    return img


def pie_top(rng, crust, filling):
    """A grid of dough over the filling."""
    img = surface(rng, filling, 0.16)
    lid = surface(rng, crust, 0.06)
    y, x = np.mgrid[0:SIZE, 0:SIZE]
    rim = (y < 11) | (y > 20) | (x < 11) | (x > 20)
    grid = rim | ((x + y) % 5 == 0) | ((x - y) % 5 == 0)
    img[grid] = lid[grid]
    return img


RAW_CRUST, CRUST = (236, 218, 178), (204, 144, 72)
APPLES, BAKED_APPLES, BERRIES, BAKED_BERRIES = (196, 176, 72), (150, 78, 26), (84, 74, 184), (86, 40, 116)


def raw_apple_pie(rng):
    return pie(rng, RAW_CRUST, APPLES)


def raw_apple_pie_top(rng):
    return pie_top(rng, RAW_CRUST, APPLES)


def apple_pie(rng):
    return pie(rng, CRUST, BAKED_APPLES)


def apple_pie_top(rng):
    return pie_top(rng, CRUST, BAKED_APPLES)


def raw_berry_pie(rng):
    return pie(rng, RAW_CRUST, BERRIES)


def raw_berry_pie_top(rng):
    return pie_top(rng, RAW_CRUST, BERRIES)


def berry_pie(rng):
    return pie(rng, CRUST, BAKED_BERRIES)


def berry_pie_top(rng):
    return pie_top(rng, CRUST, BAKED_BERRIES)


def pot(rng):
    img = surface(rng, (126, 74, 54), 0.08)
    img[19:21] *= 1.3
    img[21] *= 0.7
    img[25] = np.array((206, 176, 132), float)  # painted band
    img[29:] *= 0.84
    return img


def pot_top(rng, broth, vegetables):
    img = surface(rng, (146, 88, 64), 0.08)
    img[11:21, 11:21] = surface(rng, broth, 0.08)[11:21, 11:21]
    for _ in range(9):
        y, x = rng.integers(11, 20), rng.integers(11, 20)
        colour = np.array(vegetables[rng.integers(len(vegetables))], float)
        img[y:y + 2, x:x + 2] = colour
        img[y + 1, x + 1] *= 0.8
    return img


def raw_stew(rng):
    return pot(rng)


def raw_stew_top(rng):
    return pot_top(rng, (96, 130, 150), ((236, 128, 40), (222, 190, 124), (232, 204, 140)))


def stew(rng):
    return pot(rng)


def stew_top(rng):
    return pot_top(rng, (178, 104, 44), ((240, 134, 44), (238, 206, 132), (110, 150, 60)))


def egg(rng):
    img = surface(rng, (232, 206, 172), 0.03)
    for _ in range(40):
        img[rng.integers(SIZE), rng.integers(SIZE)] *= 0.84
    img[29:] *= 0.86
    img[19:21] *= 1.06
    return img


def egg_top(rng):
    return egg(rng)[::-1]


def fried_egg(rng):
    img = surface(rng, (246, 240, 226), 0.04)
    img[27:] = surface(rng, (196, 142, 82), 0.12)[27:]
    return img


def fried_egg_top(rng):
    img = surface(rng, (248, 244, 232), 0.03)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    r = np.hypot(x, y)
    img[r < 4.2] = (248, 178, 42)
    img[13, 13:15] = (255, 226, 130)
    img[(abs(y) > 5.6) | (abs(x) > 5.6)] *= (0.92, 0.8, 0.62)
    return img


def jug(rng):
    img = surface(rng, (188, 116, 78), 0.07)
    img[19:21] *= 1.2
    img[21] *= 0.72
    for x in range(9, 23):
        img[25 + (x // 2) % 2, x] = (232, 214, 180)
    img[30:] *= 0.82
    return img


def jug_top(rng):
    img = surface(rng, (196, 122, 82), 0.06)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    img[np.hypot(x, y) < 5] = (58, 34, 26)
    return img


def milk(rng):
    return jug(rng)


def milk_top(rng):
    img = jug_top(rng)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    img[np.hypot(x, y) < 5] = (246, 244, 236)
    img[14, 13:16] = (255, 255, 255)
    return img


def batter(rng):
    return pot(rng) * (1.05, 1.0, 1.0)


def batter_top(rng):
    img = pot_top(rng, (240, 216, 150), ((248, 228, 168),))
    return img


def pancakes(rng):
    img = surface(rng, (206, 146, 72), 0.06)
    for y in range(20, 32, 3):  # one on another
        img[y] = np.array((244, 214, 146), float) * rng.uniform(0.94, 1.04)
        img[(y + 1) % SIZE] *= 0.72
    return img


def pancakes_top(rng):
    img = surface(rng, (212, 150, 72), 0.10)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    img[(np.maximum(abs(x), abs(y)) > 5.5)] *= (1.12, 1.24, 1.4)
    img[14:18, 14:18] = (252, 230, 128)  # butter
    img[17, 14:18] = (226, 192, 92)
    return img


def wool(rng):
    img = surface(rng, (226, 220, 208), 0.05)
    for _ in range(70):  # curls
        y, x, tone = rng.integers(SIZE), rng.integers(SIZE), rng.uniform(0.94, 1.08)
        for dy, dx, light in ((0, 0, 1.06), (0, 1, 1.08), (1, 2, 1.0), (2, 1, 0.84), (2, 0, 0.86), (1, -1, 0.92)):
            img[(y + dy) % SIZE, (x + dx) % SIZE] = np.array((228, 222, 210), float) * light * tone
    return img


def shears(rng):
    img = surface(rng, (160, 164, 172), 0.06)
    img[20:22] *= 1.25
    img[26:] = surface(rng, (92, 62, 40), 0.1)[26:]
    img[26] *= 0.7
    return img


def shears_top(rng):
    img = surface(rng, (92, 62, 40), 0.10)
    for i in range(12):  # two crossed blades
        for x, tone in ((10 + i, 1.0), (21 - i, 0.86)):
            img[10 + i, x - 1:x + 1] = np.array((186, 190, 198), float) * tone
    img[15:17, 15:17] = (70, 72, 78)
    return img


def fishing_rod(rng):
    img = surface(rng, (142, 98, 56), 0.12)
    img[22:24] *= 0.7
    img[27, 9:23] = (232, 232, 226)  # line
    return img


def fishing_rod_top(rng):
    img = surface(rng, (104, 142, 170), 0.06)
    for i in range(13):  # rod, line and float
        img[21 - i, 10 + i // 2:12 + i // 2] = (112, 72, 38)
    for i in range(9):
        img[9 + i, 17 + i // 3] = (238, 238, 232)
    img[18:20, 19:21] = (206, 48, 40)
    img[20, 19:21] = (244, 244, 240)
    return img


def fish(rng, colour=(110, 146, 168), belly=(206, 216, 218)):
    img = surface(rng, colour, 0.08)
    img[26:] = surface(rng, belly, 0.05)[26:]
    for y in range(20, 26, 2):  # scales
        img[y, 9 + y % 4 // 2:23:2] *= 0.8
    img[22:24, 20:22] = (24, 26, 30)
    return img


def fish_top(rng, colour=(98, 132, 156), fin=(74, 104, 130)):
    img = surface(rng, colour, 0.08)
    img[9:23, 15:17] = fin
    for y in range(10, 23, 2):
        img[y, 9 + y % 4 // 2:23:2] *= 0.82
    return img


def cooked_fish(rng):
    img = fish(rng, (176, 116, 62), (222, 178, 118))
    return img


def cooked_fish_top(rng):
    img = fish_top(rng, (184, 122, 64), (120, 72, 38))
    for x in (11, 19):
        img[11:21, x] *= 0.6
    return img


def apple_sapling(rng):
    img = np.array(Image.open(TEXTURES / "tree_sapling.png").convert("RGBA"), float)
    for y, x in ((9, 10), (13, 20), (6, 17)):
        for dy in range(3):
            for dx in range(3):
                if (dy, dx) not in ((0, 0), (2, 2)):
                    img[y + dy, x + dx] = (214 - 24 * dy, 44, 38, 255)
    return img


def bee_hive(rng, honey=False):
    img = surface(rng, (206, 160, 84), 0.07)
    for y in range(0, SIZE, 6):  # rolls of straw
        img[y] *= 0.62
        img[(y + 1) % SIZE] *= 0.84
        img[(y + 3) % SIZE] *= 1.1
    img[19:25, 11:21] = (52, 34, 20)
    img[18, 12:20] = (52, 34, 20)
    if honey:
        for x, length in ((10, 5), (13, 9), (16, 6), (19, 10), (22, 4)):
            img[24:min(24 + length, SIZE), x:x + 2] = (240, 164, 28)
            img[24, x:x + 2] = (255, 206, 84)
        img[21:25, 12:20] = (232, 148, 24)
    return img


def bee_hive_top(rng):
    img = surface(rng, (212, 166, 88), 0.07)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    img[(np.hypot(x, y) % 5) < 1.2] *= 0.7
    return img


def full_bee_hive(rng):
    return bee_hive(rng, honey=True)


def full_bee_hive_top(rng):
    img = bee_hive_top(rng)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    img[np.hypot(x, y) < 6] = (238, 162, 28)
    img[12:14, 12:16] = (255, 214, 96)
    return img


def honey(rng):
    img = jug(rng)
    img[14:20] = img[14:20] * 0.4 + np.array((240, 166, 32)) * 0.6
    return img


def honey_top(rng):
    img = jug_top(rng)
    y, x = np.mgrid[0:SIZE, 0:SIZE] - 15.5
    img[np.hypot(x, y) < 5] = (240, 166, 32)
    img[13, 13:16] = (255, 220, 110)
    return img


def raw_honey_cake(rng):
    img = surface(rng, (228, 190, 120), 0.05)
    img[28:] *= 0.86
    return img


def raw_honey_cake_top(rng):
    img = surface(rng, (232, 196, 126), 0.05)
    img[12:20:3, 11:21] = (240, 170, 44)
    return img


def honey_cake(rng):
    img = surface(rng, (156, 92, 40), 0.08)
    img[16:19] = (236, 160, 36)
    img[24:26] = (232, 176, 84)
    return img


def honey_cake_top(rng):
    img = surface(rng, (222, 144, 34), 0.06)
    for i in range(-32, 64, 5):  # cut in diamonds
        for y in range(SIZE):
            for x in (i + y, i - y + 31):
                if 0 <= x < SIZE:
                    img[y, x] *= 0.78
    return img


PICTURES = [wheat_sprouts, wheat_sprouts_top, wheat_young, wheat_young_top, wheat_green, wheat_green_top, wheat_ripe, wheat_ripe_top,
            field, wet_field, compost, compost_top, wet_compost, compost_heap, wheat_seeds, wheat, wheat_top, stove_side, stove_top, dough, dough_top,
            bread, bread_top, baked_apple, baked_apple_top, potato_sprouts, potato_sprouts_top, potato_young,
            potato_young_top, potato_ripe, potato_ripe_top, potato, potato_top, baked_potato, baked_potato_top,
            carrot_sprouts, carrot_sprouts_top, carrot_young, carrot_young_top, carrot_ripe, carrot_ripe_top, carrot, carrot_top,
            raw_apple_pie, raw_apple_pie_top, apple_pie, apple_pie_top, raw_berry_pie, raw_berry_pie_top, berry_pie, berry_pie_top,
            raw_stew, raw_stew_top, stew, stew_top, egg, egg_top, fried_egg, fried_egg_top, jug, jug_top, milk, milk_top,
            batter, batter_top, pancakes, pancakes_top, wool, shears, shears_top,
            fishing_rod, fishing_rod_top, fish, fish_top, cooked_fish, cooked_fish_top, apple_sapling,
            bee_hive, bee_hive_top, full_bee_hive, full_bee_hive_top, honey, honey_top,
            raw_honey_cake, raw_honey_cake_top, honey_cake, honey_cake_top]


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
