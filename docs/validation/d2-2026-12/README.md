# D2 — Honest video sample (2026-12-06)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), macOS 27.2.1, .NET SDK 10.0.404, Release, Xcode 27.0 through
`DEVELOPER_DIR` for Apple builds. Implementation: `IMPL_HASH`.

## Status: done (demo only, relabelled; not device-verified on iOS or Android)

The plan offered two honest options: relabel the sample or capture the
current frame. D2 relabels. `PageCurl.Core`, `PageCurl.Maui`, public API and
shipped defaults are unchanged.

## What a Video turn shows (Mac Catalyst, measured)

A turn draws the page's stored snapshot (`FrontImage`); nothing refreshes it
during a turn (`RefreshSnapshotAsync` waits for the interaction to end), and
the demo had no refresh timer, although `docs/expanded-library-design.md`
said it did. Native fixture probes (not committed) at 1638 by 2184 px:

| Capture | Mean channel difference vs. poster | Observation |
| --- | ---: | --- |
| Automatic snapshot when Video opens | 38.6 | The clip's first frame (bunny from below), not the poster (flowers) |
| Same snapshot after 1.5 s of playback | 38.6 | Unchanged (difference to the first 0.0) |
| Explicit refresh at 1.5 s, before any turn | 41.2 | The playing frame (difference to the first 25.1) |
| Explicit refreshes 0.9–3.6 s after a cancelled turn (6 per run, 4 runs) | 38.6 | Still the first frame (difference 0.0) while the player reported `Playing`, rate 1 |

So on Mac Catalyst the snapshot is a video frame, not the poster, but it is
the frame from when Video opened; after a turn even Refresh snapshot kept the
pre-turn frame for at least 3 s. Whether the on-screen video also freezes
after a turn was not checked (`screencapture` from the fixture produced no
image). Each refresh took 34.2–43.3 ms on the UI thread (8 samples), so a
periodic refresh would drop frames; capturing the current frame
(`AVPlayerItemVideoOutput`, `PixelCopy`) needs player-specific code and device
evidence and was not attempted.

## What changed (`IMPL_HASH`)

- The Video caption gains "Turning shows a still frame, not the playing
  video." under the attribution (hidden when the bundled still replaces
  playback on Android below API 26, whose caption already says so). The page's
  semantic description appends the same sentence.
- New native suite `video-still`:
  `PASS D2 the Video caption says a turn shows a still, and a turn draws the stored still while playback advances`
  (the caption label with that text is visible and laid out; a drag on the
  Video page keeps drawing the same stored image while playback advances by
  more than 0.3 s; the cancelled turn returns to idle). About 1.1 s.
- Docs: `docs/expanded-library-design.md` (no refresh timer; capture cost),
  `docs/platform-notes.md` (measured Mac behavior), `docs/site/content.md`
  (Video section), `docs/testing.md` (`video-still`).

No existing check, budget, tolerance or golden changed.

## Commands

- `dotnet build tests/PageCurl.Apple.Tests/PageCurl.Apple.Tests.csproj -c Release -f net10.0-maccatalyst -p:RuntimeIdentifier=maccatalyst-arm64`: succeeded.
- `python3 tools/run-native-fixture.py <fixture binary>`, three runs at the
  final change: 157 PASS each, including the D2 line (playback 0.11–0.12 s to
  0.87–0.88 s during the drag); each ended in the known local-only
  `ReaderExampleTests` "Accessibility traversal failed" in the last suite
  (`reader-example`), so `PASS all native suites` was not printed. An earlier
  full run of a draft of this change (which also checked Refresh snapshot and
  was dropped because that check failed in later runs, see above) passed all
  suites: 166 PASS and `PASS all native suites`, `video-still` 1.9 s.
- Native wall time: `demo-regression` and other suites unchanged; `video-still`
  adds about 1.1 s.
- `dotnet build src/PageCurl.Demo/PageCurl.Demo.csproj -c Release` for
  `net10.0-maccatalyst` (`maccatalyst-arm64`), `net10.0-ios`
  (`iossimulator-arm64`) and `net10.0-android`: succeeded.
- `python3 -m unittest discover -s tools/tests -p 'test_*.py'`: 65 OK.

## Not run

Physical devices; iOS simulator journeys (`tools/ios-smoke.sh`; its Video
capture needs `idb`, unavailable here as in the D1 record); Android runtime;
the `pagecurl-showcase-checks` real-input replay (`cua` is not available in
this session); Core and neutral MAUI tests and the package consumer (no
library change); hosted CI (runs only on pull requests to `master`).

## Device checks needed (maintainer)

1. iPhone and Android phone, Release demo, Content → Video: let the clip play
   a few seconds, start a turn and hold it. Note whether the curl shows the
   clip's first frame, the poster still or a black page, and confirm the
   caption line is fully visible at phone width.
2. On each, use Refresh snapshot before and after a turn and note whether the
   next turn shows the frame playing at refresh time; on a Mac, check whether
   the on-screen video keeps playing after a cancelled turn.
3. If the maintainer wants the turn to show the current frame, that is a
   follow-up (frame capture per platform), not part of this relabel.
