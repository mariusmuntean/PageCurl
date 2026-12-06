# D6 — Magazine spread (2026-12-07)

Evidence from completed runs on an Apple Silicon Mac, macOS 27.2.1,
.NET SDK 10.0.404, Release, Xcode 27.0 through `DEVELOPER_DIR` for Apple
builds. Implementation: `871810a`.

## Status: done (demo only; not device-verified)

`PageCurl.Core`, `PageCurl.Maui`, public API and shipped defaults are
unchanged, so ApiCompat, the package consumer and the Core/neutral MAUI tests
were not needed.

## What changed (`871810a`)

- New scene "07  Magazine" (mobile "Magazine"), title "Magazine spread": its
  own `PageSpreadView` with an issue of four stories (coast, dunes, alpine
  lake, northern lights), one picture per spread. A picture is 1440×960, two
  pages of 720×960 (3:4); page p shows half p % 2 of picture p / 2 edge to
  edge, so each picture runs across the fold and the turning sheet carries
  the next picture's left half on its back. The story text sits on the left
  page, clear of the fold. A separate scene was simpler than a Spread mode
  and left every Spread check unchanged.
- Images: drawn in code by `MagazineSpreadImages` (seeded, 4-17 ms each in a
  console render on this Mac). No image file is bundled and nothing is
  downloaded. `THIRD-PARTY-NOTICES.md` records that they are the project's
  own work under its MIT license; each picture carries a "Generated
  illustration" credit. No public-domain or other third-party media was
  added.
- Reusable for D7: `LazyImageSet` (images made on first use by a factory,
  owned and disposed by the set) and `Views/ImageSliceView` (an
  `SKCanvasView` page drawing one vertical slice of a borrowed image,
  aspect-filled, no letterboxing). On iOS and Mac Catalyst the slice view
  draws no more pixels than its slice has (content scale clamped to slice
  width / view width, between 1 and the display scale).
- The view is created on first open; a launch still owns one GPU surface. It
  takes the current turn distance, flicks, reduced motion and overlay
  drawing settings. Anchor and Page shape are hidden there and do not change
  it. Pictures are drawn when first shown (two on open, at most four) and
  disposed when the page goes away. Copy is in `DemoPageCopy.cs`
  (`MagazineCopy`); the semantic description names the story and the next.
- Docs: `README.md`, `docs/site/index.md` (scene list), `docs/testing.md`
  (`magazine-spread`), `THIRD-PARTY-NOTICES.md`.

`calendar-flip`'s compact scene-row check enumerates `ShowcaseScene`, so it
now walks 7 buttons; its condition is unchanged, only the count in its PASS
text. No existing check, budget, tolerance or golden changed.

## Commands

- `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded.
- `python3 tools/run-native-fixture.py <fixture binary>`: 170 PASS (D5's 166
  plus 4); ended in the known local-only `ReaderExampleTests`
  "Accessibility traversal failed" (`reader-example`), so `PASS all native
  suites` was not printed. New lines:
  - `PASS D6 Magazine is created on first open (handler 24.7 ms, dispatch 73.1 ms) with one picture per spread, drawing only the first two`
  - `PASS D6 every page snapshot shows its half of the picture edge to edge, so pictures run across the fold and the turning sheet carries the next one (right page 0.4 vs 23.3; sheet back 0.3 vs 11.2; next right page 0.2 vs 11.0; left page 0.3 vs 11.2; previous sheet back 0.4 vs 23.3)`
    (mean channel difference on a 12×12 grid reaching 4% from each edge,
    against the half the page draws vs the other half; limits ≤ 12 and ≥ 3×)
  - `PASS D6 Next and Previous walk all 4 spreads to both ends through the shared completion path`
  - `PASS D6 Magazine keeps its page shape when the Page shape option changes, and re-opening reuses it`
- First-open cost before the pixel-density limit (same fixture, earlier runs
  of this change): dispatch 173.9 ms (mipmapped sampling) and 140.8 ms
  (linear sampling) against 73-80 ms with the limit; Spread's first open in
  the same runs was 63-72 ms. A page snapshot costs about 30 ms
  (819×1092 points captured at 2×) either way; that is the library's capture.
- Native wall time: `magazine-spread` adds about 2.8 s (two full snapshot
  refreshes and six Next/Previous turns that each wait for six page
  snapshots); fixture process 66-67 s; other suites in their usual range
  (`calendar-flip` 1.3 s, `peel-reveal` 0.75 s, `demo-regression` 22.5 s).
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release` for
  `net10.0-maccatalyst` (`maccatalyst-arm64`), `net10.0-ios`
  (`iossimulator-arm64`) and `net10.0-android`: succeeded, 0 warnings.

## App size

Release demo, built from `aee049f` (in a separate worktree) and from
`871810a`:

| Build | `aee049f` | `871810a` | Change |
| --- | --- | --- | --- |
| Android signed APK | 42,562,575 B | 42,619,919 B | +57,344 B (+0.13%) |
| Mac Catalyst app (sum of files) | 78,684,177 B | 78,810,289 B | +126,112 B (+0.16%) |

The increase is code only. Pictures cost memory instead: about 5.5 MB each
while drawn, at most four (22 MB) once the whole issue has been seen.

## Not run

Physical devices; iOS simulator journeys (`tools/ios-smoke.sh`); Android
runtime (the pixel-density limit is Apple-only; Android draws pages at the
display density); the `pagecurl-showcase-checks` real-input replay and a
visual inspection in the running app (`cua` is not available in this
session; the four pictures were inspected as PNGs rendered from the same
drawing code); hosted CI (runs only on pull requests to `master`).

## Device checks needed (maintainer)

1. iPhone and Android phone, Release demo, Magazine: drag the right page's
   outer edge; the picture should be cut at the fold, with the next
   picture's left half on the back of the turning page. Release past
   halfway; Previous to go back. Check that pages look sharp.
2. Confirm VoiceOver/TalkBack reads the story and the next story, and that
   the compact scene row reveals "Magazine" when tapped.
