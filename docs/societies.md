# Settlements that live by themselves

On worlds with a planet, every city, town, village and outpost has people who eat, work, build and trade, whether a player is there or not. This file explains how that works, how to change it with JSON alone, and how to extend the code. The code is in `EdwinCraft.Core/Societies`, the game part is `EdwinCraft/Systems/Villages.cs`, `Traders.cs` and `VillagePage`.

State: people, work, stores, tools, fields, leaders, trade, the village page, buildings that go up in the world, people at work, gifts and orders of players, and caravans one meets on the road. Not built yet: war, new settlements, servers (they have no planet).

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

## Buildings in the world

The ledger only counts buildings. `SettlementBuildings` gives those built since the first day a place:

- After every round it compares, in jobs of 8 settlements, what the ledger has more than on the first day (`Settlement.Founded`) with what stands. So it does not matter how a building came about or whether a round was missed.
- `BuildingGround` looks for the spot: from the middle of the settlement outwards to 130 blocks, on ground as even as a village of the generator needs (`StructurePlacement.Fit`), off roads, paths and other buildings, and where a path can reach it. It only asks the terrain density, so no chunk is loaded. Without room a building stays a number, and three days later it is tried again.
- **A city** fills the free lots on its streets first (`BuildingGround.FindLot`), nearest to the market, with the buildings of its own that a building names in `city`. When none is left it grows in front of its walls, up to 230 blocks from the market, where a path can reach a road, a gate or someone who built before. The streets, the ground between them and 24 blocks in front of each gate stay as they are. Only a city gets the houses of a city.
- `StructurePlacement.Add` joins it to the buildings that were planned. Chunks generated from then on hold it, on every level of detail, and the people of a new house appear like those of the old ones. `StructureChanges` patches the chunks that exist already, loaded or only saved (`ChunkProvider.Rewrite`), and waits while a player stands there. `Trees.Clear` takes the trees away.
- What is being built is shown in stages (`StructureSite.Layers`): even ground, walls, everything but the top of the roof, done. Better fields take the place of the old one. An improved field of the first day stays as it was and the better one is laid beside it.
- **What players built** (`PlayerCamps`) is found by comparing the chunks they changed with what the generator makes there. A block with `tag:camp` (chest, bed, workbench, furnace, field and so on) keeps everything joined to it and 8 blocks around it. Without one, a build of more than 24 blocks stays. Smaller ones and heaps of loose blocks (`tag:loose`: earth, sand, snow, logs) may be built over; their material is lost so far.
- **Coming back.** `Visits` remembers how a player left each settlement. After half a day or more away a line on the screen tells what is new, and the village page keeps it.
- `settlement_buildings.bin` (`BuildingStore`) holds the places and the visits. If it is lost, everything gets a place again.

## Players

`Dealings` is everything that passes between a settlement and the player. It works on the ledger at once, under the lock of the settlement, so the village page shows the result right away.

- **Goods and items.** A good lists the `items` that count as it, and how much of it each is; `perFood` adds everything edible, also of mods. `paysWith` is the item players are paid with.
- **Gifts** go into the store as far as there is room. On the village page (key V, or the button when talking to someone who lives there) the player gives what they carry.
- **Orders.** Once a day, after building and trading, a leader asks for up to two goods of which there is less than 90 % of the need, if there is another good to pay with. The payment is taken out of the ledger at once and kept in the order, so it is always there. Parts are paid as they come. After five days what is left goes back to the store. A good that is missing is paid with up to 2.5 times its worth; a caravan may get more.
- **Esteem** (`Settlement.Esteem`, -1 to 1) grows with gifts and more with orders, by what they are worth to the settlement and per head, and falls with every hit on someone who lives there. `Standing` names the steps. Who is liked is paid more; who is not welcome gets no trades and favours until they make up for it.

## People at work

The people one meets do what the ledger says. `Occupations.JobOf` gives each house a job by its seed, in the shares of the ledger, so about 40 % (children and old people) have none. `WorkPlaces` finds the place for it: before a field, a workshop or the building site, at a tree nearby, or outside the village for hunters, stonecutters and miners. Smiths without a visible workshop work before their house, and builders stay at home when nothing is being built that one can see. `VillageLife` sends them there in the morning with the best tool the settlement has in their hand. What they do is only shown: they fell no trees and dig no holes, the ledger counts the work.

## Caravans on the road

A caravan is a letter; `Caravans` tells where on the road it is, and `CaravanPeople` lets two people walk there while a player is near. The ledger stays the truth: seen or not, a caravan arrives in the same round.

- **The way.** `RoadNet` holds the roads and trails of the planet as a net. `SocietyFounding` finds the neighbours in it, and `RoadNet.Line` gives the shortest way between two settlements, bent like the road one sees. A letter that is half its time on the way is half the way along. Ways are only looked for when a caravan may be near, and then kept.
- **The people.** They appear up to 60 blocks from the player and walk after a spot that moves on ahead of them (`Npc.Journey`). Who was held up hurries; who falls more than 24 blocks behind is taken along. They carry the most valuable goods of the cargo in their hands (`paysWith`). At the goal they turn round with what they got; back home they become people like all others there.
- **Talking.** They first say where they come from, where they go and what they carry. The village page lists the caravans of the settlement and when they arrive.
- **Going along.** Who stays within 24 blocks for half the way, and at least two minutes, is thanked at the end of it with some esteem.
- **Robbing.** Each hit costs esteem in the caravan's home. A carrier who is knocked out drops their share of the cargo, half of it each, as items; only that much is missing when the caravan arrives (`Dealings.Rob`). It costs much esteem and stands among what happened there.

Nobody but the player attacks caravans yet.

## Files

`Content/<Namespace>/Societies/*.json`. All files together make one set, so a mod adds a file with only what is new. Texts are `society.<kind>.<id>`, for example `society.good.food`. A job has two: `society.job.<id>` for all who do it and `society.who.<id>` for what one of them does.

| List | Properties |
| --- | --- |
| `goods` | `id`, `need` and `needPerPerson` (what a leader wants in the store), `worth` in trade, `room` (share of the store, usual 1), `items` (block or item to amount), `perFood` (amount per point of `food` of everything edible), `paysWith` (one of the items). `food` must exist |
| `jobs` | `id`, `at` (`fields`, `forest`, `wild`, `rock`, `ore`, `workshop`, `site`), `gives` a good, `perDay` with bare hands on a good place, `tool` (kind), `usual` share of the workers |
| `tools` | qualities, worst first: `id`, `cost`, `effort`, `items` (kind to block; speed and uses come from there) |
| `crops` | `id`, `seed` (block; growing time and harvest come from its plant), `food` per harvested piece in days of one person, `habitat` as for wild plants (see [trees.md](trees.md)) |
| `buildings` | `id`, `cost`, `effort` in days of work, and what it does: `housing`, `room`, `seats` in a workshop, `field` (`plots`, `pace`, `yield`, `sheltered`). `replaces`: made from this building. `look`: the structure files it may look like (one of its biomes is preferred), or `home` for the houses people have there; without it nobody sees it. `city`: what it is in a city (`house`, `workshop`, `store`, `inn`), where it may take a free lot |
| `personalities` | `id`, `goals` (weight by goal: `people`, `supplies`, `progress`, `nature`), `trade` 0 to 1 |
| `names` | `first` and `second` halves of place names |

The buildings a settlement has on its first day are `house`, `field`, `workshop` and `store` (`SocietyFounding`).

Structures only settlements build have `"grown": true` in their file (`Structures/greenhouse.json`); the generator leaves them alone. If one building replaces another, both need the same width and depth.

## Extending the code

- **A goal of leaders:** a class with `ILeaderGoal`, one entry in `LeaderGoals.All`, and a weight in the personalities that care.
- **Something settlements do to each other:** a `LetterKind` and what happens when it arrives (`Trade.Receive`). Never read or write another settlement directly.
- **Something worth telling:** a `DeedKind` and a text on `VillagePage`.
- State that changes goes into `Ledger` (with `CopyFrom`) if leaders must be able to look ahead with it, else into `Settlement`; both need lines in `SocietyStore`.

## Numbers

Seed 7 (9 cities, 32 towns, 170 villages, 16 outposts) on one core of the cloud machine: about 2.8 ms per round, that is per 25 seconds, nearly all of it for the leaders. In 100 days (about 17 hours of play) the people grow from about 8,800 to 31,000, food is out 0.4 % of the time, and no place dies out.

Finding places takes 0.3 ms per job of 8 settlements on average, 11.6 s for 60 days together with the planning of the settlements themselves (260 ms at worst, for a job that first plans several cities), in the background. After 60 days 92 % of the new houses and more than 94 % of all other buildings have found a place; cities ran out of room first. Since they fill their lots and grow in front of the walls, 27 cities (seeds 1, 3 and 7) that each get 40 houses, 10 fields and 8 others at once find room for 97 % of the houses and 89 % of the fields; on seed 7 it was 35 % and 42 % before. Finding one place takes 90 ms at worst.
