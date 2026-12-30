# Low-poly characters

Characters (the player's figure and NPCs) are small JSON files in `EdwinCraft/Content/Core/Characters/`.
`player.json` is the player; every other file there is an NPC kind that spawns in the world. A character is a tree of
**parts** (joints) plus **clips** that turn and move the parts over time. Its body is either

- a **skinned mesh** (`"mesh": "player.glb"`), which is what the shipped characters use, or
- a few simple **shapes** per part, written by hand (no 3D tool needed; good for quick prototypes).

## The PS1 look (shipped characters)

The shipped `player`, `villager` and `critter` follow these rules:

1. **One welded mesh.** Each character is a single closed low-poly mesh of 800 to 1,500 triangles. No loose spheres,
   cylinders or cones for joints, noses, eyes or beards: torso, shoulders, arms and hands are one continuous surface.
2. **Flat faces, details in the texture.** The head is a smooth low-poly surface. Eyes, pupils, brows, lips, beards and
   skin shading are painted into the texture, not modelled.
3. **One small pixel texture.** One UV atlas of at most 256x256 pixels, sampled with nearest-neighbour filtering and no
   mipmaps, so the pixels stay sharp and a little grainy.
4. **Baked shading.** No flat colours: clothing folds, fabric grain, muscle shading, hair strands and ambient occlusion
   are painted into the diffuse texture.
5. **Simple shading.** Gouraud (per-vertex) lighting without specular highlights, like roughness 1 and specular 0.
   Normals are smooth over the body; hard edges are only at clothing borders.

`CharacterTests` checks the shipped files for points 1 and 3 (closed mesh, triangle budget, texture size, UVs inside the atlas).

### Building the meshes

The meshes are generated with Blender (4.x, headless) by `tools/characters/build_characters.py`:

```
blender -b --python tools/characters/build_characters.py -- [player] [villager] [critter] [cow] ...
```

The script is split into `common.py` (coordinates, paint helpers, joint graphs), `pipeline.py` (skin mesh, rig, UVs,
painting, export) and `specs/<name>.py`, one module per character. With no names it builds all of them; the output is
deterministic, so rebuilding an unchanged character gives the same `.glb` bytes.

For each character the script lays out a graph of joints with radii (Blender's Skin modifier turns it into one welded
surface), subdivides, smooths and decimates it to the triangle budget, rigs it with bones named like the parts the clips
animate (automatic weights), unrolls one upright UV strip per bone (the head as a sphere so the face sits in the middle
of its island, with more texels than the body), marks hard edges where clothing meets skin or other clothing, paints the
256x256 texture texel by texel from small paint functions (face, hair, folds, seams) and bakes ambient occlusion by ray
casting against the body. It writes `<name>.glb` next to the JSON files (the painted PNG is left in `$TMPDIR` to look at).
To change a character, edit its joint graph, `deform` or `paint` function and run the script again.

Any other tool works too, as long as the `.glb` follows the rules below.

### Mesh files (`.glb`)

- One skinned mesh (parent it to an armature before exporting). Up to 4 bone influences per vertex, at most 32 bones.
- Bone names become part names, so they must match the names used in `clips`. The bone heads are the joints the parts
  turn around; bone rotations in the rest pose are ignored, so clip rotations always use the model axes below.
- Export from Blender with "+Y Up" and the character facing Blender's -Y (it then faces +Z here).
- The base colour texture is embedded (PNG). It is always drawn with nearest filtering and no mipmaps.
- `mesh` cannot be combined with `parts`: the parts come from the bones.

Comments (`//`) and trailing commas are allowed. A mistake (unknown parent, bad color, missing radius, ...) is
reported with the file name in the console and that load is skipped.

## Coordinates

- 1 unit = 1 block. The figure stands with its feet centred on the origin.
- **+Y is up, +Z is forward (where the character looks), +X is the character's left.**
- The collision body is the player's (0.6 wide, 1.8 high) unless the file has a `body` block (see "Body size"), so keep
  figures roughly that size; use `scale` to shrink or grow a whole model.

## Top level

| Key | Meaning |
| --- | --- |
| `scale` | Size factor for the whole model (default 1). |
| `walkSpeed` | NPC walking speed in blocks/s (default 1.5). |
| `smooth` | Default shading for all shapes (default true). |
| `lookPart` | Part that tilts up and down with the camera pitch (the player's head). |
| `mesh` | A `.glb` file in the same folder with the skinned body (see above). Replaces `parts`. |
| `parts` | List of parts built from shapes; a parent must come before its children. At most 32. |
| `clips` | Named animations. |
| `sharedClips` | Clip libraries from `Clips/` to use, e.g. `["humanoid"]` (see "Shared clips"); the character's own `clips` win. |
| `body` | Room it takes in the world (see "Body size"). |
| `npc` | How the kind spawns as an NPC (see "Spawning"); ignored for `player.json`. |

## Body size

```json
"body": { "width": 0.8, "height": 1.35, "front": 1.0, "back": 0.85 }
```

In blocks, after `scale`. `width` (below 1) and `height` (below 2) are the physics box; it is square and does not turn.
`front` and `back` are how far nose and tail reach from the feet's centre (default: half the width). A long animal stops
when its nose meets a wall, and steps away when it turned into one. Punches hit the whole length. The player's own body
does not use this block.

NPCs that overlap push each other apart gently, along this whole length, and give way to the player (`Crowding`). It is
no hard collision, so the player can always walk through a herd.

## Parts (shape-built characters)

```json
{ "name": "armL", "parent": "torso", "pivot": [0.3, 0.4, 0], "color": "#2f5fb3", "shapes": [ ... ] }
```

- `pivot` is relative to the parent's pivot (or to the feet for a part without parent). The part rotates around it.
- Shapes are given relative to the part's pivot. `color` is the default for its shapes.

## Shapes

| `type` | Keys | Notes |
| --- | --- | --- |
| `prism` | `from`, `to`, `radius`, `sides` (3-24, default 6), `squash`, `twist`, `arc`, `centers` | A lathe: rings evenly spaced from `from` to `to`. `radius` is one number, or one value per ring (`[0.13, 0.12, 0.15, 0.17, 0.1]` shapes a waist and chest, a calf, a neck). |
| `cone` | like `prism` | A final radius of 0 is added: noses, bangs, ears, beards. |
| `ball` | `center`, `radius` (number or `[x, y, z]`), `sides` (3-24, default 6), `rings` (1-16, default 3), `cut`, `arc` | Ellipsoid: heads, hands, shoulders, eyes. `cut` (degrees from the top, default 180) keeps only the top, e.g. `80` for a hair cap. |
| `box` | `from`, `to` | Two opposite corners: belts, brows, small details. Always flat-shaded. |
| `mesh` | `vertices` (`[[x, y, z], ...]`), `triangles` (`[[a, b, c], ...]`) | Anything else; triangles counter-clockwise seen from outside. |

Optional keys for every shape:

- `color` (`"#rgb"` or `"#rrggbb"`) and `colorTo`: a vertex-color gradient towards the far end of a prism, the bottom
  of a ball or the bottom of a box. Gradients give the soft PS1 look without textures (dark boot tips, glossy hair).
- `smooth` (default from the top-level `smooth`, which defaults to true): smooth (Gouraud) shading; edges sharper than
  55 degrees stay crisp. `false` gives the faceted look.
- `squash` scales the cross-section front to back (flat torsos, hair strands, shoes); `twist` turns it in degrees.
- `arc` (degrees, default 360) wraps a prism or ball only part way round, centred on the back and turned by `twist`:
  `"arc": 230` around a head leaves the face open (hair), `"arc": 300` around a torso is an open jacket.
- `doubleSided`: also draws the inside, needed when you can look into an open shell.
- `centers` (prisms): one `[x, y, z]` per radius value instead of `from`/`to`, so a lathe can bend: a face with a
  forward chin, a curved ponytail. The cross-section stays square to the line from the first to the last centre.

Shape-built characters are handy for blocking out a new NPC and its clips before making its mesh. They use vertex
colours only (no texture), so they do not meet the PS1 rules above.

## Previewing

`EdwinCraft --characters` opens a workbench instead of the game: every character on a turntable, reloaded whenever a
file in the folder is saved (it uses the source folder when run from a checkout). A/D turn, W/S zoom, G plays the next
clip; the console shows each model's triangle count (PS1-era characters had about 500 to 2,000).

`EdwinCraft --character-shot out.png [--clip walk] [--time 0.3] [--only player] [--look-y 1.6] [--distance 0.6] [--size 1600x1200]`
renders front, three-quarter, side and back views into one image and exits.

## Clips

```json
"walk": { "length": 0.8, "speed": 5, "fps": 0, "loop": true, "keys": {
  "thighL": [ { "time": 0, "rotate": [-28, 0, 0] }, { "time": 0.4, "rotate": [28, 0, 0] } ],
  "hips":   [ { "time": 0, "move": [0, 0, 0] }, { "time": 0.2, "move": [0, 0.04, 0] } ]
} }
```

- `rotate` is `[x, y, z]` in degrees around the part's pivot. **Positive x swings a hanging limb backwards** (and tips an
  upright part forwards), positive y turns towards the character's left, **positive z swings a hanging limb out to the
  character's left**. `move` shifts the part from its pivot.
- Keys are blended linearly; a looping clip blends from the last key back into the first, so a two-key clip swings back
  and forth. Parts without keys stay at rest.
- `loop` (default true): a clip that does not loop holds its last key.
- `speed` (blocks/s): the movement speed the clip was made for; playback speeds up or slows down with the actual speed
  (0.25x to 3x), so feet do not slide.
- `fps` above 0 snaps the animation to that many poses per second for a choppy retro look (the villager uses 12).
- Switching clips cross-fades over 0.15 s.

### Shared clips

Clips that several characters can use live in `Clips/<library>.json` next to the character files: a JSON object of
named clips in the same format as `clips`. A character lists the libraries it uses in `sharedClips` and gets every
library clip it does not define itself. Library keys for parts the character does not have are skipped (the robed
witch has no `legL`, the jester has `thighL` instead), while its own clips must only name its parts.

Shipped: `Clips/humanoid.json` with `fall`, `swim`, `talk`, `work` and `punch`, used by every human NPC (for the
clips it does not define itself). Add a clip there once and every humanoid NPC gets it.

### Clip names the game plays

| Character | Clips (first one the model has is used) |
| --- | --- |
| Player | `idle`; `walk`; `run` (sprinting, faster than 6.5 blocks/s); `fall`/`jump` (in the air); `swim`; `fly` (fly mode); `punch` (one-shot when the player punches, from the shared `humanoid` clips; also shown on remote players) |
| NPC | `idle`; `walk`; `fall`/`jump`; `swim` (falls back to `walk`); `talk` (villagers who meet; falls back to `idle`); `work` (villagers on a field; falls back to `idle`); `sleep` (animals at night; falls back to `idle`) |

Every model needs at least `idle`; missing clips fall back as listed.

## NPC behaviour

Deliberately simple, like older games: an NPC stands for 1.5-5 s, then picks a direction and strolls for 1.5-4.5 s,
turning smoothly. Ledges of one block are climbed, higher walls make it hop and then pick another direction, it turns
back before stepping into water, and beyond its `homeRadius` (default 10 blocks) from where it appeared it heads home. Whoever lives in a house
searches for a real way home (`WaySearch`) instead. Up to six people and ten animals are kept
12-36 blocks around the player on dry, loaded ground (not on leaves); those farther than 72 blocks are removed. NPCs are
not saved. The "NPCs" checkbox in the settings switches them off.

NPCs call out now and then (every 8-25 s, only within 20 blocks of the player): the game plays
`Content/Core/Sounds/npc_<name>.wav` (or its variants `npc_<name>_0.wav`, `_1.wav`, ...) at the NPC's head.
Kinds without such a file stay silent. The shipped voices (witch cackle, jester bells and giggle, vampire hiss,
official clearing his throat, and the calls of cow, sheep, chicken and pig) are ElevenLabs sound effects.

Shipped NPC kinds: `villager`, `critter`, `witch` (hunched over a staff, limps), `jester` (prances with high knees and
raised hands, dances when idle), `vampire` (stiff glide, only the head turns), `official` (brisk walk, checks his
watch) and three farm animals: `cow` (grazes, swishes its tail), `sheep` and `chicken` (pecks, flaps when it runs or falls). The
`critter` is a spotted pig.

### Spawning

Each NPC kind's `npc` block says where and when it appears; a kind without one spawns everywhere at any time:

```json
"npc": { "weight": 3, "biomes": ["meadow", "plains", "forest"], "time": "day", "homeRadius": 10, "voice": "npc_villager" }
```

| Key | Meaning |
| --- | --- |
| `weight` | Relative chance among the kinds that fit the spot and time (default 1). |
| `biomes` | Biomes it spawns in: `meadow`, `forest`, `plains`, `desert`, `snowy`; empty or missing means all. With biomes off in the settings, every biome fits. |
| `habitat` | On a planet instead of `biomes`: ranges as in docs/trees.md for `temperature`, `moisture`, `slope` and `trees` (how densely trees stand, as the chance per 8x8 blocks). The better a place suits it, the more often it appears. |
| `time` | `any` (default), `day` or `night` (night is when the day-night light is mostly dark). |
| `homeRadius` | How far it strolls from where it appeared, in blocks (default 10). |
| `animal` | Animals have their own limit (ten around the player), so they never take the place of people (default false). |
| `herd` | Most members that appear together, 1 to 8 (default 1). They stroll around one shared home, and a hit scares all of them. |
| `voice` | Sound name of its call; default `npc_<name>`. |
| `errands` | Favours a resident asks for, one a day, written like `trades`. Each needs a text `npc.<name>.errand.0`, `.1`, ... in `Text/de.json`. |
| `young` | The animal has young: `{ "scale": 0.55, "head": 1.25, "grows": 1200 }` (see "Young animals"). |
| `resident` | `true` when it may live in a house; default `false`. Every inhabited house gets one of these. |
| `product` | What an animal gives after it was fed, e.g. `{ "block": "core:egg", "seconds": 150 }`: it lays the block on the ground. With `"into": "core:jug"` it waits until a player uses that block on it and gets the product for it; with `"with": "core:shears"` the block in the hand is kept and gives 1 to `count` pieces. One feeding gives one product. |
| `trades` | What it gives and wants for it, e.g. `[ { "gives": "core:apple", "count": 6, "wants": { "core:coal_ore": 2 } } ]`. |

#### Young animals

A kind with a `young` block also exists as `<name>_young`: the same mesh and clips at `scale` (default 0.5) with the part
named `head` enlarged by `head` (1 to 2, default 1.3), and the parent's voice. After `grows` seconds (default 1200) it
becomes the grown-up. There is no file for it; `EdwinCraft --characters` shows it like any other. Young never spawn alone:
one in five members of a wild herd is young, and two fed animals of a kind have one (see "NPCs" in Documentation.md).

Shipped: villagers (most common) and the jester and official by day in open land, the witch in forests, meadows and snow,
the vampire only at night, cows in meadows and plains, sheep there and in the snow, chickens in meadows, plains and forests, critters everywhere. A spot that no kind fits stays empty.

## Making a new NPC

1. Copy `villager.json` or `critter.json` to a new name in the same folder and keep its clips.
2. Add a spec module `tools/characters/specs/<name>.py` (copy `specs/villager.py` and rename its function to
   `<name>_spec`) and list the name in `SPECS` in `tools/characters/build_characters.py`: joint graph, bones named like
   the parts in the clips, paint function. Shared helpers (paint noise, joint graphs, A-pose arms) are in
   `tools/characters/common.py`, the mesh/rig/paint/export steps in `tools/characters/pipeline.py`. Keep the feet at
   y = 0 and the figure about 1.8 high. Build it with `blender -b --python tools/characters/build_characters.py -- <name>`
   and point `mesh` at the new `.glb`. List `"sharedClips": ["humanoid"]` to get the shared `fall` and `swim`.
3. Give it an `npc` block (above) so it spawns where it fits. People also need the texts `npc.<name>.name` and
   `npc.<name>.0`, `.1`, ... (what they say) in `Text/de.json`.
4. Run `EdwinCraft --characters` and keep it open while you edit; it reloads on save. In the game the new kind
   spawns alongside the others. `CharacterTests` checks that every shipped file loads, stands on its feet, fits the body
   and follows the PS1 rules.
