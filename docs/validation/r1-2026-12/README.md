# R1 — Pre-upload textures and mipmaps while idle (2026-12-05)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), macOS 27.2.1, .NET SDK 10.0.404, Release, Xcode 27.0 through
`DEVELOPER_DIR` for Apple builds. Implementation: `3958403` (library, MAUI
tests, native fixture). Before: `47576e3`.

## Status: implemented and on by default; the performance claim is a Gate

The plan gates only R1's claim (a shorter first turn frame on device), not the
merge. The path is therefore on by default
(`PageCurlRenderer.PreUploadTexturesByDefault = true`). It changes no pixels
(checked byte for byte on a Metal context, below) and no public API. No device
numbers exist yet; see [Device check needed](#device-check-needed-maintainer).

## What changed

`PageCurlRenderer` keeps a `PageTextureCache` with four slots: front, back,
under page and previous page.

- **Upload.** On an idle frame whose surface has a live (not abandoned)
  `GRContext`, every raster image without a copy gets one through
  `SKImage.ToTextureImage(context, mipmapped: true)`, once per distinct
  image (front reused as previous page uploads once). Active frames never
  upload; they draw the caller's image until the next idle frame, as before.
- **Draw.** Idle and active frames draw the copy in place of the source:
  under page, front, mirrored or custom backside.
- **Ownership.** Copies are keyed by source reference and context. The
  library disposes a copy when its source leaves every slot (a copy shared by
  two slots survives until both change), all copies when the frame's
  context differs from theirs or is abandoned (context loss), and all copies
  in `ReleaseResources`, which handler teardown calls. Shaders that may hold
  a disposed copy are dropped with it. Caller images are never disposed, and
  never read after they are unassigned. A caller's texture-backed image is
  drawn as is; an upload that returns the source itself (same native object)
  or fails is not owned and not retried for that image.
- **Skipped.** Raster surfaces (golden tests, benchmarks, any future software
  backend) pass no `GRContext` and never upload. `PreUploadTextures = false`
  on a renderer restores the previous path exactly.
- `PageCurl.Maui` exposes its internals to `PageCurl.Apple.Tests` so the
  native fixture can reach the renderer and cache. No public API was added.

Expected gain: the first frame of a turn no longer uploads the back page
(custom backside) or the previous page (backward turn). The front and under
pages were already drawn, and therefore uploaded, on the idle frame before.
The upload moves to the idle frame after images change, and textures stay
resident while their images are assigned instead of being purgeable by
Skia's resource cache.

## GPU evidence on this Mac (not a device)

The native fixture's `PERF_R1_METAL` renders a 1170 by 1560 page with a
custom backside onto an offscreen Metal surface: idle frame, first turn
frame, second turn frame, each measured as `Render` plus a synchronous flush,
fresh images per trial, nine trials, medians in ms.

| Run | Idle without | Idle with | First turn without | First turn with | Second without | Second with |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 3.37 | 7.72 | 6.24 | 5.56 | 5.20 | 5.17 |
| 2 | 3.63 | 8.02 | 6.46 | 5.97 | 5.80 | 5.89 |
| 3 | 4.84 | 11.56 | 7.93 | 6.30 | 6.50 | 6.20 |

The first turn frame is 8% to 21% shorter, and the steady second frame is
unchanged. The idle frame after an image change grows by 4.4 to 6.7 ms: it now
uploads all three pages with CPU-built mipmaps, where the old idle frame
uploaded two. The total grows because the old path uploaded the back page
for the mesh shader without mipmaps. The fixture asserts only that the
first-turn median falls. This is Metal on a desktop GPU with unified memory,
not the shipped GL path on a phone.

The demo's GL surface, the shipped Apple path, was checked for behavior, not
timing: an idle paint holds texture-backed copies of front, back and under
page (so `SKSurface.Context` is a `GRContext` there), replacing the back image
releases only its copy, and handler teardown disposes all copies while the
caller images keep their pixels.

The S6 scripted run measures paint time without the flush, where GL uploads
happen, so it cannot show the gain. Same host, same session:

| Build | Avg ms | Worst ms | Frames |
| --- | ---: | ---: | ---: |
| `47576e3` | 4.6 | 6.5 | 659 |
| `3958403` run 2 | 4.6 | 6.1 | 660 |
| `3958403` run 3 | 4.6 | 5.5 | 660 |

## Before/after on S5 (CPU raster harness)

The benchmark harness renders on a CPU raster surface with no GPU context, so
it cannot show any upload gain. It shows the bookkeeping cost on the raster
path. Before: `47576e3`. After: `3958403`. Built DLLs run directly, four
full pairs in ABBA order (after, before, before, after, after, before,
before, after), load average 3.4 to 7.2 (other desktop apps were running).

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| build edge 64x64 | 862.40 | 870.27 | +1.0% | +0.4..+3.1% |
| build spread 64x64 | 951.57 | 959.54 | +1.0% | +0.2..+2.7% |
| build cone 64x64 | 779.88 | 789.84 | +1.3% | +0.4..+3.3% |
| build edge 24x32 | 125.59 | 129.17 | +2.4% | −0.3..+8.7% |
| build spread 24x32 | 138.25 | 145.63 | +5.6% | −0.9..+12.3% |
| build cone 24x32 | 100.44 | 106.07 | +4.7% | −2.0..+13.8% |
| render edge 64x64 | 12,733.91 | 12,861.00 | +1.0% | −2.8..+4.1% |
| render spread 64x64 | 13,202.49 | 13,272.95 | +0.7% | −0.4..+6.2% |
| render cone 64x64 | 8,584.04 | 8,612.02 | +0.5% | −1.1..+2.1% |
| render edge 24x32 | 8,318.31 | 8,291.22 | −0.3% | −1.7..+12.2% |
| render idle | 1,517.51 | 1,492.93 | −2.4% | −2.5..+0.7% |
| skvertices copy 64x64 | 42.77 | 42.84 | −0.1% | −0.6..+0.8% |
| skvertices copy 24x32 | 8.71 | 8.62 | −0.4% | −1.8..+0.6% |
| controller drag sample | 0.03 | 0.03 | +0.0% | +0.0..+0.0% |
| controller settle turn | 0.65 | 0.65 | +0.8% | +0.0..+3.1% |
| build adaptive edge | 47.62 | 47.91 | +0.7% | −0.3..+2.8% |
| build adaptive edge straight | 42.11 | 42.50 | +1.0% | −0.2..+2.9% |
| render adaptive edge | 12,143.43 | 12,244.79 | +0.6% | −0.3..+4.6% |
| build adaptive spread | 55.61 | 56.16 | +1.0% | −0.6..+4.2% |
| build adaptive spread early | 46.91 | 47.22 | +0.7% | −0.4..+5.0% |
| render adaptive spread | 13,334.65 | 13,522.66 | +1.7% | +0.4..+5.6% |
| build adaptive cone | 17.16 | 17.24 | +0.5% | +0.2..+0.9% |
| build adaptive cone min sine | 17.96 | 18.11 | +0.8% | +0.6..+1.2% |
| build cone min sine 64x64 | 790.41 | 798.14 | +1.1% | −0.1..+3.7% |
| render adaptive cone | 9,532.02 | 9,607.65 | +0.6% | −0.7..+8.5% |
| render adaptive mode edge | 11,760.79 | 11,768.17 | −0.1% | −0.7..+6.4% |
| render adaptive mode spread | 12,887.31 | 12,966.12 | +0.6% | −0.5..+7.4% |
| render adaptive mode cone | 9,234.35 | 9,315.30 | +1.0% | +0.0..+9.7% |
| cpu frame grid edge | 1,135.04 | 1,140.53 | +0.5% | +0.0..+2.9% |
| cpu frame grid spread | 1,235.85 | 1,240.62 | +0.4% | +0.1..+2.3% |
| cpu frame grid cone | 1,025.06 | 1,023.98 | −0.1% | −0.7..+3.8% |
| cpu frame adaptive edge | 64.78 | 65.38 | +1.1% | +0.1..+2.3% |
| cpu frame adaptive spread | 72.27 | 73.09 | +0.8% | −0.2..+3.7% |
| cpu frame adaptive cone | 34.64 | 34.60 | −0.1% | −4.5..+6.6% |

`--compare` passed for pairs 1 and 3 and failed for pairs 2 and 4 on the
24 by 32 builds (+8.9% to +13.8%) and, in pair 4, on several render rows.
The `build` scenarios run only `PageCurl.Core`, whose source R1 does not
touch; the S5 record already treats under about 7% on these scenarios as
noise under load. To check, eight more ABBA pairs ran with `--filter 24x32`:

| Scenario | Median of paired changes | Range |
| --- | ---: | ---: |
| build edge 24x32 | −4.4% | −9.6..+6.1% |
| build spread 24x32 | −5.4% | −13.9..+14.5% |
| build cone 24x32 | −3.0% | −15.2..+21.1% |
| render edge 24x32 | −3.3% | −12.3..+6.0% |
| skvertices copy 24x32 | −0.8% | −2.4..+1.4% |

No scenario regresses by more than 5% across the combined evidence; the only
full-run median above 5% (`build spread 24x32`, +5.6%) is in unchanged Core
code and reverses to −5.4% in the filtered pairs. Allocated bytes per
operation are identical in every scenario and every pair.

## Tests

- MAUI: new group `PageTextureCacheTests` (11 checks). A neutral host has no
  GPU context, so the cache is keyed by a test object and a raster stand-in
  uploader. Covered: on by default and raster frames never upload; idle frames
  upload each distinct image once and draw the copy; active frames do not
  upload; replacing, moving and clearing images dispose exactly the unused
  copies; `ReleaseResources`, `PageTurnView` handler teardown, a context
  change and context loss dispose every copy while all caller images keep
  their pixels; identity and failed uploads are neither owned nor retried;
  copies render the same pixels as sources (idle and active, mirrored,
  custom and solid backsides, forward and backward); warmed idle frames with
  copies allocate 0 bytes and active frames at most two vertex wrappers; the
  switch restores the old path.
- Mutations, each caught: no cache clear in release; an identity upload
  treated as an owned copy; uploads on active frames; disposing a copy still
  used by another slot.
- Native fixture: five new assertions (GL copies, GL replacement, GL
  teardown, Metal pixel identity, Metal first-turn timing) plus the
  `PERF_R1_METAL` line.
- Existing tests, goldens and assertions are unchanged. All 31 golden cases
  pass in every pass.

## Commands

- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 8 groups pass, `GOLDEN cases=31 adaptive=23`, `adaptive-spread=2`, `adaptive-cone=4`, `adaptive-mode=31`
- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release` — 17 groups pass (Core unchanged)
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0` — 0 warnings, 0 errors
- `bash tools/test-package-consumer.sh` — pass (packs with validation against 0.1.2)
- Demo builds: `net10.0-android` Release, `net10.0-ios` Release
  (`iossimulator-arm64`), `net10.0-maccatalyst` Debug — 0 warnings, 0 errors
- Native Apple fixture (Release, `tools/run-native-fixture.py`), three runs of
  `3958403`: run 1 had 123 PASS and exited 1 on the known `ReaderExampleTests`
  "Accessibility traversal failed" host failure; runs 2 and 3 had 132 PASS
  and exited 0. `47576e3` in the same session: 127 PASS, exit 0. The reader
  failure is intermittent on this host; R1's checks run before it and passed
  in all three runs.
- `tests/PageCurl.Benchmarks` with `--markdown` and `--compare`, as above

Not run: `tools/test-quick-start.sh` (no documented example changed),
`tools/ios-smoke.sh`, Windows, devices.

## Follow-up: flaky allocation check (2026-12-05)

CI run 47531595407 (`094d5a0`, job `mobile`, macOS arm64) failed
`Warmed_frames_with_copies_allocate_nothing_extra` with 7,880 bytes; the
next two runs with the same code passed. The library did not allocate; the
measurement was disturbed by two runtime effects, both reproduced on this
Mac by running the built MAUI test runner 10 at a time:

- A background gen2 collection still running from earlier groups makes
  `GC.GetAllocatedBytesForCurrentThread` jump by up to about 8 KB across code
  that allocates nothing (a probe measured 548 jumps, max 8,088 bytes, without
  settling and none after a blocking collection plus a no-GC region; none
  with `DOTNET_gcConcurrent=0`). This explains the CI value and the local
  2,384 and 8,040 extra bytes.
- A one-time 48-byte allocation in one frame while tiered compilation
  replaces code (frame 36 to 61 of a loop, varying with load). A loop of
  `DrawMesh` alone shows it; loops of its Skia calls or its vertex loop alone
  do not. None in 80 runs each with `DOTNET_TieredCompilation=0` or
  `DOTNET_TieredPGO=0`, 30 with `DOTNET_TieredPGO_InstrumentOnlyHotCode=0`;
  30 of 30 runs with `DOTNET_TC_OnStackReplacement=0`. It recurs in no
  later frame of a 2,000-frame loop.

Fix (test harness only, thresholds and assertions unchanged): the allocation
checks in `PageCurlRendererTests`, `PageTextureCacheTests` and
`FrameClockTests` measure inside `AllocationWindow`, and the MAUI test project
runs without tiered compilation. Before: 9 of 40 runs failed (renderer,
idle and active R1 checks); with the window alone 13 of 160 failed (48-byte
case only). After both: 200 of 200 runs passed.

### Core runner (2026-12-05)

CI runs 47539389452 (`bef6e92`), 47542793358 (`24c89e6`) and 47545449310
(`34bb6b1`), job `mobile`, step "Run platform-free tests", failed Core
zero-allocation checks with 8,016 (adaptive strip build), 6,192 (reference
mapping) and 8,016 bytes (adaptive strip build). Same measurement noise, not
a Core allocation. Running the built Core runner 10 at a time on this Mac
(10 CPUs, .NET 10, Release): 9 of 40 runs failed, in the adaptive strip
(6), adaptive cone (2) and reference-mapping (1) checks, with 368 to 8,016
bytes.

Fix (test harness only, thresholds and assertions unchanged): a
dependency-free copy of `AllocationWindow` in `tests/PageCurl.Core.Tests`
brackets all eight zero-allocation loops (adaptive strip, spread and cone
builds, reference mapping, grid edge, spread and cone builds, controller
turns), replacing the plain pre-measurement collection in
`PageTurnPerformanceTests`, and the Core test project runs without tiered
compilation, as the MAUI runner does. After: 100 of 100 runs passed, 10 at a
time. The window alone (`DOTNET_TieredCompilation=1`) passed 40 of 40; tiering
stays off for parity with the MAUI runner's measured 48-byte re-JIT case. A
sequential run takes about 55 s instead of 41 s. The benchmark harness
reports allocated bytes but asserts nothing on them, so it is unchanged.

## Risks for device validation

- On Android, `SKGLView` paints on its GL thread while handler teardown runs
  on the UI thread. `ReleaseResources` disposes the copies there, which
  unreferences GPU resources off the render thread. Copy creation, replacement
  and context-change disposal all run inside `Render`, on the render thread.
- Holding a copy keeps its `GRContext` alive. If a platform view disposed its
  context before handler teardown, the context would be destroyed when the
  copies are released, under whatever GL context is current then. The GL
  fixture's teardown passed on Mac Catalyst; no device has run it.
- Several assigned large pages stay resident as textures (about 9.7 MB each
  with mipmaps at 1170 by 1560).

## Device check needed (maintainer)

The claim needs a frame time that includes the GPU flush, which the S6
overlay does not measure. On a recent iPhone and a mid-range Android device,
Release demo:

1. Backside scene, backside option **Page** (custom content). Use a frame
   profiler that reports whole-frame time (Xcode Instruments, Core Animation
   or Metal System Trace; Android GPU Inspector or `adb shell dumpsys gfxinfo`).
2. After each page change, wait about a second (idle), then start a drag.
   Record the first drag frame's time and the idle frame right after the
   images change, for 20 turns.
3. Repeat with `PageCurlRenderer.PreUploadTexturesByDefault` set to `false`
   (one-line local change) and record both rows.
4. Remove and re-add the view (switch scenes repeatedly) and background the
   app while idle; check for blank pages, GL errors in the log and growing
   memory.
