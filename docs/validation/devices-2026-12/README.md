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
| iPhone 17 Pro | partial: S6, R6 (Single, Spread), R7 (Single) recorded; the rest is queued |
| Samsung Galaxy S24 | not yet run |
| Android emulator (R4 fallback only) | not yet run |
| iPhone 12 | not yet run (locked when checked) |
| Mac (M1 Pro, Mac Catalyst) | not yet run |
| Windows | out of scope (no device) |

## Build and method

- Source: `8b40445` (the evidence commits change documentation only).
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

## Not run yet

Everything not recorded above. Checks removed for time at the maintainer's
request: R1 pre-upload comparison (`PreUploadTexturesByDefault` off) and R2
old-timer comparison (`UseDisplayClockByDefault` off): not run (trimmed for
time). R3 snapshot timing: not run (trimmed for time).
