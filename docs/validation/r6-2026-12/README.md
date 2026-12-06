# R6 — Metal as the Apple default (2026-12-06)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), macOS 27.2.1, .NET SDK 10.0.404 (.NET 10.0.15), Release, Xcode 27.0
through `DEVELOPER_DIR` for Apple builds, iPhone 17 Pro simulator.
Implementation: `e76c3ca` (handler switch and failover, neutral tests) and
`d9bc671` (demo, native fixture). Before: `a0b3edd`.

## Status: implemented behind the switch; shipped default unchanged (Gate)

R6 is a Gate item. Its acceptance needs S6 device numbers for Metal against
GL on an iPhone and a Mac showing no regression, and none exist; the only
Metal/GL numbers (R5) come from the iOS simulator's OpenGL ES emulation and
from Mac Catalyst, where both views are Metal. As the plan prescribes, R6 is
implemented and reachable through one internal constant, and today's
behavior stays the shipped default:

- `PageTurnViewHandler.DefaultAutoGpuApi` (internal) is the switch. It stays
  `PageGpuApi.OpenGL`, so `GpuApi = Auto` still resolves to SkiaSharp's own
  GPU view on every platform. `AutoGpuApi` is the value in use; tests and the
  native fixture set it.
- No public API changed. `PageTurnView.GpuApi` keeps its default `Auto`, so
  the library default can change without changing a public default value.
- Without `UsePageCurl()` nothing reads the switch: SkiaSharp's `SKGLView`
  handler draws, as in 0.1.2.

Progress row: `blocked: device evidence (impl e76c3ca)`. It counts as done for
dependencies (R7, D3 and X1 do not need Metal to be the default).

## What changed

**The switch.** With `DefaultAutoGpuApi = Metal`, `Auto` hosts the PageCurl
Metal surface (`SKMetalView`, R5) on iOS and Mac Catalyst for apps that call
`UsePageCurl()`, through `PageTurnView`, `PageCurlView.Renderer` and
`PageSpreadView.Overlay`. Android, Windows and the neutral target have no
Metal surface and keep SkiaSharp's view. The software backend ignores the
API, as in R5.

**Failover for the default.** A Metal surface that `Auto` chose (not one the
app asked for) fails over to SkiaSharp's own GPU view, `Auto`'s previous
choice, before the CPU:

- creation failure, under `RenderBackend = Auto` and `Gpu` (a forced GPU may
  use any GPU view when the API is the library's choice);
- a frame without a GPU context (reported on the UI thread as for any GPU
  surface; late reports from the released Metal surface are ignored);
- the first-paint watchdog (3 s, `RenderBackend = Auto` only).

The replacement gets its own first-paint watch, only its failure gives up the
GPU (R4's path), and the failover lasts for the handler connection: `Auto`
keeps SkiaSharp's view until the handler reconnects, while an explicit
`GpuApi = Metal` tries Metal again. Under a forced `Gpu`, a property change
that can create neither view throws and keeps the current surface (R4/R5
contract); a frame failure that finds SkiaSharp's view uncreatable records
both reasons and keeps the failed surface, because a dispatched callback has
no caller to throw to. An explicit `GpuApi = Metal` keeps R5's behavior (a
failure goes to the CPU or throws). With the switch at `OpenGL` the failover
code is never reached.

Why fail over at all: an app on defaults should never end worse than before
R6. PageCurl's Metal surface is new and not device-verified; if it fails on a
device where SkiaSharp's view works, the default stays on the GPU instead of
drawing every frame on the CPU. The cost is one extra timeout when both GPU
views are silent (Metal 3 s, then SkiaSharp's view 3 s, instead of 3 s).
In the fixture's forced-Metal run with its 0.6 s timeout, the R4 watchdog
check now passes after 1.28 s (0.64 s before) within its 2.6 s bound. The
failover also keeps R5's creation-failure checks valid when the switch flips
(see below).

**Opt-back to GL.** `GpuApi = PageGpuApi.OpenGL` keeps SkiaSharp's view at
construction and at runtime, holds across a software round trip, and keeps
`Auto`'s CPU fallback. Draft release note for X1:

> On iOS and Mac Catalyst, apps that call `UsePageCurl()` now draw pages
> through a Metal view (`SKMetalView`) by default instead of SkiaSharp's
> default GPU view (an OpenGL ES `GLKView` on iOS). If the Metal view cannot
> be created, paints without a GPU context or shows no frame within 3 s, the
> view falls back to SkiaSharp's default view and then to CPU drawing. To keep
> SkiaSharp's default view, set `GpuApi = PageGpuApi.OpenGL` on each
> `PageTurnView`, on `PageCurlView.Renderer` and on `PageSpreadView.Overlay`.
> Apps that do not call `UsePageCurl()` are unchanged.

**Demo.** With the performance overlay shown, the "Metal drawing" switch now
requests `GpuApi = Metal` (on) or `GpuApi = OpenGL` (off) on all four scene
renderers, and `PAGECURL_DEMO_GPU_API=OpenGL` requests OpenGL explicitly, so
the S6 comparison and R5's evidence runs keep SkiaSharp's view for "GL"
whatever `Auto` resolves to. Hiding the overlay returns every scene to
`Auto`. With today's switch this draws exactly as before. Labels and copy
are unchanged.

## Flipping the switch (when the gate opens)

1. Set `PageTurnViewHandler.DefaultAutoGpuApi = PageGpuApi.Metal`.
2. Approve changing the existing R5 checks that pin `Auto` to GL. Confirmed by
   flipping the constant locally (not committed) and running the neutral
   runner, removing each failure to find the next: only these fail.
   - `tests/PageCurl.Maui.Tests/MetalBackendTests.cs` lines 50–51
     (`Gpu_api_property_defaults_and_validation`: `DefaultAutoGpuApi` and
     `AutoGpuApi` equal `OpenGL`).
   - Same file, lines 77–113 (`Metal_is_hosted_only_when_requested_and_available`:
     the opening block that starts from "Auto keeps SkiaSharp's own GPU view",
     switches to Metal, back to OpenGL and to `Auto` "which already resolves to
     OpenGL", and checks the creation sequence). The later blocks of that
     check pass.
   Every other neutral group, including `MetalDefaultTests`, passes with the
   switch flipped. Without R6's failover, the flip would also fail
   `Metal_creation_failure_falls_back_in_auto_and_throws_when_forced`
   (line 235, the runtime switch from a working GL surface in `Auto`), also
   confirmed locally. Natively, `PAGECURL_FIXTURE_METAL=1`
   is the flipped state for every view (it registers `UsePageCurl()` and
   resolves `Auto` to Metal); it passes with R6 (147 PASS lines, below).
3. Update the text that describes the shipped resolution: the XML docs of
   `PageGpuApi.Auto` ("Currently OpenGL on every platform") and
   `PageTurnView.GpuApi` ("`Auto` (the default) keeps SkiaSharp's own GPU
   view"), and the "`Auto` resolves to `OpenGL`" sentences in
   [architecture](../../architecture.md) and
   [platform notes](../../platform-notes.md).
4. Demo overlay (not done in R6). The overlay's backend line describes the
   request: for `Auto` it says "Backend: GL (SKGLView)". After the flip an
   Apple view on `Auto` draws with Metal, and the "Metal drawing" switch
   starts off while Metal draws (toggling it once gives an explicit choice).
   No public API reports the resolved API, so a correct line needs one (for
   example an additive read-only `ActiveGpuApi`, like `ActiveRenderBackend`).
   That change would fail the existing `PerformanceOverlayTests` expectation
   `Backend: GL` in fixture runs through the PageCurl handler: already today
   with `PAGECURL_FIXTURE_METAL=1`, and with `PAGECURL_FIXTURE_USE_PAGECURL=1`
   after the flip (the default fixture does not call `UsePageCurl()` and is
   unaffected). R6 therefore leaves the line as it is and needs the
   maintainer to approve that expectation change together with the flip. The
   switch's accessible description ("instead of the default graphics view")
   then needs a copy review with the showcase checks.

## Before/after on S5 (CPU raster harness)

The harness runs `PageCurlRenderer`, the software renderer and the
controller on the neutral target; it never constructs the PageCurl handler,
which is the only library code R6 changes, so the expected change is zero.
Built DLLs run directly (copies of `a0b3edd` and `d9bc671` builds), four full
pairs in ABBA order (after, before, before, after, after, before, before,
after), on 2026-12-06; load average 3.9 to 8.4 (an earlier "after" run
started at load 66, right after the iOS smoke, and was discarded).

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| build edge 64x64 | 867.63 | 862.33 | −0.5% | −1.0..+0.2% |
| build spread 64x64 | 955.87 | 950.09 | −0.6% | −0.8..+0.5% |
| build cone 64x64 | 783.69 | 780.22 | −0.5% | −0.8..+0.1% |
| build edge 24x32 | 124.48 | 124.91 | +0.5% | −2.9..+2.2% |
| build spread 24x32 | 137.19 | 137.12 | +0.0% | −1.5..+2.0% |
| build cone 24x32 | 100.56 | 98.23 | −2.7% | −3.0..+4.7% |
| render edge 64x64 | 12,693.47 | 12,553.38 | −1.1% | −3.7..+1.0% |
| render spread 64x64 | 13,277.85 | 13,283.58 | −0.3% | −0.9..+1.3% |
| render cone 64x64 | 8,571.78 | 8,558.48 | −0.1% | −0.6..+0.3% |
| render edge 24x32 | 8,337.01 | 8,320.64 | −0.2% | −1.8..+2.3% |
| render idle | 1,491.90 | 1,537.24 | +2.5% | +1.0..+5.1% |
| skvertices copy 64x64 | 42.77 | 42.67 | −0.5% | −1.4..+0.1% |
| skvertices copy 24x32 | 8.68 | 8.62 | −0.5% | −2.4..+0.8% |
| controller drag sample | 0.03 | 0.03 | +0.0% | +0.0..+0.0% |
| controller settle turn | 0.64 | 0.64 | +0.0% | −1.5..+1.6% |
| build adaptive edge | 48.02 | 47.99 | +0.0% | −0.7..+0.5% |
| build adaptive edge straight | 42.44 | 42.44 | +0.0% | −0.5..+0.3% |
| render adaptive edge | 12,224.99 | 12,282.95 | +0.1% | −0.6..+1.3% |
| build adaptive spread | 56.03 | 55.76 | −0.4% | −1.7..+0.2% |
| build adaptive spread early | 47.25 | 47.02 | −0.5% | −2.3..+0.0% |
| render adaptive spread | 13,458.85 | 13,373.25 | −0.6% | −2.4..+0.3% |
| build adaptive cone | 17.24 | 17.20 | −0.5% | −1.2..+0.7% |
| build adaptive cone min sine | 18.08 | 18.00 | −0.5% | −1.9..+0.8% |
| build cone min sine 64x64 | 795.02 | 792.67 | −0.4% | −0.6..+0.5% |
| render adaptive cone | 9,529.84 | 9,554.41 | −0.1% | −0.4..+1.1% |
| render adaptive mode edge | 11,764.95 | 11,710.44 | −0.5% | −0.8..+0.6% |
| render adaptive mode spread | 12,907.63 | 12,895.20 | −0.1% | −0.2..+0.1% |
| render adaptive mode cone | 9,280.89 | 9,269.88 | −0.5% | −0.9..+0.6% |
| cpu frame grid edge | 1,127.62 | 1,126.51 | −0.1% | −1.4..+1.7% |
| cpu frame grid spread | 1,241.97 | 1,237.62 | −0.5% | −2.3..+0.3% |
| cpu frame grid cone | 1,002.64 | 1,012.39 | +0.0% | −0.6..+2.4% |
| cpu frame adaptive edge | 65.17 | 65.19 | −0.4% | −2.0..+1.1% |
| cpu frame adaptive spread | 73.16 | 72.38 | −0.9% | −2.4..+0.2% |
| cpu frame adaptive cone | 33.11 | 33.77 | −0.2% | −1.3..+5.7% |
| software frame idle | 1,501.82 | 1,521.56 | +1.6% | −1.3..+3.0% |
| software frame edge | 9,205.25 | 9,190.11 | +0.0% | −1.1..+0.4% |
| software frame spread | 12,083.47 | 12,058.24 | −0.3% | −0.6..+0.0% |
| software frame cone | 8,864.24 | 8,780.27 | −0.6% | −2.2..+0.8% |
| software frame cone grid | 9,085.47 | 9,057.28 | −0.3% | −0.8..+0.3% |
| software frame cone min sine | 5,082.66 | 5,076.37 | −0.1% | −0.7..+0.7% |
| software frame cone min sine grid | 7,454.05 | 7,433.74 | −0.1% | −0.7..+0.4% |
| software full edge | 11,781.00 | 11,817.23 | +0.3% | −0.1..+0.8% |
| software full spread | 13,042.26 | 13,002.20 | −0.6% | −0.8..+0.5% |
| software full cone | 9,314.24 | 9,311.59 | −0.6% | −1.2..+1.4% |
| software full cone grid | 8,601.10 | 8,576.06 | −0.2% | −0.9..+0.0% |
| software full cone min sine | 1,400.60 | 1,420.07 | +1.3% | +0.6..+3.8% |
| software full cone min sine grid | 3,798.51 | 3,772.80 | −0.6% | −1.6..+0.1% |
| software frame edge linear upscale | 14,979.50 | 14,892.56 | −0.6% | −1.0..+0.0% |

`--compare` passed pairs 1 and 2 and flagged one scenario in each of pairs 3
(`render idle` +5.1%) and 4 (`cpu frame adaptive cone` +5.7%). Neither
touches code R6 changed; `cpu frame adaptive cone` flipped the same way in
R3, R4 and R5. Eight more ABBA pairs ran each with `--filter idle` and
`--filter "cpu frame adaptive cone"`:

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| render idle | 1,501.94 | 1,542.32 | +1.3% | −1.2..+4.6% |
| software frame idle | 1,516.06 | 1,523.17 | +0.4% | −1.2..+3.7% |
| cpu frame adaptive cone | 32.70 | 32.72 | +0.1% | −3.9..+2.9% |

No scenario regresses by more than 5% on the median of paired changes
(worst `render idle`, +2.5% over the full pairs and +1.3% over the filtered
pairs). Allocated bytes per operation are identical in every scenario and
every run.

## Tests

- Neutral MAUI runner: new group `MetalDefaultTests` (7 checks), described in
  [testing](../../testing.md#deterministic-regression-coverage). The switch at
  `OpenGL`: `Auto` asks only for OpenGL and a GPU failure goes straight to the
  canvas. At `Metal`: `Auto` hosts Metal through every entry point with the
  public default still `Auto`; platforms without Metal host SkiaSharp's view;
  `GpuApi = OpenGL` opts back at construction (three entry points) and at
  runtime, holds across a software round trip and keeps the CPU fallback;
  creation failure fails over (also under a forced `Gpu` and with SkiaSharp's
  view already hosted), both views failing ends on the canvas in one step or
  throws under a forced `Gpu` and keeps the surface, an explicit Metal request
  keeps R5's behavior; a frame without a context fails over on the UI thread
  with late frames ignored, then SkiaSharp's view failing gives up the GPU,
  and under a forced `Gpu` the failover happens and a second failure records
  without throwing; the watchdog runs twice (Metal, then the replacement with
  a full new timeout), and a replacement for a Metal surface that had painted
  is watched again; the failover lasts for the connection and a reconnected
  handler chooses Metal again.
- Mutations (each fails the runner): no failover; no first-paint reset for
  the replacement; no catch for a forced-GPU frame failure; failover not
  remembered by `Auto`; no reset on reconnect; failure not reported when
  SkiaSharp's view is already hosted; failover also for explicit Metal (fails
  an R5 check).
- Native fixture: new suite `MetalDefaultNativeTests` (3 PASS lines, 68 to
  79 ms here): with the switch in use set to Metal, `Auto` hosts the PageCurl
  Metal surface and paints with a Metal context; `GpuApi = OpenGL` restores
  SkiaSharp's view, which paints; a handler whose Metal surface cannot be
  created hosts SkiaSharp's view on the GPU, records the failure and paints;
  the demo's switch requests `Metal`/`OpenGL` explicitly while the overlay
  shows and `Auto` when it hides.
- Existing tests, goldens and assertions are unchanged.

## Commands

- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0`
  — 12 groups pass (11 before plus `MetalDefaultTests`); goldens unchanged.
- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release`
  — 17 groups pass (Core unchanged).
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release` for
  `net10.0`, `net10.0-android`, `net10.0-ios`, `net10.0-maccatalyst` —
  0 warnings, 0 errors.
- `bash tools/test-package-consumer.sh` — pass (packs and validates against
  0.1.2; no public API change).
- Demo builds: `net10.0-maccatalyst` Debug, `net10.0-ios` Release
  (`iossimulator-arm64`), `net10.0-android` Release — 0 warnings.
- Native Apple fixture (Release, `tools/run-native-fixture.py`), before
  (`a0b3edd`, built in a separate worktree) and after, same machine and
  session. Every before line is present after (timing values aside), plus
  the three R6 lines:

  | Mode | Before PASS | After PASS |
  | --- | ---: | ---: |
  | default | 143 | 146 |
  | `PAGECURL_FIXTURE_USE_PAGECURL=1` | 143 | 146 |
  | `PAGECURL_FIXTURE_METAL=1` | 144 | 147 |

  Every run, before and after, exited 1 only on the known local
  `ReaderExampleTests` "Accessibility traversal failed" host failure, which
  runs last. Default run 64 s here; the new suite adds under 0.1 s.
- `SIMCTL_CHILD_PAGECURL_DEMO_GPU_API=OpenGL IOS_SMOKE_OUTPUT=<scratch> ./tools/ios-smoke.sh`
  — exit 1: build, install, launch and light/dark screenshots completed on
  the iPhone 17 Pro simulator, then the gesture stage stopped on the known
  missing `SimulatorKit.framework`, as in earlier records. The light
  screenshot shows the Single page drawn and the overlay line "Backend: GL
  (SKGLView)" (5 frames painted): the demo's explicit OpenGL path.
- `tests/PageCurl.Benchmarks` built DLLs with `--markdown` and `--compare`, as above.
- `bash tools/check-workflow-projects.sh` — OK.

Not run: devices; Android and Windows runtime; real touches on either GPU
view (simulator gestures need the missing `SimulatorKit`); the iOS smoke with
the switch flipped (the overlay labels `Auto` as GL, so a screenshot cannot
tell the views apart; `PAGECURL_FIXTURE_METAL=1` is the flipped native
evidence); `tools/test-quick-start.sh` (no documented example changed); the
real-input replay of the `pagecurl-showcase-checks` skill (no copy or label
changed).

## Device checks that open the gate (maintainer)

No device numbers exist. Use the Release demo (it calls `UsePageCurl()`),
Options → Performance overlay → "Metal drawing" (on: Metal view, off:
SkiaSharp's view, both explicit since R6).

1. **Metal vs GL on iPhone.** On a recent iPhone and an older one (for
   example A13 or earlier), run "Turn 20 pages" in Single and in Spread with
   Metal drawing off and on, three times each, alternating (off, on, on, off,
   off, on). Record run time, frames, paint average and worst, and maximum
   allocation per frame in the
   [performance baseline](../perf-baseline-2026-11/README.md). The gate
   opens when Metal's median run time and average and worst paint are no
   worse than GL's by more than 5% on both iPhones, with at least as many
   frames per run.
2. **Mac.** Repeat check 1 on a Mac (Catalyst). Both views are Metal there;
   they should match within 5% (R5 measured 0 to 1.2% in the fixture).
3. **Real touches on the Metal view.** Drag from edges and corners in all
   four scenes, flick, cancel mid-drag and drag with two fingers, with Metal
   drawing on: each turn completes or returns once, haptics fire once, and
   taps and scrolling on live content outside the page still work.
4. **Flipped build, first frame.** Build the demo with
   `DefaultAutoGpuApi = PageGpuApi.Metal` (a one-line local change). Launch
   cold and warm, and background and foreground the app right after launch:
   the page must never stay blank. In Xcode's view debugger the page view is
   an `SKMetalView` inside the PageCurl container (the overlay still says
   "GL" for `Auto`, see flip step 4). If the first page always shows its
   frames before 1.5 s, note it: the surface-recovery retry can then go for
   Metal.
5. **Idle cost.** With Metal drawing on and the app idle on a page, Instruments
   (Metal System Trace or Time Profiler) shows no frames drawn and no display
   link running.
6. **ProMotion.** With R2's 120 Hz switch still off, settling stays at 60 Hz
   on both views; recheck both views when R2's gate is resolved.

When checks 1 to 5 pass, flip the switch as described above and record the
numbers here.
