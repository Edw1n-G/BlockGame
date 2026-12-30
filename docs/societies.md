# Settlements that live by themselves

On worlds with a planet, every city, town, village and outpost has people who eat, work, build and trade, whether a player is there or not. This file explains how that works, how to change it with JSON alone, and how to extend the code. The code is in `EdwinCraft.Core/Societies`, the game part is `EdwinCraft/Systems/Villages.cs` and `VillagePage`.

State: people, work, stores, tools, fields, leaders, trade and the village page. New buildings only exist in the ledger so far, not yet as blocks. Not built yet: people at work, gifts and orders of players, visible caravans, war, new settlements, servers (they have no planet).

## How it works

- **One ledger per settlement.** `Ledger` holds everything as numbers. It is counted the same way near and far, so nothing jumps when a player comes, and no chunk is loaded for it.
- **Rounds.** Every 25 seconds of world time (`SocietyRounds.RoundSeconds`) all settlements take one step. 24 rounds are a day of 600 seconds. A night slept through is caught up at once. While the game is closed, time stands still, as for everything else.
- **On all cores.** A round is split into jobs of 32 settlements with `JobPriority.Background`. A settlement writes only itself, so jobs need no locks between each other and never wait. The job that ends last delivers the letters, always in the same order, and begins the next round. So the result does not depend on the number of cores (`ManyWorkersOrOneMakeTheSameWorld`).
- **Letters.** Settlements act on each other only by `Letter`, which is at least one round on its way, along the roads at 1.6 blocks per second. Goods in a letter are in no ledger, so nothing is lost and nothing is made twice.
- **Leaders** (`Leader`) decide once a day, not all in the same round. They try divisions of labour and buildings on a copy of the ledger, let the same `Economy` run 12 days ahead, and take what their goals (`ILeaderGoal`, weighted by the `Personality`) like best. Of others they know only their `Beliefs`: what the last caravan saw, and how old that is.
- **Harvest.** Sowing takes seeds, which are a store of their own. Plots ripen as long as the player's plants do (the times are read from the block files, and better fields are faster), and only ripe plots that a farmer harvests give food and new seeds. How well a crop grows depends on temperature and moisture around the settlement.
- **Equipment.** A worker with a better tool gets more done, but not in proportion (`Economy.HelpOf`); tools wear out as their block files say. Watered and composted fields and greenhouses give more per plot and faster, and a greenhouse does not care about the climate.
- **Nature.** Wood and game around a settlement grow back slowly and get harder to find the less is left.
- **Weather and natural events** do not change anything yet. `Conditions` is the place for them: `Economy.Advance` takes how fast plants grow, how much they give and how much work gets done outside, and is always given `Conditions.Usual`.
- **Saving.** `societies.bin` in the world folder (`SocietyStore`), with goods and buildings by name, so mods can come and go. Land, names and neighbours follow from the planet again.

## Files

`Content/<Namespace>/Societies/*.json`. All files together make one set, so a mod adds a file with only what is new. Texts are `society.<kind>.<id>`, for example `society.good.food`.

| List | Properties |
| --- | --- |
| `goods` | `id`, `need` and `needPerPerson` (what a leader wants in the store), `worth` in trade, `room` (share of the store, usual 1). `food` must exist |
| `jobs` | `id`, `at` (`fields`, `forest`, `wild`, `rock`, `ore`, `workshop`, `site`), `gives` a good, `perDay` with bare hands on a good place, `tool` (kind), `usual` share of the workers |
| `tools` | qualities, worst first: `id`, `cost`, `effort`, `items` (kind to block; speed and uses come from there) |
| `crops` | `id`, `seed` (block; growing time and harvest come from its plant), `food` per harvested piece in days of one person, `habitat` as for wild plants (see [trees.md](trees.md)) |
| `buildings` | `id`, `cost`, `effort` in days of work, and what it does: `housing`, `room`, `seats` in a workshop, `field` (`plots`, `pace`, `yield`, `sheltered`). `replaces`: made from this building |
| `personalities` | `id`, `goals` (weight by goal: `people`, `supplies`, `progress`, `nature`), `trade` 0 to 1 |
| `names` | `first` and `second` halves of place names |

The buildings a settlement has on its first day are `house`, `field`, `workshop` and `store` (`SocietyFounding`).

## Extending the code

- **A goal of leaders:** a class with `ILeaderGoal`, one entry in `LeaderGoals.All`, and a weight in the personalities that care.
- **Something settlements do to each other:** a `LetterKind` and what happens when it arrives (`Trade.Receive`). Never read or write another settlement directly.
- **Something worth telling:** a `DeedKind` and a text on `VillagePage`.
- State that changes goes into `Ledger` (with `CopyFrom`) if leaders must be able to look ahead with it, else into `Settlement`; both need lines in `SocietyStore`.

## Numbers

Seed 7 (9 cities, 32 towns, 170 villages, 16 outposts) on one core of the cloud machine: about 2.8 ms per round, that is per 25 seconds, nearly all of it for the leaders. In 100 days (about 17 hours of play) the people grow from about 8,800 to 31,000, food is out 0.4 % of the time, and no place dies out.
