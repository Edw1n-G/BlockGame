# EdwinCraft Documentation

## 1. Overview

EdwinCraft (solution `EdwinCraft.sln`, project `EdwinCraft`, root namespace `EdwinCraft`) is a voxel terrain engine/game written in C# on Silk.NET (OpenGL 4.6) with an Egui.NET UI layer. It streams cubic 16×16×16 chunks around the player, generates terrain from 3D FastNoise2 density fields on background threads, meshes chunks with per-vertex ambient occlusion and a fixed light per face direction (`faceShade` in `shader.vert`: top 1.0, ±Z 0.85, ±X 0.7, bottom 0.55), and lets the player break and place blocks via voxel raycasting.

This document describes the implementation and layout. [AGENTS.md](AGENTS.md) defines coding constraints; [docs/benchmarking.md](docs/benchmarking.md) owns performance workflows and gates; [docs/benchmark-history.md](docs/benchmark-history.md) retains measured results.

| Topic | Value |
|---|---|
| Language / runtime | C#, `net10.0`, nullable + implicit usings enabled, unsafe code allowed |
| Windowing / input / GL | Silk.NET 2.23.0 (`Windowing`, `Input`, `OpenGL`) |
| UI | `Egui.Silk.NET` + `Egui.Silk.NET.OpenGL` 0.10.5 (package integration, see §7) |
| Noise | FastNoise2 1.1.1 (`903c1f2`), platform-native library through `FastNoise2.cs`; see §2 |
| Images | StbImageSharp (textures) |
| Chunk size | 16×16×16 blocks (`ChunkData.ChunkSize`) |
| World bounds | X/Z: a wrap-around planet `2 × MapSize` chunks wide (`GameSettings.WrapWorld`, default on, see §10.1), or limited by `GameSettings.MapSize` (in chunks, default 512) when off; Y unbounded |
| Chunk model | "Cubic chunks": chunks stack in Y as well as X/Z |
| Platforms | Windows/Linux x64 native binaries; OpenGL 4.6 core is requested explicitly. DPI calls remain guarded by a Win32 handle check. |

## 2. Quick start

Requirements: .NET 10 SDK, a GPU/driver with OpenGL 4.6, the matching native libraries next to the executable (the csproj copies them).

```
dotnet restore EdwinCraft/EdwinCraft.csproj
dotnet run --project EdwinCraft/EdwinCraft.csproj
```

The working directory must allow `Content/` to be found. `BlockRegistry.ResolveContentRoot` tries `./Content`, `<AppBase>/Content`, `<cwd>/EdwinCraft/Content`, `<cwd>/../EdwinCraft/Content`. The projects copy the block JSON, PNG textures and shaders to the output directory. Shaders are loaded from `Graphics/Shader/` under the executable directory.

Headless correctness tests (Windows/Linux x64, pinned SDK from `global.json`; no GL context required):

```
dotnet test --solution EdwinCraft.sln -c Release
```

### Native library provenance and selection

The supplied builds are FastNoise2 **1.1.1**, source commit
[`903c1f2d2f9d53ddce94cd223f32727d9ab3aeaa`](https://github.com/Auburn/FastNoise2/commit/903c1f2d2f9d53ddce94cd223f32727d9ab3aeaa)
(upstream commit message: “Bump v1.1.1”), licensed under [MIT](licenses/FastNoise2-LICENSE).
The version attribution comes from the supplied library set; the hashes below identify
the exact binaries, without claiming a reproducible source-to-binary verification.

`Directory.Build.targets` selects `native/<RuntimeIdentifier>/` (or the SDK host RID
when no target is supplied), flattens the matching libraries into output/publish,
and propagates them to tests/benchmarks through project references. Supported RIDs
are `win-x64` and `linux-x64`. Cross-publish with an explicit `-r`; Linux needs its
normal C/C++ runtime and a display/OpenGL driver for the game. CPU tests need no display.
Clean the build when replacing native libraries to avoid stale output copies.

`NodeEditorIpc` is called by `EdwinCraft/Terrain/NodeEditor/NodeEditorLink.cs` for the
optional live link to the FastNoise2 Node Editor (start menu setting, off by default). The old project-root DLLs were removed.

Sound uses OpenAL Soft from the NuGet package `Silk.NET.OpenAL.Soft.Native` (LGPL-2.0-or-later, loaded dynamically; see [licenses/OpenAL-Soft-NOTICE.txt](licenses/OpenAL-Soft-NOTICE.txt)), so it is not part of this table.

| Native file | SHA-256 |
|---|---|
| Core `native/win-x64/FastNoise.dll` | `B41124E53B4211326DAA425A9AFE3DD3A9252FAFEA8E32E8A196CB651A8FFAD9` |
| Core `native/linux-x64/libFastNoise.so` | `77140F976F0877435BF12AC4B454655EC42F0AECD1797582E22A5DEA9069359C` |
| App `native/win-x64/NodeEditorIpc.dll` | `A1B4CEBAE3EF7D3345F8AD2C1AEB86B30388A6FB7A549C6A5E4C73509A51C167` |
| App `native/linux-x64/libNodeEditorIpc.so` | `BF72BF83EB1EDDF37EFE54205AB1CB88FE504289B038180DC142D85EB281B71F` |

### Controls (defaults from `ActionCatalog`; change them under "Steuerung" in the start or pause menu)

| Input | Action |
|---|---|
| W / A / S / D | Move (horizontal, relative to look direction) |
| Space / Left Shift | Up / Down |
| Mouse | Look (mouse is locked/raw when the game starts) |
| Left / Right mouse | Destroy block / place block (reach 5 blocks). While walking, breaking takes time: hold the button on the block for `hardness × 0.75` s (block JSON `properties.hardness`: stone and wood 1.5 s, dirt 0.75 s, grass and snow 0.38 s, leaves 0.15 s, at least 0.1 s; `BlockMining`) while cracks spread over it (`crack.vert/frag`, drawn by `BlockHighlight.DrawCracks`); looking away or letting go starts over. Flying breaks instantly. |
| Left mouse on a character | Punch an NPC or another player within 3.5 blocks (`Combat`, before any block behind it; one punch per 0.45 s while held). NPCs are knocked back, flash red and run away; after 5 punches they fall over for 5 s and get up healed. Other players are punched through the server (`HitPacket`, checked by `ServerCombat`: reach 4.5, 0.35 s cooldown), which shoves them and sends `PlayerHitPacket` to everyone; a walking player loses one heart. |
| F | Toggle mouse lock (needed to use Egui windows in game) |
| F1 | Toggle debug free camera |
| Esc | In game: pause menu (Weiter, Zurück zum Hauptmenü, Spiel beenden, Steuerung); movement, block actions and the day cycle stop and the mouse is freed. In the main menu: quit. |
| G | Toggle walking (gravity, collision, Space jumps) / flying |
| Left Ctrl (hold) | Sprint: walking 8 instead of 5 blocks/s, flight 3× `PlayerMoveSpeed`; while also moving forward the field of view eases to 12 % wider (`Renderer.SprintFovBlend`, rate 8/s) |
| 1–9 / mouse wheel | Select the block to place; the hotbar shows each block as a small isometric cube drawn from its top, front and right textures (`BlockIcon.Render`, cached as Egui textures by `HotbarIcons`), with the selected block's name above it. While walking, each slot also shows how many of that block the player carries (`PlayerCharacter.Inventory`): breaking a block while walking collects it (water excluded), placing while walking uses one up and is refused at 0 (slot icon dimmed). Flying is unlimited and neither collects nor uses blocks. Counts are capped at 999 and saved by block name in `player.json` (`Inventory`). E opens the crafting menu while walking (it pauses the game like Esc; E or Esc closes it): recipes are listed in `Crafting.Definitions` by block name (1 tree log → 4 wood planks, dirt + tree leaves → grass, snow → water, 3 wood planks + tree leaves → lantern) and a recipe whose blocks don't exist is left out. Crafting uses up the inputs and is refused when an input is missing or the output would pass 999. |
| F2 | Screenshot: the finished frame (with UI) is written as a PNG (`PngWriter`) to `screenshots` next to the `saves` folder |
| M | Show / hide the minimap (top-right, on by default, not saved): `Minimap` draws a 96×96-block top-down map around the player (north up, one pixel per block, shown at 192 points with nearest sampling) and an arrow for the view direction. `MinimapImage.Build` (Core) scans each column down from 24 blocks above the eyes for up to 64 blocks: the colour is the average of the top block's top texture, slopes facing north are lit and facing south darkened, water is looked through to its floor and gets darker with depth, and unloaded columns stay transparent. It is rebuilt every 0.4 s on a worker thread (the scan took about 5 ms in the container, a visible main-thread hitch); the main thread only uploads the finished 96×96 image. |
| F3 | Hide / show the debug overlays (throughput, Engine and Player Settings, Player Information); the crosshair, hotbar and pause menu stay (`UIManager.ShowDebugUi`, not saved) |
| F5 | Third person: `Game.ThirdPersonCamera` follows the player's look from up to 4 blocks behind the eyes (shortened in front of terrain by stepping back in 0.1-block steps against `World.IsSolidForMovement`). The player is drawn as the low-poly `player` character (see 6.5) turned to the horizontal look direction, with its head following the look pitch, also while the debug camera is on. Aiming, breaking and placing still use the eyes. Off when F1 is pressed |
| F6 | With the Node Editor live link enabled: send `NoiseCalculator.CurrentNodeTree` to a running FastNoise2 Node Editor as an import request (`NodeEditorLink.SendImportRequest`), which adds the tree to its node graph |
| F7 | With the Node Editor live link enabled: start the FastNoise2 Node Editor with the current tree (`fnEditorIpcStartNodeEditor`, `--import-ent`). The executable is `FASTNOISE_NODE_EDITOR` if set, else `NodeEditor` next to the game or in `../bin`; logs when it is not found |
| F8 | With the Node Editor live link enabled: copy `NoiseCalculator.CurrentNodeTree` to the clipboard (`IKeyboard.ClipboardText`) and write it to the console, so a live-edited tree can be kept, for example as `GameSettings.Worldtype` |
| F9 | Wireframe: `Renderer.Wireframe` draws the terrain with `PolygonMode.Line` (sky, figure, particles and outline stay filled), showing the face quads of each chunk mesh; not saved |
| F10 | Chunk border: `Renderer.ChunkBorders` outlines the 16³ chunk around the camera in yellow (reuses the block outline shader with `uSize`/`uColor`); not saved |
| F4 | LOD colors: `Renderer.LodColors` tints terrain by LOD level after the fog (LOD0 white, 1 green, 2 blue, 3 yellow, 4 orange, 5 red, 6 purple, 7 cyan) and draws smooth-terrain skirts magenta, so level borders and where skirts are drawn show at a glance; not saved |
| F11 / F12 | Fullscreen / borderless fullscreen |

The block within reach (5 blocks) under the crosshair is outlined each frame (`BlockHighlight`, generated line vertices, `highlight.vert/frag`; skipped in frame benchmarks). Right click places the selected block (default `core:dirt`); grass directly under a placed block turns into dirt unless the placed block is water or leaves (`PlayerCharacter.CoverGrass`). Grass grows back slowly: `GrassSpread` checks 40 random columns per second within 24 blocks of the player (16 blocks up and down) and turns the highest dirt block with air above into grass when grass touches it (the 8 neighbours, one block higher, level or lower), so bare dirt next to a meadow greens over in about a minute per block of distance; regrown blocks are ordinary edits and get saved. Off while a Node Editor live tree is shown and in frame benchmarks. Breaking a block throws 12 debris pieces (`BlockParticles`, CPU simulation with gravity; pieces stop at walls, rest on the ground and sink in after 1.6 s; the same pieces make the splash and the soil thrown up when the walking player falls into water or lands hard, see `ImpactDetector` and the `ImpactEffects` system, at most 1024) drawn as textured point sprites showing a quarter of the block's top texture (`ParticleRenderer`, `particle.vert/frag`). Holding left or right click repeats breaking or placing every 0.2 s after a 0.3 s delay (`PlayerCharacter.UpdateHeldActions`, at most one repeat per update). Keys 1–9 select the n-th registered block by ID (air excluded) and the mouse wheel cycles through all of them; middle click picks the block under the crosshair (`PlayerCharacter.PickBlock`); the Player Information window shows the selection and the walk/fly mode. There is no inventory.
The block within reach (5 blocks) under the crosshair is outlined each frame (`BlockHighlight`, generated line vertices, `highlight.vert/frag`; skipped in frame benchmarks). Right click places the selected block (default `core:dirt`); grass directly under a placed block turns into dirt unless the placed block is water or leaves (`PlayerCharacter.CoverGrass`; there is no regrowth). Breaking a block throws 12 debris pieces (`BlockParticles`, CPU simulation with gravity; pieces stop at walls, rest on the ground and sink in after 1.6 s; the same pieces make the splash and the soil thrown up when the walking player falls into water or lands hard, see `ImpactDetector` and the `ImpactEffects` system, at most 1024) drawn as textured point sprites showing a quarter of the block's top texture (`ParticleRenderer`, `particle.vert/frag`). Holding left or right click repeats breaking or placing every 0.2 s after a 0.3 s delay (`PlayerCharacter.UpdateHeldActions`, at most one repeat per update). Keys 1–9 select the block in that hotbar slot (`Hotbar`: the slots start with the first nine blocks by ID), the mouse wheel cycles through all blocks, and middle click picks the block under the crosshair (`PlayerCharacter.PickBlock`); a block chosen with the wheel or middle click that is not on the hotbar goes into the selected slot, so every block reaches a number key however many blocks exist. The slots are saved by block name in `player.json` (`Hotbar`); the Player Information window shows the selection and the walk/fly mode. There is no inventory.

## 3. Repository layout

```
EdwinCraft.sln
README.md, Documentation.md, AGENTS.md
EdwinCraft/                         main project (Exe)
├─ Program.cs                     entry point (class "Program") → StateManager.Run()
├─ native/{win-x64,linux-x64}/     NodeEditorIpc native builds
├─ States/                        StateManager, IStates, Menu, Game
├─ Systems/                       IGameSystem features: CameraRig (F1, F5), Weather, Ambience, GrassRegrowth, Screenshots, DensityProbe, NodeEditorSession
├─ Diagnostics/                   FrameBenchmarkCommand, FrameBenchmarkOptions, FrameBenchmarkRun, GpuFrameTimer
├─ Window/WindowSetup.cs           window creation, fullscreen/borderless, fps/vsync hooks
├─ Graphics/                       Renderer, ShaderManager, Shader, Frustum,
│                                  Chunks/, UI/, Shader/
├─ Input/                         InputManager, GameEguiIntegration
├─ Player/                        PlayerCharacter, Camera, PlayerMovement, RealMovementInput
├─ Terrain/Selection/              ChunkRequestor
├─ Textures/                       BlockTextureLoader, TextureArray
└─ Content/
   └─ Core/                        namespace "core"
      ├─ Blocks/*.json             one file per block, plus roles.json (which block does which engine job)
      ├─ Recipes/*.json            crafting recipes
      ├─ Text/<language>.json      UI texts (key to text), de is the default
      ├─ Textures/*.png            one PNG per texture (all must share one size)
      ├─ Sounds/*.wav, Music/*.ogg sound effects and music (loose files)
      ├─ Characters/*.json, *.glb  player and NPC models
      └─ images/me.png             menu portrait (the only embedded resource)
EdwinCraft.Core/                    graphics-free library
├─ Engine/                         EngineContext, EngineSession
├─ Blocks/                         BlockRegistry, BlockDefinitionLoader, BlockRoles
├─ Common/                         ChunkCoord, CoreAvailability, MathHelper
├─ Diagnostics/                   FrameMetrics, ChunkPipelineMetrics, FrameBenchmarkSummary, BenchmarkEvidence
├─ Player/                        IMovementInput, MovementSample, ScriptedMovementInput
├─ Jobs/                           JobScheduler, JobPriority, IJob, JobContext, ChunkLoadOrGenerateJob, MeshGenerateJob
├─ Settings/                       GameSettings
├─ PhysicsSystem/                  Physics, Raycaster, raycast results, AABB
├─ Terrain/                        ChunkData, World
│  ├─ Chunks/                      ChunkProvider, lifetime/mesh coordination, queues/pools, GPU interfaces
│  ├─ Selection/                   ChunkSelection, ChunkSelectionPlan
│  ├─ Generation/                  TerrainGenerator, Noise/
│  ├─ Lod/                         LodTree (octree rules), LodStreamer (loads what the view requests), LodGrid (flat node array addressing), LodNodeSlots
│  └─ Meshing/                     BaseMesher, Lod0Mesher, Lod1Mesher, Lod2Mesher, RowMasks, FaceGroups, SurfaceNets
└─ native/{win-x64,linux-x64}/      FastNoise2 native builds
EdwinCraft.Networking/              multiplayer protocol (no game wiring yet): Protocol, PacketCodec, packets,
                                   INetworkTransport + LiteNetTransport (LiteNetLib 2.1.5), NetworkServer/NetworkClient handshake
EdwinCraft.Server/                  dedicated headless server (Core + Networking only): DedicatedServer, EditStore, Program (--port --seed --max-players --bots --seconds --edits)
EdwinCraft.Tests/                   xUnit v3 / Microsoft.Testing.Platform executable
EdwinCraft.Benchmarks/              BenchmarkDotNet executable (Release, Windows/Linux x64)
├─ Harness/                        discovery, execution and evidence
├─ Workloads/                      versioned CPU fixtures and frozen terrain
└─ Comparison/                     comparison gates, frame reports, memory comparisons and deterministic controls
bench.ps1                          PowerShell launcher for BenchCli
docs/                              benchmarking.md, benchmark-history.md
```

Namespaces follow their folder paths under each project's root: `EdwinCraft`, `EdwinCraft.Core`, `EdwinCraft.Networking`, `EdwinCraft.Server`, `EdwinCraft.Tests`, and `EdwinCraft.Benchmarks`. Source comments and XML documentation use English.

Core contains CPU engine logic and GPU interfaces, with no OpenGL, windowing, input-device or image-library dependencies. The app implements `IChunkGpuMesh` and `IChunkGpuMeshFactory` in `Graphics/Chunks/` (`GlChunkMesh`, `GlChunkMeshFactory`); `ChunkVertexLayout` configures GL attributes there. Core owns the packed layout constants in `ChunkVertexFormat`. Headless `EngineSession`s supply `NullChunkGpuMeshFactory`.

All content lives in `EdwinCraft/Content/` (blocks, roles, recipes, textures, sounds, music, characters, world-type placeholders and menu image) and is copied under the executable's `Content/`; Core reads the JSON from there but does not load image data.

### Networking (groundwork)

`EdwinCraft.Networking` is step D of docs/networking-plan.md: the transport and the connection protocol, not yet used by the game. `INetworkTransport` (start, connect, poll events into an `ITransportEventSink` on the owner thread, `TrySend` with an admission result, disconnect, stop) hides LiteNetLib; `LiteNetTransport` is the only file that uses it (4 channels, no unsynced events, readers recycled after the sink returns, reliable-queue backpressure). `Protocol` fixes the version, packet ids, channels (0 control, 1 sequenced player stream, 2 world, 3 chunk segments) and limits. `PacketCodec` encodes packets field by field (little-endian, length-prefixed UTF-8) and decodes with bounds, enum and finite-float checks, returning an error instead of throwing. Packets: `Hello` (protocol version, name, `BlockManifest` fingerprint), `Welcome` (connection generation, world session id, player id, `WorldDescription` = world settings and session rules), `Reject` (reason), `Ready`, `Goodbye`, `InputBatch` (numbered commands with quantized axes, yaw, pitch, sprint, wanted walk mode) and `PlayerSnapshot` (server tick, acknowledged command or none, per player feet, view, mode, vertical speed, on-ground and a teleport epoch). `NetworkServer` runs the handshake with a deadline, checks version, content fingerprint, name and capacity, assigns player ids and generations, keeps a rejected or kicked peer for `LingerSeconds` so the reason arrives, and passes joined players' packets of the current generation on. `NetworkClient` goes Disconnected → Connecting → Handshaking → Synchronizing (welcomed) → Playing (first player snapshot) with connect and handshake deadlines; world sync comes with a later step. `BlockManifest` (Core) lists block IDs and names with a fingerprint; clients must match exactly. Player replication (change E): Core `PlayerSimulation` steps a `PlayerSimState` (feet, vertical speed, on ground, yaw, pitch, walking) by one `PlayerCommand` per 60 Hz tick, walking through `PlayerBody` (`Restore` loads a state) and flying through `PlayerMotion.FlightOffset`, deterministically. `ServerPlayers` admits input batches from their owner (generation checked), runs one command per tick, ignores duplicates and replays, drops commands more than 256 ahead, keeps at most 8 waiting (older ones count as lost, so a backlog adds no speed), waits 4 ticks for a missing command and then runs neutral input, and builds snapshots with the acknowledged command; `Teleport` bumps the epoch. `ClientPlayers` predicts its own commands immediately, sends the newest 8 unacknowledged ones each tick, and on a snapshot restores the server state and replays the rest (`LastCorrection`); remote players are interpolated 6 ticks behind the newest snapshot, held (never extrapolated) past it, reset on a new epoch and dropped when they leave a snapshot. Sequence numbers and ticks compare with serial arithmetic (`Sequence`). `PlayerReplicationServer` (network + `FixedTick` + `ServerPlayers`, snapshots every 3 ticks = 20 Hz) and `PlayerReplicationClient` (network + `ClientPlayers`, one predicted command per tick) take real elapsed time, so the server tick never depends on a frame rate. The game does not use them yet (host/join UI and world sync are later steps).
Dedicated server (`EdwinCraft.Server`, `dotnet run -c Release --project EdwinCraft.Server -- --port 25570 --seed 1 --bots 2`): `DedicatedServer` loads the block files (copied from `EdwinCraft/Content`, JSON and PNG names only), takes collision from Core `TerrainCollision` (chunks generated from the seed on first use, cached up to 4,096, `SurfaceY` finds the spawn at the origin), and runs `PlayerReplicationServer` over `LiteNetTransport` with real elapsed time and a 1 ms sleep per loop. It logs joins, leaves and a status line every 10 s; Ctrl+C kicks everyone with a goodbye and stops. `--bots N` starts N in-process UDP bot clients that walk small circles near the spawn, to try the server without the game; `--seconds N` stops after N seconds. Block edits are saved by `EditStore` to `server-edits-<seed>.bin` in the working folder (`--edits FILE` picks another file, `--edits none` keeps them in memory): loaded at start (a broken file stops the server instead of overwriting it), saved every 60 s and on shutdown, written to a `.tmp` file and moved into place. The file stores block names, so content changes that shift ids keep it valid; unknown names are skipped. It does not reference the game assembly and needs no display. Chunk transfers are not served yet (clients generate terrain from the seed).
Clocks: the server owns time of day and weather (`ServerClock` around a `WorldClock`) and sends them in `WorldClock` on joining, every 5 s and right after a skipped night; the client takes them over (`WorldClock.Follow`, including the server's day length) and runs on in between. Going to bed sends `Sleep`: the server skips the night once every joined player used a bed within the last 60 s. The dedicated server keeps the clocks in `<edits file>.clock.json`. A player who switched day-night or weather off still sees neither.
Joining from the game: the start menu's "Mehrspieler" panel takes `host:port` and a name and connects (`NetworkClient` polled in `Menu.Update`; the content fingerprint comes from `BlockManifest`). On the welcome, `PendingJoin.ApplyWorld` sets seed, world graph, map size, generation toggles and fly speed from the server's `WorldDescription` and points `SaveDirectory` at `saves/multiplayer/<server>`, and the `Game` that starts takes the connection (`PendingJoin.Next`). The `Multiplayer` system (first in the update order) runs a `PlayerReplicationClient` with the local world's collision: `PlayerMovement.NetworkDriven` keeps turning the camera but stops moving the player, its newest command is sent once per 60 Hz tick (one packet per frame covering that frame's ticks plus 7 repeats), and the camera sits at the predicted eyes blended between ticks. Before the first command the local walk/fly mode is set to the server's. Other players are drawn with the player figure (`CharacterCast.UpdateRemotePlayers`, animated from their speed). The overlay's Server row shows players and the last correction, or why the connection ended; then local movement takes over again. Leaving restores the single-player settings (`PendingJoin.RestoreWorld`). Health and NPCs stay local for now.
Block edits: `BlockRules.Changed` reports every block a break or place changes (grass covered to dirt, falling blocks and the fluid that runs into the gap included, so only the player who dug simulates the flow; grass regrowth is not reported, since every side runs it). The `Multiplayer` system sends them as `BlockEdits` (world channel, reliable ordered, up to 1,024 changes of 13 bytes per packet). `ServerBlocks` accepts a change when the block id exists, the cell is within 12 blocks of the player's eyes on the server and the player is under 40 edits per second (token bucket, bursts of 80); it applies accepted changes through the server's world (`TerrainCollision.SetBlock`, kept across cache resets), broadcasts them to everyone in `BlockChanges` (the sender's copy confirms) and answers rejected ones with the server's block. A player who joins gets every edit so far. The client applies server changes straight to the world (not reported back); changes for chunks that are not loaded wait and are retried four times a second. The overlay's Server row counts applied blocks.
Tests: `NetworkProtocolTests` (round trips, every truncation, golden bytes, bad values), `NetworkHandshakeTests` on the in-memory `SimulatedNetworkTransport` (which can also lose and duplicate sequenced messages), `PlayerReplicationTests` (reproducible simulation, server rules, wraparound, prediction converging under loss and duplication, interpolation, teleport) and `UdpLoopbackTests` over real UDP on 127.0.0.1, including two clients walking and seeing each other.

## 4. Runtime architecture

### 4.1 State machine and lifecycle

- `Program.Main` first dispatches `--benchmark` commands. Parent repeats/sweeps return without a window; a child configures benchmark settings before `new StateManager().Run()`.
- `StateManager.Run` calls `WindowSetup.CreateWindow()`, hooks `Load/Render/Update/FramebufferResize`, runs the window loop, then disposes the window.
- `onLoad` creates the GL and input contexts, initializes the shared `InputManager`, binds window actions and enters `Menu`. Benchmark mode then schedules `Game` automatically via `StateChange`, applied at the end of the update.
- `StateManager.StateChange(IStates)` only stores `_nextState`; the swap (`TryExit()` of old, `Enter()` of new) happens at the end of `onUpdate`, once exit succeeds. A failed exit is retried on later updates with state callbacks and input dispatch suspended. Never switch states immediately.
- `IStates`: `Enter(GL, IInputContext, InputManager, StateManager)`, `Update`, `Render`, `FramebufferResize`, `TryExit`.
- `Menu`: Egui main menu (title "EdwinCraft", start / settings / quit), a settings window (render distance, world size), a controls hint box and the embedded portrait image. "Spiel starten" calls `StateChange(new Game())`.
- `Game`: owns the gameplay loop (see 4.2). Its idempotent `TryExit()` disposes UI, movement and player subscriptions, polls requestor shutdown, then polls context shutdown. Renderer-owned shaders and game-owned terrain textures are released after successful context shutdown. Window closing only requests cleanup: after the render/event loop unwinds, `WindowSetup.Run` retries shutdown while pumping events and keeping the native GL context alive. Input dispatch is suspended, and input, GL and the native window are disposed only after state cleanup succeeds. Zero-timeout shutdown polls do not log timeout warnings.
- `CloseEngine()` requests window closure. The Closing callback exits the active state before disposing the shared input and GL contexts.

### 4.2 Game state initialization (`Game.Enter`)

1. Uses the initialized `InputManager` supplied by `StateManager`, locks the mouse and binds the debug camera toggle for normal gameplay.
2. Creates `EngineContext(new GlChunkMeshFactory(gl), settings: GameSettings.Current)` and registers it with `EngineContext.SetGlobal`. The context initializes block definitions and discovers texture paths without GL.
3. Uses the context worker-core count and calls `BlockTextureLoader.Load(gl, registry)` to create the app-owned `TextureArray` on the main thread.
4. Creates `PlayerCharacter` at (0, 100, 0), `Renderer` (+ `Setup`), and `PlayerMovement`. Frame benchmarks supply their scripted input and starting pose.
5. Creates the Egui `Context` and `GameEguiIntegration`, which wraps the package integration.
6. Creates `ChunkRequestor` (subscribes to `PlayerCharacter.OnChunkChanged`).
7. Starts the `JobScheduler` with `CoreAvailability.GetCores()` workers and a `JobContext`.
8. Creates `UIManager`, then `_player.ForceChunkUpdate()` to trigger the first chunk request.

In normal play the window loop runs exactly one `Update` and one `Render` per drawn frame
(`WindowSetup` sets Silk's update and frame rates to 0), so movement and mouse look advance on
every frame. Silk's 60 Hz update fired on the first frame after each period, which at 100-240 fps
moved the camera only every 2nd to 5th frame (unevenly at 120 fps) and read as stutter. With VSync
on the buffer swap paces the loop; with VSync off `FramePacer` waits for the `FrameRate` cap with
evenly spaced deadlines. Camera, input, physics of the local player and visuals (particles, rain,
NPC animation) scale by the frame's delta time. World simulation that must not depend on the frame rate
(grass regrowth, Node Editor polling, autosave) runs in `Game.FixedUpdate` at the fixed tick
(`FixedTick`, `GameSettings.UpdateRate` = 60 Hz, at most 5 catch-up steps per frame); a future server
sync of player movement belongs there too, sending the per-frame state at the tick rate. Frame benchmarks keep
Silk's fixed `GameSettings.UpdateRate` (60 Hz) and frame cap so their evidence stays comparable.
The debug overlay shows the worst frame of the last second next to the average. Benchmark coverage bookkeeping
lives in `Diagnostics/FrameCoverage`; the settings/debug overlay is hidden.

Per frame: `Update` → `PlayerMovement.MovementUpdate` (or benchmark movement) and `ChunkProvider.RequestMeshes()`; `Render` → `Renderer.Clear/Render`, depth test off, then Egui via `GameEguiIntegration.Run`. Many fields in `Game` are `static`, so only one game instance is expected at a time.

### 4.3 EngineContext and EngineSession

`EngineContext` holds all subsystems for one engine instance: `Settings`, `CoreAvailability`, `BlockRegistry`, `NoiseCalculator`, `TerrainGenerator`, `JobScheduler`, `ChunkProvider`, `Raycaster`, `Physics`, `World`. If the registry is not initialized, the constructor calls `InitializeHeadless()` (block definitions only, no GPU). Optionally it starts the scheduler (`startJobScheduler`).

- `EngineContext.Current` resolves to the `AsyncLocal` scoped context (`Activate()` / `Use()` return an `IDisposable` scope), falling back to the global context set by `SetGlobal`.
- `EngineSession` wraps a context for isolated runs (benchmarks, parallel A/B sessions). It exposes the subsystems and `Activate()`.
- Static facades delegate to `Current`: `World.ModifyBlock/GetBlock`, `Physics.Raycast`, `GameSettings.Current`, `BlockDefinitionLoader.*`, `CoreAvailability.Current`, `ChunkProvider.Current`, `NoiseCalculator.Instance`, `WorldtypeNoiseCalculator.Instance`. Most have a lazily created fallback if no context exists.
- Subsystem constructors take optional dependencies and fall back to `EngineContext.Current` and then to the facades. Prefer passing dependencies explicitly in new code.
- `Shutdown` stops the scheduler before disposing `ChunkProvider`, `NoiseCalculator` and `BlockRegistry`, then clears matching active/global references. A scheduler timeout returns false and keeps its dependencies alive. `Dispose` delegates to `Shutdown`; callers needing its success status use `Shutdown` directly.

### 4.4 Coordinate systems and storage

- World coordinates: ints/floats `x, y, z` in blocks. Chunk coordinates: `ChunkCoord(short X, short Y, short Z, byte LodLevel)`, a 7-byte struct usable as a dictionary key.
- `ChunkData.Blocks` is `ushort[4096]` (or `null` = all air) indexed `x * 256 + y * 16 + z` (`ChunkData.ToIndex`).
- Helpers: `ChunkData.WorldToChunkCoord` (floor division), `ChunkData.WorldToLocal` (positive modulo). `Camera.GetChunkCoord` always returns LOD 0.
- Block ID 0 is air. Block IDs are `ushort`.
- LOD scale: a chunk at LOD *n* covers `16 * 2^n` world blocks per axis; the mesh model matrix scales by `2^n` and translates by `chunk * 16 * 2^n`.

### 4.5 Terrain pipeline (streaming → generation → meshing → upload)

1. `PlayerCharacter.Move` raises `OnChunkChanged` when the player enters a new chunk (also on `ForceChunkUpdate`, which is bound to `UIManager.OnRenderDistanceChanged`).
2. `ChunkRequestor` runs one coalescing task. A reusable `ChunkSelectionPlan` compares Y intervals in cached ellipsoid X/Z columns to find entering/leaving LOD-0 chunks, without rebuilding and comparing full sets on every movement. `Calculate` remains the complete-set API and uses scanlines plus result preallocation (a bounded direct scan for tiny radii). The ellipsoid predicate is preserved. Update/reset versions cancel obsolete planning and further requests; provisional additions are rolled back before retry. Completed transitions commit the active region and unload departed chunks. `UnloadAllChunks()` invalidates that region and leaves it empty until another notification.
3. `RequestChunk` skips chunks already in `LoadedChunks`/`Chunkdata`, otherwise enqueues `ChunkLoadOrGenerateJob` on the `Streaming` queue.
4. `ChunkLoadOrGenerateJob` loads saved data from `ChunkProvider.Store` when present, otherwise generates it, and publishes through `ChunkLifetimeStore` only if its generation still owns the request. It then asks the provider to remesh the chunk and its 26 neighbors.
5. A LOD0 chunk is queued only if it exists and all 26 neighbors exist in `Chunkdata` (so AO and face culling across borders are correct). `QueuedForMeshing` stores the latest generation for each coordinate. Every request replaces that marker and enqueues a new coordinate/generation pair, including edits during an in-flight mesh build. Dispatch skips superseded pairs; an old job cannot remove the newer marker or publish its result after supersession. Generation allocation and queue publication are serialized. Far chunks carry their border cells and need no neighbors (`ChunkData.MeshesAlone`). Chunks beyond `MapSize` are generated as empty chunks so neighbors can still mesh.
6. `Game.Update` → `ChunkProvider.RequestMeshes()` moves pending requests to the scheduler as `MeshGenerateJob`s with reservations enforcing `queued/running mesh jobs + completed uploads <= MaxChunkMeshesInRam`. Mesh jobs use `Interactive` priority and generation uses `Streaming`; their weighted scheduling shares are described below. The reservation limit applies before jobs enter any scheduler queue. Completion, failure and discard release reservations after publication; GPU operations remain on the main thread.
7. `MeshGenerateJob` picks `Lod0Mesher` / `Lod1Mesher` / `Lod2Mesher` / `CoarseLodMesher` (LOD3–4) by `ChunkCoord.LodLevel` (higher levels throw), builds the CPU mesh and enqueues it on `UploadQueue`.
8. `Renderer.Render` (main thread) checks `IsUploadCurrent` before uploading and calls `AcceptUpload` to publish the mesh; meshes from unloaded/replaced chunk data are discarded and replaced meshes go to `UnloadQueue`. Uploads have a 2 ms per-frame budget (`Renderer.UploadBudgetMilliseconds`), so a burst of new chunks cannot push a high-refresh frame past its swap. The provider keeps a dense resident list under the lifetime lock and refreshes the reusable render snapshot only after publication or removal. The renderer collects non-empty, frustum-visible meshes into a reusable draw list and sorts them by the nearest depth of each chunk's bounds in camera space. It builds one command stream per slab, preserving front-to-back order within each slab and ordering slabs by their nearest visible chunk, then draws before disposing retired meshes. Slab grouping does not preserve global depth order across slabs. Empty meshes still contribute to benchmark residency.
9. `ChunkProvider.ModifyBlock` edits `ChunkData`, remeshes that chunk and, if the block is on a border, the adjacent chunk(s) via `RemeshChunk` (requires all neighbors loaded). The old mesh stays visible until the new one is uploaded.

### Saved chunks (`Terrain/Persistence`)

- `ChunkData.HasEdits` is set by the first `SetBlock` after generation or loading. `ChunkProvider.UnloadChunk` and `ChunkProvider.Dispose` queue edited LOD0 chunks on `ChunkProvider.Store`; untouched chunks are regenerated from noise and never written. `ChunkStore.HasSaved` knows every saved chunk from its file name, without reading it. Blocky far chunks mip edited and saved LOD0 chunks in (`LodMipper`: blocks shrink 2×2×2 to one, once per level; a cell is solid when half of the eight are, and takes the commonest block, the upper one on a tie, so a meadow stays green) instead of the generated terrain, so buildings, digging and the trees of visited chunks show in the distance; when an edited chunk unloads, the loaded far chunks covering it are built again (`FarChunkRefreshJob`, old mesh stays until the new one is uploaded). Edits show up to `LodMipper.MaxEditLevel` (4). Smooth chunks replace the density samples inside edited chunks by the share of solid blocks (`LodMipper.OverlayDensity`); `ChunkStore.HasSavedWithin` tells which far nodes hold a saved chunk, so nodes without edits nearby skip the lookup. Above level 4 a sample spans several chunks and edits are left out.
- `ChunkStore` writes on one background thread, replacing each file atomically through a `.tmp` file. Queued snapshots answer `TryLoad` immediately, so a chunk that is unloaded and requested again before its write finishes keeps its edits. A failed write stays pending in memory and is reported in `LastWriteError`; an unreadable file is logged and the chunk is regenerated. `EngineContext.Shutdown` disposes the provider (queueing saves) and then the store (finishing writes).
- Files live in `<SaveDirectory>/world-<seed>-<first 12 hex of SHA-256(Worldtype)>/c.<x>.<y>.<z>.chunk`, so changing the seed or world graph starts a separate world. `ChunkFile` stores magic `ECCH`, format version 1, a palette of block names and run-length pairs; unknown names load as air, so block ID reassignment does not corrupt saves.
- `GameSettings.SaveDirectory` is null by default (tests, benchmarks and headless sessions never touch disk). `Game.Enter` sets it to `GameSettings.DefaultSaveDirectory` (`%LOCALAPPDATA%/EdwinCraft/saves` on Windows, `~/.local/share/EdwinCraft/saves` on Linux) unless a frame benchmark is running.
- LOD1/LOD2 chunks are not saved and would show generated terrain if they were requested.

Note: `ChunkRequestor` only requests LOD 0; the far levels are requested by the GPU and loaded by `LodStreamer` (see 5.4 and 13).

The provider delegates instance-owned state: `ChunkLifetimeStore` owns data/load generations and the lifetime gate; `MeshRequestCoordinator` owns mesh generations/dispatch; `ChunkMeshResources` owns queues and pools; `ChunkBlockAccess` converts world coordinates and requests remeshing; `ChunkNeighbors` checks neighbor availability. Public provider APIs remain the coordination boundary. `ChunkSelection.Calculate` computes a full ellipsoid independently; `ChunkSelectionPlan` provides incremental geometry differences. `ChunkRequestor` retains asynchronous coalescing, reset/movement bookkeeping, event subscription and stop/join ownership. Pure selection or closed CPU movement-path timings must not be presented as asynchronous requestor or streaming throughput.

### 4.6 Threading rules

- Background (via `JobScheduler`): chunk generation, meshing. Anything touching `ChunkProvider` concurrent collections must stay thread-safe.
- Main thread only: every OpenGL call (`UploadToGpu`, draw calls, texture creation, Egui rendering), input handling, `Game.Update/Render`.
- `JobScheduler`: worker threads wait on a monitor and select from four FIFO priority queues as described below. Stopping rejects new work, discards queued jobs, and joins in-flight jobs with a ten-second default deadline. Exceptions are recorded and logged. On timeout, context shutdown returns false and leaves worker dependencies alive. `ChunkRequestor` has its own task, which `Game.TryExit` stops before context shutdown.

`ChunkData` owns its block buffer. Constructor callers transfer array ownership and must not mutate it afterwards. All LOD meshers borrow immutable snapshots for the center and 26 neighbors under each chunk's edit lock. The first edit after a snapshot copies the 8 KiB buffer; subsequent edits reuse that private buffer until another snapshot is borrowed. Mesh construction does not copy block arrays, and releases its snapshot references after building. Snapshots are consistent per chunk, not an atomic world snapshot; mesh request generations still reject superseded results. This adds a lock object per chunk and can temporarily retain old arrays during concurrent edits/builds; the retained payload census does not count that transient overhead.
- Worker count: `CoreAvailability` default = `max(1, ProcessorCount − 2) / 2 + 4`. A positive explicit constructor count overrides this default. The ignored `coreconfig.txt` loader was removed; there is no implicit worker-count config file.
- `ChunkRequestor` uses a lock plus a single running `Task` loop for chunk-set recomputation.

### Four CPU job queues

Every enqueue explicitly selects one `JobPriority`. All queues share the same worker
pool; this changes job selection, not OS thread priority. These are latency intentions,
not hard deadlines or a promise that a job finishes within a particular duration.

| Priority | Intended latency | Current use / appropriate work |
|---|---|---|
| `NextFrame` (0) | Needed before the next rendered frame, when worker capacity permits | Reserved for short frame-critical CPU tasks. No current terrain job uses this queue. |
| `Interactive` (1) | Prompt visible feedback over the next few frames | Bounded chunk mesh generation. |
| `Streaming` (2) | World loading can lag behind immediate visible work | Chunk load/generation requests. |
| `Background` (3) | Multiple seconds of delay are acceptable | Reserved for maintenance or speculative work; no current terrain producer uses it. |

When a worker becomes available, it selects `NextFrame` first. Running jobs are not
interrupted: even a `NextFrame` job can wait for an existing job to finish. Keep these
jobs short; blocking work or an endless stream here can starve the other queues.
Jobs must not synchronously wait for other jobs on the same worker pool.

In the absence of waiting `NextFrame` jobs, a shared cycle grants **8 Interactive,
4 Streaming and 1 Background** dispatch opportunities. Empty queues are skipped
immediately. This favors visible meshes while allowing generation and background
work to progress under a sustained mesh backlog. A nonempty Background queue gets
an opportunity within 13 non-critical dispatches; this is a job-count bound, not a
wall-clock bound. Shares describe dispatches, not CPU time. A long-running job can
occupy a worker regardless of its priority.

Each queue is FIFO at dequeue time. Multiple workers can finish jobs in a different
order. The service cursor and all dequeue/enqueue operations are protected by the
scheduler gate, so the weights are shared across workers rather than per worker.

```csharp
if (!scheduler.Enqueue(job, JobPriority.Background))
    job.Discard(context); // Rejected work remains owned by the caller.
```

There are no ambiguous `EnqueueHigh` / `EnqueueLow` entry points. The scheduler's
`PriorityQueueDepths` reports waiting jobs in all four queues, excluding running
jobs. Existing `QueueDepths` remains a separate generation/mesh classification for
streaming metrics; it is not a priority classification. Shutdown rejects enqueues,
discards all four queues once, releases mesh reservations, and joins executing jobs.

`MaxChunkMeshesInRam` remains a **count budget** for reserved queued/running mesh
jobs plus completed CPU meshes awaiting upload. A mesh reserves one slot before
enqueue, publishes output before releasing its job reservation, and releases that
reservation on failure, stale completion or discard as well. A main-thread upload
already removed from the queue can additionally own one mesh while it uploads.
Reducing the limit below current occupancy stops further dispatch until it drains;
it does not cancel running jobs. Pending request records, resident/GPU meshes,
GPU slab storage and unrelated CPU jobs are outside this budget. Priority never
bypasses the budget. All OpenGL operations still run on the main thread under the
renderer upload budget; `NextFrame` does not authorize GPU work on a worker.

The scheduler benchmark cycles all four priorities (workload version 2). Establish
fresh baseline evidence with this scheduling policy; do not compare its timings to
the old two-queue workload or infer FPS gains from these functional changes.

### 4.7 GC and GPU memory mitigation

`ChunkMeshResources`, owned by `ChunkProvider`, manages the pools:

- `FaceListPool` (`List<uint>`) uses `BoundedConcurrentPool`, retaining at most `Environment.ProcessorCount` lists. `BaseMesher` rents on construction and returns the cleared lists after upload or disposal; pool misses allocate and surplus returns are discarded.
- GPU meshes use session-owned paged SSBO slabs in `GlChunkMeshFactory`; `VramPool`, `GpuMeshPool`, and `PooledMeshBuffer` are removed. `MeshPageAllocator` in Core owns fixed-size page free lists, fills the fullest available slab first, and can split a chunk over noncontiguous runs and slabs. Defaults are the benchmarkable constants `SlabBytes = 128 MiB` and `PageFaces = 512` (4 KiB). Only the final page of each chunk has padding; slabs can also retain free pages. Empty slabs retire after three seconds, checked once per second.
- `MeshSlabBudget` caps slab growth using 25% × (driver-reported free GPU memory + this renderer's own reservations). Command buffers (96 bytes per page at worst: three commands in each of two passes) and the 32-byte chunk-slot table count toward the cap. Unknown telemetry uses a conservative 256 MiB cap; it never substitutes CPU RAM. The cap never drops below one slab, because unified-memory drivers (Mesa llvmpipe, some iGPUs) report zero free dedicated memory and a zero cap would defer every upload. A falling cap prevents growth but does not evict live meshes. Far terrain takes every page it gets, so it leaves room for near terrain (`NearReserveBytes`, 128 MiB, at most half of the cap; near meshes already loaded count toward it), and all streaming leaves 8 MiB (at most 1/16) for edited chunks (`MeshUse`). A far mesh that has to wait shows as its coarser parent. Capacity exhaustion defers uploads, preserving the CPU payload and old resident mesh until space becomes available. This residency policy replaces the former idle-only budget; driver and VAO overhead remain outside accounting. The fraction is a conservative policy, not a measured optimum.
- Each mesh upload allocates new pages and a chunk slot. `GlStagingBuffer` (a 32 MiB persistently mapped, coherent ring from GL 4.4 buffer storage) receives the 32-byte origin/LOD-scale transform and the packed faces with a plain memory copy; `glCopyBufferSubData` then moves them into the chunk-slot table and the slab pages on the GPU, so the upload never waits for in-flight draws that read the same slab (drivers may serialize `BufferSubData` into a busy buffer). One fence per frame with uploads guards the ring; `StagingRing` (graphics-API-free bookkeeping, tested in `StagingRingTests`) reclaims space only after its fence signals. A reservation never wraps: a too-short ring tail is skipped. If the ring has no room, the renderer defers the upload like a page-capacity deferral (counted as `stagingDeferred` in the `[Paged meshes]` exit log) instead of blocking. Without GL 4.4, or with the environment variable `EDWINCRAFT_MESH_UPLOAD=subdata` (for A/B comparisons), uploads use the previous `BufferSubData` path. Provider acceptance swaps mesh handles; retired handles free their pages and slots after drawing (a freed slot is not cleared on the GPU, because no draw command references it before the next upload rewrites it). No live mesh is overwritten during remeshing; GL orders the copies against earlier draws. The throughput overlay shows "Upload X µs per chunk": graphics-thread time per uploaded mesh in the last second, including driver stalls. Provider shutdown disposes mesh handles before the session-owned factory deletes shared buffers. CPU face lists remain pooled.
- `TerrainGenerator` rents the 16×17×16 density buffer from `ArrayPool<float>.Shared` and returns it in `finally`.

## 5. Rendering

### 5.1 Vertex format and shaders

- Each face occupies exactly 8 bytes (two `uint` words in a `std430` SSBO at binding 0). Word 0 stores x in bits 0–3, y in 4–7, z in 8–11, face in 12–14, and the full 16-bit texture layer in 15–30. Bit 31 is zero. Word 1 stores corner AO levels in bits 0–1, 2–3, 4–5 and 6–7; higher bits are zero. Local block origins are 0–15; derived corner positions may reach 16.
- `BaseMesher.AddFace` packs the CPU data. `GlChunkMesh` owns page runs and a chunk slot. The renderer binds an empty VAO and issues `MultiDrawArraysIndirectCount(Triangles)` once per slab and culling pass (see 5.4). Each visible range of records within a contiguous page run is one 16-byte command: vertex count, instance count (1), first vertex, and the node index as base instance (the chunk slot on the CPU path). No vertex attributes or index buffer are needed. Empty meshes return their CPU list without allocating GPU storage or drawing.
- Smooth far-terrain chunks (flag bit 0 in the chunk SSBO entry) use another record format: two 8-byte records per triangle. Words 0–2 hold the corners as 10-bit fixed point per axis, (position + 2) × 32 in cells from the chunk origin (skirts reach one cell past the vertices); word 3 holds the texture layer (bits 0–15), the octant (bits 16–18) and the skirt flag (bit 19). A surface crossing a chunk's face belongs to the chunk holding its solid side (like a block face), so it stays when only the air side is refined to blocky LOD1. Their indirect commands draw 1.5 vertices per record (`ChunkCommandList.Add(..., smooth: true)`), and `shader.vert` finds the triangle as `gl_VertexID / 3`, computes a flat normal (faceted low-poly look, lit like the block faces) and projects the texture along the normal's main axis, one repeat per cell; `shader.frag` wraps those coordinates (`fragTiled`) and picks the mip level from their gradients.
- `shader.vert` selects the face with `gl_VertexID / 6` and the triangle corner with `% 6`. Default order is 0,1,2,0,2,3; when `ao0 + ao2 > ao1 + ao3`, it uses 1,2,3,1,3,0. No diagonal bit is stored. The six face corner tables retain CCW winding and UV order (0,0), (1,0), (1,1), (0,1). `gl_BaseInstance` indexes the node array at binding 1, whose key holds level and coordinate and so origin and scale (built with `NODE_TABLE`); on the CPU path it indexes the persistent chunk SSBO at the same binding. The shader reconstructs the model matrix to preserve the original floating-point evaluation order.
- AO is a lookup in the vertex shader: levels 0..3 → brightness 1.0 / 0.8 / 0.6 / 0.4. The fragment shader samples `sampler2DArray uTexture` at `(u, v, layer)` and multiplies RGB by brightness.
- Uniforms: `uView`, `uProjection`, `uTexture`. `Shader.SetUniform(int)` throws if a uniform is missing; the matrix/vector/bool overloads silently skip missing uniforms.
- GL state in `ShaderManager.Use`: depth test on, back-face culling on, CCW front faces. Projection uses `camera.nearPlane` (0.1) / `farPlane` (at least 1500; `Renderer` moves it out to the edge of the far terrain).

- Distance fog: `shader.vert` passes the horizontal (XZ) distance from the viewing camera; `shader.frag` blends toward the sky color with `smoothstep(0.6 × end, end)`, where `end = (RenderDistance − 0.5) × 16` blocks (`Renderer.FogEndFor`). `GameSettings.Fog` (default on, Engine Settings checkbox) toggles it; `uFogEnd = 0` disables it. Frame benchmarks turn fog off to keep the measured shading identical to the baseline.
- Day-night cycle: `DayCycle` maps a time of day in [0, 1) (0 midnight, 0.5 noon) to a terrain light multiplier (`uDaylight`, 0.25 at night to 1 at day) and a sky color, used for both the clear color and the fog, with a warm tint around sunrise and sunset. The time of day (`WorldClock.TimeOfDay`, with the weather clock; both advance only on the fixed simulation tick and are saved in world.json) starts at 0.32 (about 07:40) and advances by `GameSettings.DayLengthSeconds` (default 600) per day while `GameSettings.DayNight` is on (default; Engine Settings checkbox). The time of day is saved in `player.json` on exit and restored with the player; a world without a save starts at 0.32. Frame benchmarks turn it off.
- Sky: with `GameSettings.SkyGradient` (default on; Engine Settings checkbox) `Sky` draws one screen-covering triangle (`sky.vert/frag`) after clearing and before the terrain, without depth writes. The color goes from the fog color at the horizon to `DayCycle.ZenithColor` straight up, with a sun disk and glow along `DayCycle.SunDirection` (rises in +X, sets in -X), and at night (`DayCycle.Night`) a moon opposite the sun and stars above the horizon. The moon has craters and phases (`DayCycle.MoonPhase`: full to full in 8 days, from the saved weather clock, which like the time of day is not synced between players; a new world starts at full moon; the night light does not depend on it). The stars are hashed on a grid in directions that turn with the sun (`DayCycle.SkyAngle`), denser along a faint Milky Way. Below the horizon it stays at the fog color. Frame benchmarks turn it off.
- Underwater: when the viewing camera's cell holds water, `Renderer.CameraInWater` switches the clear and fog color to a dark blue (scaled by daylight), fog ends at 24 blocks (even with distance fog off) and the sky is not drawn.
- Rain (`GameSettings.Weather`, default on; Engine Settings checkbox): `Rain.Intensity` follows a fixed 15-minute cycle of play time (not saved), raining for the last 3 minutes with 20-second fades. Up to 1500 drops fall at 22 blocks/s in an 18-block square around the viewing camera; drops that spawn in or fall into a solid block (unloaded counts as solid) vanish, so caves and overhangs stay dry; fluids stop them too. `RainRenderer` draws them as 0.7-block line streaks. `Precipitation.At` decides per drop, by the biome of its column and its height, what falls, matching the ground the generator makes: snow in the snowy biome and above `TerrainGenerator.SnowLine` (y 80), nothing in the desert below it, rain elsewhere; the rain sound asks the same function. Snowflakes fall at 3 instead of 22 blocks/s, sway sideways and are drawn as short white 0.12-block segments in a second draw call. A rain drop that lands leaves a splash for 0.2 s (`Rain.Splashes`, at most 512, three short segments flying outwards, drawn with the snowflakes); full rain darkens the sky, fog and terrain light by 35%. Frame benchmarks turn it off.
- Thunderstorms (`Storm`, Core, pure logic; `Thunderstorm` system; `LightningPass`): every other shower has lightning while the rain is at least 70 % strong. One strike falls in each 11-second slot of the weather clock, at a time, direction and distance (90-420 blocks) that follow from the slot, so all players see it together and flashes are at least 3 seconds apart. A flash brightens sky, fog and terrain light for 0.6 s (`Renderer.Lightning`; not under a roof within 40 blocks, where it would light up the cave, and not under water), the bolt shows for 0.3 s, and the thunder follows at 170 blocks per second. It is only a visual: nothing is hit. `thunder_0.wav` is an ElevenLabs sound effect. The Weather checkbox turns it off with the rain.
- Fireflies: at night (the same night curve as the crickets, scaled down by rain) up to 64 `Fireflies` hover 0.6-2.2 blocks above grass within 16 blocks of the viewing camera, drift on slow sine paths, blink, and fade in and out over 2 s (10-25 s life). Spawning tries 6 random columns per update, searching 12 blocks above and below the camera for grass with air above. `FireflyRenderer` draws them as additive yellow-green point sprites (`firefly.vert/frag`, depth-tested, no depth writes, hidden under water). Not created in frame benchmarks.
- Birds: on dry days up to three flocks of 4 to 9 birds cross the sky (`BirdFlocks` in Core: pure simulation; `Systems/Birds`; `BirdPass` draws all of them, posed on the CPU by `BirdShape`, in one call). A flock appears 130 blocks away, flies past the viewer 16 to 34 blocks above the ground, climbs before hills and fades out beyond 170 blocks, at dusk or when it rains. Each bird follows its place in the wedge a little late, so turns run through the flock. Over water they are white. Every player sees their own birds; frame benchmarks have none.
- Field of view (`GameSettings.FieldOfView`, default 45° vertical, 30–110°; Player Settings slider): `ShaderManager` uses it for both the player and debug camera projections, and culling uses the same frustum, so sky, particles, rain and outlines follow it. Saved in `settings.json`. Holding C zooms: `Renderer.Zoomed` multiplies the field of view and the mouse-look speed by `Renderer.ZoomFactor` (0.25).
- Invert mouse Y (`GameSettings.InvertMouseY`, default off; Player Settings checkbox): `RealMovementInput.LookDelta` flips the vertical look. Saved in `settings.json`.
- Time of Day slider (Engine Settings, only while Day/Night Cycle is on): sets the time of day (`UIManager.SetTimeOfDay`) to any hour, for example to check the night look; the cycle keeps running from there and the time is saved with the player as before.
- Foliage tint: `shader.frag` multiplies grass tops and leaves (`ShaderManager.GrassLayer`/`LeavesLayer`) by a slow two-octave value noise of the world x/z (`foliageTint`, about 160 and 40 blocks), from dry yellow-green to lush blue-green, so meadows and forests vary by region. Grass sides keep their texture color. Purely visual; it does not change blocks.
- Clouds (`GameSettings.Clouds`, default on; needs Sky Gradient; Engine Settings checkbox): `sky.frag` projects 4-octave value noise onto a plane above the camera, fading toward the horizon, drifting with `Clouds.Wind`. Cover is 40% in clear weather and rises to 85% with rain (`Clouds.Cover`); the color follows the fog color and daylight. No geometry, so terrain does not cast cloud shadows and you cannot fly through them. Frame benchmarks turn it off.
- Retro Look (PS1) (`GameSettings.RetroLook`, default off; Engine Settings checkbox; saved in settings.json): `RetroPostProcess` draws the world into a 240-line framebuffer (width follows the window aspect), then `retro.frag` scales it up nearest-neighbour and reduces it to 15-bit color with a 4×4 Bayer dither, like the PS1 GPU. The UI is drawn afterwards at full resolution. Particles are sized for the scene height (`Renderer.ViewportHeight`). Terrain vertices also snap to whole pixels of that scene (`uSnapGrid` in `shader.vert`, `RetroPostProcess.SnapGrid`, `SnapPixels` = 1), so polygons jitter slightly as the camera moves, the PS1 "wobble" from its missing sub-pixel precision. Frame benchmarks turn it off. Not done: affine texture warping (would need a second shader variant).

### 5.2 Texture array

`BlockDefinitionLoader.Load`, used by `BlockRegistry.InitializeHeadless`, discovers `Content/<namespace>/Textures/**/*.png`; IDs are `<namespace>:<filename-without-ext>` (lowercase), sorted ordinally. The registry retains paths and layer indices. `BlockTextureLoader.Load` passes those paths to `TextureArray` for GPU upload. All PNGs must have identical dimensions or loading throws. Rows are flipped on upload. Sampler: clamp-to-edge, nearest mag, nearest-mipmap-nearest min, 16× anisotropy, mipmaps generated. An atlas constructor (`TextureArray(gl, atlasPath, tileSize)`) also exists but is not used by `BlockTextureLoader`.

### 5.3 Meshing

- Faces are only emitted where the neighboring block is air (non-air = occluder; there is no transparency handling yet, `isTransparent` in JSON is unused).
- `Lod0Mesher`: per-vertex AO (`CalcAoLevel` with the `AoOffsets` table: side1, side2, corner per vertex per face). The vertex shader flips the quad diagonal depending on AO (`ao0 + ao2 > ao1 + ao3`) to avoid interpolation artifacts. Visibility is computed for a whole row of blocks at once: `RowMasks` holds one bitmask along z per (x, y) row including the border, and solid & air-in-front gives the visible faces of a row. Unloaded neighbors count as air. Faces are written grouped by direction (`FaceGroups`, seven offsets per mesh), so the renderer can skip directions that look away.
- `CoarseLodMesher` (`Lod1Mesher` / `Lod2Mesher` are its LOD1/LOD2 forms): same bitmask face culling and direction groups, no AO, scaled by 2^n. They look up neighbors at their own LOD level, so those chunks must be generated with that `LodLevel`. Both use `BaseMesher` for face packing and rented-list clearing; capacity reservations only grow reusable buffers, with no per-build trimming.
- Face indices: `Top=0, Bottom=1, Front=2 (+Z), Back=3 (−Z), Left=4 (−X), Right=5 (+X)` (`BlockRegistry`, mirrored in `BlockDefinitionLoader`).
- Mesh data is kept in one pooled `List<uint>` (two words per face) and uploaded through the staging ring into the slabs; after upload the CPU lists are cleared and returned to the pools.

### 5.4 Culling on the GPU

`Camera.CreateFrustum(view, projection)` extracts six planes; everything else happens in `lod.comp` and `cull.comp`, driven by `GlLodCuller`:

- **Flat node array.** Every resident chunk, empty ones included, has a 32-byte entry: key (level and coordinate), mesh runs, direction-group offsets. `LodGrid` gives each level a fixed range of the array, a 3D grid that repeats through the world, so the index of a chunk, its parent or its children is arithmetic; no entry stores a pointer. On wrap-around worlds the grid width divides the level's period. Entries are written only when a mesh is published, replaced or removed (`ChunkProvider.TakeResidentChanges`); `LodNodeSlots` settles the rare case of two chunks wanting one cell (after a teleport) in favor of the nearer one.
- **Choosing the LOD (`lod.comp`).** Once per frame the shader walks the octree from the roots around the camera down, one indirect dispatch per level, each reading the queue the level above filled. A node nearer than its level's refine distance (with 10 % hysteresis) shows its children; where one is not resident, its octant stays with the parent, so a gap is never visible. Output: the far nodes to draw, their hidden octants, and the requests.
- **Requests.** A missing root, or a node whose children are missing, goes into a request buffer with a priority (how far it exceeds the allowed error, four times higher inside the frustum). The buffer comes back with the counters below, two to three frames late, and `LodStreamer` loads the most important nodes first. The CPU never decides by itself what far terrain to load. The whole surroundings are walked, not only the frustum, so turning around shows loaded terrain.
- **Per node** `cull.comp`, which reads the LOD0 cells and that list, picks the copy nearest the player, tests the box against the frustum, reads which octants its children replace (from `lod.comp`), skips direction groups that look away, and appends commands to its slab's range of the command buffer. `glMultiDrawArraysIndirectCount` reads the counts, so the CPU does no work per chunk.
- **Occlusion (Hi-Z), two passes per frame.** Pass 1 draws the nodes visible in the last frame. `GlDepthPyramid` copies the depth and reduces it to a pyramid of maxima (`hiz.comp`). Pass 2 tests all nodes against it, records visibility for the next frame and draws those pass 1 left out. A frame is therefore complete even after a camera jump. A multisampled depth buffer is copied with one sample per pixel. If the driver cannot copy the depth, occlusion stays off.
- Trees and characters are culled on the CPU in their render passes, with `FrameContext.CullingFrustum` (the player's camera): a tree batch by the box around its vertices, a character by a sphere that holds every clip (`CharacterMesh.BoundingSphere`).
- **Occlusion for what follows the terrain.** Tree batches, tiles of far plants and characters that pass the frustum are drawn with indirect commands. `ObjectOcclusion` (`FrameContext.Occlusion`) takes the commands and one box each; `occlusion.comp` tests the boxes against the same frame's pyramid, with the test `cull.comp` uses (`occlusion.glsl`), and sets the instance count of hidden ones to 0. The commands never come back to the CPU, so there is no delay and nothing visible goes missing. Only terrain hides objects, not trees each other. A box must hold everything the object may draw: wind sway, any angle of a falling tree, every clip, and `DepthPull` for far plants, whose depth is drawn nearer than they are.
- Culling always uses the player's camera. While the F1 debug camera shows the world (`Renderer.ViewCamera`) or wireframe is on, occlusion culling is off.
- The frame's command, chunk and face counts come back through a mapped buffer a few frames late, without waiting.

For comparisons on one build: `EDWINCRAFT_GPU_CULLING=off` (culling, sorting and command building on the CPU, the reference implementation), `EDWINCRAFT_OCCLUSION_CULLING=off`, `EDWINCRAFT_DIRECTION_CULLING=off`.

### 5.5 Grass blades

`GrassRenderer` draws blades on grass block tops within `GameSettings.GrassDistance`, following Acerola's [Grass](https://github.com/GarrettGunnell/Grass) (own code, same techniques). No blade is stored anywhere:

1. `GrassCollector` picks the LOD0 chunks in reach and in the player's frustum on the CPU and hands over where their top faces lie in the mesh slabs (the first direction group).
2. `grass_collect.comp` reads those face records, keeps the ones with the grass top texture inside the radius and the frustum, drops those whose blades the terrain hides (`isUnoccluded` in `occlusion.glsl` against this frame's depth pyramid, with one flat box per block; not under F1 or wireframe), and writes the blocks and two indirect draws: near (32 blades of 5 triangles per block) and far (16 single triangles). Edits need no extra work, because a remeshed or covered block changes its top face.
3. `grass.vert` derives each blade from hashes of its block: place, height (noise patches), droop and wind (travelling gust bands). Blades thin out with distance by shrinking one after the other, and widen to about a pixel (up to 0.2 blocks) so they do not flicker. Colour is the ground's average with its region tint, dark at the root and bright at the tip, with the block top's AO and lantern light.

The radius also ends two chunks inside the render distance. Far LOD levels have no blades. The blade counts in `GrassRenderer` and `grass.vert` must match, as must the tint functions in `grass.vert` and `shader.frag`. The debug camera (F1) shows the blades culled for the player. The older frame-benchmark worlds draw no grass; `landscape` does.

## 6. Data-driven content

### 6.1 Blocks

Block definitions live at `EdwinCraft/Content/<Namespace>/Blocks/**/*.json` (nesting allowed), next to their textures in `Content/<Namespace>/Textures`. The block name is `<namespace>:<filename>` (lowercase), e.g. `core:grass`. Files may contain `//` comments and trailing commas. The registry parses:

```json
{
  "name": "Tree Leaves",
  "tags": ["tag:block", "tag:leaves"],
  "properties": { "hardness": 0.2, "isSolid": true, "isTransparent": true, "lightEmission": 0, "sound": "leaves", "tint": "leaves" },
  "textures": { "top": "core:tree_leaves", "sides": "core:tree_leaves" }
}
```

- `name`: the name players see (hotbar labels, `BlockRegistry.GetDisplayName`); without it the short registry name is used ("tree log").
- `textures` is required. Each of `top, bottom, front, back, left, right` falls back to `sides` if absent. A missing face texture or a texture name with no matching PNG raises `InvalidDataException` naming the block, face and file.
- `properties`: `hardness` (mining time while walking, default 1), `lightEmission` (0-15, block light), `isSolid` (bodies collide, default true; blocks tagged `tag:fluid` are never solid), `isTransparent` (light passes through, so grass under it stays grass; meshing still treats it as opaque unless `seeThrough`), `seeThrough` (you can look through it, like glass: faces of other blocks next to it are kept, faces between two blocks of the same see-through kind are culled, it does not darken ambient occlusion and passes lantern light, and with see-through water on the terrain shader cuts out texels with alpha below 0.5; fluids are see-through unless the file sets `seeThrough` to false, as lava does), `contactDamage` (half hearts per second a walking player loses while a cell of their body is in the block; lava has 4), `falls` (drops while there is air under it, like sand), `flow` (how many blocks a fluid spreads over a floor when it runs into a gap, 0 to 7, default 0 = it stays still; water 7, lava 3), `flowSeconds` (time per block, default 0.2; lava 0.6), `sound` (`stone`, `wood`, `leaves`, `snow`, otherwise dirt) `tint` (`grass` or `leaves`: the shader's foliage tint on the top texture), `scroll` (`[u, v]`, texture widths per second the block's textures drift) and `wobble` (0 to 0.25 texture widths of ripple sway, in world space so neighbouring faces move together). Blocks with `scroll` or `wobble` become `BlockRegistry.TextureAnimations()`; the renderer passes up to 8 of them (layer, scroll, wobble) to `shader.frag` with a clock that wraps hourly, which samples those layers with `textureGrad` at wrapped coordinates. Water and lava use them.
- `ore` (optional) makes the block generate as veins in stone: `{ "veinsPerChunk": 3, "veinSize": 10, "minY": -256, "maxY": 64 }` (veins per 16-block chunk on average, blocks per vein up to 32, world heights). `OrePlacer` places them in full-resolution chunks before caves are carved, so tunnels show them; only stone is replaced and the result depends only on seed and chunk. `GameSettings.Ores` (world.json `Ores`) switches them; worlds saved before ores existed have no `Ores` field and stay without them, benchmarks turn them off. Shipped: coal ore (common, up to y 64) and iron ore (rarer, up to y 16); recipes turn coal into lanterns and iron ore plus coal into iron blocks.
- Tag `tag:not_on_starting_hotbar` keeps a block off a new player's hotbar (ores and crafted blocks); it reaches the bar when chosen with the wheel, picked or crafted.
- `tags` are normalized (trim + lowercase) and indexed for `HasTag` / `GetByTag`. `tag:fluid` marks the water block.
- **Roles.** `Content/<Namespace>/Blocks/roles.json` is not a block: it says which block does each engine job (`BlockRoles`: `dirt`, `grass`, `stone`, `snow`, `sand`, `log`, `leaves`, `cactus`, `water`, `lava`, `bed`, `starting_block`). The terrain generator, grass regrowth and grass cover, fireflies, NPC spawning and the player's first block read their blocks from it, so no engine code names a block. `core` is read first, then other namespaces by name, so a mod's roles file can reassign a role. A missing role or an unknown block turns that feature off; the generator needs dirt, grass, stone and snow.
- **Recipes** are `Content/<Namespace>/Recipes/*.json` lists of `{ "output", "count", "inputs": { "<block>": n } }` (`Crafting.Load`); a recipe naming a missing block is left out.
- **UI text** is `Content/<Namespace>/Text/<language>.json`, a flat object of key to text (`"pause.resume": "Weiter"`), read by `UiText`. Code shows text with `T("key")` (or `T("key", args)` for `{0}` placeholders); `GameSettings.Language` (settings.json `"Language"`) picks the file, and keys missing there fall back to `de.json`, then to the key itself. A mod adds a language or replaces single texts with its own file. `UiTextTests` fails when the code uses a key `de.json` lacks. Log lines and exception messages stay in English in the code.
- IDs are assigned by ordinal sort of `namespace:name`, starting at 1 (0 = `core:air`). Saves store block names, so IDs may change when blocks are added. Texture layers follow the texture file names the same way; the mesh golden test maps stone's layer back to the recorded one, so new textures don't break it.
- Without a Content folder `InitializeHeadless` falls back to hard-coded dirt=1, grass=2, stone=3, snow=4 with matching roles.
- `BlockDefinitionLoader` is the static facade over the current `BlockRegistry`.

How to add a block: put `<name>.json` in `Content/Core/Blocks/` and its PNGs in `Content/Core/Textures/`. Set `properties` for its behaviour and sound. Name it in `roles.json` only if it should take over an engine job, and add a recipe in `Recipes/` if it should be craftable.

### 6.2 Textures

`Content/<Namespace>/Textures/*.png`, see 5.2. The grass side texture is `core:dirt-grass`.

### 6.3 World types

- The active terrain definition is the encoded FastNoise2 node tree string in `GameSettings.Worldtype`. The generator takes this setting directly rather than loading world-type files.
- Live editing (`GameSettings.NodeEditorLink`, a development and debugging tool: off by default and off in frame benchmarks; switch it on under "Einstellungen" in the start menu before starting the world, it is not saved): every 0.5 s `NodeEditorSession` (created only when the option is on) polls the FastNoise2 Node Editor's shared memory through `NodeEditorLink`, which calls the bundled `NodeEditorIpc` native library from FastNoise2's `tools/NodeEditorIpc` (`fnEditorIpcSetup`, `fnEditorIpcPollMessage`; 64 KiB block `/FastNoise2NodeEditor`: byte 0 message counter, byte 1 type, then a NUL-terminated encoded tree; `/dev/shm` on Linux, a named file mapping on Windows). When the editor publishes a newly selected or edited node, `NoiseCalculator.TrySetNodeTree` swaps the tree (invalid strings are ignored; replaced native nodes stay alive until shutdown because workers may still use them) and `ChunkRequestor.Reload` regenerates the loaded area. The swapped tree is not saved. The first applied tree also calls `ChunkProvider.DetachStore` (pending edits are saved, then the store is dropped) and stops player saves, so for the rest of the session nothing is loaded from or written to the world's save folder: edits of live terrain never mix into the saved world of `GameSettings.Worldtype`, and saved edits do not appear in the live terrain. After each applied tree the game logs `[NodeEditor] Terrain regenerated in X s` (and the overlay shows "ready in X s") once the chunk selection, generation, meshing and upload queues are all empty, which is the editing latency for the loaded area. Needs a Node Editor build that includes the IPC (current FastNoise2 master). The other direction, F6, sends an import request (message type 2, `fnEditorIpcSendImportRequest`); the library remembers its own counter, so the game does not read that message back. The library creates the shared block when the game opens the link, so a request sent while no editor runs is simply not picked up. F7 starts the editor with the current tree. Once a tree was applied, the pause menu offers "Live-Baum als Weltgraph behalten": it makes the last applied tree `GameSettings.Worldtype` and writes settings.json at once, so the next start uses it (as a separate world of that graph); the running session stays unsaved. "Weltgraph zum Vergleich zeigen" switches the terrain back to `GameSettings.Worldtype` for comparison (the next tree from the editor replaces it again; saving stays off). If the library cannot be loaded, the link stays off and the overlay says so. The Player Information overlay shows the link's last event ("Node Editor", only while the link is on) and the density at the camera's block ("Density here", sampled again when the camera enters another block or the tree changes) and at the block under the crosshair ("Density at aim", next to "Aimed block" with that block's name and position, within reach; the raw generator value, so placed or broken blocks and trees do not change it), so a tree's values can be compared with what the editor shows. The throughput overlay (bottom left) adds "Generation X ms per chunk": the average worker time of chunks generated by the terrain generator in the last second (`ChunkPipelineMetrics.GeneratedFromTree`; disk loads are not counted), which shows how expensive a node tree is. It keeps the last value while nothing generates.

### 6.4 Embedded resources

Only `Content/Core/images/**` is embedded (the menu shows it before content loads), with a logical name that strips the `Content\` prefix and replaces path separators with dots, e.g. `Content/Core/images/me.png` → `Core.images.me.png` (used by `EguiHelpers.IncludeImageResource` in the menu). Everything else is read from loose files through `ContentFolders` (Core): `Content/<namespace>/<kind>/` with namespaces read "core" first, then by name, and a later namespace's file with the same name replacing an earlier one, so a mod is a folder. The game logs `[Content] core: 19 blocks, ...` when a world starts.

### 6.5 Natural trees

Trees are meshes grown from species files in `Content/Core/Trees/` (oak, birch, spruce, pine), not blocks: `Core/Vegetation` holds the species parser, the skeleton grower (deterministic per tree and stable while growing), the mesher with four detail levels, the placement rules, `VegetationGenerator` (every plant of a 256³ tile straight from the terrain density, the one source for near and distant trees), `Forest` (passive growth in loaded regions, felling, saplings, trunk collision) and `ForestStore` (`trees.bin`); the app's `Trees` system builds region meshes on worker threads and draws them with `tree.vert/frag`; beyond the render distance `FarVegetation` and `FarPlantRenderer` draw the same trees and bushes at the same blocks as pictures up to the end of LOD4 (`fartree.vert/frag`). `GameSettings.NaturalTrees` (per world, default on) switches the generator's block trees off. Details: [docs/trees.md](docs/trees.md).

### 6.6 Characters

Low-poly characters (player figure and NPCs) are JSON files in `Content/Core/Characters/`; the format is described in [docs/characters.md](docs/characters.md). `player.json` is the player's figure; every other file is an NPC kind. The shipped characters are skinned `.glb` meshes (one welded mesh of 800 to 1,500 triangles, one 256x256 texture with painted details and baked shading) generated by `tools/characters/build_characters.py` in Blender (helpers in `common.py`, the build steps in `pipeline.py`, one module per character in `specs/`). Clips several characters share live in `Characters/Clips/<library>.json`, used through `sharedClips`. `CharacterModel` (Core) parses and checks a file (parts come from the `.glb` bones when `mesh` is set; `GltfMesh` reads the binary glTF), `CharacterMesh` turns a skinned mesh or hand-written shapes into vertices with up to four joint weights, `CharacterAnimator` plays keyframe clips with a short cross-fade, `Npc` and `NpcPopulation` give NPCs simple wander/idle behaviour on a `PlayerBody` and keep up to six around the player and call out now and then with their `npc_<name>` sound (`GameSettings.Npcs`, "NPCs" checkbox, off in frame benchmarks; nothing is saved). `CharacterCast` (app) wires this into `Game`, and `CharacterRenderer` (`character.vert/frag`) draws each model with one draw call, camera-relative, skinned on the GPU, Gouraud-lit without specular, with nearest-filtered textures (no mipmaps) and the terrain's fog and daylight. `EdwinCraft --characters` (`CharacterPreview` state) is a hot-reloading workbench, `--character-shot file.png` renders four views and exits.

## 7. UI and input

The vendored Silk integration files were removed after the package-backed build and the user's manual UI smoke check passed.

- **Egui.NET**: `GameEguiIntegration` wraps the package `SilkGlIntegration` and removes pointer-move events while the mouse is locked. Headless tests do not validate rendering or live input; those require a real-game check.
- **Structure** (`EdwinCraft/Graphics/UI`): every part of the UI is its own class. An `IUiElement` is a HUD display, panel or window (`Hud/`, `MainMenu/`, `Pages/PauseMenu`, `Pages/CraftingMenu`). An `IUiPage` is a full-screen page; `PageStack` draws the top one, sends it the raw input and closes it with Escape. `UIManager` (in game) and the `Menu` state only choose what is shown. Colors and frames shared by pages are in `UiTheme`. A new page is one class that implements `IUiPage` plus one `_pages.Open(new MyPage(...))` behind a button.
- **In game** (`UIManager.Draw`, skipped during benchmarks): crosshair, hotbar, hearts, minimap, and the debug overlays that F3 hides ("Engine Settings", "PlayerSettings", throughput, player information). Press F to unlock the mouse before using the windows.
- **Bindings** (`Input/KeyBindings`): `Actions` → any number of `KeyChord`s; a chord is an `InputButton` (key or mouse button), optionally with a second button that must be held. A combination wins over the plain key while its held key is down; otherwise plain keys work whatever else is held, so sprinting with Ctrl does not stop W. Several actions may share a chord and all trigger. `Actions.Close` (pause) never loses its last chord. Only differences from `ActionCatalog` are saved, in settings.json `"KeyBindings"`: `"Zoom": "AltLeft+F, MouseButton4"`, `""` for no key. Mouse buttons are written with the prefix `Mouse`, because `Left` and `Right` are arrow keys.
- **InputManager** (instance): `Actions` → callback (`SetActionBindings`), called on key down and mouse click; `IsActionPressed` polls held keys. Do not map raw Silk.NET inputs directly; add an `Actions` entry, a default binding and a callback. `RawInput` (set by `PageStack`) takes every key while a page is open, so no action triggers.
- **Controls page** (`Graphics/UI/Controls`): `ControlsPage` arranges `LayerTabs` (single keys, or combinations with a held key; any button can be chosen as held key), `DevicePicture` (keyboard and mouse), `SelectedKeyPanel` and `ActionList` (all, unbound, sharing a key, on several keys, search). They share a `BindingEditor` (`Input/`), which holds the selection, waits for keys and has undo, and draws nothing. `KeyUsageMap` says whether a key is free, bound, shared or held. `DeviceLayouts` holds the key positions for 100 %, 80 % and 60 % keyboards, ISO and ANSI; a new format only adds positions there. Caps show the characters of the system's keyboard layout (`PrintedKeys` asks GLFW), since key codes name US positions.
- **Movement**: the player is a free-flying camera (no gravity or collision). `PlayerCharacter.Move` moves relative to the horizontal look direction. The debug camera (`F1`) moves independently with no chunk streaming events.

## 8. Physics and interaction

- `Raycaster.CastBlockRay` is an Amanatides–Woo DDA voxel traversal. It returns a `BlockResult { Hit, HitPosition, HitNormal }` for the first non-air block (any ID ≠ 0; unloaded chunks read as air).
- `Physics` wraps the raycaster (`CastRay`; static `Physics.Raycast` facade). `AABB` exists but is unused. There is no collision or gravity yet.
- `PlayerCharacter` binds `DestroyBlock` (sets block 0) and `PlaceBlock` (places `core:dirt` at `HitPosition + HitNormal`) to the mouse actions. Both use a reach of 5.0.

### Block sounds (`EdwinCraft/Audio`)

Breaking and placing a block plays a short positional sound, and walking on the ground plays a step every 2 blocks (`Footsteps`; not in water, in the air or while paused) that matches the block under the feet, while it rains a looping rain ambience plays around the listener (an 8 s loop on a source-relative looping source; volume follows the rain intensity, a quarter for snow above the snow line, silent under water and while paused), at night crickets chirp (an 8 s loop; `Game.CricketLoudness` rises as the light drops below about half daylight, is hushed by rain and silent below sea level), by day birds sing (`birds_loop`, a 10.5 s ElevenLabs take made loopable with a 1.5 s crossfade; `Game.BirdLoudness` is full above 90 % daylight, fades out by 60 %, is hushed by rain and silent below sea level and above the snow line), chopping, breaking branches and felling trees and punching have their own takes (see docs/trees.md), and falling or wading into water splashes once (only after half a second out of the water, so bobbing at the surface stays quiet), (`GameSettings.Sound`, "Block Sounds" in the engine settings, with a "Volume (%)" slider (`GameSettings.SoundVolume`, default 80 %, applied as the OpenAL listener gain); both saved; off in frame benchmarks).

Single sounds come from somewhere around the player (`DistantCalls` in Core decides what, when and where; `Systems/DistantSounds` plays them through `Ambience.PlayEffect`): owls in dry nights in forests and meadows, a far wolf now and then everywhere but in the desert, and drops and rare bats in caves. A cave is a place with at least 6 solid blocks above it, so a house is none. Nothing is there to be seen. The owl is synthesized; the drops are cut from an ElevenLabs take.

The sounds are WAV files (mono, 16-bit, 22.05 kHz) in `EdwinCraft/Content/Core/Sounds` (any namespace's `Sounds` folder; loose files copied next to the game) and read by `SoundLibrary`. They were generated with ElevenLabs Sound Effects v3 (one take per sound), then trimmed at their onsets, faded, peak-normalized and, for footsteps, cut into separate steps. `SoundLibrary.MaterialFor` turns a block's `properties.sound` into a material (stone, wood, leaves, snow, else dirt/grass) that picks `break_<material>.wav` and `step_<material>_<n>.wav` (leaves share the grass steps). A sound with variants is stored as `name_0.wav`, `name_1.wav`, ...; one variant is picked at random and played with ±10 % random pitch, so repeats do not sound identical. `SoundPlayer` uploads each sound on first use and plays it through OpenAL Soft with 8 reused sources at the block's centre, and the listener follows the viewing camera. Without the library or an audio device the game logs `[Sound] ... sounds are off` and stays silent. To check sounds without a sound card, run with `ALSOFT_CONF` pointing to a file containing `[general]` `drivers=wave` and `[wave]` `file=/tmp/out.wav`.

Background music (`GameSettings.Music`, "Music" checkbox in the engine settings, default on, saved; needs Block Sounds; off in frame benchmarks): one calm 2.5-minute instrumental track, `Content/Core/Music/ambient_1.ogg` (ElevenLabs Music v2.5, re-encoded to Ogg Vorbis 32 kHz stereo, ~1.7 MB, decoded once at start with NVorbis, MIT, see `licenses/NVorbis-LICENSE.txt`). `MusicSchedule` plays it now and then like ambient game soundtracks: the first time 20–60 s after entering a world, then again 3–7 minutes after it ends; paused time does not count. It plays non-positionally at `SoundPlayer.MusicGain` (0.45) under the overall volume; unticking Music stops it at once.

### Flowing water and lava (`FluidFlow`)

`BlockRules` tells `FluidFlow` (Core, pure logic) about every cell that becomes empty. When a fluid with a `flow` range is above or beside it, the fluid runs in, one cell per `flowSeconds`, on the simulation tick. Nothing else starts a flow: generated terrain and old gaps stay as they are. Fluids are whole blocks and never rise.

- A connected body of at least 128 cells (`EndlessCells`: sea, flooded cave, lava lake) never runs dry. It fills the opening, falls down shafts and spreads up to `flow` blocks over the floor; falling does not renew the range. The next block dug beside the water starts with the full range again, so a channel can have any length.
- A smaller body keeps its amount: its highest cell moves to the bottom of the opening. A pond drains through a hole, placed water falls to the ground as one block, and a puddle can be cleared by putting a block into it and breaking it again.
- Where water and lava would touch, the `stone` role block forms.
- At most 30 cells change per second, below the server's limit of 40 edits per player. Waiting steps are not saved, so a flow stops when the world is closed or the next chunk is not loaded.

### Walking (`PlayerBody`)

`G` toggles walking. `PlayerCharacter.Body` is a 0.6 × 1.8 × 0.6 box (eyes at 1.62) that `PlayerMovement` steps every update at 5 blocks/s with gravity 28 blocks/s², a jump speed of 8.4 blocks/s (just over one block) and a 55 blocks/s terminal speed. Collision resolves Y, then X, then Z against `World.IsSolidForMovement`, which treats unloaded chunks as solid so the player waits for terrain instead of falling through it. Cells the body already overlaps are ignored, so a player inside unloaded terrain can still move out. Frames longer than 0.1 s are clamped. Block placement into the walking body is refused. Flight and the debug camera are unchanged. A walking body whose feet fall below `PlayerCharacter.VoidY` (256 blocks under sea level, for example over a node tree without ground) is switched to flying and put back at `RescueY` (100) above the same x and z.

Survival basics (walking only; flying never takes damage): `PlayerHealth` (Core, pure logic) holds 20 half hearts and 10 s of air and is updated after each walking step. Falls up to 3 blocks are free and every further full block costs one half heart (the fall is measured from the highest point since leaving the ground; landing in or passing through water cancels it; teleports and switching from flight start a new measurement). With the head under water the air runs out in 10 s, then drowning costs 2 half hearts per second; air refills 5× faster above water. Five seconds after the last damage, health regenerates one half heart every 3 s. At 0 health the player respawns with full health: on top of the bed they last slept in, walking, if it still stands; otherwise at the world's start position flying (like a teleport, because that point may be in the air, in a mountain or not loaded yet), and "Du bist gestorben" shows for 3 s. The HUD draws ten pixel hearts above the hotbar while walking, air bubbles while it is below full, and a short red flash after damage. Health is saved in `player.json` (`Health`, missing in older saves means full health).

Beds: right-clicking the block with the `bed` role (`core:bed`, crafted from 3 planks and 3 leaves) while walking does not build on it but sleeps in it (`PlayerCharacter.SleepIn`, `Slept` event): the bed becomes the respawn point (`player.json` `Bed`: block x, y, z) and, at night with the day-night cycle on, `Game` sets the world clock to the morning (`Rules.Sleep`: night is the same as for night-only NPCs, waking at `DayCycle.StartTime`). A message shows for 3 s (`HudState.Notice`). Flying players build on beds like on any block.

### The hand in first person (`Hand`, `HandPass`)

In first person the player sees their own right arm holding the selected block; walking players hold only blocks they have, otherwise the hand is empty. F5 and F1 hide it. `HandMotion` (Core, pure logic) makes it bob with the steps, trail behind turns, swing while the break button is held and when a block is placed, and lower the hand to change the block. `FirstPersonArm` (Core) poses the player figure's own mesh: `armR` and `forearmR` reach from the shoulder to the hand (two-bone solution), every other part shrinks to a point at the shoulder, outside the picture. So a new player model brings its own arm; one without those bones, or built from shapes, shows the block alone. `HandPass` draws both after all other passes with a fixed 50° field of view and in the nearest 5 % of the depth range, so walls never cut into the hand.

## 9. Configuration (`GameSettings`)

Per-engine-instance settings (`Clone()` supports session copies; `GameSettings.Current` resolves via the active `EngineContext`). The `Set...` methods lock and apply their validation/events; direct property assignments bypass those methods.

| Setting | Default | Notes |
|---|---|---|
| `RenderDistance` | 20 | horizontal, in chunks; setter minimum 5 |
| `VerticalRenderDistance` | 15 | in chunks; setter minimum 5 |
| `Lod` / `ViewDistance` / `Lod1Distance` | true / 8192 / 20 | far terrain: reach in blocks (512–8192), detail (each level's distance in its own chunks, 4–40); the number of levels follows; see 13 |
| `GrassDistance` | 64 | blocks; reach of the grass blades (0–128, 0 = off), Engine Settings slider; see 5.5 |
| `MaxChunkMeshesInRam` | 200 | cap on queued/running mesh jobs plus completed uploads |
| `PlayerMoveSpeed` | 10 | blocks/s |
| `MouseSensitivity` | 0.1 | |
| `Seed` | 1 | passed to FastNoise |
| `Worldtype` | encoded node tree | see 6.3 |
| `MapSize` | 512 | chunks in ±X/±Z (min 10 via setter; the menu goes to 1024 in steps of 32 from 64 up, so the coarse LOD levels tile the planet). Saved worlds keep the size in `world.json`; older world folders without that file use 100 |
| `WrapWorld` | true | planet world: X/Z wrap at the border (start-menu checkbox "Planet (Welt umrunden)", saved in settings.json); off in frame benchmarks |
| `Msaa` | 2 | window sample count, read at window creation |
| `FrameRate` | 120 | window FPS cap; `SetFrameRate` fires `OnFpsChanged` |
| `VSync` | true | `SetVSync` fires `OnVSyncChanged`; frame benchmarks override it |

Window defaults (`WindowSetup`): 800×600, title "EdwinCraft", 60 updates/s independently of the frame cap; OpenGL 4.6 core with forward-compatible flags.

## 10. Terrain generation details

`TerrainGenerator.GenerateChunk(coord)`:

1. Without wrapping, if `|X|` or `|Z|` > `MapSize`, return an empty `ChunkData`.
2. Rent a density buffer and fill a 16×17×16 grid with `NoiseCalculator.FillNoiseValues` (through `FillDensity`, which blends at the wrap border, §10.1) (3D `GenUniformGrid3D`, step size `2^LOD`, seed from settings). The extra Y row detects the top surface. Layout is `x + y*16 + z*16*17`, unlike the chunk array's x-slowest order.
3. Negative density is solid, matching the FastNoise2 node editor's terrain preview (`density >= 0` and NaN are air). The editor's "Bloxel" 3D preview (`tools/NodeEditor/MeshNoisePreview.cpp`) samples the tree at integer world positions through a `DomainScale` (default scale 1) and marks a voxel solid when `density <= isoSurface` (default 0), with Y up. The engine samples `GenUniformGrid3D` at integer block positions with step 1 at LOD0, so a tree looks the same in both at scale 1 and iso surface 0 (only an exact 0 differs). If the chunk's 16×16×16 cells contain no solid voxel, return an empty chunk without allocating block storage. Otherwise allocate `ushort[4096]` and assign solid cells: top solid block (air above) above world y 80 → `snow`; other top solid → `grass`; within 4 blocks of the surface → `dirt`; else `stone`. Surface distance is extrapolated from the vertical density gradient (`-density * stepSize <= 4 * (densityAbove - density)`), so the dirt depth does not depend on the node tree's value scale.
4. Return the rented density buffer in `finally`.
4b. Biomes (`GameSettings.Biomes`, default on; off in CPU and frame benchmark workloads): `Biomes.At(seed, x, z)` picks a surface biome per block column from two 2-octave value-noise fields (temperature, scale 384 blocks; moisture, scale 288). They change only top blocks and plants, never the terrain shape, so the node tree (and the Node Editor link) still decides the landscape. Snowy (cold): snow tops at every height above sea level, pines on snow (1 in 90 columns; 6–7 block trunk with alternating leaf rings, `TryGrowPine`), no bushes. Desert (hot and dry): sand tops and sand in the near-surface layer, no trees or bushes, and cacti (`core:thorny_cactus`, 2–4 blocks on sand at or above sea level in 1 of 60 desert columns, never touching another cactus sideways, `PlaceCacti`; textures named `thorny_cactus_*` so they sort after stone). Forest (moist): trees in 1 of 14 columns. Plains (dry): trees in 1 of 200, bushes in 1 of 18. Meadow (the rest): the original 1 in 48 trees and 1 in 40 bushes. With seed 1 the shares over a large area are about 18 % meadow, 25 % forest, 18 % plains, 11 % desert, 25 % snowy, and the world origin is desert. Beaches and the snow line still apply on top.

5. Water (`GameSettings.Water`, default on): air below `TerrainGenerator.SeaLevel` (world y 0) becomes `core:water`, and top solid blocks under water become dirt instead of grass. Top solid blocks from `SeaLevel - BeachDepth` (6 below) to `SeaLevel + BeachHeight` (1 above) are `core:sand` instead (beaches and shallow sea floors; `TerrainGenerator.IsBeach`); only when water is on and the sand block exists. The sand texture is named `yellow_sand.png` so it sorts after `stone` and does not shift the stone texture layer stored in the immutable mesh golden fixtures; the `core:sand` block ID still shifts later block IDs, which is fine because saves store block names. Chunks with no solid voxel still skip storage unless they reach below sea level. Water is static (no flow) and floods underground air below sea level too. The LOD0 mesher treats it as see-through (like every `seeThrough` block, e.g. glass): solid faces next to water are kept, water faces only border air and other see-through kinds, and water does not darken AO; chunks with no see-through block in themselves or their six face neighbors use an `Opaque` generic specialization with the original comparisons. With `GameSettings.SeeThroughWater` (default on; Engine Settings checkbox) the renderer uses a second terrain program built with `FLUID_DITHER`, which discards every other water pixel (screen-door transparency, no sorting needed); frame benchmarks use the original program. LOD1/LOD2 meshers still treat water as opaque. It is tagged `tag:fluid`: rays pass through it, and walking bodies treat it as open space; while the body's lower half is in fluid, Space swims up at 4 blocks/s and the body otherwise sinks at 2 blocks/s.
6. Caves (`GameSettings.Caves`, default on): `CaveCarver` carves spaghetti tunnels where two smooth 3D value-noise fields (28-block cells, vertically squashed, sampled on a 4-block grid and interpolated) are both within 0.07 of their middle value, below world y 48. Only stone and dirt are carved, so grass, snow and sea-floor dirt stay and most caves open where cliffs cut them; carved cells below sea level fill with water. Benchmarks and frame benchmarks turn caves off.
6. Lava (`GameSettings.Lava`, default on; world.json `Lava`, missing in older worlds, which stay without it; off in benchmarks): cave cells carved below `TerrainGenerator.LavaLevel` (world y -48) become the `lava` role block instead of water. `core:lava` is a second `tag:fluid` block: bodies swim in it and rays pass through it (`BlockRegistry.FluidTable`, used by `World.IsFluid` and `Raycaster`), but it sets `seeThrough: false`, so the mesher draws it like an opaque block and the dither program leaves it alone. It emits light 15, so cave walls around it glow. `BlockRegistry.FluidId` is the `water` role block (lava's name sorts before water), and only water is dithered or drawn as water on the minimap. With the camera inside lava the renderer uses `Renderer.InLavaColor` fog that ends after 3 blocks; its `contactDamage` burns a walking player (`PlayerHealth`: at first touch, then every 0.5 s), so ten hearts last about five seconds.
6. Trees (LOD0 only, `GameSettings.Trees`, default on; only with `NaturalTrees` off, otherwise the `Forest` places mesh trees, see 6.5): a column in 2..13 × 2..13 gets a tree when `TreeHash(seed, worldX, worldZ) % 48 == 0` and its highest grass block leaves room below the chunk top for a 4–5 block `core:tree_log` trunk and a three-layer `core:tree_leaves` canopy (radius 2, 2, then a plus shape). Trees only fill air and never cross chunk borders, so generation stays per-chunk; columns near chunk edges and surfaces near a chunk's top get none. Bushes come with trees: a column in 1..14 × 1..14 whose `TreeHash` passes `IsBushColumn` (1 in 40, an independent part of the hash) gets one `core:tree_leaves` block on its highest grass, and half of them a second one beside it on solid ground. Benchmark workloads and frame benchmarks set `Trees = false`. `core:wood_planks` (32×32 generated texture, after `core:water` in name order so no existing ID moves) is a building block only; terrain never generates it.

`FastNoise2.cs` is the stock FastNoise2 C# wrapper (metadata lookup, `Set`, `GenUniformGrid2D/3D/4D`, position arrays, single samples) loading `FastNoise` via platform-neutral `DllImport` (Windows resolves `FastNoise.dll`, Linux resolves `libFastNoise.so`). Node handles are freed in `Dispose`/finalizer.


### 10.1 Wrap-around planet world

With `GameSettings.WrapWorld` (default on) X and Z repeat every `WorldWrap.PeriodBlocks` blocks (`2 × MapSize` chunks, rounded up to a multiple of 8 chunks so LOD1/LOD2 grids tile it): flying or walking straight ahead leads back to the start. Y does not wrap. `Game.Enter` calls `WorldWrap.Configure(MapSize)` before any chunk of the world exists and `TryExit` disables it; frame benchmarks, tests and benchmark workloads run without wrapping unless they opt in.

- **Canonical coordinates.** `ChunkCoord`'s constructor maps X/Z into [-half, half) of its LOD's period, so every copy of a chunk has one key. Neighbour lookups, meshing across the border, selections, edits, `ChunkStore` files and `player.json` therefore need no special cases. Code that walks through space (raycasts, collision, rain, the area around the player) may use unwrapped integer positions; `ChunkData.WorldToChunkCoord` reaches the canonical chunk and `WorldToLocal` stays valid because the period is a multiple of 16. The state is process-wide (a static) because `ChunkCoord` cannot see the engine context; tests that enable it use a non-parallel collection.
- **Player.** `PlayerCharacter.SetPosition` makes X/Z canonical: crossing the border moves the player (and the walking body) by one period to the identical spot on the other side and raises `Wrapped`, which shifts particles and rain along. Chunks are not reloaded, since their keys do not change.
- **Selection.** `ChunkSelectionRegion` and nearest-first sorting measure X/Z with `WorldWrap.ChunkDelta`, so stepping across the border is an ordinary one-chunk move. Render distance is clamped (`WorldWrap.ClampRadius`) and the view distance ends at half the period, so a selection never reaches around to its own far side. 8 km therefore needs a planet of map size 512; map size 100 shows 1,600 blocks.
- **Rendering.** Chunk transforms keep canonical origins. `shader.vert` draws each chunk at its copy nearest the player (`uWrapPeriod`, `uWrapCenter`; chosen per chunk center so a chunk is never split), and the renderer culls and sorts with the same rule (`WorldWrap.NearestImage`). The foliage tint in `shader.frag` uses a whole number of noise cells per period, so it has no seam either.
- **Seamless terrain.** The node tree is not periodic, so `TerrainGenerator.FillDensity` blends the last `WorldWrap.BlendChunks` (16, at most a quarter of the world) chunks before the +X and +Z borders into the terrain that continues on the other side: `d = (1-w) f(x) + w f(x - period)` per column (four terms in the corner), with `w` a smoothstep from 0 at the band start to 1 at the border, where it equals `f(-half)` exactly. Band chunks cost two (corners four) noise fills; all other chunks are unchanged. `CaveCarver` blends its two fields the same way, and tree placement hashes canonical positions. The debug overlay samples density at canonical positions (raw graph values, without the blend).
- Changing `MapSize` for an existing world changes the period, so saved edits beyond the new border are no longer reached.

## 11. Tests and benchmarks

Run `dotnet test --solution EdwinCraft.sln -c Release` for the full MTP correctness suite. The nonparallel StaticFacades collection isolates process-wide events/facades. Headless engine tests still need the matching native libraries/content; GPU validation remains separate.

`CoarseLodMesherTests` checks LOD 1–4 face positions, triangle winding, texture layers, all six chunk boundaries, same-LOD neighbor culling, model transforms, and dirty pooled-buffer reuse. Scheduler tests exercise `MeshGenerateJob` dispatch for LOD 0, 1, and 2 in concurrent sessions.

Use the [benchmarking guide](docs/benchmarking.md) for full tests, CPU and frame measurements, comparison gates and baseline replacement. [Benchmark history](docs/benchmark-history.md) retains measured revisions, result tables and limitations.

For line coverage, use `dotnet test --solution EdwinCraft.sln -c Release --coverage
--coverage-output-format cobertura --coverage-output <absolute-artifacts-path>`. The
Microsoft Testing Platform coverage extension is registered in the test project.
Keep raw reports under ignored `artifacts/`. Headless line coverage excludes actual
GL execution and is not a substitute for a GPU Smoke run.

CI checks formatting of the consolidated benchmark entry points with
`dotnet format EdwinCraft.sln --no-restore --verify-no-changes --include
EdwinCraft.Benchmarks/BenchCli.cs EdwinCraft.Benchmarks/Harness/HarnessRunner.cs`.
The scope intentionally avoids unrelated repository-wide reformatting.

## 12. Conventions

Packed mesh storage is exactly 8 bytes per face, with no index buffer. Keep the CPU bit layout, shader corner/UV tables and golden geometry tests consistent. Never regenerate golden snapshots to accommodate a change in geometry.

[AGENTS.md](AGENTS.md) owns coding constraints. Architecture and ownership are described
above; the [benchmarking guide](docs/benchmarking.md) owns verification workflows and gates.

## 13. Known limitations and inconsistencies

- Settings: the user-facing settings (render distances, LOD, speed, sensitivity, field of view, invert mouse Y, seed, fog, day-night, see-through water, sky, clouds, block sounds and volume, frame rate, VSync, and the world graph when it is not `GameSettings.DefaultWorldtype`; `UserSettings`) are saved to `settings.json` next to the `saves` folder when the game closes and applied at startup. Missing fields keep their defaults and values go through the clamping setters. Frame benchmarks neither read nor write it. A stored world graph that no longer decodes falls back to the default.
- World graph (start menu "Einstellungen"): a text field shows `GameSettings.Worldtype`. "Übernehmen" applies the typed tree and "Aus Zwischenablage" applies the clipboard (for example a tree copied with F8 or from the Node Editor). Both apply only a tree that `NoiseCalculator.IsValidNodeTree` decodes, else they keep the previous one and say so. "Standard-Weltgraph" restores the built-in tree. Saves are kept per seed and world graph, so another graph starts a separate world.
- Saved chunks: only edits are stored. Edited chunks are written on unload, on exit, and by the autosave (`ChunkProvider.SaveEditedChunks`, which writes only chunks edited since their last save), so a crash loses at most about 30 seconds of edits. The player's position, view direction, walking mode, selected block, hotbar slots, health and inventory are saved to `player.json` in the world directory when the game exits (Escape or window close) and every `GameSettings.AutosaveSeconds` (default 30), and restored on the next start; resetting the world deletes it too. The main menu's settings window picks the seed (1–1000) and can reset the selected world's edits (two clicks). A "Welten" panel left of the main menu lists the saved worlds of the current world graph (`ChunkStore.ListWorlds`: folders with edits or a `player.json`, newest first, rescanned every 2 s, up to 6 shown) with a "Spielen" button each, and "Neue Welt" starts a world on a random seed without a save (`ChunkStore.FreeSeed`). Worlds of other world graphs are not listed, since the folder name only holds a hash of the graph. `world.json` (`WorldManifest`) in the world directory stores what shapes the world: seed, the full world graph, map size, wrap-around and the generation toggles (trees, caves, biomes, water), plus the world clock (time of day and weather seconds). Opening a saved world applies these to the settings, so it always reopens the way it was created; a world saved before the file existed gets one from the current settings on its next save. Older `player.json` files with a time of day are still read.
- LOD: beyond the LOD0 selection terrain is an octree (`LodTree`), on when `GameSettings.Lod` is (default; Engine Settings "Far Terrain (LOD)"). A LOD *n* chunk covers 16 × 2^*n* blocks, is generated at that resolution and has the eight LOD *n*-1 chunks inside it as children. A node gives way to its children when the camera is nearer than `Lod1Distance` chunks of the level below (slider "Far Terrain Detail", default 20: LOD1 shows up to 640 blocks, LOD2 up to 1,280, ..., LOD6 to the end). Cell size and distance double together, so a cell never looks larger than a fixed angle, about 8 pixels at 1080p. `ViewDistance` ("View Distance", 512–8192 blocks) sets the reach; as many levels are used as it needs (6 by default, at most 8). On a planet the reach ends half way around and the levels end where the period is no longer a whole number of chunks. `lod.comp` walks the tree on the GPU and requests missing nodes (5.4); `LodTree.CollectRequests` is its CPU twin for tests and for `EDWINCRAFT_GPU_CULLING=off`. `LodStreamer` starts at most 1,024 nodes at a time, loads and unloads children in groups of eight, and unloads by distance (1.25 × the refine distance) rather than by GPU usage stamps, so a parent always outlives its children. LOD0 is not requested by the GPU: physics and edits need its blocks whatever the camera sees, so `ChunkRequestor` loads it, and LOD1 gives way octant by octant where LOD0 has a published mesh. Nodes that are entirely solid or air with a safe margin (`ChunkData.IsUniform`) are never refined, which ends the tree early under ground and in the sky. Far chunks are generated only (no saved edits, no trees) at background priority and mesh alone: blocky ones store the air bits of the cells around them (`ChunkData.BorderAir`). Once the mesh is on the GPU the CPU copy is dropped (`ReleaseMeshSource`). Far meshes wait until no LOD0 mesh request waits, have their own limit (`MeshRequestCoordinator.FarLimit`, 512), run on the Streaming queue and upload from `FarUploadQueue` with the time left after the LOD0 uploads, so far terrain never delays the terrain around the player. Depth is reversed (`DepthConvention`: near plane at depth 1, far at 0, clip control zero-to-one, depth test greater) and the world is drawn into `SceneTarget`, a framebuffer with a 32-bit float depth buffer and the game's MSAA that is resolved into the window afterwards (the window itself has no samples; the PS1 look's target has float depth too). The old 24-bit window depth kept about 40 blocks of resolution at 8 km, so distant shores and skirts flickered; float reversed depth keeps roughly the same relative precision at every distance. `hiz.comp` therefore keeps the smallest depth as the farthest. The menu and the UI keep OpenGL's default depth. Known limits: far above the speed slider's 100 blocks/s the far levels fall behind and stay coarse. Smooth far terrain (`GameSettings.SmoothFarTerrain`, default on, Engine Settings "Smooth Far Terrain"): levels from `FirstSmoothLodLevel` (LOD4) up are generated by `TerrainGenerator.GenerateSmoothChunk` as surfaces instead of cubes. It samples the density on the chunk's grid points -1..16 (18³ samples, one point beyond each face) and builds a naive surface net (`SurfaceNets`: one vertex per cell with a sign change at the average of its edge crossings, one quad per sign-changing edge; negative density is solid). A chunk owns the edges that start at local points 0..15 and reads the border cells itself, so it needs no neighbor chunk to mesh and two chunks meet without a crack. Materials follow the block rules by height, biome and slope (steep: stone side, slopes: dirt, tops: grass, sand or snow); the chunk just below sea level adds a flat water surface where the sea-level plane is open. No caves or trees. The triangles are stored in `ChunkData.SmoothTriangles` (no blocks) and copied by `SmoothLodMesher`; see 5.1 for the format. Skirts close the cracks where two levels meet (they sample at different steps): every open edge of an octant's part of a smooth mesh gets a strip sloping one cell into the solid side and one cell outward (`SurfaceNets.SkirtDepth`), so it covers the gap seen from the side and from above. Skirts come last in the mesh (`ChunkData.SmoothSkirtStart`), and the GPU draws them only for nodes a finer level may touch: `lod.comp` marks a drawn node when one of its octants is refined or a neighbor of its size is close enough to refine, and `cull.comp` stops the node's last draw range at the skirts otherwise (they would add about 46 % triangles if always drawn). Blocky far chunks (`CoarseLodMesher` with `BorderAir`) add the side faces of top-exposed cells at their faces and octant borders instead (about 15 % more faces). The camera is always on the finer side of a border, so skirts on the coarser side are enough. Smooth triangles are grouped by the main axis of their normal (`FaceGroups`, the sea surface in the top group; skirts after the groups). A normal is then at most 54.7° off its axis, so `cull.comp` (and `FaceGroups.SmoothVisibleMask` on the CPU path) skips a group only when the camera lies behind every point of the mesh along that axis by more than √2 times its distance across, which leaves out about 9.5 % of smooth triangles. Toggling the setting reloads the smooth levels. With LOD on, fog ends at the tree's view distance and the far plane moves out with it (`Renderer.FarPlaneFor`, at least 1,500). Frame benchmarks turn LOD off.
- World type files are not wired into the generator; `world_def.json` is empty.
- Walking mode (`PlayerBody`) adds gravity and voxel collision, and steps up one-block ledges without jumping while on the ground, and holding Shift sneaks (1.5 blocks/s; horizontal moves that would leave no block under the body are cancelled, so you cannot walk off an edge) (`StepHeight`, needs full body headroom above the ledge); flying remains the default. G or two Space presses within 0.3 s (`PlayerCharacter.DoubleTapSeconds`) switch modes. Walking is survival (health, mining time, inventory, crafting); flying is creative. No flowing water; light is AO, the day-night light and block light from lanterns.
- `Game` keeps much of its state in statics, so run a single game instance per process (headless sessions are fine).
- Debug camera (F1): renders from its own position and moves with WASD and mouse while the player stays put; culling, LOD choice and chunk streaming follow the player camera, so it shows what the player's view loads.

## 14. How to extend

Short recipes for the three most common additions. Keep them up to date when the steps change.

### Add a block

1. Put `<name>.json` in `EdwinCraft/Content/Core/Blocks/` and its PNGs in `EdwinCraft/Content/Core/Textures/` (format in 6.1).
2. Set its behaviour in `properties`: `hardness`, `isSolid`, `isTransparent`, `seeThrough`, `falls`, `sound`, `tint`, `lightEmission`. Add an `ore` block to make it generate as veins in stone.
3. Only if the block should take over an engine job (surface, trees, water, ...), name it in `Blocks/roles.json`.
4. For crafting, add an entry to `Content/Core/Recipes/recipes.json`.
5. No C# change is needed. Run the tests: an unknown texture name fails at load with the file and face.

### Add a character or NPC

1. Add `tools/characters/specs/<name>.py` with a `<name>_spec()` (copy the closest existing one), list it in `SPECS` in `tools/characters/build_characters.py` and build the mesh: `blender -b --python tools/characters/build_characters.py -- <name>`. Follow the PSX rules in docs/characters.md (one welded mesh of 800 to 1,500 triangles, one 256x256 atlas).
2. Write `EdwinCraft/Content/Core/Characters/<name>.json` with `"mesh": "<name>.glb"` and its clips (`idle`, `walk`, optionally `fall`, `run`, `swim`, `fly`), keyed by bone name (`"sharedClips": ["humanoid"]` adds the shared `fall` and `swim` from `Characters/Clips/`), and an `"npc"` block saying where and when it spawns (weight, biomes, day or night, stroll radius, voice; see docs/characters.md).
3. Optional voice: `EdwinCraft/Content/Core/Sounds/npc_<name>_0.wav`.
4. Check it with `EdwinCraft --characters` (hot reload) or `--character-shot out.png --only <name>`. Every file except `player.json` becomes an NPC kind.

### Add a game feature

1. Put the logic in its own class: Core when it changes the world or must run the same on a server (a block rule goes into `BlockRules` in `EdwinCraft.Core/Rules`: `Break`, `Place`, and `Tick` for changes the world makes by itself) (it gets `World`, `BlockRegistry`, `GameSettings` through its constructor), the app when it is only sound, visuals or UI.
2. A setting goes into `GameSettings` (default) and into exactly one of `IWorldSettings` (what a world is, saved in world.json), `ISessionRules` (simulation rules the host picks) or `IClientSettings` (one player's view, sound, input), which `SettingsGroupsTests` checks; `GameSettings.Clone`, `UserSettings` (`From` and `ApplyTo`) if it should be saved, and a checkbox in the engine settings. Switch it off in frame benchmarks.
3. Make the app part an `IGameSystem` in `EdwinCraft/Systems` (`Update` per frame for camera, input and visuals; `Tick` on the fixed simulation tick for world simulation, which is everything a server would run: block rules, clocks, NPC movement; `BeforeRender`, `Save`, `Exit`; all optional). Bind its keys in its constructor and add one line to `Game.CreateSystems`. Something the UI shows goes into `HudState` (filled in `Game.UpdateHud`); something the UI does is an action on `UIManager`. The UI and renderer never read `Game`. Systems are not created in frame benchmarks. `Game` keeps only the world, player, streaming, renderer and UI.
4. Drawing: an `IRenderPass` (`Graphics/Passes`, with an `Order` among `PassOrder`'s) that draws from the per-frame `FrameContext` (view, projection, camera origin, fog, daylight), its shader files in `Graphics/Shader` (copied by one glob; a line `#include "file"` inserts a shared file from there), and `renderer.AddPass(...)` in the system that owns the data. The terrain renderer needs no edit.
5. A key: an `Actions` value and one `ActionCatalog` entry (default key or mouse button, German label, category); the binding goes in the system's constructor. The start menu's list and the controls page are generated from the catalog, where players can change the keys (see 7, Bindings).
6. Saved per world: a field in `PlayerSave` (per player) or `WorldManifest` (shared world state). Add tests in `EdwinCraft.Tests` and run the game headless once, since tests don't run `Game.Update`.

