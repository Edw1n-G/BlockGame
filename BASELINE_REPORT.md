# Benchmark baseline reference — 2026-12-01

Baseline ID: `2026-12-01-f6296d11`. Use this report as the fixed reference for
[new benchmark history entries](docs/benchmark-history.md). The measured engine is
`f6296d11ced250266f7700a1c4e933213d9aca44`; `c750d0e` is the later documentation
commit, not a separately measured engine revision.

## Review outcome and comparison eligibility

This review covers provenance, comparison requirements and documentation consistency.
The supplied measurements are accepted as recorded; no benchmarks were rerun and
no numerical results were independently revalidated. Commands below document the
original collection session; they are not instructions executed by this review.

| Tier | Baseline scope | Use in future comparisons |
| --- | --- | --- |
| A — CPU | 57 recorded scenarios; two noisy requestor scenarios | Compare matching eligible rows using the CPU comparator and complete raw evidence. The two requestor rows remain indeterminate; do not omit them to claim a full-suite pass. Diagnostic/near-zero rows cannot independently establish speedup. |
| B — memory | Valid Census for spawn, surface and deep | Compare exact block payload with matching logical/workload fingerprints. These bytes exclude mesh/GPU/process memory; approximate managed heap is informational. |
| C — frames and GPU | Valid recorded Measure workload at 36/10, five repeats | Recording validity does not establish an active reference gate. The repository reference fingerprint is empty, so frame/GPU comparisons currently remain informational/indeterminate. |

The baseline tag is not present at review time. The exact measured SHA above remains
the authoritative identity. Tagging and populating the reference profile are outstanding
baseline lifecycle steps, not completed by this documentation review. Populate the
profile from the original Tier C evidence header after confirming the environment;
never invent a fingerprint from the human-readable machine description.

No candidate comparison or performance improvement is claimed. Preserve this report
when adding branch results; a new baseline era gets a new identity and an explicit link
to this one. See [the workflow](docs/benchmarking.md) for executable comparison rules.

## Review before recording branch results

1. Identify the change, exact clean baseline/candidate SHAs, baseline ID, harness
   epoch and required tiers. A branch name or its parent SHA is not a measured revision.
2. Record full Release test counts and comparator controls. Use A for algorithm,
   allocation, storage, rendering, streaming and culling changes; add B for storage
   and C for rendering, streaming and culling.
3. Confirm schema, workload versions/inputs/correctness outputs, harness and environment
   compatibility. Changed harnesses need matching fresh evidence and rows marked
   `since <SHA>`; do not silently reuse this era's timings.
4. Use the complete saved evidence with the comparators, not these rounded/display
   tables as comparator input. Retain allocation data, samples, manifests, validity,
   work/coverage and environment metadata in ignored `artifacts/`. Markdown alone
   cannot reproduce the gates, and ignored artifacts do not travel with a Git branch.
5. For this Tier C workload preserve 36 horizontal / 10 vertical, checkerboard,
   fly-sweep, seed 1, 800 × 600, MSAA 2, VSync off, 500 FPS maximum, 30 measured seconds
   and five baseline / at least three candidate repeats. Require matching reference
   environment, healthy updates, work/coverage and repeat spread. Smoke and capped
   frame timings cannot establish an end-to-end performance gain.
6. Record each comparator exit/verdict, limitations and the retain/reject/revert
   decision. Exit 0 means no detected regression, not proof of speedup; 1 is an error,
   2 a regression and 3 indeterminate. Preserve known regressions even when other
   rows are indeterminate. Pending requestor and reference-profile gaps remain explicit.
7. Generate the entry with `bench record`, review it, then insert it newest first in
   the live history. Distinguish the branch's immediate before/after comparison from
   cumulative comparison against this fixed baseline. Never sum entry percentages.

## Revision and machine

| Field | Value |
| --- | --- |
| Target SHA | `f6296d11ced250266f7700a1c4e933213d9aca44` |
| Baseline branch | `baseline/2026-12-01-f6296d11` |
| Baseline commit | `c750d0e50e050614b9382d1aee08c9cd78323208` |
| Machine | AMD Ryzen 9 7900X + NVIDIA GeForce RTX 5070 Ti |
| Driver and OS | NVIDIA 610.62 / Windows 11 (10.0.26200.9457/25H2/2025Update/HudsonValley2) |
| SDK and .NET runtime | 10.0.103 / .NET 10.0.3 |
| Harness epoch commit and tree | `f6296d11ced250266f7700a1c4e933213d9aca44` / `5C6C3450C901C6692EF89FA049D5CB67A198A7003AA8BCEAEA4303087AA8C707` |
| Power plan | ChrisTitus - Ultimate Power Plan |
| Laptop or battery status | Unavailable |
| Release build | 26 warnings, zero errors |
| Release tests and comparator controls | 666 passed and 4 of 4 controls passed |
| Quiet-machine check | The preflight GPU snapshot showed 2% utilization and listed no GPU processes. The sandbox process view showed shell-related processes only. |
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/machine-preflight.log -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/release-build.log -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/release-tests.log -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/benchmark-run.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1/rd-36/run-01/summary.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/validate-controls.log -->

## Commands and exit codes

The dotnet host was `C:/Users/Edwin/.dotnet/dotnet.exe`. The PowerShell benchmark wrapper used the same host through `DOTNET_HOST_PATH`.

| Command | Exit | Outcome |
| --- | --- | --- |
| `git status --short --branch` | 0 | Local main with two untracked reports from the earlier preflight. |
| `git rev-parse HEAD; git rev-parse refs/remotes/origin/main` | 0 | Both refs already pointed to the requested f6296d1 revision. |
| `git -c remote.origin.url=https://github.com/Edw1n-G/BlockGame.git fetch` | 0 | Fetched from the credential-free URL and reconfirmed main matched origin/main. |
| `git status --porcelain=v1 --untracked-files=all` | 0 | Clean after relocating the previous reports under the previous preflight artifacts directory. |
| `dotnet --version` | 0 | SDK 10.0.103, matching global.json. |
| `dotnet build EdwinCraft.sln -c Release -m:1` | 0 | 26 warnings, zero errors. |
| `dotnet test --solution EdwinCraft.sln -c Release --no-build` | 0 | 666 passed, zero failed or skipped. |
| `./bench.ps1 validate-controls` | 0 | 4 of 4 controls passed. |
| `./bench.ps1 --help` | 1 | Printed the usage line. Commands were confirmed in repository documentation. |
| `nvidia-smi` | 0 | GPU, driver and idle-process snapshot. |
| `powercfg /GETACTIVESCHEME` | 0 | ChrisTitus - Ultimate Power Plan. |
| `wmic cpu get name` | Unavailable | The executable was unavailable. The CPU name came from benchmark evidence. |
| `dotnet --list-runtimes` | 0 | .NET runtime confirmed against evidence. |
| `./bench.ps1 cpu run --mode Measure --output artifacts/baseline-2026-12-01-f6296d11/tier-a` | 0 | 59 completed. Two requestor cases exceeded the noise limit. |
| `./bench.ps1 cpu run --mode Measure --output artifacts/baseline-2026-12-01-f6296d11/tier-a-repeat` | 0 | 59 completed. The same two cases exceeded the noise limit. |
| `./bench.ps1 memory run --output artifacts/baseline-2026-12-01-f6296d11/tier-b` | 0 | All three Census regions validated. |
| `C:/Users/Edwin/.dotnet/dotnet.exe run -c Release --project EdwinCraft -- --benchmark --sweep 24 --vertical-distance 10 --frame-cap 500 --mode Smoke --duration 5 --repeats 1 --world checkerboard --script fly-sweep --output artifacts/baseline-2026-12-01-f6296d11/tier-c-smoke-24` | 0 | Cap-limited |
| `C:/Users/Edwin/.dotnet/dotnet.exe run -c Release --project EdwinCraft -- --benchmark --sweep 30 --vertical-distance 10 --frame-cap 500 --mode Smoke --duration 5 --repeats 1 --world checkerboard --script fly-sweep --output artifacts/baseline-2026-12-01-f6296d11/tier-c-smoke-30` | 0 | Cap-limited |
| `C:/Users/Edwin/.dotnet/dotnet.exe run -c Release --project EdwinCraft -- --benchmark --sweep 36 --vertical-distance 10 --frame-cap 500 --mode Smoke --duration 5 --repeats 1 --world checkerboard --script fly-sweep --output artifacts/baseline-2026-12-01-f6296d11/tier-c-smoke-36` | 0 | Valid |
| `C:/Users/Edwin/.dotnet/dotnet.exe run -c Release --project EdwinCraft -- --benchmark --sweep 42 --vertical-distance 10 --frame-cap 500 --mode Smoke --duration 5 --repeats 1 --world checkerboard --script fly-sweep --output artifacts/baseline-2026-12-01-f6296d11/tier-c-smoke-42` | 0 | Degraded update rate |
| `C:/Users/Edwin/.dotnet/dotnet.exe run -c Release --project EdwinCraft -- --benchmark --sweep 36 --vertical-distance 10 --frame-cap 500 --mode Measure --duration 30 --repeats 5 --world checkerboard --script fly-sweep --output artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1` | 0 | Valid |
| `systeminfo /FO CSV /NH` | 1 | The sandbox returned a credentials error. Laptop and battery status remain unavailable. |
| `git switch -c baseline/2026-12-01-f6296d11 f6296d11ced250266f7700a1c4e933213d9aca44` | 0 | Created the local branch after all measurements. |
| `git add -- docs/benchmark-history.md` | 0 | Staged only the benchmark history. |
| `git commit -m 'baseline: measurements for f6296d11 on NVIDIA GeForce RTX 5070 Ti'` | 0 | Created the single history commit on the baseline branch. |
| `git status --short --branch` | 0 | Only this untracked report remains in the working tree. |

## Results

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

#### Measure repeat spread

The spread is calculated as the range divided by the median across the five repeats.

| Metric | Calculated relative repeat spread |
| --- | --- |
| frameP50Ms | 0.047145176087949776 |
| frameP95Ms | 0.026491109740316706 |
| frameP99Ms | 0.023937363945647924 |
| renderGpuP50Ms | 0.004636327765355854 |
| renderGpuP95Ms | 0.024126618468278883 |
| renderGpuP99Ms | 0.04834270994682945 |
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-invocations.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-c-measure-36-1/rd-36/repeats.json -->

## Invalid or indeterminate

The two requestor scenarios exceeded the comparator’s 3% coefficient-of-variation limit in both Tier A runs. The following values are diagnostic evidence.

### Observed requestor timing ranges

Min–max bounds come from the BenchmarkDotNet `Statistics.Min` and `Statistics.Max`
in the full JSON exports listed below. All values are in µs per operation. The
overall bounds span both attempts, and the final two columns show how the reported
means and p95s varied between attempts.

| Scenario | First attempt min–max (n) | Repeat min–max (n) | Overall min–max | Range of means | Range of p95s |
| --- | ---: | ---: | ---: | ---: | ---: |
| `requestor-coalescing/diagonal-burst` | 411.1–479.1 (41) | 420.7–499.6 (48) | 411.1–499.6 | 440.0–454.5 | 464.8–485.3 |
| `requestor-cold/origin` | 450.3–511.0 (35) | 382.9–444.2 (58) | 382.9–511.0 | 404.8–471.2 | 437.3–503.3 |

Use the ranges to contextualize future matching runs. To judge a branch, obtain
qualifying baseline and candidate evidence and use the comparator. Both scenarios
remain indeterminate for the CPU gate.

| Attempt | Scenario | Raw mean (ns) | Raw p95 (ns) | Calculated sample CV (%) |
| --- | --- | --- | --- | --- |
| tier-a | requestor-coalescing/diagonal-burst | 440007.31707317074 | 464800 | 3.584825977235496 |
| tier-a | requestor-cold/origin | 471160 | 503339.99999999994 | 3.2579936947288157 |
| tier-a-repeat | requestor-coalescing/diagonal-burst | 454545.8333333333 | 485260 | 3.9228856134229275 |
| tier-a-repeat | requestor-cold/origin | 404775.8620689655 | 437315 | 4.169888864788327 |
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a-repeat/results/EdwinCraft.Benchmarks.Harness.RequestorCoalescingBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a-repeat/results/EdwinCraft.Benchmarks.Harness.RequestorColdBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a-repeat/validation.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.RequestorCoalescingBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/results/EdwinCraft.Benchmarks.Harness.RequestorColdBenchmarks-report-full.json -->
<!-- Evidence: artifacts/baseline-2026-12-01-f6296d11/tier-a/validation.json -->

The 42/10 Smoke command exited successfully and still produced a degraded flag. Its 269 updates fell below the required 90% of the nominal update count. The ladder ended there. The 24/10 and 30/10 rungs were cap-limited.

## Collection notes and limitations

- The help request printed the CLI usage and exited 1. I confirmed the specific commands in the repository documentation before measuring.
- I ran each Smoke rung as a one-distance sweep because the in-process single-run path bypasses the existing parent watchdog.
- Both complete Tier A attempts flagged the same two scenarios. I used the first attempt for the 57 unflagged rows and left both flagged cases pending.
- The frame recorder provides frame count and elapsed time. The table keeps their exact quotient as average FPS.
- The configured reference comparison fingerprint is a separate input managed by the repository's frame comparison workflow.

## Raw evidence

All logs, manifests, normalized JSON, BenchmarkDotNet exports, Census JSON, frame CSVs and frame summaries are under `artifacts/baseline-2026-12-01-f6296d11/`.

The superseded preflight reports and logs are under `artifacts/baseline-2026-12-01-ae4501a9/`.
