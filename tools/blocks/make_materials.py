#!/usr/bin/env python3
"""Turns materials of ambientCG (https://ambientcg.com, CC0) into block textures with normal, height and specular maps.

    python3 tools/blocks/make_materials.py DOWNLOADS [--fetch] [--only stone,dirt] [--content EdwinCraft/Content/Core]

DOWNLOADS is a folder outside the repository with the 1K-JPG archives; --fetch loads those that are missing. What becomes
of which material is in materials.json. Everything is scaled down to the size of the game's textures (32x32). The colours
are moved towards those the texture had before, which lie in tools/blocks/colors.json, so the world keeps its palette.
"""
import argparse, io, json, os, re, urllib.request, zipfile
import numpy as np
from PIL import Image

SIZE = 32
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


def in_palette(color, target, contrast, keep):
    """Gives the picture the mean colour the texture had and a set contrast; keep is the share of its own colour left."""
    mean = color.reshape(-1, 3).mean(0)
    light = (color * (0.3, 0.59, 0.11)).sum(2)
    color = (color - mean) * min(contrast / max(light.std(), 1e-4), 3.0)
    return np.clip(color + np.asarray(target) * (1 - keep) + mean * keep, 0, 1)


def make(name, recipe, downloads, targets, fetch):
    maps = pictures(archive(downloads, recipe["asset"], fetch))
    share, at = recipe.get("part", 1), recipe.get("at", (0, 0))
    small = {kind: shrink(part(picture, share, at)) for kind, picture in maps.items()}

    color = sharper(small["Color"], recipe.get("sharpen", 0.6))
    if "AmbientOcclusion" in small: color = color * (0.5 + 0.5 * small["AmbientOcclusion"])
    color = in_palette(color, recipe.get("color") or targets.get(name) or color.reshape(-1, 3).mean(0), recipe.get("contrast", 0.09), recipe.get("keep", 0.15))

    normal = small.get("NormalGL", np.full((SIZE, SIZE, 3), (0.5, 0.5, 1.0))) * 2 - 1
    normal[..., :2] *= recipe.get("bumps", 1.5)
    normal /= np.linalg.norm(normal, axis=2, keepdims=True)

    height = small["Displacement"][..., 0] if "Displacement" in small else np.ones((SIZE, SIZE))
    low, high = np.percentile(height, 2), np.percentile(height, 90)
    height = np.clip((height - low) / max(high - low, 1e-4), 0, 1)
    # Whole steps: neighbours of nearly the same height become one surface instead of many small columns.
    steps = recipe.get("steps", 6)
    height = 1 - min(recipe.get("depth", 1.5), DEEPEST) / DEEPEST * (1 - np.round(height * steps) / steps)

    smooth = np.clip((1 - small["Roughness"][..., 0]) * recipe.get("smooth", 1), 0, 1) if "Roughness" in small else np.zeros((SIZE, SIZE))
    metal = small["Metalness"][..., 0] if "Metalness" in small else np.zeros((SIZE, SIZE))
    return color, normal * 0.5 + 0.5, height, np.stack([smooth, metal, np.zeros_like(metal)], 2)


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
    with open(os.path.join(HERE, "colors.json")) as file: targets = json.load(file)
    chosen = set(filter(None, options.only.split(",")))
    for name, recipe in recipes.items():
        if chosen and name not in chosen: continue
        color, normal, height, specular = make(name, recipe, options.downloads, targets, options.fetch)
        alpha = np.ones((SIZE, SIZE, 1))
        save(f"{options.content}/Textures/{name}.png", np.concatenate([color, alpha], 2))
        for kind, values in (("normal", normal), ("height", height), ("specular", specular)): save(f"{options.content}/Materials/{name}_{kind}.png", values)
        print(name, "from", recipe["asset"])


if __name__ == "__main__": main()
