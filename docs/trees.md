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
| `leafSize`, `leafDensity`, `leaves` | leaf card size (m), cards per metre of twig, `broad` or `needle` |
| `bark`, `barkColor`, `leafColor` | `oak`, `birch` or `spruce` bark texture and tints |
| `growMinutes` | real minutes (in loaded chunks) from sapling to full-grown |
| `biomes` | `{ "forest": 0.4, ... }` chance per cell (8×8 for trees, 4×4 for shrubs) to hold this species |

Shipped: oak (17 m), birch (15 m), spruce (21 m), pine (23 m, crown only at the top when old) and a bush shrub (1.7 m, replaces the generator's leaf-block bushes when natural trees are on). Young trees keep branches lower on the trunk; the crown base rises to `crownBase` as they mature.

## Growth

`TreeSkeleton.Grow(species, seed, maturity, removed)` builds the trunk, branches, twigs and leaf positions. Every
branch draws its random numbers from a generator keyed by its own stable key, so a tree keeps its shape while it
grows (branches only get longer and thicker, new ones appear) and a cut branch stays cut. Maturity runs from
0.025 (sapling, about 1 m) to 1 (full-grown) and slowly on to 1.6 (old tree, about 20 % taller).
`TreeGrowth.HeightFactor`/`RadiusFactor` give the size per stage. The skeleton is rebuilt only in steps (80 to
full size), not every tick.

Trees in loaded regions grow on the fixed tick (`Forest.Update`); `EDWINCRAFT_TREE_GROWTH=<factor>` speeds this up
for testing. A tree whose ground is gone topples; one whose tip reaches a solid block (a roof, an overhang) stops growing until it is cleared.

## Meshes and LODs

`TreeMesher.Build(trees, detail, ...)` turns skeletons into one vertex/index list (36-byte `TreeVertex`). Detail 0
is the close mesh (8-sided trunk, 3 crossed leaf cards per leaf); 1-3 drop sides, twigs and every second or fourth
leaf (made larger to keep the crown's volume). A full-grown oak is about 4-7k triangles at detail 0 and under 700
at detail 3. The mesher is CPU-only, so the far terrain can later use detail 3 for vegetation in LOD chunks.
`Trees` batches every 16×16-column region into one mesh per detail level, built on worker threads; detail
switches at 40, 96 and 180 blocks. `tree.vert/frag` add wind sway and leaf flutter and alpha-test the leaf
textures (procedural `TreeTextures`, 32×32 per layer).

`EdwinCraft --tree-shot out.png [--detail n] [--seed n]` renders every species at six growth stages next to a
player figure; `--trees` is a live view.

## Placement and saving

`TreePlacement.InCell` decides per 8×8-column cell and species from the world seed and biome, so the same world
always gets the same forest. Placement waits until the ground column is loaded and open to the sky. Regions,
decided cells, every tree's maturity and its cut branches are saved in `trees.bin` in the world folder
(`ForestStore`).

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
height, growth), and the block outline behind it is hidden. Trees sway harder while it rains. The forest ends at the
terrain render distance; trees dither out over the last 40 blocks (`TreeRenderer.FadeEnd`) instead of popping.
