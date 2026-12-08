# R7 — GPU lighting shader with vertex-shade fallback (2026-12-06)

Evidence from completed runs on an Apple Silicon Mac (M1 Pro, 10 logical
CPUs), macOS 27.2.1, .NET SDK 10.0.404 (.NET 10.0.15), Release, Xcode 27.0
through `DEVELOPER_DIR` for Apple builds. Implementation: `5467166` (library,
neutral tests, lighting goldens, package consumers), `4e61583` (CPU-side
benchmark scenarios) and `6882f8e` (demo switch, native fixture; the native
suite was trimmed for CI time in `8e6a0d8`, `011848b` and `6a00503`).
Before: `bfd9951`.

## Status: implemented, opt-in; shipped default unchanged (device evidence)

The plan ships R7 opt-in with the default unchanged, and its acceptance asks
for S6 device numbers showing no frame-time regression with lighting on. No
device numbers exist, so:

- `PageLightingQuality.Auto` (the default of the new property) resolves
  through the internal constant `PageCurlRenderer.AutoLightingQuality`, which
  is `Vertex`. Every existing frame is drawn exactly as before (byte-identical
  for all 31 golden poses, grid and adaptive; existing goldens and assertions
  unchanged).
- `Shader` is reachable through the new public property and draws only on
  GPU frames. Its frame cost is measured here on Metal (Mac Catalyst, offscreen)
  only, not on phones.

Progress row: `blocked: device evidence (impl 5467166)`. Making shader
lighting the default later is a one-constant change (`AutoLightingQuality`)
plus approval to change three R7 checks that pin `Auto` to `Vertex` (see
[Device checks](#device-checks-needed-maintainer)); no pre-R7 check depends
on it.

## What changed

Public, additive API (package validation against 0.1.2 passes):

- `PageLightingQuality { Auto = 0, Vertex = 1, Shader = 2 }`.
- `PageTurnView.LightingQuality` (bindable, default `Auto`, undefined values
  rejected) and the read-only `PageTurnView.ActiveLightingQuality` (`Shader`
  when requested, drawing on the GPU and compiled; otherwise `Vertex`).
  `PageCurlView.Renderer` and `PageSpreadView.Overlay` expose it for the
  wrappers. It works with or without `UsePageCurl()`.

**Lighting model.** Vertex shading stays as it is; shader lighting adds three
effects on GPU frames:

1. *Specular highlight along the bend.* The front mesh is drawn a second time
   from the same `SKVertices` with its vertex colors through an SkSL color
   filter (`PageLightingEffects.HighlightSource`). The red channel of those
   colors is the interpolated per-vertex shade; the filter adds premultiplied
   white where the shade lies in 0.905 to 0.995 (smooth bump, peak 0.95,
   intensity 0.32), evaluated per pixel. That band is about a quarter turn
   into a cylinder curl, the steepest part of a spread's gentle bend and the
   bent generators of a pinned-corner cone. Flat paper (shade 1) is never
   brightened, and the flap's underside is drawn as before.
2. *Soft cast shadow on the page underneath.* The front and flap silhouettes
   are drawn into one layer whose paint merges two drop-shadow-only filters
   (wide and faint: sigma 3% of the shorter page side, black at alpha 72;
   narrow and darker: 0.8%, alpha 96). The layer is drawn before the sheet,
   so only the uncovered page underneath keeps the shadow. Single pages clip
   it to the page; a spread sheet may shadow the facing page.
3. *Edge shadow.* The flap's silhouette with the narrow filter, drawn after
   the front page and before the flap: a shadow along the flap's edges on the
   page it lies on.

**Why a color filter and vertex colors.** Skia passes a mesh's texture
coordinates to a runtime shader but its interpolated vertex colors only to the
paint's color pipeline. Pose-dependent uniforms would need a new shader object
(and managed wrappers) every frame; the vertex colors already carry the shade,
so the SkSL effect, its filter, the shadow filters and four paints are created
once per renderer and nothing is created per frame. The shadow filters are
rebuilt only when the shorter page side changes. A lit frame creates the same
two `SKVertices` as a vertex-lit frame (allocation check below).

**Fallbacks.** A frame is lit only with a GPU context (`Render` with a
non-null context), a request that resolves to `Shader` and a compiled effect.
Raster canvases, the software backend (whose renderer is never asked for
lighting) and a renderer whose SkSL fails to compile shade per vertex; a
compile failure is recorded once (`LightingFailure`) and not retried. The
lighting objects are disposed in `ReleaseResources` and recreated by the next
lit frame. Caller images are untouched.

**Refactor.** `DrawMesh` was split into `CreateMesh` (the unchanged vertex
conversion and `SKVertices` copy) and the draw, so the lit path can draw each
vertex object more than once. Draw calls, arrays and blend modes of the
vertex path are the same; all 31 golden references and every pass over them
(grid, adaptive, spread, cone, adaptive mode, software) still pass.

**Demo.** With the performance overlay on, Options shows "Lighting effects"
(on all platforms): on sets `LightingQuality = Shader` on all four scene
renderers, off or hiding the overlay restores `Auto`. The overlay gains a
line: "Lighting: shader (GPU)", "Lighting: per vertex, auto" or "Lighting:
per vertex, shader unavailable" (CPU backend or compile failure). Other lines
are unchanged. `PAGECURL_DEMO_LIGHTING=Shader` starts with the overlay and
lighting on (on a simulator pass it with the `SIMCTL_CHILD_` prefix).

## Lighting goldens and their reference

`tests/PageCurl.Maui.Tests/GoldenLighting/` holds 62 new references: the 29
turning poses of the unlit golden set plus two early spread turns (whose front
page still shows its bend), each drawn with the grid (`<case>.png`) and with
adaptive meshes (`<case>.adaptive.png`). The highlight reads the interpolated
shade, so the two tessellations place it differently (up to 53 levels on dark
ink pixels inside the band; 21 of 31 adaptive frames exceeded the unlit
tolerance against the grid reference), hence separate references. They are
rendered by the lit path on a CPU raster canvas through the internal seam
`ShaderLightingOnRaster`, compared with the unchanged tolerance (2 per
channel, 1 px neighbourhood, 0.2% of pixels, 2 px silhouette band), and
regenerated only by `bash tools/regenerate-lighting-goldens.sh`, which never
writes to `Golden/`. Regeneration into two directories produced identical
files. The existing references were not regenerated.

Why this CPU reference is trustworthy:

- The region checks (below) prove, for every lit pose and both
  tessellations, that the lit frame differs from the vertex-lit frame only by
  a highlight on the front page and shadows outside the flap.
- The native fixture draws edge, spread and corner turns on an offscreen
  Metal context through the normal GPU path and compares them with this CPU
  path: the lit Metal frames differ from the CPU reference in 0, 8, 8 and 13
  of 76,800 pixels by more than 8 levels, against 0, 8, 5 and 11 for the
  vertex-lit frames (differences on silhouette edges). The lighting itself
  agrees.

## Frame timings: shader against vertex shading

Offscreen Metal on this Mac (`PAGECURL_PERF_R7=1`), 1170 by 1560 page, median
of 12 synchronous frames (render, submit and wait), lit and vertex-lit
renderers interleaved with alternating order:

| Mesh, turn | Vertex-lit ms | Lit ms | Added ms |
| --- | ---: | ---: | ---: |
| grid 64×64, edge | 5.37 (5.67) | 6.80 (6.99) | +1.43 (+1.32) |
| grid 64×64, pinned corner | 5.13 (5.47) | 6.35 (6.47) | +1.22 (+1.00) |
| adaptive, edge | 0.81 (0.84) | 1.80 (1.74) | +0.99 (+0.90) |
| adaptive, pinned corner | 0.62 (0.65) | 1.26 (1.33) | +0.64 (+0.68) |

Two fixture runs on 2026-12-06 (second run in parentheses). A third run
with the final suite gave 5.01/6.29, 4.85/5.73, 0.70/1.54 and 0.58/1.16 ms
(+0.6 to +1.3 ms).
The grid rows include the grid's CPU-side mesh work (about 1 ms, the S5
`cpu frame grid` scenarios); the grid is the shipped default mesh.

CPU-side work on the UI thread (`cpu frame` scenarios, draws discarded, median
of four after runs):

| Scenario | Vertex-lit µs | Lit µs | Allocated B/op (both) |
| --- | ---: | ---: | ---: |
| grid edge | 1,118.09 | 1,121.71 | 160 |
| grid spread | 1,236.76 | 1,237.73 | 160 |
| grid cone | 994.56 | 995.42 | 80 |
| adaptive edge | 64.94 | 66.23 | 160 |
| adaptive spread | 72.66 | 73.39 | 160 |
| adaptive cone | 32.61 | 33.45 | 80 |

Shader lighting adds no CPU-side cost beyond noise and no allocation; its cost
is GPU work, about 1 ms per frame here, mostly the two shadow layers. Whether
that costs frames on phones is the open device question.

## Before/after on S5 (CPU raster harness)

The harness runs `PageCurlRenderer`, the software renderer and the
controller on the neutral target with default options, so every existing
scenario takes the vertex path; R7 changes it only by the `DrawMesh` split and
one lighting check per active frame. Built DLLs of `bfd9951` (before, a
separate worktree) and of `6882f8e` (after; library as in `5467166`) ran
directly, four full pairs in ABBA order (after, before, before, after, after,
before, before, after) on 2026-12-06, load average 3.7 to 6.6. The six new
`cpu frame lit` scenarios have no before value and are listed above.

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| build edge 64x64 | 864.90 | 867.85 | +0.8% | +0.1..+1.5% |
| build spread 64x64 | 956.06 | 956.20 | +0.4% | −0.3..+1.1% |
| build cone 64x64 | 781.41 | 782.65 | +0.2% | −0.4..+0.6% |
| build edge 24x32 | 124.69 | 124.56 | +0.3% | −4.6..+1.8% |
| build spread 24x32 | 139.69 | 138.49 | −1.3% | −2.3..−0.4% |
| build cone 24x32 | 100.56 | 101.23 | +0.3% | −1.9..+1.8% |
| render edge 64x64 | 12,634.78 | 12,751.23 | +0.9% | −0.7..+2.7% |
| render spread 64x64 | 13,250.92 | 13,246.10 | +0.4% | −0.8..+0.9% |
| render cone 64x64 | 8,545.17 | 8,550.08 | +0.4% | −0.5..+0.5% |
| render edge 24x32 | 8,292.65 | 8,373.12 | −0.1% | −1.3..+2.9% |
| render idle | 1,501.51 | 1,513.48 | −0.9% | −3.4..+5.7% |
| skvertices copy 64x64 | 42.52 | 43.42 | +2.2% | −0.5..+5.6% |
| skvertices copy 24x32 | 8.65 | 8.68 | +0.1% | −1.8..+2.1% |
| controller drag sample | 0.03 | 0.03 | +0.0% | +0.0..+0.0% |
| controller settle turn | 0.64 | 0.65 | +0.8% | −1.5..+1.6% |
| build adaptive edge | 47.91 | 47.97 | +0.1% | −0.1..+0.6% |
| build adaptive edge straight | 42.46 | 42.45 | +0.3% | −0.4..+0.4% |
| render adaptive edge | 12,220.39 | 12,237.02 | +0.2% | −0.7..+1.2% |
| build adaptive spread | 55.96 | 56.16 | +0.3% | +0.1..+1.0% |
| build adaptive spread early | 47.24 | 47.37 | +0.1% | −0.4..+0.5% |
| render adaptive spread | 13,348.30 | 13,495.28 | +1.1% | +0.3..+2.8% |
| build adaptive cone | 17.15 | 17.20 | +0.3% | −0.8..+1.2% |
| build adaptive cone min sine | 17.98 | 18.11 | +0.5% | −0.2..+1.1% |
| build cone min sine 64x64 | 794.13 | 793.14 | +0.1% | −0.4..+0.5% |
| render adaptive cone | 9,563.35 | 9,604.30 | +0.4% | −1.9..+1.4% |
| render adaptive mode edge | 11,744.87 | 11,859.39 | +1.0% | +0.4..+2.2% |
| render adaptive mode spread | 12,827.89 | 13,027.58 | +1.2% | +0.9..+3.1% |
| render adaptive mode cone | 9,252.49 | 9,363.37 | +0.6% | +0.3..+2.7% |
| cpu frame grid edge | 1,125.59 | 1,118.09 | −0.8% | −1.6..+0.8% |
| cpu frame grid spread | 1,239.94 | 1,236.76 | +0.1% | −0.4..+0.5% |
| cpu frame grid cone | 1,011.82 | 994.56 | −1.7% | −2.8..+0.4% |
| cpu frame adaptive edge | 65.28 | 64.94 | +0.0% | −2.2..+0.7% |
| cpu frame adaptive spread | 72.93 | 72.66 | −0.4% | −1.2..+0.0% |
| cpu frame adaptive cone | 33.90 | 32.61 | −3.8% | −8.7..+0.6% |
| software frame idle | 1,524.47 | 1,496.97 | −2.0% | −5.5..+5.8% |
| software frame edge | 9,176.81 | 9,220.30 | +0.4% | −0.1..+1.9% |
| software frame spread | 12,109.90 | 12,080.51 | −0.1% | −0.5..+0.9% |
| software frame cone | 8,886.71 | 8,903.53 | +0.4% | −2.3..+2.4% |
| software frame cone grid | 9,079.17 | 9,065.42 | −0.1% | −0.4..+0.5% |
| software frame cone min sine | 5,089.93 | 5,083.07 | −0.0% | −0.4..+0.5% |
| software frame cone min sine grid | 7,441.99 | 7,453.72 | +0.1% | +0.0..+0.3% |
| software full edge | 11,763.98 | 11,915.02 | +0.8% | +0.2..+2.6% |
| software full spread | 12,899.91 | 13,061.93 | +1.3% | −0.6..+2.9% |
| software full cone | 9,262.89 | 9,391.25 | +1.7% | −0.3..+2.8% |
| software full cone grid | 8,538.36 | 8,566.23 | +0.3% | +0.1..+0.5% |
| software full cone min sine | 1,391.53 | 1,410.40 | +1.4% | −1.3..+2.6% |
| software full cone min sine grid | 3,789.36 | 3,782.12 | −0.6% | −2.5..+0.6% |
| software frame edge linear upscale | 14,904.54 | 14,898.45 | −0.0% | −0.2..+0.6% |

`--compare` passed pairs 1 and 2 and flagged pair 3 (`render idle` +5.7%,
`software frame idle` +5.8%) and pair 4 (`skvertices copy 64x64` +5.6%).
Idle frames return before any R7 code beyond one branch, and the vertex copy
scenario calls Skia directly; `render idle` flipped the same way in R6. Eight
more ABBA pairs ran each with `--filter idle` and `--filter "skvertices copy"`:

| Scenario | Before median µs | After median µs | Median of paired changes | Range |
| --- | ---: | ---: | ---: | ---: |
| render idle | 1,558.11 | 1,521.97 | −2.4% | −3.7..+0.6% |
| software frame idle | 1,517.62 | 1,534.32 | +0.6% | −3.1..+4.1% |
| skvertices copy 64x64 | 41.86 | 42.14 | +0.3% | −2.4..+1.8% |
| skvertices copy 24x32 | 8.54 | 8.52 | −0.1% | −0.8..+2.2% |

No scenario regresses by more than 5% on the median of paired changes (worst
`skvertices copy 64x64`, +2.2% over the full pairs and +0.3% over the
filtered pairs). Allocated bytes per operation are identical in every
scenario and every run.

## Tests

- Neutral MAUI runner: new group `LightingTests` (10 checks), described in
  [testing](../../testing.md#deterministic-regression-coverage): the shipped
  default pin (`Auto` resolves to `Vertex`, nothing compiled, for all entry
  points and the software renderer); property validation through
  `PageTurnView`, `PageCurlView.Renderer` and `PageSpreadView.Overlay`;
  byte-identical frames for `Auto`, `Vertex` and `Shader` on raster against a
  default renderer for all 31 poses, grid and adaptive; GPU-only gating
  (raster, texture-context and software frames never light); compile
  failure (recorded, `Vertex` reported, exact vertex frame, remembered after
  release, recoverable through the seam); region checks for 33 poses, grid
  and adaptive (flap unchanged; only the front page brightens; only pixels
  outside the flap darken; nothing changes outside a single page; every turn
  kind has a highlight and an under-page shadow, edge turns a front-page edge
  shadow; totals over both tessellations: edge 118,291 brighter, 23,774
  under-page and 5,965 front-page shadow pixels; spread 250 / 9,958 / 0; cone
  27,105 / 5,424 / 0); shadow filters reused across frames and rebuilt for a
  new page size; lit frames allocate at most two vertex wrappers (grid and
  adaptive, edge, spread, corner); release disposes the lighting objects and
  keeps caller images; the 62 lighting goldens.
- Mutations (each fails the runner): no clip of the sheet shadow for single
  pages (pixel outside the page darkened). Drawing the highlight also over
  the flap changes nothing (its shades never reach the band), so it is not a
  useful mutation.
- Native fixture: new suite `LightingNativeTests`. Default run (2 PASS
  lines, 61 ms here): a `PageTurnView` on SkiaSharp's GPU view (Metal on Mac
  Catalyst) leaves its active GPU frames unlit with `Auto` and lights them
  after `LightingQuality = Shader` on the same view; the demo switch. With
  `PAGECURL_PERF_R7=1` (3 PASS lines plus `R7_TIMING`, 610 ms here): the
  offscreen Metal comparison of four turns with the CPU reference (figures
  above) and the timings. The comparison ran in CI at first (`6882f8e`: four
  turns, 1,325 ms suite time on the hosted runner; `011848b`: two turns,
  916 ms, of which 735 ms in the comparison, mostly Metal context and
  pipeline creation; native step 108 s of its 120 s), so `6a00503` moved it
  behind the evidence switch. Hosted run of `6a00503`: suite 337 ms (the
  view check now pays the pipeline creation, 323 ms), native step 87 s.
- Existing tests, goldens and assertions are unchanged. `GoldenImageTests`
  only exposes its helpers as `internal` for the new group.

## Commands

- `dotnet run --project tests/PageCurl.Core.Tests/PageCurl.Core.Tests.csproj -c Release`
  — 17 groups pass (Core unchanged).
- `dotnet run --project tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0`
  — 13 groups pass (12 before plus `LightingTests`); existing goldens unchanged.
- `bash tools/regenerate-lighting-goldens.sh <scratch dir>` twice — 62
  references each, byte-identical; committed copies from the first run.
- `dotnet build src/PageCurl.Maui/PageCurl.Maui.csproj -c Release` for
  `net10.0`, `net10.0-android`, `net10.0-ios`, `net10.0-maccatalyst` —
  0 warnings, 0 errors.
- `bash tools/test-package-consumer.sh` — pass (packs and validates against
  0.1.2; the consumers compile `LightingQuality` and `ActiveLightingQuality`;
  the Windows consumer is compiled only on Windows CI).
- Demo builds: `net10.0-maccatalyst` Debug, `net10.0-ios` Release
  (`iossimulator-arm64`), `net10.0-android` Release — 0 warnings.
- Native Apple fixture (Release, `tools/run-native-fixture.py`): 148 PASS
  lines (146 before, per the R6 record, plus 2); with `PAGECURL_PERF_R7=1`
  149 plus `R7_TIMING`. Every run exited 1 only on the known local
  `ReaderExampleTests` "Accessibility traversal failed" host failure, which
  runs last. A run with the comparison at 150 by 200 pixels failed its own
  bound (vertex-lit Metal and CPU frames already differed in 200 pixels at
  that scale), so the comparison stays at 240 by 320.
- `tests/PageCurl.Benchmarks` built DLLs with `--markdown` and `--compare`, as above.
- `python3 -m unittest discover -s tools/tests -p 'test_*.py'` — 65 tests OK.
- `bash tools/check-workflow-projects.sh` — OK.
- Hosted CI: `5467166`, `4e61583`, `6882f8e`, `8e6a0d8`, `b762960` and
  `011848b` passed (Verify: core, mobile with the native fixture, windows).
  `6a00503` failed once on the known R1 timing flake ("Pre-upload did not
  reduce the first turn frame: 16.78 vs 13.23 ms") and passed on a rerun of
  the failed job.

## Device checks needed (maintainer)

No device numbers exist. Use the Release demo, Options → Performance overlay →
"Lighting effects" (the overlay's last line says which lighting draws).

1. **Frame time with lighting on.** On a recent iPhone, an older iPhone (A13
   or earlier), a mid-range Android phone and a Mac, run "Turn 20 pages" in
   Single and in Spread with Lighting effects off and on, three times each,
   alternating (off, on, on, off, off, on). Record run time, frames, paint
   average and worst, and maximum allocation per frame in the
   [performance baseline](../perf-baseline-2026-11/README.md). Acceptance (plan):
   no frame-time regression with lighting on, read as on's median paint
   average and worst within 5% of off's and at least as many frames per run.
   Paint time is CPU time; also note dropped frames (Instruments' Core
   Animation FPS on iOS, `adb shell dumpsys gfxinfo` on Android), because the
   shadows cost GPU time the paint timer does not see.
2. **Look.** With lighting on, drag slowly from each edge and a corner in the
   Single and Backside scenes, light and dark appearance: the highlight sits
   on the rising part of the curl and moves with it, shadows fall on the
   revealed page and along the flap, nothing flickers or bands, and the flap's
   underside looks as with lighting off. In Spread, the sheet's shadow falls
   on the facing page.
3. **GPU APIs.** Repeat check 1 briefly on iOS with Metal drawing on and off
   (both GPU views draw the lighting), and on Android (OpenGL ES) and Windows
   (ANGLE), where it has never run.
4. **Fallback.** With CPU drawing on, the overlay must say "Lighting: per
   vertex, shader unavailable" while Lighting effects is on, and frames must
   look as with lighting off.

When check 1 passes on every device, the maintainer can set
`AutoLightingQuality = PageLightingQuality.Shader` and approve changing the
R7 checks that pin `Auto` to `Vertex`. Confirmed by flipping the constant
locally (not committed) and running the neutral runner, disabling each
failing check to find the next: only
`LightingTests.Shipped_default_lighting_is_per_vertex` and the `Auto` step of
`Lighting_property_validates_and_reaches_every_entry_point` (line 83) fail;
all twelve pre-R7 groups and the other lighting checks pass, because raster
frames never light. Natively, the `Auto` half of the `PageTurnView` check in
`LightingNativeTests` would fail by construction (not run flipped). The
`Auto` description in `PageLightingQuality` ("Currently `Vertex`"), the
`LightingQuality` XML docs and the "`Auto` resolves to `Vertex`" sentences in
[interaction and rendering](../../interaction-and-rendering.md) and
[platform notes](../../platform-notes.md) need updating with it.

## Not run

Devices; Android and Windows runtime (both build); iOS simulator smoke (the
simulator's GL view emulation says nothing about device GPU cost, and the
gesture stage needs the missing `SimulatorKit`); real touches with lighting
on; the real-input replay of the `pagecurl-showcase-checks` skill (its
`cua` tool is not available in this session; the new switch's label and
accessible description are new copy that the replay has not inspected);
`tools/test-quick-start.sh` (no documented example changed).
