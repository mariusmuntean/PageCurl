# R3 — Single-pass, resolution-capped Apple snapshots (2026-12-05)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), macOS 27.2.1, .NET SDK 10.0.404, Release, Xcode 27.0 through
`DEVELOPER_DIR` for Apple builds. Implementation: `24c89e6` (library, native
fixture). Before: `bef6e92`.

## Status: implemented and on by default

R3 has no Gate in the plan. Its acceptance (exact size and color/alpha
checks unchanged, a capture-time reduction in the native fixture, unchanged
cancellation) is met on this Mac, so the single-pass path ships on
(`PageContentSnapshotter.SinglePassByDefault = true`). The two optional
parts keep today's behavior: `afterScreenUpdates` stays `true`, and the
resolution cap exists but is off. No public API changed. Device numbers do not
exist yet; see [Device check needed](#device-check-needed-maintainer).

## What changed

`PageContentSnapshotter` on iOS and Mac Catalyst:

- **One pass.** The capture allocates a zeroed native buffer
  (`NativeMemory.AllocZeroed`, so it starts transparent like the non-opaque
  UIKit renderer), wraps it in a `CGBitmapContext` (sRGB, 8-bit premultiplied
  BGRA), flips and scales the CTM, pushes the context and calls
  `DrawViewHierarchy` once. `SKImage.FromPixels` then wraps the same memory
  with a cached release delegate that frees it. No copy is made.
- **Ownership.** The returned image owns its buffer; Skia calls the release
  delegate when the last reference goes away (dispose or finalizer, any
  thread). A capture that throws or is cancelled frees the buffer before it
  returns. Caller-supplied images are not involved. `PageCurl.Maui` now sets
  `AllowUnsafeBlocks` for the two `NativeMemory` calls.
- **Size.** The scale comes from the format UIKit picks for a
  `UIGraphicsImageRenderer` of the same size (constructed, never drawn), and
  pixel size is `ceil(points * scale)`, the renderer's own rounding. Sizes
  match the old path exactly, including fractional bounds.
- **Cancellation.** Checked before the capture, after the draw (buffer freed)
  and after the image exists (image disposed), the same observable points as
  before. The old path's extra check between its passes has no counterpart
  because there is no second pass.
- **Switches (internal).** `SinglePassByDefault = false` restores the previous
  three-pass path unchanged. `AfterScreenUpdatesByDefault` (default `true`)
  feeds `DrawViewHierarchy`. `MaximumPixelSize` on a snapshotter caps the
  capture by lowering the scale uniformly, only when the native size exceeds
  it. `CapToRendererPixelSizeByDefault` (default `false`) makes
  `PageCurlView` and `PageSpreadView` set that cap on their default
  snapshotter before each capture to the control's pixel size (the renderer
  spans the control; it is hidden and unpainted while idle, so its canvas size
  is not used). `LiveBuffers` counts buffers not yet freed, for the fixture.

### `afterScreenUpdates: false` (evaluated, not adopted)

On presented, settled content `false` produced identical pixels (max diff 0)
and was not faster (17.29 to 17.72 ms median against 17.45 to 17.62 ms with
`true`, see below). `true` also commits pending layout and content changes,
which the snapshot needs after `LayoutIfNeeded` and content updates. It stays
`true`.

### Resolution cap (implemented, off)

Capping at the control's pixel size lowers memory only when content is laid
out larger than the control, and changes snapshot resolution, which is an
output change the plan reserves for an explicit decision. It stays off
pending maintainer approval; the fixture checks it in both states.

## Native evidence on this Mac (not a device)

`PERF_R3` captures a 585 by 780 point page (1170 by 1560 pixels at 2x: a
gradient border, a 32 pt heading and 24 lines of 16 pt text) 21 times per
path after three warm-ups, in alternating order:

| Run | Three-pass median ms | p95 | Single-pass median ms | p95 | Single-pass, no screen update | Change |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 28.84 | 35.00 | 17.45 | 19.00 | 17.72 | −39.5% |
| 2 | 29.45 | 32.35 | 17.62 | 18.68 | 17.29 | −40.2% |
| 3 | 29.64 | 31.07 | 17.58 | 18.33 | 17.47 | −40.7% |

Memory per capture of that page, same runs (identical in all three):

| | Three-pass | Single-pass |
| --- | ---: | ---: |
| UIKit intermediate format | 16 bits per channel, 64 bpp | none |
| Transient buffers (UIKit image + sRGB context) | 21.9 MB | 0 |
| Retained image | 7.3 MB | 7.3 MB |
| Physical footprint per held capture (two samples) | 32.8 / 27.9 MB | 7.0 / 7.0 MB |

The footprint column holds ten captures, measures `ri_phys_footprint`, and is
informational: the kernel updates it lazily and UIKit's intermediates are
autoreleased, so the old path's memory lingers until the run loop drains.

The demo's own capture probe (`SNAPSHOT_CAPTURE`, the two scene snapshots in
`DemoRegressionTests`, timed through the real snapshotter):

| Build | Run 1 | Run 2 | Run 3 |
| --- | ---: | ---: | ---: |
| `bef6e92` | 111.8 ms | 106.3 ms | 106.4 ms |
| `24c89e6` | 62.7 ms | 61.9 ms | 62.5 ms |

## Before/after on S5 (CPU raster harness)

The harness runs `PageCurlRenderer` and `PageTurnController` on the neutral
target, which R3 does not change (the snapshotter is Apple-only; the view
changes are behind `#if IOS || MACCATALYST`), so the expected change is zero.
Built DLLs run directly, four full pairs in ABBA order (after, before, before,
after, after, before, before, after), load average 3.5 to 5.4.

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| build edge 64x64 | 863.18 | 866.77 | +0.1% | −0.6..+0.9% |
| build spread 64x64 | 953.10 | 957.08 | +0.4% | +0.1..+0.4% |
| build cone 64x64 | 778.78 | 780.97 | +0.1% | −0.3..+0.9% |
| build edge 24x32 | 124.70 | 125.21 | −0.2% | −1.7..+2.7% |
| build spread 24x32 | 139.12 | 140.01 | −0.1% | −1.2..+3.7% |
| build cone 24x32 | 101.56 | 103.53 | +2.0% | +1.4..+2.2% |
| render edge 64x64 | 12,749.61 | 12,746.63 | −0.5% | −0.7..+0.6% |
| render spread 64x64 | 13,312.12 | 13,350.86 | +0.3% | −0.7..+2.0% |
| render cone 64x64 | 8,560.72 | 8,577.45 | +0.5% | −0.2..+0.7% |
| render edge 24x32 | 8,455.28 | 8,394.86 | −0.5% | −1.0..+1.2% |
| render idle | 1,445.82 | 1,456.76 | +0.5% | −4.9..+2.6% |
| skvertices copy 64x64 | 42.71 | 43.85 | +2.7% | −3.5..+5.2% |
| skvertices copy 24x32 | 8.56 | 8.66 | +0.6% | −0.1..+2.6% |
| controller drag sample | 0.03 | 0.03 | +0.0% | +0.0..+0.0% |
| controller settle turn | 0.65 | 0.65 | +0.0% | −1.5..+3.1% |
| build adaptive edge | 47.97 | 48.05 | +0.1% | −0.1..+0.3% |
| build adaptive edge straight | 42.40 | 42.55 | +0.3% | −0.0..+0.9% |
| render adaptive edge | 12,220.32 | 12,219.10 | +0.3% | −0.8..+1.3% |
| build adaptive spread | 55.86 | 55.99 | +0.0% | −0.8..+0.3% |
| build adaptive spread early | 47.17 | 47.17 | −0.3% | −0.5..+0.5% |
| render adaptive spread | 13,375.10 | 13,411.82 | +0.6% | −1.4..+1.8% |
| build adaptive cone | 17.19 | 17.16 | −0.1% | −0.8..+0.5% |
| build adaptive cone min sine | 18.12 | 18.04 | −0.4% | −1.5..+1.5% |
| build cone min sine 64x64 | 799.74 | 796.62 | −0.5% | −0.9..+0.1% |
| render adaptive cone | 9,629.94 | 9,673.72 | +0.3% | −0.4..+2.1% |
| render adaptive mode edge | 11,732.01 | 11,844.83 | +0.6% | +0.3..+2.7% |
| render adaptive mode spread | 13,031.93 | 13,077.88 | +0.4% | −0.9..+1.6% |
| render adaptive mode cone | 9,412.20 | 9,364.65 | −0.5% | −2.4..+2.7% |
| cpu frame grid edge | 1,133.20 | 1,136.62 | +0.3% | −0.6..+1.4% |
| cpu frame grid spread | 1,235.41 | 1,241.06 | +0.2% | −0.3..+3.1% |
| cpu frame grid cone | 1,025.59 | 1,024.22 | +0.1% | −2.1..+3.0% |
| cpu frame adaptive edge | 65.34 | 65.55 | +0.9% | −1.0..+2.4% |
| cpu frame adaptive spread | 72.86 | 73.31 | +0.4% | +0.4..+0.9% |
| cpu frame adaptive cone | 34.62 | 34.73 | +0.3% | −5.4..+8.5% |

`--compare` passed for pairs 1 and 3 and failed for one row each in pair 2
(`skvertices copy 64x64` +5.2%) and pair 4 (`cpu frame adaptive cone`
+8.5%); the same rows improved in other pairs. Eight more ABBA pairs ran
each with `--filter`:

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| cpu frame adaptive cone | 32.21 | 32.24 | +0.0% | −3.3..+5.4% |
| skvertices copy 64x64 | 42.70 | 43.08 | +0.9% | −2.1..+4.0% |

No scenario regresses by more than 5% on the full-run medians; allocated
bytes per operation are identical in every scenario and every run.

## Tests

- Native fixture: new suite `SnapshotCaptureTests` (6 PASS lines plus
  `PERF_R3`), listed in [testing](../../testing.md#native-behavior-and-performance):
  - single pass against three pass for red, half-alpha red, gray,
    transparent, Display P3 red and gradient-plus-text content at 100 by 100,
    100.5 by 77.25 and 333.33 by 211.67 points: sizes equal, solid fills
    within 1 level (observed 1), rich content within 16 (observed 3, on up to
    15% of channels from gradient and antialiasing rounding);
  - cancellation before the capture and during its draw (a subview whose
    `Draw` cancels the token), in both paths: no image and no retained buffer;
  - the image stays intact after its view changes and leaves the window and
    a GC; ten held images hold exactly ten buffers, disposing them frees all
    ten, and 60 capture-and-dispose cycles leave none;
  - `MaximumPixelSize` fits 100 by 100 points at 2x into 60 by 40 as 40 by
    40, leaves a capture alone under a larger cap, and fits fractional bounds
    on the limiting axis;
  - the renderer cap is off by default (full-size snapshot, no cap set) and,
    when on, caps a `PageCurlView`'s 400 by 300 point content at its 200 by
    150 point control size;
  - the single-pass median is below the three-pass median.
- Existing native snapshot checks (five colors, dimensions, Display P3 red)
  and every other fixture assertion are unchanged and pass. Existing tests,
  goldens and assertions are unchanged; all 31 golden cases pass.

## Commands

- Native Apple fixture (Release, `tools/run-native-fixture.py`): `24c89e6`
  three runs, each 133 PASS (127 before plus 6) with all R3 checks passing;
  `bef6e92` three runs, each 127 PASS. Every run of both builds exited 1 on
  the known `ReaderExampleTests` "Accessibility traversal failed" host
  failure; PASS lines of `24c89e6` equal `bef6e92`'s plus the six R3 lines.
  The reader suite runs last; R3's suite runs before it.
- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 9 groups pass
- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release` — 17 groups pass (Core unchanged)
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release` for
  `net10.0`, `net10.0-android`, `net10.0-ios`, `net10.0-maccatalyst` —
  0 warnings, 0 errors
- `bash tools/test-package-consumer.sh` — pass (packs with validation against 0.1.2)
- Demo builds: `net10.0-ios` Release (`iossimulator-arm64`),
  `net10.0-maccatalyst` Debug — 0 warnings, 0 errors
- `tests/PageCurl.Benchmarks` with `--markdown`, `--filter` and `--compare`, as above
- `IOS_SMOKE_OUTPUT=<scratch> ./tools/ios-smoke.sh` — exit 1: build, install,
  launch and light/dark screenshots completed on the iPhone simulator; the
  gesture stage stopped on the known missing `SimulatorKit.framework`, as in
  earlier records. The launch screen is the Single scene, which draws images
  and takes no snapshot, so this run is not iOS evidence for R3.

Not run: iOS snapshot capture at runtime (no simulator or device check
reaches a snapshot scene), Windows and Android runtime (R3 changes neither
platform's snapshotter), `tools/test-quick-start.sh` (no documented example
changed), devices.

## Risks for device validation

- Phones draw at 3x: a full-screen page is about 1170 by 2532 pixels, 11.9 MB
  per snapshot. The old path also held a 23.7 MB 16-bit intermediate (on
  wide-color devices) and an 11.9 MB sRGB copy per capture, so the saving
  should be larger than on this Mac, but it is not measured.
- Color: Core Graphics now converts Display P3 and extended-range content
  straight into the sRGB context instead of through UIKit's intermediate.
  The fixture checks P3 red and solid colors within one level on this Mac's
  display; a P3 iPhone screen is not checked.
- `UIVisualEffectView`, video layers and Metal-backed subviews render through
  `DrawViewHierarchy` as before; only the destination context changed.

## Device check needed (maintainer)

Release demo, performance overlay on, on a recent iPhone and an older one:

1. Content scene, Interactive page: tap **Add one** repeatedly and refresh;
   in Instruments (Time Profiler) compare
   `PageContentSnapshotter.CaptureAsync` time with
   `PageContentSnapshotter.SinglePassByDefault = false` (one-line local
   change). Expect roughly 40% less, as on this Mac.
2. Allocations or VM Tracker: peak memory during a capture should drop by
   about two snapshot sizes plus the 16-bit intermediate.
3. Visual: Content, Backside and Spread scenes in light and dark mode on a P3
   display; snapshot colors, text and translucent elements must match the
   live content and the old path (screenshots of a turn's first frame).
4. Video scene: the poster or frame shown during a turn must look the same
   as with the old path.
5. Optional: with `CapToRendererPixelSizeByDefault = true`, check that
   snapshots of content larger than the control stay sharp during a turn and
   memory drops; if so, the maintainer can decide whether to enable it.
