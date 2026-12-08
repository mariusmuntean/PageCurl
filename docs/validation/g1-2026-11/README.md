# G1 — Strip tessellation for edge turns (2026-11-15)

Evidence from completed runs on an Apple M1 Pro (10 logical CPUs), macOS 27.0.1,
.NET 10.0.14, Release. Page 1170 by 1560 for benchmarks; golden pages 120 by 160.

## What was measured

- `PageCurlGeometry.BuildAdaptive` against `Build` (64 by 64 grid) on the same
  edge pose, in the same benchmark run.
- Existing S5 scenarios before (HEAD `d9ffe6a`) and after G1.
- Adaptive renders of the 23 single-page edge golden cases against the existing
  grid references, and against a converged ground truth (a grid with 1024
  subdivisions along the pull; 1024 and 2048 subdivisions render identically).

## Adaptive versus grid (three runs, load average 4–6)

| Scenario | Grid 64×64 median | Adaptive median | Ratio |
| --- | ---: | ---: | ---: |
| `Build`, edge pose | 862–870 µs | 46.2–47.2 µs | 18× faster |
| Vertices, edge pose | 25,344 | 1,164 | 22× fewer |
| `Build`, straight pull at 50% | – | 40.9–42.0 µs | – |

Plan targets: at least 10× faster and 10× fewer vertices. Both met. Adaptive
`Build` allocates 0 bytes. At this page size the 96-steps-per-side budget is
reached and the tolerance is loosened automatically to fit it.

## Before/after on existing scenarios

Six pairs, alternating order (two before-first, four in ABBA order) to cancel
load drift (load rose from 5 to 11 during the runs; one run of the same build
differed from the next by up to 17%). Median of paired changes:

| Scenario | Median change |
| --- | ---: |
| build edge 64x64 | −1.3% to +0.7% (two pairs) |
| build spread 64x64 | −2.3% to +1.3% (two pairs) |
| build cone 64x64 | −0.7% to +0.7% (two pairs) |
| render edge 64x64 | +0.7% |
| render spread 64x64 | −1.2% |
| render cone 64x64 | −0.5% |
| render edge 24x32 | −1.6% |
| render idle | −1.9% |

No scenario regresses by more than 5%.

## Tolerance choice and golden evidence

A chord's texture error grows like tan θ towards the front/back tangent, where
the page is seen edge-on, so steps are bounded by material (texture) error
rather than screen error. Differing pixels against the converged ground truth,
summed over the 23 cases, with the material tolerance ε in page units:

| Mesh | Nearest sampling (production) | Linear sampling | Golden failures (nearest) |
| --- | ---: | ---: | ---: |
| Grid 64×64 | 162 | 2,759 | 0 (they are the references) |
| Adaptive, ε 0.05 | 121 | 9,476 | 2 |
| Adaptive, ε 0.02 | 70 | 5,489 | 1 |
| Adaptive, ε 0.01 (chosen) | 118 | 2,235 | 0 |

A first version bounded only screen error (0.25 px sagitta) and failed 7
goldens; it was measurably less exact than the grid near the tangent.

At ε 0.05 the two failures were sampling artefacts, not mesh errors. The
golden textures are 2× the page size and mesh shaders sample nearest-neighbour,
so some pixel centres lie exactly on texel boundaries:

- `edge-bottom-p60`: one pixel row in the flat region, which both meshes map
  exactly. Shifting the page by ±0.02 px made grid, adaptive and ground truth
  identical.
- `edge-bottom-p90`: adaptive matched the ground truth exactly; the grid was
  off by 49 pixels.

## Commands

- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release` — 14 groups pass
- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 7 groups pass, `GOLDEN cases=31 adaptive=23`
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 0 warnings
- `bash tools/test-package-consumer.sh` — pass (packs with validation against 0.1.2)
- `bash tools/test-quick-start.sh` — pass
- `tests/PageCurl.Benchmarks` with `--markdown` and `--compare`, as above

Not run: platform builds, native Apple fixture, devices. No platform or view
code changed; the shipped views still use `Build`.
