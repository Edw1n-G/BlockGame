# Mod packs

A mod is a folder with a `mod.json`. It adds content (blocks, recipes, structures, characters, textures, sounds, texts and so on) and can change or remove content of the game and of other mods. Two examples that build on each other are in [mods-examples](mods-examples); the tests load them. Mods can also change how the UI looks. Mods with code (C#) do not exist yet.

## Where mods go

- The game: `mods/` in the folder of the player's data (`%LOCALAPPDATA%\EdwinCraft\mods` on Windows, `~/.local/share/EdwinCraft/mods` on Linux). The page "Mods" in the start menu opens it, lists all mods, switches them on and off and changes their order. Changes there apply to the next world that is started.
- The dedicated server: `mods/` in the folder it is started in, another one with `--mods DIR`, none with `--mods none`.
- Frame benchmarks never load mods.

## mod.json

```json
{
  "id": "gems_plus",
  "name": "Gems Plus",
  "version": "1.0.0",
  "authors": ["Someone"],
  "description": "Builds on Gems.",
  "side": "both",
  "requires": { "gems": { "min": "1.2", "max": "1.9" } },
  "optional": { "other_mod": "2.0", "core": "0.12" },
  "withoutFeatures": ["core:fishing"]
}
```

- `id` (2 to 40 of `a-z 0-9 _ -`) is the namespace of the content: `Blocks/ruby.json` of the mod `gems` is the block `gems:ruby`. The folder may have any name.
- `requires` names mods that must be there, `optional` those that may be missing. The mod loads after both. Versions are `{ "min", "max" }`, both inclusive and both optional, or just `"1.2"` for a lowest version. A highest version covers everything below it: `"max": "1.9"` admits 1.9.5 but not 1.10. An optional mod with a wrong version is a problem, too. The game itself is the mod `core`; naming it is only needed to ask for a version.
- `withoutFeatures` switches features off: those of the game (`core:...`, named like their classes in `EdwinCraft/Systems`: `DoorLeaves` is `core:door_leaves`) or of a mod named in `requires` or `optional`. What the game cannot do without stays (`core:camera_rig`, `core:multiplayer`, `core:belongings_sync`, `core:world_rules_tick`), and the console says so. On a server this concerns only what runs in the player's game, not what the server does itself (growing plants, chests).
- `side`: `both` (default), `client` (only looks and sounds: textures, sounds, music, texts, the look of the UI, and how a block looks) or `server` (only characters and smelting). A client mod may be on one player's computer only; a dedicated server skips it. A server mod need not be on the players' computers.
- Unknown fields are refused, so that a typo shows.

## Content

The folders are those of `Content/Core` (see section 6 of [Documentation.md](../Documentation.md)): `Blocks`, `Textures`, `Recipes`, `Smelting`, `Goals`, `Structures`, `Caverns`, `Biomes`, `Characters`, `Trees`, `Sounds`, `Music`, `Text`. Block pictures must be as large as those of the game (32x32).

## Changing other mods

`Changes/<id>/...` holds changes to the files of another mod or of `core`, at the same path as the original. The other mod must be named in `requires` or `optional`; `core` need not be. Changes to an optional mod that is missing are skipped.

- An object changes only the fields it names; `null` takes a field away:

  ```json
  { "properties": { "hardness": 1.5, "wobble": 0.05 } }
  ```

- A list is replaced as a whole, or changed in parts:

  ```json
  { "remove": [{ "output": "gems:ruby_lamp" }],
    "change": [{ "match": { "output": "core:glass" }, "set": { "count": 2 } }],
    "add": [{ "output": "gems:ruby", "count": 1, "inputs": { "core:stone": 9 } }] }
  ```

- `{ "remove": true }` removes the file, and with it the block. Recipes with it go away, structures and caverns do without it, slabs and stairs made of it go as well.
- Any other file (`.png`, `.wav`) replaces the original.

A change that finds nothing (the other mod was updated) does no harm; the page "Mods" shows a warning.

## The look of the UI

`Content/Core/Ui` holds everything the menus and the display in the game are drawn with. A mod changes it with files of the same name in `Changes/core/Ui`; `"side": "client"` is enough.

- `theme.json`: `colors` (`"#rrggbb"` or `"#rrggbbaa"`), `fonts` (files in `Ui/Fonts`), `sizes` of text in points, `pixel` (how many points a pixel of the pictures is wide), `frame_corner` (the part of `frame.png` that is not stretched, in its pixels), `grain` and `vignette` (0 to 1), and `places`: which part of the screen something sticks to (`top_left`, `top`, `top_right`, `left`, `center`, `right`, `bottom_left`, `bottom`, `bottom_right`) and how far it is moved from there.

  ```json
  { "colors": { "title": "#3f8fd0" }, "places": { "minimap": { "anchor": "bottom_left", "x": 16, "y": -16 } } }
  ```

- Pictures of any size: `surface.png` (repeated behind menus), `frame.png` (its corners stay, its edges are stretched), `slot.png` and `slot_selected.png` (drawn 48 points wide), `highlight.png` (behind the chosen line), `title.png` (start menu, cut to fit the window), `vignette.png` and `grain.png` (repeated).
- A new font lies in the mod's own `Ui/Fonts/` and is named in `theme.json`. Letters it lacks come from the built-in fonts.

New pages and other parts need code, so they have to wait for mods with C#.

## Order and conflicts

Mods load after those they name, otherwise in the player's order, otherwise by id. When two mods change the same value, the later one wins. If the later one names the earlier one, that is intended. If they do not know each other, the page "Mods" shows a conflict, and the player decides with "load earlier" and "load later".

## Settings

An optional `settings.json` describes what the player may choose:

```json
{ "veins": { "type": "number", "name": "Ruby veins", "description": "Per chunk.", "default": 2, "min": 0.5, "max": 8, "step": 0.5 } }
```

The player changes them in the settings, tab "Mods", in the start menu and in the game; the game draws that tab from this file. A change counts for the next world that is opened. `Text/<language>.json` of the mod can translate a setting: `mod.<id>.<key>` for the name, with `.hint` for the description and `.<choice>` for a choice.

Types are `bool`, `number` (`min`, `max`, `step`), `choice` (`choices`) and `text`. All JSON files of the mod use a value with `{ "setting": "veins" }` in its place. The choices are kept apart from the mod in `mod-settings/<id>.json` (beside `mods/`), as `{ "veins": 3 }`, so an update does not lose them. On a server everybody needs the same values, except for settings with `"personal": true`.

## Mistakes and missing mods

A mod with a mistake is left out together with the mods that need it, and the rest loads. The page "Mods" and the console say which file it is.

Blocks of a mod that is gone stand in the world as the block with the role `placeholder` ("Lost Block"). They keep their name and come back with the mod, unless they were replaced meanwhile. Items stay in the saved inventory in the same way. A server does the same with the belongings it keeps for its players.

## Multiplayer

A client joins only with the same mods, versions and settings as the server, not counting client and server mods. Otherwise the join panel lists what the server needs and what is too much.
