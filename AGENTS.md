# AI Agent Instructions for EdwinCraft

These are the coding constraints for EdwinCraft. See [Documentation.md](Documentation.md) for the current layout and runtime architecture.

## Architecture & Boundaries

- **Deferred State Machine**: The app's lifecycle is driven by `StateManager`. Heavy systems live inside discrete states (`IStates` like `Menu.cs`, `Game.cs`). Use `StateChange` to schedule transitions at the end of `StateManager.onUpdate`.
- **Core boundary**: Engine logic belongs in `EdwinCraft.Core`, which must not use Vulkan, windowing, input-device or image libraries. The app supplies `ChunkMeshFactory`; headless sessions use `NullChunkGpuMeshFactory` through `IChunkGpuMeshFactory`.
- **Namespaces**: Match folders beneath each project's root namespace: `EdwinCraft`, `EdwinCraft.Core`, `EdwinCraft.Networking`, `EdwinCraft.Server`, `EdwinCraft.Tests`, or `EdwinCraft.Benchmarks`.
- **Networking boundary**: `EdwinCraft.Networking` and `EdwinCraft.Server` reference Core (and Networking) only, never the app. LiteNetLib types stay inside `LiteNetTransport.cs`; packets are plain data decoded by `PacketCodec` (no reflection serializers); transport events are handled on the owner thread inside `PollEvents`. Player identity comes from the connection, never from packet contents.
- **Comments**: Write source comments and XML documentation in English. Explain constraints and rationale; omit comments that only repeat the code.
- **Static code only as an exception**: Write instance classes that get what they need through their constructor, so that each can be tested on its own and two engines can run side by side. No static mutable fields, static events, singletons or `Current`/`Instance` accessors. Static is allowed only for: constants and immutable tables; pure functions, which depend on nothing but their arguments (`ChunkData.ToIndex`, `ChunkSelection.Calculate`); extension methods; factory methods; and what the language or platform demands (`Main`, P/Invoke). Anything else needs a comment that says why an instance does not work. When you touch older static code, do not add to it, and remove it where the change allows.
- **Engine access**: Take the instances on `EngineContext` (`World`, `BlockRegistry`, `Physics`, `Settings`) through constructors; there is no static way to reach them. What outlives a world (settings, window, benchmark options, overlay switches) is on `AppSession`, which every state gets. The known static exceptions are listed in `NoStaticStateTests`, which fails on any other static field that can change.
- **Small parts behind narrow interfaces**: A class that needs only a few calls of a large one takes an interface with just those, like `ChunkRequestor` with `IChunkFocus` and `IChunkLoader`. `ChunkProvider` only puts its parts together: new chunk behavior goes into the part it belongs to, or a new one, with a test of that part.
- **Content files**: List them with `ContentFolders.Files` and read them with `ContentFile.Read`, so that mods can add and change them ([docs/mods.md](docs/mods.md)).
- **No block names in code**: Never write `"core:..."` in engine or app code. A job the engine gives a block goes through `BlockRoles` and `Content/<Namespace>/Blocks/roles.json`; per-block behaviour (solid, transparent, see-through, falls, sound, tint, light, hardness, contact damage, texture scroll/wobble) is a property in the block's JSON. Recipes are JSON in `Content/<Namespace>/Recipes`.
- **Simulation on the tick**: World simulation (block rules, `WorldClock`, NPC movement) runs in `Game.FixedUpdate` / `IGameSystem.Tick` at the fixed rate; drawing interpolates with `FixedTick.Alpha`. The camera, input, particles and sound run every frame.
- **Features stay out of `Game`**: Put a new feature in its own class (Core when it is simulation, app when it is presentation) and keep `Game` to wiring it up. See "How to extend" in Documentation.md.
- **Hidden chunks are not loaded**: `VisibleChunkLoader` lets a LOD0 chunk load only when the player could see it (`ChunkSight`), so an unloaded chunk can be right below the player. Treat unloaded as unknown, never as air. `ChunkSight` may load too much but must never miss a chunk on a straight line from the eyes; keep its ray test.
- **Requestor consistency**: Keep the committed selection region consistent with its active set. Canceled/failed plans roll back additions; explicit unload invalidates the region. Retain movement/reset/resize/failure/wraparound tests.

## Terrain Generation & Threading

- **Strict Threading Model**:
  - `TerrainGenerator` and CPU-side meshing (`Lod0Mesher`) run on `JobScheduler` worker threads. `ChunkRequestor` also uses a background task.
  - **IMPORTANT:** ALL GPU interactions (`UploadToGpu`, everything on `Gpu`) MUST run on the main thread. Meshes are queued to `UploadQueue` and uploaded by `Renderer.Render()` with a 2 ms per-frame budget (`Renderer.UploadBudgetMilliseconds`).
- **Job priorities**: Use explicit `JobPriority.NextFrame`, `Interactive`, `Streaming`, or `Background`; see [Documentation.md](Documentation.md#four-cpu-job-queues). NextFrame is for short CPU work, not a deadline guarantee or GPU access. Mesh jobs use Interactive and generation uses Streaming. Keep the mesh reservation limit independent of priority and retain all-queue shutdown/fairness tests.
- **Coordinate Systems**: The game strictly separates World Coordinates (`x, y, z`) and Chunk Grid Coordinates (`ChunkCoord`). A single chunk is 16x16x16 blocks. Use `ChunkData` helper methods (`WorldToChunkCoord`, `WorldToLocal`) to convert safely.
- **GC Pressure Mitigation**: We avoid allocations during meshing. Use `ChunkProvider.FaceListPool` instead of instantiating new lists for packed face arrays. GPU storage uses `MeshPageAllocator` and shared SSBO slabs; do not reintroduce per-chunk GPU buffers or the removed `VramPool`.

## Rendering Pipeline & Shader Quirks

- **Vulkan only through `Gpu`**: Renderers use the classes in `Graphics/Vulkan` (`Gpu`, `Shader`, `GpuBuffer`, `GpuTexture`, `RenderTarget`, `DrawState`) and never call Vulkan themselves. State belongs to the draw (`DrawState`), nothing is left switched on. `Gpu.Upload` is valid for one frame only; free things with `Dispose`, which waits for the card. Run graphics changes once with `EDWINCRAFT_VULKAN_VALIDATION=1`; it must stay silent. See Documentation.md 5.0.
- **Light comes from `SceneLight`**: A shader for things in the world includes `sun_shadow.glsl`, `light_grid.glsl` and `carried_light.glsl` and gets its uniforms from `SceneLight.SetOn`. Do not multiply with the plain daylight, or the thing glows in caves. See Documentation.md 5.6 and 5.7.
- **HDR**: Fragment shaders of the world end with `toLinear` (`hdr.glsl`); only light that may be brighter than white is added after it. See Documentation.md 5.8.
- **No UV Data in Vertices**: We use `Texture2DArray` for block textures. UVs are computationally generated in `shader.vert` using the triangle corner selected from `gl_VertexID % 6`.
- **Packed Face Layout**: Each face is exactly 8 bytes (two uints). Word 0: local x/y/z (4 bits each), face (3 bits), texture layer (16 bits); word 1: four 2-bit AO levels, light (4 bits), box code (3 bits), then bit 15 and 16 bits for the number of a quad of a block model (`BlockModels`, `block_model.glsl`). With bit 15 clear, the top face under a plant holds the plant's ground color in those 16 bits (`BlockModels.GroundOf`). Unused bits are zero. Keep `BaseMesher.AddFace`, the SSBO vertex-pulling shader and golden geometry tests consistent. Smooth far-terrain chunks (LOD4+) use their own triangle records (`SurfaceNets`, flag bit 0 in the chunk entry; see Documentation.md 5.1). No index buffer or diagonal bit; the shader recomputes the AO flip.
- **Paged GPU Residency**: Chunk handles own page runs. Remesh by allocating and uploading a replacement, publishing it, then retiring old pages after drawing. Indirect commands are the 16-byte non-indexed format; `firstInstance` is the node index, which holds origin and LOD scale. Keep allocation independently testable.
- **GPU LOD and Culling**: `lod.comp` must keep choosing the same nodes as its CPU twin (`LodTree`), and `cull.comp` the same faces as `Frustum` and `FaceGroups.VisibleMask`; change both sides together. Far terrain is loaded only on request (`LodStreamer`); a missing child must leave its octant to the parent. Nodes are addressed by `LodGrid` arithmetic, never by stored pointers. GLSL leaves `%` undefined for negative operands. Occlusion culling may only skip chunks and objects (`ObjectOcclusion`) no pixel of which is visible, and stays off while `ViewCamera` is set.
- **Reversed depth**: The world is drawn with reversed float depth (`DepthConvention`): projections go through `DepthConvention.Reverse`, nearer means greater depth, the depth clear is 0, and anything that reads depth (Hi-Z) treats small values as far.
- **Meshing & AO Flow**: Adding new block geometries? You must correctly split quads based on the AO brightness gradient (`CalcAoLevel()`) to prevent interpolation artifacts across the diagonal.

## Input & UI Patterns

- **Action-Based Input**: Do not map raw Silk.NET inputs manually. Bind C# Actions to keys in `InputManager` (e.g., `inputManager.SetActionBindings(Actions.ToggleDebugCamera, callback)`).
- **UI text**: Never write player-facing text as a literal. Add a key to `Content/Core/Text/de.json` and show it with `UiText.T("key")`. Logs and exception messages are English literals.
- **GUI**: We use Egui.NET via `GameEguiIntegration` and the package Silk integration. Draw UI in `_uiIntegration.Run(ctx => Draw(ctx))` during the active state's Render pass. While playing it runs only 30 times per second, not every frame.
- **UI look**: No colors, fonts, frames or screen positions in UI code: take them from `UiTheme` and `UiSkin`, which read `Content/Core/Ui` so that mods can change them.
- **UI structure**: One class per part: an `IUiElement` for a panel, window or HUD display, an `IUiPage` opened through `PageStack` for a full-screen page. `UIManager` and `Menu` only choose what is shown. Keep state and rules that need no drawing in their own testable class (like `BindingEditor` for `ControlsPage`).

## Verification and performance work

- Follow [docs/benchmarking.md](docs/benchmarking.md) for required tests, local GPU validation, capped runs, comparison gates and baseline lifecycle. Do not turn Smoke or cap-limited frame evidence into a performance claim.
- Record measured revisions, results and limitations in [docs/benchmark-history.md](docs/benchmark-history.md). Keep raw output under ignored `artifacts/`.
