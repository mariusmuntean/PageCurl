# R2 — Display-synchronized frame clock (2026-12-05)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs, built-in ProMotion display), macOS 27.2.1, .NET SDK 10.0.404, Release,
Xcode 27.0 through `DEVELOPER_DIR` for Apple builds. Implementation: `094d5a0`
(library, MAUI tests, native fixture). Before: `1336fac`.

## Status: implemented; 120 Hz is a Gate and stays off

The plan gates R2's 120 Hz behavior on device evidence. The display-
synchronized clocks ship on (`FrameClock.UseDisplayClockByDefault = true`)
with the same 60 frames per second cap as the 16 ms timer they replace.
Settling above 60 fps is implemented behind the internal switch
`FrameClock.HighRefreshRateByDefault`, which stays `false` until the device
checks below pass. No public API changed. Progress row:
`blocked: device evidence (impl 094d5a0)`.

## What changed

- **Abstraction.** `PageTurnView` drives settling through an internal
  `IFrameClock` created by `FrameClock.CreateDefault(IDispatcher)`:
  `DisplayLinkFrameClock` (`CADisplayLink` on the main run loop, iOS and Mac
  Catalyst), `ChoreographerFrameClock` (UI-thread `Choreographer`, Android),
  `CompositionTargetFrameClock` (`CompositionTarget.Rendering`, Windows) and
  `DispatcherFrameClock` (the previous `Dispatcher.StartTimer(16 ms)`, neutral
  target and switch-off fallback). Tests inject a clock through the internal
  `PageTurnView.FrameClockFactory`.
- **Physics unchanged.** Each tick still samples `AnimationTimestampProvider`
  and passes the elapsed time to `PageTurnController.Tick`; the generation
  guard and `_animationLoopActive` semantics are unchanged.
- **Runs only while settling.** One native source per run (a link, a frame
  callback or an event handler), created when a settle starts and ended when
  the view's callback reports idle, on `CancelInteraction` and on handler
  teardown, which also disposes the clock. Idle views create no clock and run
  no loop; drags paint on demand as before.
- **Thread safety.** Run state (session token, disposed flag, pacer) is under
  a lock; `Start`, `Stop` and `Dispose` may be called from any thread. Native
  work is marshalled to the UI thread. The view's callback runs outside the
  lock, so completion handlers may stop or start runs. A native frame whose
  session is stale ends its own source instead of reaching the view. After
  `Stop` returns no new callback for that run begins; one already executing on
  the UI thread may finish (its generation check then discards it).
- **Pacing.** `FramePacer` delivers a display frame when it is within half a
  display interval of the next due time and advances the due time by a fixed
  step: average rate never exceeds the cap, delivery stays on vsync (every
  other frame at 120 Hz, two of three at 90 Hz), a stall restarts the
  schedule instead of bursting, and repeated timestamps
  (`CompositionTarget.Rendering` can repeat one) are dropped. On Apple the
  link also asks for the cap through `PreferredFrameRateRange` (60/60/60, or
  80/120/120 with high refresh allowed).

## Native evidence on this Mac (not a device)

The native fixture's `PERF_R2` probe settles one programmatic turn on a GL
`PageTurnView` (600 by 800 images) with each clock and records tick
intervals (callback time, so it includes run-loop scheduling). Three runs:

| Run | Clock | Ticks | Mean ms | p95 ms | Max ms | SD ms | Settle ms |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | display link (60) | 34 | 16.65 | 16.69 | 16.71 | 0.08 | 552 |
| 1 | dispatcher timer | 32 | 17.41 | 18.14 | 18.15 | 0.63 | 558 |
| 1 | display link (120 allowed) | 67 | 8.33 | 8.37 | 8.38 | 0.02 | 553 |
| 2 | display link (60) | 33 | 16.67 | 16.69 | 16.70 | 0.01 | 551 |
| 2 | dispatcher timer | 32 | 17.28 | 18.15 | 18.16 | 0.66 | 561 |
| 2 | display link (120 allowed) | 67 | 8.29 | 9.36 | 9.86 | 0.80 | 560 |
| 3 | display link (60) | 33 | 16.67 | 16.68 | 16.69 | 0.01 | 551 |
| 3 | dispatcher timer | 32 | 17.53 | 18.15 | 18.17 | 0.55 | 565 |
| 3 | display link (120 allowed) | 66 | 8.33 | 8.36 | 8.37 | 0.02 | 556 |

The display link ticks on the 60 Hz grid of a 120 Hz panel (16.67 ms, SD
0.01 to 0.08 ms); the timer drifts (17.3 to 17.5 ms mean, 18.2 ms p95, SD
0.55 to 0.66 ms), which is the judder the item removes. With 120 Hz allowed,
the link ticked at 8.3 ms and painted 66 to 67 frames per settle on this Mac
(ProMotion, no Info.plist key needed on Mac). Settle durations are equal, as
expected with unchanged physics. Timing is recorded, not asserted.

## Before/after on S5 (CPU raster harness)

The harness calls `PageCurlRenderer` and `PageTurnController` directly; R2
changes neither (only `PageTurnView`, the new clock files and the project
file differ from `1336fac`), so the expected change is zero. Built DLLs run
directly, four full pairs in ABBA order (after, before, before, after, after,
before, before, after), load average 4.3 to 9.3 (other desktop apps running).

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| build edge 64x64 | 869.02 | 863.33 | −0.6% | −1.5..+0.3% |
| build spread 64x64 | 958.01 | 952.03 | −0.4% | −1.4..+0.2% |
| build cone 64x64 | 778.61 | 776.75 | −0.3% | −1.0..+0.7% |
| build edge 24x32 | 124.72 | 126.19 | +0.7% | −1.6..+1.7% |
| build spread 24x32 | 141.07 | 138.71 | −1.9% | −2.8..+0.4% |
| build cone 24x32 | 101.66 | 100.79 | −1.9% | −6.7..+0.1% |
| render edge 64x64 | 12,613.95 | 12,702.49 | +0.7% | −2.3..+3.0% |
| render spread 64x64 | 13,363.00 | 13,183.42 | −0.6% | −1.9..+0.3% |
| render cone 64x64 | 8,568.99 | 8,557.21 | +0.2% | −1.6..+0.7% |
| render edge 24x32 | 8,390.64 | 8,296.11 | −0.6% | −2.7..+0.7% |
| render idle | 1,452.30 | 1,488.49 | +1.8% | −1.9..+5.9% |
| skvertices copy 64x64 | 43.30 | 42.69 | −1.4% | −2.7..+2.0% |
| skvertices copy 24x32 | 8.64 | 8.65 | −0.5% | −1.1..+1.6% |
| controller drag sample | 0.03 | 0.03 | +0.0% | +0.0..+0.0% |
| controller settle turn | 0.65 | 0.64 | −1.5% | −4.5..+1.6% |
| build adaptive edge | 48.02 | 47.92 | −0.2% | −0.6..+0.5% |
| build adaptive edge straight | 42.38 | 42.45 | +0.1% | −0.2..+0.7% |
| render adaptive edge | 12,227.45 | 12,128.76 | −0.6% | −1.4..+0.6% |
| build adaptive spread | 55.97 | 55.91 | −0.0% | −0.6..+0.2% |
| build adaptive spread early | 47.30 | 47.16 | −0.1% | −0.6..−0.0% |
| render adaptive spread | 13,528.74 | 13,411.94 | −0.7% | −1.9..+0.4% |
| build adaptive cone | 17.27 | 17.19 | −0.8% | −1.2..+0.8% |
| build adaptive cone min sine | 18.07 | 18.08 | −0.3% | −1.4..+0.7% |
| build cone min sine 64x64 | 795.14 | 792.65 | −0.3% | −1.0..+0.7% |
| render adaptive cone | 9,634.15 | 9,541.32 | −0.6% | −1.3..+0.4% |
| render adaptive mode edge | 11,806.90 | 11,766.15 | −0.5% | −0.5..−0.2% |
| render adaptive mode spread | 13,036.06 | 12,925.33 | −0.4% | −2.4..+0.2% |
| render adaptive mode cone | 9,362.08 | 9,226.07 | −1.0% | −2.5..−0.5% |
| cpu frame grid edge | 1,140.28 | 1,135.74 | −0.2% | −1.8..+1.8% |
| cpu frame grid spread | 1,238.78 | 1,239.28 | +0.4% | −0.4..+1.7% |
| cpu frame grid cone | 1,025.30 | 1,025.36 | +0.4% | −3.1..+3.3% |
| cpu frame adaptive edge | 65.25 | 66.03 | +1.2% | +0.5..+1.8% |
| cpu frame adaptive spread | 72.76 | 73.01 | +0.5% | +0.2..+0.7% |
| cpu frame adaptive cone | 34.68 | 34.59 | +0.3% | −5.5..+5.8% |

`--compare` passed for pairs 2 and 3 and failed for one row each in pair 1
(`cpu frame adaptive cone` +5.8%) and pair 4 (`render idle` +5.9%); the same
rows improved in other pairs. Eight more ABBA pairs ran each with `--filter`:

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| cpu frame adaptive cone | 32.10 | 32.15 | +0.3% | −0.2..+4.9% |
| render idle | 1,429 | 1,360 | +12.9% | −13.3..+16.5% |

`render idle` is bimodal on this host in short filtered runs: each binary
landed near 1,320 to 1,340 µs or near 1,435 to 1,540 µs (before: four slow
of eight; after: three slow of eight), so paired ratios swing ±15% while the
per-binary median is 4.9% lower after. The scenario runs only
`PageCurlRenderer`, whose source is identical in both builds. No scenario
regresses by more than 5% on the full-run medians; allocated bytes per
operation are identical in every scenario and every pair.

## Tests

- MAUI: new group `FrameClockTests` (16 checks), listed in
  [testing](../../testing.md#deterministic-regression-coverage). It drives a
  manual `FrameClock` subclass and the neutral dispatcher fallback, including
  a cross-thread `Stop` during a running frame, a 4-thread start/stop race
  with a concurrent frame pump (20 rounds) and zero allocations over 256
  paced frames.
- Mutations, each caught: no clock `Stop` on cancel; no clock release on
  teardown; the frame callback run under the lock (deadlocks the cross-thread
  check); the run not cleared when the view goes idle; no stale-session check;
  no stall clamp in the pacer.
- Native fixture: four new assertions (display link, dispatcher timer and
  120 Hz setting each settle and stop when idle with the expected link range;
  teardown mid-settle disposes the clock and invalidates the link) and the
  `PERF_R2` line.
- Existing tests, goldens and assertions are unchanged, including
  `Delayed_animation_timer_advances_by_elapsed_time`, which still sees the
  16 ms timer on the neutral target. All 31 golden cases pass.

## Commands

- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 9 groups pass
- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release` — 17 groups pass (Core unchanged)
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release` for
  `net10.0` (neutral), `net10.0-android`, `net10.0-ios`, `net10.0-maccatalyst`
  — 0 warnings, 0 errors; each platform assembly contains its clock
- `bash tools/test-package-consumer.sh` — pass (packs with validation against 0.1.2)
- Demo builds: `net10.0-android` Release, `net10.0-ios` Release
  (`iossimulator-arm64`), `net10.0-maccatalyst` Debug — 0 warnings, 0 errors
- Native Apple fixture (Release, `tools/run-native-fixture.py`): three runs of
  `094d5a0`, each 127 PASS with all R2 checks passing, and each exited 1 on the
  known `ReaderExampleTests` "Accessibility traversal failed" host failure
  (the AX tree repeats `AXApplication` at every depth). `1336fac` built and
  run three times in the same session: 123 PASS and the same failure each
  time; its PASS lines equal R2's minus the four R2 checks. The reader suite
  runs last; R2's checks run before it.
- `tests/PageCurl.Benchmarks` with `--markdown`, `--filter` and `--compare`, as above

Not run: Windows build (needs a Windows host; `FrameClock.Windows.cs`
compiles only in the Windows CI job), `tools/test-quick-start.sh` (no
documented example changed), `tools/ios-smoke.sh`, Android or iOS runtime,
devices.

## Risks for device validation

- Android: `Choreographer` is captured on the UI thread when a run begins; a
  view whose dispatcher is not the main looper's would post to that thread's
  Choreographer. On 90 and 144 Hz panels the 60 fps cap delivers two of three
  or two of five frames, so intervals alternate (11/22 ms at 90 Hz) as the
  old timer's presentation did; pacing is phase-locked instead of drifting.
- Windows: `CompositionTarget.Rendering` keeps the UI thread rendering every
  frame while subscribed; the handler is removed when the turn settles. Not
  compiled or run on this host.
- Apple: `PreferredFrameRateRange` 60/60/60 asks for a fixed 60 Hz. iOS may
  still lower it (Low Power Mode, thermal state); physics use elapsed time,
  so turns keep their duration.

## Device check needed (maintainer)

Release demo, Single scene, performance overlay on. On a ProMotion iPhone, a
60 Hz iPhone, a 90 or 120 Hz Android device and a 60 Hz Android device:

1. Default build: run **Turn 20 pages** three times. Record average and
   worst frame ms. In Xcode Instruments (Core Animation or Animation Hitches)
   or Android GPU Inspector / `adb shell dumpsys gfxinfo <package> framestats`,
   record frame intervals during settles: expect a steady 16.7 ms with no
   hitches, and no frames at all while idle.
2. Compare with `FrameClock.UseDisplayClockByDefault = false` (one-line local
   change, the old timer) for the same runs.
3. 120 Hz gate: set `FrameClock.HighRefreshRateByDefault = true`, and on the
   iPhone add `CADisableMinimumFrameDurationOnPhone` = `true` to the demo's
   Info.plist. Expect 8.3 ms settle intervals on ProMotion and on 120 Hz
   Android, the same turn duration, and no rise in worst frame ms or thermal
   throttling over five minutes of continuous turning. Also check the iPhone
   without the key stays at 60 Hz.
4. Lifecycle: start a turn and immediately switch scenes, background the app
   and rotate mid-settle; check for no further frame callbacks (Instruments or
   a log breakpoint) and no crash.

If step 3 passes on both platforms, flip `HighRefreshRateByDefault` to
`true` and document the Info.plist key as required for iPhone apps.

## Addendum (2026-12-07): public opt-in `PreferHighRefreshRate`

Implementation: `cd56e50`, on top of `92a8ab4`. The 120 fps cap is now a
public, per-view opt-in, `PageTurnView.PreferHighRefreshRate` (bindable
`bool`, default `false`). The view sets its clock's cap from the property each
time a run starts, so a change applies from the next turn or settle on the
same view and clock; a running settle keeps its cap; the dispatcher timer
ignores it. `FrameClock.HighRefreshRateByDefault` stays `false` and is now the
property's default for views that do not set it, so the gate is unchanged:
nothing above 60 fps ships unless an app opts in. The demo's Benchmark scene
has a "120 Hz" switch (also `PAGECURL_DEMO_HIGH_REFRESH=true`), its overlay
shows "Frame cap: N fps requested, M active (K Hz screen)", and the demo's iOS
Info.plist now declares `CADisableMinimumFrameDurationOnPhone`. For the device
check above, step 3 needs no code change: turn the switch on.

Evidence on the Mac described above, Xcode 27.0 through `DEVELOPER_DIR`:

- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release` — 17 groups pass
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 0 warnings, 0 errors
- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` —
  13 groups pass, goldens unchanged (31 grid, 23 adaptive, 31 software,
  62 lighting). New checks in `FrameClockTests` and `PublicApiTests`; removing
  the view's cap assignment fails them ("Expected 120, but was 60").
- `bash tools/test-package-consumer.sh` — pass
- `dotnet pack` Core and MAUI (`net10.0`, Android, iOS, Mac Catalyst) — pass,
  package validation against 0.1.2 with no suppressions (only the documented
  informational WinUI reference messages)
- Demo `net10.0-ios` Release (`iossimulator-arm64`) and `net10.0-android`
  Release — 0 warnings, 0 errors; the built iOS app's Info.plist has the key
- `bash tools/build-docs.sh` — pass, 0 warnings
- Native fixture (Release, `tools/run-native-fixture.py`), two runs of
  `cd56e50`: 157 `PASS`, then exit 1 on `SnapshotCaptureTests`
  ("red {100, 100}: single pass differs by 6"), which stops the run before the
  render-backend, Metal, lighting and reader suites. The base `92a8ab4`, built
  and run the same way, fails identically (156 `PASS`, the one fewer being the
  new R2 check), so the failure predates this change and is not classified
  further here. A local copy of `cd56e50` with only the snapshot-capture suite
  removed from `FixturePage` ran every remaining suite: 182 `PASS` and
  `PASS all native suites` (the known reader accessibility failure did not
  occur in that run). R2 lines in all three runs: the three settle probes,
  teardown, and the new check that toggling the property off, on and off
  gives link ranges 60/60/60, 80/120/120 and 60/60/60 on one clock. `PERF_R2`
  with the property on: 64 to 66 ticks at 8.36 to 8.63 ms mean per settle,
  against 33 to 34 at 16.5 to 16.9 ms with it off.

Not run: devices of any kind, the iOS simulator, Windows, and the
`pagecurl-showcase-checks` real-input replay (no computer-control tool in
this session).
