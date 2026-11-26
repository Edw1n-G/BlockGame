# Benchmark history

## Unified pipeline era — baseline pending

| Baseline field | Value |
|---|---|
| Baseline SHA / date / tag | Pending merge to main and fresh measurements |
| Reference machine | Ryzen 9 7900X + NVIDIA GeForce RTX 5070 Ti |
| GPU driver / OS | NVIDIA 610.62 / Windows 10.0.26200 observed in preflight; reconfirm after merge |
| SDK | 10.0.103 pinned in global.json; verify the actual build SDK |
| Reference distances | No eligible frame gate list yet: 14/16 safe but cap-limited; 18/20 exceed watchdog; 30 untested |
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
