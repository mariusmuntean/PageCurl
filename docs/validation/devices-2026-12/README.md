# Device checks, December 2026

Device evidence for the open checks listed in the
[0.2.0 release record](../release-0.2.0-2026-12/README.md#device-checks-still-needed).
Procedures: the [performance baseline](../perf-baseline-2026-11/README.md#device-numbers-maintainer)
and the [D3 device procedure](../d3-2026-12/README.md#device-procedure-for-the-gated-checks).
No shipped default was changed. Gate results below say what the evidence
shows against each Gate's written criterion; the maintainer decides.

## Status: in progress

| Device | Status |
| --- | --- |
| iPhone 17 Pro | partial: S6, R6 (Single, Spread), R7 (Single) recorded; the rest is open |
| Samsung Galaxy S24 | S6, G4 (edge, cone), R2 60 and 120 Hz, R7 (Single, Spread), D1 memory, lifecycle (part), accessibility labels recorded; gestures not verified |
| Android emulator (R4 fallback only) | not yet run |
| iPhone 12 | not yet run (default app installed; it was unlocked at 22:51) |
| Mac (M1 Pro, Mac Catalyst) | not yet run |
| Windows | out of scope (no device) |

## Build and method

- Source: `8b40445` for the runs of 2026-12-07 (the evidence commits change
  documentation only). Runs from 2026-12-08 use `f0c60fc` (adds the Android
  disconnect fix and the public `PreferHighRefreshRate` with the demo's
  "120 Hz" Benchmark switch); each section says which build it used.
- iOS: `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-ios -p:RuntimeIdentifier=ios-arm64`
  with `DEVELOPER_DIR=/Applications/Xcode-27.0.0.app/Contents/Developer`,
  .NET SDK 10.0.404; 0 warnings. Signed automatically with the team's
  existing development profile; no project file changed. Installed with
  `xcrun devicectl device install app`.
- Two ways to run "Turn 20 pages":
  - **Launch variables** (Benchmark scene): `xcrun devicectl device process launch --console -e '{"PAGECURL_DEMO_SCENE":"Benchmark","PAGECURL_DEMO_SCRIPTED_TURNS":"20",...}'`;
    the numbers are the app's `PAGECURL_DEMO_RUN` line. One launch per run.
  - **UI-test driver** (Single and Spread, switches, Anchor): a throwaway
    XCUITest runner (not committed) that taps the demo's own controls by
    their accessible names: opens the scene, turns on "Show the performance
    overlay", toggles the compared switch or picker, returns to the first page
    with Previous, taps "Run twenty programmatic page turns and report frame
    times", closes Options and then waits without querying the app until the
    run should be over, so the driver does not load the device while it
    measures. It then reads the overlay's text. One app launch per sequence;
    settings alternate A, B, B, A, A, B, with about 8 s idle between runs.
- "Paint" is the overlay's CPU paint time per frame. Frames per run are the
  run line's frames. Dropped frames were not measured with Instruments; the
  frame rate below is frames divided by run time.
- Medians are over the three runs of each setting.

## iPhone 17 Pro

iPhone 17 Pro (iPhone18,1, ProMotion), iOS 27.2.1 (24B156), connected over
the local network, Developer Mode on, dark appearance, unlocked. Charging
state and brightness were not controlled from here.

### S6 baseline (default build)

| Scene | Run | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B | Vertices | Backend, mesh, lighting |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- | --- |
| Single | 1 | 12.5 | 751 | 3.6 | 12.5 | 264 | 25,344 of 26,112 | GL (SKGLView), grid 64×64 auto, per vertex auto |
| Single | 2 | 12.5 | 746 | 3.6 | 6.2 | 264 | 25,344 of 26,112 | same |
| Single | 3 | 12.6 | 750 | 3.6 | 5.7 | 264 | 25,344 of 26,112 | same |
| Spread | 1 | 14.6 | 837 | 2.5 | 6.1 | 648 | 24,576 of 26,112 | same |
| Spread | 2 | 14.5 | 836 | 2.5 | 5.4 | 264 | 24,576 of 26,112 | same |
| Spread | 3 | 14.7 | 843 | 2.6 | 5.6 | 264 | 24,576 of 26,112 | same |

Medians: Single 12.5 s, 750 frames, 3.6 / 6.2 ms; Spread 14.6 s, 837
frames, 2.5 / 5.6 ms. About 60 frames per second: without R2's 120 Hz switch
and Info.plist key the display link stays at 60 Hz on this ProMotion phone.
The D8 high-detail page 07 is part of every run (the run ends on 07 / 08).

### R6 and R5: Metal against GL (default build, "Metal drawing" switch)

A = Metal drawing off (GL, `SKGLView`), B = on (Metal, `SKMetalView`).

| Scene | Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| Single | 1 | A GL | 12.6 | 750 | 3.6 | 13.1 | 648 |
| Single | 2 | B Metal | 11.3 | 676 | 3.6 | 10.7 | 264 |
| Single | 3 | B Metal | 11.3 | 675 | 4.1 | 10.8 | 264 |
| Single | 4 | A GL | 12.5 | 744 | 3.6 | 6.3 | 264 |
| Single | 5 | A GL | 12.5 | 749 | 3.6 | 5.8 | 264 |
| Single | 6 | B Metal | 11.3 | 674 | 4.0 | 9.5 | 264 |
| Spread | 1 | A GL | 14.5 | 836 | 2.6 | 7.4 | 648 |
| Spread | 2 | B Metal | 14.2 | 676 | 3.1 | 6.5 | 264 |
| Spread | 3 | B Metal | 14.1 | 678 | 3.1 | 6.0 | 264 |
| Spread | 4 | A GL | 14.7 | 835 | 2.5 | 5.9 | 264 |
| Spread | 5 | A GL | 14.5 | 833 | 2.5 | 6.0 | 264 |
| Spread | 6 | B Metal | 14.3 | 675 | 3.0 | 5.4 | 264 |

| Scene | Median GL | Median Metal | Run time | Paint avg | Paint worst | Frames |
| --- | --- | --- | --- | --- | --- | --- |
| Single | 12.5 s, 749 fr, 3.6 / 6.3 ms | 11.3 s, 675 fr, 4.0 / 10.7 ms | −9.6% (pass) | +11% (fail) | +70% (fail) | fewer (fail) |
| Spread | 14.5 s, 835 fr, 2.5 / 6.0 ms | 14.2 s, 676 fr, 3.1 / 6.0 ms | −2.1% (pass) | +24% (fail) | 0% (pass) | fewer (fail) |

R6 Gate criterion ("Metal's median run time and average and worst paint no
worse than GL's by more than 5% on both iPhones, with at least as many frames
per run"): **fails on the iPhone 17 Pro** (paint average in both scenes, paint
worst in Single, frames in both). In Spread, Metal drew about 48 frames per
second (676 frames in 14.2 s) against GL's 58, so Metal also presents fewer
frames during the same turns; in Single, Metal's turns end sooner (11.3 s
against 12.5 s for the same 20 turns) at 60 frames per second. R5 check 5
(allocation): the maximum per frame is 264 B for both views once the first
run's texture uploads are past (GL's first run in each sequence shows 648 B).

### R7: lighting off against on (default build, "Lighting effects" switch)

A = off (per vertex), B = on (shader, GPU). GL view.

| Scene | Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| Single | 1 | A off | 12.6 | 750 | 3.6 | 10.8 | 648 |
| Single | 2 | B on | 12.5 | 751 | 3.3 | 5.8 | 264 |
| Single | 3 | B on | 12.5 | 750 | 3.3 | 6.5 | 264 |
| Single | 4 | A off | 12.5 | 749 | 3.6 | 6.2 | 264 |
| Single | 5 | A off | 12.5 | 745 | 3.6 | 6.1 | 264 |
| Single | 6 | B on | 12.5 | 748 | 3.3 | 5.6 | 264 |

Medians: off 12.5 s, 749 frames, 3.6 / 6.2 ms; on 12.5 s, 750 frames,
3.3 / 5.8 ms. R7 criterion (on's median paint average and worst within 5% of
off's, at least as many frames): **passes in Single on the iPhone 17 Pro**.
GPU time is not in the paint timer; frames per run are equal. Spread, Metal
and the look of the lighting are not yet recorded.

### Observations

- At launch the log shows five groups of `Failed to bind EAGLDrawable ... to
  GL_RENDERBUFFER 1` / `Failed to make complete framebuffer object 8cd6`
  within the first 1.5 s (15 lines), then none during runs. Pages drew
  normally in every screenshot. Likely GL views laid out before they have a
  size; not investigated further.

## Samsung Galaxy S24

Samsung Galaxy S24 (SM-S921B, Exynos 2400), Android 14
(UP1A.231005.007.S921BXXS3AXFE), 1080 × 2340, display modes up to 120 Hz,
Samsung "Motion smoothness" adaptive (`refresh_rate_mode` 1); the display
reported 120 Hz (VSYNC period 8.33 ms) while the demo ran. USB powered,
light appearance, kept awake with `adb shell svc power stayon usb` (the
earlier `stay_on_while_plugged_in` value 15 was restored afterwards). This is a
flagship, not the mid-range phone the plan names for G4.

Build: `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-android`
(0 warnings), the signed APK installed with `adb install -r`.

Method: the Release APK is not debuggable, so `debug.mono.env` launch
variables are ignored (checked: the app opened without them). A throwaway
Python driver (not committed) taps the demo's own controls through
`adb shell input` at the positions `uiautomator dump` reports, with the same
sequence as the iOS driver (overlay on, compared setting, Previous to the
first page, "Turn 20 pages", close Options, wait without dumping, read the
overlay). `dumpsys gfxinfo` counts no frames for the page (the GL view's
frames do not pass through the app's HWUI renderer), so frame intervals come
from `dumpsys SurfaceFlinger --latency` on the app window's layer, sampled
once in the middle of a run (its last 128 presents, about 1.5 s).

### Finding: changing the Benchmark mesh crashes the app on Android

Choosing Grid or Adaptive in Benchmark → Options → Mesh closed the app
("Page Curl Demo keeps stopping"), twice in a row. `adb logcat -b crash`:

```text
FATAL EXCEPTION: main
Process: de.marius.PageCurlDemo
android.runtime.JavaProxyThrowable: [System.InvalidOperationException]: PlatformView cannot be null here
  at Microsoft.Maui.Handlers.ViewHandler`2[[PageCurl.Maui.PageTurnView ...],[Android.Widget.FrameLayout ...]].get_PlatformView
  at PageCurl.Maui.PageTurnViewHandler.RemovePlatformChild
  at PageCurl.Maui.PageTurnViewHandler.ReleaseSurface
  at PageCurl.Maui.PageTurnViewHandler.DisconnectHandler
  at Microsoft.Maui.Handlers.ViewHandler.OnDisconnectHandler
  at Microsoft.Maui.Handlers.ElementHandler.DisconnectHandler
  at PageCurl.Demo.MainPage.ReplaceBenchmarkView
  at PageCurl.Demo.MainPage.OnBenchmarkMeshChanged
  at Microsoft.Maui.Controls.Picker.OnSelectedIndexChanged
```

The Android (and Windows) `RemovePlatformChild` in `PageTurnViewHandler`
reads the handler's `PlatformView`, which MAUI has already cleared when
`DisconnectHandler(platformView)` runs; the Apple version does not read it.
Any disconnect of a `PageTurnView` handler on Android therefore throws, not
only the demo's mesh picker. Not fixed here (a fix is being made separately).
Follow-up: once the fix is merged, re-check the Android mesh picker
(Benchmark → Options → Mesh, Grid and Adaptive) on this phone.

**Re-check at `f0c60fc`** (includes the fix `35ada6f`), 2026-12-08, same
phone, Release APK built from `f0c60fc` (0 warnings): in Benchmark, Mesh set
through the picker to Grid, Adaptive, Automatic, Adaptive and Grid in turn.
The process id stayed the same, the overlay's mesh line followed each choice
("grid 64×64", "adaptive (strips and wedges)", "grid 64×64, auto"), the
backend stayed "GL (SKGLView)", Next then turned the page ("02 / 08, Turn
complete"), and `adb logcat -b crash` was empty. **The crash is fixed on
this phone.**

Because of the crash, G4 on Android compares two builds instead of the
picker: the default APK (grid) and a throwaway APK with
`PageCurlRenderer.AutoTessellation = PageMeshTessellation.Adaptive` (the
one-line change the [G4 record](../g4-2026-12/README.md#device-evidence-needed-maintainer)
describes), reinstalled before each run, order A, B, B, A, A, B, in the
Benchmark scene with Mesh "Automatic".

### S6 baseline (default build)

| Scene | Run | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B | Vertices | Backend, mesh, lighting |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- | --- |
| Single | 1 | 11.2 | 716 | 9.7 | 17.4 | 888 | 25,344 of 26,112 | GL (SKGLView), grid 64×64 auto, per vertex auto |
| Single | 2 | 11.2 | 715 | 9.8 | 18.2 | 312 | 25,344 of 26,112 | same |
| Single | 3 | 11.2 | 717 | 9.8 | 35.6 | 312 | 25,344 of 26,112 | same |
| Spread | 1 | 13.3 | 738 | 9.7 | 38.0 | 888 | 24,576 of 26,112 | same |
| Spread | 2 | 13.4 | 747 | 9.7 | 16.6 | 312 | 24,576 of 26,112 | same |
| Spread | 3 | 13.4 | 742 | 9.6 | 16.8 | 312 | 24,576 of 26,112 | same |

Medians: Single 11.2 s, 716 frames, 9.8 / 18.2 ms; Spread 13.4 s, 742
frames, 9.7 / 16.8 ms. About 64 and 55 frames per second. Paint time per
frame is about 2.7 times the iPhone 17 Pro's (CPU time to build and submit
the 25,000-vertex grid mesh), and single worst frames reach 35 to 38 ms.

### R2 at 60 Hz (default build, display at 120 Hz)

Present intervals of the app window during the S6 runs above
(`dumpsys SurfaceFlinger --latency`, 125 intervals per sample, binned to the
nearest 4.17 ms):

| Run | Median ms | 90th pct ms | Max ms | Intervals near 8.3 / 16.7 / 25 ms / longer |
| --- | ---: | ---: | ---: | --- |
| Single 1 | 16.60 | 16.70 | 25.03 | 61 / 62 / 2 / 0 |
| Single 2 | 16.56 | 16.70 | 25.01 | 58 / 66 / 1 / 0 |
| Single 3 | 16.56 | 16.71 | 24.99 | 61 / 62 / 2 / 0 |
| Spread 1 | 16.60 | 16.71 | 108.37 | 60 / 62 / 1 / 3 (67, 83, 108) |
| Spread 2 | 16.45 | 16.69 | 108.31 | 63 / 60 / 0 / 3 (50, 83, 108) |
| Spread 3 | 16.59 | 16.72 | 116.63 | 61 / 62 / 0 / 3 (83, 108, 117) |

The window does not present at a steady 16.7 ms: about half its intervals
are one 120 Hz vsync (8.3 ms), so the layer receives more buffers than the
page paints (about 80 presents per second against about 64 paints); the
extra presents are probably the rest of the window (overlay and labels)
redrawing between page frames. Spread samples include gaps of 50 to 117 ms.
R2's criterion for 60 Hz ("a steady 16.7 ms with no hitches") is **not met
as measured**; the old-timer comparison was trimmed, so whether this differs
from before R2 is unknown.

### G4: grid against adaptive (two builds, Benchmark, Mesh "Automatic")

A = default build (grid), B = throwaway build with adaptive as the
automatic mesh. Each run follows a fresh install, so every run's maximum
allocation includes the first texture uploads. "Cone" runs set Anchor
"Bottom right" first; the cone pose shows in the adaptive vertex count
(1,092 of 2,376 against 1,098 for edge turns).

| Turn | Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B | Last active vertices |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: | --- |
| Edge | 1 | A grid | 11.2 | 714 | 9.8 | 38.9 | 888 | 25,344 of 26,112 |
| Edge | 2 | B adaptive | 11.2 | 712 | 2.0 | 17.6 | 688 | 1,098 of 2,376 |
| Edge | 3 | B adaptive | 11.2 | 713 | 2.0 | 17.0 | 688 | 1,098 of 2,376 |
| Edge | 4 | A grid | 11.2 | 714 | 9.8 | 34.5 | 888 | 25,344 of 26,112 |
| Edge | 5 | A grid | 11.2 | 716 | 9.8 | 32.1 | 888 | 25,344 of 26,112 |
| Edge | 6 | B adaptive | 11.2 | 713 | 2.0 | 18.7 | 688 | 1,098 of 2,376 |
| Cone | 1 | A grid | 11.2 | 714 | 9.8 | 38.9 | 888 | 25,344 of 26,112 |
| Cone | 2 | B adaptive | 11.2 | 713 | 2.1 | 39.6 | 688 | 1,092 of 2,376 |
| Cone | 3 | B adaptive | 11.2 | 714 | 2.0 | 16.7 | 688 | 1,092 of 2,376 |
| Cone | 4 | A grid | 11.2 | 713 | 9.8 | 31.9 | 888 | 25,344 of 26,112 |
| Cone | 5 | A grid | 11.2 | 714 | 9.8 | 42.3 | 888 | 25,344 of 26,112 |
| Cone | 6 | B adaptive | 11.2 | 713 | 2.0 | 19.0 | 688 | 1,092 of 2,376 |

Medians: edge grid 714 frames, 9.8 / 34.5 ms against adaptive 713 frames,
2.0 / 17.6 ms; cone grid 714 frames, 9.8 / 38.9 ms against adaptive 713
frames, 2.0 / 19.0 ms. Adaptive paints about 80% less on average and halves
the median worst frame, with the same run time and one frame fewer per run
(within run-to-run spread). G4 criterion ("adaptive no worse on any device
and better on the mid-range Android phone"): **adaptive is better on this
phone**, but it is a flagship; the mid-range Android part stays open.

### R2: 120 Hz gate (throwaway build, `HighRefreshRateByDefault = true`)

Single scene, three runs, same method as the S6 runs above.

| Run | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B | Present median / p90 / max ms | Intervals near 8.3 / 16.7 / 25 ms |
| ---: | ---: | ---: | ---: | ---: | ---: | --- | --- |
| 1 | 11.2 | 1,343 | 5.5 | 35.0 | 888 | 8.33 / 8.41 / 16.74 | 120 / 5 / 0 |
| 2 | 11.2 | 1,337 | 5.5 | 23.2 | 312 | 8.33 / 8.46 / 25.10 | 118 / 4 / 3 |
| 3 | 11.2 | 1,339 | 5.5 | 28.1 | 312 | 8.33 / 8.45 / 24.97 | 118 / 6 / 1 |

Against the 60 Hz default (S6 Single: 11.2 s, 716 frames, 9.8 / 18.2 ms):
120 frames per second with 8.3 ms present intervals (about 95% of them), the
same turn duration, and lower average paint per frame; the median worst
frame rose from 18.2 to 28.1 ms. "Motion smoothness" adaptive did not cap
the app at 60 Hz. R2 gate criterion on Android: 8.3 ms intervals and same
turn duration **met**; "no rise in worst frame ms" **not met** in these
three runs (worst frames on this phone vary widely between runs, see S6 and
R7); the five-minute run is below.

Continued turning: 20 further runs back to back (Options → "Turn 20 pages"
again as soon as a run ended, no return to page 1), 23:06 to 23:17, so about
224 s of turning in 11.5 minutes rather than five unbroken minutes. Every run:
11.1 to 11.2 s, 1,337 to 1,356 frames, paint average 5.4 to 5.5 ms; worst
11.6 to 32.8 ms, median 17.2 ms (no upward trend from first to last run).
`dumpsys thermalservice` reported "Thermal Status: 0" after every run; the
HAL's skin temperature afterwards was 32.1 °C. Over these 20 runs the worst
frame (median 17.2 ms) is not above the 60 Hz default's (18.2 ms), so on this
phone the 120 Hz criterion is met on intervals, turn duration and
throttling; the worst-frame part depends on which runs are compared (three
runs: rise; twenty runs: no rise). The maintainer decides; the default was
not changed.

### R7: lighting off against on (default build)

| Scene | Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| Single | 1 | A off | 11.2 | 715 | 9.8 | 35.4 | 888 |
| Single | 2 | B on | 11.2 | 714 | 9.0 | 31.3 | 312 |
| Single | 3 | B on | 11.2 | 714 | 9.0 | 31.8 | 312 |
| Single | 4 | A off | 11.2 | 716 | 9.8 | 15.8 | 312 |
| Single | 5 | A off | 11.2 | 715 | 9.8 | 16.9 | 312 |
| Single | 6 | B on | 11.2 | 715 | 8.9 | 36.4 | 312 |
| Spread | 1 | A off | 13.3 | 747 | 9.6 | 16.1 | 888 |
| Spread | 2 | B on | 13.4 | 743 | 9.2 | 16.2 | 312 |
| Spread | 3 | B on | 13.4 | 740 | 9.2 | 38.0 | 312 |
| Spread | 4 | A off | 13.3 | 739 | 9.8 | 80.8 | 312 |
| Spread | 5 | A off | 13.5 | 745 | 9.7 | 27.1 | 312 |
| Spread | 6 | B on | 13.3 | 740 | 9.2 | 42.0 | 312 |

| Scene | Median off | Median on | Paint avg | Paint worst | Frames |
| --- | --- | --- | --- | --- | --- |
| Single | 715 fr, 9.8 / 16.9 ms | 714 fr, 9.0 / 31.8 ms | −8% (pass) | +88% (fail) | 1 fewer (fail) |
| Spread | 745 fr, 9.7 / 27.1 ms | 740 fr, 9.2 / 38.0 ms | −5% (pass) | +40% (fail) | 5 fewer (fail) |

Lighting on OpenGL ES ran without errors or crashes (R7 check 3, first run on
Android), and the overlay read "Lighting: shader (GPU)". Against R7's written
criterion the S24 **fails** on worst paint and, narrowly, on frames per run.
Single worst frames on this phone vary between runs of the same setting (15.8
to 35.4 ms with lighting off; 80.8 ms once in Spread), so three runs do not
separate a lighting cost from that spread; average paint is lower with
lighting on in both scenes.

### D1 memory, lifecycle and accessibility labels (default build)

`dumpsys meminfo de.marius.PageCurlDemo` 5 s after each of three cold
launches (Single scene), in KB: TOTAL PSS 287,744 / 287,779 / 291,416;
Graphics 77,737 / 77,609 / 77,737 (GL mtrack about 46,000, EGL mtrack
31,645); native heap about 113,200. The comparison build `2123b15` was not
run (trimmed for time), so D1's "lower than before" is not decided.

Lifecycle (R2 check 4, R1 check 4, R4 check 2 in part): tapping Next and,
0.15 s later, pressing Home, rotating to landscape (`user_rotation`, rotation
lock restored afterwards) or switching scenes, in Single and Spread: the app
kept running, each turn completed once ("Turn complete", counter advanced
by one page or spread), no crash. The run was stopped early at the Benchmark
background step when the session was cut short; the other scenes, the
three background-right-after-launch cycles and the backend line during these
steps were not recorded. Every timed run above read "Backend: GL (SKGLView)"
(no false fallback in Single, Spread and Benchmark).

Accessibility labels (`uiautomator dump`, content descriptions TalkBack
reads), one per scene's page: Single "Single interactive page. Drag any free
edge or corner."; Spread "Two-page spread. Drag the outer edge of either
page." with "Page 1. Drag to turn the page." and "Page 2. Choose an anchor.";
Content "Interactive content" with the button "Increment the live content
counter"; Benchmark "Benchmark page. Drag any free edge or corner."; Peel
"Sticky note: What has a spine but no bones? Peel it from the lower-right
corner, or use Next, to see the answer."; Calendar "Wall calendar, January
2027. Lift the bottom edge, or use Next, to see February."; Magazine
"Magazine spread 1 of 4: Dawn on the coast. ..."; Book: counter "01–02 / 29"
(page texts not captured before the run stopped). Whether TalkBack speaks
these well needs the maintainer (needs maintainer review).

Gestures: the driver's `adb shell input swipe` drags did not turn or move a
page in any scene (status stayed "Ready"); the swipe coordinates came from
the wrong node (the screen-sized container, so drags started outside the
page). This says nothing about real touches; gesture checks on Android are
not verified.

## Not run yet

Everything not recorded above, in particular: iPhone 17 Pro R7 Spread and
with Metal, G4, R4 CPU drawing, R2 120 Hz (key and no-key builds are
built), R6 Metal-default first frame, gestures, lifecycle and scene sweep;
the whole iPhone 12 (default build only: S6, G4, R7, scene sweep); the Mac;
the emulator R4 fallback check; Android gestures and TalkBack speech; and
the Android mesh-picker re-check after the disconnect fix. Checks removed for time at the maintainer's
request: R1 pre-upload comparison (`PreUploadTexturesByDefault` off) and R2
old-timer comparison (`UseDisplayClockByDefault` off): not run (trimmed for
time). R3 snapshot timing: not run (trimmed for time).
