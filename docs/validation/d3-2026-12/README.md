# D3 — Benchmark scene with mesh, drawing and lighting pickers (2026-12-06)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), macOS 27.2.1, .NET SDK 10.0.404, Release unless stated, Xcode 27.0
through `DEVELOPER_DIR` for Apple builds. Implementation: `33d7cc3`.
Before: `45911c5`.

## Status: done (demo only); the device runs it enables are the maintainer's

D3 is not a Gate item and changes only the demo and its native fixture.
`PageCurl.Core`, `PageCurl.Maui`, public API and shipped defaults are
unchanged. The scene is the tool for the gated device checks of G4, R6 and
R7 ([procedure below](#device-procedure-for-the-gated-checks)); those gates
stay open until the maintainer records device numbers.

## What changed

The plan's "Performance scene" is labelled **Benchmark**: "05  Performance"
needed 136 of the 132 points the 154-point scene rail gives a button (native
measurement), and "05  Benchmark" fits. Internally it is
`ShowcaseScene.Benchmark`.

- **A fifth scene, created on first open.** Its `PageTurnView` is built and
  inserted into the stage only when the scene is first selected, so the four
  showcase scenes, their surfaces, launch cost and every existing native check
  that enumerates their renderers (the `Auto,Auto,Auto,Auto` checks in
  `LightingNativeTests` and `MetalDefaultNativeTests`, `SceneSwitchTimingTests`,
  `PerformanceOverlayTests`) are unchanged. D1 (trimming the other scenes) is
  on hold and untouched.
- **Overlay always on in the scene.** The S6 overlay shows and follows the
  scene's renderer whenever the scene is visible; the overlay switch keeps
  its state and is hidden there. Leaving the scene hides the overlay unless
  its switch is on.
- **Its own pickers**, shown in Options instead of the overlay switches. Each
  changes only the scene's renderer:

  | Picker | Choices | API (plan item) |
  | --- | --- | --- |
  | Mesh | Automatic, Grid, Adaptive | `PageCurlOptions.Tessellation` (G4) |
  | Drawing | Automatic, Graphics card only, CPU | `PageTurnView.RenderBackend` `Auto`/`Gpu`/`Software` (R4) |
  | Graphics view (iOS, Mac Catalyst) | Automatic, OpenGL, Metal | `PageTurnView.GpuApi` (R5/R6) |
  | Lighting | Automatic, Per vertex, Highlight and shadows | `PageTurnView.LightingQuality` `Auto`/`Vertex`/`Shader` (R7) |

  "Turn 20 pages" runs the S6 scripted turns on the scene's renderer through
  the shared Previous/Next command path. The pickers and the run buttons are
  disabled while a run measures. "Automatic" keeps each library default, so
  the overlay's `auto` labels show what the defaults resolve to.
- **Mesh changes replace the view.** `PageCurlOptions.Tessellation` is
  init-only, so choosing a mesh builds a new view with the other settings,
  anchor, threshold, flicks, page shape, reduced motion and current page
  carried over; the old view's handler is disconnected and the demo's page
  images (caller-owned) are not disposed.
- **Shared options** (anchor, turn distance, flicks, page shape, reduced
  motion, haptics) also apply to the scene, so pinned-corner (cone) turns can
  be measured.
- **Launch variables.** `PAGECURL_DEMO_SCENE=Benchmark` opens the scene and
  applies `PAGECURL_DEMO_MESH=Auto|Grid|Adaptive`,
  `PAGECURL_DEMO_BACKEND=Auto|Gpu|Software`,
  `PAGECURL_DEMO_GPU_API=Auto|OpenGL|Metal` (iOS, Mac Catalyst) and
  `PAGECURL_DEMO_LIGHTING=Auto|Vertex|Shader` to its pickers;
  `PAGECURL_DEMO_SCRIPTED_TURNS=<n>` then runs there. Without
  `PAGECURL_DEMO_SCENE` the existing variables behave as before.
- **Copy.** The last demo page says "Compare the scenes" instead of "the four
  scenes". `README.md` and `docs/testing.md` describe the scene and checks.

## Tests

Native fixture, new suite `benchmark-scene` (`BenchmarkSceneTests`, 381 ms
here; 396 ms with `PAGECURL_FIXTURE_USE_PAGECURL=1`):

- `PASS D3 PAGECURL_DEMO_SCENE=Benchmark applies the mesh, drawing, graphics view and lighting variables to the scene`
  (and leaves the other four renderers at `Auto/Auto/Auto`, overlay switch off).
- `PASS D3 Benchmark scene creates its renderer on first open; mesh, drawing, graphics view and lighting apply to it alone`:
  no renderer before first open; the rail button fits; the scene shows its
  renderer alone with the overlay; pickers set `Gpu`/`Metal`/`Shader` on it
  and nothing on the other four; Adaptive replaces it (adaptive
  `ActiveTessellation`, settings and front image carried, old view detached
  with no handler, caller image not disposed); overlay reports
  "Mesh: adaptive (strips and wedges)" and "Lighting: shader (GPU)".
- `PASS D3 Benchmark scene runs 20 turns through the command path on its renderer`
  (11 ms with reduced motion; report "Run: 20/20 turns", counter 07 / 08,
  pickers disabled at every one of the 20 completions, re-enabled after).
- `PASS D3 leaving the Benchmark scene hides its renderer and the overlay and keeps the other scenes' settings`.

The first version of the run check asserted the mesh picker was
disabled right after the click; with reduced motion all 20 turns complete
synchronously inside the click, so the check now samples the picker from each
turn's completion event.

Full native fixture (Release, Mac Catalyst): 152 `PASS` lines; the only
`FAIL` is `ReaderExampleTests` "Accessibility traversal failed", which fails
on this machine only (known, unrelated). Every existing assertion is
unchanged. Same result with `PAGECURL_FIXTURE_USE_PAGECURL=1` (152 `PASS`,
same single local failure).

## iOS simulator: grid against adaptive on the Metal view

Not device evidence; shows what the scene records. Release demo, iPhone 17
Pro simulator (iOS 26.5), light appearance, launched with
`SIMCTL_CHILD_PAGECURL_DEMO_SCENE=Benchmark`,
`SIMCTL_CHILD_PAGECURL_DEMO_GPU_API=Metal`,
`SIMCTL_CHILD_PAGECURL_DEMO_SCRIPTED_TURNS=20` and
`SIMCTL_CHILD_PAGECURL_DEMO_MESH=<mesh>`, order grid, adaptive, adaptive,
grid. Numbers read from each run's screenshot by OCR. Lighting per vertex
(auto).

| Run | Mesh line | Run time | Frames | Paint avg / worst ms | Max allocation per frame | Last active vertices |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| grid1 | grid 64×64 | 11.2 s | 672 | 2.0 / 7.2 | 528 B | 25,344 of 26,112 |
| adaptive1 | adaptive (strips and wedges) | 11.3 s | 676 | 0.4 / 11.5 | 448 B | 1,098 of 2,376 |
| adaptive2 | adaptive (strips and wedges) | 11.3 s | 673 | 0.4 / 14.0 | 448 B | 1,098 of 2,376 |
| grid2 | grid 64×64 | 11.1 s | 667 | 2.8 / 9.8 | 528 B | 25,344 of 26,112 |

Average paint time drops about 5 to 7 times with the adaptive mesh; the
worst single paint was higher in both adaptive runs (11.5 and 14.0 ms against
7.2 and 9.8 ms). Two runs per mode on a simulator cannot say whether that is
noise (texture uploads, simulator scheduling) or real; it is a question for
the device runs below. Frames per run are display-bound (about 33 per turn
at 60 Hz) in both modes.

`tools/ios-smoke.sh` (default launch): the light and dark launch screenshots
show the Single scene with "Benchmark" as the fifth button in the compact
scene row; the gesture stage stopped because `idb` cannot load
`SimulatorKit.framework` from `/Applications/Xcode.app` (as in earlier
records). In the compact layout the scene row scrolls horizontally and the
fifth button is partly behind the right edge until scrolled; the selected
Benchmark button stays partly clipped when the scene is opened by launch
variable.

## Device procedure for the gated checks

Use a Release build of the demo. On each device: open **Benchmark**, open
**Options**, set the pickers, tap **Turn 20 pages**, and read the overlay
(top left of the page) after "Run: 20/20 turns" appears. Change one picker at
a time, keep the others at the values below, and alternate settings A, B, B,
A, A, B (three runs each). Record run time, frames, paint average and worst,
maximum allocation per frame and the overlay's Backend, Mesh and Lighting
lines in the [performance baseline](../perf-baseline-2026-11/README.md).
Between runs leave the device idle a few seconds; keep it plugged in, at the
same brightness, with Low Power Mode off. Also note dropped frames
(Instruments' Core Animation FPS on iOS, `adb shell dumpsys gfxinfo
de.marius.PageCurlDemo` on Android), since paint time is CPU time only.

Devices (plan S6): one recent iPhone, one older iPhone (A13 or earlier) for
R6/R7, one mid-range Android phone and a Mac (Mac Catalyst).

1. **G4, mesh.** A = Mesh Grid, B = Mesh Adaptive; Drawing Automatic,
   Graphics view Automatic, Lighting Automatic. Repeat with Anchor set to
   "Bottom right" (pinned corner, the cone, which was 9% slower on CPU
   raster in G4). Gate: adaptive no worse on any device and better on the
   mid-range Android phone.
2. **R6, Metal (iOS and Mac).** A = Graphics view OpenGL, B = Graphics view
   Metal; Mesh Automatic, Drawing Automatic, Lighting Automatic. Gate: Metal
   no worse than OpenGL. On Mac Catalyst both views draw with Metal and
   should match.
3. **R7, lighting.** A = Lighting Per vertex, B = Lighting Highlight and
   shadows; Mesh Automatic, Drawing Automatic, Graphics view Automatic (on
   iOS also once with Metal). Gate: no frame-time regression with lighting on.
4. **R4, CPU drawing (reference).** Drawing CPU with Mesh Automatic (the
   overlay shows "Backend: CPU (SKCanvasView)" and an adaptive mesh); record
   for the software frame times, which are not device-verified.

Scripted launches skip the taps. On a simulator prefix each variable with
`SIMCTL_CHILD_` before `xcrun simctl launch`; on a Mac run the app binary
with the variables set; on a physical iPhone set them in the Xcode scheme's
environment. Example for check 1, setting B, on the Mac:

```bash
PAGECURL_DEMO_SCENE=Benchmark PAGECURL_DEMO_MESH=Adaptive PAGECURL_DEMO_SCRIPTED_TURNS=20 \
  src/PageCurl.Demo/bin/Release/net10.0-maccatalyst/maccatalyst-arm64/PageCurl.Demo.app/Contents/MacOS/PageCurl.Demo
```

The run prints the overlay and run report as one `PAGECURL_DEMO_RUN ...`
line on standard output; screenshots of the overlay are the fallback where
standard output is not captured. The launch variables do not set the anchor;
use the Options picker for pinned-corner runs.

## Commands

- `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded.
- `python3 tools/run-native-fixture.py <built fixture binary>`: 152 `PASS`, one local-only `FAIL` (`ReaderExampleTests` accessibility traversal).
- Same with `PAGECURL_FIXTURE_USE_PAGECURL=1`: 152 `PASS`, same local-only `FAIL`.
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-ios -p:RuntimeIdentifier=iossimulator-arm64`: succeeded.
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-android`: succeeded.
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded.
- `IOS_SMOKE_OUTPUT=<scratch> ./tools/ios-smoke.sh`: launch screenshots (light, dark) captured; gesture stage failed on the missing `SimulatorKit` (environment).
- Four `xcrun simctl launch` runs with the variables above: table above.
- `python3 -m unittest discover -s tools/tests -p 'test_docs.py'`: 9 tests OK.

## Not run

Physical devices (the procedure above is for the maintainer); Android and
Windows runtime (Android builds; Windows is built by CI only); the
`pagecurl-showcase-checks` real-input replay (its `cua` tool is not available
in this session), so the Benchmark pickers' native roles and accessible
names were not inspected through accessibility APIs and no real touches or
window resizing were exercised on the scene; neutral MAUI and Core tests and
the package consumer (no library change).
