# Benchmark history

## Unified pipeline era — baseline pending

| Baseline field | Value |
|---|---|
| Baseline SHA / date / tag | Pending merge to main and fresh measurements |
| Reference machine | Ryzen 9 7900X + NVIDIA GeForce RTX 5070 Ti |
| GPU driver / OS | NVIDIA 610.62 / Windows 10.0.26200 observed in preflight; reconfirm after merge |
| SDK | 10.0.103 pinned in global.json; verify the actual build SDK |
| Reference distances | No eligible frame gate list yet: 18–24 horizontal / 10 vertical passed Smoke but remain cap-limited; 30 untested |
| Harness epoch commit / tree | Pending clean merged SHA / common evidence header |
| Previous era | [Preserved history](benchmark-history/archive/2026-11-26-pre-unified.md) |

## Cumulative baseline against current

No cumulative performance result exists for this harness epoch. The old evidence
formats cannot be promoted to new baselines. After the merge, generate the first
rows from fresh Tier A, B and C comparisons using `bench record`.

| Tier / scenario or distance | Baseline SHA | Current SHA | Baseline | Current | Change | Verdict / epoch |
|---|---|---|---:|---:|---:|---|
| A / all scenarios | pending | pending | — | — | — | Not measured |
| B / spawn, surface, deep | pending | pending | — | — | — | Not measured |
| C / reference workload pending | pending | pending | — | — | — | 500 FPS cap / memory limit prevents baseline |

Re-measure main against the baseline at milestones; percentages from separate
optimization entries must never be added. Review a reset after 10 accepted entries
or 20% cumulative change in a normal scenario. A new workload starts at its own
harness epoch and is marked “since <SHA>”.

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
