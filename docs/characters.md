# Low-poly characters

Characters (the player's figure and NPCs) are small hand-written JSON files in `EdwinCraft/Content/Core/Characters/`.
`player.json` is the player; every other file there is an NPC kind that spawns in the world. No 3D tool is needed:
a character is a tree of rigid **parts**, each built from a few simple **shapes**, and **clips** that turn and move the
parts over time. Everything is flat-shaded, like N64/PS1 era models.

Comments (`//`) and trailing commas are allowed. A mistake (unknown parent, bad color, missing radius, ...) is
reported with the file name in the console and that load is skipped.

## Coordinates

- 1 unit = 1 block. The figure stands with its feet centred on the origin.
- **+Y is up, +Z is forward (where the character looks), +X is the character's left.**
- The collision body is the player's (0.6 wide, 1.8 high) for every character, so keep figures roughly that size;
  use `scale` to shrink or grow a whole model.

## Top level

| Key | Meaning |
| --- | --- |
| `scale` | Size factor for the whole model (default 1). |
| `walkSpeed` | NPC walking speed in blocks/s (default 1.5). |
| `lookPart` | Part that tilts up and down with the camera pitch (the player's head). |
| `parts` | List of parts; a parent must come before its children. At most 32. |
| `clips` | Named animations. |

## Parts

```json
{ "name": "armL", "parent": "torso", "pivot": [0.3, 0.4, 0], "color": "#2f5fb3", "shapes": [ ... ] }
```

- `pivot` is relative to the parent's pivot (or to the feet for a part without parent). The part rotates around it.
- Shapes are given relative to the part's pivot. `color` is the default for its shapes.

## Shapes

| `type` | Keys | Notes |
| --- | --- | --- |
| `prism` | `from`, `to`, `radius` (number or `[atFrom, atTo]`), `sides` (3-16, default 6), `squash`, `twist` | A tapered cylinder with flat sides: limbs, torsos, necks. `squash` < 1 flattens it front to back; `twist` turns it (degrees). |
| `cone` | like `prism` | Radius 0 at `to`: noses, ears, hats, beards. |
| `ball` | `center`, `radius` (number or `[x, y, z]`), `sides` (3-16, default 6), `rings` (2-12, default 3) | Faceted ellipsoid: heads, hands, bellies. |
| `box` | `from`, `to` | Two opposite corners: feet, eyes, belts. |
| `mesh` | `vertices` (`[[x, y, z], ...]`), `triangles` (`[[a, b, c], ...]`) | Anything else; triangles counter-clockwise seen from outside. |

Every shape takes an optional `color` (`"#rgb"` or `"#rrggbb"`).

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

### Clip names the game plays

| Character | Clips (first one the model has is used) |
| --- | --- |
| Player | `idle`; `walk`; `run` (sprinting, faster than 6.5 blocks/s); `fall`/`jump` (in the air); `swim`; `fly` (fly mode) |
| NPC | `idle`; `walk`; `fall`/`jump`; `swim` (falls back to `walk`) |

Every model needs at least `idle`; missing clips fall back as listed.

## NPC behaviour

Deliberately simple, like older games: an NPC stands for 1.5-5 s, then picks a direction and strolls for 1.5-4.5 s,
turning smoothly. Ledges of one block are climbed, higher walls make it hop and then pick another direction, it turns
back before stepping into water, and beyond 10 blocks from where it appeared it heads home. Up to six NPCs are kept
12-36 blocks around the player on dry, loaded ground (not on leaves); those farther than 72 blocks are removed. NPCs are
not saved. The "NPCs" checkbox in the settings switches them off.

## Making a new NPC

1. Copy `villager.json` or `critter.json` to a new name in the same folder.
2. Change parts and colors; keep the feet at y = 0 and the figure about 1.8 high.
3. Start the game: the new kind spawns alongside the others. Press F5 for third person or F1 to fly the debug camera
   close to look at it. `CharacterTests` checks that every shipped file loads, stands on its feet and fits the body.
