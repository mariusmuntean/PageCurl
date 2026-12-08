# 0.2.0 validation record (2026-12-07)

Plan item X1 of the [performance and samples plan](../../plans/2026-11-14-performance-and-samples.md).
Evidence from completed local runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), Release, on the release-preparation tree (`VersionPrefix` 0.2.0).
Nothing was packed for publication, pushed to NuGet.org, tagged or released.
What 0.2.0 contains: [release notes](../../releases/0.2.0.md).

## Status: ready; the device Gate is resolved (2026-12-08)

X1 is a Gate. The plan asks for "device numbers before/after, golden results
and package-consumer results". Golden and package-consumer results are below;
device numbers for an iPhone 17 Pro, an iPhone 12, a Galaxy S24 and a Mac are
in the [device record](../devices-2026-12/README.md). On 2026-12-08 the
maintainer kept all four gated defaults ([decisions](#maintainer-decisions-2026-12-08)),
which resolves the Gate. Release prep is `8114c4b`; the version stays 0.2.0
and nothing is published or tagged. Left for the maintainer only: the look of
shader lighting, VoiceOver and TalkBack speech, haptics, and publishing.

## Maintainer decisions (2026-12-08)

No source default changed. Each behavior stays an opt-in
([release notes](../../releases/0.2.0.md#kept-defaults)).

| Gate | Kept default | Deciding device numbers | Opt-in |
| --- | --- | --- | --- |
| G4 mesh | `Auto` = `Grid` (`PageCurlRenderer.AutoTessellation`) | Adaptive cut average paint about 80% on the Galaxy S24 (2.0 against 9.8 ms) and was no worse on the Mac (worst −9%), but the worst frame rose on the iPhone 12 (15.2 against 12.3 ms, +24%) and in the iPhone 17 Pro's pinned-corner turns (6.9 against 5.6 ms, +23%, 7 fewer frames), so "no worse on any device" was not met. | `PageCurlOptions.Tessellation = PageMeshTessellation.Adaptive` |
| R2 120 Hz | `FrameClock.HighRefreshRateByDefault = false` (60 fps cap) | 120 Hz worked on the iPhone 17 Pro (1,364 against 753 frames per run, worst −6%) and the Galaxy S24 (8.3 ms intervals, no throttling over 20 runs), but the S24's median worst frame rose from 18.2 to 28.1 ms over three runs and the five-minute iPhone run was not reached. | `PageTurnView.PreferHighRefreshRate = true`, plus `CADisableMinimumFrameDurationOnPhone` = `true` in an iPhone app's Info.plist |
| R6 Metal | `GpuApi = Auto` = OpenGL (`PageTurnViewHandler.DefaultAutoGpuApi`) | On the iPhone 17 Pro Metal's average paint was 11% (Single) and 24% (Spread) above GL's, its worst frame 70% higher in Single (10.7 against 6.3 ms) and it drew fewer frames (676 against 835 in Spread); only the Mac was within 5%. | `PageTurnView.GpuApi = PageGpuApi.Metal` with `UsePageCurl()` |
| R7 lighting | `LightingQuality = Auto` = `Vertex` (`PageCurlRenderer.AutoLightingQuality`) | Shader lighting passed in Single on both iPhones and the Mac, but in Spread its worst frame rose 18% (iPhone 17 Pro) and 16% (iPhone 12) with 4 to 5 fewer frames, the Galaxy S24's worst frame rose 88% and 40%, and with Metal the iPhone 17 Pro drew 6 fewer frames. | `PageTurnView.LightingQuality = PageLightingQuality.Shader` |

## Local results

Source: `b43dcd5` (the version bump) plus documentation changes only.
.NET SDK 10.0.404 (.NET 10.0.15); Apple builds with Xcode 27.0 through
`DEVELOPER_DIR=/Applications/Xcode-27.0.0.app/Contents/Developer`.

| Check | Result |
| --- | --- |
| `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release` | pass, 17 test groups |
| `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` | pass, 13 test groups; goldens: 31 grid cases, 23 adaptive edge, 2 adaptive spread, 4 adaptive cone, 31 adaptive mode, 31 software, 62 lighting (grid and adaptive references), tolerance 2 |
| `bash tools/test-package-consumer.sh` | pass (run twice, the second after the package README change): `PageCurl.Core.0.2.0` and `PageCurl.Maui.0.2.0` (`net10.0`), transitive Core, command and mesh; `SKGLViewHandler` without `UsePageCurl()`, `PageTurnViewHandler` with it |
| `bash tools/test-quick-start.sh` | pass: quick start and reader XAML and code-behind compile unchanged |
| `dotnet pack src/PageCurl.Core/PageCurl.Core.csproj -c Release` | pass; package validation against the published 0.1.2 baseline |
| `dotnet pack src/PageCurl.Maui/PageCurl.Maui.csproj -c Release` (`net10.0`, Android, iOS, Mac Catalyst) | pass; package validation against 0.1.2, no suppressions. The Windows baseline's WinUI references cannot be resolved on macOS (informational, as documented in [testing](../../testing.md)); the Windows pack runs in CI |
| `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64` | pass, 0 warnings |
| `python3 tools/run-native-fixture.py <fixture binary>` | 177 `PASS`, one `FAIL`: the known local-only `ReaderExampleTests` "Accessibility traversal failed", so `PASS all native suites` was not printed (same as D8). Scripted run: 20/20 turns in 11.2 s, 684 frames, 5.0 ms average and 6.0 ms worst frame, 264 B maximum allocation per frame |
| `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-ios -p:RuntimeIdentifier=iossimulator-arm64` | pass, 0 warnings (the D7 and D8 builds deferred to this phase end) |
| `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-android` | pass, 0 warnings |
| `bash tools/build-docs.sh` | pass, 0 warnings; links, anchors and publication boundaries pass |

Not run: physical devices on any platform, Windows (built by CI only), the
iOS simulator journeys of `tools/ios-smoke.sh` (earlier items recorded its
gesture stage failing on the missing `SimulatorKit`), the `pagecurl-showcase-checks` real-input replay, and
hosted Verify (started separately; it runs on pull requests to `master` or
manual dispatch).

Hosted Verify, run later by manual dispatch: run 47807218836 (at `7d0dd1a`)
failed `book-reader` on the runner's 1x display; the Book's pages are whole
pixels since `8edb1c0` (see the [D7 record](../d7-2026-12/README.md)), and
run 47814798058 (at `8edb1c0`) passed every job on its second attempt, the
first having stopped on the known `scene-switch-timing` flake. The local
native fixture count at `8edb1c0` is 178 `PASS` (177 plus the D7
whole-pixel check).

## Added after this record: `PageTurnView.PreferHighRefreshRate`

`cd56e50` adds one public member pair to `PageTurnView`:
`PreferHighRefreshRate` (bindable `bool`, default `false`) and
`PreferHighRefreshRateProperty`. It is an addition: package validation
against 0.1.2 still passes with no suppressions, the shipped default stays a
60 fps cap, and the internal R2 switch stays off. The Benchmark scene has a
"120 Hz" switch for the R2 device checks below, and the demo's iOS Info.plist
now declares `CADisableMinimumFrameDurationOnPhone`. Evidence, including a
native fixture failure in `SnapshotCaptureTests` that the base commit shares
on this host: [R2 addendum](../r2-2026-12/README.md#addendum-2026-12-07-public-opt-in-preferhighrefreshrate).

## S5 benchmark against the baseline

`dotnet run --project tests/PageCurl.Benchmarks/PageCurl.Benchmarks.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0 -- --markdown`,
twice on the final tree ([run A](final-run-a.md), [run B](final-run-b.md)),
each compared with the [S5 baseline](../perf-baseline-2026-11/README.md)
run A using `--compare`. CPU raster on this Mac, not device frame times.
Load average 3.8 to 8.8. Medians in microseconds per operation.

| Scenario | Baseline (S5 run A) | Final run A | Change | Final run B | Change | Allocated B/op (baseline, final) |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| build edge 64x64 | 905.71 | 871.34 | −3.8% | 873.12 | −3.6% | 0, 0 |
| build spread 64x64 | 991.71 | 967.97 | −2.4% | 977.00 | −1.5% | 0, 0 |
| build cone 64x64 | 757.67 | 778.45 | +2.7% | 794.67 | +4.9% | 0, 0 |
| build edge 24x32 | 125.76 | 127.90 | +1.7% | 132.59 | +5.4% | 0, 0 |
| build spread 24x32 | 141.46 | 141.23 | −0.2% | 147.34 | +4.2% | 0, 0 |
| build cone 24x32 | 89.45 | 101.19 | +13.1% | 105.10 | +17.5% | 0, 0 |
| render edge 64x64 | 14778.95 | 11682.28 | −21.0% | 11931.41 | −19.3% | 160, 160 |
| render spread 64x64 | 14581.84 | 11798.00 | −19.1% | 12927.24 | −11.3% | 160, 160 |
| render cone 64x64 | 9296.84 | 8259.43 | −11.2% | 8594.31 | −7.6% | 80, 80 |
| render edge 24x32 | 9884.74 | 7599.30 | −23.1% | 7715.12 | −21.9% | 160, 160 |
| render idle | 1478.91 | 1333.65 | −9.8% | 1352.78 | −8.5% | 0, 0 |
| skvertices copy 64x64 | 46.31 | 42.46 | −8.3% | 43.81 | −5.4% | 80, 80 |
| skvertices copy 24x32 | 9.22 | 8.77 | −4.9% | 8.90 | −3.5% | 80, 80 |
| controller drag sample | 0.03 | 0.03 | +0.0% | 0.03 | +0.0% | 0, 0 |
| controller settle turn | 0.68 | 0.66 | −2.9% | 0.66 | −2.9% | 0, 0 |

`--compare` against the baseline failed both runs: run A on `build cone
24x32` (+13.1%), run B on `build cone 24x32` (+17.5%) and `build edge 24x32`
(+5.4%). The baseline was recorded three weeks earlier on a different macOS
and .NET patch (27.0.1, 10.0.14). To separate code from machine state, the
baseline source (`74f9d85`, the S5 commit) and the final tree were built and
run alternately in this session, eight pairs in ABBA order with `--filter
24x32`:

| Scenario | Baseline source median µs | Final median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| build edge 24x32 | 107.90 | 106.39 | −0.7% | −4.1..+11.6% |
| build spread 24x32 | 123.19 | 124.80 | +0.4% | −7.0..+6.1% |
| build cone 24x32 | 109.00 | 92.12 | −7.8% | −26.1..+29.7% |
| render edge 24x32 | 7366.93 | 7406.17 | −0.5% | −6.0..+47.8% |
| skvertices copy 24x32 | 8.69 | 8.78 | +1.0% | +0.1..+5.9% |

The baseline source itself measured 87 to 109 µs on `build cone 24x32` in
this session (bimodal, as the S5 record notes for the 24 by 32 builds), and
no 24 by 32 scenario regresses by more than 5% on the median of paired
changes. The flagged rows are therefore run-to-run noise, not a regression;
the cross-session comparison is recorded as failed, not overridden.
Rendering a grid frame is 8 to 23% faster than the baseline in both runs
(the item records attribute their own before/after changes); allocation per
frame is unchanged.
Adaptive and CPU-drawing scenarios added after S5 have no baseline row; their
values are in the full reports (for example `cpu frame adaptive edge`
66.78 µs against `cpu frame grid edge` 1126.23 µs).

## Device checks still needed

The maintainer resolved the Gate on 2026-12-08 with the evidence below; the
remaining items are kept as the procedure for later device runs, not as
release blockers. Device runs started on 2026-12-07; results are in the
[device record](../devices-2026-12/README.md). Done so far: iPhone 17 Pro
S6 baseline, R6/R5 Metal against GL in Single and Spread, R7 lighting in
Single, Spread and with Metal, G4 (edge and pinned corner), R4 CPU drawing,
R2 at 60 and 120 Hz (with and without the Info.plist key), R6's Metal-default
first frame, gestures, lifecycle and accessibility labels; Galaxy S24 (a flagship, not the mid-range phone) S6, G4 grid against
adaptive (edge and cone), R2 60 Hz and the 120 Hz gate, R7 on OpenGL ES in
Single and Spread, D1 memory (this branch only), part of the lifecycle checks
and the accessibility labels. The S24 runs found a crash when a
`PageTurnView` handler disconnects on Android (see the record); it is fixed
at `f0c60fc` and re-checked on the phone. iPhone 12 (A14, one generation
newer than the plan's older iPhone): S6, G4, R7, gestures, lifecycle and
labels. Mac: S6, R6/R5, R7 and G4 in Single and Benchmark. Android
emulator: R4 fallback seen with software GLES (timing not verified). Gate
results are summarized in the record; no default was changed, and the
maintainer kept all four ([decisions](#maintainer-decisions-2026-12-08)). Every other
check below is open. Devices named by the plan (S6): a recent iPhone, an
older iPhone (A13 or earlier, for R6 and R7), a mid-range Android phone and a
Mac. R2 also needs a ProMotion iPhone, a 60 Hz iPhone, a 90 or 120 Hz Android
phone and a 60 Hz Android phone. Use the Release demo with the performance
overlay (Options → Performance overlay) and record numbers in the
[performance baseline](../perf-baseline-2026-11/README.md#device-numbers-maintainer).
The [D3 procedure](../d3-2026-12/README.md#device-procedure-for-the-gated-checks)
explains the Benchmark scene's pickers and the A, B, B, A, A, B run order.

### All four platforms (where the device exists)

1. **S6 baseline** ([procedure](../perf-baseline-2026-11/README.md#device-numbers-maintainer)):
   Single and Spread, "Turn 20 pages" three times each; average and worst
   frame ms, frames, maximum allocation per frame, vertices.
2. **G4, mesh** ([G4](../g4-2026-12/README.md#device-evidence-needed-maintainer),
   D3 check 1): grid against adaptive, also with Anchor "Bottom right" (cone,
   9% slower on CPU raster). Gate: adaptive no worse on any device and better
   on the mid-range Android phone.
3. **R7, lighting** ([R7](../r7-2026-12/README.md#device-checks-needed-maintainer)
   checks 1, 2 and 4): Lighting effects off against on in Single and Spread;
   on's median paint average and worst within 5% of off's, at least as many
   frames; note dropped frames. Look of the highlight and shadows in light and
   dark appearance; with CPU drawing the overlay says "Lighting: per vertex,
   shader unavailable".
4. **R4, CPU drawing** ([R4](../r4-2026-12/README.md#device-checks-needed-maintainer)
   checks 3 to 5): software frame times against GPU in Single and Spread;
   half-resolution motion looks acceptable and settles sharp; gestures,
   haptics and the screen reader still work with CPU drawing on.
5. **D8** ([D8](../d8-2026-12/README.md#device-checks-needed-maintainer)):
   page 07 readable at rest and sharp while turning (Single and Benchmark);
   rerun the S6 scripted run.

### iOS (physical iPhone)

1. **R5 and R6, Metal against GL** ([R6](../r6-2026-12/README.md#device-checks-that-open-the-gate-maintainer)
   check 1, [R5](../r5-2026-12/README.md#device-checks-needed-maintainer)
   check 1): recent and older iPhone, Single and Spread, Metal drawing off and
   on, alternating. Gate: Metal's median run time and paint average and worst
   no worse than GL's by more than 5% on both iPhones, at least as many frames.
2. **Metal view touches, first frame, idle cost, allocation** (R6 checks 3
   to 5, R5 checks 2 to 5): edge and corner drags, flicks, cancelled and
   two-finger drags in all scenes; a build with `DefaultAutoGpuApi = Metal`
   launched cold and warm and backgrounded right after launch never shows a
   blank page (note whether the 1.5 s retry is ever needed); no frames or
   display link while idle (Instruments); overlay maximum allocation for
   Metal against GL.
3. **R2, frame clock** ([R2](../r2-2026-12/README.md#device-check-needed-maintainer)):
   60 Hz settle intervals with no hitches and no idle frames, against
   `FrameClock.UseDisplayClockByDefault = false`; the 120 Hz gate on a
   ProMotion iPhone with the Benchmark scene's "120 Hz" switch on
   (`PreferHighRefreshRate`; or `PAGECURL_DEMO_HIGH_REFRESH=true`, no code
   change) and the `CADisableMinimumFrameDurationOnPhone` key, which the demo
   now declares (overlay "Frame cap: 120 fps requested, 120 active"; 8.3 ms intervals, same turn
   duration, no worse worst frame or throttling over five minutes); a 60 Hz
   iPhone stays at 60 Hz (to check the missing key, remove it from a local
   build: the overlay then says "60 active"); switching scenes, backgrounding and
   rotating mid-settle stop the callbacks without a crash. R5/R6 check 6:
   both views settle at 60 Hz while the switch is off.
4. **R1, idle pre-upload** ([R1](../r1-2026-12/README.md#device-check-needed-maintainer)):
   first drag frame time (whole frame, Instruments) with and without
   `PreUploadTexturesByDefault`, 20 turns; no blank pages, GL errors or
   memory growth across scene switches and backgrounding.
5. **R3, snapshots** ([R3](../r3-2026-12/README.md#device-check-needed-maintainer)),
   recent and older iPhone: `CaptureAsync` time single-pass against the old
   path (expect about 40% less); peak memory during capture; colors, text and
   translucency on a P3 display in light and dark; the Video turn frame;
   optionally the resolution cap.
6. **R4, no false fallback** (R4 check 2): recent and older iPhone, launch,
   all scenes, rotate, background right after opening a scene; the backend
   line stays "Backend: GL (SKGLView)". Check 1 on an iOS simulator if it
   shows the problem.
7. **Demo scenes**: D1 (page-back choices; first open of Spread and Content on
   the oldest phone; memory after launch against `2123b15`, three launches;
   `tools/ios-smoke.sh` where `idb` works, small-iPhone scene row), D2 (what a
   Video turn shows; Refresh snapshot before and after a turn; caption
   visible), D4 Peel, D5 Calendar, D6 Magazine, D7 Book (text readable at
   phone width, slider, last page alone): each with VoiceOver reading the
   texts named in its record.

### Android (physical phone; emulator where stated)

1. **G4**: the mid-range phone must show adaptive meshes better than the grid
   (check 2 above).
2. **R2**: 60 Hz `Choreographer` intervals (`dumpsys gfxinfo ... framestats`)
   against the old timer; the 120 Hz gate on a 90 or 120 Hz phone
   (Benchmark "120 Hz" switch on); note the overlay's screen rate, since the
   library does not ask Android to change the display mode; lifecycle checks as
   for iOS.
3. **R1**: first drag frame with and without pre-upload (Android GPU Inspector
   or `dumpsys gfxinfo`); scene switches and backgrounding.
4. **R4**: fallback on an emulator with host GPU off or software GLES (pages
   appear within about 3 s; overlay says "GPU fallback"); no false fallback on
   the mid-range phone.
5. **R7**: lighting on OpenGL ES has never run (R7 check 3).
6. **Demo scenes**: D1 (page-back choices, first open, `dumpsys meminfo
   de.marius.PageCurlDemo` against `2123b15`), D2, D4, D5, D6, D7 (Android
   serif fits the page), D8, each with TalkBack.

### Mac Catalyst (a Mac other than the development machine counts)

1. **R6 check 2**: Metal drawing off and on (both Metal views) within 5%.
2. **R5 check 1**: same comparison as part of the Metal/GL table.
3. **D2**: whether the on-screen video keeps playing after a cancelled turn.

### Windows (never run)

1. **R4 check 6**: run the Windows demo with and without CPU drawing; the
   handler's `Grid` container, `SKSwapChainPanel` and `SKXamlCanvas` have only
   been compiled.
2. **R4 check 1**: fallback in a VM or remote-desktop session.
3. **R7 check 3**: lighting on ANGLE.
4. **R2**: `CompositionTarget.Rendering` settling has not run.
