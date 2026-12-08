# D7 — Book reader (2026-12-07)

Evidence from completed runs on an Apple Silicon Mac, macOS 27.2.1,
.NET SDK 10.0.404, Release, Xcode 27.0 through `DEVELOPER_DIR` for Apple
builds. Implementation: `8ed3065`.

## Status: done (demo only; not device-verified)

Hosted CI found the Book's snapshot check failing on the runner's 1x
display; fixed in `8edb1c0` (see [Hosted CI](#hosted-ci-whole-pixel-pages-8edb1c0)).

`PageCurl.Core`, `PageCurl.Maui`, public API and shipped defaults are
unchanged, so ApiCompat, the package consumer and the Core/neutral MAUI tests
were not needed.

## Hosted CI: whole-pixel pages (`8edb1c0`)

Verify run 47807218836 (manual dispatch at `7d0dd1a`), mobile job
146592861340: attempt 1 stopped in `scene-switch-timing` on the known
timing flake ("Queued Single->Content switch exceeded its response budget
(24)"), a separate issue. Attempt 2 failed `book-reader`, though every
local run passed:
`The sheet back snapshot does not show page 3: difference 7.93 from it, 23.80 from page 5`
(local: 2.37 vs 25.08). The right page check before it passed.

What differs on the runner: its display is 1x. The fixture's 100x100-point
capture is 100x100 pixels there and 200x200 here.

Cause, measured here with temporary diagnostics (not committed): a Book
page was 707.2x1040 points. SkiaSharp's `SKCanvasView` draws at a whole
number of pixels (1414x2080 at 2x) and stretches that raster over the
view's 1414.4 pixels, so the page, on screen and in every snapshot, carries
its text resampled (fitted displacement from 0.05 pixel at the left edge to
0.65 at the right; none vertically, 2080 being whole). The check draws the
page at the snapshot's size (1415x2080), so it measured that resampling:
1.92-2.37. With the page views redrawn and captured at 1x, the same
geometry gave 7.80-8.74 for a page of text (the CI value: 7.93), the other
page staying at 24-25: at 1x the glyphs are half as many pixels. It was not
timing or windowing: each canvas matched its view's current size, and each
snapshot was of the right page, only resampled.

Fix (demo only): at 1x and 2x the Book spread pads its height so that each
page is a whole number of pixels: the page height a multiple of 25 pixels,
so the 0.68 (17/25) width is whole too (`BookPageStyle.WholePixelPageHeight`,
`MainPage.FitBookPagesToPixels`). One point of width stays spare, so the
spread's fit is set by the height; these sizes are exact in binary floating
point. Other scales (3x phones) keep the plain fit. A page loses less than
one 25-pixel step (here 705.5x1037.5 points instead of 707.2x1040).

Results here: the snapshots equal the drawn pages at 2x (0.00 for the right
page, sheet back and next right page). In the 1x simulation (page views at
1x inside a 2x window, which still resamples once more) the difference fell
from 7.80-8.74 to 3.70-3.86. The snapshot check, its limits and how
difference is computed are unchanged. New check:

- `PASS D7 the pages are whole pixels (705.5x1037.5 points drawn on a 1411x2075 canvas at 2x here; 7 viewports at 1x and 2x through the spread's fit), so a page's text is not stretched over its view or its snapshot`

Commands (`8edb1c0`):

- `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded.
- `python3 tools/run-native-fixture.py <fixture binary>`, twice: 178 PASS
  each (177 plus 1), ending in the known local-only `ReaderExampleTests`
  "Accessibility traversal failed"; `book-reader` 3.1-3.2 s, first open
  dispatch 112-119 ms. Now `PASS D7 pages are read as their text, and the turn's snapshots show the pages drawn (right page 0.00 vs 24.22; sheet back 0.00 vs 24.90; next right page 0.00 vs 24.22); the drag shows pages 3-4`.
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64` and
  `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-android`: succeeded, 0 warnings.
- Hosted Verify run 47814798058 (manual dispatch at `8edb1c0`): attempt 1
  stopped in `scene-switch-timing` on the known timing flake ("Queued spread
  switch exceeded its response budget (40)", queue 487.7 ms; start timer
  lateness mean 60.2 ms), before `book-reader` ran. Attempt 2 (failed job
  rerun once): success, every job; the native fixture printed 218 PASS and
  `PASS all native suites`. On the runner:
  - `PASS D7 the pages are whole pixels (408x600 points drawn on a 408x600 canvas at 1x here; 7 viewports at 1x and 2x through the spread's fit), so a page's text is not stretched over its view or its snapshot`
  - `PASS D7 pages are read as their text, and the turn's snapshots show the pages drawn (right page 0.00 vs 22.87; sheet back 0.00 vs 23.42; next right page 0.00 vs 22.87); the drag shows pages 3-4`
  - `PASS D7 Book is created on first open (handler 66.7 ms, dispatch 218.2 ms) on pages 1-2 of 29, with a page slider under the spread`:
    within the 250 ms budget but closer to it than run 47807218836's
    152.9 ms on the same runner type (start timer lateness 23.1 ms mean
    there; 112-119 ms here, unchanged by the fix). Worth watching.

## What changed (`8ed3065`)

- New scene "08  Book" (mobile "Book"), title "Book reader": its own
  `PageSpreadView` (paperback pages, 0.68) with a page slider under it.
- Text: chapters I and II of *Alice's Adventures in Wonderland* by Lewis
  Carroll (1865; the author died in 1898), 4,234 words, bundled as the
  embedded resource `src/PageCurl.Demo/Book/alice-chapters-1-2.txt`
  (23,119 bytes). Taken once from Project Gutenberg eBook #11 with its
  license header, footer and trademark removed, as its section 1.C permits.
  `THIRD-PARTY-NOTICES.md` records the source, the source file's SHA-256 and
  the license. Nothing is downloaded at build or run time.
- Pagination (`BookPagination`, no drawing or MAUI types): a title page, each
  chapter opening a page, indented paragraphs, verse and an address kept
  line by line, section breaks and italics; 29 pages, so the book ends on an
  odd page. Lines break by a fixed table of character widths (20 ems), not
  the platform's font, so every platform and window size gets the same pages
  and page numbers. `BookPageStyle` draws a page as text (Georgia on Apple
  platforms, the system serif elsewhere), justified, with running heads and
  page numbers, scaling the type so the book's widest line fits the page.
  `Views/BookPageView` is the page view; past the last page it is a blank
  sheet, which lies under the odd final page as it turns in.
- Windowing: only the six pages around the open spread (open pages, sheet
  backs, pages underneath) exist as views; each move replaces them, and the
  spread's snapshots follow them.
- Slider: previews the pages and chapter while dragged, moves the book on
  release, and moves at once on keyboard or screen-reader adjustment. A move
  during a turn returns the turn first (`CancelInteraction` completes it
  uncommitted), so no completion lands on the new spread. Next, Previous and
  drags use the spread's shared completion path.
- Accessibility: each page is a native element read as "Page N." and its
  text; the blank sheet is left out; the slider is described as "Go to page"
  with the current pages and chapter.
- The view is created on first open (a launch still owns one GPU surface)
  and takes the turn distance, flicks, reduced motion and overlay drawing
  settings. Anchor and Page shape are hidden there.
- Reader example: the five-page recipe in `docs/site/spreads.md` is compiled
  unchanged by the fixture (`reader-example`) and `tools/test-quick-start.sh`,
  so D7 follows its pattern (`PageSpreadNavigationState`, a blank page under
  the odd final page) in the demo and does not change it. Its assertions are
  untouched.
- D6's `LazyImageSet` and `ImageSliceView` were not used: pages are drawn as
  text, so there are no page images to own.
- Docs: `README.md`, `docs/site/index.md` (scene list), `docs/testing.md`
  (`book-reader`), `THIRD-PARTY-NOTICES.md`.

`calendar-flip`'s compact scene-row check enumerates `ShowcaseScene`, so it
now walks 8 buttons; its condition is unchanged, only the count in its PASS
text. No existing check, budget, tolerance or golden changed.

## Memory bound (fixture assertion)

Measured by count, not process memory. The suite wraps the spread's
snapshotter (the wrapper applies the library's capture-size cap to the
library's own snapshotter) and records every image. At each quiet point,
after the spread's refresh chain has drained, it requires: every snapshot the
spread holds came through the wrapper; live (undisposed) images equal held
images equal occupied slots, at most 6; `BookPageView`s under the spread
equal occupied slots; the turn renderer holds at most 4 GPU copies. The walk
checks spreads 1, 8, 15 (the odd last page, 5 slots), 12 and 13 after slider
jumps and a Next turn; the suite's other journeys also show pages 3-4,
11-12 and 27-29. Result: 45 snapshots captured, at most 6 live, all others
disposed; 0 GPU copies at the checks (the overlay holds copies only while
turning).

## Commands

- `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded.
- `python3 tools/run-native-fixture.py <fixture binary>` (final run): 175
  PASS (D6's 170 plus 5); ended in the known local-only
  `ReaderExampleTests` "Accessibility traversal failed" (`reader-example`),
  so `PASS all native suites` was not printed. New lines:
  - `PASS D7 the 4234-word excerpt is set into 29 pages (odd) with every word in order, no line wider than 20 ems, at most 20 lines a page, and each chapter opening a page`
  - `PASS D7 Book is created on first open (handler 23.1 ms, dispatch 117.2 ms) on pages 1-2 of 29, with a page slider under the spread`
  - `PASS D7 pages are read as their text, and the turn's snapshots show the pages drawn (right page 1.92 vs 24.20; sheet back 2.37 vs 25.08; next right page 2.30 vs 24.20); the drag shows pages 3-4`
    (mean channel difference over every second pixel against the page the
    style draws at the snapshot's size vs another page; limits ≤ 6 and ≥ 2×)
  - `PASS D7 the slider previews while dragged and moves on release or adjustment, even during a turn; the last spread is page 29 alone over a blank page, with Next disabled`
  - `PASS D7 across the book (pages 1 to 29, 5 spreads checked, 45 page snapshots captured in this suite), the spread held one live snapshot per occupied slot at each of 5 checks (at most 6), every earlier one was disposed, page views matched the occupied slots (at most 6) and the turn renderer held 0 GPU copies (limit 4)`
- Earlier runs of the same change: the first run stopped in
  `scene-switch-timing` with a `TimeoutException` in
  `Queued_switch_after_rendered_drag` (before any Book code ran; that suite
  passed in the six later runs). Later runs found and fixed test-side issues
  only: the text resource missing from the fixture project, a mid-turn probe
  that needs an animated turn, and the walk's bookkeeping. A walk over every
  spread took 9.4 s, so it now samples the book.
- Native wall time: `book-reader` 3.9 s; fixture process 70.8 s (D6: 66-67 s);
  other suites in their usual range (`calendar-flip` 1.5 s, `magazine-spread`
  2.8 s, `demo-regression` 22.5 s). First open dispatch is 117-129 ms
  (Magazine 73 ms): six full-density text canvases; budget 250 ms.
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded, 0 warnings.
- Page drawing was also inspected as PNGs rendered by the same
  `BookPagination`/`BookPageStyle` code in a console host (800 and 360 pixel
  pages: title page, chapter opening, verse, section break, last page).

## App size

Release demo, Mac Catalyst (`maccatalyst-arm64`), built from `ad2f8c2` (in a
separate worktree) and from `8ed3065`:

| Build | `ad2f8c2` | `8ed3065` | Change |
| --- | --- | --- | --- |
| Mac Catalyst app (sum of files) | 78,810,609 B | 79,094,401 B | +283,792 B (+0.36%) |

The text is 23,119 bytes of that; the rest is code.

## Not run

- iOS simulator and Android demo builds: deferred to the Samples phase-end
  check by maintainer decision; the Android APK size change is therefore not
  measured here.
- Physical devices; iOS simulator journeys (`tools/ios-smoke.sh`); the
  `pagecurl-showcase-checks` real-input replay and a visual inspection in the
  running app (`cua` is not available in this session); hosted CI for
  `8ed3065` itself (it ran later by manual dispatch; see
  [Hosted CI](#hosted-ci-whole-pixel-pages-8edb1c0)).

## Device checks needed (maintainer)

1. iPhone and Android phone, Release demo, Book: check that the text is
   readable at phone width (two pages share the width, so body type is about
   9-10 points in portrait) and that the Android serif fits the page.
2. Drag the right page's outer edge to turn; drag the slider to the end and
   release, then use Previous; confirm the last page sits alone.
3. VoiceOver/TalkBack: each open page reads "Page N." and its text; the
   slider reads "Go to page" with the pages and chapter.
