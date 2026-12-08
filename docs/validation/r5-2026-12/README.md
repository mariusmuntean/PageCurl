# R5 — Metal on Apple, opt-in (2026-12-06)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), macOS 27.2.1, .NET SDK 10.0.404 (.NET 10.0.15), Release, Xcode 27.0
through `DEVELOPER_DIR` for Apple builds, iPhone 17 Pro simulator.
Implementation: `8bc2a7a` (library, neutral tests, package consumers) and
`ef482c2` (demo, native fixture). Before: `48eeda7`.

## Status: implemented; opt-in; shipped behavior unchanged

R5 has no Gate in the plan (R6, which makes Metal the Apple default, has).
Its acceptance is met on this Mac: iOS and Mac Catalyst builds, the native
fixture passes with Metal forced for every view, `tools/ios-smoke.sh` shows
the demo drawing through the Metal view on the iOS simulator, and the goldens
(CPU) are unchanged. Nothing changes unless an app calls `UsePageCurl()` and
sets `GpuApi = Metal`; `Auto` still resolves to SkiaSharp's own GPU view. No
device has run the Metal surface; see
[Device checks needed](#device-checks-needed-maintainer).

## What changed

Public, additive API (package validation against 0.1.2 passes for net10.0,
Android, iOS and Mac Catalyst):

- `PageGpuApi { Auto = 0, OpenGL = 1, Metal = 2 }`.
- `PageTurnView.GpuApi` (bindable, default `Auto`, undefined values rejected),
  reachable through `PageCurlView.Renderer` and `PageSpreadView.Overlay`.

`PageRenderBackend` keeps its three values. The GPU API is a separate
selection so that `Auto`'s CPU fallback applies to either GPU view, and so a
later "opt back to GL" (R6) is `GpuApi = OpenGL` with the fallback kept.
`OpenGL` means SkiaSharp's own GPU view through its `SKGLView` handler: a
`GLKView` on iOS, OpenGL ES on Android, ANGLE on Windows. **On Mac Catalyst
SkiaSharp's own view is already Metal** (its handler hosts a private
`MauiSKMetalView`); SkiaSharp ships no OpenGL view there. So "Metal vs GL"
exists only on iOS; on Mac Catalyst R5 compares SkiaSharp's Metal view with
the PageCurl-hosted one.

**Metal surface** (`PageMetalSurface`, iOS and Mac Catalyst only): the
PageCurl handler hosts SkiaSharp's public `SKMetalView` in its container.

- On-demand drawing: `Paused` with `EnableSetNeedsDisplay`. Every
  invalidation marks the view for the next display pass; while a turn
  settles, the R2 `CADisplayLink` clock invalidates once per tick, so the
  turn draws once per display frame and an idle view runs no loop.
  `HasRenderLoop` maps to MTKView's own loop, as SkiaSharp's Catalyst handler
  does.
- Frames go to the handler's GPU paint path with SkiaSharp's MAUI event
  arguments (one `SKPaintGLSurfaceEventArgs` per frame, as SkiaSharp's own
  handlers create) and `IgnorePixelScaling` handled like SkiaSharp's MAUI
  Metal view (canvas scaled, point-sized `Info`, pixel-sized `RawInfo`).
- Touches: SkiaSharp's MAUI Apple touch handler is internal, so the surface
  carries a re-implementation (a recognizer that never recognizes, reports
  each touch in pixels, or points with `IgnorePixelScaling`, and ignores an
  unhandled press). Gestures reach the view's touch handler, the one
  gesture and completion path.
- The view creates and owns its `GRContext` and command queue, as
  SkiaSharp's Metal view does; the surface never disposes caller images. A
  system without a Metal device fails creation.

**Selection.** `GpuApi` changes at runtime create the new surface before
releasing the old one. `Auto`'s fallback (creation failure, a frame without
a context, the 3 s first-paint watchdog) covers the Metal surface and ends
on the raster canvas for that connection, whichever API failed. A forced
`Gpu` backend throws when the Metal view cannot be created and keeps the
current surface. Platforms without Metal host SkiaSharp's view for a Metal
request. The internal `PageTurnViewHandler.AutoGpuApi` (default `OpenGL`) is
the switch R6 will flip; the fixture sets it to force Metal everywhere.

**The 1.5 s surface-recovery retry** (plan: "revisit for Metal; keep it for
GL") stays for Metal. `SKMetalView` returns from a draw without painting
when its layer has no drawable, the same symptom the retry exists for; the
retry costs one idle frame per handler connection; and only devices can show
that the Metal view never needs it. On this Mac the first Metal frame came
15 to 21 ms after the handler was attached (88 ms on the hosted runner), long
before the retry, and on the iOS simulator the launch page showed two frames
(first frame plus the retry). Removal is listed under device checks.

**Demo.** With the performance overlay on, Options shows "Metal drawing" on
iOS and Mac Catalyst; it sets `GpuApi = Metal` on all four scene renderers
(off restores `Auto`; hiding the overlay turns it off). The overlay reports
"Backend: Metal (SKMetalView)". For evidence runs the demo reads
`PAGECURL_DEMO_GPU_API=Metal|OpenGL` (overlay on, that GPU view) and
`PAGECURL_DEMO_SCRIPTED_TURNS=<n>` (runs the scripted turns on the first
page); simulators receive them with the `SIMCTL_CHILD_` prefix.

## Metal vs GL on this Mac

### iOS simulator: `GLKView` (GL) vs `SKMetalView` (Metal)

The Release demo on the iPhone 17 Pro simulator, launched with
`SIMCTL_CHILD_PAGECURL_DEMO_GPU_API=<api>` and
`SIMCTL_CHILD_PAGECURL_DEMO_SCRIPTED_TURNS=20` (20 programmatic turns on the
Single scene, the overlay's "Turn 20 pages"), in the order GL, Metal, Metal,
GL, GL, Metal. Numbers read from the overlay in each run's screenshot (the
`--stdout` capture of `simctl launch` produced no file here). The first GL
run started right after the simulator booted (load average 167).

| Run | Backend line | Run time for 20 turns | Frames | Paint avg / worst ms | Max allocation per frame |
| --- | --- | ---: | ---: | ---: | ---: |
| gl1 (boot load) | GL (SKGLView) | 31.6 s | 215 | 0.8 / 3.3 | 528 B |
| metal1 | Metal (SKMetalView) | 11.7 s | 667 | 2.0 / 7.4 | 1,368 B |
| metal2 | Metal (SKMetalView) | 11.2 s | 670 | 2.5 / 8.3 | 1,368 B |
| gl2 | GL (SKGLView) | 31.2 s | 215 | 0.8 / 2.9 | 528 B |
| gl3 | GL (SKGLView) | 31.3 s | 215 | 0.8 / 2.6 | 528 B |
| metal3 | Metal (SKMetalView) | 11.2 s | 672 | 2.5 / 8.1 | 1,368 B |

On the simulator the GL view delivered about 11 frames per turn and each
turn took about 1.56 s of wall time; the Metal view delivered about 33 frames
per turn (60 per second) and each turn took about 0.56 s, the turn's nominal
duration. The controller advances by elapsed time capped at 0.1 s per tick,
so about 145 ms between ticks stretches the turn. That is consistent with
the GL view's frames being slow outside the paint handler (its paint time is
low; SkiaSharp's iOS GL handler presents synchronously on the main thread
after the handler), but the split was not profiled. This is the simulator's
OpenGL ES emulation, not a device measurement; it shows the Metal path
paints and paces correctly, not that it is faster on an iPhone.

The overlay's maximum covers every frame of the run, including the idle
frames that upload R1 texture copies of each new page; its GL/Metal
difference (528 against 1,368 B) was not investigated. On Mac Catalyst both
GPU views measured 264 B on every turn frame (below).

### Mac Catalyst: SkiaSharp's Metal view vs the PageCurl Metal surface

Native fixture, `PAGECURL_PERF_R5_ROUNDS=4`, three runs: programmatic turns
of a 585 by 780 point page (1170 by 1560 pixels, patterned page images)
through `GpuApi = OpenGL` (SkiaSharp's handler, its `MauiSKMetalView`) and
`GpuApi = Metal` (the PageCurl `SKMetalView`), alternating. Medians of four
turns per configuration; paint time is the view's paint handler, interval is
the time between paints during the turn.

| Run | View | Paint avg / max ms | Frames per turn | Turn ms | Interval avg / max ms | Max alloc per frame |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 1 | SkiaSharp | 5.84 / 9.65 | 34 | 548 | 16.46 / 19.89 | 264 B |
| 1 | PageCurl Metal | 5.91 / 8.54 | 34 | 552 | 16.39 / 17.62 | 264 B |
| 2 | SkiaSharp | 5.90 / 8.38 | 34 | 546 | 16.39 / 17.35 | 264 B |
| 2 | PageCurl Metal | 5.83 / 8.95 | 34 | 547 | 16.43 / 18.08 | 264 B |
| 3 | SkiaSharp | 5.84 / 9.34 | 34 | 555 | 16.41 / 18.36 | 264 B |
| 3 | PageCurl Metal | 5.90 / 9.13 | 34 | 552 | 16.38 / 17.23 | 264 B |

Both are Metal views with the same Skia backend, and they are equal within
run-to-run noise (paint averages within 1.2%, every turn 34 frames at
60 Hz). Hosting `SKMetalView` directly costs nothing on Mac Catalyst; the
gain R6 is after is iOS, where it replaces OpenGL ES.

## Before/after on S5 (CPU raster harness)

The harness runs `PageCurlRenderer`, the software renderer and the
controller on the neutral target; R5 changes none of them (the neutral
handler only gained the API resolution), so the expected change is zero.
Built DLLs run directly, four full pairs in ABBA order (after, before,
before, after, after, before, before, after). The first "after" run was taken
on 2026-12-05, the other seven on 2026-12-06; load average 3.1 to 6.7 (other
work on the host).

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| build edge 64x64 | 861.52 | 864.63 | +0.1% | −0.3..+1.1% |
| build spread 64x64 | 952.68 | 953.91 | +0.1% | −0.1..+0.7% |
| build cone 64x64 | 776.71 | 777.81 | +0.1% | −0.5..+0.6% |
| build edge 24x32 | 125.66 | 125.95 | −0.7% | −5.9..+5.0% |
| build spread 24x32 | 137.36 | 137.76 | +0.3% | −10.0..+1.2% |
| build cone 24x32 | 100.72 | 101.90 | +2.4% | −9.3..+5.9% |
| render edge 64x64 | 12,753.23 | 12,680.51 | −0.4% | −2.0..+1.5% |
| render spread 64x64 | 13,166.24 | 13,307.55 | +0.5% | −1.0..+1.9% |
| render cone 64x64 | 8,543.94 | 8,588.01 | +0.4% | −0.6..+1.4% |
| render edge 24x32 | 8,340.40 | 8,426.08 | −0.0% | −0.6..+3.9% |
| render idle | 1,507.30 | 1,506.47 | +1.2% | −6.7..+2.8% |
| skvertices copy 64x64 | 42.63 | 43.34 | +1.3% | +0.4..+2.9% |
| skvertices copy 24x32 | 8.62 | 8.67 | +0.6% | −0.6..+1.6% |
| controller drag sample | 0.03 | 0.03 | +0.0% | +0.0..+0.0% |
| controller settle turn | 0.65 | 0.64 | −1.5% | −3.0..+1.6% |
| build adaptive edge | 47.91 | 47.93 | +0.0% | −0.3..+0.3% |
| build adaptive edge straight | 42.36 | 42.51 | +0.3% | +0.0..+0.9% |
| render adaptive edge | 12,196.58 | 12,252.80 | +0.5% | −0.8..+2.5% |
| build adaptive spread | 55.56 | 55.99 | +0.5% | +0.3..+1.2% |
| build adaptive spread early | 47.14 | 47.28 | +0.6% | −0.1..+0.9% |
| render adaptive spread | 13,377.57 | 13,463.59 | +0.8% | −0.6..+2.4% |
| build adaptive cone | 17.15 | 17.16 | −0.0% | −0.6..+1.1% |
| build adaptive cone min sine | 17.96 | 18.00 | +0.3% | +0.0..+0.7% |
| build cone min sine 64x64 | 793.50 | 793.25 | −0.5% | −0.7..+1.0% |
| render adaptive cone | 9,573.57 | 9,594.10 | +0.2% | −1.3..+2.1% |
| render adaptive mode edge | 11,759.80 | 11,852.08 | +0.8% | +0.3..+1.4% |
| render adaptive mode spread | 12,919.61 | 13,037.66 | +1.1% | −0.7..+1.6% |
| render adaptive mode cone | 9,284.44 | 9,365.67 | −0.1% | −0.8..+2.8% |
| cpu frame grid edge | 1,129.65 | 1,126.42 | −0.5% | −1.9..+2.3% |
| cpu frame grid spread | 1,238.51 | 1,238.30 | −0.0% | −2.2..+0.8% |
| cpu frame grid cone | 1,014.31 | 1,012.27 | −0.5% | −3.4..+3.3% |
| cpu frame adaptive edge | 65.17 | 65.11 | −0.1% | −2.7..+0.9% |
| cpu frame adaptive spread | 72.62 | 72.98 | +0.4% | −0.8..+1.6% |
| cpu frame adaptive cone | 33.67 | 33.81 | +0.1% | −4.7..+6.1% |
| software frame idle | 1,525.97 | 1,493.11 | −1.2% | −8.7..+3.1% |
| software frame edge | 9,208.96 | 9,258.24 | +0.5% | −0.2..+0.6% |
| software frame spread | 12,116.12 | 12,156.40 | +0.3% | −0.0..+0.7% |
| software frame cone | 8,847.85 | 8,901.48 | +0.6% | −0.8..+3.0% |
| software frame cone grid | 9,046.08 | 9,066.42 | +0.3% | −0.6..+1.5% |
| software frame cone min sine | 5,077.09 | 5,082.49 | +0.1% | −0.2..+0.7% |
| software frame cone min sine grid | 7,429.45 | 7,449.68 | +0.3% | −0.8..+1.3% |
| software full edge | 11,787.09 | 11,899.39 | +0.9% | +0.0..+1.9% |
| software full spread | 12,945.20 | 12,962.29 | +0.1% | −1.0..+2.6% |
| software full cone | 9,308.35 | 9,420.78 | +0.8% | +0.2..+2.2% |
| software full cone grid | 8,547.69 | 8,564.72 | −0.1% | −0.4..+1.3% |
| software full cone min sine | 1,414.34 | 1,415.35 | +0.8% | −1.7..+1.4% |
| software full cone min sine grid | 3,800.34 | 3,812.25 | +0.3% | −4.0..+2.0% |
| software frame edge linear upscale | 14,873.24 | 14,948.20 | +0.5% | +0.0..+1.2% |

`--compare` passed pair 1 and flagged pair 2 (`build edge 24x32` +5.0%,
`build cone 24x32` +5.9%), pair 3 (`build cone 24x32` +5.7%) and pair 4
(`cpu frame adaptive cone` +6.1%). The build rows are Core, which R5 does not
touch, and `cpu frame adaptive cone` flipped the same way in R3 and R4 with
no relevant change. Eight more ABBA pairs ran each with `--filter`:

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| build edge 24x32 | 109.78 | 111.02 | +2.2% | −5.3..+9.4% |
| build cone 24x32 | 87.38 | 85.20 | −0.4% | −11.7..+1.9% |
| cpu frame adaptive cone | 32.20 | 32.11 | −0.4% | −4.6..+5.8% |

No scenario regresses by more than 5% on the median of paired changes
(worst +2.4%, `build cone 24x32`, −0.4% filtered). Allocated bytes per
operation are identical in every scenario and every run.

## Tests

- Neutral MAUI runner: new group `MetalBackendTests` (5 checks), described in
  [testing](../../testing.md#deterministic-regression-coverage): defaults
  and validation (also through the wrappers; `Auto` resolves to `OpenGL`;
  the neutral target has no Metal surface; no effect without the handler);
  selection with a handler marked Metal-capable and a fake factory (runtime
  switches, repeated requests, software ignoring the API, platforms without
  Metal, the internal `Auto` switch); Metal frames, touches to a committed
  turn, invalidation, options and late frames from a replaced surface;
  creation failure in `Auto` (also on a runtime switch from GL) and forced
  `Gpu`; the watchdog for a silent Metal surface; teardown and caller images.
- Native fixture: new suite `MetalBackendNativeTests` (4 PASS lines, plus one
  with `PAGECURL_FIXTURE_METAL=1` and the optional `PERF_R5`): the PageCurl
  `SKMetalView` fills the container, paints with a Metal `GRContext`, forwards
  context and canvas size, uploads the R1 copies and draws on demand with its
  recognizer attached; a turn paints 34 frames on the display clock; touches
  through the recognizer's delivery path drive a drag to a committed turn;
  `IgnorePixelScaling` and `HasRenderLoop` map like SkiaSharp's views; after
  the recovery retry an idle view paints nothing for 250 ms; `GpuApi`
  switches at runtime to SkiaSharp's view (releasing the Metal view and its
  recognizer) and back; teardown empties the container and keeps caller
  images. Real touches cannot be synthesized in the fixture; the recognizer's
  own `UITouch` handling is covered only by its delivery path.
- Whole fixture on Metal: `PAGECURL_FIXTURE_METAL=1` resolves `Auto` to the
  Metal surface for every view (demo scenes, overlay, R1 to R4 suites); its
  PASS lines equal the default run's plus the forced-Metal check.
- Package consumer: checks the packaged `GpuApi` default and compiles the
  API; the Windows consumer compiles `GpuApi` (hosted Windows job).
- Goldens: unchanged (CPU raster; R5 adds no renderer change). Existing
  tests, goldens and assertions are unchanged.

## Commands

- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0`
  — 11 groups pass (10 before plus `MetalBackendTests`); goldens unchanged.
- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release`
  — 17 groups pass (Core unchanged).
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release` for
  `net10.0`, `net10.0-android`, `net10.0-ios`, `net10.0-maccatalyst` —
  0 warnings, 0 errors. `dotnet pack` of all four targets validates against
  0.1.2.
- `bash tools/test-package-consumer.sh` — pass.
- Demo builds: `net10.0-ios` Release (`iossimulator-arm64`),
  `net10.0-maccatalyst` Debug, `net10.0-android` Release — 0 warnings.
- Native Apple fixture (Release, `tools/run-native-fixture.py`): default
  143 PASS (139 before plus 4); `PAGECURL_FIXTURE_USE_PAGECURL=1` the same
  143 lines; `PAGECURL_FIXTURE_METAL=1` the same lines plus the forced-Metal
  check (144); three runs with `PAGECURL_PERF_R5_ROUNDS=4`, 144 PASS each
  (timing line adds one). Every local run exited 1 on the known
  `ReaderExampleTests` "Accessibility traversal failed" host failure, which
  runs last. Full fixture 68 s here (67 s before). Hosted native step for
  `ef482c2`: 102 s of the 120 s bound, all R5 lines passing; that run, the
  run for `8bc2a7a` and the run for `48eeda7` (before R5) each failed only
  the known intermittent "automatic capture blocked scene dispatch" check.
- `SIMCTL_CHILD_PAGECURL_DEMO_GPU_API=Metal IOS_SMOKE_OUTPUT=<scratch> ./tools/ios-smoke.sh`
  — exit 1: build, install, launch and light/dark screenshots completed on
  the iPhone 17 Pro simulator, then the gesture stage stopped on the known
  missing `SimulatorKit.framework`, as in earlier records. Both screenshots
  show the Single page drawn and the overlay line "Backend: Metal
  (SKMetalView)" (2 frames painted: first frame and recovery retry).
- Simulator timing runs as described above (`xcrun simctl launch` with
  `SIMCTL_CHILD_` variables, screenshots read back).
- `tests/PageCurl.Benchmarks` with `--markdown`, `--filter` and `--compare`, as above.

Not run: the real-input replay of the `pagecurl-showcase-checks` skill (its
UI-automation tool was not available in this session), real touches on the
Metal view (simulator gestures need the missing `SimulatorKit`), Android and
Windows runtime, devices, `tools/test-quick-start.sh` (no documented example
changed).

## Device checks needed (maintainer)

No device numbers exist. With the Release demo (it calls `UsePageCurl()`),
Options → Performance overlay → "Metal drawing" switches every scene between
SkiaSharp's view and the Metal view at runtime:

1. **Metal vs GL on iPhone (R6's gate).** On a recent and an older iPhone,
   run "Turn 20 pages" in Single and Spread with Metal drawing off and on,
   three times each, alternating. Record run time, frames, paint avg and
   worst; R6 needs Metal no worse than GL. Repeat on a Mac (Catalyst), where
   both views are Metal and should match.
2. **Real touches on the Metal view.** Drag from edges and corners in all
   four scenes, flick, cancel mid-drag and drag with two fingers: each turn
   completes or returns once, haptics fire once, and scrolling or taps on
   live content outside the page still work (the recognizer ignores presses
   the view does not handle). Check `IgnorePixelScaling` only if an app sets
   it.
3. **First frame and the recovery retry.** Launch with
   `PAGECURL_DEMO_GPU_API=Metal` (Xcode scheme environment) and background
   and foreground the app right after launch, cold and warm: the page must
   never stay blank. With the overlay, the first page should show its frames
   before the retry (1.5 s). If no device ever needs the retry, R6 can drop
   it for Metal.
4. **Idle cost.** With Metal drawing on and the app idle on a page, check in
   Instruments (Metal System Trace or Time Profiler) that no frames are
   drawn and no display link runs.
5. **Allocation per frame.** Compare the overlay's "Max allocation per
   frame" for Metal and GL after "Turn 20 pages" on a device; the simulator
   showed 1,368 against 528 B including texture-upload frames, Catalyst
   264 B for both on turn frames.
6. **ProMotion.** With R2's 120 Hz switch still off, settling stays at
   60 Hz on both views; recheck when R2's gate is resolved.
