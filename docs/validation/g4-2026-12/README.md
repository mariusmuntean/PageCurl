# G4 — Renderer adaptive meshes (2026-12-05)

Evidence from completed runs on an Apple Silicon Mac (10 logical CPUs),
macOS 27.2.1, .NET 10.0.15, Release. Page 1170 by 1560 for benchmarks; golden
pages 120 by 160. Implementation: `79ba9a1` (library, tests, benchmarks) and
`8e39dbc` (demo overlay, native fixture).

## Status: implemented, default unchanged (Gate)

G4 is a Gate item. Its acceptance needs S6 device numbers (no regression on
any device, an improvement on the mid-range Android device), and none exist.
As the plan prescribes for that case, the adaptive path is implemented and
reachable, and the grid stays the shipped default:

- New public, additive API: `PageMeshTessellation { Auto, Grid, Adaptive }`,
  `PageCurlOptions.Tessellation` (default `Auto`) and the read-only
  `PageTurnView.ActiveTessellation`. `Grid` stays reachable through
  `PageCurlOptions` for consumers who need it after the default changes.
  `Build`, `BuildAdaptive` and `PageMeshBuffer` ignore the option.
- `Auto` resolves through the internal constant
  `PageCurlRenderer.AutoTessellation`, which is `Grid`. That constant is the
  internal switch the maintainer flips when the gate opens. Making `Auto`
  the selector, rather than defaulting the new property to `Grid` and later
  changing it, keeps the public default value stable when the library
  default changes.
- `PageCurlView` and `PageSpreadView` build their renderers with default
  options, so they follow `Auto`.

**When the default is switched.** With `AutoTessellation = Adaptive`, the
existing check `PageCurlRendererTests.RendersIdleAndActiveFramesOnRasterCanvas`
fails: it reads `renderer.MeshBuffer.FrontVertexCount` after an active frame
of a default renderer, and an adaptive renderer does not fill the grid
buffer. The new `Shipped_default_tessellation_is_the_grid` check fails too, by
design. Switching the default therefore needs the maintainer to approve
changing those assertions. Both failures were confirmed by mutation.

## Renderer changes

In adaptive mode the renderer builds every active turn (edge, spread and
pinned corner) with the public `BuildAdaptive`, allocates no grid buffer
(it validates the options at construction as the grid path does), and sizes
its six Skia arrays to the adaptive capacity: 2,376 vertices per stream
instead of 26,112 for the 64 by 64 grid. Each frame therefore converts and
copies about a tenth of the data, and `SKVertices.CreateCopy` no longer copies
a long transparent tail. The grid path is unchanged: same constructor, buffer,
array sizes and draw calls. The G1 to G3 comparison constructors keep their
behavior (grid fallback, grid-sized arrays) so earlier records stay
reproducible.

The S6 overlay reads `ActiveTessellation`: "Mesh: grid 64×64, auto" for the
shipped default, "Mesh: adaptive (strips and wedges)" otherwise, and samples
vertex counts with the matching builder.

## Grid versus adaptive (four runs, same build)

`cpu frame` scenarios render onto an `SKNoDrawCanvas`: mesh build, vertex
conversion and `SKVertices` copy, without rasterization. This is the
CPU-side work a GPU backend leaves on the UI thread. `render` scenarios
rasterize on a CPU raster surface.

| Scenario | Grid 64×64 median | Adaptive median | Ratio |
| --- | ---: | ---: | ---: |
| CPU frame, edge | 1,114–1,136 µs | 65.2–65.5 µs | 17× faster |
| CPU frame, spread | 1,237–1,241 µs | 72.4–76.0 µs | 17× faster |
| CPU frame, cone | 996–1,029 µs | 32.6–34.9 µs | 30× faster |
| Raster frame, edge | 12,561–12,759 µs | 11,798–11,871 µs | 7% faster |
| Raster frame, spread (two-page canvas) | 13,126–13,235 µs | 12,899–13,024 µs | 2% faster |
| Raster frame, cone | 8,553–8,585 µs | 9,287–9,368 µs | 9% slower |
| Vertices, edge / spread / cone | 25,344 / 25,344 / 24,576 | 1,164 / 1,116 / 1,719 | 14–23× fewer |
| Skia arrays per stream | 26,112 | 2,376 | 11× smaller |

The grid raster rows are the S5 "render … 64x64" scenarios of the after
runs. Plan target: renderer
frame at least 5× faster on CPU-side work. Met for all three turn kinds
(17×, 17×, 30×). Adaptive frames allocate the same bytes as grid frames
(160 B with a back stream, 80 B without: the managed `SKVertices` wrappers).

## The cone raster cost (G3 known issue)

G3 recorded the cone raster frame 14% slower with wedges (9,909 versus
8,683 µs). Two causes:

1. Grid-sized arrays. The G3 comparison renderer submitted 26,112 vertices
   per stream, almost all of them a transparent tail. With adaptive-sized
   arrays the same pose takes 9,333 µs instead of 9,589 µs (median of the
   four after runs, "render adaptive mode cone" versus "render adaptive
   cone"). G4 removes this part.
2. Scanline work. The CPU rasterizer fills each triangle one scanline span at
   a time. For this pose the grid's 8,192 front triangles cross 170,508
   scanlines; the 573 wedge triangles cross 272,113 (60% more) for the same
   projected area (1,248,290 versus 1,248,313 px²). Transposing the page
   keeps the ratio (131,574 versus 218,394). The wedges fan out from the
   apex, so their long thin triangles each cross hundreds of scanlines with
   spans of a few pixels; 191 of them are sub-pixel apex triangles. Counts
   from a scratch program that builds the benchmark's cone pose with the
   public `Build` and `BuildAdaptive`.

The remaining 9% is the second cause. It is not addressed in G4: it would
need fewer, wider wedges, which is a change to G3's texture-error budget in
Core (and its property tests), and it only affects CPU rasterization. Edge
and spread strips do not show it. R4's Software backend plans to use adaptive
meshes; it should measure cones on that path and may prefer the grid for
pinned corners there. Device (GPU) numbers decide the default.

## Before/after on existing scenarios

Before: `8b23d40`. After: `8e39dbc` benchmark build (identical benchmark and
library code to `79ba9a1`). Four pairs, run order after, before, before,
after, after, before, before, after; built DLLs run directly and compared with
`--compare` (all four pairs PASS). Load average 2.9 to 10.9.

| Scenario | Median of paired changes | Range |
| --- | ---: | ---: |
| build edge 64x64 | +0.3% | −1.7..+0.7% |
| build spread 64x64 | +0.3% | −0.8..+0.8% |
| build cone 64x64 | −0.6% | −1.4..+0.1% |
| build edge 24x32 | +0.1% | −2.2..+1.0% |
| build spread 24x32 | +0.2% | −0.4..+3.8% |
| build cone 24x32 | −1.3% | −5.7..+0.3% |
| render edge 64x64 | −0.4% | −4.8..+1.0% |
| render spread 64x64 | −2.2% | −4.1..+0.3% |
| render cone 64x64 | −0.3% | −1.6..+0.3% |
| render edge 24x32 | −1.0% | −2.8..+1.3% |
| render idle | +1.2% | −0.0..+4.4% |
| skvertices copy 64x64 | −0.8% | −1.3..+0.1% |
| skvertices copy 24x32 | +0.8% | −1.3..+1.4% |
| controller drag sample | +0.0% | – |
| controller settle turn | +0.8% | +0.0..+1.6% |
| build adaptive edge | −0.2% | −0.8..+0.7% |
| build adaptive edge straight | −0.2% | −0.9..+0.7% |
| render adaptive edge | −0.9% | −3.7..+1.5% |
| build adaptive spread | +0.1% | −1.3..+4.3% |
| build adaptive spread early | −0.4% | −0.5..+0.3% |
| render adaptive spread | −2.1% | −6.8..+0.7% |
| build adaptive cone | +0.3% | +0.2..+0.6% |
| build adaptive cone min sine | −0.1% | −0.4..+0.0% |
| build cone min sine 64x64 | −0.1% | −1.1..+0.4% |
| render adaptive cone | −0.8% | −3.8..+1.2% |

No scenario regresses by more than 5% (median of paired runs), and no single
pair exceeds it. Allocated bytes per operation are unchanged in every
scenario. New scenarios: `render adaptive mode edge|spread|cone` and
`cpu frame grid|adaptive edge|spread|cone`.

## Tests and goldens

- Core: new group `PageMeshTessellationTests` (default `Auto`, stable enum
  values, undefined values rejected by validation, `Build` and
  `BuildAdaptive` output identical for every option value).
- MAUI renderer checks: `Auto` resolves to the grid for `PageTurnView`,
  `PageCurlView` and `PageSpreadView`; option selection and rejection; in
  adaptive mode edge, spread and cone frames equal the G1 to G3 comparison
  renderer pixel for pixel with arrays sized to the adaptive capacity;
  warmed adaptive frames allocate at most two vertex wrappers; caller images
  survive release.
- Goldens: a fifth pass renders all 31 cases, idle included, in adaptive mode
  against the existing references and tolerance. All pass. No reference was
  added or regenerated.
- Mutations: `AutoTessellation = Adaptive` fails (see above); adaptive array
  capacity 30,000 fails; a missing cone builder in adaptive mode fails.

## Commands

- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release` — 17 groups pass
- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 7 groups pass, `GOLDEN cases=31 adaptive=23`, `adaptive-spread=2`, `adaptive-cone=4`, `adaptive-mode=31`
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 0 warnings, 0 errors
- `bash tools/test-package-consumer.sh` — pass (packs with validation against 0.1.2)
- With `DEVELOPER_DIR` set to Xcode 27.0 (as in S6): demo builds
  `net10.0-maccatalyst` Debug, `net10.0-android` Release and `net10.0-ios`
  Release (`iossimulator-arm64`) — 0 warnings, 0 errors
- Native Apple fixture (Release, `tools/run-native-fixture.py`): 118 PASS,
  including the new "performance overlay reports the active mesh (grid by
  default)" and `PERF_SCRIPTED_RUN` 20/20 turns, 649 frames, 5.2 ms average,
  7.1 ms worst, 264 B maximum per frame. The run exits 1 on the known
  `ReaderExampleTests` "Accessibility traversal failed" host failure. The
  same build at `8b23d40` on this host today gives 117 PASS and the same
  failure, as S6 recorded; it is not caused by this change.
- `tests/PageCurl.Benchmarks` with `--markdown` and `--compare`, as above

Not run: `tools/test-quick-start.sh` (no documented example changed),
`tools/ios-smoke.sh`, Windows, devices.

## Device evidence needed (maintainer)

To open the gate, build the demo in Release with
`PageCurlRenderer.AutoTessellation` set to `PageMeshTessellation.Adaptive`
(a one-line local change; the overlay's mesh line then reads "adaptive"),
run the S6 procedure in
[the performance baseline](../perf-baseline-2026-11/README.md) on the same
devices with both settings, and record both rows. Also drag a few
pinned-corner turns (Options, Anchor set to a corner) and note the overlay's
average and worst paint ms, because cones are the one case where adaptive
meshes rasterize slower on the CPU.
