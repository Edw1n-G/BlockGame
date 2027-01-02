# Natural trees

Trees are meshes, not blocks. Each tree is a small object (species, seed, maturity, cut branches) that the
`Forest` (Core) places, grows, saves and lets the player fell; the `Trees` system (app) meshes and draws them.
The old block trees are still in the generator for worlds that switch the feature off (`GameSettings.NaturalTrees`,
stored per world in `world.json`; worlds without the entry get natural trees).

## Species files

`Content/<namespace>/Trees/<name>.json`, one per species (`TreeSpecies.Parse`). Sizes are metres = blocks for a
full-grown tree; the player is 1.8 tall. Out-of-range values are clamped.

| Field | Meaning |
|---|---|
| `form` | `broadleaf` (leaders split the crown) or `conifer` (one straight leader, whorls of flat branches) |
| `layer` | `tree` (default: one per 8×8 cell) or `shrub` (one per 4×4 cell, 2.5 blocks from any tree; saplings never become shrubs) |
| `height`, `sizeVariation` | full-grown height and the ± share a single tree varies |
| `trunkRadius` | radius at breast height when full-grown (the base flares wider) |
| `crownBase` | share of the height where branches start |
| `leaderStart`, `leaders` | broadleaf: where the trunk splits and into how many leaders |
| `branches`, `branchAngle`, `branchAngleVariation`, `branchLength`, `branchUpturn` | main branches: count, angle from the trunk (degrees), length as share of the height, upward bend |
| `twigs`, `twigAngle`, `twigLength` | side twigs per branch |
| `lean`, `wobble` | how much trunk and branches bend at random |
| `leafSize`, `leafDensity`, `leaves` | leaf card size (m), cards per metre of twig, `broad`, `needle` or `blossom` (no green in the texture, so any `leafColor` shows as it is) |
| `bark`, `barkColor`, `leafColor` | `oak`, `birch` or `spruce` bark and tints. Barks are block textures with material maps: `oak` is the side of the log block, the others are `birch_bark.png` and `spruce_bark.png` in `Textures` (`TreeTextures.BarkTexture`) |
| `growMinutes` | real minutes (in loaded chunks) from sapling to full-grown |
| `fruit`, `fruitPerHundredLeaves` | block that the fruit of a grown tree gives when its branch is cut (`core:apple`), and how many hang per hundred leaf clusters |
| `fruitSize`, `fruitColor`, `fruitPieces` | width (m) and colour of a hanging fruit, and how many hang together as one (berries) |
| `growth` | how the species grows season by season, see "Growth rules"; the game does not use it yet |
| `biomes` | `{ "forest": 0.4, ... }` chance per cell (8×8 for trees, 4×4 for shrubs) to hold this species. At most 17 species have a picture for the distance (`PlantSprites.MaxCount`) |
| `habitat` | where it grows on a planet, see "Habitat" |

Shipped: oak (17 m), birch (15 m), spruce (21 m), pine (23 m, crown only at the top when old), acacia (9 m, flat crown), kapok (30 m) and fig (13 m) in jungles, willow (12 m, hanging branches), maple (15 m) and golden birch in autumn forests, cherry (8 m, in blossom), and as shrubs fern, dry bush and a bush (1.7 m, replaces the generator's leaf-block bushes when natural trees are on). Young trees keep branches lower on the trunk; the crown base rises to `crownBase` as they mature.

## Habitat

A world with a planet (Documentation.md 10.4) has no fixed biomes. There a species grows where the place suits it:

```json
"habitat": { "density": 0.42, "temperature": [4, 9, 18, 23], "moisture": [0.45, 0.9, 1.7, 2.6], "slope": 0.6 }
```

| Field | Meaning |
|---|---|
| `density` | chance per cell (8x8 for trees, 4x4 for shrubs) where everything suits it. By region it is common (up to 5 times as much) or rare (a quarter) |
| `temperature` | degrees Celsius. Four numbers that rise: none below the first or above the last, best between the second and the third |
| `moisture` | water in the ground, 1 is about the mean rain of all land; the bank of a river or lake has up to 1.2 more |
| `magic` | magic in the ground, 0 to 1 |
| `giantForest` | chance per cell in the giant forests of the planet (Documentation.md 10.2), in every climate; so far only the kapok |
| `slope` | steepest ground, in blocks up per block (default 0.6) |
| `land` | biome whose name and ground a place gets where this species leads (`autumn`, `blossom`) |
| `gloom` | share of `density` that is left in the dark far lands of a planet (default 0.25) |
| `onlyInGloom` | true: grows nowhere else |

Every range can be left out. Without `habitat` the species grows by `biomes` on planets, too.

## Growth

`TreeSkeleton.Grow(species, seed, maturity, removed)` builds the trunk, branches, twigs and leaf positions. Every
branch draws its random numbers from a generator keyed by its own stable key, so a tree keeps its shape while it
grows (branches only get longer and thicker, new ones appear) and a cut branch stays cut. Maturity runs from
0.025 (sapling, about 1 m) to 1 (full-grown) and slowly on to 1.6 (old tree, about 20 % taller).
`TreeGrowth.HeightFactor`/`RadiusFactor` give the size per stage. The skeleton is rebuilt only in steps (80 to
full size), not every tick.

Trees in loaded regions grow on the fixed tick (`Forest.Update`); `EDWINCRAFT_TREE_GROWTH=<factor>` speeds this up
for testing. A tree whose ground is gone topples; one whose tip reaches a solid block (a roof, an overhang) stops growing until it is cleared.

## Growth rules (not used by the game yet)

`Core/Vegetation/Growth` grows a tree from rules instead of a plan, as the next form of all trees. `Forest` and the
renderer still use `TreeSkeleton.Grow`; only the preview shows the new shapes. A species takes part when its file has a
`growth` object (`GrowthRules`; `{}` takes every default): oak, birch, maple and kapok so far. Conifers need a rule for
whorls first.

`GrowingTree` holds a tree as shoots, the pieces of wood between two buds. Each season (`growMinutes` / `seasons`):

1. Leaves of the last `leafSeasons` shade what is below them (`ShadeGrid`); `crowding` takes the light from the sides, as
   neighbours in a dense wood do.
2. The light flows down to the root as strength, at most `supply`, and is shared out again: `lead` (young) to `leadOld`
   (grown) is the share of the trunk's tip, `leadSide` that of a branch's tip.
3. Buds with enough strength grow shoots, which bend to the light. A tip that has no room left renews its leaves.
4. Wood thickens with the light that all leaves above it gathered (`ringArea`), so an old trunk still gets thicker.
5. A branch with less light than its size needs (`shedding`), or too low on the trunk (`clearTrunk`), dies, stays bare for
   a while (`TreeBranch.Dead`) and falls.
6. Below a wound the sleeping buds wake up. So a cut branch is replaced, and a felled trunk leaves a stump that sends up
   `stumpStems` new stems. A branch that grows back has a key of its own.

A tree is its species, seed, crowding, number of seasons and list of events (`GrowthEvent`: a cut, a roof above it, its
death): `GrowingTree.After` works out
the same tree from them every time, so no shape has to be saved or sent. A small difference would grow into another
tree, so everything that decides uses only arithmetic that is exact on every processor (`SteadyMath`: no `MathF.Sin`,
`MathF.Pow`, `Vector3.Dot` or `Vector3.Cross`); a test compares a fingerprint on Windows and Linux.

`EdwinCraft --tree-shot out.png --growth [--crowding 0..1] [--size 1800x4200]` draws three rows per species: grown in the
open, with three branches cut when full-grown, and felled (0, 2, 6, 14 and 30 seasons later).

### Age, changes and saving

Nothing grows step by step and no tree is saved. The shape follows from the world's time and from what was done to it:

- `TreeLife` says which tree stands at a place at a time (`TreeMoment`). The time is the seconds the world has run
  (`WorldClock.WeatherSeconds`), which is saved and the same for everyone on a server, so trees also grow where nobody
  is. A tree dies after `lifespan` times `seasons` (a quarter more or less), stands bare for `snagSeasons`, and then a new
  one with another seed starts there. `"lifespan": 0` switches dying off for a species. Felling does not change the age
  at which it dies. Full-grown trees of a new world have ages from all over their life, so a wood dies tree by tree.
- `TreeHistory` holds the changes (`TreeChange`: cut, planted, dug out, roof, each with its time) of the trees someone
  touched; all others follow from the world's seed. What was done to an earlier tree of a place no longer counts, except
  its roof. A stump stays and sprouts (`"stumpStems": 0` switches that off for a species) until it is dug out (`Remove`).
- `TreeHistoryStore` writes it as `tree-history.bin`, for a world and a server alike. Save it together with the clock.
- On a server `ServerTreeHistory` takes the changes of players (`TreeHistoryEditsPacket`), puts its own time on them and
  sends them to everyone (`TreeHistoryPacket`), and the whole history to players who join. `EnableTreeHistory` switches it
  on; no server calls it yet.

`trees.bin` is not converted: the first version of the game that uses this starts with new trees.

Before the game can use it: a full-grown oak takes about 15 ms to work out (the fixed form 0.1 ms), one at the end of its
life up to three times as long, and it has about six times the triangles up close. Old crowns also get too thin (an oak
keeps 40 % of its leaf clusters). Changes to trees of the past stay in the history until something is planted or dug out
there; whoever knows the species has to clear them. The server has to report roofs from its blocks.

## Meshes and LODs

`TreeMesher.Build(trees, detail, ...)` turns skeletons into one vertex/index list (36-byte `TreeVertex`). Detail 0
is the close mesh (8-sided trunk, 3 crossed leaf cards per leaf); 1-3 drop sides, twigs and every second or fourth
leaf (made larger to keep the crown's volume). A full-grown oak is about 4-7k triangles at detail 0 and under 700
at detail 3. `Trees` batches every `ForestRegion` (16×16 columns, 128 blocks high) into one mesh per detail level,
built on worker threads; detail switches at 40, 96 and 180 blocks. `tree.vert/frag` add wind sway and leaf flutter and alpha-test the leaf
textures (procedural `TreeTextures`, 32×32 per layer). Bark is lit like the blocks beside it, with bumps and relief close by
(Documentation.md 5.9).

In a forest a pixel lies on many leaf cards, and shading one sends a ray towards the sun. So `TreeRenderer` first draws the
batches up to `DepthFirst` (64) blocks away into the depth buffer alone (`tree_depth.vert/frag`), then shades only what is
seen of them (`DrawState.DepthEqual`), then draws the others from near to far. Both draws must agree to the bit on where a
vertex is and which pixels a card leaves out: keep that in `tree_shape.glsl` and `tree_cutout.glsl`, which both include, and
give both shaders the same uniforms. A larger `DepthFirst` saves shading and costs triangles.

`EdwinCraft --tree-shot out.png [--detail n] [--seed n]` renders every species at six growth stages next to a
player figure; `--trees` is a live view.

## Placement: the same trees at every distance

`VegetationGenerator.Generate(tile)` lists every plant of a `VegetationTile` (256³ blocks) without loading a chunk:

1. `TreePlacement.InCell`/`ShrubInCell` pick at most one plant per 8×8 (trees) or 4×4 (shrubs) cell from the world
   seed and biome.
2. The ground under each candidate comes from the terrain density itself: a 16-block grid finds where a surface can be,
   samples 8 blocks apart find solid below air, and halving finds the exact block. Rock or air layers thinner than
   8 blocks can go unnoticed, but then on every level alike.
3. The plant stands on every such surface in its column (the terrain has floating islands at all heights) that is grass
   or snow and has 20 air blocks above.

It is a pure function, and it is the only source of trees: `Forest` plants the tiles around the player from it, and
`FarVegetation` shows the tiles in the distance from it. So a tree at (100, 100, 100) up close is at (100, 100, 100)
on every LOD level. Once a tile is planted, the forest is right (trees grow, get cut, are planted), and the distance
shows the forest's trees. The generator knows nothing of block edits: when the chunk under a new tree loads and its
ground is gone or built over, the tree is removed quietly.

Planted tiles, every tree's maturity and its cut branches are saved in `trees.bin` in the world folder (`ForestStore`).
Version 1 files (one tree per cell and column) load: their trees and felled cells stay as they are.

## Distant plants

Beyond the tree meshes, `FarPlantRenderer` draws each plant as one upright picture facing the camera, 8 bytes per plant
(`FarPlant`: block in its tile, picture, height, tile slot) and one indirect draw for all tiles in the player's view.
The pictures (`PlantSprites`: species × 5 growth stages × 3 shapes, 128×128 with mipmaps) are taken from the real tree
meshes when the world starts. So position, species, size and age are the tree's own; the exact branches are those of
one of three sample trees until the mesh takes over.

- Range: from the LOD0 render distance (horizontally and vertically) to the end of LOD4, 5,120 blocks with the default
  far terrain detail (`FarPlantSelection.Radius`). Off when far terrain is off.
- Handover: `tree.frag` and `fartree.frag` share one screen pattern over the last 40 blocks, so each pixel shows
  exactly one of the two.
- Shadow: one ray from the tip for each plant in the picture. A plant is four corners and six indices, so that both triangles
  start with the corner that sends it.
- Coarse ground: far terrain cells are 2 to 16 blocks, so the ground drawn there can lie above or below the real one.
  Plants keep their real position; `fartree.vert` moves only their depth two cells towards the camera, so such ground
  does not hide them. Where the coarse ground is lower, a plant can seem to float by less than a cell.
- Loading: tiles are generated nearest first as `Background` jobs.
- F1 (debug camera) keeps the player's choice of tiles, detail and handover.

## Felling and saplings

Trees are aimed like blocks (`IAimTarget`). Flying breaks at once; walking takes the log hardness scaled by the
branch or trunk thickness (at most 2.5 times a 0.3 block branch, so a full-grown trunk takes about 3.75 s). A
branch or twig drops alone; the trunk fells the whole tree with a falling animation. Branch roots sit inside the
trunk and poke out of the bark, and leaf clusters round out over it, so the trunk wins the aim when it is hit less
than `TreeSkeleton.TrunkPreference` (0.3 blocks) behind them. While a walking player mines wood, every swing
(`PlayerCharacter.StrikeSeconds`, 0.5 s) plays `tree_chop` and throws a few chips; a cut branch plays
`branch_snap` and a felled tree `tree_fall` (creaking, then the crash about when the crown lands). These and the
`punch` hits are ElevenLabs Sound Effects v3 takes, cut into variants.
Logs, leaves and (for big trees) saplings are added to the inventory while walking. The trunk is solid for walking
up to 6 blocks (`World.ExtraSolid`); in multiplayer this is off, because the server does not know the trees.

## Multiplayer

Every client places the same forest from the seed. Cuts and planted saplings go to the server as `TreeEditsPacket`
(`TreeEvent`: kind, column, branch key or planting roll); `ServerTrees` checks reach (16 blocks horizontally) and rate
(20/s), keeps them for players who join later and relays them to everyone (`TreeChangesPacket`). `Forest.ApplyCut`
and `ApplyPlant` are idempotent; a cut on a tree the client has not placed yet waits until it is placed. The server
keeps tree changes only in memory; growth runs on each client.

The `sapling` block role (`core:tree_sapling`) placed on grass, dirt or snow becomes a young tree of a species that
fits the biome. Crafting makes one from 4 tree leaves and 1 dirt. Digging out the block under a tree topples it.

## Overlay and wind

The Player Information window's "Aimed block" line names an aimed tree instead (species, trunk/branch/twig,
height, growth), and the block outline behind it is hidden. Trees sway harder while it rains. The
tree meshes end at the terrain render distance, where the distant pictures take over (`TreeRenderer.FadeEnd`).
