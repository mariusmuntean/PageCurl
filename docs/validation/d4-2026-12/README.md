# D4 — Peel to reveal (2026-12-06)

Evidence from completed runs on an Apple Silicon Mac, macOS 27.2.1,
.NET SDK 10.0.404, Release, Xcode 27.0 through `DEVELOPER_DIR` for Apple
builds. Implementation: `7e62b9a`.

## Status: done (demo only; not device-verified)

`PageCurl.Core`, `PageCurl.Maui`, public API and shipped defaults are
unchanged, so ApiCompat, the package consumer and the Core/neutral MAUI tests
were not needed.

## What changed (`7e62b9a`)

- New scene "05  Peel" (mobile "Peel"), title "Peel to reveal": a square
  sticky note ("What has a spine but no bones?") pinned at
  `PageAnchor.TopLeft` over a card with the answer ("A book."). A drag from
  the free lower-right corner peels the note around the pinned corner; Next
  reveals the answer and Previous sticks the note back, through the same
  completion path as the gesture. The note's back is a darker yellow
  (`SolidColor`).
- The scene's `PageTurnView` is created on first open; a launch still owns one
  GPU surface. It takes the current turn distance, flicks, reduced motion and
  overlay drawing/graphics view/lighting settings. Anchor and Page shape are
  hidden in the scene and do not change it.
- The demo owns the note and answer images (`PeelNoteImages`) and disposes
  them after clearing the view when the page goes away. Copy is in
  `DemoPageCopy.cs` (`PeelNoteCopy`); the semantic description states the
  question, then the answer.
- Programmatic turns (Next/Previous) use the library's edge turn, as in every
  scene; only the gesture shows the cone. Making programmatic turns follow a
  pinned corner would be a library behavior change and was not attempted.
- Docs: `README.md`, `docs/site/index.md` (scene list), `docs/testing.md`
  (`peel-reveal`).

No existing check, budget, tolerance or golden changed.

## Commands

- `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded.
- `python3 tools/run-native-fixture.py <fixture binary>`: 161 PASS (D2's 157
  plus 4 new); ended in the known local-only `ReaderExampleTests`
  "Accessibility traversal failed" (`reader-example`), so `PASS all native
  suites` was not printed. New lines:
  - `PASS D4 Peel is created on first open (handler 11.6 ms, dispatch 35.4 ms) with the note pinned at its top-left corner over the answer`
  - `PASS D4 dragging the free corner peels the note around its pinned top-left corner on the GPU and reveals the answer`
  - `PASS D4 Next reveals the answer and Previous sticks the note back through the shared completion path`
  - `PASS D4 Peel keeps its pinned corner and square shape when the Anchor and Page shape options change, and re-opening reuses it`
- Native wall time: `peel-reveal` adds 0.72 s; other suites in their usual
  range (`scene-trim` 0.63 s, `video-still` 1.1 s, `demo-regression` 22.5 s).
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release` for
  `net10.0-maccatalyst` (`maccatalyst-arm64`), `net10.0-ios`
  (`iossimulator-arm64`) and `net10.0-android`: succeeded.

## Not run

Physical devices; iOS simulator journeys (`tools/ios-smoke.sh`); Android
runtime; the `pagecurl-showcase-checks` real-input replay and a visual
inspection of the peel at phone width (`cua` is not available in this
session); hosted CI (runs only on pull requests to `master`).

## Device checks needed (maintainer)

1. iPhone and Android phone, Release demo, Peel: drag the lower-right corner
   toward the top left; the note should curl around the pinned top-left
   corner, showing its yellow back, with the answer underneath. Release past
   halfway to reveal; Previous to restore.
2. Confirm the note text and the "Peel" button are fully visible in the
   compact layout, and that VoiceOver/TalkBack reads the question, then the
   answer after a reveal.
