#!/usr/bin/env python3
"""Writes the buildings of the cities (Content/Core/Structures/city_*.json) from measures, storeys and roofs.

    python3 tools/structures/build_city.py [output folder]

One building is one file; its "variants" are the same building in the blocks of other climates. The files are what the
game reads, so they can also be changed by hand, but the next run writes them anew.
"""
import json
import sys
from pathlib import Path

FOLDER = Path(__file__).resolve().parents[2] / "EdwinCraft/Content/Core/Structures"

# s base, w wall, p posts, f floors and furniture, the roof (k is a whole block of it), c paving
STYLES = {
    None: (["meadow", "plains", "forest"], dict(s="stone_bricks", w="plaster", p="tree_log", f="wood_planks", roof="roof_tiles", c="polished_stone")),
    "autumn": (["autumn"], dict(s="stone_bricks", w="bricks", p="tree_log", f="wood_planks", roof="charred_planks", c="polished_stone")),
    "blossom": (["blossom"], dict(s="polished_stone", w="plaster", p="charred_planks", f="wood_planks", roof="charred_planks", c="polished_stone")),
    "warm": (["swamp", "jungle"], dict(s="mossy_stone_bricks", w="wood_planks", p="tree_log", f="wood_planks", roof="thatch", c="mossy_stone_bricks")),
    "dry": (["desert", "savanna", "badlands"], dict(s="sandstone", w="sandstone", p="polished_stone", f="wood_planks", roof="sandstone", c="polished_stone")),
    "cold": (["snowy", "tundra"], dict(s="stone_bricks", w="stone_bricks", p="tree_log", f="wood_planks", roof="polished_stone", c="stone_bricks")),
}
FIXED = dict(g="glass", d="door", l="lantern", L="iron_lamp", b="bed", t="chest", W="workbench", F="furnace", i="iron_grate",
             a="awning", A="awning_slab", h="wood_planks_slab", y="tree_log", q="water", o="wool", S="stove", j="jug")


def blocks_of(style):
    roof = style["roof"]
    named = {k: v for k, v in style.items() if k != "roof"}
    # n goes up towards the back, u towards the front, e to the right, x to the left; r is the ridge.
    named.update(k=roof, n=f"{roof}_stairs_plus_z", u=f"{roof}_stairs", e=f"{roof}_stairs_plus_x", x=f"{roof}_stairs_minus_x", r=f"{roof}_slab",
                 m="wood_planks_stairs_plus_z", M="wood_planks_stairs", H=f"{style['s']}_slab" if style["s"] != "mossy_stone_bricks" else "stone_bricks_slab")
    named.update(FIXED)
    return {k: f"core:{v}" for k, v in named.items()}


class Building:
    """Cells [y][z][x]. A blank leaves the world as it is, a dot is air. z 0 is the front, on the street."""

    def __init__(self, w, d, h):
        self.w, self.d, self.h = w, d, h
        self.cells = [[["." for _ in range(w)] for _ in range(d)] for _ in range(h)]

    def put(self, x, y, z, c):
        if 0 <= x < self.w and 0 <= y < self.h and 0 <= z < self.d:
            self.cells[y][z][x] = c

    def box(self, x0, y0, z0, x1, y1, z1, c):
        for y in range(y0, y1 + 1):
            for z in range(z0, z1 + 1):
                for x in range(x0, x1 + 1):
                    self.put(x, y, z, c)

    def walls(self, x0, y0, z0, x1, y1, z1, c, post=None):
        self.box(x0, y0, z0, x1, y1, z0, c)
        self.box(x0, y0, z1, x1, y1, z1, c)
        self.box(x0, y0, z0, x0, y1, z1, c)
        self.box(x1, y0, z0, x1, y1, z1, c)
        if post:
            for x in (x0, x1):
                for z in (z0, z1):
                    self.box(x, y0, z, x, y1, z, post)

    def gable_to_front(self, x0, x1, z0, z1, y, wall_z, eaves=0):
        """A roof whose ridge runs from front to back; wall_z are the rows of its gables. It is two blocks thick, or it would have holes from afar."""
        left, right = x0 - eaves, x1 + eaves
        while left < right:
            for z in range(z0, z1 + 1):
                self.put(left, y, z, "e")
                self.put(right, y, z, "x")
                self.put(left + 1, y, z, "k")
                self.put(right - 1, y, z, "k")
            for z in wall_z:
                self.box(left + 1, y, z, right - 1, y, z, "w")
            left, right, y = left + 1, right - 1, y + 1
        if left == right:
            self.box(left, y, z0, left, y, z1, "r")
        return y

    def gable_to_side(self, x0, x1, z0, z1, y, wall_x):
        front, back = z0, z1
        while front < back:
            self.box(x0, y, front, x1, y, front, "n")
            self.box(x0, y, back, x1, y, back, "u")
            self.box(x0, y, front + 1, x1, y, front + 1, "k")
            self.box(x0, y, back - 1, x1, y, back - 1, "k")
            for x in wall_x:
                self.box(x, y, front + 1, x, y, back - 1, "w")
            front, back, y = front + 1, back - 1, y + 1
        if front == back:
            self.box(x0, y, front, x1, y, front, "r")
        return y

    def stairs(self, x, y, z, steps):
        """Steps up to the back, with the hole in the ceiling above them."""
        for i in range(steps):
            self.put(x, y + i, z + i, "m")
            for up in range(1, 4):
                self.put(x, y + i + up, z + i, ".")

    def write(self, folder, name, note, purpose, weight=1, inhabited=False, square=False, loot=None, styles=True, slope=0, sunk=0):
        while self.h > 1 and all(c in " ." for row in self.cells[-1] for c in row):
            self.cells.pop()
            self.h -= 1
        used = {c for layer in self.cells for row in layer for c in row if c not in " ."}

        def named(style):
            return {k: v for k, v in blocks_of(style).items() if k in used}

        base = named(STYLES[None][1])
        head = {"weight": weight, "city": purpose}
        if inhabited:
            head["inhabited"] = True
        if square:
            head["square"] = True
        if slope:
            head["slope"] = slope
        if sunk:
            head["sunk"] = sunk
        if styles:
            head["biomes"] = STYLES[None][0]
        head["foundation"] = f"core:{STYLES[None][1]['s']}"
        head["blocks"] = base
        if styles:
            head["variants"] = {}
            for key, (biomes, style) in STYLES.items():
                if key is None:
                    continue
                other = {k: v for k, v in named(style).items() if base[k] != v}
                head["variants"][key] = {"biomes": biomes, "foundation": f"core:{style['s']}", "blocks": other}
        if loot:
            head["loot"] = [{"block": f"core:{b}", "count": n, "chance": c} for b, n, c in loot]
        lines = [f"// {note} Written by tools/structures/build_city.py.", "{"]
        lines += [f"  {json.dumps(k)}: {json.dumps(v)}," for k, v in head.items() if k not in ("blocks", "variants", "loot")]
        for key in ("blocks", "variants", "loot"):
            if key in head:
                text = json.dumps(head[key], indent=2).replace("\n", "\n  ")
                lines.append(f"  {json.dumps(key)}: {text},")
        layers = ",\n".join("    [\n" + ",\n".join(f'      "{"".join(row)}"' for row in layer) + "\n    ]" for layer in self.cells)
        lines += ['  "layers": [', layers, "  ]", "}", ""]
        (folder / f"{name}.json").write_text("\n".join(lines), encoding="utf-8")


STOREY = 4
HOME = [("bread", 3, 0.6), ("apple", 4, 0.5), ("wool", 3, 0.4), ("glass", 4, 0.3), ("iron_ingot", 2, 0.25)]


def shell(w, d, storeys, extra, stone=1):
    """Walls, posts, floors and stairs of a house that starts in the second row; the first belongs to the upper floors and the step."""
    b = Building(w, d, storeys * STOREY + 1 + extra)
    b.box(0, 0, 0, w - 1, 0, d - 1, "f")
    b.walls(0, 0, 1, w - 1, 0, d - 1, "s")
    b.box(0, 0, 0, w - 1, 0, 0, " ")
    b.put(w // 2, 0, 0, "s")
    for s in range(storeys):
        y = s * STOREY + 1
        front = 1 if s == 0 else 0  # The upper floors stand out over the street.
        b.walls(0, y, front, w - 1, y + 2, d - 1, "s" if s < stone else "w", "s" if s < stone else "p")
        b.box(0, y + 3, front if s else 0, w - 1, y + 3, d - 1, "f")
        b.walls(0, y + 3, 0, w - 1, y + 3, d - 1, "p")
        for x in range(2, w - 1, 2 if w < 9 else 3):
            if s == 0 and abs(x - w // 2) <= 1:
                continue
            b.box(x, y + 1, front, x, y + 1 + (s > 0), front, "g")
        for x in range(2, w - 2, 3):
            b.put(x, y + 1, d - 1, "g")
        if s:  # Neighbours may hide them, but the last house of a row shows its side.
            for z in (d // 2 - 2, d // 2 + 2):
                b.put(0, y + 1, z, "g")
                b.put(w - 1, y + 1, z, "g")
        b.put(w // 2, y + 2, d // 2 + 1, "l")
        if s + 1 < storeys:
            b.stairs(1 if s % 2 == 0 else w - 2, y, 4, STOREY)
    b.put(w // 2, 1, 1, "d")
    b.put(w // 2, 2, 1, "d")
    return b


def beds(b, y, places):
    for x, z in places:
        b.put(x, y, z, "b")


def houses(folder):
    def narrow(name, d, storeys, weight, lived):
        w = 7
        b = shell(w, d, storeys, 6)
        b.gable_to_front(0, w - 1, 0, d - 1, storeys * STOREY + 1, (0, d - 1))
        b.put(w // 2, storeys * STOREY + 2, 0, "g")
        b.put(w - 2, 1, d - 2, "t")
        b.put(w - 2, 1, d - 3, "S")
        beds(b, STOREY + 1, [(w - 2 if storeys == 2 else 1, d - 2)])
        b.write(folder, name, f"A narrow town house with its gable to the street, {storeys} storeys.", "house", weight, lived, loot=HOME)

    narrow("city_house_narrow", 11, 2, 3, True)
    narrow("city_house_tall", 12, 3, 3, False)

    b = shell(9, 11, 2, 7)
    b.gable_to_side(0, 8, 0, 10, 2 * STOREY + 1, (0, 8))
    b.box(7, 2 * STOREY + 1, 8, 7, 2 * STOREY + 6, 8, "s")
    b.put(7, 1, 9, "t")
    b.put(7, 1, 8, "S")
    b.put(4, 1, 8, "h")
    beds(b, STOREY + 1, [(7, 9), (7, 7)])
    b.write(folder, "city_house_wide", "A town house with its roof along the street.", "house", 3, True, loot=HOME)

    b = shell(11, 12, 3, 8, stone=1)
    b.gable_to_side(0, 10, 0, 11, 3 * STOREY + 1, (0, 10))
    for x in (3, 7):  # Dormers.
        b.put(x, 3 * STOREY + 2, 1, "g")
        b.put(x, 3 * STOREY + 3, 1, "r")
    b.put(9, 1, 10, "t")
    b.put(8, 1, 10, "t")
    b.box(3, 1, 8, 7, 1, 8, "h")
    beds(b, 2 * STOREY + 1, [(1, 10), (1, 8)])
    b.write(folder, "city_house_merchant", "The large house of a merchant.", "house", 1.5, False,
            loot=[("iron_ingot", 4, 0.6), ("bread", 4, 0.6), ("honey_cake", 1, 0.3), ("diamond", 1, 0.08), ("wool", 6, 0.5)])

    b = shell(15, 12, 2, 8, stone=1)
    b.gable_to_side(0, 14, 0, 11, 2 * STOREY + 1, (0, 14))
    for x in (4, 10):
        b.box(x, 1, 8, x + 1, 1, 8, "h")
        b.put(x, 3, 5, "l")
    b.box(12, 1, 7, 12, 1, 10, "f")
    b.put(13, 1, 10, "S")
    b.put(13, 1, 8, "t")
    beds(b, STOREY + 1, [(x, 10) for x in (3, 6, 9, 12)])
    b.put(9, 3, 0, "l")  # Light over the way in.
    b.put(5, 3, 0, "l")
    b.write(folder, "city_inn", "An inn: a taproom below, beds above.", "inn", 1, True,
            loot=[("stew", 1, 0.5), ("bread", 5, 0.7), ("apple_pie", 1, 0.4), ("cooked_fish", 2, 0.5)])


def store(folder):
    w, d = 11, 13
    b = Building(w, d, 16)
    b.box(0, 0, 0, w - 1, 0, d - 1, "s")
    b.box(0, 0, 0, w - 1, 0, 0, " ")
    b.walls(0, 1, 1, w - 1, 5, d - 1, "s", "p")
    b.box(4, 1, 1, 6, 3, 1, ".")
    b.box(3, 1, 1, 3, 4, 1, "p")
    b.box(7, 1, 1, 7, 4, 1, "p")
    b.box(4, 4, 1, 6, 4, 1, "p")
    b.box(0, 5, 1, w - 1, 5, d - 1, "f")
    b.walls(0, 5, 1, w - 1, 5, d - 1, "p")
    b.walls(0, 6, 1, w - 1, 8, d - 1, "w", "p")
    b.box(5, 6, 1, 5, 7, 1, ".")  # Hatch with a beam to pull things up.
    b.box(5, 9, 0, 5, 9, 2, "p")
    for z in (4, 7, 10):
        b.put(0, 3, z, "i")
        b.put(w - 1, 3, z, "i")
    b.gable_to_front(0, w - 1, 1, d - 1, 9, (1, d - 1))
    b.put(5, 9, 0, "p")
    for z in (5, 7, 9, 11):
        b.put(1, 1, z, "t" if z != 7 else "y")
        b.put(w - 2, 1, z, "y" if z != 7 else "t")
    b.box(w - 2, 2, 9, w - 2, 2, 11, "y")
    b.put(5, 4, 6, "l")
    b.stairs(3, 1, 6, 5)
    b.write(folder, "city_store", "A storehouse with a wide gate and a beam for the hoist.", "store", 1,
            loot=[("wheat", 12, 0.7), ("wood_planks", 24, 0.6), ("stone_bricks", 24, 0.5), ("coal_ore", 8, 0.5), ("potato", 8, 0.6), ("iron_ore", 6, 0.4)])


def workshop(folder):
    w, d = 9, 12
    b = Building(w, d, 16)
    b.box(0, 0, 0, w - 1, 0, d - 1, "s")
    b.box(0, 0, 0, w - 1, 0, 0, " ")
    b.walls(0, 1, 1, w - 1, 3, d - 1, "s", "p")
    # Open to the street on both sides of the door, behind low walls.
    b.box(1, 2, 1, 2, 2, 1, ".")
    b.box(6, 2, 1, 7, 2, 1, ".")
    b.put(4, 1, 1, "d")
    b.put(4, 2, 1, "d")
    b.box(0, 4, 0, w - 1, 4, d - 1, "f")
    b.walls(0, 4, 0, w - 1, 4, d - 1, "p")
    b.walls(0, 5, 0, w - 1, 7, d - 1, "w", "p")
    for x in (2, 6):
        b.box(x, 6, 0, x, 7, 0, "g")
        b.put(x, 6, d - 1, "g")
    b.gable_to_side(0, w - 1, 0, d - 1, 8, (0, w - 1))
    b.box(7, 1, 9, 7, 13, 9, "s")  # Chimney.
    b.put(6, 1, 9, "F")
    b.put(7, 1, 8, "F")
    b.put(2, 1, 9, "W")
    b.put(3, 1, 10, "t")
    b.put(5, 1, 6, "y")
    b.put(4, 3, 6, "l")
    b.stairs(1, 1, 4, 4)
    b.put(4, 7, 6, "l")
    b.box(1, 8, 6, w - 2, 8, 6, "p")  # The beam it hangs from.
    beds(b, 5, [(6, 5)])
    b.write(folder, "city_workshop", "A smith's workshop, open to the street, with rooms above.", "workshop", 1.5, True,
            loot=[("iron_ingot", 5, 0.7), ("charcoal", 8, 0.6), ("iron_pickaxe", 1, 0.2), ("iron_axe", 1, 0.2), ("iron_shovel", 1, 0.2)])


def hall(folder):
    w, d = 19, 14
    b = Building(w, d, 30)
    b.box(0, 0, 0, w - 1, 0, d - 1, "c")
    # An arcade below, the council's room above it.
    b.walls(0, 1, 3, w - 1, 4, d - 1, "s", "p")
    for x in range(0, w, 3):
        b.box(x, 1, 0, x, 4, 0, "s")
    b.box(0, 5, 0, w - 1, 5, d - 1, "f")
    b.walls(0, 5, 0, w - 1, 5, d - 1, "s")
    b.walls(0, 6, 0, w - 1, 9, d - 1, "w", "p")
    for x in range(2, w - 1, 2):
        if x != 9 and x != 8 and x != 10:
            b.box(x, 7, 0, x, 8, 0, "g")
        b.box(x, 7, d - 1, x, 8, d - 1, "g")
    for x in (3, 5, 13, 15):
        b.box(x, 2, 3, x, 3, 3, "g")
    b.box(6, 6, 0, 6, 9, 0, "p")
    b.box(12, 6, 0, 12, 9, 0, "p")
    b.gable_to_side(0, w - 1, 0, d - 1, 10, (0, w - 1))
    # The tower stands over the middle of the front.
    b.walls(7, 6, 0, 11, 20, 4, "s")
    b.box(8, 10, 1, 10, 19, 3, ".")
    b.box(8, 7, 0, 10, 8, 0, "g")
    for y in (12, 13):
        b.put(9, y, 0, "g")
    b.box(8, 17, 0, 10, 18, 0, ".")
    b.box(8, 17, 4, 10, 18, 4, ".")
    b.box(7, 17, 1, 7, 18, 3, ".")
    b.box(11, 17, 1, 11, 18, 3, ".")
    b.box(7, 16, 0, 11, 16, 4, "f")
    b.put(9, 19, 2, "L")
    b.gable_to_front(7, 11, 0, 4, 21, (0, 4))
    b.box(8, 6, 4, 10, 8, 4, ".")
    b.put(9, 1, 3, "d")
    b.put(9, 2, 3, "d")
    b.box(5, 1, 9, 13, 1, 9, "h")
    for x in (4, 9, 14):
        b.put(x, 4, 8, "l")
        b.put(x, 9, 8, "l")
    b.box(1, 10, 8, w - 2, 10, 8, "p")  # The beam the upper ones hang from.
    b.stairs(1, 1, 5, 5)
    b.box(6, 6, 9, 12, 6, 9, "h")
    b.put(16, 1, 12, "t")
    b.put(16, 6, 12, "t")
    b.put(9, 4, 1, "l")
    b.write(folder, "city_hall", "The town hall: an arcade, the council's room and a tower.", "hall", slope=2,
            loot=[("map", 1, 0.5), ("diamond", 2, 0.3), ("iron_ingot", 6, 0.6), ("ink", 2, 0.6), ("honey_cake", 1, 0.5)])


def temple(folder):
    w, d = 13, 24
    b = Building(w, d, 32)
    b.box(0, 0, 0, w - 1, 0, d - 1, "c")
    b.box(0, 0, 0, 2, 0, 5, " ")
    b.box(10, 0, 0, 12, 0, 5, " ")
    # The nave.
    b.walls(1, 1, 6, 11, 8, d - 1, "s", "s")
    for z in range(8, d - 1, 3):
        b.box(1, 3, z, 1, 6, z, "g")
        b.box(11, 3, z, 11, 6, z, "g")
        b.box(0, 1, z + 1, 0, 6, z + 1, "s")  # Buttresses.
        b.box(12, 1, z + 1, 12, 6, z + 1, "s")
    b.gable_to_front(1, 11, 6, d - 1, 9, (6, d - 1), eaves=1)
    b.box(5, 3, d - 1, 7, 7, d - 1, "g")
    # The tower in front of it.
    b.walls(3, 1, 0, 9, 22, 6, "s")
    b.box(4, 1, 6, 8, 4, 6, ".")
    b.put(6, 1, 0, "d")
    b.put(6, 2, 0, "d")
    b.box(5, 5, 0, 7, 8, 0, "g")
    b.box(4, 11, 1, 8, 11, 5, "f")
    b.box(4, 18, 1, 8, 18, 5, "f")
    for lo in (12, 19):
        for x in (5, 7):
            b.box(x, lo + 1, 0, x, lo + 2, 0, "." if lo == 19 else "g")
            b.box(x, lo + 1, 6, x, lo + 2, 6, "." if lo == 19 else "g")
        for z in (2, 4):
            b.box(3, lo + 1, z, 3, lo + 2, z, "." if lo == 19 else "g")
            b.box(9, lo + 1, z, 9, lo + 2, z, "." if lo == 19 else "g")
    b.put(6, 21, 3, "L")
    # A pointed roof: ever smaller rings.
    for i in range(4):
        y = 23 + 2 * i
        b.walls(3 + i, y, i, 9 - i, y + 1, 6 - i, "f")
        b.box(3 + i, y, i, 9 - i, y, i, "n")
        b.box(3 + i, y, 6 - i, 9 - i, y, 6 - i, "u")
        for z in range(i + 1, 6 - i):
            b.put(3 + i, y, z, "e")
            b.put(9 - i, y, z, "x")
        if i < 3:
            b.walls(4 + i, y + 1, i + 1, 8 - i, y + 1, 5 - i, "f")
            b.box(3 + i, y + 1, i, 9 - i, y + 1, i, ".")
            b.box(3 + i, y + 1, 6 - i, 9 - i, y + 1, 6 - i, ".")
            b.box(3 + i, y + 1, i, 3 + i, y + 1, 6 - i, ".")
            b.box(9 - i, y + 1, i, 9 - i, y + 1, 6 - i, ".")
            b.walls(4 + i, y + 1, i + 1, 8 - i, y + 1, 5 - i, "f")
        else:
            b.put(6, y, 3, "L")
            b.put(6, y + 1, 3, ".")
    for z in range(10, 19, 2):  # Benches on both sides of the way to the altar.
        b.box(3, 1, z, 4, 1, z, "h")
        b.box(8, 1, z, 9, 1, z, "h")
    b.box(5, 1, 21, 7, 1, 21, "s")
    b.put(6, 2, 21, "L")
    for z in (10, 15, 20):
        b.put(6, 7, z, "l")
        b.put(6, 8, z, "p")
    b.put(6, 10, 3, "l")
    b.write(folder, "city_temple", "A temple with a tall tower and coloured light in its nave.", "temple", slope=2)


def keep(folder):
    w = 13
    b = Building(w, w, 26)
    b.box(0, 0, 0, w - 1, 0, w - 1, "s")
    b.walls(0, 1, 0, w - 1, 15, w - 1, "s")
    for y in (5, 10, 15):
        b.box(1, y, 1, w - 2, y, w - 2, "f")
    for y in (7, 12):
        for a in (3, 6, 9):
            for x, z in ((a, 0), (a, w - 1), (0, a), (w - 1, a)):
                b.box(x, y, z, x, y + 1, z, "i")
    b.put(6, 1, 0, "d")
    b.put(6, 2, 0, "d")
    for a in range(0, w, 2):
        for x, z in ((a, 0), (a, w - 1), (0, a), (w - 1, a)):
            b.put(x, 16, z, "s")
            b.put(x, 17, z, "H")
    for x in (0, w - 3):  # Turrets at the corners.
        for z in (0, w - 3):
            b.box(x, 16, z, x + 2, 19, z + 2, "s")
            b.box(x, 20, z, x + 2, 20, z + 2, "f")
            b.box(x, 20, z, x + 2, 20, z, "n")
            b.box(x, 20, z + 2, x + 2, 20, z + 2, "u")
            b.box(x, 21, z + 1, x + 2, 21, z + 1, "r")
    b.stairs(1, 1, 4, 5)
    b.stairs(w - 2, 6, 4, 5)
    b.stairs(1, 11, 4, 5)
    for y in (4, 9, 14):
        b.put(6, y, 6, "l")
    beds(b, 6, [(3, 10), (5, 10), (7, 10), (9, 10)])
    b.box(4, 1, 8, 8, 1, 8, "h")
    b.put(10, 1, 11, "t")
    b.put(9, 1, 11, "t")
    b.write(folder, "city_keep", "The keep of the city's guard.", "keep", slope=2,
            loot=[("iron_axe", 1, 0.4), ("iron_ingot", 6, 0.7), ("bread", 6, 0.8), ("diamond", 1, 0.2)])


def small(folder):
    b = Building(5, 4, 5)
    b.box(0, 0, 0, 4, 0, 3, "c")
    for x in (0, 4):
        for z in (0, 3):
            b.box(x, 1, z, x, 2, z, "p")
    b.box(1, 1, 0, 3, 1, 0, "f")
    b.box(0, 3, 0, 4, 3, 3, "a")
    b.box(0, 3, 0, 4, 3, 0, "A")
    b.put(1, 1, 3, "y")
    b.put(3, 1, 3, "t")
    b.put(1, 2, 0, "j")
    b.write(folder, "city_stall", "A stall of the market under a striped awning.", "stall",
            loot=[("apple", 6, 0.6), ("bread", 3, 0.5), ("carrot", 6, 0.5), ("berries", 6, 0.5), ("egg", 3, 0.3), ("fish", 2, 0.3)])

    b = Building(7, 7, 6)
    b.box(0, 0, 0, 6, 0, 6, "c")
    b.walls(1, 1, 1, 5, 1, 5, "s")
    b.box(2, 1, 2, 4, 1, 4, "q")
    for x in (0, 1, 5, 6):
        for z in (0, 1, 5, 6):
            if x in (0, 6) or z in (0, 6):
                b.put(x, 1, z, ".")
    b.box(3, 1, 3, 3, 3, 3, "s")
    b.put(3, 4, 3, "L")
    b.write(folder, "city_fountain", "The fountain in the middle of the market.", "fountain", square=True)

    b = Building(1, 1, 5)
    b.put(0, 0, 0, "s")
    b.box(0, 1, 0, 0, 3, 0, "p")
    b.put(0, 4, 0, "L")
    b.write(folder, "city_lamp", "A street lamp.", "lamp")


def defences(folder):
    # The wall is a pattern: the game repeats it along its x axis. The front looks out of the city.
    b = Building(4, 4, 11)
    b.box(0, 0, 0, 3, 7, 3, "s")
    b.box(0, 8, 0, 1, 8, 0, "s")
    b.box(0, 9, 0, 1, 9, 0, "H")
    b.box(0, 8, 3, 3, 8, 3, "H")
    b.write(folder, "city_wall", "A piece of the city wall, repeated as far as the wall goes.", "wall", slope=3)

    w = 8
    b = Building(w, w, 20)
    b.box(0, 0, 0, w - 1, 0, w - 1, "s")
    b.walls(0, 1, 0, w - 1, 11, w - 1, "s")
    b.box(1, 11, 1, w - 2, 11, w - 2, "f")
    for x in (0, 1, 3, 4, 6, 7):
        for z in (0, 1, 3, 4, 6, 7):
            if x in (0, 7) or z in (0, 7):
                b.box(x, 12, z, x, 13, z, "s")
    for a in (3, 4):  # Arrow slits, and lamps under the roof.
        for x, z in ((a, 0), (a, 7), (0, a), (7, a)):
            b.box(x, 5, z, x, 6, z, "i")
    b.gable_to_side(0, w - 1, 0, w - 1, 14, (0, w - 1))
    b.put(3, 13, 3, "l")
    b.box(1, 14, 3, w - 2, 14, 3, "p")
    b.write(folder, "city_tower", "A tower of the city wall.", "tower", slope=3)

    w, d = 12, 6
    b = Building(w, d, 20)
    b.box(0, 0, 0, w - 1, 0, d - 1, "s")
    b.box(3, 0, 0, 8, 0, d - 1, " ")
    b.box(0, 1, 0, w - 1, 11, d - 1, "s")
    b.box(3, 1, 0, 8, 5, d - 1, ".")
    b.box(4, 6, 0, 7, 6, d - 1, ".")
    b.box(1, 7, 1, w - 2, 10, d - 2, ".")
    b.box(4, 6, 1, 7, 6, 1, "i")  # The raised portcullis.
    for x in (4, 7):
        b.box(x, 8, 0, x, 9, 0, "i")
        b.box(x, 8, d - 1, x, 9, d - 1, "i")
    for x0 in (0, w - 3):  # Two turrets.
        b.box(x0, 12, 0, x0 + 2, 14, d - 1, "s")
        b.gable_to_side(x0, x0 + 2, 0, d - 1, 15, (x0, x0 + 2))
    for x in range(4, 8, 2):
        b.put(x, 12, 0, "s")
        b.put(x, 12, d - 1, "s")
    b.put(3, 4, 3, "l")
    b.put(8, 4, 3, "l")
    b.write(folder, "city_gate", "A gate in the city wall, between two turrets.", "gate", slope=3)


def harbour(folder):
    # The deck lies on the water; the lowest layers are its piles. The front is the end out there.
    w, d, deck = 9, 16, 4
    b = Building(w, d, deck + 4)
    b.box(0, 0, 0, w - 1, deck, d - 1, " ")
    b.box(0, deck, 0, w - 1, deck, 3, "f")
    b.box(2, deck, 4, 6, deck, d - 1, "f")
    for x, z in ((0, 0), (8, 0), (0, 3), (8, 3), (2, 7), (6, 7), (2, 11), (6, 11)):
        b.box(x, 0, z, x, deck + 1, z, "p")
    for x, z in ((0, 0), (8, 0), (2, 7), (6, 11)):
        b.put(x, deck + 2, z, "l")
    b.box(7, deck + 1, 1, 8, deck + 1, 1, "y")
    b.put(7, deck + 1, 2, "t")
    b.write(folder, "city_pier", "A pier where a street ends at the water.", "pier", sunk=deck,
            loot=[("fish", 4, 0.7), ("fishing_rod", 1, 0.3), ("wood_planks", 12, 0.5)])

    w, d = 5, 13
    b = Building(w, d, 13)
    b.box(0, 0, 0, w - 1, 1, d - 1, " ")
    for z in range(d):
        half = (0, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 1)[z]
        for x in range(2 - half, 3 + half):
            inner = half == 2 and 0 < x < 4 and z < d - 1
            b.put(x, 0, z, "f" if half else " ")
            b.put(x, 1, z, "f" if not inner else "h")
            if not inner:
                b.put(x, 2, z, "h" if z not in (0, 1, d - 1) else "f")
    b.box(2, 1, 6, 2, 11, 6, "y")
    b.box(0, 5, 5, 4, 9, 5, "o")
    b.box(0, 10, 6, 4, 10, 6, "p")
    b.put(2, 3, d - 2, "l")
    b.put(2, 2, d - 2, "f")
    b.put(1, 2, 9, "t")
    b.write(folder, "city_boat", "A small sailing boat, moored beside a pier.", "boat", sunk=1, loot=[("fish", 3, 0.6), ("wool", 4, 0.4), ("apple", 4, 0.4)])


def main():
    folder = Path(sys.argv[1]) if len(sys.argv) > 1 else FOLDER
    folder.mkdir(parents=True, exist_ok=True)
    for build in (houses, store, workshop, hall, temple, keep, small, defences, harbour):
        build(folder)


if __name__ == "__main__":
    main()
