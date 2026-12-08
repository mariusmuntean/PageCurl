# D1 — Trim scenes: drop Content → Image, fold Backside into Single, lazy surfaces (2026-12-06)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), macOS 27.2.1, .NET SDK 10.0.404, Release, Xcode 27.0 through
`DEVELOPER_DIR` for Apple builds. Implementation: `39fae94` (Image kind),
`c8c33b7` (Backside folded into Single), `3b2d0b6` (lazy scene views), with
the diagnostic suite from `7e83f85`. Before: `7e83f85` (= `2123b15` plus the
diagnostic suite).

## Status: done (demo only)

D1 changes only the demo, its native fixture, the computer-control replay,
`tools/ios-smoke.sh` and docs. `PageCurl.Core`, `PageCurl.Maui`, public API
and shipped defaults are unchanged. The lazy part shipped: no scene-switch
budget broke (see [timings](#scene-switch-timings)).

## What changed

- **Content → Image removed.** Content offers View (now the default) and
  Video. `ImagePageView` is gone; its still image remains the video poster.
- **Backside folded into Single.** Single's Options gain "PAGE BACK" with
  Mirror (default, so Single looks as before), Color (`#D5CBAF`) and Page
  (the next page, through `BacksideMode = CustomContent` and `BackImage`).
  The Backside scene, its `PageCurlView` and its rail and compact buttons are
  removed; Benchmark is now "04  Benchmark". Page 05's copy points to
  Single's options.
- **Lazy scene views.** Spread and Content are created on first open (as the
  Benchmark scene already was), copy the current settings, are kept
  afterwards and keep their former XAML names (`FindByName`). A launch owns
  one GPU surface (Single). Once opened, a hidden scene keeps its surface, so
  re-opening costs what a switch cost before D1; after every scene has been
  opened the demo holds four surfaces (it held five before).

## Retargeted checks (maintainer approval, D1 session 2026-12-06)

Each keeps its condition on the new target; none was deleted without an
equivalent, and no budget, tolerance or threshold changed.

| Check (before) | After |
| --- | --- |
| `InteractiveRefreshTests` "Interactive-to-Image replacement" | Its Video equivalent, the existing "Interactive-to-Video replacement" (the two became identical; it runs once) |
| "Interactive-to-Image-to-Interactive re-entry" | "Interactive-to-Video-to-Interactive re-entry" |
| "content replacement clears pending explicit capture status" (replaced with Image) | Replaced with Video |
| `DemoRegressionTests` "page 01 back is page 02" (Backside `BackContent`) | Single with Page back: `BackImage` is generated page 02 |
| "curl surface spans stage" (`BacksidePageView`) | `ContentPageView`, the remaining `PageCurlView` (forced renderer visibility restored afterwards) |
| "scene re-entry retains unchanged Backside content" | "... retains unchanged Single page back" (front and back images) |
| Backside entries in the immediate-status loop, wide/compact journeys, rapid-switch cycle | "Single (Page back)": Single with the Backside scene's mode; plain Single entries select Mirror. Rapid cycle: Content→Single (Page back), Single (Page back)→Single |
| `SceneSwitchTimingTests` queued drag switch Single→Backside | Single (Page back): drag on Single with Page back, queued Single click; same budgets and 18 iterations |
| Four-renderer lists in `LightingNativeTests`, `MetalDefaultNativeTests`, `BenchmarkSceneTests` | Single, Spread, Content |
| Spread/Content lookups on a fresh `MainPage` (DemoRegression, InteractiveRefresh, SceneSwitchTiming, Lighting, MetalDefault, Benchmark, PerformanceOverlay) | Open the scene first, then look up |
| `tools/ios-smoke.sh` "Backside" launch label, Backside and Content-image captures | "Benchmark" label; `backside.png`/`backside-curl.png` on Single with Page back; `content-image.png` dropped (Video capture remains) |
| `pagecurl-checks.js` default scene "04  Backside" | `['01  Single', false, 'Page']` (chooses Page, restores Mirror); new replay test |
| `pagecurl-showcase-checks` "Preserve the four scenes" | Single with page-back choices, Spread, Content, Benchmark |

## New checks (suite `scene-trim`, 0.7 s here)

- `PASS D1 the demo launches with one GPU surface; Spread and Content create their views on first open within the scene-switch budget`
  (no Spread or Content view before opening; each first open within handler
  < 150 ms and dispatch < 250 ms, adds one GPU surface; re-opening reuses it).
  Here: Spread 30.6 / 66.9 ms, Content 17.7 / 49.6 ms.
- `PASS D1 Single <mode> back is chosen, drawn on the GPU and kept through a turn`
  for SolidColor, CustomContent and MirroredFront (mode, back image,
  selected button, a dragged GPU frame with no backend failure, a completed
  turn and its return).
- `PASS D1 scenes opened after a settings change take the anchor, turn distance, flicks, motion, page shape, drawing, graphics view and lighting`.

`scene-footprint` (from `7e83f85`) logs surfaces, footprint and first-open
costs; since `3b2d0b6` it runs only with `PAGECURL_PERF_D1=1` (about 1.1 s
locally, 1.5 s on the hosted runner).

## GPU surfaces and memory (native fixture, `scene-footprint`)

Fresh demo at 1728 by 1000 in the fixture window; surfaces are Metal and
OpenGL views in the native tree, hidden ones included. Footprint is the
process's physical footprint after a full collection; the delta is from just
before the page was created.

| Run | Surfaces at launch | Surfaces, all scenes opened | Footprint delta at launch | Delta, all opened |
| --- | ---: | ---: | ---: | ---: |
| Before (`7e83f85`) | 4 | 5 | 64.1 MB | 149.8 MB |
| After (`3b2d0b6`), run 1 | 1 | 4 | 59.8 MB | 60.5 MB |
| After, run 2 | 1 | 4 | 85.9 MB | 61.9 MB |

The surface counts are deterministic. The footprint deltas are measured
inside a long fixture process that has built many earlier pages; they vary
by tens of MB between runs (compare the two after runs) and show no
reliable launch difference here. The lower "all opened" delta after D1
fits the removed Backside scene (its two live page views and snapshots),
but one before run cannot separate that from noise. Device memory is a
maintainer check (below).

## Scene-switch timings

Native fixture, Release, Mac Catalyst. Medians and maxima in ms. Before:
one run at `7e83f85`; after: three runs at `3b2d0b6` (one without and two
with `PAGECURL_PERF_D1=1`); after values are the median of the run medians
and the largest maximum.

| Probe | Before median / max | After median / max | Budget |
| --- | ---: | ---: | --- |
| `QUEUED_SWITCH` Spread→Single handler | 9.6 / 10.7 | 9.6 / 10.9 | < 150 |
| `QUEUED_SWITCH` next dispatch | 19.1 / 28.3 | 19.9 / 34.4 | < 250 |
| `QUEUED_SWITCH` first paint | 27.1 / 29.2 | 26.0 / 33.1 | < 250 |
| `QUEUED_DRAG_SWITCH` Single→Spread dispatch / ready | 25.4 / 27.7; ready 131.3 | 9.2 / 24.3; ready 121.0 | dispatch < 250 |
| `QUEUED_DRAG_SWITCH` Single→Content dispatch / ready | 25.8 / 58.9; ready 64.3 | 16.8 / 66.7; ready 61.3 | dispatch < 250 |
| `QUEUED_DRAG_SWITCH` Single→Backside / Single (Page back) dispatch | 22.8 / 61.4 (Backside) | 0.8 / 5.9 (re-select) | < 250 |
| `RAPID_SWITCH` handler | 9.6 / 22.3 | 8.6 / 9.9 | – |
| `RAPID_SWITCH` dispatcher | 28.0 / 59.6 | 17.0 / 30.7 | – |
| `IMMEDIATE_SWITCH` handler / dispatcher | 53.3 / 140.4 | 10.0 / 36.7 | < 150 / < 250 |
| `FIRST_OPEN` Single→Spread handler / dispatch | 28.2 / 70.3 (view existed) | 29.7–38.3 / 71.5–76.7 (creates view) | (new check) < 150 / < 250 |
| `FIRST_OPEN` Single→Content handler / dispatch | 12.3 / 49.4 | 16.7–16.8 / 49.2–50.1 | (new check) < 150 / < 250 |

First open of Spread and Content now includes creating the view and its
GPU surface: about 2 to 10 ms more handler time than switching to an
already-created view, far inside the budget. `IMMEDIATE_SWITCH` was the
first switch after window attach in both versions; the before value
(53 / 140 ms) is one run and was not repeated.

## Native wall time

| | Local suites total | Local driver wall | Hosted native step |
| --- | ---: | ---: | ---: |
| Before (`2123b15` / `7e83f85`) | 71.7 s (incl. 1.1 s footprint) | 73.0 s | 106 s (`2123b15`) |
| After `39fae94` | – | – | 105 s |
| After `c8c33b7` | – | – | 105 s |
| After `3b2d0b6` | 64.7 s | 65.7 s | 84 s (attempt 2) |

`demo-regression` dropped from 27.4 s to 22.2 s locally (the Backside
scene's capture waits are gone; its retargeted Single entries need no
snapshot).

## Hosted CI

| Commit | Run | Result | Native step |
| --- | --- | --- | ---: |
| `7e83f85` | 47685317132 | attempt 1 failed in `scene-switch-timing` ("Queued Single->Spread switch exceeded its response budget (80)"; timer lateness at start 18.9 ms mean, 80 ms max); attempt 2 green | 110 s (attempt 2) |
| `39fae94` | 47685634446 | green | 105 s |
| `c8c33b7` | 47686331804 | green | 105 s |
| `3b2d0b6` | 47687601040 | attempt 1 failed in `scene-switch-timing` ("Queued spread switch exceeded its response budget (40)": handler 91 ms, first paint 253 ms; runner load average 42 on 3 vCPUs with BackgroundShortcutRunner and SetStoreUpdateService busy); attempt 2 green, all jobs including mobile | 84 s (attempt 2) |

Both failures were in the Spread→Single queued switch probes, which D1 does
not change (Spread is created before the window is set there, as before), and
each passed on its one rerun; they match the known hosted-load flake. Hosted
`scene-trim` (attempt 2): 0.7 s; first open Spread 25.4 / 53.0 ms, Content
16.0 / 40.2 ms (handler / dispatch).

## Commands

- `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded (each commit).
- `python3 tools/run-native-fixture.py <fixture binary>`: `7e83f85` 161 PASS; `39fae94` 160 PASS; `c8c33b7` 163 PASS; `3b2d0b6` 165 PASS; each ended with `PASS all native suites` and no `FAIL` (the known local-only `ReaderExampleTests` accessibility failure did not occur in these runs).
- Same at `3b2d0b6` with `PAGECURL_FIXTURE_USE_PAGECURL=1`: 165 PASS; twice with `PAGECURL_PERF_D1=1`: 165 PASS each.
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release` for `net10.0-maccatalyst` (`maccatalyst-arm64`), `net10.0-ios` (`iossimulator-arm64`) and `net10.0-android`: succeeded.
- `IOS_SMOKE_OUTPUT=<scratch> ./tools/ios-smoke.sh` (iPhone 17 Pro simulator, Release): light and dark launch screenshots show Single with the compact row Single, Spread, Content, Benchmark, all four fully visible (D3 saw Benchmark clipped with five buttons); the gesture and scene-capture stages stopped because `idb` cannot load `SimulatorKit.framework` from `/Applications/Xcode.app` (environment, as in earlier records), so the retargeted Page-back capture was not exercised.
- `node --test tests/computer-control/pagecurl-checks.test.js`: 6 pass.
- `python3 -m unittest discover -s tools/tests -p 'test_*.py'`: 65 OK.

## Not run

Physical devices; Android and Windows runtime (Android builds only); the
`pagecurl-showcase-checks` real-input replay (its `cua` tool is not
available in this session), so the new page-back buttons' roles and names
were not inspected through accessibility APIs; neutral MAUI and Core tests
and the package consumer (no library change).

## Device checks needed (maintainer)

1. On an iPhone and an Android phone, Release demo: launch, open Options on
   Single, choose Page, Color and Mirror and curl past halfway in each; the
   back shows the next page, the plain color and the reversed front.
2. First open of Spread and Content on the oldest supported phone: no
   visible stall (the Mac first open is 30 ms for Spread).
3. Memory: in Xcode's memory gauge (iOS) or `adb shell dumpsys meminfo
   de.marius.PageCurlDemo` (Android), compare the footprint right after
   launch on `2123b15` and on this branch, three launches each; expect lower
   graphics memory with one GPU surface instead of four.
4. Run `tools/ios-smoke.sh` where `idb` can drive the simulator, so the
   retargeted Page-back capture (`backside.png`, `backside-curl.png`) is
   produced, and confirm the compact scene row on a small iPhone.
