# Benchmark history

## Baseline era — 2026-12-01

The fixed comparison reference is [BASELINE_REPORT.md](../BASELINE_REPORT.md).
Its measurements are retained unchanged; this history starts with no candidate entries.

| Baseline field | Value |
| --- | --- |
| Baseline ID | `2026-12-01-f6296d11` |
| Measured engine SHA | `f6296d11ced250266f7700a1c4e933213d9aca44` |
| Original baseline documentation commit | `c750d0e50e050614b9382d1aee08c9cd78323208` |
| Baseline tag | Not created; use the exact measured SHA |
| Harness epoch commit | `f6296d11ced250266f7700a1c4e933213d9aca44` |
| Harness tree | `5C6C3450C901C6692EF89FA049D5CB67A198A7003AA8BCEAEA4303087AA8C707` |
| Machine | AMD Ryzen 9 7900X + NVIDIA GeForce RTX 5070 Ti |
| Driver / OS | NVIDIA 610.62 / Windows 11 (10.0.26200.9457/25H2/2025Update/HudsonValley2) |
| SDK / runtime | 10.0.103 / .NET 10.0.3 |
| Frame workload | 36 horizontal / 10 vertical; checkerboard fly-sweep; 800 × 600; MSAA 2; VSync off; 500 FPS cap; 30 seconds; five baseline repeats |
| Tier A status | 57 recorded scenarios; requestor-coalescing/diagonal-burst and requestor-cold/origin indeterminate due to noise |
| Tier B status | Valid Census for spawn, surface and deep |
| Tier C status | Valid recorded Measure baseline; reference profile empty, performance gate pending |
| Previous history | [Complete history archived at this reset](benchmark-history/archive/2026-12-01-pre-baseline-review.md) |
| Earlier archive | [Pre-unified history](benchmark-history/archive/2026-11-26-pre-unified.md) |

The prior history is preserved byte-for-byte, including its original relative links
and historical verdicts. Its earlier archive link resolves from the old `docs/`
location; use the direct earlier-archive link above when browsing it here.

## Cumulative baseline against current

No cumulative candidate comparison against the fixed reference has been established.
The immediate-parent experiments below do not establish cumulative drift or a
passing reference gate. Baseline values and per-repeat data are in the fixed report;
the machine-readable evidence remains under ignored `artifacts/`.

| Tier / scope | Baseline SHA | Current SHA | Change | Verdict |
| --- | --- | --- | --- | --- |
| A / 57 recorded scenarios | `f6296d11` | — | — | Pending candidate |
| A / two requestor scenarios | `f6296d11` | — | — | Baseline indeterminate due to noise. See [observed timing ranges](../BASELINE_REPORT.md#observed-requestor-timing-ranges). |
| B / spawn, surface, deep | `f6296d11` | — | — | Pending candidate |
| C / 36/10 frame and GPU timings | `f6296d11` | — | — | Reference profile and candidate pending |

Re-measure against the fixed baseline at milestones. Never sum entry percentages.
Review a reset after 10 accepted entries or 20% cumulative change in a normal
scenario. Incompatible harness/environment changes require fresh matching evidence;
mark new workload rows `since <SHA>` and preserve this era's identity.

## Branch result review

Before saving an entry, complete the [baseline review checklist](../BASELINE_REPORT.md#review-before-recording-branch-results)
and follow [benchmarking.md](benchmarking.md). Generate entries with `bench record`
from comparator reports; retain full raw evidence under ignored `artifacts/`.

Each entry must identify the baseline ID, exact measured SHAs, change and rationale,
harness/environment compatibility, required tiers, test counts, comparator verdicts,
and decision/limitations. Clearly separate immediate branch deltas from cumulative
baseline deltas. A new branch inherits this reference; it does not reset the baseline.

## Changes since baseline

No candidate entries yet. Insert reviewed generated entries here, newest first.

## Diagnostic follow-ups

### Shadows of block models — 2026-12-31

In the cloud on a software renderer (llvmpipe) that traces rays in software, far terrain off, frame cap 30 (never reached),
F3 display, two runs each, given as a range. A real card has not been measured.

| View | GPU per frame, before → after | of it shadow setup | CPU per frame |
| --- | ---: | ---: | ---: |
| Field of 128 x 64 blocks fills the screen | 572-585 → 719-774 ms | 13-14 → 52-93 ms | 10-21 → 9 ms |
| Garden in front of that field | 340-445 → 475-499 ms | 11-12 → 37-38 ms | 8-12 → 9-10 ms |

The setup grows with the number of blocks that are models, so only the nearest 4,096 cast shadows. With 8,192 the first view took
1,022-1,060 ms.


### Crops as 3D models — 2026-12-31

Measured in the cloud on a software renderer (llvmpipe), without ray tracing, frame cap 30 (never reached), GPU and CPU
times of the F3 display, one run each. These show the direction, not what a graphics card needs; a real card has not been measured.

| View | Terrain GPU, before → after | CPU per frame, before → after |
| --- | ---: | ---: |
| Field of 128 x 64 blocks fills the screen (worst case) | 118 → 427 ms | 7.3 → 9.6 ms |
| Garden in front of that field | 100 → 329 ms | 7.7 → 9.6 ms |

A chunk with 256 ripe plants on dirt: mesh 86 us without plants, 104 to 223 us with them; 496 to 756 KB of graphics
memory instead of a few dozen. Chunks without models are unchanged. Leaving the details out beyond 16 blocks and few quads far away cut the worst
case from 934 ms (all quads, up to 40 blocks, measured beside another run).


### Packed vertex-pulling GPU median at 24/10 — 2026-12-01

The [archived vertex-pulling comparison](benchmark-history/archive/2026-12-01-pre-baseline-review.md#packed-face-vertex-pulling--2026-12-01)
reported an 18.55% increase in GPU p50. The rerun used the same checkerboard
fly-sweep at 24 horizontal / 10 vertical, 800 × 600, MSAA 2, VSync off, a
500 FPS cap and 30 measured seconds per repeat. The fixed baseline uses 36/10.
The rerun used the RTX 5070 Ti, NVIDIA 610.62, .NET 10.0.3 and SDK 10.0.103.

| Renderer and measured revision | Repeats | GPU p50 median (range), ms | GPU p95, ms | GPU p99, ms | Median peak working set |
| --- | ---: | ---: | ---: | ---: | ---: |
| Legacy indexed mesh, `3f74384ca9134c4618b71aae6525d3cf6b72eba3` | 5 | 0.650976 (0.650464–0.659168) | 4.498888 | 7.809565 | 14.33 GB |
| Packed faces with `DrawArrays`, `b21dac7bb652cf3bd6eedcc060520a57e1858cd9` | 3 | 0.767296 (0.766976–0.769104) | 1.021109 | 2.649628 | 1.76 GB |

Packed-face GPU p50 rose 17.87%. The median of one-second GPU p50s showed a
similar gap (0.650472 → 0.767264 ms), with each second weighted equally.
All eight interleaved runs were valid, with a GPU result for each frame,
healthy updates, comparable streaming counts, and median draw coverage of
2.97% for both renderers. The legacy process reached 14.37 GB against the
16.72 GB watchdog. The working-set gap leaves memory pressure as a possible
contributor to the legacy tails.

The Tier C comparator returned indeterminate (exit 3). The harness hashes
differ, the reference fingerprint is unset, and legacy GPU p95 repeat spread
was 29.90%. Frame p50 was cap-limited. Release suites passed 663/663 on legacy
and 666/666 on packed pulling. Comparator controls passed 4/4. Raw sweeps,
frame CSVs and comparisons are under `artifacts/gpu-p50-remeasure/`.

#### Shared-quad-index experiment

The repeatable median increase triggered a single trial in an isolated checkout.
Revision `6350a0db125d962b23bc31f198c33749e80b34b7` pulls eight-byte faces
with `DrawElements` and one shared 576 KiB static index buffer per game session.
The quad pattern is 0, 1, 2, 0, 2, 3. The shader uses four vertex IDs per face
and rotates the corners for the AO-selected diagonal.

| Renderer | Repeats | GPU p50 median (range), ms | GPU p95, ms | GPU p99, ms | Median peak working set |
| --- | ---: | ---: | ---: | ---: | ---: |
| `DrawArrays` with two additional interleaved controls | 5 | 0.769104 (0.766976–0.775136) | 1.023387 | 2.649628 | 1.76 GB |
| `DrawElements` with shared quad indices | 3 | 0.603232 (0.599760–0.606576) | 0.852448 | 2.689954 | 1.82 GB |

The indexed prototype reduced GPU p50 by 21.57% against the five array-draw
controls and by 7.33% against the legacy renderer. All repeats produced complete
GPU timing samples and comparable coverage and streaming work. The result
supports the reuse hypothesis. The trial also changes shader corner addressing,
and vertex-shader invocation counts are unavailable.

The prototype passed 666/666 Release tests, and all 24 framebuffer captures
matched the array-draw path across three LODs, including after SSBO buffer reuse.
The Tier C comparator returned indeterminate (exit 3). The harness hash includes
the game-state file updated to release the shared buffer, and the reference
fingerprint is unset. The patch and raw reports are retained locally under
`artifacts/gpu-p50-remeasure/` for review.

### Shader uniform location cache — 2026-12-01

Cached uniform locations, including misses, for the lifetime of each linked
shader program in `a1a33f1dd95eb8e9769486cbb360c243aa336cbf`. A native-call probe
compared the cache with `b21dac7bb652cf3bd6eedcc060520a57e1858cd9` on the RTX
5070 Ti. Across 24 terrain draws, `glGetUniformLocation` calls for each of
`uModel`, `uView`, `uProjection` and `uTexture` fell from 24 to 1. All 24
framebuffer captures matched byte-for-byte. A second linked program resolved its
own `uModel` location and cached an absent uniform across all five setters.
The required setters threw the expected exception and the optional setters
skipped the absent uniform.

The Release suite passed 666/666, comparator controls passed 4/4, and all 59
headless CPU Smoke cases completed. The 24/10 checkerboard GPU Smoke passed at a
500 FPS cap, with GPU timing for all 2,447 frames. Raw evidence is under
`artifacts/uniform-location-cache/`.

#### Frame timing versus shared quad indices

The cached `DrawArrays` revision `a1a33f1dd95eb8e9769486cbb360c243aa336cbf`
ran three 30-second Measure repeats on the same RTX 5070 Ti and checkerboard
fly-sweep as the shared-index trial. The runs used 800 × 600, MSAA 2, VSync off,
and a 500 FPS cap. The 24/10 comparison uses the saved array and indexed
runs from that trial. Each cell is a median across repeats.

| Renderer, 24/10 | Repeats | Frame p50, ms | Frame p95, ms | Frame p99, ms | CPU render p95, ms | GPU p50, ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `DrawArrays` | 5 | 2.000 | 2.188 | 3.845 | 1.630 | 0.769 |
| Shared quad indices | 3 | 2.000 | 2.239 | 3.857 | 1.691 | 0.603 |
| `DrawArrays` with uniform cache | 3 | 2.000 | 2.143 | 3.492 | 1.418 | 0.770 |

At 24/10, the 500 FPS cap limited frame p50 in every run. With caching, frame
p99 was 9.20% below the array control and 9.48% below shared indices. CPU
render p95 was 12.97% and 16.12% lower, respectively. All 11 repeats were valid,
with complete GPU samples, matching environment fingerprints, and comparable
streaming and draw coverage. The GPU elapsed median was lowest with shared
indices. Both Tier C comparisons returned indeterminate (exit 3).

The 36/10 comparison collected fresh batches for all three renderers under the
same environment fingerprint. Every retained repeat had a frame p50 above the
cap-limited threshold. The 500 FPS cap and the memory watchdog stayed enabled.

| Renderer, 36/10 | Repeats | Frame p50, ms | Frame p95, ms | Frame p99, ms | CPU render p95, ms | GPU p50, ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `DrawArrays` | 5 | 2.641 | 4.781 | 6.139 | 4.587 | 0.975 |
| Shared quad indices | 3 | 2.717 | 5.015 | 6.374 | 4.811 | 0.739 |
| `DrawArrays` with uniform cache | 3 | 2.454 | 4.294 | 5.776 | 4.098 | 0.976 |

At 36/10, the cached path had a 7.09% lower frame p50 than the array control and
a 9.69% lower frame p50 than shared indices. Every cached repeat had a lower
frame p50 than every control and indexed repeat. CPU render p95 was 10.66%
and 14.82% lower, respectively. Shared indices had the lowest GPU elapsed
median. GPU p50 differed by 0.18% between the two array paths.

The 11 retained runs had comparable streaming and draw coverage, healthy
updates, and complete GPU timing samples. The benchmark parent rejected one
uncached array run when it tried to sample the exited child. A fresh batch
supplied the remaining two valid repeats. The formal Tier C comparisons
returned indeterminate (exit 3). The reference fingerprint is unset, the
indexed build has a different harness hash, and cache frame p95/p99 repeat
spread exceeded 5% at 36/10. The raw sweeps, comparison reports, and per-repeat
summaries are under `artifacts/uniform-location-cache/`.

### Dense resident mesh snapshot — 2026-12-01

The renderer in `a0f1d01b00c431fe179ccf3256796c43325675c2` scans a contiguous
snapshot of resident meshes. The chunk provider maintains the dense list on
accepted uploads and unloads, with swap-removal. The renderer reuses the
snapshot between membership changes and finishes drawing before retired meshes
are disposed. The control `a1a33f1dd95eb8e9769486cbb360c243aa336cbf` already
includes the uniform-location cache.

An isolated CPU scan used the 36/10 selection shape with 54,121 resident
entries and the same empty-mesh and frustum checks in both paths. Each path
found 1,240 visible entries. Median scan time across nine rounds of 150 passes
was 1.100 ms for the dictionary and 0.142 ms for the snapshot. Forcing a fresh
snapshot before every scan measured 0.148 ms, including the snapshot copy.
The forced-refresh timer started after replacement publication.

The real-game comparison used the 36/10 checkerboard fly-sweep, 800 × 600,
MSAA 2, VSync off, and a 500 FPS cap. The five 30-second control repeats
include three saved uniform-cache runs and two fresh runs. The candidate had
three fresh repeats. Streaming counts, draw coverage, and the machine
fingerprint matched within the benchmark's comparison tolerances. All retained
repeats were valid with a GPU timing result for every frame.

| Metric | Dictionary | Snapshot | Observed change |
| --- | ---: | ---: | ---: |
| Frame p50 | 2.454 ms | 1.999 ms | Snapshot cap-limited |
| Frame p95 | 4.294 ms | 2.544 ms | -40.75% |
| Frame p99 | 5.801 ms | 4.261 ms | -26.55% |
| CPU render p95 | 4.098 ms | 2.067 ms | -49.56% |
| GPU elapsed p50 | 0.976 ms | 1.115 ms | +14.25% |
| GPU elapsed p95 | 1.236 ms | 1.410 ms | +14.05% |
| GPU elapsed p99 | 5.242 ms | 3.292 ms | -37.20% |

The 24/10 GPU Smoke passed. Both builds completed 40/10 Smoke with healthy
updates, and the candidate still reached the frame cap. The frame comparator
returned indeterminate (exit 3). The reference fingerprint is unset, the
harness hash changed, the control frame tails exceeded the 5% repeat-spread
threshold, and the candidate frame median was cap-limited. The GPU elapsed
increase is observed in this run and its cause remains undetermined.

Release tests passed 667/667, comparator controls passed 4/4, and all 59
headless CPU Smoke cases completed. Raw sweeps, isolated scan measurements,
and reports are under `artifacts/render-snapshot/`.

### Front-to-back chunk ordering — 2026-12-01

The renderer in `d8b2f2cf84fdd393fd9af2ff6ede8632304081b5` reuses a list of
visible chunks and orders them by the nearest depth of their LOD-scaled bounds
along the camera's view direction. Equal depths keep their snapshot order.
The control was the unsorted snapshot in `a0f1d01b00c431fe179ccf3256796c43325675c2`.

The 36/10 checkerboard fly-sweep used 800 × 600, MSAA 2, VSync off, and a
500 FPS cap. The five 30-second control repeats comprise three saved snapshot
runs and two fresh runs interleaved with the three candidate repeats. All
retained runs had complete GPU samples, healthy updates, matching environment
fingerprints, and comparable streaming and draw coverage. Values are medians
across repeats.

| Metric | Unsorted snapshot | Front-to-back | Observed change |
| --- | ---: | ---: | ---: |
| Frame p50 | 1.999 ms | 2.000 ms | Both cap-limited |
| Frame p95 | 2.544 ms | 2.520 ms | -0.93% |
| Frame p99 | 4.252 ms | 4.140 ms | -2.65% |
| CPU render p95 | 2.067 ms | 2.039 ms | -1.37% |
| GPU elapsed p50 | 1.115 ms | 0.945 ms | -15.28% |
| GPU elapsed p95 | 1.410 ms | 1.193 ms | -15.38% |
| GPU elapsed p99 | 3.255 ms | 3.234 ms | -0.65% |

GPU p50 ranged from 0.943 to 0.945 ms with sorting and from 1.112 to 1.126 ms
in the control. The CPU render p95 ranges overlapped. The GPU timer covers
the whole render scope, and the runs collected no fragment invocation
counters. The 24/10 and 40/10 GPU Smoke runs were valid, and
the sorted path also reached the median frame cap at 40/10. The formal Tier C
comparison returned indeterminate (exit 3). The renderer change updates the
harness hash, the reference fingerprint is unset, and frame p50 was cap-limited.

Release tests passed 668/668, comparator controls passed 4/4, and all 59
headless CPU Smoke cases completed. All 24 framebuffer captures matched
across three LODs and eight camera poses. Raw frame runs, renderer replays,
and comparison reports are under
`artifacts/front-to-back/`.

## 2026-12-02 — Paged SSBO residency and indirect terrain submission

Implemented shared page allocation and per-slab non-indexed multi-draw submission.
The selected defaults are **128 MiB slabs and 512 faces/page (4 KiB)**. The 128 MiB
slab result was measurably better than 64 MiB on this workload; the condition for
keeping 64 MiB on a noise-level difference was not met. Page size remains a
balanced default, not a demonstrated optimum for all terrain or GPUs.

### Implementation and validation

- `MeshPageAllocator` is pure Core code: fixed page free lists, fullest-slab-first
  allocation, noncontiguous runs, atomic capacity failure, and three-second empty
  slab retirement. Chunk replacements allocate/upload first; provider acceptance
  swaps handles and old pages retire after drawing. CPU face lists remain pooled.
- `GlMeshSlab` owns face and indirect buffers; `GlChunkMesh` owns page runs and a
  persistent chunk slot. `ChunkCommandList` stages reusable CPU commands separately
  from allocation and GL submission. Adjacent allocated pages coalesce into runs.
  Commands are **16 bytes**, the four-uint `DrawArraysIndirect` layout, rather than
  the 20-byte indexed layout. Each slab allocates command capacity for every page.
- The 32-byte chunk-slot SSBO stores translation and LOD scale; it is updated on
  upload/unload and copied when capacity grows. `uModel` and per-chunk GL buffers,
  VAOs, buffer pooling, and draw calls are removed. A single shared VAO remains.
  The shader reconstructs the model matrix to retain the previous floating-point
  evaluation order: simplifying it to a world-position expression produced small
  rasterization differences and was corrected before the measured candidate.
- Commands retain front-to-back chunk order within a slab. Slabs themselves are
  ordered by their nearest visible chunk. Grouping by slab cannot preserve the
  complete global order, and this is not GPU culling or indirect-count submission.
- The initial attempt reused the old **one-eighth idle-cache fraction as a total
  residency cap**. Its 36/10 Smoke run stalled at 1.75 GiB, deferred uploads, and
  failed warm-up. It is retained under `candidate-smoke36`, not performance evidence.
  The final, distinct residency budget is one quarter of free-plus-owned GPU memory,
  including command capacity and chunk metadata. Unknown telemetry uses 256 MiB.
  Budget reductions block growth without evicting live meshes; exhausted capacity
  defers uploads while retaining CPU data and the previous resident mesh. This is a
  policy change, not a claim that the old idle-cache budget bounded active residency.
- Baseline Release tests: **671/671**. Final Release tests: **672/672**. Tests include
  randomized allocation/free ownership, fragmentation, capacity failure, retirement,
  replacement lifetime, command offsets/partial pages, ordering, and GPU structure
  layout. Comparator controls passed **4/4**.
- **48/48 actual-renderer framebuffer captures were byte-identical** to the earlier
  front-to-back renderer: eight views at each of three LODs, both selected defaults
  and forced 64 KiB slabs/128-face pages. The replay also exercised remeshing,
  explicit capacity exhaustion/retry, and delayed slab deletion/recreation; no GL
  errors occurred. The default 24/10 and revised-budget 36/10 Smoke checks were valid.

### Tier C — fresh heavy-workload comparison

Baseline: `3f0d6060be24e14813c265d27a90a829d5d5b234` (front-to-back renderer
`d8b2f2cf84fdd393fd9af2ff6ede8632304081b5` plus the new allocator workload/tests,
before renderer integration). Final candidate:
`e757be716cda8769403b686fc4ca18c2d33bb57e`. Both were clean isolated revisions.
The main working tree retains the implementation without committing unrelated work.

Five fresh baseline repeats and five final candidate repeats, 30 seconds each:
36 horizontal / 10 vertical, checkerboard fly-sweep, 800×600, MSAA 2, VSync off,
**500 FPS maximum**. Same Ryzen 9 7900X, RTX 5070 Ti, NVIDIA 610.62, Windows
10.0.26200, SDK 10.0.103 and runtime 10.0.3. Environment fingerprint:
`6B0F0BCA50BA9BCBFD53F43627C97F7BA30EA02855B730AD23597973A2C5BFF6`.
Values below are medians of repeat percentiles, not pooled frame samples.

| Metric | Baseline | Final | Change |
| --- | ---: | ---: | ---: |
| Frame p50 | 2.000 ms | 1.999 ms | Cap-limited |
| Frame p95 | 2.513 ms | 2.140 ms | −14.86% |
| Frame p99 | 4.227 ms | 3.702 ms | −12.43% |
| CPU render p95 | 2.041 ms | 1.199 ms | −41.27% |
| GPU elapsed p50 | 0.946144 ms | 1.021024 ms | **+7.91%** |
| GPU elapsed p95 | 1.195 ms | 1.283 ms | +7.37% |
| GPU elapsed p99 | 3.223 ms | 2.221 ms | −31.09% |

GPU median is a repeatable regression: repeat medians were 0.942288–0.948160 ms
before and 1.019680–1.024768 ms after. This is a CPU/submission and typical-tail
tradeoff, **not an across-the-board GPU speedup**. The query includes clear,
uploads, submission gaps, drawing, and retirement; these data do not isolate buffer
churn as the cause of the tail change or shader/overdraw cost as the median cause.

All runs were valid, with complete GPU query samples, healthy update counts and
comparable meshing/upload throughput and resident/drawn coverage. However, the first
final repeat had a **500.075 ms maximum frame interval**, a 492.673 ms maximum update
gap, and about 4.26 GiB peak process memory. Its frame p99 was 6.073 ms, versus
3.569–3.740 ms for the other four repeats. Two additional repeats were collected to
investigate and **all five were retained**. GPU p99 ranged 2.204–2.571 ms, exceeding
the 5% repeat-spread rule. The interruption's cause is unresolved; short GPU samples
coincided with several long frame intervals. Do not describe the candidate as
eliminating hitches. The baseline process peaked around 3.38–3.40 GiB, well below
the 16.7 GB watchdog, unlike the much older memory-pressure-confounded baseline.

Shutdown counters across the five candidate processes recorded **1,200,266 terrain
API draw calls for 72,516,624 submitted chunks**: **98.34% fewer API calls** than one
per submitted chunk. There were 79,143,044 page-run commands (1.091/chunk). These
counters include warm-up, unlike the measured frame percentiles. Peak face slab
reservation was 2.25 GiB; command/metadata storage is additional and budgeted.

Formal frame/GPU comparator result: **indeterminate (exit 3)**. Renderer integration
changes the harness tree, the reference fingerprint is still unset, frames remain
cap-limited, and candidate tails exceed the repeat-spread threshold. **Tier C
performance gate pending; no FPS gain is established.** This immediate-parent
comparison does not reset or replace the fixed cumulative baseline.

### Slab and page sweeps

Each row below used three clean, tested, 30-second 36/10 repeats and the same cap.
These tuning revisions used allocation-order slab submission, before the final
nearest-visible-slab ordering. All were valid, with no deferred uploads.

| Slab MiB | Faces/page | GPU p50 ms | CPU render p95 ms | Measured revision |
| ---: | ---: | ---: | ---: | --- |
| 32 | 512 | 1.309168 | 1.230940 | `c13e2d5d01dd15eea0f380f7fa60be36c084be11` |
| 64 | 512 | 1.153984 | 1.219190 | `e5f615eaa97e95e231f87e7a7242e87694c3a003` |
| 128 | 512 | 1.067488 | 1.211400 | `167202101da199923af7a3ef60d0b9875e8c95e9` |
| 64 | 128 | 1.149696 | 1.231500 | `d353e195acd3ea0bcbe818bb3711fc6a17871d1a` |
| 64 | 256 | 1.149696 | 1.231220 | `edb8e4a35d4bd15dd1d92c9d414093a608c13332` |
| 64 | 1024 | 1.149664 | 1.202875 | `2c0950cc078287da09ec4aee5e936ae4bd5f9a6c` |
| 64 | 2048 | 1.148560 | 1.209380 | `b125daf707fefe1d97e185039ebf59c46d6dc0ee` |
| 64 | 512, repeated last | 1.145216 | 1.207170 | `d046016dc00c5e4b4f60fcb5daf9e0ccf3af2ac0` |

The repeated control's GPU median changed −0.76%, much smaller than the slab-size
separation. Selecting 128 MiB reduced GPU p50 by 7.50% against the initial 64 MiB
case. Nearest-visible-slab ordering then reduced it by another 4.35%, to 1.021024 ms.
The final candidate keeps 512-face pages. The page sweep was at 64 MiB, not a full
factorial search at all slab sizes. Checkerboard geometry mostly fills pages exactly:
observed peak padding ranged from 768 bytes at 128 faces/page to 46,848 bytes at 2048,
with 9,984 bytes at 512, across these tuning runs. Coalescing adjacent pages also
keeps command counts close to chunk counts. Broader terrain/fragmentation workloads
may favor a different page size; do not generalize this narrow GPU result.

Raw logs, exact sources, framebuffer replays, failed experiments, per-repeat CSVs,
size sweeps, aggregate provenance, and comparison reports are retained under
`artifacts/paged-ssbo/`.

### Tier A — mixed-size allocator churn

Added `mesh-pages/churn-{128,256,512,1024,2048}` before renderer integration, with
stable contracts and independent expected total face count. Each operation uploads
256 differently sized allocations, remeshes them in even/odd order by allocating
replacements before freeing old pages, and then frees every allocation. Slabs are
warmed; the allocator-only fixture uses 64 MiB slabs and an eight-slab limit.
The unit is **one complete 256-chunk upload/remesh/unload cycle**, not one chunk.

Both the pre-integration revision `3f0d6060be24e14813c265d27a90a829d5d5b234` and
final `e757be716cda8769403b686fc4ca18c2d33bb57e` passed their full Release suites
before clean Measure runs. All five cases completed on both revisions. CPU
comparison returned **indeterminate (exit 3)** because the harness trees differ;
all per-case timing changes were within the practical drift/uncertainty budget.
This adds a useful allocator baseline, not a speedup claim against the removed GL
buffer pool, which cannot be timed by this headless workload.

| Faces/page | Baseline mean/cycle | Final mean/cycle | Final managed allocation/cycle | Calculated mean last-page padding/allocation |
| ---: | ---: | ---: | ---: | ---: |
| 128 | 88.89 µs | 86.39 µs | 512.71 KiB | 508 B |
| 256 | 49.38 µs | 49.25 µs | 278.48 KiB | 1,020 B |
| 512 | 31.21 µs | 31.22 µs | 161.01 KiB | 1,980 B |
| 1024 | 21.80 µs | 21.92 µs | 111.38 KiB | 4,044 B |
| 2048 | 17.68 µs | 18.00 µs | 103.68 KiB | 8,172 B |

Padding is calculated from the exact 512 allocation sizes in the fixture, using
`(ceil(faces/pageFaces) * pageFaces - faces) * 8`; it is not measured VRAM or a
universal terrain average. Managed bytes include page-run ownership bookkeeping;
GPU slab bytes are excluded. The 512-face choice avoids the much higher small-page
bookkeeping cost without doubling/quadrupling typical partial-page waste for an
unproven game-level benefit. All **64 CPU Smoke cases** also completed on the final
revision. Raw BDN reports and comparison evidence remain under
`artifacts/paged-ssbo/allocator-{baseline,final}` and `allocator-comparison.*`.

## Workload change — terrain v3, noise v2 (2026-12-08)

The default world graph changed in `fb4e63d` and now treats negative density as solid.
The frozen benchmark graph (`WorkloadCatalog.NodeTree`) now uses that graph, the
surface fixtures moved to chunk Y -1 (seed 1) and -2 (seed 42), and the dirt rule
uses the gradient-based surface distance. `terrain/*` is contract version 3 and
`noise/*` version 2, so their input fingerprints no longer match the baseline and
comparisons against `2026-12-01-f6296d11` are rejected for those families. Other
families are unaffected. A new terrain/noise baseline needs a measured run on the
reference machine; none was recorded here.

## Content change — tree blocks (2026-12-08)

`core:tree_log` and `core:tree_leaves` plus three textures were added. Their names sort
after the existing blocks and textures, so existing block IDs and texture layers are
unchanged, but the content hashes in the workload identity change for every
native-dependent family. Benchmark settings set `Trees = false`, so generated terrain
for the workloads is unchanged.

## Content change — water (2026-12-08)

`core:water` and its texture were added (names sort after existing content; IDs and
layers unchanged). Benchmark and frame-benchmark settings set `Water = false`, so
workload terrain is unchanged; content hashes in workload identities change again.
Raycasters built without a registry (the raycast benchmark) keep the old solid test.

## Mesh uploads through a persistent staging ring (2026-12-08)

Uploads now copy into a persistently mapped ring and move data into the slabs with
`glCopyBufferSubData` instead of `glBufferSubData` straight into slabs that in-flight
draws read. The target is driver synchronization on real GPUs, which the cloud
container cannot measure: it only has Mesa llvmpipe (software GL, where both paths are
CPU memory copies). Frame-benchmark Smoke runs there (render distance 16, 10 s, one
repeat, graphics-thread time inside `UploadToGpu`) showed no regression: terrain world
about 5.0 µs per chunk with the ring vs 4.8 µs with `EDWINCRAFT_MESH_UPLOAD=subdata`
(about 25k uploads each), checkerboard world 87 µs vs 122 µs (8192 large meshes, slab
creation included). These are Smoke numbers, not a performance claim; compare both
modes on the reference GPU with the "Upload µs per chunk" overlay line.

## 2026-12-13 — Bitmask LOD0 mesher prototype (exploratory, cloud container)

Revision `c82b092ba1` (branch `claude/project-thread-uvgbx5`), `cpu run --case 'meshing/*' --case 'bitmaskmeshing/*'`,
Measure job, Intel Xeon 2.30 GHz (4 cores, cloud VM), .NET 10.0.16. Same fixtures and identical output (see
`BitmaskMeshingTests`); only the ratio is meaningful on this machine, not a gated performance claim.

| Fixture | `mesh/*` (Lod0Mesher) | `mesh-bitmask/*` | Ratio |
| --- | ---: | ---: | ---: |
| frozen-terrain | 20.6 µs | 7.8 µs | 2.6× |
| occluded-solid | 16.5 µs | 5.2 µs | 3.2× |
| exposed-solid | 71.8 µs | 33.9 µs | 2.1× |
| floor | 41.8 µs | 23.6 µs | 1.8× |
| checkerboard | 290.5 µs | 173.8 µs | 1.7× |
| allocated-air | 2.3 µs | 2.5 µs | ~1× |
| null-air | 0.11 µs | 0.13 µs | ~1× |

Needs confirmation on the reference machine before replacing `Lod0Mesher` (docs/lod-octree-plan.md, phase 1b).

## 2026-12-15 — Bitmask meshing, flat node array, GPU culling and Hi-Z

Ryzen 9 7900X, RTX 5070 Ti (driver 610.88), Windows 11, .NET SDK 10.0.103. **Tier C performance gate pending:** the
reference profile has no fingerprint yet, so these are measurements on the owner's PC, not a gated claim. Raw output
was kept outside the repository.

### CPU meshing (`cpu run --mode Measure`, medians)

| Fixture (`mesh/*`) | Before (`c1b9b09`) | After (`13b7595`) | Ratio |
| --- | ---: | ---: | ---: |
| frozen-terrain | 15.78 µs | 5.12 µs | 3.1× |
| occluded-solid | 12.40 µs | 3.61 µs | 3.4× |
| exposed-solid | 63.94 µs | 12.49 µs | 5.1× |
| floor | 37.53 µs | 8.03 µs | 4.7× |
| checkerboard | 227.99 µs | 64.65 µs | 3.5× |
| allocated-air | 1.49 µs | 1.71 µs | 0.9× |
| null-air | 0.030 µs | 0.026 µs | ~1× |

LOD1 and LOD2 frozen-terrain take 3.2 µs after the change; their old value was not measured.

### Landscape flight (`--world landscape --render-distance 20 --vertical-distance 15 --mode Measure`, 30 s × 5, 500 FPS cap)

Medians of the repeats, all valid, clean revisions. `0ec51c4` is the new mesher, `842747f` adds GPU culling,
`13b7595` adds Hi-Z.

| | `73ef2d8` before | `0ec51c4` directions off | `0ec51c4` directions on | `842747f` CPU path | `842747f` GPU culling | `13b7595` Hi-Z off | `13b7595` Hi-Z on |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Render CPU p50 (ms) | 1.612 | 1.654 | 1.642 | 1.630 | 0.005 | 0.015 | 0.017 |
| Render CPU p95 (ms) | 2.283 | 2.337 | 2.314 | 2.292 | 0.109 | 0.117 | 0.121 |
| GPU p50 (ms) | 0.390 | 0.393 | 0.383 | 0.381 | 0.422 | 0.424 | 0.424 |
| GPU p95 (ms) | 1.997 | 2.018 | 2.016 | 2.020 | 0.705 | 0.576 | 0.566 |
| Frame p99 (ms) | 4.978 | 4.913 | 4.856 | 4.911 | 3.380 | 3.328 | 3.346 |
| Draw commands | 3661 | 3669 | 4141 | 4127 | 4141 | 4125 | 2798 |
| Faces (million) | 3.65 | 3.65 | 3.48 | 3.48 | 3.48 | 3.48 | 2.18 |

Frame p50 sits at the cap (2.0 ms) everywhere and says nothing. Render CPU covers the graphics thread; driver threads
are not in it.

### Exploratory runs (patched builds of `13b7595`, Smoke, 15 s × 3)

| | CPU path | GPU culling | GPU culling + Hi-Z |
| --- | ---: | ---: | ---: |
| No practical cap (5000 FPS), height 150: frame p50 / p99 (ms) | 1.792 / 4.868 | 0.441 / 0.898 | 0.348 / 0.797 |
| Same, GPU p50 (ms) | 0.372 | 0.413 | 0.326 |
| Height 60, 500 FPS cap: GPU p50 (ms) | 0.404 | 0.467 | 0.357 |
| Height 60: faces (million) | 3.35 | 3.35 | 1.36 |

One of the three height-60 Hi-Z repeats has no summary, because the launcher read the memory use of a process that had
just ended (fixed afterwards); that column uses two repeats.

### Findings

- The per-chunk loop on the CPU limited the frame rate, not the GPU. Moving it into `cull.comp` is the large gain.
- The median GPU time rises by about 0.04 ms without Hi-Z: the culling pass itself, and draws are no longer sorted
  front to back. Hi-Z wins it back near the ground and without the cap, and is neutral in the capped high flight.
- Direction culling saves only 5 % of the faces, because about 90 % of them belong to smooth far terrain, which is not
  grouped by direction yet.

### Correctness checks on the GPU

- The draw lists of `cull.comp` and the CPU path were identical (nodes and faces per level) in every sampled frame of
  a flight, also on wrap-around worlds with map sizes 60 and 100. This found a real error: GLSL leaves `%` undefined
  for negative operands.
- Depth with and without occlusion culling was compared within the same moving frame: 388 samples at heights 150, 60
  and 20 and 267 with the PS1 look, no differing pixel.
- CPU path against GPU culling at a fixed camera: 77 of 2,073,600 pixels differ in color; with and without Hi-Z 59 do.
  The depth comparison shows no missing surface, so these are most likely ties at equal depth that the draw order decides.

## 2026-12-16 — GPU-requested LOD octree, view distance up to 8 km

Phases 1 and 4 of [lod-octree-plan.md](lod-octree-plan.md): `lod.comp` chooses the nodes by screen error and requests
missing ones; the fixed rings are gone. Candidate: the working tree this entry is committed with; parent `9ed56af`.
Same machine as the baseline. **Tier C performance gate pending**: these are exploratory Smoke runs of patched builds
(benchmark cap raised to 5000 FPS), not a gate verdict. Landscape world, render distance 20/15, flight at height 150,
15 s × 3 repeats, medians. The parent was measured before and after the candidates.

| | Parent, about 2.5 km | Octree, 2,560 blocks | Octree, 8,192 blocks |
| --- | ---: | ---: | ---: |
| Frame p50 (ms) | 0.347 / 0.348 | 0.428 | 0.542 |
| Frame p99 (ms) | 0.814 / 0.805 | 0.932 | 1.145 |
| GPU p50 (ms) | 0.326 / 0.326 | 0.402 | 0.516 |
| Render CPU p50 (ms) | 0.083 / 0.083 | 0.098 | 0.107 |
| Draw commands | 2052 / 2047 | 1998 | 2539 |
| Faces (million) | 1.64 / 1.64 | 1.54 | 2.64 |
| Reserved mesh memory, peak (GiB) | 0.375 | 0.5 | 1.125 |

The parent's world had map size 500, the candidate's 600, so that 8 km fit. The terrain near the flight is the same.

### Loading (single runs, 24 threads, 8,192 blocks)

| | First version | Final |
| --- | ---: | ---: |
| Everything loaded after the start (s) | 22.3 | 6.8 |
| Working set afterwards (GB) | 1.5 | 0.7 |

About 122,000 far nodes. The first version shared the mesh RAM limit with LOD0 and got 100 far meshes per 60 Hz update
at most, with under four cores busy. Far meshes now have their own limit and drop their CPU copy after the upload.
Flights at 32 and 100 blocks/s (the slider's maximum) kept at most a few hundred nodes loading. At 300 blocks/s the far levels
fall behind: after 19 s nodes had dropped from 132,000 to 28,000, the coarsest level included.

### Findings

- The octree costs about 0.08 ms GPU time at the old view distance. Where it goes was not measured separately; the tree
  walk is the new work. Reaching 3.2 times as far costs another 0.11 ms.
- The world has terrain up to 8 km high, so nodes above the player are many (about a third are above 1 km).

### Correctness checks on the GPU

- GPU against the CPU twin with a still camera, at heights 150 and 1400 and on planets of map size 60, 100 and 512. In
  the scene whose difference was mapped (height 150), the pixels that differ are animated water plus a few isolated
  ones; land is equal. In all five scenes at most 0.1 % of the pixels differ by more than 16 of 255.
- Near plane 0.1 against 1.0 (ten times the depth resolution) changes 0.14 % of the pixels by more than 16 of 255 at
  heights 900 and 2500, so a different depth buffer was not introduced.
- Full suite: 1158 of 1158 tests pass.

## 2026-12-16: Surface nets from LOD4 instead of LOD2

LOD1 to LOD3 are blocky now and edits are mipped into each of them. Compared: `a2f9be3` without and with the change,
RTX 5070 Ti, landscape world, render distance 20/15, view distance 8,192, flight at height 150, Smoke, 3 x 15 s each in
alternating order, 500 FPS cap. The runs are cap-limited, so only render CPU and GPU times count. Tier C performance
gate pending.

| Median of 3 | LOD2+ smooth | LOD4+ smooth |
|---|---:|---:|
| Render GPU p50 / p95 (ms) | 0.643 / 0.863 | 0.616 / 0.844 |
| Render CPU p50 / p95 (ms) | 0.007 / 0.105 | 0.007 / 0.091 |
| Drawn faces per frame (records) | 2,781,621 | 1,490,714 |
| Peak reserved mesh VRAM (GiB) | 1.375 | 1.125 |

Visible back faces (1920x1080 pixels with culling off, a measure of cracks) at heights 60 / 150 / 400 / 900 / 2,500:
1,025 / 2,172 / 146 / 183 / 446 before, 1,036 / 2,114 / 742 / 1,432 / 1,076 after. The increase from height 400 up fits
the new blocky borders between LOD1, LOD2, LOD3 and the smooth LOD4; it stays below 0.07 % of the picture.

## 2026-12-22: Less work per generated chunk

Terrain generation without the noise library: biomes are looked up only for columns that show a surface in the chunk, the
second cave field only at corners of grid cells the first one leaves over, and a chunk that is stone throughout is filled
at once. Blocks are identical. Cloud container (4 shared cores), default world, seed 1, 128 chunks per row, best of 14 per
chunk, old and new build run alternately, mean of 2 runs. No Tier A workload covers generation, so these are not gated
timings; the noise time swings by 10 % or more between runs, so compare "own" rather than the total.

| Chunks | Noise (µs) | Own before (µs) | Own after (µs) |
|---|---:|---:|---:|
| Deep underground, LOD0 | 390-425 | 177 | 88 |
| Around sea level, LOD0 | 385-420 | 47 | 33 |
| Sky, LOD0 | 390-405 | 45 | 32 |
| LOD1 | 550-815 | 324 | 179 |
| LOD3 | 590-715 | 250 | 179 |

## 2026-12-26: Faster loading, less memory

Own noise for the built-in world graph, surface nets and their materials, pooled mesh sources; one word per blocky far
face, quads instead of triangles in smooth terrain, merged quads for shadow shapes, small pages and slabs, dense LOD nodes;
packed blocks. Base `b494083`. Cloud container (4 shared cores, software Vulkan), default world, seed 1. GPU times mean
nothing there and sizes of ray shapes are those of lavapipe, so both wait for a recording on a real card. No Tier C gate.

Loading all chunks of the default view (18 chunks, 8,192 blocks) without graphics, old and new run alternately, median of 3:

| | Before | After |
|---|---:|---:|
| Time until everything is loaded (s) | 28.1 | 13.4 |
| CPU time (s) | 96.3 | 49.7 |
| Time per chunk on a worker (µs) | 836 | 458 |
| .NET memory allocated (MB) | 4,763 | 1,052 |

The game itself, one run each. "Shadows": render distance 8, view 2,048, sun shadows; the old build still had chunks to load
after 330 s, the new one was done within 110 s. "Light": render distance 4, view 256, no sun shadows, both loaded.

| | Before | After |
|---|---:|---:|
| Shadows: graphics memory (MB) | 1,514 | 492 |
| Shadows: process memory, graphics included (MB) | 1,858 | 1,054 |
| Light: graphics memory (MB) | 402 | 110 |
| Light: process memory, graphics included (MB) | 738 | 623 |
| Light: CPU time per frame (ms) | 7.89 | 6.71 |

Pictures of the same loaded scene are the same but for clouds, birds and a few single blocks of another kind on cliffs.

## 2026-12-26: Load only chunks in view

LOD0 chunks load only where a flood fill from the player gets to, plus one chunk around (`ChunkSight`). Base `28dcb94`. Cloud
container (4 shared cores), default world and view, seed 1, no graphics, 4 workers, old and new way run alternately in one
build, 2 to 4 runs each; runs swing by up to 20 %. No Tier C gate.

| | Before | After |
|---|---:|---:|
| Ground (-30, 20): LOD0 chunks loaded / meshed | 24,951 / 19,159 | 19,807 / 13,463 |
| Ground: .NET memory, LOD0 only (MB) | 139 | 104 |
| Ground: CPU time for LOD0 only (s) | 13.9 to 16.2 | 13.5 to 16.2 |
| Ground with far terrain: LOD0 complete after (s) | 9.1 to 9.6 | 6.8 to 7.2 |
| Ground with far terrain: LOD0 within 4 chunks complete after (s) | 0.8 to 0.9 | 1.0 |
| Ground with far terrain: everything loaded after (s), before the limit of 256 | 18.8 to 19.4 | 18.2 to 19.3 |
| Ground: CPU time for 20 chunks of flight, LOD0 only (s) | 7.3 to 7.7 | 8.7 to 8.8 |
| Cavern (659, -37, -297): LOD0 chunks loaded / meshed | 24,951 / 19,159 | 4,378 / 1,498 |
| Cavern: .NET memory, LOD0 only (MB) | 160 | 41 |
| Cavern: LOD0 loaded after (s) | 3.8 to 5.3 | 1.7 to 2.2 |

On the ground most of the work is in the surface, which is needed; the hidden chunks are the cheap ones. Four more places on
the ground load 77 to 89 % of the chunks. The flood takes about 60 ms on one core each time the player enters another chunk,
which is what flight costs more. At three views the loaded scene looks the same as before, pixel by pixel.

## 2026-12-28: Own noise for the new default graph, cheaper plants

The recording of a flight on the PC (RTX 5070 Ti, `bbc3acb`) showed chunks computed by FastNoise2 again, since `TerrainNoise`
did not know the new default graph, and two thirds of all memory requests in the search for places of plants. Its 28 % for
`VisibleChunkLoader.Update` were waiting, which the flame graphs no longer count. Base `bbc3acb`. Cloud container (4 shared
cores), no graphics unless noted; runs swing by 20 %, old and new alternately. No Tier C gate.

| | Before | After |
|---|---:|---:|
| Default view at (40, 230, -40), seed 1, loaded after (s), median of 4 | 11.6 | 7.7 |
| CPU time for it (s), median | 42.5 | 27.2 |
| .NET allocations for it (MB) | 1,294 | 718 |
| Chunks generated for it | 95,591 | 75,711 |
| Generating one chunk, best of 9 (us): LOD0 / 1 / 2 / 3 / 4 / 5 / 6 | 155 / 250 / 311 / 333 / 337 / 269 / 362 | 120 / 128 / 140 / 177 / 144 / 122 / 203 |
| Plants of 192 tiles, seed 36 (ms), best of 4 | 857 | 639 |
| .NET allocations for them (MB) | 247 | 43 |
| Game in flight, 30 FPS cap, software graphics, 20 s: CPU time of the game's own code (s) | 11.5 | 7.4 |
| Same flight: .NET allocations (MB) | 719 | 408 |

The bounds of the own noise tell more far chunks from ones with a surface than its samples do, so the LOD tree ends earlier.
1,510 such chunks were checked block by block (every second one for LOD4), 827 million blocks: no surface was missed.

Plants and buildings first still asked FastNoise2 for the ground, whose tiny differences set some plants one block too high
or too low. Since they ask the own noise, which gives single places the same bits as the chunk, that is over. Plants of seeds
1, 36 and 666 (432 tiles each, some 432,000 plants) that do not stand on the density of their chunk:

| FastNoise2 with | `bbc3acb` | Own noise for chunks only | Own noise for both |
|---|---:|---:|---:|
| AVX-512 | 0 | 528 | 0 |
| AVX2 | 0 | 5,011 | 0 |

The last plant led to an error older than this change: the value noise took cell -1 for cell 1 when one followed the other,
as it compared the numbers of cells by their bits but the result as a number. Among 60,000 chunks of LOD0, 1 and 4 none
had a block changed by it.

On the PC (Windows, RTX 5070 Ti, flight, two recordings each) loading and generating chunks went from 13.9 / 13.2 to
8.3 / 8.1 s of CPU time and memory requests from 9.1 / 9.3 to 3.1 / 2.9 GB, but memory use rose from 1,111 / 1,060 to
1,288 / 1,244 MB. Buffers kept for every worker were the reason. With the smaller ones below it is 1,179 / 1,178 MB, next to 1,038 / 1,111 MB
of `bbc3acb` recorded with it:

| Kept memory (cloud) | Before | After |
|---|---:|---:|
| Noise buffers of one worker that made chunks of LOD0 to 8 (KB) | 2,723 | 1,034 |
| .NET heap with the default view loaded, 4 workers (MB) | 178 | 161 |

The searches for buildings and plants now ask for 1,024 places at a time, so that no array of a whole village
(a million places) stays in the pool. Loading takes as long as before.

## 2026-12-30: Clearing garbage away earlier

Recordings from the PC (Windows) had 248 MB (`bbc3acb`) to 487 MB (planet world) of .NET memory that was
only garbage or free. .NET sizes the pile of new objects by the processor's cache. `System.GC.Gen0MaxBudget` limits it.
Flight without graphics at 60 blocks/s, 12 s, chunks, far levels and plants as in the game, two threads growing trees all
the time, some 5 GB of allocations. Cloud container (4 shared cores, 260 MB of cache), medians of two runs. No Tier C gate.

| Limit | Memory use, mean (MB) | Pauses, 90 % below (ms) | All pauses (ms) | Tree regions built |
|---|---:|---:|---:|---:|
| none | 334 | 32.9 | 772 | 4,406 |
| 64 MB | 272 | 15.8 | 564 | 4,366 |
| **32 MB** | **236** | **4.4** | **581** | **4,456** |
| 16 MB | 224 | 3.5 | 838 | 4,258 |
| 8 MB | 219 | 3.0 | 1,309 | 3,975 |
| 4 MB | 248 | 2.9 | 2,109 | 3,475 |

In the running game (software graphics, one frame per second, so little garbage), flight of 25 s, two runs: 1,009 / 1,034 to
990 / 990 MB, longest pause 62 / 94 to 37 / 26 ms. `System.GC.ConserveMemory` saved at most another 10 MB in the first test
and brought pauses of 91 ms in the game, so it is not set. Not measured on the PC.

## 2026-12-30: Cities on the planet

Cities planned as a whole, with streets, walls and larger buildings (`CityPlanner`). Base `e793ed2`. Cloud container
(4 shared cores), planet of seed 7, the ground of 4 cities, no graphics, one run each. No Tier C gate.

| | Before | After |
|---|---:|---:|
| Planning the 100 regions of the 4 cities (ms) | 938 | 198 to 242 |
| LOD0 (µs per chunk) | 41 | 41 to 45 |
| LOD1 (µs per chunk) | 625 | 763 |
| LOD2 (µs per chunk) | 1,361 | 1,750 |
| LOD3 (µs per chunk) | 2,819 | 3,435 |

Far chunks over a city cost 22 to 29 % more, because there is more to build in them. The rest of the planet is unchanged.

## 2026-12-30: Far terrain over cities

Far chunks keep the full chunks they are made of at half size (`HalvedChunks`). Base: the cities merged into the growing
settlements, before this change. Cloud container (4 shared cores), planet of seed 7, 1,860 far chunks over 4 cities, no
graphics, a new generator for each round, so nothing is kept from the one before; best of 4 rounds, two runs each, old and
new alternating. No Tier C gate.

| | Before | After |
|---|---:|---:|
| LOD1 (µs per chunk) | 684 to 709 | 207 to 212 |
| LOD2 (µs per chunk) | 1,556 to 1,596 | 521 to 558 |
| LOD3 (µs per chunk) | 3,819 to 3,914 | 2,117 to 2,257 |
| All three levels together (ms) | 1,873 to 1,931 | 685 to 719 |

The levels are made one after the other, farthest first. The blocks of all these chunks and some around them are the same as
before (same checksum). Full chunks are unchanged at 36 to 38 µs.

## 2026-12-30: Less memory on a planet

Compared with `2a57525` (planet and own noise together). Cloud container (4 shared cores). No Tier C gate.

Without the game, seed 36, 1,682 map tiles, two runs each. Both give the same 496,183 plants and the same biomes.

| What is kept | Before (MB) | After (MB) |
|---|---:|---:|
| Chances of the plants (`PlanetFlora`) and what belongs to them | 22.1 | 12.2 |
| Biomes | 2.1 | 0.2 |
| Forest of 125,074 trees | 85.8 (719 B per tree) | 19.8 (166 B per tree) |

Updating that forest took 1.5 s before and 1.1 s after; making the plants took about 2.9 s in both.

In the running game (software graphics, one frame per second), new world, flight of 25 s, mean over the flight. Making the
planet left some 250 MB of gaps in the heap of large objects, which stayed for the whole game. One collection at the start
of the world (28 ms) closes them.

| World | .NET memory before (MB) | After (MB) | Whole game before (MB) | After (MB) | Longest pause before (ms) | After (ms) |
|---|---:|---:|---:|---:|---:|---:|
| seed 36, first run | 480 | 354 | 1,659 | 1,538 | 34 | 28 |
| seed 36, second run | 449 | 343 | 1,626 | 1,521 | 75 | 33 |
| seed 7, one run | 361 | 319 | 1,023 | 995 | 15 | 46 |

The whole game includes the graphics memory here, since the processor draws. Not measured on the PC.

## 2026-12-31: Lanterns and torches as models

Before is the branch of PR 351, where a lantern is a cube. Cloud container, software renderer (lavapipe), 1280 x 800, frame
rate cap 30, timings instead of frame rates. **Not measured on a real graphics card.**

View over 315 lanterns and torches (torches are lantern cubes before), four samples each:

| GPU time | Before (ms) | After (ms) |
|---|---:|---:|
| Terrain | 229-245 | 224-234 |
| Glow | 10.5-12.1 | 10.5-11.6 |

The models cover less of the picture than the cubes, which makes up for their 77 to 105 quads.

Building the mesh of one chunk with 64 lanterns (median of 60 rounds of 100, two runs each): 373 and 381 us before, 346 and
349 us after. That mesh grows from 6.7 to 45.6 KB, 8 bytes per quad.

## 2027-01-01: Plateaus, gorges and needles on a planet

Before is the branch of PR 355. Cloud container (4 shared cores, noisy), planet of seed 7, one thread, blocks of 4 x 4 x 5 LOD0
chunks and 130 far chunks per level at random places on land. Mean of five runs each, taken in turns. No Tier C gate.

| Time per chunk | Before (us) | After (us) |
|---|---:|---:|
| LOD0, density only | 21 | 33 |
| LOD0, whole | 50 | 59 |
| LOD1 | 2,970 | 3,820 |
| LOD2 | 6,520 | 7,790 |
| LOD3 | 9,450 | 10,820 |
| LOD4 | 810 | 1,220 |
| LOD5 | 1,070 | 1,350 |

Shaping the relief takes about 0.5 s once per planet and 2 MB. Single runs differ by up to 30 %. The first version took 1.8
times as long on far levels, because every column worked out all noises twice. Frame times were not measured.

## 2027-01-01: Rims, gates and far lands on a planet

Before is the entry above (commit 48466fb2), measured the same way on the same machine, in turns. Best of three to six runs, as
single ones differ by up to 60 % on this busy machine. The two planets of seed 7 differ, as roads now go around the rims.

| Time per chunk | Before (us) | After (us) |
|---|---:|---:|
| LOD0, density only | 26 to 30 | 26 to 30 |
| LOD0, whole | 44 to 58 | 47 to 61 |
| LOD1 | 2,690 | 2,710 |
| LOD2 | 5,230 | 5,170 |
| LOD3 | 8,970 | 8,370 |
| LOD4 | 930 | 930 |
| LOD5 | 1,070 | 1,070 |

Frame times were not measured.

## 2027-01-02: Seas at several heights, closed rims and dry caves

Before is commit f7b65e36, measured in turns on the same machine with seed 7, 360 places near the ground and 400 chunks per far
level, two to three runs each. The two planets differ. Far times hold the planning of buildings, which happens once per place; the same
chunks made again take 0 to 6 % more.

| Time per chunk | Before (us) | After (us) |
|---|---:|---:|
| LOD0, density only | 26 | 26 to 27 |
| LOD0, whole | 45 to 47 | 45 to 48 |
| LOD1 | 2,630 to 2,750 | 3,030 to 3,180 |
| LOD2 | 3,280 to 3,640 | 3,690 to 4,000 |
| LOD3 | 6,730 to 7,790 | 7,290 to 8,350 |
| LOD4 | 790 to 820 | 800 to 820 |
| LOD5 | 710 to 720 | 700 to 730 |

Making a planet took 9.2 s before and 11.8 s after, in one run each. Frame times were not measured.

## 2027-01-02: Middle lands 80 blocks higher

Before is commit 51267a2e, measured in turns on the same machine with seed 7, 600 chunks at the ground, three runs each with buildings.
The machine was noisy, and no difference stands out: density 120 to 170 us before and 120 to 220 after, a whole chunk 3.3 to 3.9 ms
before and 3.3 to 4.7 after (the buildings of a place are planned the first time). Frame times were not measured.

## 2027-01-02: Labyrinths below the rims and dungeons

Before is commit a4bb3f09, measured in turns on the same machine (3 cores, no graphics) at the start of seed 7, two runs each. It counts
from an empty session, so the choice of the places and the sites near the start are in it.

| Loading | Before | After |
|---|---:|---:|
| Near chunks | 4.5 to 4.6 s | 4.6 to 5.0 s |
| All chunks | 10.2 to 10.5 s | 10.4 to 10.8 s |
| Memory | +71 MB | +73 MB |
| Faces | 9.29 M | 9.29 M |

A chunk inside a labyrinth takes 0.22 to 0.43 ms. Laying out all sites before the first chunk instead of each when it is needed cost
1.7 s more. Frame times were not measured.

## 2027-01-02: Deep world and boss sea

Before is commit a4bb3f09 (without labyrinths), measured in turns on the same machine (3 cores, no graphics) with seed 7, two runs each,
from an empty session. Only the side of the closed rock where the viewer is gets loaded.

| Loading | Before | After |
|---|---:|---:|
| Start land, near chunks | 4.6 to 4.8 s | 4.5 s |
| Start land, all | 10.7 to 10.9 s | 10.6 to 10.8 s |
| Start land, memory and faces | +71 MB, 9.29 M | +73 MB, 9.29 M |
| Far lands above the deep world, near chunks | 7.3 to 7.4 s | 7.7 to 8.7 s |
| Far lands above the deep world, all | 9.3 to 9.7 s | 10.0 to 11.1 s |
| Far lands above the deep world, memory and faces | +78 MB, 8.56 M | +90 MB, 8.58 M |
| Shore of the boss sea, all | | 10.0 s, +83 MB, 9.39 M |
| In the deep world, near chunks | | 6.2 to 6.7 s |
| In the deep world, all | | 12.1 to 12.2 s, +163 MB, 3.43 M |

Frame times were not measured.
