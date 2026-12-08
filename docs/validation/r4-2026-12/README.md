# R4 — Render-backend abstraction with CPU fallback (2026-12-05)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), macOS 27.2.1, .NET SDK 10.0.404 (.NET 10.0.15), Release, Xcode 27.0
through `DEVELOPER_DIR` for Apple builds. Implementation: `242f758` (library,
neutral tests, goldens, benchmarks, package consumers) and `ecd5f9c` (demo,
native fixture, two library fixes found by the fixture). Before: `e2bbe7f`.

## Status: implemented; shipped behavior unchanged without `UsePageCurl()`

R4 has no Gate in the plan. Its acceptance is met on this Mac: MAUI tests for
backend selection and switching, goldens on the software path, the package
consumer with and without `UsePageCurl()`, and a demo that can force the CPU
path. Apps that do not call the new `UsePageCurl()` keep SkiaSharp's
`SKGLViewHandler` and today's behavior exactly; `RenderBackend` then has no
effect. The handler's first-paint watchdog and the software path's frame
times are not device-verified; see [Device checks needed](#device-checks-needed-maintainer).

## What changed

Public, additive API (package validation against 0.1.2 passes):

- `PageRenderBackend { Auto = 0, Gpu = 1, Software = 2 }`.
- `PageTurnView.RenderBackend` (bindable, default `Auto`, undefined values
  rejected) and the read-only bindable `PageTurnView.ActiveRenderBackend`
  (default `Gpu`; raises `PropertyChanged` when the hosted surface changes,
  including a fallback). `PageCurlView.Renderer` and `PageSpreadView.Overlay`
  expose it for the wrappers.
- `PageCurlAppBuilderExtensions.UsePageCurl(this MauiAppBuilder)`, to call in
  addition to `UseSkiaSharp()`.

`PageTurnView` keeps its public base type `SKGLView`.

**Handler.** `UsePageCurl()` registers the internal `PageTurnViewHandler` for
`PageTurnView`. Its native view is a plain container (`UIView` with
autoresizing children, `FrameLayout`, `Grid`) holding one surface: an inner
SkiaSharp `SKGLView` or `SKCanvasView` element with SkiaSharp's own handler,
so touch handling, pixel scaling and the GL lifecycle are SkiaSharp's. On Mac
Catalyst SkiaSharp's `SKGLView` handler hosts an `SKMetalView`; on iOS a
`GLKView`-based GL view, on Android an `SKGLTextureView`, on Windows an
`SKSwapChainPanel`. The handler routes:

- GPU frames to the view's own `PaintSurface` (same arguments), after
  forwarding canvas size and `GRContext`;
- raster frames to `PaintSurface` with a raster surface whose `Context` and
  `BackendRenderTarget` are null, drawn by the software renderer;
- touches to the view's touch handler, so gestures and commands keep one
  completion path;
- `InvalidateSurface`, `EnableTouchEvents`, `IgnorePixelScaling` and
  `HasRenderLoop` to the hosted surface.

**Selection and fallback.** `Software` hosts the canvas view; `Gpu` the GPU
view without fallback; `Auto` the GPU view, switching once per handler
connection to the canvas view when

1. creating the GPU view throws,
2. a GPU frame arrives without a GPU context (the switch is dispatched to the
   UI thread, never made inside the surface's draw), or
3. the GPU view has not painted 3 s after it was shown. "Shown" is checked on
   the container: in a window, the app not in the background (Apple), no
   hidden or near-transparent ancestor, a non-zero size. Each paint request,
   load and visibility change arms one check; hiding or reshowing the view
   restarts the window.

Runtime changes of `RenderBackend` create the new surface before releasing
the old one, so a forced backend that cannot be created throws and leaves the
current surface. Releasing a surface clears the view's forwarded `GRContext`.
`PageTurnView.RenderBackendFailure` (internal) records the reason.

**Software path** (`PageSoftwareRenderer`): adaptive meshes (G4) for every
turn, no mipmaps for whole-page images, no texture uploads, and turns in
motion drawn at half resolution into an owned raster surface whose pixels are
replicated two by two onto the canvas; idle frames are drawn at full
resolution. The owned surface is created once per canvas size, released on
teardown and when the view returns to the GPU. Explicit
`PageCurlOptions.Tessellation` values are honored. Caller images are never
disposed.

**Demo.** `MauiProgram` calls `UsePageCurl()`. With the performance overlay
on, Options shows a "CPU drawing" switch that forces `Software` on all four
scene renderers (off restores `Auto`; hiding the overlay turns it off). The
overlay reports "Backend: GL (SKGLView)" or "Backend: CPU (SKCanvasView)",
with ", GPU fallback" when `Auto` fell back.

## Decisions and measurements

All numbers below are medians of the four `after` benchmark runs described
in [Before/after on S5](#beforeafter-on-s5-cpu-raster-harness); the range
of the four run medians is within 2% of each value. Page 1170 by 1560 on a
CPU raster surface (spread: a 2340 by 1560 canvas).

| Scenario | Wedges or strips (µs) | Grid cones (µs) | Note |
| --- | ---: | ---: | --- |
| Software frame, edge (half resolution) | 9,211 | | full resolution: 11,804 |
| Software frame, spread (half resolution) | 12,078 | | full resolution: 12,937 |
| Software frame, cone (half resolution) | 8,910 | 9,079 | wedges 1.9% faster |
| Software frame, cone at minimum sine (half) | 5,082 | 7,438 | wedges 32% faster |
| Software full, cone | 9,381 | 8,607 | wedges 9.0% slower (G4's finding) |
| Software full, cone at minimum sine | 1,396 | 3,777 | wedges 63% faster |
| Software idle frame | 1,470 | | no mesh |
| Software frame, edge, bilinear upscale | 14,917 | | 26% slower than full resolution |

**Cones keep wedges.** G3/G4 measured cone wedges about 9% slower than the
grid on the CPU rasterizer at full resolution, and this run reproduces it
(9,381 against 8,607 µs). On the software backend a cone exists only while a
turn is active, and active frames are drawn at half resolution, where the
wedges are 1.9% faster for the benchmark pose and 32% faster near the minimum
cone sine. `PageSoftwareRenderer.GridForPinnedCornersByDefault` is therefore
`false`; the grid-cone variant stays as an internal comparison constructor.

**Half resolution with pixel replication.** Drawing a turn in motion at half
resolution saves 22% for the edge pose, 7% for the spread and 5% for the
cone, and costs 3.6 times more when the curled page covers little (minimum
cone sine: 5,082 against 1,396 µs, still a third of a 16 ms frame). The cost
does not fall with the pixel count because the CPU rasterizer pays per
scanline span: in a scratch profile (SkiaSharp 4.150.1, not committed), a
full-page textured mesh of 194 thin strips took 17.3 ms against 6.4 ms for one
quad, and 6.95 against 1.6 ms at half scale. The upscale is a fixed cost: on
a 1170 by 1560 canvas a bilinear upscale took 8.1 ms and a nearest-neighbour
one 2.5 ms in the same scratch profile, so the bilinear path is slower than
drawing at full resolution (14,917 against 11,804 µs). Each low pixel
therefore becomes an exact two by two block. Idle frames, the ones a reader
looks at, are drawn at full resolution and match the goldens. The native
fixture shows a larger saving through the real `SKCanvasView`; see below.

## Native evidence on this Mac (not a device)

The fixture attaches the PageCurl handler (what `UsePageCurl()` registers)
to views before they join a layout; see [Tests](#tests). With
`PAGECURL_PERF_R4_ROUNDS=4`, `PERF_R4` times programmatic turns of a 585 by
780 point page (1170 by 1560 pixels at 2x, patterned page images) through the
real views: SkiaSharp's GPU view (an `SKMetalView` on Mac Catalyst), the
`SKCanvasView` with half-resolution motion frames, and the `SKCanvasView`
with full-resolution frames (`MotionScale = 1`). Paint time is the view's own
paint handler (`PerformanceSnapshot`), so it excludes the platform's cost of
presenting a raster frame; medians of four turns per configuration, in
rotating order:

| Run | GPU avg / max ms | Software (half) avg / max ms | Software (full) avg / max ms | Frames per turn (GPU, half, full) |
| --- | ---: | ---: | ---: | ---: |
| 1 | 5.56 / 6.86 | 9.92 / 14.12 | 14.61 / 18.79 | 34, 34, 32 |
| 2 | 5.32 / 6.95 | 9.78 / 14.08 | 14.34 / 19.99 | 34, 34, 32 |
| 3 | 5.66 / 6.45 | 9.97 / 14.06 | 14.44 / 19.78 | 35, 34, 32 |

Half-resolution motion frames cut the software paint by 32% on average and
the worst frame by 25 to 30%; full-resolution software frames reach 18.8 to
20.0 ms and drop frames (32 per 0.56 s turn against 34). Each turn took 552 to
567 ms in every configuration. The GPU paint time is the CPU-side work of
the grid renderer and Skia's command encoding, not GPU time.

The fixture's watchdog probe uses a 0.6 s timeout and measured the switch
0.64 s after the views were attached; the 3 s default is covered with an
injected clock in the neutral tests.

## Before/after on S5 (CPU raster harness)

The harness runs `PageCurlRenderer` and the controller on the neutral
target. R4 changes the renderer only by one branch selecting the image
sampling (mipmaps stay on unless the software backend turns them off), so the
expected change is zero for every existing scenario. Built DLLs run directly,
four full pairs in ABBA order (after, before, before, after, after, before,
before, after), load average 3.8 to 6.7 (other work on the host).

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| build edge 64x64 | 868.64 | 866.23 | −0.3% | −0.9..+0.3% |
| build spread 64x64 | 958.50 | 955.00 | −0.2% | −0.8..+0.2% |
| build cone 64x64 | 784.60 | 778.78 | −0.5% | −1.6..+0.0% |
| build edge 24x32 | 132.88 | 124.08 | −4.9% | −10.6..−2.6% |
| build spread 24x32 | 146.06 | 138.58 | −5.7% | −8.3..+1.1% |
| build cone 24x32 | 109.19 | 102.03 | −7.2% | −8.8..+1.5% |
| render edge 64x64 | 12,639.02 | 12,718.24 | +0.2% | −1.5..+2.3% |
| render spread 64x64 | 13,319.83 | 13,242.71 | −0.6% | −1.3..+0.0% |
| render cone 64x64 | 8,547.43 | 8,610.85 | +0.5% | +0.0..+1.3% |
| render edge 24x32 | 8,353.40 | 8,387.12 | +0.4% | −1.0..+1.2% |
| render idle | 1,483.50 | 1,494.13 | −0.2% | −2.5..+2.3% |
| skvertices copy 64x64 | 42.70 | 42.56 | −0.1% | −1.5..+1.2% |
| skvertices copy 24x32 | 8.63 | 8.61 | +0.3% | −0.9..+1.7% |
| controller drag sample | 0.03 | 0.03 | +0.0% | +0.0..+0.0% |
| controller settle turn | 0.65 | 0.64 | −0.8% | −3.0..+0.0% |
| build adaptive edge | 48.07 | 47.95 | +0.2% | −1.7..+1.2% |
| build adaptive edge straight | 42.41 | 42.41 | +0.0% | −1.5..+1.5% |
| render adaptive edge | 12,209.07 | 12,235.93 | +0.1% | −4.2..+0.7% |
| build adaptive spread | 55.72 | 56.03 | +0.7% | −1.2..+5.8% |
| build adaptive spread early | 47.03 | 47.13 | +0.4% | −2.0..+7.4% |
| render adaptive spread | 13,501.77 | 13,517.37 | +0.1% | −4.1..+0.8% |
| build adaptive cone | 17.19 | 17.23 | +0.1% | −0.3..+0.7% |
| build adaptive cone min sine | 18.02 | 18.09 | −0.0% | −0.4..+1.7% |
| build cone min sine 64x64 | 801.04 | 795.57 | −0.6% | −1.7..+0.3% |
| render adaptive cone | 9,636.42 | 9,562.61 | −0.4% | −1.6..+1.1% |
| render adaptive mode edge | 11,817.76 | 11,788.77 | −0.1% | −3.0..+0.3% |
| render adaptive mode spread | 12,954.74 | 12,955.12 | −0.2% | −3.9..+0.2% |
| render adaptive mode cone | 9,397.78 | 9,378.85 | −0.0% | −0.6..+0.9% |
| cpu frame grid edge | 1,126.70 | 1,126.67 | +0.2% | −1.8..+1.4% |
| cpu frame grid spread | 1,242.74 | 1,237.74 | −0.1% | −0.9..−0.0% |
| cpu frame grid cone | 1,005.88 | 1,012.72 | +0.9% | −2.7..+2.8% |
| cpu frame adaptive edge | 64.77 | 65.28 | +0.4% | −1.7..+1.5% |
| cpu frame adaptive spread | 72.42 | 72.65 | +0.3% | −0.3..+4.9% |
| cpu frame adaptive cone | 32.65 | 33.77 | +3.3% | −5.9..+7.2% |

`--compare` passed for pairs 1 and 3 and failed for pair 2
(`cpu frame adaptive cone` +7.2%) and pair 4 (`build adaptive spread` +5.8%,
`build adaptive spread early` +7.4%, `cpu frame adaptive cone` +6.4%). The
spread rows are Core builds, which R4 does not change, and the cone row
flipped the same way in R3 with no code change. Eight more ABBA pairs ran
each with `--filter`:

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| cpu frame adaptive cone | 32.43 | 32.09 | −1.1% | −5.7..+1.4% |
| build adaptive spread | 50.58 | 51.11 | +1.1% | −1.6..+2.3% |
| build adaptive spread early | 41.93 | 42.68 | +1.8% | −1.1..+2.7% |

No scenario regresses by more than 5% on the median of paired changes (worst
+3.3%, `cpu frame adaptive cone`, which settles at −1.1% filtered).
Allocated bytes per operation are identical in every existing scenario and
every run. The new `software …` scenarios allocate only the vertex wrappers
(80 or 160 B; idle 0 B).

## Tests

- Neutral MAUI runner: new group `RenderBackendTests` (12 checks), listed in
  [testing](../../testing.md#deterministic-regression-coverage): property
  defaults, read-only and validation; `UsePageCurl()` registration in both
  orders and SkiaSharp's handlers left in place; paint, touch (a gesture to a
  committed completion), invalidation and option routing through fake
  surfaces; software frames (raster paint event, front page, half-resolution
  drag frame, full idle frame); runtime switches and late frames from
  replaced surfaces; the three fallback triggers (creation, context, watchdog)
  and their forced-GPU behavior; watchdog windows, restarts and stale checks;
  teardown and caller images; software defaults (wedges for cones, no
  mipmaps, no uploads); motion frames as exact two by two replicas within 12
  levels mean difference of the full frame (worst observed 3.41; a mutation
  shifting the low frame by two pixels gave 27.26 and failed); odd sizes; and
  allocations (motion frames only the vertex wrappers, idle frames 0 B).
- Goldens: a sixth pass renders all 31 cases through `PageSoftwareRenderer`
  at full resolution against the unchanged references; all pass
  (`GOLDEN software=31`). References, tolerances and existing passes are
  unchanged.
- Native fixture: new suite `RenderBackendNativeTests` (6 PASS lines plus
  optional `PERF_R4`): Auto hosts SkiaSharp's GPU view filling the container,
  paints with a `GRContext`, uploads the R1 copies and turns; a runtime switch
  to Software hosts the `SKCanvasView`, shows the front page (snapshot pixel),
  draws half-resolution drag frames and a full idle frame, and turns; Auto
  restores the GPU view; teardown empties the container and keeps caller
  images; a GPU view that cannot be created falls back; a shown GPU surface
  that never paints falls back while a hidden one is kept. Two library fixes
  came from this suite before `ecd5f9c`: releasing a surface now clears the
  view's forwarded `GRContext`, and the watchdog timeout became an internal
  setting so the fixture fits the hosted runner's 120 s bound (the hosted
  native step took 101 to 105 s before R4).
- Whole fixture through the handler: with `PAGECURL_FIXTURE_USE_PAGECURL=1`
  every `PageTurnView`, demo scenes, performance overlay and the R1 to R3
  suites included, runs through `UsePageCurl()` on the GPU path; the PASS
  lines are identical to the default run (139).
- Package consumer: checks at runtime that `PageTurnView` resolves to
  SkiaSharp's `SKGLViewHandler` without `UsePageCurl()` and to the PageCurl
  handler with it, plus the packaged property defaults; it compiles the new
  API. The Windows consumer compiles `UsePageCurl()` and the backend
  properties against the Windows package assets (hosted Windows job).
- Existing tests, goldens and assertions are unchanged.

## Commands

- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0`
  — 10 groups pass (9 before plus `RenderBackendTests`); `GOLDEN software=31`.
- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release`
  — 17 groups pass (Core unchanged).
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release` for
  `net10.0`, `net10.0-android`, `net10.0-ios`, `net10.0-maccatalyst` —
  0 warnings, 0 errors. The Windows target compiled in the hosted Windows job.
- `bash tools/test-package-consumer.sh` — pass (pack validates against 0.1.2;
  both registrations checked at runtime).
- Demo builds: `net10.0-android` Release, `net10.0-ios` Release
  (`iossimulator-arm64`), `net10.0-maccatalyst` Debug — 0 warnings, 0 errors.
- Native Apple fixture (Release, `tools/run-native-fixture.py`): `ecd5f9c`
  default run 139 PASS; with `PAGECURL_FIXTURE_USE_PAGECURL=1` 139 PASS with
  identical lines; three runs with `PAGECURL_PERF_R4_ROUNDS=4`, 140 PASS each
  (the timing line adds one). `e2bbe7f`: 133 PASS; the `ecd5f9c` PASS lines
  equal those plus the six R4 lines. Every local run of both builds exited 1
  on the known `ReaderExampleTests` "Accessibility traversal failed" host
  failure (`DEVELOPER_DIR` was set to Xcode 27.0); the reader suite runs
  last. Full fixture time here: 67 s with R4 (about 3 s for its suite without
  timing).
- `tests/PageCurl.Benchmarks` with `--markdown`, `--filter` and `--compare`, as above.
- `IOS_SMOKE_OUTPUT=<scratch> ./tools/ios-smoke.sh` — exit 1: build, install,
  launch and light/dark screenshots completed on the iPhone simulator, then
  the gesture stage stopped on the known missing `SimulatorKit.framework`, as
  in earlier records. The demo calls `UsePageCurl()`, so the launch screen's
  Single page (rendered and legible in the light screenshot) was drawn by the
  PageCurl handler's GPU view on iOS. This shows the iOS GPU path through the
  handler; it does not exercise the software path or the fallback on iOS.
- Hosted CI: `242f758` failed on the Linux package consumer (its first
  version built a `PageTurnView`, which loads native Skia that the Linux lane
  does not have; fixed in `ecd5f9c` by checking the packaged properties
  instead) and on the known intermittent "automatic capture blocked scene
  dispatch" native check. `ecd5f9c` passed every job (core, mobile, windows,
  distribution); its native step took 100 s of the 120 s bound.

Not run: the real-input replay of the `pagecurl-showcase-checks` skill (its
UI-automation tool was not available in this session), Android and
Windows runtime, iOS software path and fallback at runtime, devices,
`tools/test-quick-start.sh` (no documented example changed).

## Device checks needed (maintainer)

No device numbers exist. With the Release demo (it calls `UsePageCurl()`):

1. **Fallback where it matters.** On an Android emulator with host GPU off
   or software GLES, a VM or a remote-desktop session (Windows), and an iOS
   simulator if it shows the problem: open each scene and check that pages
   are not blank. With the performance overlay on, the backend line must read
   "Backend: CPU (SKCanvasView), GPU fallback" when the GPU view failed, and
   the page must appear within about 3 s of the scene being shown. Note which
   trigger fired (internal `PageTurnView.RenderBackendFailure`, in a debugger).
2. **No false fallback on working GPUs.** On a recent iPhone, an older
   iPhone and a mid-range Android device, with the overlay on: launch, switch
   through all four scenes, rotate, and background the app right after
   opening a scene. The backend line must stay "Backend: GL (SKGLView)".
3. **Software frame times.** Options → Performance overlay → "CPU drawing"
   on; run "Turn 20 pages" in Single and Spread and record average and worst
   frame ms against the same run with CPU drawing off. Judge whether turns are
   smooth enough to be a usable fallback.
4. **Half-resolution motion.** With CPU drawing on, check that pages in
   motion look acceptable (two by two pixel blocks; on a 3x phone 1.5 pixels
   per point) and that the page is sharp once a turn settles. Optionally
   compare frame times with `PageSoftwareRenderer.MotionScaleDefault = 1`
   (one-line local change): on this Mac half resolution cut the software paint
   by about 32%, but the platform's cost of presenting a full-size raster
   frame (iOS `CGImage` drawing, Android bitmap upload) is not included.
5. **Gestures and accessibility with CPU drawing.** Drag from edges and
   corners in all scenes, including flicks and cancelled drags: each turn
   completes or returns once, haptics and threshold feedback fire once. Check
   that VoiceOver and TalkBack still reach the page and its commands.
6. **Windows.** Run the Windows demo with and without CPU drawing; the
   handler's container (`Grid`) and SkiaSharp's `SKSwapChainPanel` and
   `SKXamlCanvas` have only been compiled, not run.
