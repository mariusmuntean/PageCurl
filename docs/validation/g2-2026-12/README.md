# G2 — Strip tessellation for spread turns (2026-12-05)

Evidence from completed runs on an Apple Silicon Mac (10 logical CPUs),
macOS 27.2.1, .NET 10.0.15, Release. Page 1170 by 1560 for benchmarks; golden
pages 120 by 160.

## Scope and the public entry point

Spread (across-hinge) strips are implemented and tested, but they are reached
only through the internal `PageCurlGeometry.BuildAdaptiveCore(...,
allowTurnAcrossHinge: true)`. The public `BuildAdaptive` still throws
`NotSupportedException` for spreads, exactly as after G1.

Reason: `PageCurlAdaptiveMeshTests.Unsupported_poses_and_arguments_are_rejected`
(G1) asserts that exception for a spread pose. The plan does not allow editing
an existing assertion without the maintainer, so today's public behavior is
kept. Enabling spreads publicly is a one-line change in `BuildAdaptive`
(pass `allowTurnAcrossHinge: true`) plus replacing that one G1 assertion; the
new `Public_entry_point_still_rejects_spreads` check must then be removed too.

To reach the internal builder, `PageCurl.Core` grants internals to the test
projects `PageCurl.Maui.Tests` and `PageCurl.Benchmarks` (not to
`PageCurl.Maui`). `PageCurlRenderer` gains an internal constructor that takes
a spread builder; the shipped views are unchanged and still use `Build`.

**Follow-up (2026-12-05).** The maintainer approved enabling spreads in the
public `BuildAdaptive` and replacing the placeholder assertions: the spread
case in `Unsupported_poses_and_arguments_are_rejected` (now
`Spread_and_cone_poses_build_and_bad_arguments_are_rejected`) and
`Public_entry_point_still_rejects_spreads` (now
`Public_entry_point_matches_the_internal_builder`). Both now assert that the
public call builds the same mesh as the internal builder. The views still
draw the grid; switching the default is G4.

## Adaptive spread versus grid (four runs)

| Scenario | Grid 64×64 median | Adaptive median | Ratio |
| --- | ---: | ---: | ---: |
| `Build`, spread pose past 50% ("build spread") | 963.9–970.4 µs | 56.3–56.6 µs | 17× faster |
| Vertices, same pose | 25,344 | 1,116 | 23× fewer |
| `Build`, spread pose before 50% | – | 47.5–47.8 µs | – |
| Renderer frame on CPU raster, same pose | 13,848–14,331 µs | 13,749–14,301 µs | about equal |

Plan targets (as G1): at least 10× faster and 10× fewer vertices. Both met.
Adaptive spread `Build` allocates 0 bytes. The CPU raster frame is dominated
by rasterizing the page on a two-page canvas, so fewer vertices do not change
it here; G4 owns the renderer target.

## Before/after on existing scenarios

Before: `22974e0` (HEAD before G2). After: this item. Four pairs in ABBA
order (load average 5.5–6.6), compared with `--compare`. One pair flagged
`render edge 64x64` at +5.1%; the same scenario was −8.7%, +0.4% and +1.1%
in the other pairs, and that code path did not change.

| Scenario | Median of paired changes | Range |
| --- | ---: | ---: |
| build edge 64x64 | −0.7% | −2.5..+0.1% |
| build spread 64x64 | −0.4% | −4.3..+0.5% |
| build cone 64x64 | −0.5% | −2.8..+0.6% |
| build edge 24x32 | −1.5% | −2.8..+0.2% |
| build spread 24x32 | −0.7% | −2.0..+1.3% |
| build cone 24x32 | +1.6% | +0.4..+3.2% |
| render edge 64x64 | +0.7% | −8.7..+5.1% |
| render spread 64x64 | +0.1% | −8.1..+4.2% |
| render cone 64x64 | +0.6% | −6.2..+1.1% |
| render edge 24x32 | +1.8% | −9.7..+2.7% |
| render idle | +0.2% | −1.3..+1.3% |
| skvertices copy 64x64 | −0.1% | −2.1..+1.8% |
| skvertices copy 24x32 | −0.3% | −3.9..+1.0% |
| controller drag sample | +0.0% | – |
| controller settle turn | −1.5% | −3.0..+0.0% |
| build adaptive edge | +0.9% | +0.4..+1.4% |
| build adaptive edge straight | +1.1% | +0.6..+2.6% |
| render adaptive edge | +1.2% | −4.8..+2.4% |

No scenario regresses by more than 5% (median of paired runs).

## Strip order after the hinge rotation

Each stream records its strips (vertex range and mean corner depth). If the
rotation breaks non-decreasing mean depth, the strips are insertion-sorted
and copied back through a fixed scratch array. 540 of 1,416 generated spread
poses take that path; both benchmark poses do (any pose with a turned-over
part reverses the back stream's depth along the pull).

The reorder is the plan's safeguard, not a visible fix. Each stream is one
side of the exact front/back tangent, and the cylinder with its rigid
rotation projects each side without self-overlap, so strips of one stream
never overlap on screen. Evidence:

- Disabling the reorder fails the strip-order property check, but the
  overlap check (109,190 overlapping triangle pairs, depth compared at a
  common point) still passes.
- Reversing every stream's strip order leaves both spread goldens passing.
- Overlaps occur only between the front and back streams; the renderer draws
  the back stream last, as for the grid, and the overlap check confirms that
  order for every generated pose.

## Golden evidence

A new third pass renders `spread-forward` and `spread-backward` with spread
strips through the internal builder and compares them with the existing grid
references and tolerance. Both pass. No references were added or
regenerated. Mutations: scaling the spread vertex shade by 0.8 fails both
(about 7,000 of 37,104 pixels each). Depth is not drawn (no z-buffer), so
depth errors are caught by the Core property checks, not the goldens.

## Commands

- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release` — 15 groups pass
- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 7 groups pass, `GOLDEN cases=31 adaptive=23`, `GOLDEN adaptive-spread=2`
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 0 warnings
- `bash tools/test-package-consumer.sh` — pass (packs with validation against 0.1.2)
- `tests/PageCurl.Benchmarks` with `--markdown` and `--compare`, as above

Not run: `tools/test-quick-start.sh` (no documented example changed),
platform builds, native Apple fixture, devices. No platform or view code
changed.
