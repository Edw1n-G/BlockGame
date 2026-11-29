# AI Agent Instructions for EdwinCraft

These are the coding constraints for EdwinCraft. See [Documentation.md](Documentation.md) for the current layout and runtime architecture.

## Architecture & Boundaries

- **Deferred State Machine**: The app's lifecycle is driven by `StateManager`. Heavy systems live inside discrete states (`IStates` like `Menu.cs`, `Game.cs`). Use `StateChange` to schedule transitions at the end of `StateManager.onUpdate`.
- **Core boundary**: Engine logic belongs in `EdwinCraft.Core`, which must not use OpenGL, windowing, input-device or image libraries. The app supplies `GlChunkMeshFactory`; headless sessions use `NullChunkGpuMeshFactory` through `IChunkGpuMeshFactory`.
- **Namespaces**: Match folders beneath each project's root namespace: `EdwinCraft`, `EdwinCraft.Core`, `EdwinCraft.Tests`, or `EdwinCraft.Benchmarks`.
- **Comments**: Write source comments and XML documentation in English. Explain constraints and rationale; omit comments that only repeat the code.
- **Global Static Façades**: Most subsystem interactions should use the centralized static APIs configured in `Game.Enter()`:
  - `World.ModifyBlock()` / `World.GetBlock()` for terrain changes.
  - `Physics.Raycast()` for DDA voxel raycasting.
  - `InputManager` for event bindings and state polling.
  - `GameSettings` for global configuration values.
- **Requestor consistency**: Keep the committed selection region consistent with its active set. Canceled/failed plans roll back additions; explicit unload invalidates the region. Retain movement/reset/resize/failure/wraparound tests.

## Terrain Generation & Threading

- **Strict Threading Model**:
  - `TerrainGenerator` and CPU-side meshing (`Lod0Mesher`) run on `JobScheduler` worker threads. `ChunkRequestor` also uses a background task.
  - **IMPORTANT:** ALL OpenGL/GPU interactions (`UploadToGpu`, `gl.DrawElements`, etc.) MUST run on the main thread. Meshes are queued to `UploadQueue` and uploaded by `Renderer.Render()` with a roughly 5 ms frame budget.
- **Job priorities**: Use explicit `JobPriority.NextFrame`, `Interactive`, `Streaming`, or `Background`; see [Documentation.md](Documentation.md#four-cpu-job-queues). NextFrame is for short CPU work, not a deadline guarantee or GPU access. Mesh jobs use Interactive and generation uses Streaming. Keep the mesh reservation limit independent of priority and retain all-queue shutdown/fairness tests.
- **Coordinate Systems**: The game strictly separates World Coordinates (`x, y, z`) and Chunk Grid Coordinates (`ChunkCoord`). A single chunk is 16x16x16 blocks. Use `ChunkData` helper methods (`WorldToChunkCoord`, `WorldToLocal`) to convert safely.
- **GC Pressure Mitigation**: We avoid allocations during meshing. Always use the object pools provided by `ChunkProvider` (`VramPool`, `VertexListPool`, `IndexListPool`) instead of instantiating new lists for vertex/index arrays.

## Rendering Pipeline & Shader Quirks

- **No UV Data in Vertices**: We use `Texture2DArray` for block textures. UVs are computationally generated in `shader.vert` using `gl_VertexID % 4`. 
- **Vertex Layout**: Each vertex is 16 bytes: three position floats, a `ushort` texture layer, a byte AO level (0–3), and one padding byte. Keep `ChunkVertexFormat` (Core), `ChunkVertexLayout` (app), mesh writers and shaders consistent.
- **Meshing & AO Flow**: Adding new block geometries? You must correctly split quads based on the AO brightness gradient (`CalcAoLevel()`) to prevent interpolation artifacts across the diagonal.

## Input & UI Patterns

- **Action-Based Input**: Do not map raw Silk.NET inputs manually. Bind C# Actions to keys in `InputManager` (e.g., `inputManager.SetActionBindings(Actions.ToggleDebugCamera, callback)`).
- **GUI**: We use Egui.NET via `GameEguiIntegration` and the package Silk integration. Draw UI in `_uiIntegration.Run(ctx => Draw(ctx))` during the active state's Render pass.

## Verification and performance work

- Run the full correctness suite before accepting engine changes; GPU changes also need real-game validation. Tier C is currently pending reference/profile and a non-cap-limited frame-pacing workload: require a real-game Smoke check and disclose the missing performance gate until it is established. Separate GPU elapsed comparisons can evaluate capped runs once their reference and evidence requirements are met; they do not establish FPS gains. All benchmark runs must stay capped at 500 FPS or lower.
- Follow [docs/benchmarking.md](docs/benchmarking.md) for the benchmark workflow, baseline lifecycle, evidence requirements and comparison gates.
- Record measured SHAs, result tables and result-specific limitations in [docs/benchmark-history.md](docs/benchmark-history.md). Keep raw run output under ignored `artifacts/` and never commit it.
