"""Builds the PSX-style character meshes (player and NPCs) as .glb files.

Run headless from the repository root:

    blender -b --python tools/characters/build_characters.py -- [names...]

Each character is one closed, welded low-poly mesh (about 800 to 1,500 triangles) made with
Blender's Skin modifier from a graph of joints, smoothed and decimated. Details such as eyes,
brows, lips, beards, hair strands, clothing folds and ambient occlusion are painted into one
256x256 texture (no geometry). The texture is painted procedurally: every texel is mapped back
to its point on the body, and the paint functions in each spec decide its colour from that point.

Model space (as in docs/characters.md): +Y up, +Z forward, +X is the character's left,
1 unit = 1 block, feet at the origin. Blender space is (x, -z, y); the glTF exporter turns it
back. Bone names must match the part names that the character's clips animate.

Files: common.py (coordinates, paint helpers, joint graphs), pipeline.py (spec -> .glb) and
specs/<name>.py, one per character with a <name>_spec() function. To add a character, add a spec
module and list it in SPECS below.
"""

import importlib
import os
import sys

# Blender runs this file as a script, so make its folder importable for common, pipeline and specs.
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from pipeline import build  # noqa: E402

SPECS = ["player", "villager", "critter", "witch", "jester", "vampire", "official", "cow", "chicken", "sheep",
         # Giants (docs/giants.md)
         "giant_spider", "giant_knight"]


def spec(name):
    return getattr(importlib.import_module("specs." + name), name + "_spec")()


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for name in args or SPECS:
        build(spec(name))
