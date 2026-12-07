# D8 — High-detail page (2026-12-07)

Evidence from completed runs on an Apple Silicon Mac, macOS 27.2.1,
.NET SDK 10.0.404, Release, Xcode 27.0 through `DEVELOPER_DIR` for Apple
builds. Implementation: `9a07bf1`.

## Status: done (demo only; not device-verified)

`PageCurl.Core`, `PageCurl.Maui`, public API and shipped defaults are
unchanged, so ApiCompat, the package consumer and the Core/neutral MAUI tests
were not needed. `tests/PageCurl.Benchmarks` was not touched (it draws its
own pages and does not use the demo set), so the S5 harness was not run.

## What changed (`9a07bf1`)

- Page 7 of the generated set ("Inspect a larger image.", IMAGE DETAIL) is
  now "Read the fine print." (MAP DETAIL): a shorter heading over a map of a
  fictional town, Ostrel Ford, drawn in code by `DetailMapPage` (contours
  every 10 m with heights, river and stream, railway, main road with route
  shields, a named street grid with buildings and places, a lettered
  reference grid, legend, scale bar, north arrow and a fine-print note).
  Street names are 4.2 page units (8.4 pixels at 2x) and the fine print 5-5.5
  units, so they are legible only at the page's 2x size. No image files and
  no downloads.
- Unchanged: the page's pixel size (1800x2400, the other pages 900x1200), its
  index (now named `DemoPageCopy.DetailPageIndex = 6`) and its role. Single
  and Benchmark still turn one 2x page, and the scripted 20-turn run (S6
  overlay and Benchmark scene) still ends on `07 / 08`, so device numbers
  stay comparable with earlier runs.
- Copy (`DemoPageCopy.cs`, shared by the image and Spread's live page view):
  "Single and Benchmark draw this page as a map at twice the resolution.
  Read its smallest labels during the turn." The old body said only Single.
- No golden image uses the demo set (`GoldenImageTests` draws its own
  textures), so no golden input changed and none was regenerated.
- Accessibility: unchanged. Single's and Benchmark's descriptions are
  per-scene, not per-page; the map's text is not exposed to screen readers,
  as no generated page's text was before.

## Regression (fixture suite `detail-page`)

- Page 7 is 1800x2400 and every other page 900x1200.
- Halving loss (mean channel difference, every second pixel, between a
  region and the region halved and scaled back with linear filtering): the
  map region must lose at least twice what the heading and text region
  loses. New page: 4.60 vs 1.85. The previous page 7 (rendered from
  `ef3bb8a`'s `DemoPageSet` in a console host): 0.72 vs 0.90, which fails.
- Single and Benchmark show that image as page 07 after six Next commands.

## Commands

- `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded.
- `python3 tools/run-native-fixture.py <fixture binary>`:
  - before (`ef3bb8a`): 175 PASS;
  - after (`9a07bf1`, two runs): 177 PASS each (175 plus 2).
  All three ended in the known local-only `ReaderExampleTests`
  "Accessibility traversal failed" (`reader-example`), so
  `PASS all native suites` was not printed. New lines:
  - `PASS D8 page 7 stays 1800x2400 (others 900x1200) and its map needs the size: halving it loses 4.60 per channel vs 1.85 for the heading and text (limit 2x)`
  - `PASS D8 Single and Benchmark show page 07 as the 1800x2400 map page after Next`
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`:
  succeeded, 0 warnings (the first attempt failed on analyzer CA1861, a
  constant dash array; fixed before the commit).
- The page was inspected as a PNG rendered by the same `DemoPageSet` code in
  a console host (1800x2400 and a 700x600 crop of the town).

## Measurements (Mac, fixture, informational)

| Measure | Before | After |
| --- | --- | --- |
| Demo page set creation (`RESOURCE_CREATE`) | 5.9 ms, 36,360 B | 12.4 / 10.2 ms, 63,104 / 63,064 B |
| Scripted 20 turns, Single (`PERF_SCRIPTED_RUN`) avg / worst frame | 5.16 / 6.2 ms | 4.85 / 6.5 ms, 5.17 / 6.2 ms |
| `detail-page` suite | – | 394 / 384 ms |

Page set creation is a one-time cost when the demo first needs its pages.
The scripted run uses the same texture size, so frame times are in the same
range.

## Not run

- iOS simulator and Android demo builds: deferred to the Samples phase-end
  check by maintainer decision.
- S5 benchmark harness (not touched); Core tests, neutral MAUI tests,
  ApiCompat and the package consumer (no library change).
- Physical devices; `tools/ios-smoke.sh`; the `pagecurl-showcase-checks`
  real-input replay and a visual check in the running app (`cua` is not
  available in this session); hosted CI (runs only on pull requests to
  `master`).

## Device checks needed (maintainer)

1. iPhone, Android phone and Mac, Release demo, Single and Benchmark: go to
   page 07 and check that the street names and fine print are readable at
   rest and stay sharp while the page turns.
2. Record the S6 scripted run on each device as before; the page set's
   sizes are unchanged, so the numbers compare with earlier runs.
