# Blocks as 3D models

A block can be a 3D model instead of a cube: a plant, a lantern, a torch. It takes a model file and one line in the block file, no code. Mods do the same in their own folders.

## In short

1. Save the model as `Content/<Namespace>/Models/<name>.glb` (binary glTF, as Blender and Blockbench export it).
2. Name it in the block file:

   ```json
   {
     "name": "Torch",
     "tags": ["tag:block"],
     "properties": {
       "model": { "mesh": "core:torch" },
       "lightEmission": 12,
       "hardness": 0.1,
       "isSolid": false,
       "isTransparent": true
     },
     "textures": { "sides": "core:torch" }
   }
   ```

3. Put its pictures into `Textures`, 32x32 like all block pictures.

`textures` is still needed: far terrain (LOD1 and up), crumbs and maps show it.

| Field of `model` | Meaning |
| --- | --- |
| `mesh` | `<namespace>:<file name>` of the model |
| `turns` | `true` turns each block by a random quarter, so that a field does not look like a pattern. Leave it out for a lantern. |
| `sways` | 0 to 1, how far the top moves in the wind. Default 0. Anything above 0 is also lit like a plant, evenly from above. |

## The model

- One unit is one block. The cell reaches from (0, 0, 0) to (1, 1, 1), y is up, the middle of the floor is (0.5, 0, 0.5). A model may leave its cell by a quarter of a block. In Blender, z is up; the exporter turns it (the option "+Y Up"). Blockbench counts 16 units per block, so its glTF export has to scale by 16, and the model may have to be moved into the cell; neither program has been tried yet, the models of the game come from a script.
- The **name of a material is the block texture** it shows, such as `core:wheat_straw`. Pictures inside the file are ignored. One model can have several materials.
- Two triangles that share an edge become one quad unless they are folded by more than 40 degrees there; a quad costs the same as a single triangle.
- Texture coordinates must lie inside the picture; it does not repeat.
- A material that is double sided (in Blender: "Backface Culling" off) is seen from both sides, like a leaf. Closed shapes should be single sided, which is cheaper.
- Vertex colors darken; only the red channel counts. Use them for shade between leaves and near the ground.
- Real shapes are better than pictures with see-through texels, and look right from every side.
- What only matters from near goes on an object with `detail` in its name. It is left out beyond 16 blocks. Keep the rest simple for blocks that stand in large numbers: the crops have at most 100 quads there and 64 to 280 in all.
- All models together may have 65,536 quads; with `turns` a model counts four times.

The box one aims at, and stands on if the block is solid, is made from the size of the model: an upright box around the middle of the cell, in eighths of a block.

Models cast shadows on cards that can trace rays, with all their quads, and nothing has to be set for it. See-through texels cast shadows too. The shadow stands still when the plant sways, and plants do not shade each other.

A mistake in a file stops loading with a message that names the file; a mod with one is left out.

## The crops

`tools/blocks/build_crop_models.py` builds the models and textures of wheat, carrots and potatoes. Change it and run it again rather than editing those files. It needs Python with numpy and Pillow.

## Not there yet

- A block has one model: nothing turns it towards a wall, so a torch on a wall needs a block for each side, as doors and stairs have them.
- Nothing moves except in the wind.
- Slabs and stairs cannot be made of a block with a model.
