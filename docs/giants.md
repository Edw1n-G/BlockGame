# Giants

Giants are creatures many blocks high. Two are in the game: a knight (9 blocks) and a spider. They are called with an idol, walk over
rough ground on legs that find their own footholds, break what is in their way and can be hit limb by limb.

## Playing

| | Knight | Spider |
|---|---|---|
| Idol (workbench) | 4 iron blocks, 1 diamond | 8 wool, 4 charcoal, 1 violet crystal |
| Attacks | stamps with a foot, strikes the ground with its fist | stamps with a leg, leaps |
| Best tool | pickaxe | axe |
| When a leg has taken enough | goes down on its knees for 9 seconds, with its head within reach | the leg hangs down for good and it gets slower; with fewer than three it dies |
| Weak spot | head | head |

A right click with an idol in the open calls the giant; a flying player has the idols among all blocks. Giants go after a walking player within 45
blocks, but not on Peaceful. They fall into pits that take the ground from under them, and falls hurt them. Their aim is fixed
about halfway through the wind-up, so whoever then runs gets away. Dead ones leave loot behind. They are saved in `giants.json` in the
world folder. "Giants break blocks" on the settings page (World) switches the destruction off for a world: blocks and trees
then stop them.

There are no giants on servers yet.

## How it works

The simulation is in `EdwinCraft.Core/Giants` and knows the world only through `IGiantGround`, so tests run it without a game.
`EdwinCraft/Systems/Giants.cs` connects it with the world, the player, trees, sounds, particles and drawing.

- **Feet first.** A foot stands still in the world until its leg takes a step (`GiantLeg`). `Footing.Find` picks the place: near where the
  foot should be, flat, within reach, with a way for the leg that is free of blocks, and not where another foot is. Only one group of
  legs steps at a time, and enough others must stand.
- **The body rides on the feet** (`Giant.Settle`): its height comes from them, with many legs it tilts with the ground, and
  it bends its knees when a foot is far away. A leg that cannot follow holds the body back until it has stepped.
- **Knees** are found with two bones (`TwoBones`) and turn aside when they would be in blocks.
- **The body stays out of blocks.** The `body` capsules, posed as they are drawn, are tested before every move and turn. In this order it
  lifts itself, goes around (`Giant.Steer` compares ways and keeps to a side for a while), or breaks blocks up to its `strength`, the
  harder the slower. Legs may brush a corner while they swing.
- **Craters** (`Demolition`) spread over a few ticks, at most 24 blocks each. The force falls off to a third at the edge, so soft
  ground gets wider craters than rock. Chests, furnaces, beds and the placeholder block never break. Broken blocks drop nothing.
- **Unloaded chunks are unknown:** a giant stands still there.
- **Drawing.** `GiantPose` turns the pose itself instead of the figure, so that blending two ticks does not move a standing foot.

## Adding one

Put `<name>.glb` and `<name>.json` into `Content/<pack>/Giants` (mods too). The file is a character file (see [characters.md](characters.md)) without
`body` and `npc`, and with a `giant` block; the two shipped files show every key:

| Key | Meaning |
|---|---|
| `health`, `summon`, `drops` | health, the block that calls it, loot |
| `root` | bone the legs and the trunk hang on |
| `legs` | `upper` and `lower` bone, `sole` bone or the `foot` point, `group` that steps together, `radius` |
| `legHealth`, `legTool`, `kneelSeconds`, `kneel` | what a leg takes; with `kneelSeconds` it kneels (to `kneel` of its height) instead of losing the leg |
| `steps` | `seconds`, `length`, `lift` of a step, and the `least` legs that must stand |
| `body` | capsules between `from` and `to` on a `part`: `damage` factor, best `tool`, and `hull: false` for arms, which may touch blocks |
| `climb`, `raise`, `stand`, `sway`, `turnDegrees` | highest step, how far it lifts its body, normal height of the hips, lean over the standing foot, turning speed |
| `strength`, `power` | hardest block it breaks, hardness per second |
| `attacks` | `stamp`, `slam` (with an arm: `upper`, `lower`, `hand`) or `leap`; distances `from` and `to`, `windUp`, `seconds`, `rest`, `damage` in half hearts, `radius`, `strength` |
| `sounds` | `step`, `impact`, `hurt`, `die`, `appear` |

Its name is the text `giant.<name>`. The shipped meshes are built with
`blender -b --python tools/characters/build_characters.py -- giant_knight giant_spider`, the idols painted by `tools/blocks/paint_idols.py`.
