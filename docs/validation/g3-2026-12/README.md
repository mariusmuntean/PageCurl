# G3 — Wedge tessellation for pinned-corner turns (2026-12-05)

Evidence from completed runs on an Apple Silicon Mac (10 logical CPUs),
macOS 27.2.1, .NET 10.0.15, Release. Page 1170 by 1560 for benchmarks; golden
pages 120 by 160. Implementation: `7a06e75`.

## Scope and the public entry point

Cone wedges are implemented and tested, but they are reached only through the
internal `PageCurlGeometry.BuildAdaptiveCore(..., allowPinnedCorners: true)`.
The public `BuildAdaptive` still throws `NotSupportedException` for pinned
corners (and spreads), exactly as after G1, because
`PageCurlAdaptiveMeshTests.Unsupported_poses_and_arguments_are_rejected`
asserts it. The maintainer approved replacing that assertion in a separate
follow-up after G3; the new `Public_entry_point_still_rejects_cones` check
must be removed in the same change.

`PageCurlRenderer` gains an internal constructor that also takes a cone
builder. The shipped views construct the renderer without the adaptive switch
and still draw the grid from `Build`.

**Follow-up (2026-12-05).** The maintainer approved enabling pinned-corner
(cone) turns in the public `BuildAdaptive` and replacing the placeholder assertions: the cone
case in `Unsupported_poses_and_arguments_are_rejected` (now
`Spread_and_cone_poses_build_and_bad_arguments_are_rejected`) and
`Public_entry_point_still_rejects_cones` (now
`Public_entry_point_matches_the_internal_builder`). Both now assert that the
public call builds the same mesh as the internal builder. The views still
draw the grid; switching the default is G4.

## Tessellation

The cone mapping is linear along each material ray from the pinned corner, and
its shade depends on the angle alone, so the page is cut into wedges around the
apex. Rays run at both page edges, to the far corner, and at angular steps that
bound the far-chord texture error (0.01 page units, step at most pi/8 of screen
angle, at most 192 wedges with the tolerance loosened when a pose needs more).
One ring cut at 1/256 of the diagonal keeps the apex's full-shade highlight in
a sliver. Each wedge is three triangles; every wedge faces front, and
overlapping layers (cone sine below about 1/4) lie at equal depth, so there is
no sort. A grab vector pointing away from the page is cut at the angle wrap and
each side is mapped on its own branch.

## Adaptive cone versus grid (six runs)

| Scenario | Grid 64×64 median | Adaptive median | Ratio |
| --- | ---: | ---: | ---: |
| `Build`, cone pose ("build cone") | 784.9–811.4 µs | 17.3–17.5 µs | 45× faster |
| Vertices, same pose | 24,576 | 1,719 | 14× fewer |
| `Build`, pointer on the pinned corner (minimum cone sine) | 801.7–826.4 µs | 18.1–18.9 µs | 43× faster |
| Vertices, same pose | 24,576 | 1,719 | 14× fewer |
| Renderer frame on CPU raster, cone pose | 8,532–8,889 µs | 9,609–10,227 µs | 14% slower |

Plan targets (as G1): at least 10× faster and 10× fewer vertices. Both met.
Adaptive cone `Build` allocates 0 bytes; the adaptive render allocates the same
80 B per frame as the grid render. The CPU raster frame for this pose is slower
with wedges than with the grid; the cause was not investigated. Wedge
triangles are long and thin (ring to far page edge) where grid cells are
compact. The renderer does not use wedges by default; G4 owns the renderer
target and must measure this.

## Before/after on existing scenarios

Before: `35abb52` (Record G2 as done). After: `7a06e75`. Six pairs in ABBA
order, built DLLs run directly, compared with `--compare`. Load average ranged
from 4.0 to 22.8 (other applications on the machine). Pairs 3 and 5 flagged
the three 24×32 `Build` scenarios (+7.7/+9.3/+9.6% and +10.3/+7.1/+13.8%);
pair 1 had the same scenarios at −8.3/−8.2/−12.6%. Those scenarios are bimodal
in both builds (before 122.5–136.9 µs, after 122.7–138.3 µs for edge 24×32).
The edge and spread grid paths did not change; the grid cone path changed only
by moving the generator math into `MapConeGenerator`.

| Scenario | Median of paired changes | Range |
| --- | ---: | ---: |
| build edge 64x64 | +0.2% | −0.4..+1.5% |
| build spread 64x64 | +0.2% | −0.3..+0.7% |
| build cone 64x64 | +0.7% | −0.4..+1.8% |
| build edge 24x32 | −0.9% | −8.3..+10.3% |
| build spread 24x32 | +1.4% | −8.2..+9.3% |
| build cone 24x32 | +1.0% | −12.6..+13.8% |
| render edge 64x64 | −0.2% | −5.5..+2.3% |
| render spread 64x64 | +0.1% | −4.8..+1.7% |
| render cone 64x64 | +0.2% | −4.4..+1.7% |
| render edge 24x32 | −1.1% | −14.0..+1.5% |
| render idle | −3.8% | −8.3..+0.7% |
| skvertices copy 64x64 | −0.3% | −2.9..+2.4% |
| skvertices copy 24x32 | +0.4% | −2.9..+1.0% |
| controller drag sample | +0.0% | – |
| controller settle turn | −0.8% | −1.5..+0.0% |
| build adaptive edge | −0.3% | −2.3..+0.6% |
| build adaptive edge straight | −0.3% | −2.4..+0.3% |
| render adaptive edge | −0.1% | −4.3..+1.0% |
| build adaptive spread | −0.5% | −0.8..+1.0% |
| build adaptive spread early | −0.5% | −1.5..+1.4% |
| render adaptive spread | −0.8% | −4.1..+3.1% |

No scenario regresses by more than 5% (median of paired runs). Allocated bytes
per operation are unchanged in every scenario.

## Core property evidence

`PageCurlAdaptiveConeMeshTests`, 1,051 generated controller poses on all four
corners and six page sizes (16 by 12 to 20000 by 30000), 199 at the minimum
cone sine and 194 at sine one:

- The 64×64 grid has reversed (back) triangles in 144 poses; the wedges in none.
- Far-chord error within the wedge budget (556 poses): worst 0.0158 page units,
  float precision included (bound 0.0125 plus precision). Overall worst 47.4
  page units where the budget is exhausted; against the grid the wedges are
  worse in 24 of 538 poses, all within the tolerance. Grid worst: 2,073 page
  units.
- Projected area within 0.096% of the grid; 42,597 overlapping triangle pairs
  agree in depth; at most 1,728 vertices (capacity 2,376); zero allocations.

## Golden evidence

A new fourth pass renders `corner-topleft`, `corner-topright`,
`corner-bottomright` and `corner-bottomleft` with cone wedges through the
internal builder against the existing grid references and tolerance. All four
pass. No references were added or regenerated. Mutation: scaling the cone
wedge vertex shade by 0.8 fails all four (about 8,965 of 18,348 pixels each).

## Commands

- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release` — 16 groups pass
- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 7 groups pass, `GOLDEN cases=31 adaptive=23`, `adaptive-spread=2`, `adaptive-cone=4` (two unmutated runs)
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 0 warnings, 0 errors
- `bash tools/test-package-consumer.sh` — pass (packs with validation against 0.1.2)
- `tests/PageCurl.Benchmarks` with `--markdown` and `--compare`, as above

The implementation commit message reports one earlier MAUI run that failed the
existing renderer allocation check on the grid path (208 versus 160 bytes) at
load average about 27; it did not reproduce in the runs recorded here.

Not run: `tools/test-quick-start.sh` (no documented example changed),
platform builds, native Apple fixture, devices. No platform or view code
changed.
