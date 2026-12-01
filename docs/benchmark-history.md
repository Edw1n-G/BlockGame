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

No candidate has been measured in this history. A missing candidate is not a pass
or a measured zero-percent change. Baseline values and per-repeat data are in the
fixed report; the machine-readable evidence remains under ignored `artifacts/`.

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
