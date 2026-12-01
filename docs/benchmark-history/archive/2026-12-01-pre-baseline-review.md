# Benchmark history

## Unified pipeline era

| Baseline field | Value |
| --- | --- |
| Baseline SHA / date / tag | `f6296d11ced250266f7700a1c4e933213d9aca44` / 2026-12-01 / — |
| Reference machine | AMD Ryzen 9 7900X + NVIDIA GeForce RTX 5070 Ti |
| GPU driver / OS | NVIDIA 610.62 / Windows 11 (10.0.26200.9457/25H2/2025Update/HudsonValley2) |
| SDK | 10.0.103 |
| Reference distances | 36 horizontal / 10 vertical, checkerboard fly-sweep, 800 × 600 |
| Harness epoch commit / tree | `f6296d11ced250266f7700a1c4e933213d9aca44` / `5C6C3450C901C6692EF89FA049D5CB67A198A7003AA8BCEAEA4303087AA8C707` |
| Previous era | [Preserved history](benchmark-history/archive/2026-11-26-pre-unified.md) |
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/benchmark-run.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1/rd-36/run-01/summary.json -->

## Cumulative baseline against current

Baseline recorded `f6296d11ced250266f7700a1c4e933213d9aca44`. No candidate yet.

| Tier / scenario or distance | Baseline SHA | Current SHA | Baseline | Current | Change | Verdict / epoch |
| --- | --- | --- | --- | --- | --- | --- |
| A / all scenarios | pending | pending | — | — | — | Pending candidate |
| B / spawn, surface, deep | pending | pending | — | — | — | Pending candidate |
| C / reference workload | pending | pending | — | — | — | Pending candidate |

Re-measure main against the baseline at milestones; percentages from separate
optimization entries must never be added. Review a reset after 10 accepted entries
or 20% cumulative change in a normal scenario. A new workload starts at its own
harness epoch and is marked “since <SHA>”.

## Baseline measurements — 2026-12-01

| Field | Value |
| --- | --- |
| Measured SHA | `f6296d11ced250266f7700a1c4e933213d9aca44` |
| Date | 2026-12-01 |
| Machine | AMD Ryzen 9 7900X + NVIDIA GeForce RTX 5070 Ti |
| Driver / OS | NVIDIA 610.62 / Windows 11 (10.0.26200.9457/25H2/2025Update/HudsonValley2) |
| SDK / runtime | 10.0.103 / .NET 10.0.3 |
| Harness epoch commit | `f6296d11ced250266f7700a1c4e933213d9aca44` |
| Harness tree | `5C6C3450C901C6692EF89FA049D5CB67A198A7003AA8BCEAEA4303087AA8C707` |
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/benchmark-run.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1/rd-36/run-01/summary.json -->

### Tier A — CPU

Tier A is partially valid, with 57 of 59 scenarios recorded from tier-a and the flagged scenarios pending.

| Scenario | Mean (ns per operation) | p95 (ns per operation) | Status |
| --- | --- | --- | --- |
| block-access/missing | 965.0667063395182 | 968.8456344604492 | Valid |
| block-access/mixed | 1500.4535088172327 | 1504.0620040893555 | Valid |
| block-access/negative | 1598.4586334228516 | 1601.941318511963 | Valid |
| block-access/positive | 1442.376543680827 | 1445.9317016601562 | Valid |
| frustum/distance-20 | 115371.28718449519 | 115720.146484375 | Valid |
| frustum/distance-32 | 544415.6315104166 | 552663.61328125 | Valid |
| mesh-lod1/allocated-air | 1819.165267944336 | 1823.9346313476562 | Valid |
| mesh-lod1/checkerboard | 40021.49517352764 | 40067.864990234375 | Valid |
| mesh-lod1/exposed-solid | 19601.26694899339 | 19667.294311523438 | Valid |
| mesh-lod1/floor | 11270.067545572916 | 11284.903106689453 | Valid |
| mesh-lod1/frozen-terrain | 16700.57856241862 | 16722.477569580078 | Valid |
| mesh-lod1/null-air | 29.755202787263052 | 29.80703592300415 | Valid |
| mesh-lod1/occluded-solid | 16743.674723307293 | 16774.74639892578 | Valid |
| mesh-lod2/allocated-air | 1748.2242329915364 | 1752.3067092895508 | Valid |
| mesh-lod2/checkerboard | 39977.737896259016 | 40314.86999511719 | Valid |
| mesh-lod2/exposed-solid | 19470.074666341145 | 19507.374572753906 | Valid |
| mesh-lod2/floor | 11347.5339617048 | 11371.6748046875 | Valid |
| mesh-lod2/frozen-terrain | 16694.07784598214 | 16718.701782226562 | Valid |
| mesh-lod2/null-air | 29.16999672140394 | 29.51063483953476 | Valid |
| mesh-lod2/occluded-solid | 16716.584065755207 | 16770.41229248047 | Valid |
| mesh/allocated-air | 1436.2331517537434 | 1443.957176208496 | Valid |
| mesh/checkerboard | 212099.40842848556 | 212680.1123046875 | Valid |
| mesh/exposed-solid | 62492.212727864586 | 63039.517822265625 | Valid |
| mesh/floor | 36988.563537597656 | 37055.7080078125 | Valid |
| mesh/frozen-terrain | 16890.264485677082 | 16938.397216796875 | Valid |
| mesh/null-air | 30.584436229297093 | 30.646244287490845 | Valid |
| mesh/occluded-solid | 12593.841435359074 | 12608.440551757812 | Valid |
| noise/grid-s1 | 46074.95300292969 | 46234.78088378906 | Valid |
| noise/grid-s42 | 46395.32084147135 | 46575.26794433594 | Valid |
| physics-raycast/axis-hit | 146.32689586052527 | 146.7643117904663 | Valid |
| physics-raycast/diagonal-miss | 456.02116925375805 | 457.9453706741333 | Valid |
| provider-load/three-readers-one-writer | 119276.65257309422 | 126853.93676757812 | Valid |
| requestor-coalescing/diagonal-burst | pending | pending | Indeterminate noise |
| requestor-cold/origin | pending | pending | Indeterminate noise |
| scheduler/four-workers | 53551.577962239586 | 54165.68908691406 | Valid |
| scheduler/one-worker | 29376.788799579328 | 29732.37548828125 | Valid |
| selection-cold/negative | 169.973775545756 | 170.37047147750854 | Valid |
| selection-cold/typical | 506441.9075520833 | 518607.51953125 | Valid |
| selection-cold/vertical | 127.15445359547932 | 127.67876148223877 | Valid |
| selection-cold/zero | 48.58656505743662 | 48.715189695358276 | Valid |
| selection-full/negative | 77.55710986944345 | 77.85045385360718 | Valid |
| selection-full/typical | 427374.0104166667 | 434725.4931640625 | Valid |
| selection-full/vertical | 67.01788783073425 | 67.42106676101685 | Valid |
| selection-full/zero | 12.442041536172232 | 12.480422109365463 | Valid |
| selection-movement/burst | 782528.6733774039 | 785868.8671875 | Valid |
| selection-movement/diagonal | 87490.93729654948 | 87637.29736328125 | Valid |
| selection-movement/resize | 344184.06325120194 | 345597.28515625 | Valid |
| selection-movement/same | 28.696200251579285 | 28.749398291110992 | Valid |
| selection-movement/teleport | 1418678.4765625 | 1422251.640625 | Valid |
| selection-movement/vertical | 64963.54736328125 | 65270.94482421875 | Valid |
| selection-movement/walk-x | 57526.96309407552 | 58229.30969238281 | Valid |
| terrain/air-s1 | 46965.880533854164 | 47088.021240234375 | Valid |
| terrain/air-s42 | 46917.730712890625 | 47029.517822265625 | Valid |
| terrain/outside-s1 | 5.416348775227864 | 5.4825372993946075 | Valid |
| terrain/outside-s42 | 5.043619324763616 | 5.124635919928551 | Valid |
| terrain/solid-s1 | 52992.16735839844 | 53363.51379394531 | Valid |
| terrain/solid-s42 | 53006.324986049105 | 53095.794982910156 | Valid |
| terrain/surface-s1 | 52637.5107828776 | 52770.59814453125 | Valid |
| terrain/surface-s42 | 52841.4786202567 | 52937.86102294922 | Valid |
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/benchmark-run.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.BlockAccessBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.FrustumBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.Lod1MeshingBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.Lod2MeshingBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.MeshingBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.NoiseBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.ProviderLoadBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.RaycastBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.SchedulerBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.SelectionBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.SelectionColdBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.SelectionDeltaBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.TerrainBenchmarks-report-full.json -->

### Tier B — Retained chunk storage

Tier B is valid for spawn, surface and deep in Census mode.

| Region | Chunks | Allocated arrays | Air chunks | Uniform chunks | Block payload (bytes) | Logical fingerprint |
| --- | --- | --- | --- | --- | --- | --- |
| spawn | 7153 | 0 | 7153 | 7153 | 0 | `8309E4FE03DE48082D29EF81485C838E94252A931F2CC6A3A97ECF6FBB28557C` |
| surface | 7153 | 6578 | 575 | 5895 | 53886976 | `166DF741077B872DA554177C1C475E17087A4578A93400441DFC91C35199A79B` |
| deep | 7153 | 7038 | 115 | 6774 | 57655296 | `EC3F85711899FC9CB53C3F15B2F17C260A340021A802769D9D762C06B6800D7C` |
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-b/chunk-memory.json -->

### Tier C — Real-game frames

Tier C is valid at 36 horizontal and 10 vertical.

The ladder used checkerboard fly-sweep, an 800 × 600 window, MSAA 2, VSync off and a 500 FPS cap. The 42/10 Smoke rung had too few updates to qualify.

#### Smoke ladder

| Horizontal / vertical | Attempt | Recording | Cap-limited | Peak resident bytes | Watchdog bytes | Exit |
| --- | --- | --- | --- | --- | --- | --- |
| 24 / 10 | tier-c-smoke-24 | Valid recording | Yes | 1664536576 | 16721278976 | 0 |
| 30 / 10 | tier-c-smoke-30 | Valid recording | Yes | 2451124224 | 16721278976 | 0 |
| 36 / 10 | tier-c-smoke-36 | Valid recording | No | 3398586368 | 16721278976 | 0 |
| 42 / 10 | tier-c-smoke-42 | Invalid | No | 4540309504 | 16721278976 | 0 |
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-smoke-24/rd-24/repeats.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-smoke-30/rd-30/repeats.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-smoke-36/rd-36/repeats.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-smoke-42/rd-42/repeats.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-invocations.json -->

#### Measure at 36/10

Average FPS is the exact quotient of the recorded frame count and measurement seconds.

| Repeat | Frame p50 (ms) | Frame p95 (ms) | Frame p99 (ms) | GPU p50 (ms) | GPU p95 (ms) | GPU p99 (ms) | Average FPS (frames ÷ seconds) | Peak resident bytes |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 2.922399999995662 | 5.291879999999516 | 6.713562000000898 | 0.974 | 1.2505087999999989 | 5.691360639999999 | 9422 ÷ 30.0011116 | 3695771648 |
| 2 | 2.788799999997593 | 5.159400000000147 | 6.638899999999381 | 0.972864 | 1.243296 | 5.971840000000002 | 9741 ÷ 30.004081000000003 | 3634561024 |
| 3 | 2.8338000000007746 | 5.176419999999029 | 6.554314999998415 | 0.973184 | 1.2433632000000001 | 5.835276479999999 | 9794 ÷ 30.0018907 | 3690242048 |
| 4 | 2.897399999994832 | 5.29725999999986 | 6.652654000000526 | 0.975712 | 1.2733248000000004 | 5.80189568 | 9439 ÷ 30.0010348 | 3696271360 |
| 5 | 2.809100000000342 | 5.204010000000281 | 6.685982000000488 | 0.9712 | 1.2446335999999991 | 5.791170560000002 | 9767 ÷ 30.002545299999998 | 3630952448 |
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1/rd-36/run-01/summary.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1/rd-36/run-02/summary.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1/rd-36/run-03/summary.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1/rd-36/run-04/summary.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1/rd-36/run-05/summary.json -->

## Packed face vertex pulling — 2026-12-01

Branch: `perf/vertex-pulling`. Baseline engine was
`e8a33676a9ea48ebf264b62c46c37ea8692c45cb`; geometry was frozen first in
`3f74384ca9134c4618b71aae6525d3cf6b72eba3` without changing the engine. All baseline
measurements use that clean snapshot commit. Retained implementation measurements
use clean `ff48ba49f9515adf342fa8af2bc1c96d82e29087`.

Change: replace four 16-byte vertices and six uint indices per face with two
uint words (8 bytes). CPU meshers retain neighbor/AO logic and emit packed faces;
the main-thread renderer uploads one SSBO and pulls six triangle vertices per face.
The shader derives the original corners, UVs and AO-selected diagonal. The
fragment shader and sky/fog behavior were not changed.

Decision: retain the implementation on the requested branch for review, but do
**not** mark performance acceptance complete. No measured frame-pacing percentile
regressed beyond the practical budget, and frame tails were lower, but GPU median
elapsed time increased 18.55%. Both formal comparison gates returned indeterminate
(exit 3). The harness hash changed because the mesh correctness adapter and
Renderer draw-count path changed; Tier C additionally remains cap-limited with an
unset reference fingerprint. Baseline frame-p95 repeat spread was about 13%, above
the 5% gate limit. Do not treat these results as a qualified FPS or GPU speedup.

### Correctness and visual checks

- Baseline Release suite: 663/663; candidate/final C# suite: 666/666. Golden binary
  fixtures are unchanged. Seeds 1/42, a fixed negative chunk coordinate, all three
  LODs, populated neighbors, full texture-layer range and all 256 AO combinations
  are covered. Fixture provenance and hashes are in `EdwinCraft.Tests/Golden/README.md`.
- Rider build succeeded. Full Release builds had zero errors and the same 26
  existing warnings on baseline and candidate; no new suppressions were introduced.
  Comparator controls passed 4/4.
- Scripted camera replay: eight fixed views (above and below) for each LOD,
  800x600, actual terrain textures/shaders, CCW culling enabled. All 24 framebuffer
  captures match byte-for-byte, including after SSBO growth, shrink and same-size
  `BufferSubData` reuse. This is a deterministic mesh-scene camera replay, separate
  from the full-game fly-sweep timing runs.
- Raw screenshots, RGBA captures, replay source and comparison are retained under
  `artifacts/vertex-visual/`; the retained shader's captures are `candidate/` and
  `candidate-reuse/`, compared with `base/`.

### Headless meshing measurements

All 21 LOD0/1/2 Measure cases completed; all input and decoded geometry output
fingerprints match. No per-case timing regression was detected. Managed allocation
was 416 -> 400 bytes/build in all cases; pooled backing storage is not allocated
on every operation. Decoding to canonical vertices/indices occurs only during
correctness setup, outside measured meshing. The timed operation still builds,
summarizes and returns the mesh buffers.

| Workload | Baseline mean (us) | Candidate mean (us) | Observed change |
|---|---:|---:|---:|
| LOD0 checkerboard | 387.373 | 211.010 | -45.53% |
| LOD0 frozen terrain | 17.089 | 16.154 | -5.47% |
| LOD1 checkerboard | 1286.793 | 40.356 | -96.86% |
| LOD1 frozen terrain | 30.704 | 16.763 | -45.40% |
| LOD2 checkerboard | 1289.692 | 40.117 | -96.89% |
| LOD2 frozen terrain | 30.939 | 16.806 | -45.68% |

Air/fully occluded cases were within the practical budget or below the timing
resolution floor. Formal aggregate verdict remains indeterminate because of the
harness change. Raw runs: `artifacts/vertex-pulling-cpu-base/` and
`artifacts/vertex-pulling-cpu-candidate/`; comparison:
`artifacts/vertex-pulling-cpu-comparison.md` (and JSON).

### Full-game timing and memory

Same RTX 5070 Ti / NVIDIA 610.62, .NET 10.0.3 / SDK 10.0.103. Checkerboard
fly-sweep, render distance 24 horizontal / 10 vertical, 800x600, MSAA 2, VSync off,
500 FPS cap, 30 measured seconds, five baseline and three candidate repeats.
Every repeat was valid, with complete GPU query samples and no degradation flags.
Percentiles below are medians across repeats; average FPS is total measured frames
divided by total measured seconds across repeats.

| Metric | Baseline | Candidate |
|---|---:|---:|
| Mesh payload bytes/face | 88 | 8 |
| Exact GPU buffer capacity, 4674-face replay mesh | 411312 B | 37392 B |
| Frame p50 | 1.999 ms | 2.000 ms |
| Frame p95 | 5.690 ms | 2.272 ms |
| Frame p99 | 8.290 ms | 3.885 ms |
| Average FPS (capped workload) | 427.79 | 487.79 |
| GPU elapsed p50 | 0.650880 ms | 0.771616 ms |
| GPU elapsed p95 | 5.031558 ms | 1.025930 ms |
| GPU elapsed p99 | 7.858406 ms | 2.731451 ms |
| Median peak process working set | 14321475584 B | 1761513472 B |

Exact face-buffer VRAM falls 90.91%; this excludes driver/VAO overhead and idle
pool retention. Whole-device NVIDIA telemetry reached 12837 MiB during baseline
runs. The first candidate telemetry file did not flush before monitor termination;
a separate ten-second capped memory Smoke sampled about 2893 MiB, and the later
shader trial sampled 2895 MiB. These whole-device samples include other applications
and differ in duration/sampling, so they are not an exact paired VRAM census or
performance evidence. The exact replay allocation above is the controlled VRAM
comparison. The baseline process already approached the 16.72 GB memory watchdog,
so the workload was not enlarged beyond distance 24 to chase an uncapped median.

Raw game runs: `artifacts/vertex-pulling-frame-base/` and
`artifacts/vertex-pulling-frame-candidate/`; comparison:
`artifacts/vertex-pulling-frame-comparison.md` (and JSON). GPU elapsed is the
clear-plus-renderer scope, not shader-only time or an FPS verdict.

### Shader lookup trial

Clean `dc35cc5d8dbb9ba5fa0d345a31e6e0206ebe88bd` replaced the readable corner
arrays with bit tables, keeping every captured pixel identical. Three further
matching game repeats measured median GPU p50 0.767296 ms, only 0.56% below the
retained candidate and still above baseline. The trial did not establish a useful
improvement and was reverted to the measured `ff48ba4` shader. CPU meshing code
was unchanged throughout this trial. Its raw runs are in
`artifacts/vertex-pulling-frame-final/` and `artifacts/vertex-visual/candidate-compact/`;
`artifacts/vertex-pulling-compact-comparison.md` remains indeterminate. The final
production code matches `ff48ba4`; subsequent differences are fixture provenance
and this evidence record.

## Queued upload revision checks — 2026-11-30

Clean measured revision: `6094fbff9eb1988343291ada8da9e53b0e0b8c9f`.
Retain the correctness fix: meshers capture the source mesh revision; early
upload validation and final acceptance reject revisions invalidated by edits or
neighbor remesh requests, including when missing neighbors prevent rebuilding.
Full Release tests passed 662/662, including a fresh checkout build. The fresh
build placed FastNoise in app/benchmark/test outputs and NodeEditorIpc in
app/test outputs through existing project-reference propagation; CI now checks
these consumer paths explicitly on Windows and Linux.
All 59 CPU Smoke cases completed after removing the temporary nested checkout
that initially caused BenchmarkDotNet's duplicate-project discovery error.
Real-game checkerboard Smoke (10 horizontal / 10 vertical, five seconds, one
repeat, 500 FPS cap) was valid without degradation: 2,402 GPU samples for 2,402
frames. No performance gain is claimed; Tier C performance gate remains pending.
Raw evidence stays under ignored `artifacts/`.

## PR lifetime and platform follow-up — 2026-11-30

Clean measured revision: `37c4223f6bdae6fb27d481355ac9d45580ff06da`.
Block lookup/edit/remesh invalidation now share the unload lifetime gate, and
native DWM calls explicitly require Windows. Retain both correctness fixes.
Full Release tests: 658 passed; all 59 CPU Smoke cases completed. Real-game
checkerboard Smoke at 10 horizontal / 10 vertical, five seconds, one repeat,
500 FPS cap was valid without degradation: 2,408 GPU samples for 2,408 frames.
No timing improvement is claimed; Tier C performance gate remains pending.
This does not add persistence of edits across subsequent chunk unload/reload.
Raw evidence remains under ignored `artifacts/`.

## PR review correctness fixes — 2026-11-30

Clean candidate: `aa658c559ae3ae2fd2171d3fdef5637023e9c469`.
Pre-fix comparison revision: `1c12cddf8d887937f370d04fdf5ef8798ebe8519`.
Changes: all LOD meshers now borrow immutable center/neighbor block snapshots;
edits use copy-on-write under a per-chunk lock. State exit reports completion,
and window shutdown polls pending work before disposing input, GL or the native
window. State/input callbacks are suspended during exit retries.
Decision: retain both correctness fixes. No timing improvement is claimed.

| Validation | Result |
|---|---|
| Full Release tests | Candidate 656/656; pre-fix 643/643; zero failures/skips |
| Regression coverage | Held LOD 0/1/2 builds with center/neighbor edits, concurrent writers, exit retries, pending transitions, input suspension and native-window disposal order |
| CI-scoped formatting / comparator controls | Passed / 4 of 4 |
| Tier A CPU Smoke | All 59 cases completed on clean candidate |
| Tier B exact payload / logical content | Unchanged in spawn, surface and deep; 7,153 chunks per region |
| Tier B approximate retained heap change | +228,224 / +228,296 / +228,320 bytes (spawn / surface / deep), approximately 32 bytes per chunk |
| Tier B comparison gate | Indeterminate (exit 3): shutdown wiring changed the harness epoch; all individual payload rows match |
| Tier C real-game Smoke | Valid, no degradation; checkerboard 10 horizontal / 10 vertical, 5 seconds, one repeat, 500 FPS cap; process exited successfully |
| GPU samples / frames | 2,402 / 2,402; zero dropped/pending samples |
| GPU elapsed p50 / p95 / p99 | 0.254 / 0.301 / 5.305 ms |
| Frame p50 / cap | 2.000 ms / cap-limited |
| Peak process memory / watchdog | 2.59 / 15.57 GiB |

The census excludes transient old block snapshots retained by in-flight builds;
the first edit after a snapshot may allocate one additional 8 KiB payload. This
is a correctness cost, not a memory optimization. The GPU run used RTX 5070 Ti,
OpenGL 4.6.0 / NVIDIA 610.62, Windows 10.0.26200 and SDK 10.0.103. Smoke timings
cannot establish performance, and no Tier A Measure comparison was made across
these incompatible harness epochs. Tier C performance gate pending: fresh
matching-harness Measure evidence and the reference/profile baseline are still
required after merge. Raw logs and evidence remain under ignored `artifacts/`.

## Merge-readiness cleanup — 2026-11-29

Clean measured code revision: `2f910eaa5f659ff2c72d868688a9227958166474`.
Main is merged into `codex/test-and-refactor`. Native libraries now come from the
supplied Windows/Linux directories; the unified CLI, resource ownership and explicit
OpenGL 4.6 request are included in this harness epoch. Baseline establishment remains
post-merge; no timing improvement is claimed.

| Validation | Result |
|---|---|
| Standard Release solution test command | 643 passed, zero failures/skips; clean source, normal named-pipe access |
| CI-scoped formatting verification | Passed |
| Comparator controls | 4/4 passed |
| CPU Smoke | All 59 cases completed; clean evidence header |
| GPU Smoke | Checkerboard 10 horizontal / 10 vertical, five seconds, one repeat, 500 FPS cap; valid, no degradation |
| GPU context | NVIDIA RTX 5070 Ti, OpenGL 4.6.0, driver 610.62 |
| GPU samples / frames | 2,402 / 2,402, no dropped/pending queries |
| Frame p50 | 1.999 ms; cap-limited |
| GPU elapsed p50 / p95 / p99 | 0.250 / 0.512 / 5.386 ms |
| Peak process memory / watchdog | 2.71 / 15.57 GiB |
| Managed line coverage: Core / app / benchmarks | 85.25% / 31.73% / 78.09% |

Windows line coverage was collected with the MTP coverage extension on the same
code revision. Coverage includes managed code only; headless coverage cannot validate
rendering or native library internals. Linux validation is assigned to the new CI job;
the local machine validates Windows. Reference/profile and Measure baselines remain
pending. The older dirty-tree GPU instrumentation entry below is preserved as history,
not used as clean validation. Raw logs and coverage remain under ignored `artifacts/`.

## Asynchronous GPU elapsed measurements — 2026-11-29

Functional validation of uncommitted instrumentation on top of
`ae231537c0718a292fd9603fa93593917e4c3f62`; the evidence explicitly records
`engineClean=false`. That SHA identifies the parent, not a clean measured candidate.
Frame schema v5 adds per-frame GPU elapsed samples and GPU p50/p95/p99 summaries.
The harness epoch changes; no old result is promoted to a new baseline.

| Validation | Result |
|---|---|
| Release build | Passed; zero errors |
| Full correctness suite | 626 passed, zero failed/skipped; direct test executable (the standard launcher hit sandbox named-pipe denial before running tests) |
| Comparator controls | 4/4 passed |
| GPU Smoke | Checkerboard, 10 horizontal / 10 vertical, 500 FPS cap, 5 seconds, one repeat; valid, no update degradation |
| GPU samples / measured frames | 2,412 / 2,412; zero dropped or pending, including the last frame |
| Frame p50 / p95 / p99 | 1.998 / 2.055 / 5.786 ms; cap-limited |
| GPU elapsed p50 / p95 / p99 | 0.244 / 0.491 / 5.188 ms |
| CPU render p95 | 0.276 ms |
| Peak process memory / watchdog | 2.63 / 15.57 GiB |
| Saved Smoke self-comparison | Correctly indeterminate (exit 3); GPU rows and sample diagnostics retained |

Actual device: RTX 5070 Ti, NVIDIA 610.62, OpenGL 3.3 context, Windows
10.0.26200, .NET 10.0.3, build SDK 10.0.103. Queries bracket clear + renderer,
including uploads and submission; they exclude swap and the FPS limiter. Elapsed
GPU time can include command-submission gaps and does not measure shader-only busy
time. All results are functional instrumentation evidence, not an improvement claim.

Deterministic tests verify asynchronous frame association, ring exhaustion without
overwriting pending queries, 64-bit results, unsupported timers and disposal. They
also cover capped GPU improvements/regressions and rejection of missing, noisy,
short, dirty, incompatible or unreferenced evidence. A qualifying GPU regression
fails comparison even at the FPS cap; GPU success leaves capped frame pacing
indeterminate. Reference/profile and clean repeated Measure evidence remain pending.
Raw logs, CSV and JSON remain under ignored `artifacts/`.

## Preserve block edits during meshing — 2026-11-26

Clean measured revision: `2a3a55b8b497fad9349a9fd46be3e7d70d49957a`.
Every remesh request now replaces the coordinate's generation marker and enqueues
that generation. Superseded queued jobs are skipped; already-running jobs discard
their CPU mesh when completion no longer owns the marker. Serialized publication
prevents concurrent request writers from restoring an older generation.

Deterministic place/break regression tests hold a real completed CPU mesh before
publication, edit the same ChunkData instance, then verify stale-result disposal,
preservation of the replacement request, and acceptance of the updated geometry.

| Validation | Result |
|---|---|
| Release build / correctness | Passed; 601 tests, no failures/skips |
| CPU Smoke | All 59 cases completed |
| GPU Smoke: checkerboard 26 horizontal / 10 vertical, five seconds, one repeat, 500 FPS cap | Valid, no degradation; cap-limited |
| Peak process memory / watchdog | 15.39 / 15.57 GiB |

The frame check is functional evidence, not a performance verdict. No larger
workload was attempted near the memory watchdog limit. Tier C performance gate
remains pending; no baseline or speedup is claimed.

## Adaptive idle GPU budget — 2026-11-26

Clean measured revision: `3df6b8acd8e3498c9753a2c69e8504e2e3d799cd`.
Supersedes the fixed pool limits below: idle buffer retention now uses 12.5% of
currently free GPU memory, refreshed once per second. Falling budgets trim the
pool immediately. NVIDIA NVX and ATI VBO memory queries are supported; unavailable
telemetry disables caching. Active meshes remain outside this idle budget.

| Validation | Result |
|---|---|
| Release build / full suite | Passed; 599 tests, zero failures/skips |
| CPU Smoke | All 59 cases completed |
| GPU Smoke: checkerboard, 26 horizontal / 10 vertical, 5 seconds, one repeat, 500 FPS cap | Valid, no degradation; cap-limited |
| NVIDIA memory query at startup | 13,722 MiB free; initial adaptive budget 1,715 MiB |
| Peak process memory / watchdog | 15.45 / 15.57 GiB (not a VRAM measurement) |

The GPU run confirms the real NVIDIA query path. ATI and unsupported hardware
were not available for real-device validation; pool tests cover changing budgets,
zero/unknown availability, trimming and ownership. Near-watchdog process memory
precludes increasing this distance further. No speedup or optimal budget fraction
is established; Tier C performance gate remains pending. New memory-query wiring
is included in the harness fingerprint; future baselines must include this change.

## Bounded idle GPU pool — 2026-11-26

Clean measured revision: `2e2ea9a3db4e38409444ec595ac49fa7d791a7cb`.
Idle GPU mesh retention is limited to 64 meshes and 64 MiB of allocated vertex/index
capacity. Excess returns are disposed on the graphics thread. Active meshes and
driver overhead are outside this budget. Checkout releases the reservation, and
shutdown drains the pool before disposing active meshes. The future baseline must
include this change; no timing or VRAM reduction measurement is claimed.

| Validation | Result |
|---|---|
| Release build / correctness | Passed; 598 tests, no failures or skips |
| Tier A Smoke | All 59 cases completed; no Measure verdict |
| Tier C Smoke, checkerboard 26 horizontal / 10 vertical, 5 seconds, one repeat | Completed and valid; cap-limited at the configured 500 FPS cap, update-count degraded |
| Peak process resident memory / watchdog limit | 15.43 / 15.57 GiB; this is process memory, not GPU allocation |

CPU and frame evidence report the clean revision above. The heavier frame workload
remains close to the watchdog limit, so no larger distance was attempted. Tier C
performance gate remains pending. Unload/reload measurements and limit tuning
remain follow-ups; the pool's count/byte/disposal invariants have headless tests.

## Four-queue scheduler — 2026-11-26

The scheduler now has explicit NextFrame, Interactive, Streaming and Background FIFO
queues. NextFrame gets first selection; the other queues share dispatches 8:4:1 so
streaming and background work progress under a sustained interactive backlog.
Meshing uses Interactive and generation uses Streaming. The existing reservation
budget still covers queued/running meshes and completed uploads; priority does not
bypass it. No frame deadline or speedup is claimed.

Scheduler workload v2 cycles all four priorities. The future baseline must include
this policy and matching workload; the old two-queue timings are not comparable.
Clean measured code revision: `5cfa9efccc55fe50280f14d130051dc2fb9d4a17`. Release rebuild passed (29 warnings,
zero errors), 587 tests passed with no failures/skips, comparator controls passed
4/4, and all 59 CPU Smoke cases completed. CPU and frame evidence headers confirm
this SHA and a clean tree. No Measure timing or speedup is claimed.

Real-game Smoke used checkerboard, a 500 FPS cap, five seconds and one repeat:

| Horizontal / vertical | Peak process GiB | Result |
|---|---:|---|
| 24 / 10 | 13.13 | Valid functional Smoke; cap-limited |
| 26 / 10 | 15.44 | Update-rate degraded; cap-limited |

Distance 26 was the requested workload increase after distance 24 reached the cap.
It approached the 15.57 GiB watchdog limit and missed the 90% update-count target,
so no further memory increase was attempted. Neither run qualifies for a frame
performance baseline. **Tier C performance gate pending.**

## Pre-merge review fixes — 2026-11-26

Mesh dispatch now reserves capacity for queued/running jobs plus completed CPU
uploads, rather than inspecting only the upload queue before dispatch. Reservations
release on publication, failure or discard. Bounded mesh jobs have high priority to
make terrain visible ahead of further generation. This changes engine scheduling;
the future baseline must include this change. No speedup is claimed.

Frame schema v4 has one revision field in the evidence header, explicit Smoke/Measure
mode, independent horizontal/vertical distances, and one reference-aware comparison
gate. Checkerboard is the default; the overlay is hidden and coverage bookkeeping
lives in Diagnostics. Watchdog failures preserve completed results and record invalid
or unattempted runs. The harness identity includes all measurement wiring. Update
rate is a shared setting independent of FPS; the ignored worker config loader is removed.

Incremental verification: 582 full-suite tests passed before commit. Post-commit
verification must rerun the suite, controls and all Smoke cases on the exact clean
SHA and include that SHA in the merge-request evidence. The prior dirty-tree checks
below are historical functional evidence, not that clean validation.

Short GPU checks with the new code (still pre-commit), checkerboard, vertical 10,
500 FPS cap, five seconds and one repeat:

| Horizontal distance | Peak process GiB | Outcome |
|---:|---:|---|
| 18 | 7.40 | Valid Smoke, cap-limited |
| 20 | see raw run | Valid Smoke, cap-limited |
| 22 | 11.02 | Valid Smoke, cap-limited |
| 24 | 13.12 | Valid Smoke, cap-limited |

**Tier C does not gate performance yet.** The profile remains intentionally empty
until after merge, and these heavier memory-safe workloads are still cap-limited.
Rendering PRs must disclose this limitation and retain real-game Smoke validation.
The earlier equal-axis watchdog failures do not apply to these new configurations.
The unbounded GPU VramPool is an explicit follow-up; the new CPU job limit does not
bound GPU residency. Post-merge tagging and baseline/profile establishment remain pending.

## Pipeline implementation — 2026-11-26

Shared evidence headers, Benchmarks-owned gates, CPU/frame/memory commands,
A/B/B/A worktrees, cap detection, load timings, memory comparison and generated
history entries replace the previous split workflows. This is tooling validation,
not a speedup claim. The baseline lifecycle remains conditional on merging.

Full Release suite: 572 passed, zero failed/skipped. Comparator controls: 4/4.
All 59 CPU cases completed Smoke; these are functional checks, not Measure evidence.

### Frame workload preflight

Actual GPU: NVIDIA GeForce RTX 5070 Ti, GL driver string NVIDIA 610.62;
Windows 10.0.26200, .NET 10.0.3, SDK 10.0.103. Source is dirty on top of
`90277ff2f1c980a408c09d7a5bbe7b30c472f905`; no clean candidate SHA exists yet.
The resident-memory watchdog stopped children at approximately 15.6 GiB.

Following the user's testing constraint, all future frame tests enforce a cap of
500 FPS or lower. Zero/uncapped and >500 options are rejected. Increase workload
when cap-limited, while retaining the watchdog. The final 500 FPS preflight used
checkerboard, fly-sweep, five measured seconds and one repeat per distance:

| Distance | Cap | p50 ms | Warm-up / settle s | First drawn s | Outcome |
|---:|---:|---:|---:|---:|---|
| 14 | 500 | 1.999 | 2.437 | 0.738 | Valid functional run; CAP-LIMITED, indeterminate |
| 16 | 500 | 2.001 | 3.497 | 0.972 | Valid functional run; CAP-LIMITED, indeterminate |
| 18 | 500 | — | — | — | Memory watchdog stopped child; no frame result |

Before the 500 FPS constraint was supplied, the original 1000 Hz preflight passed
8/12 as functional runs but both were cap-limited; distance 20 exceeded the watchdog
and 30 was not attempted. A subsequent uncapped 8/12 check was superseded by the
user's constraint. None of these checks is a baseline or speedup result. The
uncapped option has been removed.

The proposed 8/12/20/30 list is therefore not adopted. A meaningful Tier C baseline
remains pending a heavier workload that stays below both the FPS cap and memory
limit. GPU timer queries remain a possible later addition; recorded frame intervals
are CPU-side loop measurements, not GPU timing.

Decision: retain historical measured results in the archive without relabeling their
verdicts. In particular, the old distance-5 RTX result was cap-limited and would be
indeterminate under the new gate. Historical local artifact paths remain in the
archive as original provenance; new entries are generated without local paths.
