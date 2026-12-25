# LiteNetLib integration: file and ownership plan

Status: proposed implementation design, 2026-12-02. Progress: change A is partly done (`PlayerCommand`/`PlayerMotion` in Core); change D's transport, codec and handshake and change E's fixed-tick player replication (`PlayerSimulation`, `ServerPlayers`, `ClientPlayers`, replication hosts) exist in `EdwinCraft.Networking` and Core (2026-12-10), tested in memory and over UDP, `EdwinCraft.Server` is a dedicated headless server with walking bots, and the start menu can join a server: movement is server-authoritative with prediction and other players are drawn. Block edits are server-authoritative and replicated (reach and rate checked, late joiners get all edits); chunk transfers and hosting from the game are not done yet (clients generate terrain from the seed). Everything else is still a plan.

The first playable target is a server-authoritative game for 2–8 players over LAN or direct IP: hosting, joining, visible players, streamed terrain, and synchronized block edits. The same server logic runs inside the game or in a headless executable. Single-player stays available without sockets. Initial multiplayer terrain uses LOD0, with configurable, bounded view distances.

## 1. Architecture decisions

“Flat” means shallow feature folders, direct composition, and a short dependency chain. It does not mean putting unrelated responsibilities into one manager. Keep existing folders; do not reorganize the renderer or terrain implementation as part of networking.

```text
EdwinCraft                 -> EdwinCraft.Networking -> EdwinCraft.Core
EdwinCraft                 -------------------------> EdwinCraft.Core
EdwinCraft.Server          -> EdwinCraft.Networking -> EdwinCraft.Core
EdwinCraft.Tests           -> the projects under test

EdwinCraft.Networking      -> LiteNetLib
EdwinCraft.Core            -> no LiteNetLib, GL, input-device, or UI dependencies
EdwinCraft.Server          -> no reference to EdwinCraft
```

Use only two new production projects: `EdwinCraft.Networking` and `EdwinCraft.Server`. Keep Networking's files directly in its project root initially. Add one shallow `Gameplay` folder in Core and one `Sessions` folder in the app. Place other additions beside their existing owners.

Namespace follows location, including the two new project roots. Update AGENTS.md's project namespace list when those projects are introduced.

Rules for implementation:

- Use concrete constructor-injected components. Introduce interfaces only at actual substitution boundaries: transport, chunk source, and app gameplay session.
- Group small related records/enums with their contract or feature. Do not create a file per packet record.
- Avoid a generic event bus, service locator, dependency-injection framework, repository layer, or inheritance-based packet handlers.
- A session coordinator orders work and forwards messages; movement, chunk replication, serialization, and edit validation belong to their own components.
- Wire messages are data. They do not execute gameplay, look up global contexts, or contain engine/GL objects.
- Keep existing static engine facades for app-facing use. Background server code uses explicit engine dependencies; it never replaces the process-global client context.
- The plan lists eventual files, not scaffolding to create immediately. Add each file with the implementation and tests that need it.

## 2. Runtime ownership

| Component | Owns | Must not own |
|---|---|---|
| `Game` | Active app session, input bindings, camera, rendering, UI | Server rules, packet decoding, transport queues |
| `LocalGameSession` | One engine context and one authoritative gameplay session | UDP sockets |
| `NetworkGameSession` | Client engine/context, network client, optional hosted `ServerRuntime` | GL resources or duplicate movement rules |
| `ServerRuntime` | Server thread, headless engine, authoritative session, network server | Client context or window |
| `AuthoritativeSession` | Players, accepted input queues, simulation tick, block-action processing | Peers, channels, packet formats |
| `NetworkServer` | Peer lifecycle, peer-to-player mapping, handshake, replication components | Terrain generation or movement implementation |
| `NetworkClient` | Client connection state, transport, message dispatch, player replication | Direct rendering or a second owner for its engine |
| `EngineContext` | Provider, chunk source, scheduler and existing engine services | Transport ownership |
| `ChunkProvider` | Request lifetimes, loaded data, mesh invalidation and residency | Network subscription policy |
| `ServerChunks` | Per-peer subscriptions, transfer scheduling, revision/delta delivery | Long-term edit storage |
| `ClientChunks` | Remote load adapter, snapshot assembly, pending deltas | GPU meshes |
| `WorldEditStore` | Session-lifetime edits and authoritative chunk revisions | Network delivery state |

`ClientChunks` is constructed before the client engine and injected as its `IChunkSource`. The engine owns its lifetime; `NetworkClient` borrows it for dispatch. Similarly, `NetworkServer` borrows the engine and authoritative session owned by `ServerRuntime`. Constructor and disposal documentation must make these borrowed references explicit.

Single-player uses the same Core rules against its one rendering engine. Hosting creates a separate headless server engine and a client engine, with the local player using the normal network client path over loopback. Do not share mutable chunk arrays between those engines.

## 3. Step 1 — Separate gameplay and presentation

### Files to create

All paths below are relative to the repository root.

| File | Responsibility and useful public surface |
|---|---|
| `EdwinCraft.Core/Player/PlayerState.cs` | Player ID, position, yaw/pitch and simulation state. Value types with no camera or input references. |
| `EdwinCraft.Core/Player/PlayerCommand.cs` | Numbered movement command: sequence, input axes, view orientation, and intended tick. No client-controlled speed or elapsed simulation duration. |
| `EdwinCraft.Core/Player/PlayerSimulation.cs` | Pure `Step(state, command, rules, fixedDelta)` function implementing today's flying movement. Shared by server, local play and client prediction. |
| `EdwinCraft.Core/Gameplay/SessionRules.cs` | Immutable authority-owned settings: movement speed, reach, tick rate and world limits. Keep these separate from local render/window preferences. |
| `EdwinCraft.Core/Gameplay/BlockActions.cs` | Break/place request, action ID, result/rejection reason and accepted block-change records. Coordinates are explicit world coordinates. |
| `EdwinCraft.Core/Gameplay/AuthoritativeSession.cs` | Player allocation/removal, bounded input admission, fixed-tick simulation and action ordering. Exposes snapshots/results for callers to consume. Has no peer IDs. |
| `EdwinCraft/Sessions/IGameSession.cs` | App boundary: status, local player, remote-player snapshots, submit movement/action, update, and retryable shutdown. Includes small status/result records. |
| `EdwinCraft/Sessions/LocalGameSession.cs` | Adapts the Core authority to local play using the existing engine and generated terrain. Implements the same session API as multiplayer. |

### Files to change

| Existing file | Change |
|---|---|
| `EdwinCraft/Player/PlayerCharacter.cs` | Keep camera and chunk-change notifications. Build action requests instead of calling `World.SetBlock` directly. Update the camera from session player state. |
| `EdwinCraft/Player/PlayerMovement.cs` | Started: builds a `PlayerCommand` (Core) each frame and applies `PlayerMotion` (Core, pure: walk velocity and flight offset from axes, yaw, sprint, sneak); the debug camera uses the same flight rule. Still to do: submit commands to a session instead of moving the player directly. Remove duplicated player simulation after Core parity is proven. Retain a separate local debug-camera movement path. |
| `EdwinCraft/Player/RealMovementInput.cs` | Continue action-based input sampling; accumulate look/input correctly across fixed ticks. Do not serialize Silk input objects. |
| `EdwinCraft.Core/Player/IMovementInput.cs` | Preserve scripted benchmark semantics; adapt samples into the new command model without changing the existing benchmark path silently. |
| `EdwinCraft/States/Game.cs` | Accept session options and delegate gameplay to `IGameSession`. Convert gameplay-resource statics to instance ownership as their callers are migrated. |
| `EdwinCraft/Graphics/UI/UIManager.cs` | Done: reads `HudState`, which `Game` fills each frame, and calls back through actions. A client can fill it from session state. |
| `EdwinCraft/Graphics/ShaderManager.cs` | Done: `Use(gl, camera, viewCamera)`; the debug camera is `Renderer.ViewCamera`, set by `CameraRig`. |

The initial extraction preserves existing movement behavior, including diagonal normalization, pitch clamping, chunk-change notifications and debug-camera independence. Fixed-tick network scheduling follows in step 3. If benchmark movement semantics change, version the affected workload and collect matching baselines as required by benchmarking.md.

**Acceptance:** local movement, block interaction and benchmark trajectories remain correct; session isolation tests still pass. No networking dependency is introduced into Core.

## 4. Step 2 — Transport and connection protocol

### Files to create

These files are directly under `EdwinCraft.Networking/`, namespace `EdwinCraft.Networking`.

| File | Responsibility |
|---|---|
| `EdwinCraft.Networking.csproj` | `net10.0` library, Core reference, pinned LiteNetLib package. Initial proposed version: 2.1.5. |
| `NetworkOptions.cs` | Ports, peer limits, connection/handshake timeouts and queue/byte limits. Validate once at construction. Do not add these to global render settings. |
| `INetworkTransport.cs` | Start/connect, bounded event polling, send with admission result, disconnect and stop. Defines transport-neutral peer handle, event and delivery enums. No LiteNetLib types escape this boundary. |
| `LiteNetTransport.cs` | The only production file that directly uses LiteNetLib managers/peers/readers. Converts callbacks to transport events, enforces byte limits and recycles readers. |
| `Protocol.cs` | Protocol version, packet IDs, channel assignments, packet envelope and maximum message sizes. Defines stable wire values explicitly. |
| `ConnectionPackets.cs` | Hello, welcome/reject, ready, player roster/join/leave and disconnect payload records. |
| `PlayerPackets.cs` | Input batch and server player-snapshot payloads, with acknowledged input sequence and server tick. |
| `WorldPackets.cs` | View/subscription control, chunk segments/acknowledgments, resync, block commands/results and deltas. |
| `PacketCodec.cs` | Explicit field-by-field binary encoding/decoding and structural validation. No reflection serializer or arbitrary object deserialization. Returns controlled parse errors. |
| `NetworkClient.cs` | Client state machine and routing to `ClientPlayers`/`ClientChunks`. Only admits world/player messages after handshake readiness. |
| `NetworkServer.cs` | Peer lifecycle, handshake deadlines, player assignment, dispatch, and per-peer budgets. The server's connection-to-player mapping determines identity; payload IDs cannot select another player. This is connection ownership, not account authentication. |
| `NetworkMetrics.cs` | Byte/packet counters, RTT, rejection counts, queued bytes and snapshot/transfer lag. Plain snapshots for UI or console consumption. |

Also create `EdwinCraft.Core/Blocks/BlockManifest.cs`: stable ordered block-ID/name/definition description and compatibility fingerprint. Modify `BlockRegistry.cs` to expose this without texture loading or leaking mutable registry state.

Initially require an exact manifest match, including numeric ID assignment. Fail clearly if definitions differ. This is simpler than remapping IDs; remapping can be introduced later with a protocol change. World/session ID and authoritative rules are sent in the welcome response. Never use a short peer ID as persistent player identity across reconnects.

### Contract and state decisions

```text
Disconnected -> Connecting -> Handshaking -> Synchronizing -> Playing
       any active state -> Disconnecting -> Disconnected / Failed
```

Transport connected is not gameplay ready. Enter Playing only after valid world metadata, player spawn, and the agreed initial nearby chunk set are available. Both connection and synchronization have deadlines/cancel paths. The server also tracks each peer's readiness independently.

| Channel | Delivery | Messages |
|---|---|---|
| 0 | Reliable ordered | Handshake, player lifecycle, view/subscription control, transfer receipts |
| 1 | Sequenced | Input history batches and complete player-state snapshots |
| 2 | Reliable ordered | Block requests/results and chunk deltas |
| 3 | Reliable unordered | Independently indexed chunk snapshot segments |

Only one logical sequenced stream per direction uses channel 1: a client input batch and a server snapshot containing the current relevant players. Sending each player's state as an unrelated sequenced packet would allow one player's update to supersede another's.

Every post-handshake message is tied to the current session/connection generation. Chunk messages additionally identify the chunk subscription generation. Never assume ordering between channels.

The codec fixes byte order and field widths. Bound strings, record counts, packet sizes, coordinates and enum values before allocating. Check finite floating-point values. `ChunkCoord` currently stores signed 16-bit axes and silently casts constructor arguments: validate before constructing it. Preserve existing Core wraparound tests without allowing unvalidated network integers to wrap into another requested coordinate.

Receive callbacks finish consuming/copying bytes before readers are recycled. A transport event owns its buffer until handled/disposed; pooled memory cannot be retained past that lifetime. Sending either copies before returning or transfers explicit ownership—document and test the selected implementation.

For the first implementation, `TrySend` copies accepted payloads before returning and returns a backpressure result when the byte budget is exhausted. This gives codecs a simple reusable-buffer lifetime. `PollEvents` invokes a supplied event sink synchronously within its event budget; the sink must finish reading the owned bytes before returning. Only work explicitly admitted to a bounded decoder queue may retain a copied buffer. Do not expose a second unbounded event queue behind the transport interface.

**Acceptance:** real UDP loopback connection, clean disconnect, invalid-version/content rejection, handshake timeout and malformed-message tests. No gameplay or GL work happens in a transport callback.

## 5. Step 3 — Player simulation and replication

### Files to create

| File | Responsibility |
|---|---|
| `EdwinCraft.Core/Engine/FixedStepClock.cs` | Monotonic fixed-step accumulator with a catch-up limit and overload accounting. No sleeping, threads or window dependency. |
| `EdwinCraft.Networking/ClientPlayers.cs` | Bounded local command history, prediction/reconciliation through `PlayerSimulation`, remote snapshot history and interpolation queries. |
| `EdwinCraft.Networking/ServerPlayers.cs` | Validate input batches against peer/player ownership, admit commands, and build snapshots with processed-input acknowledgments. Calls Core authority for simulation. |
| `EdwinCraft/Graphics/RemotePlayerRenderer.cs` | Render simple remote player markers/avatars using session snapshots. Own its GL resources, created/drawn/disposed on the main thread. |
| `EdwinCraft/Graphics/Shader/player.vert` | Minimal remote-avatar vertex transformation, separate from the terrain SSBO shader. |
| `EdwinCraft/Graphics/Shader/player.frag` | Simple remote-avatar color output. |

Start with 60 simulation ticks/second and 20 player snapshots/second. These are configuration defaults to validate, not measured optimum values. Rendering remains independent.

Commands carry inputs rather than positions or client-controlled time. The server executes at most the allowed simulation steps per tick; a backlog of commands cannot speed up a player. Define a short missing-input grace period, then neutral input so lost packets cannot cause indefinite movement. Late commands for finalized ticks are discarded; gaps are acknowledged consistently. Handle sequence wraparound deliberately.

Each input packet repeats a bounded recent history. On correction, the client restores the authoritative state, removes acknowledged commands and replays the remaining history using the same Core function. Limit history age/count and perform a full reset if recovery falls outside that window. Server speed/reach rules override local settings.

Remote players interpolate against estimated server time with a small buffer. Bound extrapolation, reset history on teleport/respawn, and ignore old-generation snapshots. A snapshot for a not-yet-announced player is buffered within a limit or ignored until roster information arrives.

`PlayerMovement` accumulates look input once and distributes it across generated commands; it must not apply the same mouse delta repeatedly during catch-up ticks. Debug camera movement never creates player input or changes authoritative subscriptions.

**Acceptance:** reproducible simulation, prediction convergence, input duplication/loss/gaps, sequence wraparound, teleports and two real clients displaying each other.

## 6. Step 4 — Chunk loading and replication

### Core files to create

| File | Responsibility |
|---|---|
| `EdwinCraft.Core/Terrain/Chunks/IChunkSource.cs` | Small source contract plus load request/result records. Request, cancel, pump completions and stop admission; no networking types. Requests contain coordinate and provider lifetime token. |
| `EdwinCraft.Core/Terrain/Chunks/GeneratedChunkSource.cs` | Schedule existing terrain jobs, collect bounded completions, and publish results on the owning update/tick thread. Optionally apply the session edit store before publication. |
| `EdwinCraft.Core/Terrain/ChunkSnapshot.cs` | Immutable logical block snapshot used for serialization/storage. Exactly 4096 cells or explicit all-air representation; no mesh arrays or GPU identifiers. |
| `EdwinCraft.Core/Terrain/Selection/ChunkInterestSet.cs` | Public, narrow API over existing internal selection planning: per-owner desired regions, transactional additions/removals and shared chunk reference counts. |

Keep `ChunkSelectionPlan` internal. The new public interest component wraps it; do not grant the Networking assembly access to all Core internals just to reuse the planner.

### Networking files to create

| File | Responsibility |
|---|---|
| `EdwinCraft.Networking/ClientChunks.cs` | Implements `IChunkSource`. Converts pending loads to subscriptions, receives snapshots/deltas, tracks revisions and requests resync. It is the only remote producer of client chunk data. |
| `EdwinCraft.Networking/ServerChunks.cs` | Reconciles validated player interests, maintains per-peer subscriptions, obtains consistent snapshots, schedules near-first transfers and broadcasts edits. |
| `EdwinCraft.Networking/ChunkCodec.cs` | Bounded chunk encoding/decoding. Begin with all-air, uniform and raw-ushort formats; add palette/compression only after measurements justify it. |
| `EdwinCraft.Networking/ChunkTransfers.cs` | Indexed transfer segmentation and assembly, aggregate memory limits, deadlines, cancellation and send-window accounting. No world/provider calls. |

### Existing files to change

| File | Change |
|---|---|
| `EdwinCraft.Core/Terrain/Chunks/ChunkProvider.cs` | Delegate loading to `IChunkSource`; add bounded owner-thread load pumping and a validated replacement path for resync. Preserve lifetime and stale-upload guards. |
| `EdwinCraft.Core/Terrain/Chunks/ChunkLifetimeStore.cs` | Support current-request replacement/resync without allowing a stale completion to overwrite a new lifetime. Cancellation remains token-specific. |
| `EdwinCraft.Core/Jobs/ChunkLoadOrGenerateJob.cs` | Generate CPU data and report completion to the generated source. Move publication/neighbor notification into the shared provider completion path so remote loads receive the same treatment. |
| `EdwinCraft.Core/Jobs/JobContext.cs` | Supply generation dependencies and completion ownership explicitly as needed; no transport access. |
| `EdwinCraft.Core/Terrain/ChunkData.cs` | Expose a safe immutable block snapshot operation using existing copy-on-write storage. Do not expose a writable backing array. |
| `EdwinCraft.Core/Engine/EngineContext.cs` | Accept an optional source and explicit meshing-enabled option, defaulting to current local behavior. Own source shutdown. |
| `EdwinCraft.Core/Engine/EngineSession.cs` | Pass through source/meshing configuration for tests and headless sessions. `IsHeadless` alone remains insufficient to disable CPU mesh work. |
| `EdwinCraft.Core/Terrain/Selection/ChunkRequestor.cs` | Keep background selection/cancellation behavior, but send through thread-safe provider request admission. Never call transport from its task. |

### Request/completion boundary

`ChunkRequestor` can call the provider from its existing background task. The provider reserves a lifetime token and admits a bounded request. Its owner-thread pump calls the source. Generated workers queue results into the source; the pump publishes them after checking the token. The remote source receives decoded results through `NetworkClient` and publishes through the same pump.

Queue saturation must produce a visible admission failure/retry, never a successful selection commit with silently dropped requests. Extend the requestor's existing rollback/failure semantics to cover this. Cancellation invalidates the provider token immediately, even if cancellation has not yet reached the source or remote server.

Distinguish admission from completion: an admitted request may still fail or time out. The provider reports a terminal result and releases its pending token; the requestor/session schedules a bounded retry for still-desired chunks even if the player has not moved. A canceled or unwanted load never retries. Generation results reserve completion capacity when admitted, so a finishing worker never blocks indefinitely on a full result queue during shutdown. Network decodes reserve equivalent capacity before starting.

The intended source API is `TryRequest(request)`, `Cancel(request)`, `PumpCompletions(maxResults, completionSink)`, and `StopAccepting()`, plus disposal. Requests/results carry the provider token. A result transfers ownership of its CPU data to the provider only when accepted; stale/rejected results release owned buffers. Methods run on the provider's owner thread; the provider's separate thread-safe admission boundary protects existing requestor callers. `PumpCompletions` may report failure/cancellation as well as success.

For generation, the owner thread overlays retained edits immediately before publication. Workers do not read a live mutable edit dictionary. Chunk availability is determined from data/lifetime state, independently of whether a mesh exists. A server with meshing disabled must never build face lists or enqueue uploads.

### Subscription and version model

Keep these identifiers separate:

| Identifier | Scope and purpose |
|---|---|
| World/session ID | Separates different server world lifetimes. |
| Connection generation | Rejects work left over from an earlier connection. |
| Subscription generation | Separates unload/reload or resync requests for one peer/chunk. |
| Provider lifetime token | Protects local asynchronous publication. Never used as the server's content version. |
| Content revision | Server-owned monotonically increasing revision of logical blocks. Survives chunk eviction within the session. |
| Mesh revision | Existing local remesh/stale-upload protection. Never transmitted as content revision. |

The server derives an allowed region from authoritative player position and a clamped view-distance request, with a small configured movement tolerance. Clients request chunks only inside it. Actual admitted subscriptions acquire shared references; disconnect, cancellation and region changes release them. The authority may hold additional short-lived references for spawn/action validation.

Include the full 26-neighbor data halo required by `ChunkNeighbors.HasAll`, without making halo-only chunks render targets. Extend selection representation explicitly to distinguish visible targets from data dependencies. Reference counting includes shared halo chunks; preserve cancellation, resize and wraparound tests. Existing single-player boundary behavior can be migrated separately if changing it would alter benchmark work counts.

The concrete owners of that change are `ChunkInterestSet.cs` for server leases and client dependency sets, `ChunkRequestor.cs` for requesting targets plus dependencies, and `ChunkProvider.cs` for an explicit render-target flag checked before mesh dispatch. Receiving halo data must not accidentally queue a mesh for every halo chunk. `ChunkNeighbors.cs` remains the single source for the required neighbor offsets; expose an internal reusable enumeration there instead of duplicating 26 offsets in the replication code.

For an initial snapshot at revision R, the server atomically registers the subscriber for subsequent deltas and captures snapshot data/R on the authority thread. The client can receive deltas first: buffer within limits, install R, then apply contiguous R+1 onward. Old/duplicate revisions are ignored. A gap or buffer overflow triggers a fresh snapshot with a new subscription generation.

Snapshot replacement invalidates pending meshes and affected neighbors through the provider. Keep the old visible mesh until a valid replacement uploads, following the existing residency rules. Never insert network data directly into `Chunkdata` from a callback.

### Transfer budgets

An uncompressed LOD0 chunk is 8192 block bytes before headers. Segment it into application messages that fit the transport's current send limit; use a conservative initial payload ceiling and verify it against the configured delivery method. Bound transfers per peer, total in-flight bytes, receive assembly bytes and pending deltas.

Application receipts release a bounded send window; transport reliability handles packet retransmission. An assembly timeout requests a new generation of the snapshot. Cancel obsolete unsent segments immediately; already queued reliable packets may still arrive and must be rejected by generation. Separate channels avoid ordered-message blocking, but they do not provide bandwidth isolation: the send scheduler reserves room for control/input before bulk data and stops feeding a saturated reliable queue.

Prioritize near/spawn chunks, rotate fairly between peers, and disconnect or resynchronize clients whose bounded backlog cannot recover. All-air is a valid completed chunk, not a missing load.

**Acceptance:** two-player overlap/unload, all-air chunks, negative coordinates, halo readiness, edits racing snapshots, stale generations, replacement during meshing, queue saturation and late join produce identical logical blocks.

## 7. Step 5 — Authoritative block actions and retained edits

### Files to create

| File | Responsibility |
|---|---|
| `EdwinCraft.Core/Gameplay/BlockActionProcessor.cs` | Validate and execute break/place actions against the authoritative player and loaded world. Own bounded per-player action-result deduplication and action-rate limits. |
| `EdwinCraft.Core/Terrain/WorldEditStore.cs` | Retain final edited cell values and per-chunk content revisions for the session, independent of residency. Overlay changes on regenerated chunks and capture coherent snapshots/revisions. |

### Files to change

| File | Change |
|---|---|
| `EdwinCraft.Core/Terrain/World.cs` | Add an explicit loaded/unavailable query for validation. Keep existing facade behavior for existing callers. Accepted multiplayer changes flow through the authoritative edit processor. |
| `EdwinCraft.Core/PhysicsSystem/Raycaster.cs` | Add a loaded-data-aware raycast that stops with an unavailable result at the first missing cell; preserve the existing public behavior for old callers. |
| `EdwinCraft.Core/PhysicsSystem/RaycastResult.cs` | Represent hit/miss/unavailable distinctly for the authoritative raycast. |
| `EdwinCraft.Core/PhysicsSystem/Physics.cs` | Expose the new raycast through the existing instance/facade boundary. |
| `EdwinCraft.Core/Terrain/Chunks/ChunkBlockAccess.cs` | Expose mutation success/change information and correct all affected boundary mesh invalidations, including AO edge/corner dependencies where required. |
| `EdwinCraft.Core/Terrain/Chunks/ChunkProvider.cs` | Provide the mutation/snapshot operations required to keep world data, revision and publication consistent with unload. |
| `EdwinCraft.Core/Gameplay/AuthoritativeSession.cs` | Process actions after the appropriate admitted player input, then expose accepted changes/results. |
| `EdwinCraft.Networking/NetworkServer.cs` | Route action results to the requester and accepted changes to `ServerChunks`. |
| `EdwinCraft.Networking/NetworkClient.cs` | Route requests and authoritative outcomes; initial implementation does not predict block changes. |

Action processing order:

1. Resolve the player from the connection, verify action ID/window/rate, and reject malformed coordinates/IDs.
2. Resolve the action's referenced input/view sequence within a bounded wait. Channel ordering cannot guarantee that movement arrives before an action. Reject stale or unavailable references rather than waiting forever.
3. Raycast from the authoritative eye pose with the existing five-block reach. Require loaded data along the ray; unavailable data is not air.
4. Validate break target or placement cell and apply the actual change on the authority thread.
5. Update the retained edit value and content revision as one logical operation. No-op/rejected actions do not advance the revision.
6. Emit the result and revisioned delta; normal provider remeshing handles presentation.

The edit store retains explicit air entries for removed generated blocks. Returning a cell to its generated value can later compact storage, but correctness must not depend on that optimization. Retain chunk revisions even when no clients currently subscribe.

Give the edit store an explicit memory/entry budget. If that budget is reached, reject new edits with a clear result until persistence/compaction is implemented; never silently discard accepted changes. Session termination deliberately discards this in-memory store in the initial release. Disk saves are a later persistence feature.

**Acceptance:** duplicate/replayed commands, simultaneous edits, reach/rate failures, unavailable ray paths, boundary AO updates and edit/unload/regenerate all preserve a single authoritative result.

## 8. Step 6 — Host/join UI, server executable and lifecycle

### Files to create

| File | Responsibility |
|---|---|
| `EdwinCraft/Sessions/GameSessionOptions.cs` | Local/host/join mode, endpoint and validated startup options. No runtime resources. |
| `EdwinCraft/Sessions/GameSessionFactory.cs` | App composition root: creates the appropriate source, engine, session and optional hosted server. Handles partial-startup cleanup. |
| `EdwinCraft/Sessions/NetworkGameSession.cs` | App adapter for `NetworkClient`, client engine and optional `ServerRuntime`. Implements `IGameSession` and staged shutdown. |
| `EdwinCraft/Graphics/UI/MultiplayerPanel.cs` | Host/join fields, connection/synchronization status, cancel/retry and readable failure messages, using Egui. No socket calls. |
| `EdwinCraft.Networking/ServerRuntime.cs` | Starts a background server owner thread, drives fixed ticks and exposes start/status/request-stop/try-join. Uses explicit engine instances. |
| `EdwinCraft.Server/EdwinCraft.Server.csproj` | `net10.0` executable referencing Core and Networking only. |
| `EdwinCraft.Server/Program.cs` | Parse CLI options, start runtime, report status and request graceful stop on cancellation. No gameplay rules. |
| `EdwinCraft.Server/ServerOptions.cs` | CLI/config parsing for endpoint, world settings, seed/content and capacity. Converts to session/network options. |

### Existing files to change

| File | Change |
|---|---|
| `EdwinCraft/States/Menu.cs` | Single-player/Host/Join choices, then deferred transition to configured `Game`. |
| `EdwinCraft/States/Game.cs` | Drive session status/update, show connecting/synchronizing UI, activate gameplay input when ready, render remote players, request menu transition after disconnect. |
| `EdwinCraft/States/GameResources.cs` | Extend ordered retryable cleanup to stop session producers before releasing client engine/render resources. |
| `EdwinCraft/Graphics/UI/UIManager.cs` | Show compact network metrics/status and leave-session action. |
| `EdwinCraft/EdwinCraft.csproj` | Reference Networking; copy new player shaders. |
| `EdwinCraft.sln` | Add Networking and Server projects. |
| `EdwinCraft.Tests/EdwinCraft.Tests.csproj` | Reference Networking and Server for protocol/runtime/CLI checks. |
| `AGENTS.md` | Add new root namespaces, authority/transport boundaries and thread ownership rules. |
| `Documentation.md` | Document launch commands, ownership, runtime modes and protocol overview. |

Do not add another engine state just for connecting unless its resource lifetime differs materially. `Game` can render connection status while its session moves through the connection state machine. All actual application state swaps still use `StateManager.StateChange`.

### Headless assets

The Core project already copies block definitions and its native FastNoise binaries. Verify their transitive copy into Server output on both supported platforms. The active encoded generation graph currently comes from `GameSettings.Worldtype`, consumed by Core's `NoiseCalculator`. Pass seed/graph settings explicitly from `ServerOptions` and avoid an unnecessary asset move. Do not make the server reference the windowed app to obtain content. Texture images, UI images and shaders remain app assets. Add a publish/run test from a clean output directory so no working-directory fallback hides missing assets.

### Thread model

| Thread | Work |
|---|---|
| Client main/update thread | Poll/decode network events within budget, advance session, pump chunk publication, update cameras/UI |
| Client main/render thread (same GL owner) | Mesh upload, draw, retirement, remote-player GL resources |
| Server owner thread | Poll network events, pump generation completions, simulate ticks, validate/apply edits, update interests and schedule sends |
| Existing scheduler workers | Terrain generation and client CPU meshing; bounded chunk codec jobs if profiling requires them |
| Existing requestor task | Compute client selection changes and submit/cancel provider requests |
| LiteNetLib internal threads | Transport I/O only; unsynchronized gameplay callbacks disabled |

Generation keeps `Streaming` priority and meshing keeps `Interactive`; do not reinterpret `NextFrame` as a network deadline. Any added serialization jobs use explicit priority and their own bounded admission. Server worker counts and per-engine resource budgets are explicit so hosted server plus client do not each consume the full machine's capacity.

Client update ordering is: poll transport and dispatch bounded messages; publish ready chunk results; sample/build commands and reconcile player state; advance local prediction; update cameras and selection notifications; request bounded CPU meshes; schedule sends. Server ordering is: poll/validate messages; publish generation completions with retained edits; advance fixed simulation ticks and eligible actions; reconcile interests; capture snapshots/deltas; send within budgets. Rendering stays in the existing Render pass.

### Shutdown order

1. Stop input admission, selection changes and new subscriptions; mark the session stopping.
2. Request disconnect, stop accepting network events as gameplay, invalidate connection/subscription generations and cancel transfers.
3. Stop the requestor and chunk-source admission; let scheduler work terminate while keeping providers and completion buffers alive.
4. On the server owner thread, stop transport and drain/discard owned buffers; stop its scheduler, dispose its headless engine, then exit the thread. The UI only requests stop and polls completion; it does not block joining this thread.
5. On the client, stop transport, finish worker shutdown, discard remaining source completions, dispose the client engine, then release renderer/textures while GL remains current.
6. Finish `TryExit` only after all resource owners report completion. Retrying shutdown must be harmless.

The client engine owns `ClientChunks`, but the client transport must be stopped before that source is disposed. Startup failures follow the same ownership order for whichever objects were actually created. Tests must cover bind failure, handshake failure, cancellation during generation and host shutdown with connected clients.

**Acceptance:** local play, hosting, remote joining, dedicated startup and repeated leave/rejoin all work; dedicated output starts without a display or app assembly dependency.

## 9. Step 7 — Verification and performance files

Keep tests in the existing test project and follow its flat file layout. Add files only as the corresponding behavior lands.

| New test file under `EdwinCraft.Tests/` | Coverage |
|---|---|
| `PlayerSimulationTests.cs` | Movement parity, finite inputs, tick rules and authority-owned settings |
| `AuthoritativeSessionTests.cs` | Player lifecycle, input admission/order, missed ticks and isolation |
| `NetworkProtocolTests.cs` | Golden wire fixtures, round trips, truncation, bounds, invalid enums and compatibility |
| `NetworkHandshakeTests.cs` | State transitions, mismatch rejection, deadlines and reconnect generations |
| `SimulatedNetworkTransport.cs` | Test-only transport pair with controllable clock, loss, delay, duplication, reordering and queue limits |
| `PlayerReplicationTests.cs` | Prediction replay, acknowledgments, interpolation, input gaps and sequence wraparound |
| `ChunkSourceTests.cs` | Generated/remote publication, data-only server mode, cancellation and full queues |
| `ChunkInterestTests.cs` | Shared references, halo data, rollback, disconnect and bounded view changes |
| `ChunkReplicationTests.cs` | Snapshot/delta races, revisions, resync, old subscriptions, partial assemblies and transfer budgets |
| `WorldEditStoreTests.cs` | Explicit air, eviction/regeneration, revision retention and store-capacity rejection |
| `BlockActionTests.cs` | Authoritative reach, identity, unavailable terrain, rates, deduplication and action/input ordering |
| `NetworkLifecycleTests.cs` | Shutdown/startup failure paths, repeated sessions and resource ownership |
| `UdpLoopbackTests.cs` | Real LiteNetLib connection with ephemeral ports and bounded waits; no assumption that simulated transport proves UDP behavior |
| `ServerStartupTests.cs` | CLI validation and published headless output/content checks |

Extend existing `PlayerMovementTests`, requestor movement/cancellation/resize/failure/wraparound tests, `SessionIsolationTests`, `SessionLifecycleTests`, `ChunkProviderTests`, `StaleUploadTests` and mesh-upload ownership tests. Preserve the existing test intent as signatures change.

Add performance instrumentation/workloads after the protocol is stable:

| File | Responsibility |
|---|---|
| `EdwinCraft.Benchmarks/Workloads/NetworkWorkload.cs` | Frozen player/chunk/action fixtures and correctness fingerprints |
| `EdwinCraft.Benchmarks/Harness/NetworkBenchmarks.cs` | Packet/chunk codec CPU and allocation workloads, integrated into existing discovery/contracts |
| `EdwinCraft.Benchmarks/EdwinCraft.Benchmarks.csproj` | Reference Networking when those workloads are introduced |
| `EdwinCraft.Benchmarks/Workloads/ScenarioContracts.cs` | Register network fixture inputs, units, versions and correctness fingerprints in the existing benchmark contract system |
| `docs/benchmarking.md` | Network-specific measurement procedure and limits alongside existing gates |
| `docs/benchmark-history.md` | Actual measured revisions, results and limitations only; no unmeasured improvement claims |

Verify full Release tests on Windows/Linux, headless dedicated startup, real two-client GL behavior, and adverse-network convergence. Collect server tick p50/p95/p99, client frame/update behavior, bytes/second, queued bytes, time until playable spawn, and memory at the configured player/view limits. Preserve raw runs under ignored `artifacts/`. All frame testing stays at 500 FPS or below. Smoke and capped frame measurements do not establish an FPS improvement.

The test transport checks application recovery. Real UDP tests separately exercise LiteNetLib reliability, fragmentation limits and reader/buffer ownership. Do not assume the package's latency/loss simulation is available in the Release binary used by the game.

## 10. Implementation order and review boundaries

The seven user-facing steps describe capabilities; the dependency order below avoids large intertwined changes.

| Change | Scope | Exit condition |
|---|---|---|
| A | Core player state/simulation and app input/camera separation | Existing local movement behavior verified |
| B | Session contract, local adapter, block-action processor and edit-store foundation | Local gameplay uses authority rules; edits survive residency eviction |
| C | Source abstraction, shared publication, explicit meshing-disabled mode | Local terrain parity and headless generation without meshes |
| D | Networking project, transport, codec and handshake | Real loopback handshake and failure-path tests |
| E | Server runtime/executable foundation and fixed-tick player replication | Headless server and two protocol clients converge on player state |
| F | Interest sets, chunk transfers, snapshot/delta revisions and edit replication | Two clients agree on chunks and edits under disorder/loss |
| G | Host/join UI, network session adapter, remote-player rendering, complete cleanup | First playable two-client milestone |
| H | Platform/soak checks, metrics, benchmarks and documentation | Acceptance matrix completed with limitations recorded |

Land foundational behavior with its tests before layering the next capability. Each change should build and keep local play usable. Work around the current uncommitted renderer/mesh changes; this plan does not authorize resetting or replacing them.

The initial scope excludes account authentication, matchmaking, relay infrastructure, automatic NAT traversal, disk persistence, lag-compensated combat, and multiplayer LOD. Direct-IP availability depends on the network setup. A connection key/content hash is a compatibility check, not an authentication or encryption design; public-service deployment requires that separate design before release.

## 11. Sources and implementation references

- Existing runtime and boundary rules: [Documentation.md](../Documentation.md), [AGENTS.md](../AGENTS.md), [benchmarking.md](benchmarking.md).
- LiteNetLib stable version inspected for the plan: [2.1.5 release](https://github.com/RevenantX/LiteNetLib/releases/tag/2.1.5).
- [Upstream client/server examples](https://github.com/RevenantX/LiteNetLib#usage-samples).
- [Delivery method semantics](https://revenantx.github.io/LiteNetLib/api/LiteNetLib.DeliveryMethod.html).
- [2.1.5 manager source](https://github.com/RevenantX/LiteNetLib/blob/2.1.5/LiteNetLib/LiteNetManager.cs): polling/unsynchronized events, transport limits and conditional simulation support. Confirm exact API calls against the pinned package during implementation.
