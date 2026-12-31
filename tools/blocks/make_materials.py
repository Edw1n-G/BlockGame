#!/usr/bin/env python3
"""Turns materials of ambientCG (https://ambientcg.com, CC0) into block textures with normal, height and specular maps.

    python3 tools/blocks/make_materials.py DOWNLOADS [--fetch] [--only stone,dirt] [--content EdwinCraft/Content/Core]

DOWNLOADS is a folder outside the repository with the 1K-JPG archives; --fetch loads those that are missing. What becomes
of which material is in materials.json. Everything is scaled down to the size of the game's textures (32x32). The colours
are moved towards those of the texture painted before (tools/blocks/painted), so the world keeps its palette. A recipe with
"layout" keeps the painted stones or boards, one with "over" what was painted on another texture. To change a painted
texture, change it there and run this again.
"""
import argparse, io, json, os, re, urllib.request, zipfile
import numpy as np
from PIL import Image

SIZE = 32
HUE = 0.6  # Share of the differences in colour that stays; the rest is only brighter and darker.
DEEPEST = 4.0  # Texels: an eighth of a block, see block_relief.glsl.
HERE = os.path.dirname(os.path.abspath(__file__))
MOST_BYTES = 200_000_000


def archive(folder, asset, fetch):
    """The path of an archive, which is loaded first if it is missing."""
    if not re.fullmatch(r"[A-Za-z0-9]+", asset): raise SystemExit(f"No name of a material: {asset}")
    path = os.path.join(folder, f"{asset}_1K-JPG.zip")
    if not os.path.exists(path):
        if not fetch: raise SystemExit(f"{path} is missing; load it with --fetch")
        request = urllib.request.Request(f"https://ambientcg.com/get?file={asset}_1K-JPG.zip", headers={"User-Agent": "Mozilla/5.0 (texture tool)"})
        with urllib.request.urlopen(request, timeout=60) as answer: data = answer.read(MOST_BYTES)
        with open(path, "wb") as file: file.write(data)
    return path


def pictures(path):
    """The maps in an archive by kind, 0..1, read without unpacking it to disk. The first row is the top one."""
    found = {}
    with zipfile.ZipFile(path) as pack:
        for info in pack.infolist():
            kind = re.search(r"_(Color|NormalGL|Displacement|Roughness|Metalness|AmbientOcclusion)\.(jpg|png)$", info.filename)
            if not kind or info.file_size > MOST_BYTES: continue
            picture = Image.open(io.BytesIO(pack.read(info)))
            if picture.mode in ("I;16", "I"): values = np.asarray(picture).astype(np.float64)[..., None].repeat(3, 2) / 65535
            else: values = np.asarray(picture.convert("RGB")).astype(np.float64) / 255
            found[kind[1]] = values
    if "Color" not in found: raise SystemExit(f"{path} has no colours")
    return found


def part(picture, share, at):
    """A square part of a picture, a share of its side long, whose edges are blended so that it still repeats."""
    side = min(picture.shape[:2])
    if share >= 1: return picture[:side, :side]
    size = int(side * share)
    seam = max(size // 6, 1)
    y, x = (int(side * a) for a in at[::-1])
    cut = np.take(np.take(picture, np.arange(y, y + size + seam) % picture.shape[0], 0), np.arange(x, x + size + seam) % picture.shape[1], 1)
    fade = np.linspace(0, 1, seam)[:, None, None]
    cut[:seam] = cut[:seam] * fade + cut[size:size + seam] * (1 - fade)
    fade = fade.transpose(1, 0, 2)
    cut[:, :seam] = cut[:, :seam] * fade + cut[:, size:size + seam] * (1 - fade)
    return cut[:size, :size]


def shrink(picture, size=SIZE):
    """The average of the area under each texel."""
    planes = [np.asarray(Image.fromarray(picture[..., c].astype(np.float32)).resize((size, size), Image.BOX)) for c in range(picture.shape[2])]
    return np.stack(planes, 2).astype(np.float64)


def sharper(picture, amount):
    """Small pictures of large ones look washed out: lifts each texel away from its neighbours."""
    around = sum(np.roll(picture, (y, x), (0, 1)) for y in (-1, 0, 1) for x in (-1, 0, 1)) / 9
    return picture + amount * (picture - around)


def in_palette(color, target, contrast, keep, hue=HUE):
    """Gives the picture the mean colour the texture had and a set contrast; keep is the share of its own colour left."""
    mean = color.reshape(-1, 3).mean(0)
    color = (color - mean) * min(contrast / max(brightness(color).std(), 1e-4), 4.0)
    # Brighter and darker, but hardly more colourful.
    color = hue * color + (1 - hue) * brightness(color)[..., None]
    base = target * (1 - keep) + mean * keep
    return np.clip(base * (1 + color / max(brightness(base), 0.05)), 0, 1)


def brightness(color): return (color * (0.3, 0.59, 0.11)).sum(-1)


def painted(name):
    """The texture as it was painted before, 0..1."""
    return np.asarray(Image.open(os.path.join(HERE, "painted", f"{name}.png")).convert("RGB")).astype(np.float64) / 255


def spread(values, low, high):
    """Stretches the values so that these percentiles become 0 and 1."""
    low, high = np.percentile(values, low), np.percentile(values, high)
    return np.clip((values - low) / max(high - low, 1e-4), 0, 1)


def slopes(height):
    """The normal map of a height in texels. The first row is the top one, and green points up."""
    x = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) / 2
    y = (np.roll(height, 1, 0) - np.roll(height, -1, 0)) / 2
    return np.stack([-x, -y, np.ones_like(x)], 2)


def make(name, recipes, downloads, fetch):
    """Colour, normal (-1..1), depth in texels, smoothness and metal of a texture."""
    recipe = recipes[name]
    if "over" in recipe: return laid_over(name, recipe, *(make(part, recipes, downloads, fetch) for part in recipe["over"]))
    maps = pictures(archive(downloads, recipe["asset"], fetch))
    share, at = recipe.get("part", 1), recipe.get("at", (0, 0))
    small = {kind: shrink(part(picture, share, at)) for kind, picture in maps.items()}
    before = painted(name)
    if recipe.get("upright"):
        # A quarter turn to the left, for boards that stand; what a normal leans to turns with it.
        small = {kind: np.rot90(picture).copy() for kind, picture in small.items()}
        if "NormalGL" in small: small["NormalGL"] = np.stack([1 - small["NormalGL"][..., 1], small["NormalGL"][..., 0], small["NormalGL"][..., 2]], 2)

    color = sharper(small["Color"], recipe.get("sharpen", 0.6))
    if "AmbientOcclusion" in small: color = color * (0.4 + 0.6 * small["AmbientOcclusion"])
    normal = small.get("NormalGL", np.full((SIZE, SIZE, 3), (0.5, 0.5, 1.0))) * 2 - 1
    normal[..., :2] *= recipe.get("bumps", 1.5)
    normal /= np.maximum(normal[..., 2:], 0.2)
    deep, steps = min(recipe.get("depth", 1.5), DEEPEST), recipe.get("steps", 5)
    height = spread(small["Displacement"][..., 0], 2, 85) if "Displacement" in small else np.ones((SIZE, SIZE))
    if "layout" in recipe:
        # The painted stones or boards stay where they are, and the material is what they are made of.
        grain = in_palette(color, np.ones(3) * 0.5, recipe.get("contrast", 0.05), 0, recipe.get("hue", HUE)) / 0.5
        color = np.clip(before * grain, 0, 1)
        faces = spread(brightness(before), *recipe.get("between", (4, 35)))
        if recipe["layout"] == "light joints": faces = spread(-brightness(before), *recipe.get("between", (4, 35)))
        elif recipe["layout"] == "flat": faces = np.ones_like(faces)
        height = faces * (1 - recipe.get("grain", 0.2) * (1 - height))
    else: color = in_palette(color, before.reshape(-1, 3).mean(0), recipe.get("contrast", 0.08), recipe.get("keep", 0.2), recipe.get("hue", HUE))
    # The panes and the handle of a door stay as painted: what is blue, and what is grey.
    blue = before[..., 2] - before[..., 0]
    glass = (blue > 0.1) & ("glass" in recipe)
    iron = (blue >= 0) & (blue <= 0.1) & ("iron" in recipe)
    color[glass | iron] = before[glass | iron]
    height[iron] = 1
    height[glass] = 1 - 1 / deep  # A texel behind the frame.
    # Whole steps: neighbours of nearly the same height become one surface instead of many small columns.
    depth = deep * (1 - np.round(height * steps) / steps)
    if "layout" in recipe: normal[..., :2] += slopes(-depth)[..., :2] * 0.7

    smooth = np.clip((1 - small["Roughness"][..., 0]) * recipe.get("smooth", 0.35), 0, 1) if "Roughness" in small else np.zeros((SIZE, SIZE))
    metal = small["Metalness"][..., 0] if "Metalness" in small else np.zeros((SIZE, SIZE))
    normal[glass | iron] = (0, 0, 1)
    smooth[iron], metal[iron] = recipe.get("iron", 0), 1
    smooth[glass], metal[glass] = recipe.get("glass", 0), 0
    return color, normal / np.linalg.norm(normal, axis=2, keepdims=True), depth, smooth, metal


def laid_over(name, recipe, below, above=None):
    """What was painted on another texture (ore in stone, grass over earth) on top of that texture's material."""
    picture, ground = painted(name), painted(recipe["over"][0])
    if "rows" in recipe:
        # Grass hangs down as far as it is painted.
        there = np.abs(picture - ground).max(2) > recipe.get("differs", 0.12)
        there[recipe["rows"]:] = False
    else: there = np.abs(picture - ground).max(2) > recipe.get("differs", 0.12)
    color, normal, depth, smooth, metal = (values.copy() for values in below)
    if above:
        for to, of in zip((color, normal, smooth, metal), (above[0], above[1], above[3], above[4])): to[there] = of[there]
        depth = np.where(there, 0, np.minimum(depth + recipe.get("sunk", 1), DEEPEST))
    else:
        color[there] = picture[there]
        depth = np.where(there, 0, np.minimum(depth + recipe.get("sunk", 0.5), DEEPEST))
        smooth[there], metal[there] = recipe.get("smooth", 0.5), recipe.get("metal", 0)
    return color, normal, depth, smooth, metal


def save(path, values):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    Image.fromarray(np.round(np.clip(values, 0, 1) * 255).astype(np.uint8)).save(path, optimize=True)


def main():
    options = argparse.ArgumentParser()
    options.add_argument("downloads")
    options.add_argument("--fetch", action="store_true")
    options.add_argument("--only", default="")
    options.add_argument("--content", default=os.path.join(HERE, "../../EdwinCraft/Content/Core"))
    options.add_argument("--recipes", default=os.path.join(HERE, "materials.json"))
    options = options.parse_args()
    with open(options.recipes) as file: recipes = json.load(file)
    chosen = set(filter(None, options.only.split(",")))
    for name, recipe in recipes.items():
        if chosen and name not in chosen: continue
        color, normal, depth, smooth, metal = make(name, recipes, options.downloads, options.fetch)
        maps = {"normal": normal * 0.5 + 0.5, "height": 1 - depth / DEEPEST, "specular": np.stack([smooth, metal, np.zeros_like(metal)], 2)}
        alpha = np.ones((SIZE, SIZE, 1))
        save(f"{options.content}/Textures/{name}.png", np.concatenate([color, alpha], 2))
        for kind, values in maps.items(): save(f"{options.content}/Materials/{name}_{kind}.png", values)
        print(name, "from", recipe.get("asset") or " and ".join(recipe["over"]))


if __name__ == "__main__": main()
