# Benchmarking

Use the SDK pinned in `global.json` on Windows or Linux x64. Reference GPU validation remains local to the documented Windows machine. Run from the repository root.
Benchmark results, measured SHAs, tables and result-specific limitations belong in
[benchmark-history.md](benchmark-history.md). Raw output stays under ignored `artifacts/`.

## Tiers and required evidence

| Tier | Question | Required for |
|---|---|---|
| A — headless algorithms | Did a function get faster or allocate less? Deterministic workloads, native DLL required, gated Measure timings. | Algorithm/allocation changes; also storage, rendering, streaming and culling |
| B — memory census | How many exact block payload bytes are retained? No timing; logical fingerprints must match. | Storage changes, together with A |
| C — full game | Does the actual game render and stream faster? Requires a local display/GPU and the same GPU, driver, OS and SDK. | Rendering, streaming and culling changes, together with A |

All tiers carry an `EvidenceHeader` (schema, engine SHA, clean flag, harness identity,
mode, environment fingerprint and machine label). CPU format is v5, census v3 and
frame v5; old formats require fresh runs. The harness identity includes committed
benchmark code, game recorder/coverage, shared diagnostics, scripted input, worker/settings
configuration, Game/StateManager/Program wiring, WindowSetup, Renderer, UIManager and SDK pin.
Wiring files are conservatively included in full: changes there start a new harness epoch.
Frame summaries store the revision only in the common header; the overlay is hidden.
The game records JSON and raw CSV; Benchmarks owns comparison gates and Markdown.

**Tier C is not an active reference performance gate yet.** The reference profile has no
fingerprint. The [2026-12-01 baseline report](../BASELINE_REPORT.md) records a valid
36/10 Measure workload below the 500 FPS cap; reference-profile activation remains pending. Rendering PRs currently require a real-game Smoke check and an explicit
"Tier C performance gate pending" statement, not a fictional passing frame verdict.
After the baseline/profile and suitable workload are established, the full frame
gate becomes required. Cloud runners cannot replace a local GPU check.

GPU elapsed timing is now recorded independently of frame pacing. A capped workload
can qualify for GPU comparisons after the reference/profile and fresh matching-harness
evidence are established; this does not activate the end-to-end frame gate.

## Baseline lifecycle

Establish the baseline **after merge to main**, from a clean revision:

1. Tag its exact SHA `bench-baseline-YYYY-MM-DD`.
2. Run the full Release suite and comparator controls.
3. Run all Tier A workloads in Measure mode and the Tier B census.
4. Run Tier C on the reference 7900X + RTX 5070 Ti machine, five fresh repeats per
   distance. Confirm the driver/OS/SDK and copy the evidence environment fingerprint
   into `docs/benchmark-reference.json`; changes to that profile start a new era.
5. Fill the live history header and generate the first cumulative tables from
   comparisons. Preserve the clean measured SHA even if documentation is committed later.

Commit workload contracts/tests with the engine unchanged first, then commit the
optimization. Compare those clean revisions with a matching harness. New workloads
start a new harness epoch at the workload commit; mark cumulative rows “since <SHA>”.
Re-measure baseline against current at milestones. Review a reset after 10 accepted
entries or 20% cumulative change in a normal scenario; never sum entry percentages.
Incompatible harness, GPU, driver or SDK changes require a fresh baseline. To reset,
archive the live history under `docs/benchmark-history/archive/<date>.md`, tag the
new baseline and start a new header linking to the prior era.

## Unified commands

`bench` is the Benchmarks CLI; from PowerShell use `./bench.ps1` or
`dotnet run -c Release --project EdwinCraft.Benchmarks --` before the arguments.
Set `DOTNET_HOST_PATH` to an installed SDK executable when using the wrapper if
`dotnet` is not on PATH. No PATH editing is necessary.

```powershell
./bench.ps1 cpu compare <baseline> <candidate> --output artifacts/cpu-comparison.json
./bench.ps1 frame compare <baseline> <candidate> --output artifacts/frame-comparison.json
./bench.ps1 memory compare <baseline> <candidate> --output artifacts/memory-comparison.json
```

Two existing paths compare saved evidence; two Git refs run tested, detached
worktrees in A/B/B/A order. Do not mix a path and a ref. For revision comparisons,
`--output` is a fresh directory, not a JSON filename. CPU accepts repeated `--case`;
frame requires explicit `--sweep` and accepts `--vertical-distance` (default 15),
`--world` (default checkerboard), `--duration` (Measure minimum 30 seconds),
`--frame-cap` (1–500 Hz), and `--reference` (reference profile).
Frame pairs use five baseline and three candidate repeats per distance **in each
pair**, without pooling samples. Saved sweeps compare every distance, including
missing-distance checks. `--dotnet` and `--timeout-seconds` configure revision runs.
Frame worktree comparisons are manual/local because they require a display.

```powershell
./bench.ps1 cpu compare main HEAD --output artifacts/cpu-revisions
./bench.ps1 frame compare main HEAD --sweep 22,24 --vertical-distance 10 --frame-cap 500 --world checkerboard --output artifacts/frame-revisions
./bench.ps1 memory run --output artifacts/memory
./bench.ps1 record artifacts/cpu-revisions/comparison.json artifacts/memory-comparison.json --output artifacts/entry.md --change "What changed and why" --decision "accepted/rejected/reverted and limitations" --baseline-tests 572 --candidate-tests 572
```

`record` expands independent pair reports, includes revisions, harnesses, allocation
values, frame/load metrics and environment context, and rejects mixed revision pairs.
Revision-run entries include counts parsed from full test output. For saved comparisons,
`--baseline-tests`/`--candidate-tests` supply explicit attestations; missing counts are
reported as not recorded, never inferred from performance results. Review
and insert its Markdown below the live cumulative table, newest first. Commit only
Markdown tables and small reference metadata; comparison JSON and raw output remain
under ignored `artifacts/`. Generated entries contain no machine-local result paths.

## Agent branches and CI

Use the fixed reference linked from the live history and complete its
[review before recording branch results](../BASELINE_REPORT.md#review-before-recording-branch-results).
Keep immediate branch comparisons separate from cumulative baseline comparisons.


Branch from main using `codex/`, read the live history header, commit workload/tests
before the engine candidate, run the applicable tiers, generate the entry, and open
a PR. Use `bench cpu compare main HEAD` for the CPU gate. Rendering/streaming/culling
PRs require local real-game validation. While Tier C is pending, disclose that no
frame performance verdict exists; once activated, require reference-machine gate results.
Mention cumulative drift and a reset review in the PR near either threshold above.
The Windows/Linux CI workflow runs full correctness tests, deterministic controls and
Smoke only. Hosted timings never establish Measure performance or frame verdicts.

## Manual workflow

Pass the full suite and commit source before each Measure run. Preserve baseline
results before editing the engine. Use fresh output directories; never overwrite evidence.

```powershell
dotnet test --solution EdwinCraft.sln -c Release
./bench.ps1 cpu run --mode Measure --output artifacts/baseline
# Implement the candidate, run the full suite, and commit it.
dotnet test --solution EdwinCraft.sln -c Release
./bench.ps1 cpu run --mode Measure --output artifacts/candidate
./bench.ps1 cpu compare artifacts/baseline artifacts/candidate
```

Measure requires a clean Git tree, Release build and no debugger. Comparison accepts
saved result directories and `--output <report.json>`;
existing JSON or Markdown reports are never overwritten. Omit `--case` for full coverage;
use a family filter such as `--case 'mesh/*'` only for targeted investigation.
The full test suite is a manual prerequisite for saved-directory comparison; the
revision command runs it automatically. Stop if any command fails.

```powershell
# Discover workloads or perform a functional smoke check.
./bench.ps1 cpu run --list
./bench.ps1 cpu run --mode Smoke --output artifacts/smoke
dotnet run --project EdwinCraft.Benchmarks -- validate-controls
```

Smoke allows dirty source and uses BenchmarkDotNet's Dry job. Its timings cannot
establish performance. Measure uses normal sampling. `bench.ps1` is the PowerShell launcher; all benchmark
commands dispatch through `BenchCli`. On Linux without PowerShell, use the documented
`dotnet run` prefix with the same arguments.
The manual workflow does not require scripted result hashes, portable ZIPs or
session drift checks.

## Revision comparison execution

```powershell
./bench.ps1 cpu compare <ref> <ref> --case 'mesh/*' --output artifacts/revision-comparison
```

The command resolves both refs to commit SHAs, creates separate detached worktrees,
runs the full Release test suite on each, and measures two pairs in opposite order:
baseline/candidate, then candidate/baseline. This balances first/second position but
does not eliminate machine drift. Each pair is compared independently without pooling
samples; both must pass. Any regression fails; otherwise insufficient evidence returns 3.
It stops on test or measurement failure. Both revisions must contain a compatible
benchmark harness with `EdwinCraft.sln` and `EdwinCraft.Benchmarks`. Pre-rename
checkouts are not supported in this baseline era.
No reference implementation is substituted for either engine revision.

Repeat `--case` to select multiple patterns; omit it for all workloads. `--dotnet <executable>`
selects the SDK host for child commands. The output path must not already exist.
The output retains test/measurement logs, resolved SHAs, execution order, complete
results under `pair-1`/`pair-2`, and aggregate `comparison.json`/`comparison.md`.
Temporary worktrees are removed on success and failure; logs/results remain outside
them. Cleanup does not force removal of unexpected changes: it reports an error and
preserves that worktree for inspection. The current checkout is not switched or edited.
`--timeout-seconds` bounds each child command (default 1800, range 1–86400). On timeout
the process tree is terminated, output is retained, and the run returns 1.

Bare `--mode`, `compare`, `revisions`, `chunk-memory` and `selection-capacity` entry
points have been removed. Use `cpu run`, `<tier> compare`, `memory run`, and
`memory selection-capacity`. `validate-controls` remains the single control command.
`--dotnet <executable>` on CPU runs/revision comparisons overrides `DOTNET_HOST_PATH`;
otherwise the current dotnet host or PATH is used.

## Comparison gate

| Exit | Meaning |
|---|---|
| 0 | Pass: comparable evidence with no detected regression; not proof of speedup |
| 1 | Command, test, measurement or report error |
| 2 | Fail: timing regression or increased managed bytes per operation |
| 3 | Indeterminate: incompatible, missing, noisy or insufficient evidence |

CPU comparisons pair scenario ID/version/unit/input fingerprint and correctness
output. They reject dirty/non-revision/Smoke runs and incompatible environments.
Missing allocation measurements make the gate indeterminate. A known comparable row
regression still fails when another row is missing; incompatible environments or
harnesses remain indeterminate. A changed benchmark harness tree blocks the gate pending a comparison with matching
workloads; per-row results remain visible. Full reports and warnings are retained. Shared verdict words are pass, fail and indeterminate.

The timing policy uses a 5% practical threshold, 10 ns absolute threshold, 100 ns
near-zero floor, maximum 3% CV, at least 10 samples, and a three-standard-error
uncertainty allowance. Within-budget normal rows can pass the regression gate.
Early-return/diagnostic and near-zero rows cannot establish speedup or pass a gate
alone. Noisy rows make the gate indeterminate. An established regression fails it.
This policy detects regressions in the measured workloads; it cannot establish
end-to-end FPS gains or eliminate systematic measurement bias.

Retain BenchmarkDotNet reports, raw measurements, `manifest.json`, `children/`
correctness checks and `benchmark-run.json` together. Run format v5 records engine
revision, benchmark tree, OS, CPU/core counts, architecture, SDK/runtime and job.
Use the same machine, runtime, workload, power plan and power source; avoid concurrent
builds or other heavy work. Repeat uncertain results. Older formats require fresh runs.

## Fixed-distance frame benchmarks

Frame benchmarks run the real game, including streaming and GPU submission. They
use fixed distances, never calibration. Distances must be supplied with `--sweep`
or `--render-distance`. All frame testing is capped at 500 FPS or lower. Zero/uncapped and >500
options are rejected. When cap-limited, increase workload and retest under the
memory watchdog, then freeze the same workload for both revisions. Horizontal
distances 18/20/22/24 with vertical 10 passed short functional checks after bounded
mesh dispatch, using roughly 7.4–13.1 GiB, but remained cap-limited. This supersedes
the earlier equal-axis memory failures, not the need for a qualifying frame workload.

The producer defaults to checkerboard and Smoke. `--world terrain` remains an
explicit exploratory choice; the fixed y=150 flight may draw no terrain and then
invalidates the run. Vertical distance is independent (`--vertical-distance`,
default 15, matching the normal game default). Never compare different axes.
Use `--mode Measure --duration 30` or longer for performance evidence, with five
baseline and three candidate repeats. Short or single-repeat Smoke runs cannot gate.
Pass the full tests and commit source before collecting comparison evidence.

```powershell
dotnet run -c Release --project EdwinCraft -- --benchmark --sweep 22,24 --vertical-distance 10 --frame-cap 500 --mode Measure --repeats 5 --world checkerboard --output artifacts/frame-base
# Run the same command on the candidate with a fresh output directory.
dotnet run -c Release --project EdwinCraft -- --benchmark --sweep 22,24 --vertical-distance 10 --frame-cap 500 --mode Measure --repeats 3 --world checkerboard --output artifacts/frame-candidate
./bench.ps1 frame compare artifacts/frame-base artifacts/frame-candidate
```

Compare matching `rd-NN` folders or full sweeps through `bench frame compare`; the sweep gate checks each distance separately. `--render-distance 8` selects one fixed distance instead of a sweep.
Horizontal and explicit vertical distances each accept 5–60. Other options: `--duration` (30 seconds, range 1–600),
`--repeats` (3, range 1–20), `--world terrain|checkerboard|landscape`, `--script fly-sweep`,
and `--output` (new or empty directory). Calibration, `--baseline` replay and
`--max-render-distance` are no longer supported.

For frustum work, measure the isolated `frustum/*` CPU cases at distances 20
and 32, then validate the real renderer at **render distance 10 or higher**.
For a short functional GPU check:

```powershell
dotnet run -c Release --project EdwinCraft -- --benchmark --render-distance 10 --world checkerboard --duration 5 --repeats 1 --output artifacts/frustum-rd10-smoke
```

This one-repeat check is not frame performance evidence. For a frame comparison,
use the same distance of at least 10, workload and duration on both clean
revisions with five baseline and three candidate repeats, then apply the frame comparison gate.

The script starts at `(0,150,0)`, yaw -90°, pitch -45°, flies horizontally at
32 blocks/s, and adds 12°/s yaw halfway through. Seed is 1, VSync off, frame cap
500 Hz maximum, MSAA 2, window 800×600, nominal updates 60 Hz. Checkerboard uses the exact
FastNoise tree `Ag@BBABA==`. World graph and script settings are recorded in the workload.
Do not resize, minimize or interact with the window. Escape aborts.

`--world landscape` shows what players see instead: the default terrain with trees, water and far terrain up to `--view-distance` (512–8192 blocks, default 8192), at
1920×1080 and pitch -12°. Day cycle, clouds, weather, NPCs and sound stay off so repeats match. Use it for changes to
far terrain, culling and draw submission. The summary also reports `renderCpuP50Ms` and the mean draw commands and
faces per frame. `EDWINCRAFT_GPU_CULLING`, `EDWINCRAFT_OCCLUSION_CULLING` and `EDWINCRAFT_DIRECTION_CULLING` (`off`)
compare the culling paths on one build. Render CPU time covers the graphics thread only; the driver may submit on a
thread of its own.

Warm-up waits for streaming to settle and 30 consecutive render intervals below
50 ms; a 60-second timeout invalidates the run. The unmeshable outer shell is expected.
Parents stop children after duration + 120 seconds or resident memory above half the
runtime-reported total available memory (minimum limit 1 GiB), not half the currently
free memory. The child receives an invalid summary containing the stop reason and
observed peak/limit. Repeats and sweeps are saved incrementally; later distances
are recorded as unattempted after failure, without discarding completed evidence. A single-process run has no
parent watchdog. Larger distances may exceed memory limits, especially for checkerboard.

Each repeat writes `summary.json`, `frames.csv`, `updates.csv` and `streaming.csv`.
Parents write `repeats.json`; sweeps write `sweep.json`. Benchmarks generates report Markdown.
Reports include frame p50/p95/p99, update gaps, streaming throughput/queues and coverage,
plus common revision header, Smoke/Measure mode, OS/runtime, CPU, worker count,
mesh limit, both distance axes and GL device/driver. Output inside the source repository
must be under artifacts/; external directories are allowed, so earlier repeats cannot
dirty the measured source. CPU render duration excludes swap;
frame intervals include loop scheduling, updates and prior swap. GPU elapsed timing
is recorded separately as described below.

Frame comparison uses the same exit meanings, but gates median frame p50/p95/p99:
a slowdown over 5% fails. It requires at least five baseline and three candidate valid repeats, matching
workloads/environments, clean revisions, no update degradation, comparable work and
coverage, and at most 5% repeat spread in those frame metrics. Otherwise it returns 3.
This is a regression budget, not a statistical confidence interval. A p50 at or below 105% of the cap interval is flagged `CAP-LIMITED` and returns
indeterminate, even if a timing metric improved. Environments outside the recorded
reference fingerprint are informational and return indeterminate. Reports include
warm-up/settle and first drawn terrain times, measured from recorder initialization. Invalid benchmark runs return 2;
launch/runtime errors return 1.

Path must be within 5% of speed × duration. Fewer than 90% of nominal updates is
degraded; pipeline failure, recording overflow, duration overshoot, interrupted runs,
fewer than 30 frames, absent drawn terrain or warm-up timeout invalidates a run.
Work counts/distance differing by over 5%, or coverage by over five percentage points,
block comparison. Resident coverage includes empty meshes; drawn coverage counts
nonempty target meshes inside the frustum, not visible-terrain completeness. With GPU culling nothing else walks the
chunks, so both are counted four times per second instead of every frame.
Counters include completed work later discarded as stale and are approximate across workers.

### GPU elapsed timing, including capped runs

Frame schema v5 records `render_gpu_ms` in `frames.csv` and `renderGpuP50Ms`,
`renderGpuP95Ms`, `renderGpuP99Ms`, `gpuTimingMethod`, `gpuSamples`,
`gpuDroppedSamples` and `gpuPendingSamples` in each summary. Missing GPU values
are null/blank, never zero. Only measured frames issue queries; warm-up is excluded.

The app uses 64-bit `GL_TIME_ELAPSED` queries around clear + `Renderer.Render()`:
mesh uploads, terrain submission and retirement are inside the scope; UI, buffer
swap and the FPS limiter are outside. This is elapsed GPU timeline time for the
scope, not shader-only busy time or utilization: command-submission gaps and GPU
clock/power behavior can affect it. Keep the same cap, hardware/driver, workload
and power conditions for comparisons. See the [Khronos timer query specification](https://registry.khronos.org/OpenGL/extensions/ARB/ARB_timer_query.txt).

A preallocated 32-query ring checks availability before retrieving 64-bit results.
It never waits for a result or reuses a pending query. Each delayed result is attached
to its original frame. At the end of measurement, CPU/streaming evidence is frozen
and capped callbacks drain pending queries for up to two seconds without more
rendering. Unsupported timers (including counters below 64 bits), a full ring or
undrained results remain explicit; incomplete GPU evidence cannot establish improvement.
Queries are created, polled and deleted on the main GL thread, only in benchmarks.

`bench frame compare` now includes GPU p50/p95/p99 rows and separate frame/GPU
exit codes in its context. GPU comparison retains clean Measure provenance, schema,
harness, reference environment, matching workload/work/coverage and update-health
requirements. It additionally requires >=30-second runs, five baseline and three
candidate repeats, a positive finite result for every frame, no dropped/pending
samples, matching query scope, and <=5% repeat spread for each GPU percentile.
The FPS-cap warning alone does not disqualify GPU evidence. Median GPU percentiles
improving by >5% are labelled `improved`; regressions >5% are labelled `regressed`.
These are practical thresholds, not statistical confidence intervals.

A qualifying GPU regression returns exit 2 even when FPS is capped. GPU success
does not override an indeterminate frame-pacing gate: capped runs still return 3
overall, with independently qualified GPU rows. CPU render p95 is also reported
as informational. Neither GPU nor CPU render improvements alone establish an FPS
gain. The empty reference profile still prevents a qualifying GPU verdict; collect
fresh schema-v5 evidence before filling it. Old schema-v4 results cannot be compared
to the new instrumentation.

## Coverage

| Family / command | What it exercises |
|---|---|
| `mesh/*` | LOD0 air, exposed/occluded solid, floor, checkerboard and frozen terrain; pooled buffers and AO |
| `mesh-lod1/*`, `mesh-lod2/*` | Same seven voxel fixtures at each coarse LOD, with all neighbors at the matching level. Each operation builds one CPU mesh and returns both buffers. |
| `mesh-pages/*` | Warm allocation, fragmented remesh (allocate before free), and unload of 256 varied meshes at 128/256/512/1024/2048 faces per page; pure CPU allocator, no GL |
| `frustum/*` | Full six-plane culling scans of fully resident LOD0 selections at distances 20 and 32; excludes dictionary traversal and GPU drawing |
| `terrain/*` | Air, solid, surface and outside-map generation for seeds 1 and 42 |
| `noise/*` | Native density grids and output allocation for both seeds |
| `block-access/*` | Positive, negative, mixed and missing world block reads |
| `physics-raycast/*` | One provider-backed voxel traversal starting at negative X, either hitting across a chunk boundary or missing along a diagonal |
| `provider-load/*` | Three readers and one writer share eight resident chunks. Each lane performs 2,048 accesses. The batch includes task dispatch, synchronization and remesh eligibility checks. |
| `scheduler/*` | One producer enqueues 512 preallocated counting jobs cycling all four priorities (workload v2) and waits for completion on one or four running workers. Jobs per second equals 512 divided by batch seconds. |
| `selection-full/*` | Fresh complete sets at zero, vertical, negative and typical selections |
| `selection-cold/*` | Fresh planner/shape/scratch and active-set population at the same selections |
| `selection-movement/*` | Warm same-position, walking, diagonal, vertical, teleport, resize and burst paths |
| `requestor-cold/*` | One notification at the origin through completion of the first population |
| `requestor-coalescing/*` | One in-flight request plus 32 overlapping diagonal movement notifications through the final commit |
| `memory selection-capacity` | Active-set and scratch-list counts and capacities after each warm movement path |
| `chunk-memory` | Retained generated block storage and logical content fingerprints |
| Game `--benchmark` | Real streaming, scheduling, uploads and frame/update intervals at explicit distances |

The full test suite covers geometry/AO, coordinates, raycasts, generation/storage,
selection cancellation/reset/failure/wraparound, scheduler shutdown, stale uploads,
engine isolation, workload contracts and comparison rejection paths. Tests do not
require a GL context. GPU behavior needs the real-game frame run.

Both requestor benchmarks begin each iteration with a fresh player, requestor,
provider and scheduler. Timing includes notification, background planning, provider
locking, generation-job enqueueing and waiting for completion. The scheduler has
no generation workers. Both cases use horizontal radius 8 and vertical radius 5.
The burst gates the first provider call until all 32 notifications arrive. Its timing
includes that synchronization. Setup validates the final coordinates, enqueue count,
commits and rollbacks. Run both with `--mode Smoke --case "requestor-cold/*" --case "requestor-coalescing/*"`.

## Retained selection capacity

`dotnet run -c Release --project EdwinCraft.Benchmarks -- memory selection-capacity --output artifacts/selection-capacity`
writes one JSON row per movement scenario. Each row records live counts and allocated
coordinate slots for the active hash set and both delta lists after initial population,
after the first closed path, and after repeating that path warm. Compare capacities
for matching paths and final selection fingerprints. Slots describe collection capacity
and exclude cached shapes, object overhead and process memory.

## Retained chunk storage census

`./bench.ps1 memory run --output artifacts/chunk-memory-base`
retains generated chunks in radius-12 selections around spawn, surface and deep terrain
(seed 1, frozen world graph). Repeat on the candidate with a fresh output directory.
`bench memory compare <base> <candidate>` checks exact region/workload/logical fingerprints,
returns 3 on mismatch, 2 on increased payload, otherwise 0, and reports byte deltas; the forced-GC managed heap
delta is approximate. This headless census excludes meshes, provider storage, GPU memory
and process RSS, and does not establish timing performance. Use the terrain Measure
workloads and frame comparison separately. Pass the full tests and commit before both runs.

## Scheduler workload epoch

The four-queue scheduler uses strict NextFrame precedence and 8:4:1 dispatch shares
for Interactive/Streaming/Background. The 512-job scheduler workload now cycles all
four priorities and has contract version 2. Its input fingerprint and harness epoch
change; collect fresh matching-harness baselines after this work lands. This is a
functional scheduling change, not measured performance evidence. See
[queue semantics and memory limits](../Documentation.md#four-cpu-job-queues).

## Adding workloads

Define stable IDs, versions, units, timing class, serialized inputs and independent
correctness expectations/output fingerprints. The correctness suite checks each
benchmark class and method against harness discovery, including controls. It runs
one discovered parameter combination per method with an in-process BenchmarkDotNet
Dry job and checks the output fingerprint. The standalone Smoke command exercises
every selected parameter combination in a generated Release runner.
Bump versions when inputs or semantics change. Keep fresh-set and movement workloads
separate. When adding a workload and an optimization together, first commit the workload
and correctness tests with the engine unchanged; use that commit as the baseline.
Then commit the engine optimization as the candidate without changing the harness.
Do not compare the pre-workload revision against the combined change. If the harness
changes again, collect a new baseline and candidate with that same harness.

## Open follow-ups

| Priority | Follow-up | Reason |
|---|---|---|
| P2 | Broaden paged mesh residency tuning. | Slab/page-size sweeps and the new allocator workload are recorded in benchmark history. Checkerboard has little page padding; terrain and other GPUs still need separate evidence. The new cap covers active plus idle slabs, rather than only idle per-chunk buffers. |
| P3 | Print a copyable benchmark command with the resolved .NET executable. | The pinned SDK and optional executable override do not expose the resolved command in reports. |
| P3 | Normalize additional case-level BenchmarkDotNet statistical warnings. | Raw reports contain warnings beyond the currently normalized diagnostics. |
