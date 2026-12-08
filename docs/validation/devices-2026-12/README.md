# Device checks, December 2026

Device evidence for the open checks listed in the
[0.2.0 release record](../release-0.2.0-2026-12/README.md#device-checks-still-needed).
Procedures: the [performance baseline](../perf-baseline-2026-11/README.md#device-numbers-maintainer)
and the [D3 device procedure](../d3-2026-12/README.md#device-procedure-for-the-gated-checks).
No shipped default was changed. Gate results below say what the evidence
shows against each Gate's written criterion; the maintainer decides.

## Status: complete for this session (see "Not run" for the gaps)

| Device | Status |
| --- | --- |
| iPhone 17 Pro | done except Instruments traces: S6, R6/R5, R7 (Single, Spread, Metal), G4 (edge, corner), R4 CPU drawing, R2 60 and 120 Hz (key and no key), R6 Metal-default first frame, gestures, lifecycle, accessibility labels |
| Samsung Galaxy S24 | S6, G4 (edge, cone), R2 60 and 120 Hz, R7 (Single, Spread), D1 memory, lifecycle (part), accessibility labels recorded; gestures not verified |
| Android emulator (R4 fallback only) | fallback seen in one scene (Peel); timing not verified (`f0c60fc`) |
| iPhone 12 (A14) | S6, G4 (edge, corner), R7 (Single, Spread), gestures, lifecycle (part), accessibility labels recorded (`f0c60fc`) |
| Mac (M1 Pro, Mac Catalyst) | S6, R6/R5, R7, G4 in Single/Benchmark recorded (`f0c60fc`) |
| Windows | out of scope (no device) |

## Gate summary (evidence only; the maintainer decides)

| Gate | Criterion | iPhone 17 Pro | iPhone 12 (A14) | Galaxy S24 | Mac |
| --- | --- | --- | --- | --- | --- |
| G4 adaptive mesh | no worse on any device; better on mid-range Android | edge within 5%; pinned corner worse on worst frame (+23%) and frames | worst frame worse (edge +24%, corner +6%); average −80% | better (average −80%, worst about −50%); flagship, mid-range open | no worse (worst −9%, 2 fewer frames) |
| R6 Metal default | Metal ≤ GL +5% on run time, paint avg and worst, ≥ frames, both iPhones | fails (avg +11/+24%, worst +70% Single, fewer frames) | not run (trimmed) | n/a | passes in Single (+2% / −2%, more frames) |
| R7 shader lighting | on's avg and worst within 5% of off's, ≥ frames | Single passes; Spread fails (worst +18%, 5 fewer frames); Metal: frames fail (6 fewer) | Single passes; Spread fails (worst +16%, 4 fewer frames) | fails (worst +88% / +40%, 1 and 5 fewer frames; noisy) | passes in Single |
| R2 120 Hz | 8.3 ms intervals, same turn duration, no worse worst frame or throttling over 5 min; 60 Hz without the key | 120 fps reached, worst −6%, turns 5.6% shorter; stays 60 without the key; 5 min not reached (Auto-Lock) | 60 Hz screen (not applicable) | 8.3 ms intervals, same turn duration, no throttling over 20 runs, worst rose in 3 runs but not in 20 | not run |

R6 is also not evaluated against an A13 or older iPhone, and R2's 60 Hz
"steady 16.7 ms" check did not hold on the S24 (mixed 8.3 / 16.7 ms
presents). No shipped default was changed.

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
GPU time is not in the paint timer; frames per run are equal. The look of
the lighting is not recorded (needs maintainer review).

### Runs of 2026-12-08 (build `f0c60fc`)

Release build of `f0c60fc` (0 warnings). The first `f0c60fc` app was an
incremental build whose bundle kept a stale `Info.plist` without
`CADisableMinimumFrameDurationOnPhone` (the bundle's `Info.plist` was last
written by the first build of 2026-12-07; all throwaway apps of that day
lacked the key too). R7 Spread, R7 with Metal, G4 and R4 below ran on that
app; their code is the same and they run at 60 Hz, where the key does not
matter. The R2 120 Hz runs used a clean rebuild (`bin` and `obj` for
`net10.0-ios` removed), whose bundle has the key. Launch-variable runs start a
new process each time, so every run's worst frame and maximum allocation
include the first texture uploads (higher than the Single runs above).

**R7 Spread (GL, "Lighting effects" switch, A = off, B = on):**

| Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 1 | A off | 14.7 | 826 | 2.6 | 6.3 | 648 |
| 2 | B on | 14.5 | 823 | 2.4 | 6.6 | 264 |
| 3 | B on | 14.7 | 834 | 2.4 | 6.6 | 264 |
| 4 | A off | 14.9 | 840 | 2.6 | 5.5 | 264 |
| 5 | A off | 14.8 | 836 | 2.6 | 5.6 | 264 |
| 6 | B on | 14.7 | 831 | 2.4 | 5.0 | 264 |

Medians: off 836 frames, 2.6 / 5.6 ms; on 831 frames, 2.4 / 6.6 ms. Against
R7's criterion: average passes (−8%), worst **fails** (+18%), frames
**fail** (5 fewer, 0.6%).

**R7 with Metal** (Benchmark, `PAGECURL_DEMO_GPU_API=Metal`,
`PAGECURL_DEMO_LIGHTING` A = `Vertex`, B = `Shader`):

| Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 1 | A per vertex | 11.4 | 677 | 4.2 | 13.4 | 648 |
| 2 | B shader | 11.5 | 670 | 4.0 | 14.1 | 1,328 |
| 3 | B shader | 11.3 | 671 | 3.9 | 12.1 | 1,328 |
| 4 | A per vertex | 11.4 | 679 | 4.2 | 13.3 | 648 |
| 5 | A per vertex | 11.3 | 677 | 4.2 | 15.2 | 648 |
| 6 | B shader | 11.3 | 679 | 4.0 | 12.3 | 1,328 |

Medians: per vertex 677 frames, 4.2 / 13.4 ms; shader 671 frames,
4.0 / 12.3 ms. Average and worst pass; frames **fail** (6 fewer, 0.9%). The
shader runs' maximum allocation is 1,328 B against 648 B. Both GPU views draw
the lighting (R7 check 3 on iOS).

**G4** (Benchmark, `PAGECURL_DEMO_MESH` A = `Grid`, B = `Adaptive`; edge
turns):

| Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 1 | A grid | 12.6 | 756 | 3.8 | 11.5 | 648 |
| 2 | B adaptive | 12.5 | 753 | 0.5 | 12.0 | 528 |
| 3 | B adaptive | 12.5 | 754 | 0.4 | 11.4 | 528 |
| 4 | A grid | 12.5 | 753 | 3.8 | 12.1 | 648 |
| 5 | A grid | 12.5 | 754 | 3.8 | 10.6 | 648 |
| 6 | B adaptive | 12.6 | 754 | 0.5 | 12.3 | 528 |

Pinned corner (UI-test driver in Benchmark, Anchor "Bottom right", Mesh
picker A = Grid, B = Adaptive; one launch):

| Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B | Last active vertices |
| ---: | --- | ---: | ---: | ---: | ---: | ---: | --- |
| 1 | A grid | 12.2 | 741 | 3.2 | 12.1 | 648 | 25,344 of 26,112 |
| 2 | B adaptive | 12.4 | 734 | 0.5 | 8.2 | 312 | 1,098 of 2,376 |
| 3 | B adaptive | 12.5 | 746 | 0.5 | 6.9 | 264 | 1,104 of 2,376 |
| 4 | A grid | 12.5 | 749 | 3.6 | 5.6 | 264 | 25,344 of 26,112 |
| 5 | A grid | 12.5 | 750 | 3.6 | 5.2 | 264 | 25,344 of 26,112 |
| 6 | B adaptive | 12.5 | 742 | 0.5 | 5.2 | 264 | 1,158 of 2,376 |

Medians: edge grid 754 frames, 3.8 / 11.5 ms; adaptive 754 frames,
0.5 / 12.0 ms (average −87%, worst +4%). Corner grid 749 frames,
3.6 / 5.6 ms; adaptive 742 frames, 0.5 / 6.9 ms (average −86%, worst
+23%, 7 fewer frames). G4 criterion ("adaptive no worse on any device"):
edge turns meet it within 5%; the pinned-corner runs are **worse on worst
frame and frames per run** in this sequence, though its first grid run
included the first texture uploads and adaptive runs 2 and 3 followed a view
replacement; the adaptive vertex counts differ from run to run, so the
scripted run's last pose is not identical either.

**R4, CPU drawing** (Benchmark, `PAGECURL_DEMO_BACKEND=Software`, three runs,
plus one with `PAGECURL_DEMO_LIGHTING=Shader`):

| Run | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B | Backend, mesh, lighting |
| ---: | ---: | ---: | ---: | ---: | ---: | --- |
| 1 | 11.3 | 679 | 5.1 | 17.3 | 2,480 | CPU (SKCanvasView), adaptive auto, per vertex auto |
| 2 | 11.3 | 679 | 5.0 | 13.9 | 2,480 | same |
| 3 | 11.3 | 679 | 5.0 | 14.4 | 2,480 | same |
| shader | 11.3 | 678 | 5.1 | 14.6 | 2,480 | CPU (SKCanvasView), adaptive auto, **per vertex, shader unavailable** |

CPU drawing keeps 60 frames per second here (5.0 ms average paint against
3.8 ms for the GPU grid runs above), and the overlay shows R7 check 4's
fallback line. How half-resolution motion looks needs maintainer review
(R4 check 4).

**R2, 120 Hz gate** (Benchmark, `PAGECURL_DEMO_HIGH_REFRESH` A = `false`,
B = `true`, clean build with the Info.plist key):

| Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Overlay frame-cap line |
| ---: | --- | ---: | ---: | ---: | ---: | --- |
| 1 | A 60 | 12.6 | 755 | 3.4 | 9.7 | 60 fps requested, 60 active (120 Hz screen) |
| 2 | B 120 | 11.7 | 1,359 | 3.0 | 10.1 | 120 fps requested, 120 active (120 Hz screen) |
| 3 | B 120 | 11.8 | 1,364 | 3.0 | 8.8 | same |
| 4 | A 60 | 12.5 | 753 | 3.8 | 10.8 | 60 fps requested, 60 active (120 Hz screen) |
| 5 | A 60 | 12.5 | 753 | 3.7 | 11.8 | same as run 1 |
| 6 | B 120 | 11.8 | 1,364 | 3.0 | 12.0 | same as run 2 |

Medians: 60 Hz 12.5 s, 753 frames, 3.7 / 10.8 ms; 120 Hz 11.8 s, 1,364
frames (116 per second), 3.0 / 10.1 ms. Against R2's gate: about 8.6 ms
average frame interval (frames ÷ run time; Instruments was not run), no rise
in worst frame (−6%); the 20 turns took 5.6% less time at 120 Hz, so "the
same turn duration" holds only approximately.

The same six runs on the stale-plist app (no key; same commit) read "120 fps
requested, 60 active (60 Hz screen)" with the switch on and drew 754 to 756
frames in 12.5 to 12.6 s, 3.7 / 9.8 to 10.5 ms: **without the key the
ProMotion iPhone stays at 60 Hz**, as R2 check 3 expects.

Continuous turning (`PAGECURL_DEMO_SCRIPTED_TURNS=480`, 120 Hz): the run
stopped after 13,750 frames (about 118 s) with "Run stopped: scene changed",
and an earlier attempt on the no-key app stopped after 8,593 frames (about
143 s). The phone locked itself (Auto-Lock) during both, so five minutes was
not reached; over the 118 s the paint average was 3.0 ms and the worst
frame 11.3 ms, within the 20-turn runs' range. Throttling over five minutes
is not verified.

**R6 check 4, Metal as the automatic view** (throwaway build of `f0c60fc`
with `DefaultAutoGpuApi = PageGpuApi.Metal`, restored afterwards): two rounds
each of a cold launch (`--terminate-existing`), a warm launch (Settings in
front for 2 s, then the demo again) and a launch followed at once by
Settings and, 2 s later, the demo again; 16 screenshots taken as fast as
`devicectl` allows (about 0.6 to 1.7 s apart). Every screenshot after the
launch screen shows page 1 drawn; the first cold screenshot shows the launch
screen and the second cold round's first screenshot the cross-fade from it
to the drawn page. **No blank page.** Whether the 1.5 s surface retry ran
was not observable without a debugger; the view type (`SKMetalView`) was not
checked in Xcode's view debugger.

**Gestures** (UI-test driver, real `XCUICoordinate` drags on the device):
in Single, Content, Benchmark and Calendar, an edge drag turned forward one
page, a short drag released early returned (counter unchanged), a
bottom-right corner drag and a fast flick each turned one page, a drag from
the opposite edge turned back one page, and a two-finger pinch on the page
changed nothing. Peel revealed the answer and the backward drag restored the
note. In Spread, Magazine and Book the driver could not read the spread
counter format ("01–02 / 08"), so their results are not recorded; each ended
on "Turn complete". Haptics were not felt (needs maintainer review).

**Lifecycle and no false fallback** (R2 check 4, R4 check 2, R1 check 4 in
part; UI-test driver, performance overlay on): in Single, Spread, Content,
Benchmark, Peel and Calendar, Next followed 0.15 s later by the Home button
(then back to the app), by a rotation to landscape and back, or by a switch
to Single and back: no crash, each turn completed once (counter advanced by
one), and the backend line read "Backend: GL (SKGLView)" after every step.
(XCUITest reported the app's state as not foreground right after
reactivation although the following queries read its UI.) Magazine and Book
and the three background-right-after-launch cycles did not run: the driver
stopped when it scrolled the scene row the wrong way after Calendar.
Frame callbacks after these steps were not traced (no Instruments).

**Accessibility labels** (VoiceOver names read through XCUITest, not speech):
each scene's page exposes one element with a description: Single "Single
interactive page. Drag any free edge or corner."; Spread "Two-page spread.
Drag the outer edge of either page."; Content's live view "Increment the live
content counter" and its instruction text; Benchmark "Benchmark page. Drag
any free edge or corner." plus the overlay text; Peel "Sticky note: What has
a spine but no bones? ..."; Calendar "Wall calendar, January 2027. Lift the
bottom edge, or use Next, to see February."; Magazine "Magazine spread 1 of
4: Dawn on the coast. ..."; Book "Page 1. Alice's Adventures in Wonderland,
..." and "Page 2. CHAPTER I. ..." with the slider "Go to page. Pages 1–2 of
29, CHAPTER I". How VoiceOver speaks them needs maintainer review.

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

## iPhone 12

iPhone 12 (iPhone13,2, A14, 60 Hz), iOS 27.2.1 (24B156). The plan asks for
an A13 or earlier iPhone for R6 and R7; this one is **one generation newer**
(A14), the oldest available. Default Release build of `f0c60fc` only (clean
build, same app as the iPhone 17 Pro's R2 runs); no throwaway variants.
Same drivers as the iPhone 17 Pro.

**S6 baseline** (UI-test driver, one launch per scene):

| Scene | Run | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B | Vertices |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| Single | 1 | 12.6 | 746 | 3.7 | 17.4 | 648 | 25,344 of 26,112 |
| Single | 2 | 12.6 | 747 | 3.8 | 6.8 | 264 | 25,344 of 26,112 |
| Single | 3 | 12.6 | 748 | 3.8 | 6.3 | 264 | 25,344 of 26,112 |
| Spread | 1 | 14.3 | 824 | 2.6 | 10.3 | 648 | 24,576 of 26,112 |
| Spread | 2 | 14.4 | 833 | 2.6 | 5.6 | 264 | 24,576 of 26,112 |
| Spread | 3 | 14.3 | 827 | 2.6 | 5.5 | 264 | 24,576 of 26,112 |

Medians: Single 12.6 s, 747 frames, 3.8 / 6.8 ms; Spread 14.3 s, 827
frames, 2.6 / 5.6 ms. Backend "GL (SKGLView)", grid 64×64 auto, per vertex
auto in every run.

**G4** (Benchmark; edge turns by launch variable, one launch per run;
pinned corner by the UI-test driver, Anchor "Bottom right", one launch):

| Turn | Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| Edge | 1 | A grid | 12.6 | 752 | 4.1 | 12.5 | 648 |
| Edge | 2 | B adaptive | 12.6 | 751 | 0.9 | 15.2 | 528 |
| Edge | 3 | B adaptive | 12.6 | 751 | 0.8 | 15.5 | 528 |
| Edge | 4 | A grid | 12.6 | 752 | 4.1 | 12.3 | 648 |
| Edge | 5 | A grid | 12.6 | 752 | 4.1 | 11.9 | 648 |
| Edge | 6 | B adaptive | 12.6 | 753 | 0.9 | 15.0 | 528 |
| Corner | 1 | A grid | 12.6 | 745 | 3.8 | 16.3 | 648 |
| Corner | 2 | B adaptive | 12.6 | 743 | 0.7 | 12.3 | 264 |
| Corner | 3 | B adaptive | 12.6 | 744 | 0.7 | 13.0 | 264 |
| Corner | 4 | A grid | 12.6 | 746 | 3.8 | 6.2 | 264 |
| Corner | 5 | A grid | 12.5 | 742 | 3.7 | 11.6 | 264 |
| Corner | 6 | B adaptive | 12.5 | 737 | 0.7 | 11.9 | 264 |

Medians: edge grid 752 frames, 4.1 / 12.3 ms; adaptive 751 frames,
0.9 / 15.2 ms (average −78%, worst **+24%**). Corner grid 745 frames,
3.8 / 11.6 ms; adaptive 743 frames, 0.7 / 12.3 ms (average −82%, worst
+6%, 2 fewer frames). Every edge run here is a fresh launch, so its worst
frame includes the first texture uploads; in that setting the adaptive
mesh's worst frame was higher in all three runs. Against G4's "no worse on
any device" the **worst frame is worse on this iPhone**; average paint is
much lower.

**R7** (UI-test driver, "Lighting effects" A = off, B = on; GL):

| Scene | Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| Single | 1 | A off | 12.6 | 746 | 3.7 | 18.4 | 648 |
| Single | 2 | B on | 12.6 | 747 | 3.2 | 6.4 | 264 |
| Single | 3 | B on | 12.6 | 746 | 3.2 | 6.0 | 264 |
| Single | 4 | A off | 12.6 | 749 | 3.7 | 7.8 | 264 |
| Single | 5 | A off | 12.6 | 745 | 3.8 | 6.9 | 264 |
| Single | 6 | B on | 12.6 | 747 | 3.2 | 6.8 | 264 |
| Spread | 1 | A off | 14.4 | 825 | 2.6 | 9.3 | 648 |
| Spread | 2 | B on | 14.4 | 816 | 2.4 | 6.6 | 264 |
| Spread | 3 | B on | 14.4 | 824 | 2.4 | 6.7 | 264 |
| Spread | 4 | A off | 14.4 | 823 | 2.6 | 5.5 | 264 |
| Spread | 5 | A off | 14.4 | 828 | 2.6 | 5.8 | 264 |
| Spread | 6 | B on | 14.4 | 821 | 2.5 | 7.9 | 264 |

Medians: Single off 746 frames, 3.7 / 7.8 ms; on 747 frames, 3.2 / 6.4 ms:
**passes**. Spread off 825 frames, 2.6 / 5.8 ms; on 821 frames,
2.4 / 6.7 ms: average passes, worst **fails** (+16%), frames **fail** (4
fewer, 0.5%). The first Spread attempt stopped when XCUITest timed out
"enabling automation mode" after the Single sequence; the rerun above
completed.

**Scene sweep** (UI-test driver, same steps as on the iPhone 17 Pro):

- Gestures: in Single, Content and Benchmark an edge drag, a bottom-right
  corner drag and a flick each turned one page, an early release returned,
  the opposite-edge drag turned back and a pinch did nothing. Calendar: edge
  lift, flick and backward lift behaved the same; the corner drag did not
  turn it (the drag runs toward the bound top-left, so this may be the
  driver's geometry). Peel revealed and restored the note. Spread, Magazine
  and Book: counter not read by the driver, each ended "Turn complete".
- Lifecycle and no false fallback (R4 check 2 on the older iPhone): Next
  then Home, rotation or a scene switch 0.15 s later, in Single, Spread,
  Content, Benchmark, Peel and Calendar: no crash, each turn completed once,
  "Backend: GL (SKGLView)" after every step. The driver stopped at the same
  scene-row step as on the iPhone 17 Pro, so Calendar's scene switch,
  Magazine, Book and the background-right-after-launch cycles did not run.
- Accessibility labels: the same names as on the iPhone 17 Pro in all eight
  scenes (VoiceOver speech needs maintainer review).
- D1's first open of Spread and Content (no visible stall) was not timed.

## Mac (Mac Catalyst)

The development Mac: Apple M1 Pro (10 CPUs), macOS 27.2.1 (26B131), built-in
Liquid Retina XDR display (the overlay reported a 120 Hz screen; turns are
capped at 60 by default), on AC power. Release build of `f0c60fc`:
`dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`
(0 warnings). Each run starts the app binary with launch variables and reads
its `PAGECURL_DEMO_RUN` line, so it runs in Single (or Benchmark) only;
Spread has no launch variable and was not run on the Mac. Gate-deciding
comparisons only. Load average (1 min) during the runs: 2.6 to 5.9; earlier
in the day it was 40 to 110 (Spotlight and other work), so the runs waited
for it to settle.

| Run | Setting | Run time s | Frames | Paint avg ms | Paint worst ms | Max alloc B | Backend, mesh, lighting |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| S6 1 | default | 11.2 | 682 | 4.6 | 5.2 | 808 | GL (SKGLView), grid 64×64 auto, per vertex auto |
| S6 2 | default | 11.2 | 685 | 4.5 | 5.1 | 808 | same |
| S6 3 | default | 11.2 | 684 | 4.5 | 5.1 | 808 | same |
| R6 1 | A OpenGL | 11.2 | 687 | 4.5 | 5.2 | 808 | GL (SKGLView) |
| R6 2 | B Metal | 11.2 | 686 | 4.6 | 5.1 | 808 | Metal (SKMetalView) |
| R6 3 | B Metal | 11.2 | 686 | 4.5 | 5.1 | 808 | Metal (SKMetalView) |
| R6 4 | A OpenGL | 11.2 | 684 | 4.5 | 5.2 | 808 | GL (SKGLView) |
| R6 5 | A OpenGL | 11.2 | 682 | 4.6 | 5.2 | 808 | GL (SKGLView) |
| R6 6 | B Metal | 11.1 | 682 | 4.6 | 5.2 | 848 | Metal (SKMetalView) |
| R7 1 | A off | 11.1 | 681 | 4.5 | 5.3 | 848 | per vertex, auto |
| R7 2 | B on | 11.5 | 670 | 4.7 | 5.4 | 1,488 | shader (GPU) |
| R7 3 | B on | 11.2 | 684 | 4.6 | 5.3 | 1,488 | shader (GPU) |
| R7 4 | A off | 11.1 | 682 | 4.6 | 5.3 | 808 | per vertex, auto |
| R7 5 | A off | 11.2 | 685 | 4.6 | 5.8 | 808 | per vertex, auto |
| R7 6 | B on | 11.2 | 682 | 4.7 | 5.2 | 1,488 | shader (GPU) |
| G4 1 | A grid | 11.2 | 684 | 4.6 | 5.2 | 848 | grid 64×64 (Benchmark) |
| G4 2 | B adaptive | 11.2 | 685 | 0.3 | 4.8 | 608 | adaptive (strips and wedges), 1,080 of 2,376 vertices |
| G4 3 | B adaptive | 11.1 | 682 | 0.3 | 5.2 | 608 | same |
| G4 4 | A grid | 11.1 | 681 | 4.5 | 5.3 | 808 | grid 64×64 |
| G4 5 | A grid | 11.1 | 684 | 4.5 | 5.3 | 808 | grid 64×64 |
| G4 6 | B adaptive | 11.1 | 682 | 0.3 | 4.8 | 648 | adaptive |

Launch variables: S6 `PAGECURL_DEMO_SCRIPTED_TURNS=20`; R6 adds
`PAGECURL_DEMO_GPU_API=OpenGL` or `Metal` (the "Metal drawing" switch); R7
adds `PAGECURL_DEMO_LIGHTING=Shader` for B (the "Lighting effects" switch);
G4 uses `PAGECURL_DEMO_SCENE=Benchmark` with `PAGECURL_DEMO_MESH`.

Medians and criteria:

- **S6**: 11.2 s, 684 frames, 4.5 / 5.1 ms, 808 B, 25,344 of 26,112
  vertices.
- **R6 check 2 / R5 check 1**: OpenGL 11.2 s, 684 frames, 4.5 / 5.2 ms;
  Metal 11.2 s, 686 frames, 4.6 / 5.1 ms (average +2%, worst −2%, more
  frames): **within 5% on the Mac**, in Single only.
- **R7**: off 682 frames, 4.6 / 5.3 ms; on 682 frames, 4.7 / 5.3 ms
  (average +2%, worst 0%, same frames): **passes on the Mac** in Single.
  Shader runs allocate up to 1,488 B per frame against 808 to 848 B.
- **G4**: grid 684 frames, 4.5 / 5.3 ms; adaptive 682 frames, 0.3 / 4.8 ms
  (average −93%, worst −9%, two fewer frames, 0.3%): adaptive is **no worse
  on the Mac**. Pinned-corner runs need the Anchor picker and were not run
  on the Mac.

Not run on the Mac: Spread, D2's video after a cancelled turn (needs eyes),
the native fixture (not gate-deciding here; its `SnapshotCaptureTests`
failure on this Mac is environmental).

## Android emulator: R4 fallback with software GLES

AVD Pixel_9_API_35_Android_15 (Android 15), started with `-gpu swiftshader`
(`-no-snapshot -no-boot-anim -no-audio`). SurfaceFlinger reported "OpenGL ES
3.1 (ANGLE ... Vulkan 1.3.0 (SwiftShader Device ...))", so OpenGL ES is
available but entirely software. Release APK of `f0c60fc`. Functional
evidence only; emulator timings are not valid for any Gate.

Driver: launch, turn on the performance overlay in Single, then open every
scene in turn and take two screenshots and read the overlay.

| Scene | Backend line | Page in the screenshots |
| --- | --- | --- |
| Single (launch) | GL (SKGLView); first paint 845 ms | drawn |
| Spread | GL (SKGLView) | drawn |
| Content | GL (SKGLView) | drawn (live view) |
| Benchmark | GL (SKGLView); first paint 367 ms | drawn |
| Peel | **CPU (SKCanvasView), GPU fallback**; one CPU paint of 782 ms | first screenshot: empty stage; second: the note drawn by the CPU view |
| Calendar | GL (SKGLView); first paint 352 ms | drawn |
| Magazine | GL (SKGLView) | drawn |
| Book | GL (SKGLView) | drawn |
| Single (again) | GL (SKGLView) | drawn |

R4 check 1: with software GLES the GPU view worked in seven of eight
scenes (slow first frames, no fallback); in Peel it did not paint in time,
the view switched to the CPU view, the overlay said "GPU fallback" and the
note appeared. **The fallback fired and drew the page.** Whether the page
appeared within about 3 s of the scene being shown is **not verified**: on
this emulator each `screencap` and `uiautomator dump` took several seconds
(the two Peel screenshots finished 18.6 s and 20.8 s after the scene tap
returned), so the screenshots cannot time it, and which trigger fired was
not read (no debugger). No crash or `AndroidRuntime` error from the app.
Not run: `-gpu software` or guest-only rendering.

## Not run yet

Everything not recorded above, in particular: on the iPhone 17 Pro,
Instruments traces (dropped frames, idle frames, display link while idle,
first-frame retry), five unbroken minutes at 120 Hz (Auto-Lock), and the
lifecycle steps in Magazine and Book; R6 Metal against GL on an older iPhone (trimmed: default build only); Spread on the Mac;
the emulator fallback timing; Android gestures and TalkBack speech. Checks removed for time at the maintainer's
request: R1 pre-upload comparison (`PreUploadTexturesByDefault` off) and R2
old-timer comparison (`UseDisplayClockByDefault` off): not run (trimmed for
time). R3 snapshot timing: not run (trimmed for time).
