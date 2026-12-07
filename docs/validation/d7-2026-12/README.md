# D7 — Book reader (2026-12-07)

Evidence from completed runs on an Apple Silicon Mac, macOS 27.2.1,
.NET SDK 10.0.404, Release, Xcode 27.0 through `DEVELOPER_DIR` for Apple
builds. Implementation: `8ed3065`.

## Status: done (demo only; not device-verified)

`PageCurl.Core`, `PageCurl.Maui`, public API and shipped defaults are
unchanged, so ApiCompat, the package consumer and the Core/neutral MAUI tests
were not needed.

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
  running app (`cua` is not available in this session); hosted CI (runs only
  on pull requests to `master`).

## Device checks needed (maintainer)

1. iPhone and Android phone, Release demo, Book: check that the text is
   readable at phone width (two pages share the width, so body type is about
   9-10 points in portrait) and that the Android serif fits the page.
2. Drag the right page's outer edge to turn; drag the slider to the end and
   release, then use Previous; confirm the last page sits alone.
3. VoiceOver/TalkBack: each open page reads "Page N." and its text; the
   slider reads "Go to page" with the pages and chapter.
