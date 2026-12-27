#!/usr/bin/env python3
"""Paints the idols that call giants (32x32, each dot 2x2 pixels): small stones with the giant carved on the sides.

    python3 tools/blocks/paint_idols.py [output folder]

Needs Pillow. The letters are the colours below, "." is the stone; a dark outline is added around the shape.
"""
import sys
from pathlib import Path

from PIL import Image

TEXTURES = Path(__file__).resolve().parents[2] / "EdwinCraft/Content/Core/Textures"

SPIDER = """
................
..l..........l..
.l.l...bb...l.l.
.l..l.bbbb.l..l.
.l...lbvvbl...l.
.....bbvvbb.....
..lllbbbbbblll..
.l...bbbbbb...l.
.l..llbhhbll..l.
...l..hhhh..l...
..l...hehe...l..
..l....hh....l..
.....ssssss.....
....ssssssss....
...sdsssssdss...
................
"""
KNIGHT = """
................
......mmmm......
.....mmmmmm.....
.....mkkkkm.....
.....mmmmmm.....
...gmmmmmmmmg...
..mmmmgmmgmmmm..
..mm.mmmmmm.mm..
..mm.mmggmm.mm..
..mm.mmmmmm.mm..
......mmmm......
.....mm..mm.....
.....mm..mm.....
....ssssssss....
...sdsssssdss...
................
"""
COLORS = {
    "b": (58, 48, 56), "l": (84, 68, 72), "v": (150, 84, 196), "h": (78, 60, 62), "e": (208, 66, 50),
    "m": (122, 126, 136), "g": (190, 150, 70), "k": (24, 22, 26), "s": (108, 104, 98), "d": (82, 78, 74),
}
OUTLINE = (20, 16, 18)


STONE = (104, 98, 92)


def stone(x, y):
    # A frame with a lit edge above and a dark one below, and a little grain.
    shade = 1.25 if y == 0 or x == 0 else 0.7 if y == 15 or x == 15 else 1
    return shade * (1 + 0.06 * ((x * 5 + y * 11 + x * y) % 4 - 1.5)), STONE


def paint(shape):
    rows = shape.split() if shape else ["." * 16] * 16
    image = Image.new("RGB", (16, 16))
    for y in range(16):
        for x in range(16):
            letter = rows[y][x]
            shade, color = stone(x, y)
            if letter != ".":
                # Light from the upper left.
                shade, color = 1.12 - 0.02 * (x + y) + 0.05 * ((x * 7 + y * 13) % 3 - 1), COLORS[letter]
            elif any(0 <= a < 16 and 0 <= b < 16 and rows[b][a] != "." for a, b in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1))):
                shade, color = 1, OUTLINE
            image.putpixel((x, y), tuple(max(0, min(255, round(c * shade))) for c in color))
    return image.resize((32, 32), Image.NEAREST)


if __name__ == "__main__":
    folder = Path(sys.argv[1]) if len(sys.argv) > 1 else TEXTURES
    paint(SPIDER).save(folder / "spider_idol.png")
    paint(KNIGHT).save(folder / "knight_idol.png")
    paint(None).save(folder / "idol_top.png")
