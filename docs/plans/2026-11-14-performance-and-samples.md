# Performance, hardware acceleration and samples — handoff plan

Created: 2026-11-14. Scope: `PageCurl.Core`, `PageCurl.Maui`, `PageCurl.Demo`,
tests, docs. Target release: `0.2.0` (additive API only).

`PageCurl.Maui` 0.1.2 is published on nuget.org. Every item below must keep
existing consumers compiling, behaving the same by default, and running at least
as fast as today. Read [Ground rules](#ground-rules) before starting any item.

## How to use this document

- Work items strictly in table order unless an item says it is independent.
  An item may start only when every item in its **Depends on** column is `done`.
- One item = one implementation commit (or a few, if the item says so), followed
  by a separate commit `Record <ID> as done` that updates this table.
- Status values: `todo`, `in progress`, `done <short-hash>`,
  `blocked: <reason>`, `done <hash> (not device-verified)`,
  `done: maintainer kept default <date>` (a Gate the maintainer closed without
  changing the shipped default), `ready: <state>` (X1 only).
- Items marked **Gate** need evidence from a physical device or a human. The
  coding agent implements everything up to the gate, records the state as
  `blocked: device evidence`, and moves to the next unblocked item.
- Stop at the end of each phase and report to the maintainer.

## Progress

| # | Phase | Item | Depends on | Status |
| --- | --- | --- | --- | --- |
| S1 | 0 Safety net | API compatibility baseline against published 0.1.2 | – | done 8b06fa1 |
| S2 | 0 Safety net | Extract an internal, canvas-only `PageCurlRenderer` (pure move) | S1 | done 5db57ac |
| S3 | 0 Safety net | Golden-image tests for the renderer (CPU raster, fixed poses) | S2 | done 6b7f1e2 |
| S4 | 0 Safety net | Geometry reference mapping and property tests | S1 | done 698d22e |
| S5 | 0 Safety net | Committed benchmark harness and recorded baseline | S2 | done 74f9d85 |
| S6 | 0 Safety net | Demo performance overlay (device baseline capture) | S5 | done f51bc61 (not device-verified); device evidence: see devices-2026-12 |
| G1 | 1 Geometry | Strip tessellation for edge (cylinder) turns | S3, S4, S5 | done 1d23107 |
| G2 | 1 Geometry | Strip tessellation for spread (across-hinge) turns | G1 | done 03e4a8b |
| G3 | 1 Geometry | Wedge tessellation for pinned-corner (cone) turns | G1 | done 7a06e75 |
| G4 | 1 Geometry | Renderer uses adaptive meshes by default | G2, G3, S6 | done: maintainer kept default 2026-12-08 (device evidence devices-2026-12) — impl 79ba9a1, **Gate** |
| R1 | 2 Renderer | Pre-upload textures and mipmaps while idle | S3, S5 | done 3958403 (not device-verified) |
| R2 | 2 Renderer | Display-synchronized frame clock | S2 | done: maintainer kept default 2026-12-08 (device evidence devices-2026-12) — impl 094d5a0, **Gate** for 120 Hz; public opt-in PreferHighRefreshRate added cd56e50 |
| R3 | 2 Renderer | Single-pass, resolution-capped Apple snapshots | S5 | done 24c89e6 (not device-verified) |
| R4 | 2 Renderer | Render-backend abstraction with CPU fallback | S2, S3, G4 | done 242f758 (not device-verified); device evidence: see devices-2026-12 |
| R5 | 2 Renderer | Metal backend on iOS and Mac Catalyst (opt-in) | R4 | done 8bc2a7a (not device-verified); device evidence: see devices-2026-12 |
| R6 | 2 Renderer | Make Metal the Apple default | R5, S6 | done: maintainer kept default 2026-12-08 (device evidence devices-2026-12) — impl e76c3ca, **Gate** |
| R7 | 2 Renderer | GPU lighting shader with vertex-shade fallback | G4, R4 | done: maintainer kept default 2026-12-08 (device evidence devices-2026-12) — impl 5467166 |
| D1 | 3 Samples | Trim scenes: drop Content→Image, fold Backside into Single, lazy surfaces | S6 | done 3b2d0b6; device evidence: see devices-2026-12 |
| D2 | 3 Samples | Make the Video sample honest | D1 (R3 optional) | done 64f6afe (not device-verified) |
| D3 | 3 Samples | Performance scene with backend and mesh toggles | S6, G4, R4 | done 33d7cc3 |
| D4 | 3 Samples | Peel-to-reveal (pinned corner) | D1 | done 7e62b9a (not device-verified) |
| D5 | 3 Samples | Calendar flip (top anchor) | D1 | done 7062248 (not device-verified) |
| D6 | 3 Samples | Magazine spread with full-bleed images | D1 | done 871810a (not device-verified) |
| D7 | 3 Samples | Book reader with real paginated text | D1, D6 | done 8ed3065 (not device-verified) |
| D8 | 3 Samples | Replace the 2× "larger image" page with a real high-detail page | D1 | done 9a07bf1 (not device-verified) |
| X1 | 4 Release | Docs, release notes and device validation record for 0.2.0 | all above | ready: release prep 8114c4b — **Gate** resolved 2026-12-08; remaining maintainer-only checks: lighting look, VoiceOver/TalkBack speech, haptics; publishing by maintainer |

## Ground rules

### Compatibility

- No public type, member, signature, default value or base class may be removed
  or changed. Additions only. S1 enforces this mechanically.
- New behavior that changes output (adaptive mesh, Metal, lighting) ships first
  as opt-in or behind an internal switch, and becomes the default only in its
  **Gate** item, after golden, benchmark and device evidence.
- `PageCurlGeometry.Build` and `PageMeshBuffer` are public. Their output contract
  (grid-based vertices, `FrontVertexCount`/`BackVertexCount`, `MeshColumns`,
  `MeshRows`) stays exactly as it is. New tessellation uses new entry points.
- Caller-supplied `SKImage` values stay caller-owned. Internal GPU copies are
  owned and disposed by the library.
- Core stays free of MAUI, SkiaSharp, dispatcher and device dependencies.

### Correctness

- Every behavior change gets deterministic regression coverage (AGENTS.md).
- Existing tests must pass unchanged. Do not edit an existing assertion to make
  a new implementation pass; if one must change, stop and ask.
- Gesture and accessibility commands keep one completion path.

### Performance

- No scenario in the S5 benchmark may regress by more than 5% (median of
  repeated runs). Allocation tests stay at zero managed bytes per frame.
- Each perf item states its expected gain and records the measured before/after
  in its commit message and in `docs/validation/<item>-<date>/README.md`.
- Validation records hold only evidence from completed runs.

### Validation

Use the `pagecurl-maui-validation` skill to choose commands. Minimum per item:
Core tests for Core changes; neutral MAUI build and MAUI tests for adapter
changes; explicit Android, iOS and Mac Catalyst builds for platform code; the
native Apple fixture for rendering, snapshot or timing changes;
`tools/test-package-consumer.sh` for any public API or packaging change.
Report anything not run as not run.

## Measured starting point

Microbenchmark on an Apple Silicon Mac, Release, page 1170×1560 px, default
64×64 mesh. Phones are expected to be several times slower; S6 replaces this
with device numbers.

| Scenario | `Build` per frame | Vertices drawn (capacity) | CPU raster draw per layer |
| --- | --- | --- | --- |
| Edge cylinder | 0.83 ms | 25.3k (52k) | 9.1 ms |
| Spread | 0.94 ms | 25.3k (52k) | 4.6 ms |
| Corner cone | 0.72 ms | 24.6k (52k) | 6.2 ms |
| Edge, 24×32 mesh | 0.14 ms | 5.0k (10.6k) | 5.9 ms |

Known costs beyond `Build`: `DrawMesh` converts every vertex on the UI thread;
`SKVertices.CreateCopy` copies full-capacity arrays twice per frame; the per-frame
heap sort orders ~8.7k triangles; the settle loop runs on a 16 ms dispatcher
timer, not the display refresh; on iOS and Mac Catalyst `SKGLView` is backed by
`GLKView` (OpenGL ES, deprecated by Apple); there is no fallback when a GPU
context cannot be created.

---

## Phase 0 — Safety net

Nothing in this phase changes shipped behavior. It makes later phases provable.

### S1 — API compatibility baseline

- **Why:** the package is public; breaking changes must fail the build.
- **Do:** set `PackageValidationBaselineVersion` to `0.1.2` for `PageCurl.Core`
  and `PageCurl.Maui` (package validation is already enabled). Make sure the
  baseline is restored from nuget.org in CI. Keep
  `ApiCompatEnableRuleCannotChangeParameterName`.
- **Accept:** `dotnet pack` for both projects passes; a deliberate local
  breaking change (for example removing a public member) fails `pack`. Revert
  that probe and do not commit it.
- **Docs:** `docs/testing.md` (distribution section).

### S2 — Extract `PageCurlRenderer`

- **Why:** paint logic in `PageTurnView.OnPaintSurface`/`DrawMesh` is tied to
  `SKGLView`. Golden tests (S3), benchmarks (S5) and alternative backends (R4,
  R5) need it to take only an `SKCanvas`, an optional `GRRecordingContext`, the
  images, the options and the pose.
- **Do:** move paint code into an `internal sealed class PageCurlRenderer` in
  `PageCurl.Maui`. It owns the paints, shaders, point/UV/color arrays and the
  previous-count bookkeeping. `PageTurnView` keeps all bindable properties,
  touch, lifecycle and the animation loop, and calls the renderer from its paint
  handler. This is a pure move: no change in draw order, blend mode, sampling,
  colors or disposal.
- **Accept:** all existing tests pass unchanged, including the native Apple
  fixture; `PerformanceSnapshot` still reports the same allocation behavior.

### S3 — Golden-image tests

- **Why:** geometry and shading changes must be visually checked automatically.
- **Do:** add a neutral (`net10.0`) test suite that renders `PageCurlRenderer`
  onto a CPU raster `SKSurface` for a fixed set of poses: each edge anchor at
  progress 0.1, 0.35, 0.6 and 0.9; diagonal pulls; the four pinned corners; spread
  forward and backward; each `BacksideMode`; `AspectFit` letterboxing. Use
  deterministic generated test images (checkerboard plus text-like stripes) so
  texture swimming is visible. Commit the reference PNGs under `tests/` and add
  a regeneration command that is never run automatically.
- **Compare:** per-pixel tolerance plus a cap on differing pixels, excluding a
  1–2 px band along silhouettes where antialiasing may legitimately differ.
  Write the diff image to the output directory on failure.
- **Accept:** suite passes against current output; regeneration is
  reproducible on the same machine; documented in `docs/testing.md`.

### S4 — Geometry reference mapping

- **Why:** new tessellations must place material points exactly where the
  current model does.
- **Do:** add an internal Core function that maps one material point (page
  coordinate) to world position, depth, shade and facing for a pose, extracted
  from the code `Build` already uses per vertex (cylinder, spread rotation,
  cone). `Build` must use it, so the reference and production cannot drift.
  Add property tests across many generated poses: mapped grid vertices equal
  `Build` output; hinge points stay stationary; material distances along the
  curl are preserved within tolerance.
- **Accept:** Core tests pass; zero-allocation tests still pass; S5 shows no
  regression for `Build`.

### S5 — Benchmark harness

- **Why:** "no performance regression" must be measurable and repeatable.
- **Do:** add `tests/PageCurl.Benchmarks` (console, Release, Stopwatch-based or
  BenchmarkDotNet if it adds no runtime package dependency to the library).
  Scenarios: `Build` for edge, spread and cone at 64×64 and 24×32; renderer frame
  on a CPU raster surface; `SKVertices` creation; controller drag and settle.
  Report median and p95 over repeated runs, and allocated bytes. Commit the
  current numbers to `docs/validation/perf-baseline-2026-11/README.md` with the
  machine description.
- **Accept:** two consecutive runs agree within 5%; not wired into CI as a
  pass/fail gate (shared runners are noisy), but runnable with one command
  documented in `docs/testing.md`.

### S6 — Demo performance overlay — Gate (baseline numbers)

- **Why:** every later Gate needs before/after numbers from real devices.
- **Do:** a demo toggle that shows, for the visible renderer: frames painted,
  last/average paint ms, max allocated bytes per frame, active backend (GL for
  now), mesh mode and vertex count. Read `PerformanceSnapshot`; add only
  internal hooks if needed. Add a scripted "turn 20 pages" action that runs
  programmatic turns back to back and reports average and worst frame ms.
- **Accept:** demo builds for Android, iOS and Mac Catalyst. Agent marks the
  item `done <hash> (not device-verified)`. The maintainer records device
  numbers (one recent iPhone, one mid-range Android, a Mac) in the S5 baseline
  document; until then G4, R6 and X1 stay gated.

---

## Phase 1 — Geometry

### G1 — Strip tessellation for edge turns

- **Why:** the cylinder mapping depends only on a point's projection onto the
  pull direction. Cutting the page into strips parallel to the curl axis gives
  an exact mesh with about 150 triangles instead of 25k vertices, needs no seam
  clipping and no sort (strip order is depth order).
- **Do:**
  - New public, additive API, for example `PageCurlOptions.Tessellation`
    (`Grid` default, `Adaptive`) plus a new buffer type or a new
    `PageCurlGeometry.BuildAdaptive(...)`. Do not change `Build` or
    `PageMeshBuffer` semantics. Pick a design, document it in the commit, and
    keep it consistent for G2 and G3.
  - Cut lines: page start, `curlStart`, N evenly spaced angles over the bend
    (N from radius and pixel density, bounded, default about 32), the front/back
    tangent angle exactly, the end of the half turn, page end. Clip each slab
    against the page rectangle (convex polygon, at most 6 vertices) and fan
    triangulate it.
  - Positions, UVs, shade, depth and facing come from the S4 reference mapping.
  - Fixed-capacity buffers allocated once; zero managed allocations per frame.
- **Accept:**
  - Property tests: every adaptive vertex equals the reference mapping;
    adaptive and grid meshes cover the same projected area within tolerance;
    front/back split occurs exactly at the tangent; depth ordering is correct.
  - S3 goldens rendered with `Adaptive` match the `Grid` references within the
    S3 tolerance (adaptive is the more exact one, so any larger difference must
    be explained and approved by the maintainer).
  - S5: edge `Build` at least 10× faster than `Grid` 64×64; vertices submitted at
    least 10× fewer.
  - Not used by the renderer yet.

### G2 — Strip tessellation for spreads

- **Do:** extend G1 to `TurnAcrossHinge`. The rigid hinge rotation is applied
  per vertex after the cylinder mapping, exactly as today; strip order remains
  depth order, but verify it after rotation and fall back to sorting the few
  strips if a pose reverses it.
- **Accept:** as G1, for spread poses forward and backward, including endpoints
  and the 50% threshold; spread goldens match.
- **Status note (2026-12-05):** spread strips are reached through the internal
  `BuildAdaptiveCore(..., allowTurnAcrossHinge: true)`. The public
  `BuildAdaptive` still rejects spreads because a G1 assertion expects that;
  changing it needs the maintainer. See `docs/validation/g2-2026-12/README.md`.
  Follow-up (2026-12-05, maintainer-approved): the public `BuildAdaptive` now
  builds spreads; the rejection placeholders were replaced by
  public-equals-internal checks.

### G3 — Wedge tessellation for pinned corners

- **Do:** the cone mapping depends on the angle around the apex. Tessellate the
  page into wedges from the apex (angular steps bounded like G1, plus radial
  subdivision only where shading needs it), clip each wedge to the page and
  classify front/back per wedge by surface orientation, as the grid path does.
- **Accept:** as G1, for all four corners and a range of pointer positions,
  including the minimum cone sine.
- **Status note (2026-12-05):** cone wedges are reached through the internal
  `BuildAdaptiveCore(..., allowPinnedCorners: true)`. The public
  `BuildAdaptive` still rejects cones; the maintainer approved replacing that
  G1 assertion in a separate follow-up after G3. See
  `docs/validation/g3-2026-12/README.md`.
  Follow-up (2026-12-05, maintainer-approved): the public `BuildAdaptive` now
  builds cones; the rejection placeholders were replaced by
  public-equals-internal checks.

### G4 — Adaptive meshes by default — Gate

- **Do:** `PageCurlRenderer` builds adaptive meshes and sizes its Skia arrays to
  the adaptive capacity. Keep `Grid` reachable through `PageCurlOptions` for
  consumers who need it and for comparison. Update S6 overlay to show the mode.
- **Accept:** all suites, all goldens, native Apple fixture; S5 renderer frame at
  least 5× faster on CPU-side work; device numbers from S6 show no regression on
  any device and an improvement on the mid-range Android device. Until the
  maintainer supplies device numbers, implement behind an internal switch,
  keep `Grid` as the shipped default, and mark `blocked: device evidence`.
- **Docs:** `docs/interaction-and-rendering.md` (paper model, mesh),
  `docs/architecture.md`.
- **Status note (2026-12-05):** implemented in `79ba9a1` (renderer,
  `PageCurlOptions.Tessellation` with `Auto`/`Grid`/`Adaptive`,
  `PageTurnView.ActiveTessellation`, tests, benchmarks) and `8e39dbc` (S6
  overlay shows the mesh). No device numbers exist, so `Auto` still resolves
  to `Grid` through the internal `PageCurlRenderer.AutoTessellation`; the
  shipped default is unchanged. CPU-side frame work is 17× (edge, spread)
  and 30× (cone) faster in adaptive mode; on CPU raster the cone frame is
  9% slower (scanline work of thin wedges). Switching the default also
  needs the maintainer to approve changing an existing renderer test that
  reads the grid buffer of a default renderer. Counts as done for
  dependencies. See `docs/validation/g4-2026-12/README.md`.
- **Decision (maintainer, 2026-12-08):** keep `Auto` = `Grid`. Device
  evidence: [devices-2026-12](../validation/devices-2026-12/README.md).
  Opt in with `PageCurlOptions.Tessellation = Adaptive`.

---

## Phase 2 — Renderer

### R1 — Pre-upload textures while idle

- **Why:** raster `SKImage` values drawn with mipmap sampling are uploaded and
  mipmapped on the first frame of a turn, which is a visible hitch for large
  pages and fresh snapshots.
- **Do:** when an image property changes and a `GRRecordingContext` is
  available, create an internal texture copy with mipmaps on the next idle
  paint (`ToTextureImage(context, mipmapped: true)`), keyed by the source
  image. Draw the copy; dispose it when the source changes or on handler
  teardown or context loss. Never dispose caller images. Skip on CPU backends.
- **Accept:** MAUI tests for ownership (caller image survives, internal copy is
  disposed on replace and teardown); native fixture passes; S6 shows reduced
  worst-frame time for the first turn frame on device (Gate for the claim only,
  not for merging).

### R2 — Display-synchronized frame clock — Gate (120 Hz)

- **Why:** a 16 ms dispatcher timer drifts against the display, causing
  judder, and caps 120 Hz screens near 60 fps.
- **Do:** internal `IFrameClock` with implementations on `CADisplayLink`
  (Apple, with `preferredFrameRateRange` up to 120), `Choreographer` (Android)
  and `CompositionTarget.Rendering` (Windows); the current dispatcher timer stays
  the neutral fallback. The controller already uses elapsed time, so physics do
  not change. The clock runs only while settling; idle views run no loop.
  Document the `CADisableMinimumFrameDurationOnPhone` Info.plist key for apps.
- **Accept:** existing animation-timing tests pass using the injectable
  timestamp provider; a test proves the clock stops when idle and on teardown;
  native fixture timing probes pass. 120 Hz behavior is device-verified by the
  maintainer.
- **Decision (maintainer, 2026-12-08):** keep
  `FrameClock.HighRefreshRateByDefault = false` (60 fps cap). Apps opt in
  per view with `PreferHighRefreshRate = true` plus the iOS Info.plist key
  `CADisableMinimumFrameDurationOnPhone`. Device evidence:
  [devices-2026-12](../validation/devices-2026-12/README.md).

### R3 — Single-pass Apple snapshots

- **Why:** the Apple snapshotter rasterizes, redraws into an sRGB context, then
  copies into Skia: three full-image passes.
- **Do:** allocate the Skia-owned pixel buffer first, wrap it in a
  `CGBitmapContext` (sRGB, premultiplied BGRA), draw the view hierarchy into it
  once, and create the `SKImage` over that memory with a release delegate (or a
  single copy if ownership demands it). Evaluate
  `afterScreenUpdates: false` for already-presented content. Add an optional
  internal resolution cap at the renderer's pixel size.
- **Accept:** native fixture's exact pixel/resolution comparison and color/alpha
  checks pass unchanged; S5-style timing of capture in the native fixture shows a
  reduction; no change to cancellation behavior.

### R4 — Render-backend abstraction with CPU fallback

- **Why:** when no GPU context can be created (emulators without GPU, VMs,
  remote desktop), the page is blank today.
- **Do:**
  - Additive API: `PageRenderBackend { Auto, Gpu, Software }` bindable property
    and a read-only `ActiveRenderBackend`.
  - Keep `PageTurnView : SKGLView` (public base type must not change). Implement
    the fallback with a library handler for `PageTurnView`, registered by a new
    optional builder extension (for example `UsePageCurl()`), that hosts either
    the GL view or an `SKCanvasView` and routes paint to `PageCurlRenderer`.
    Apps that do not call the extension keep exactly today's behavior.
  - Detect GPU failure (no context, or no successful paint within a bounded
    time after load) and switch once to Software, raising an event or updating
    `ActiveRenderBackend`.
  - Software path: adaptive mesh (G4), no mipmaps, and reduced-resolution
    rendering while a turn is in motion with a full-resolution idle frame.
- **Accept:** MAUI tests for backend selection and switching; goldens pass on
  the Software path; package-consumer test covers both "with" and "without"
  `UsePageCurl()`; demo can force Software for testing.
- **Status note (2026-12-05):** implemented in `242f758` (API, handler,
  software renderer, tests, goldens, benchmarks, package consumers) and
  `ecd5f9c` (demo switch and overlay, native fixture). Without
  `UsePageCurl()` nothing changes. Software cones keep wedges: at the
  half-resolution motion scale they were no slower than the grid. Motion
  frames upscale by pixel replication because a bilinear upscale cost more
  than it saved. The 3 s first-paint watchdog and software frame times are
  not device-verified. See `docs/validation/r4-2026-12/README.md`.

### R5 — Metal on Apple (opt-in)

- **Do:** within the R4 handler, an option to host `SKMetalView` from
  `SkiaSharp.Views` on iOS and Mac Catalyst. Settling draws via the R2 clock or
  MTKView's own loop; idle uses on-demand drawing only. Revisit whether the
  1.5 s iOS surface-recovery retry is still needed for Metal (keep it for GL).
- **Accept:** iOS and Mac Catalyst builds; native fixture passes with Metal
  forced; `tools/ios-smoke.sh` evidence; goldens unaffected (they run on CPU).
- **Status note (2026-12-06):** implemented in `8bc2a7a` (API, Metal
  surface, neutral tests, package consumers) and `ef482c2` (demo switch,
  native fixture). The option is `PageTurnView.GpuApi` (`Auto`, `OpenGL`,
  `Metal`), separate from `RenderBackend`, so `Auto`'s CPU fallback covers
  either GPU view and R6's opt-back is `GpuApi = OpenGL`. `Auto` resolves to
  `OpenGL` (internal `PageTurnViewHandler.AutoGpuApi`, R6's switch). On Mac
  Catalyst SkiaSharp's own view is already Metal, so "Metal vs GL" exists
  only on iOS. The 1.5 s retry stays for Metal pending device evidence. Not
  device-verified. See `docs/validation/r5-2026-12/README.md`.

### R6 — Metal as the Apple default — Gate

- **Do:** `Auto` selects Metal on Apple when `UsePageCurl()` is used.
- **Accept:** S6 device numbers for Metal vs GL on iPhone and Mac show no
  regression; native fixture and smoke pass; release note explains how to opt
  back to GL.
- **Status note (2026-12-06):** implemented in `e76c3ca` (switch, failover,
  neutral tests) and `d9bc671` (demo comparison made explicit, native
  fixture). No device numbers exist, so the internal switch
  `PageTurnViewHandler.DefaultAutoGpuApi` stays `OpenGL` and `Auto` resolves
  as before; shipped behavior and public API are unchanged. With the switch
  at `Metal`, `Auto` hosts the Metal surface on iOS and Mac Catalyst, and a
  Metal surface that `Auto` chose fails over to SkiaSharp's view before the
  CPU. The opt-back is `GpuApi = OpenGL` (release note drafted in the
  record). Flipping needs the maintainer to approve changing two R5 checks
  that pin `Auto` to GL (`MetalBackendTests` lines 50–51 and 77–113), and
  the demo overlay still labels `Auto` "GL": reporting the resolved API
  needs new API and changes `PerformanceOverlayTests`' `Backend: GL`
  expectation for runs through the PageCurl handler. Counts as done for
  dependencies. See `docs/validation/r6-2026-12/README.md`.
- **Decision (maintainer, 2026-12-08):** keep `Auto` = `OpenGL`
  (SkiaSharp's view). Opt in with `GpuApi = Metal` and `UsePageCurl()`.
  Device evidence: [devices-2026-12](../validation/devices-2026-12/README.md).

### R7 — GPU lighting shader

- **Do:** an SkSL runtime shader that adds a specular highlight along the bend,
  a soft cast shadow on the under page and an edge shadow, applied only on GPU
  backends. If `SKRuntimeEffect` compilation fails or the backend is Software,
  use today's per-vertex shading. Opt-in property first (for example
  `LightingQuality`), default unchanged.
- **Accept:** goldens unchanged for the default; a separate golden set for the
  shader on a GPU-capable test surface if available, otherwise native fixture
  screenshots; S6 shows no frame-time regression with lighting on.
- **Status note (2026-12-06):** implemented in `5467166` (API, SkSL
  highlight filter, sheet and edge shadows, fallbacks, neutral tests, 62
  lighting goldens, package consumers), `4e61583` (benchmarks) and
  `6882f8e` (demo "Lighting effects" switch, native fixture; tuned in
  `8e6a0d8`, `011848b` and `6a00503`).
  The option is `PageTurnView.LightingQuality` (`Auto`, `Vertex`, `Shader`)
  with read-only `ActiveLightingQuality`; `Auto` resolves to `Vertex`
  through the internal `PageCurlRenderer.AutoLightingQuality`, so shipped
  rendering is unchanged. The highlight is an SkSL color filter fed by the
  vertex colors (Skia gives runtime shaders only texture coordinates), so
  nothing is created per frame. The lighting goldens are CPU raster
  references, checked against Metal frames in the native fixture. On Metal
  (M1 Pro, 1170×1560) lighting adds 0.6–1.4 ms of GPU work per frame; no
  device numbers exist, so the S6 acceptance is open. Counts as done for
  dependencies. See `docs/validation/r7-2026-12/README.md`.
- **Decision (maintainer, 2026-12-08):** keep `Auto` = `Vertex`. Opt in
  with `LightingQuality = Shader`. Device evidence:
  [devices-2026-12](../validation/devices-2026-12/README.md).

---

## Phase 3 — Samples

D1 can be done any time after S6; it does not depend on Phase 1 or 2.

### D1 — Trim scenes

- Remove Content → Image (duplicates Single).
- Fold Backside into Single as a picker (`BacksideMode`, `BackImage`); remove the
  Backside scene and its `PageCurlView`.
- Create scene views lazily so only the visible scene owns a GPU surface.
- Update the native Apple fixture journeys and `docs/testing.md` accordingly; the
  fixture must keep covering every remaining scene and every backside mode.
- **Status note (2026-12-06):** done in `39fae94` (Content offers View and
  Video), `c8c33b7` (Single's "PAGE BACK" Mirror/Color/Page; Benchmark is
  "04  Benchmark") and `3b2d0b6` (Spread and Content created on first open;
  a launch owns one GPU surface instead of four; opened scenes keep theirs).
  Existing checks were retargeted with maintainer approval (listed in each
  commit and the record); no budget changed and the lazy part met the
  scene-switch budget. See `docs/validation/d1-2026-12/README.md`.

### D2 — Honest video sample

- Verify on device what the Video snapshot shows during a turn. If it is the
  poster, either relabel the sample ("poster while turning") or capture the
  current frame (`AVPlayerItemVideoOutput` on Apple, `PixelCopy` on Android),
  and say which in the caption.
- **Status note (2026-12-06):** relabelled in `64f6afe`. On Mac Catalyst a
  turn shows the clip's first frame (captured when Video opens), not the
  poster and not the playing frame; captures cost 34-43 ms, so no periodic
  refresh. The caption now says "Turning shows a still frame, not the
  playing video."; the native `video-still` suite checks the caption and that
  a drag keeps the stored still while playback advances. iOS and Android are
  not device-verified. See `docs/validation/d2-2026-12/README.md`.

### D3 — Performance scene

- Promote the S6 overlay into a scene with toggles for mesh mode (G4), backend
  (R4/R5), lighting (R7) and the scripted turn run.
- **Status note (2026-12-06):** implemented in `33d7cc3`, recorded in
  `ef37274`. The scene is labelled "Benchmark" ("05  Performance" does not
  fit the scene rail). Its renderer is created on first open, so the four
  existing scenes and their checks are unchanged (D1 untouched). Pickers for
  mesh, drawing, graphics view and lighting apply to that renderer only and
  keep "Automatic" (today's defaults) as the start; `PAGECURL_DEMO_SCENE=Benchmark`
  scripts it. The record holds the device procedure for the G4, R6 and R7
  gates. See `docs/validation/d3-2026-12/README.md`.

### D4 — Peel to reveal

- A pinned-corner (`PageAnchor.TopLeft` or similar) sticky note that reveals a
  hidden answer; demonstrates the cone with a purpose.
- **Status note (2026-12-06):** done in `7e62b9a`. New scene "05  Peel": a
  square sticky note pinned at `TopLeft` over the answer; a corner drag peels
  it around the cone, Next/Previous reveal and restore it on the shared
  completion path. Created on first open (a launch keeps one GPU surface);
  Anchor and Page shape are hidden there. New native suite `peel-reveal`
  (4 PASS, about 0.7 s); no existing check changed and no library change.
  See `docs/validation/d4-2026-12/README.md`.

### D5 — Calendar flip

- Top-anchored month pages flipping upward; demonstrates vertical anchors.
- **Status note (2026-12-06):** done in `7062248`. New scene "06  Calendar":
  2027 month pages bound at `PageAnchor.Top`; a bottom-edge drag flips the
  month up over the binding, Next/Previous walk the year on the shared
  completion path. Created on first open (a launch keeps one GPU surface);
  months drawn when first shown; Anchor and Page shape hidden there. The
  compact scene row now scrolls the selected button fully into view. New
  native suite `calendar-flip` (5 PASS, about 1.2 s, including 320/390/600
  point window checks of the scene row); no existing check changed and no
  library change. See `docs/validation/d5-2026-12/README.md`.

### D6 — Magazine spread

- `PageSpreadView` with full-bleed photos crossing the gutter. Use only media
  with a compatible license and add it to `THIRD-PARTY-NOTICES.md`.
- **Status note (2026-12-07):** done in `871810a`. New scene "07  Magazine":
  a `PageSpreadView` issue of four stories, one full-bleed picture per spread
  split at the fold, so the turning sheet carries the next picture's left
  half. Pictures are drawn in code (no bundled or downloaded media; recorded
  in `THIRD-PARTY-NOTICES.md` as the project's own). Reusable for D7:
  `LazyImageSet` and `ImageSliceView`. Created on first open (a launch keeps
  one GPU surface); Anchor and Page shape hidden there. New native suite
  `magazine-spread` (4 PASS, about 2.8 s) compares the turned snapshots with
  the picture halves; no existing check changed and no library change. App
  size: APK +57 KB, Mac Catalyst +126 KB. See
  `docs/validation/d6-2026-12/README.md`.

### D7 — Book reader

- Public-domain text paginated into `PageSpreadView` pages, with a page
  scrubber and an odd final page; snapshot windowing keeps memory bounded over
  many pages (assert this in the fixture).
- **Status note (2026-12-07):** done in `8ed3065`. New scene "08  Book":
  chapters I and II of *Alice's Adventures in Wonderland* (public domain,
  bundled 23 KB text; source and license in `THIRD-PARTY-NOTICES.md`) set
  into 29 pages by a fixed width table, so pages are the same everywhere; a
  page slider under the spread; the book ends on an odd page over a blank
  sheet. Only the six pages around the open spread exist as views. The
  documented reader example stays unchanged (it is compiled verbatim). New
  native suite `book-reader` (5 PASS, about 3.9 s) asserts by snapshot count
  that the spread holds one live snapshot per occupied slot (at most 6 of 45
  captured) and disposes the rest. No library change; Mac Catalyst app
  +284 KB. iOS simulator and Android builds deferred to the phase-end check.
  See `docs/validation/d7-2026-12/README.md`.

### D8 — High-detail page

- Replace the 2× "Inspect a larger image" page with content that justifies its
  resolution (fine print or a map), and keep it in the S5/S6 stress run.
- **Done** (`9a07bf1`): page 7 is a town map drawn in code
  (`DetailMapPage`), still 1800x2400 at index 6, so Single, Benchmark and the
  scripted run turn the same 2x page. The S5 harness does not use the demo
  set and no golden uses it. New fixture suite `detail-page`. iOS simulator
  and Android builds deferred to the phase-end check. See
  `docs/validation/d8-2026-12/README.md`.

---

## Phase 4 — Release

### X1 — 0.2.0 release — Gate

- Update `README.md`, `docs/site/*`, `docs/package-readme.md`,
  `docs/compatibility.md`, `docs/release-readiness.md` and
  `docs/platform-notes.md` for every shipped change.
- Validation record with device numbers before/after, golden results and
  package-consumer results.
- Bump `VersionPrefix` to `0.2.0`. Publishing to nuget.org is done by the
  maintainer, not the agent.
- **Status (2026-12-08):** the device Gate is resolved: the maintainer kept
  the G4, R2, R6 and R7 defaults on the
  [device evidence](../validation/devices-2026-12/README.md). Ready for
  release from prep `8114c4b`; version stays 0.2.0. Remaining checks for the
  maintainer only: the lighting look, VoiceOver and TalkBack speech, and
  haptics. Publishing, the tag and the GitHub release are done by the
  maintainer.
