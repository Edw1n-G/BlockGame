#!/usr/bin/env python3
"""Paints the textures of fields, plants, food and the stove (32x32; see paint_blocks.py).

    python3 tools/blocks/paint_farming.py [output folder]

Plants fill their cell from side to side, so their pictures tile. Young ones show only the lower half of the side picture.
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image

from paint_blocks import SIZE, TEXTURES, surface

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
    return tufts(rng, 62, [(232, 190, 88), (214, 170, 72), (244, 208, 112)], 4)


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


PICTURES = [wheat_sprouts, wheat_sprouts_top, wheat_young, wheat_young_top, wheat_green, wheat_green_top, wheat_ripe, wheat_ripe_top,
            field, wet_field, wheat_seeds, wheat, wheat_top]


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
