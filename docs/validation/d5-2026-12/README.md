# D5 — Calendar flip (2026-12-06)

Evidence from completed runs on an Apple Silicon Mac, macOS 27.2.1,
.NET SDK 10.0.404, Release, Xcode 27.0 through `DEVELOPER_DIR` for Apple
builds. Implementation: `7062248`.

## Status: done (demo only; not device-verified)

`PageCurl.Core`, `PageCurl.Maui`, public API and shipped defaults are
unchanged, so ApiCompat, the package consumer and the Core/neutral MAUI tests
were not needed.

## What changed (`7062248`)

- New scene "06  Calendar" (mobile "Calendar"), title "Calendar flip": a 2027
  wall calendar, one month per page (720×900, 4:5) with a binding strip,
  bound at `PageAnchor.Top`. A drag from the bottom edge flips the month up
  over the binding. The library picks the direction from where the bottom
  edge is grabbed (right half: next month, left half: previous); the detail
  text says so. The page back is a plain paper color (`SolidColor`).
- Next/Previous move through the year on the shared completion path. As in
  every scene they use the library's edge (sideways) turn; making
  programmatic turns follow a top anchor would be a library behavior change
  and was not attempted.
- The scene's `PageTurnView` is created on first open; a launch still owns
  one GPU surface. It takes the current turn distance, flicks, reduced motion
  and overlay drawing/graphics view/lighting settings. Anchor and Page shape
  are hidden in the scene and do not change it.
- Month images (`CalendarPageImages`) are drawn when first shown: two on
  open, at most twelve (about 2.6 MB each). The demo owns them and disposes
  them after clearing the view when the page goes away. Copy is in
  `DemoPageCopy.cs` (`CalendarCopy`); the semantic description names the
  month, the year and the next month.
- Compact scene row: it already scrolled horizontally, but the selected
  button could stay partly behind the right edge (D3 record). Selecting a
  scene now scrolls the row the least distance that shows the whole button
  plus 8 points (`SceneRowScroll`), also when the row is laid out, so a scene
  chosen by `PAGECURL_DEMO_SCENE` is revealed too.
- Docs: `README.md`, `docs/site/index.md` (scene list), `docs/testing.md`
  (`calendar-flip`).

No existing check, budget, tolerance or golden changed.

## Commands

- `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded.
- `python3 tools/run-native-fixture.py <fixture binary>`: 166 PASS (D4's 161
  plus 5); ended in the known local-only `ReaderExampleTests`
  "Accessibility traversal failed" (`reader-example`), so `PASS all native
  suites` was not printed. New lines:
  - `PASS D5 Calendar is created on first open (handler 10.9 ms, dispatch 31.2 ms) bound at its top edge, drawing only January and February`
  - `PASS D5 dragging the bottom edge flips January up over the top binding on the GPU and shows February`
  - `PASS D5 Next and Previous move through all twelve months to both ends through the shared completion path`
  - `PASS D5 Calendar keeps its top binding and page shape when the Anchor and Page shape options change, and re-opening reuses it`
  - `PASS D5 compact scene row at 320, 390 and 600 points: all 6 scene buttons fit unsqueezed and selecting each scrolls it fully into view`
- Regression probe (not committed): with the reveal disabled the compact
  check failed with `Selecting "Benchmark" at 320 points left it outside the
  visible row: button 231-331, visible 0-301, row 479.`
- Native wall time: `calendar-flip` adds 1.2 s (it resizes the desktop
  window through its scene's size restrictions to 320, 390 and 600 points,
  then restores it); other suites in their usual range (`peel-reveal`
  0.74 s, `scene-trim` 0.63 s, `demo-regression` 22.4 s), and the suites
  after it passed at the restored size.
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release` for
  `net10.0-maccatalyst` (`maccatalyst-arm64`), `net10.0-ios`
  (`iossimulator-arm64`) and `net10.0-android`: succeeded.

## Not run

Physical devices; iOS simulator journeys (`tools/ios-smoke.sh`); Android
runtime; the `pagecurl-showcase-checks` real-input replay and a visual
inspection of the calendar and the compact scene row (`cua` is not available
in this session); hosted CI (runs only on pull requests to `master`).

## Device checks needed (maintainer)

1. iPhone and Android phone, Release demo, Calendar: drag the bottom edge
   (right half) upward; the month should lift up over the top binding,
   showing its plain back, with the next month underneath. Release past
   halfway to turn; Previous to go back.
2. In the compact layout, tap Calendar: the row should scroll so the whole
   button is visible; scroll back and tap Single. Confirm VoiceOver/TalkBack
   reads the month and the next month.
