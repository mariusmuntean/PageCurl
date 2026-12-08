# Testing and validation

The [requirements contract](requirements.md) assigns stable IDs R01–R12.
Tests prove acceptance behavior; dated records prove completed runs. Neither a
build nor a workflow definition establishes runtime, device or release readiness.
Use the [validation skill](../.claude/skills/pagecurl-maui-validation/SKILL.md)
for current commands and explicit platform targets.

| Layer | Purpose | Automation |
| --- | --- | --- |
| Core | R01–R05/R08/R11: input, geometry, navigation, completion and allocations | Dependency-free deterministic runner |
| Public control API | R04/R09: settings, forwarding, retained state and reduced motion | `PublicApiTests` in the neutral MAUI runner |
| Snapshot/lifecycle | R06–R08: ownership, revisions, failure and cancellation | Neutral runner on one pumped UI thread |
| Package consumer | R12: transitive packages and representative consumer calls | `tools/test-package-consumer.sh`: external project, mapped local feed, empty package cache |
| Documented examples | Examples aligned with the public API | `tools/test-quick-start.sh` extracts unchanged quick-start and reader examples into separate temporary neutral MAUI projects |
| Native Apple fixture | R02/R06/R08/R10: pixels, mesh submission, layout and linked demo commands | Mac Catalyst assertion host with bounded `tools/run-native-fixture.py` |
| Computer control | R04/R05/R08/R10: pointer routing, accessibility and visible layout | AX-based replay, screenshot-based drags and visual inspection |

## Deterministic regression coverage

Every geometry or interaction fix needs a deterministic regression. Core covers
all edges/corners and locks, grabbed-point retention, finite input, relative
progress, threshold/flick decisions, reversal, cancellation, reduced motion,
one-shot and chained completion, and direction-aware navigation boundaries.
Extreme finite sizes, spring frequencies and page counts must remain bounded
without overflow, non-finite state or extra completion events.
Geometry checks protect stationary edges, developable material lengths, valid
UV/shade ranges, front/back orientation, tangent seams, underside lighting,
cross-spine travel and reflected landing. Warmed controller, cylinder, cone and
spread loops require zero managed allocations and bounded reusable buffers.

`PageCurlGeometry.Build` maps every mesh vertex through one internal reference
function that maps a material point to position, depth, shade and facing.
Property tests over about 950 generated edge, corner and spread poses (64 by 64,
24 by 32 and 7 by 5 meshes, drag and settle) require grid vertices to equal
that mapping bit for bit, every emitted vertex (including tangent-seam
vertices) to lie on it with the front/back split at the tangent, hinge points
and cone apexes to stay put, and straight material segments to keep their
length on the bent surface. The hinge check includes single-page pulls nearly
parallel to the hinge (for example a right-edge grab dragged mostly down),
where the grab projects behind the hinge; the generator must keep producing
such poses. A geometry regression test pulls each hinge that way and requires
the hinge to stay put and the mesh to stay on the page.

The neutral MAUI runner checks property validation before publication, wrapper
forwarding, immediate reduced-motion cancellation, snapshot generations,
last-good-frame retention, and stale-result disposal. It protects independently
owned captures and caller-owned images through replacement, active turns and
teardown, including missing optional backs and failures in all six spread slots.
Spread checks cover dirty-slot coalescing, explicit in-place refresh, directional
readiness, adjacent-page backs, transparent overlays and renderer visibility.
Hidden spreads reject commands even inside visibility callbacks; revealing a
spread restores readiness when its snapshots are already current. Constructor
checks preserve nondefault interaction settings supplied together.
Content, size and load invalidation disable affected spread directions before
recapture; readiness callbacks cannot start a turn with dirty snapshots.
Readiness regressions reject replaced snapshots, retain optional-back fallback,
and protect explicit captures from delayed automatic refreshes without losing
later edits. Native-layout waits cover cancellation, replacement, disconnect
and immediate hide/re-entry; reconnects preserve serialized capture cleanup.

Renderer checks draw idle and active frames onto a CPU raster canvas, keep
caller images alive through resource release, and bound warmed frame
allocations to Skia's per-draw vertex wrappers.
Texture pre-upload checks (`PageTextureCacheTests`, plan item R1) key the
cache by a test object and upload raster stand-ins, since a neutral host has
no GPU context: pre-upload is on by default and raster surfaces never upload;
idle frames upload each distinct image once and draw the copy; active frames
never upload; replacing, moving or clearing images disposes exactly the
copies no slot uses; release, view handler teardown, a context change and
context loss dispose every copy while every caller image stays alive;
uploads that return the source or fail are neither owned nor retried; copies
draw the same pixels as their sources; warmed frames with copies allocate
nothing extra; and switching the path off restores today's drawing.
Frame clock checks (`FrameClockTests`, plan item R2) drive a manual clock
and the neutral dispatcher fallback: the defaults are the display clock with
a 60 fps cap and the 16 ms timer on the neutral target; the pacer keeps every
frame of a jittered 60 Hz display, caps 75 to 240 Hz displays at 60 fps
without skipping more than one extra vsync in a row, allows 120 fps only when
enabled (a 60 Hz display still gets every frame, a 90 Hz one 90), drops repeated timestamps and does not burst after a stall; a run
ends when the view's callback returns false, on `Stop` (stale native frames
are ignored and end their source) and on `Dispose`; a callback can stop and
restart the clock; `Stop` from another thread during a frame neither blocks
nor lets the frame continue; concurrent start, stop and dispose leave no
native run; steady frames allocate nothing. View checks prove an idle view
creates no clock, programmatic and gesture turns settle on one clock that
stops when idle, cancelling stops it at once, handler teardown stops and
disposes it (a queued native frame cannot advance the controller) and a
reconnected view creates a new one, and the dispatcher fallback's timer stops
on its next tick after teardown. `PreferHighRefreshRate` checks require it to
default to `false` (falling back to the internal global default, which an
explicit `false` overrides), set a 60 or 120 fps cap on the next run of the
same clock (programmatic and released-drag settles), leave a running settle at
its starting cap, start nothing on an idle view, and deliver 60 rather than 30
frames over 60 frames of a 120 Hz display; the dispatcher timer ignores the
cap. `PublicApiTests` checks it is a public read-write bindable `bool`.
Tessellation checks require `PageMeshTessellation.Auto` to resolve to the
grid for `PageTurnView`, `PageCurlView` and `PageSpreadView` (the shipped
default, kept by the maintainer after G4's device checks), reject undefined
values, and leave `Build` and `BuildAdaptive` output unchanged by the
option. In adaptive mode, edge, spread and pinned-corner frames must equal
the G1 to G3 comparison renderer pixel for pixel while the Skia arrays are
sized to the adaptive capacity, and warmed adaptive frames must allocate
only the two vertex wrappers.
Render backend checks (plan item R4) drive the PageCurl handler with fake
surfaces, since the neutral target has no native views. `RenderBackend`
defaults to `Auto`, `ActiveRenderBackend` to `Gpu` and is read-only, undefined
values are rejected, and without the handler a request changes nothing.
`UsePageCurl()` must register the handler for `PageTurnView` in either order
with `UseSkiaSharp()`, while `PageTurnView` without it, and SkiaSharp's own
views with it, keep SkiaSharp's handlers. Through the handler, GPU frames are
the view's paint event, surface touches drive a gesture to completion,
invalidation and touch settings reach the surface, raster frames raise the
paint event without context or render target and draw the front page, drags
draw half-resolution frames and idle frames full resolution, and runtime
switches replace the surface once per change while late frames from a
replaced surface are ignored. `Auto` falls back once when the GPU surface
cannot be created (a forced GPU throws and keeps the current surface), and
when a GPU frame has no context (on the UI thread, after the draw; a forced
GPU records the failure without switching). The watchdog runs on an injected
clock: nothing is scheduled while hidden, one check per window, a fallback only
after 3 s shown without a frame, none after a frame, a full new window after
the view is hidden or shown again, nothing for `Gpu` or `Software`, and stale
checks after teardown do nothing. Teardown disposes the surface and the owned
low-resolution surface and keeps caller images. A disconnect the way the demo's
Benchmark mesh picker does it (`Handler.DisconnectHandler()`, which clears the
handler's `PlatformView` first) must release the `Auto`, `Gpu` or `Software`
surface without reading that property, and later requests create nothing. Software-renderer checks
require adaptive meshes (wedges for pinned corners), no mipmaps or uploads,
explicit tessellation options honored, and motion frames that are exact two by
two replicas within 12 levels mean difference of the full frame (a two pixel
shift fails), odd sizes fully covered, and warmed frames that allocate only
the vertex wrappers (idle frames nothing).
Metal checks (plan item R5) mark the handler as able to host a Metal surface
and record what a fake factory is asked to create. `GpuApi` defaults to `Auto`
(also through the wrappers), undefined values are rejected, `Auto` resolves to
`OpenGL` (SkiaSharp's own GPU view; the internal switch `AutoGpuApi` defaults
to `OpenGL`), the neutral target reports no Metal surface, and without the
handler a request changes nothing. Through the handler, `Metal` creates a new
surface at runtime before releasing the old one, a repeated or equivalent
request creates nothing, the software backend ignores the API until it returns
to the GPU, platforms without Metal host SkiaSharp's view, and the internal
switch makes `Auto` resolve to Metal. Metal frames, touches, invalidation and
option changes take the view's paths, and late frames from a replaced Metal
surface are ignored. A Metal surface that cannot be created makes `Auto` fall
back to the raster canvas (also on a runtime switch from a working GL surface)
and a forced `Gpu` throw and keep the current surface. The watchdog falls back
for a silent Metal surface, and teardown disposes it and keeps caller images.
Metal-default checks (plan item R6) set the switch `Auto` resolves through
(`AutoGpuApi`) for their own views and restore the shipped value. At
`OpenGL`, `Auto` never asks for Metal and a GPU failure goes straight to the
raster canvas. At `Metal`, `Auto` hosts Metal through `PageTurnView`,
`PageCurlView.Renderer` and `PageSpreadView.Overlay` (the public default stays
`Auto`), platforms without Metal host SkiaSharp's view, and `GpuApi = OpenGL`
opts back at construction and at runtime, survives a software round trip and
keeps the CPU fallback. A Metal surface that `Auto` chose fails over to
SkiaSharp's view, still on the GPU, when it cannot be created (also under a
forced `Gpu` and when SkiaSharp's view is already hosted), paints without a
context (on the UI thread, late frames ignored) or stays silent for the
watchdog timeout; the replacement gets its own timeout and only its failure
gives up the GPU. Neither view creatable ends on the canvas in one step, or
throws under a forced `Gpu` and keeps the current surface; a forced `Gpu`
frame failure records itself without throwing. An explicit Metal request
keeps R5's behavior, and the failover lasts for one handler connection.

Lighting checks (plan item R7) pin the shipped default (`Auto` resolves to
`Vertex`; no effect is compiled), validate `LightingQuality` through
`PageTurnView`, `PageCurlView.Renderer` and `PageSpreadView.Overlay`, and
require byte-identical frames for `Auto`, `Vertex`, and `Shader` on a raster
canvas against a default renderer for all 31 golden poses, grid and adaptive.
Raster, texture-context and software-backend frames never light; an internal
seam (`ShaderLightingOnRaster`) draws the lit path on a CPU canvas as the
reference. Invalid SkSL records a failure, reports `Vertex` and draws exactly
the vertex frame, also after release. Against vertex shading, lit frames of
33 poses (the 29 turning golden poses plus two early spreads), grid and
adaptive, must leave the flap unchanged, brighten only the front page,
darken only outside the flap, change nothing outside a single page, and show
a highlight and an under-page shadow for edge, spread and cone turns and a
front-page edge shadow for edge turns. Shadow filters survive repeated frames
and are rebuilt for a new page size, lit frames allocate no more than two
vertex wrappers, and release disposes the lighting objects and keeps caller
images.

Allocation checks in the MAUI runner measure inside `AllocationWindow`: a
blocking collection first, then a no-GC region, because
`GC.GetAllocatedBytesForCurrentThread` can jump by up to about 8 KB across
code that allocates nothing while a background gen2 collection is running.
The runner also disables tiered compilation, so a one-time tiered re-JIT
cannot allocate inside a measured frame; warm-up calls get final code.
Thresholds are unchanged, and a collection inside a window fails the check.
The dependency-free Core runner has its own copy of `AllocationWindow` around
its eight zero-allocation loops (adaptive strip, spread and cone builds, the
reference mapping, grid, spread and cone builds, and the controller) and also
runs without tiered compilation, for the same reasons.

Adaptive strip meshes have their own property group over about 1,600
generated edge poses, including 16 by 12 and 20000 by 30000 pages: every
vertex equals the reference mapping, the front/back split lies on the tangent,
material triangles tile the page exactly once and shared cut points are
bit-identical (no cracks), projected area matches the grid, overlapping
triangles are emitted far to near, vertex counts stay at least ten times below
the 64 by 64 grid, and building allocates nothing.

Spread (across-hinge) strip meshes have a second group over about 1,400
generated spread poses (forward, backward, upward and downward pulls on the
same page sizes, endpoints, and both sides of the 50% threshold). It uses the
internal `BuildAdaptiveCore` and checks that the public `BuildAdaptive` gives
identical output for 16 of the poses (this replaced the former rejection
placeholders, with maintainer approval, on 2026-12-05). Besides the edge
checks it verifies that hinge vertices stay fixed, that each stream is laid out
as whole strips in non-decreasing mean depth after the hinge rotation (with
both the in-order and the reordering path exercised), and, wherever two
triangles overlap on screen, that the one drawn first is no nearer at a common
point of both.

Pinned-corner (cone) wedge meshes have a third group over about 1,050
generated poses on all four corners and the same page sizes, including the
minimum cone sine and a sine of one, through the same internal builder, again
with a public-equals-internal check over 16 poses. Besides
the reference-mapping, tiling, crack, projected-area, vertex-count and
allocation checks it verifies that the apex stays pinned and its full-shade
highlight stays inside the ring cut, that every wedge faces front, that the
far-chord texture error stays within the tolerance while the wedge budget
holds and is never worse than both the tolerance and the 64 by 64 grid, that
overlapping layers agree in depth within chord error, and that a hand-made
grab behind the apex maps both sides of the angle wrap on their own branch.

Golden-image checks render the renderer onto a CPU raster surface for 31
fixed poses: each edge anchor at progress 0.1, 0.35, 0.6 and 0.9, diagonal
and automatic-corner pulls, the four pinned corners, spread turns forward and
backward, each `BacksideMode`, and `AspectFit` letterboxing. Generated
checkerboard and stripe textures expose texture swimming without depending on
host fonts. References live in `tests/PageCurl.Maui.Tests/Golden/`.
A pixel matches when a pixel within 1 px in the other image differs by at most
2 per channel, checked in both directions; at most 0.2% of compared pixels may
differ. Pixels within 2 px of the mesh silhouette are excluded. Mesh shaders
sample textures with nearest-neighbour filtering, so an equivalent
tessellation can move texel edges by a fraction of a pixel; the symmetric
neighbourhood accepts that while still failing on appearing, vanishing or
recoloured features. A 96 by 96 mesh passes; a 40 by 40 mesh, a 2 px pointer
shift and a backside dim change fail. Failures write `*.actual.png` and
`*.diff.png` to `golden-failures/` in the test output directory; CI retains
them. Regenerate references only deliberately with
`bash tools/regenerate-goldens.sh`, review every changed image, and commit
them separately. Regeneration exits nonzero and is byte-reproducible on the
same machine. A second pass renders the 23 single-page edge cases with
adaptive strip meshes and compares them against the same references and
tolerance; there are no separate adaptive references. A third pass renders
the two spread cases with spread strip meshes, through the internal Core
builder, against the same references. A fourth pass renders the four
pinned-corner cases with cone wedges the same way. A fifth pass renders all
31 cases, idle included, with the renderer in adaptive mode
(`PageMeshTessellation.Adaptive`) against the same references. A sixth pass
renders all 31 cases through the software backend's renderer (adaptive
meshes, no mipmaps, no texture uploads) at full resolution against the same
references; its reduced-resolution motion frames are compared with these
frames in the render backend checks. Shader lighting has its own references
in `tests/PageCurl.Maui.Tests/GoldenLighting/`: the 33 lit poses drawn on a
CPU raster canvas through the renderer's reference seam, one reference per
pose for the grid and one for adaptive meshes (`*.adaptive.png`), with the
same tolerance and silhouette band. They are justified by the region checks
above and by the native fixture, which draws the same kind of frames on
Metal and compares them with this CPU path. Regenerate them only with
`bash tools/regenerate-lighting-goldens.sh`, which never touches `Golden/`.
On the CPU raster path a
`SolidColor` backside renders black because vertex colors modulate the black
paint when no shader is set; the references record this current behavior.

Continuations run on one pumped UI thread. Cancellation tests distinguish a
cancelled caller wait from completion of serialized capture cleanup; disposal
checks await that cleanup. Settling loops stop after 600 frames. Both turn
directions cover foreign/owned pointer termination, duplicate events,
interruption, disconnected restart rejection and replacement turns started by
completion/cancellation subscribers. Hidden scenes reject pending captures even
when immediately re-entered. Delayed timer tests advance a monotonic clock and
check fresh, obsolete and chained animation timers.

## Native behavior and performance

`tests/PageCurl.Apple.Tests` uses actual native snapshotters, the GL renderer and
the linked demo handlers. It runs first-to-last-to-first navigation in the
Single, Spread and Content scenes and on Single with its Page back (the former
Backside scene, folded into Single by plan item D1) through both wide and
compact buttons, plus animated forward/backward turns. Counters, completion status, endpoint buttons and both layouts must agree;
commands stay disabled during animation. Spread journeys wait for each direction
available at the current boundary; readiness in the other direction is insufficient.
Capture-boundary failures exercise
refresh, replacement/re-entry and resource teardown. Other assertions cover
snapshot color/alpha, custom-back landing orientation, shrinking meshes, native
hit targets, a 250 by 333 page, compact Options at 600 by 750, and light/dark
option-heading contrast of at least 4.5:1. Live-page and spread resize regressions constrain
the native demo root from wide to compact and back, checking stage padding,
page aspect ratio, asymmetric wrapper padding and managed/native dimensions; live checks also cover
counter/action bounds and captured action pixels. This checks
native layout under changing constraints; it does not synthesize OS window resizing.

The demo's performance overlay is off by default and leaves diagnostics
disabled. Enabled, it follows the visible scene's renderer and restores each
renderer's diagnostics when it moves on or is switched off. Its scripted run
must complete 20 programmatic turns through the Previous/Next command path
(forward to the last page, back, forward again) and report frame times; the
fixture logs `PERF_SCRIPTED_RUN` for reference, not as a device result.
The overlay's mesh line must report the grid on the Single scene (the
resolved default) and label adaptive meshes distinctly.

The Benchmark scene (plan item D3, under 0.5 s here) must create its own
renderer only when first opened, show it alone with the overlay on (the
overlay switch stays off) and fit its rail button. Its mesh, drawing,
graphics view and lighting pickers and its labelled "120 Hz" switch (off by
default, overlay "Frame cap: 60 fps requested"; on sets `PreferHighRefreshRate`
on the same renderer and the overlay shows 120) must change only that renderer
and leave the Single, Spread and Content renderers at `Auto` and 60 fps; a mesh change must replace the
renderer with one built for that mesh, carrying the other settings and page,
releasing the old view's handler and keeping caller images; under
`PAGECURL_FIXTURE_USE_PAGECURL=1` the old PageCurl handler must also hold no
surface and leave its container empty. Its "Turn 20
pages" must complete 20 turns (with reduced motion) through the shared
command path on its renderer, with the pickers and switch disabled during the run.
Leaving the scene must hide its renderer and the overlay.
`PAGECURL_DEMO_SCENE=Benchmark` must apply the launch variables below to the
scene's pickers, not to the other scenes.

Scene-trim checks (plan item D1, under 1 s here) open a fresh demo: it must
launch with one GPU surface (Single's) and no Spread or Content view; the
first open of each must create its view within the scene-switch budget
(handler below 150 ms, next dispatch below 250 ms) and add one GPU surface,
and re-opening must reuse it. Settings changed before a scene first opens
(anchor, turn distance, flicks, reduced motion, page shape, CPU drawing,
graphics view, lighting) must apply to its new view. The checks then choose each Single page back
(Color, Page, Mirror): the mode, back image (the next page for Page, the front
otherwise) and selected button must match, a dragged frame must draw on the
GPU, and a completed turn and its return must keep the mode with the matching
back image. The page-back options show only in Single; the Content scene
offers View and Video (its former Image kind duplicated Single). Checks
that look up the Spread or Content view open that scene first. With
`PAGECURL_PERF_D1=1` the `scene-footprint` suite (about 1 s, not in CI)
logs GPU surfaces (Metal and OpenGL views, hidden ones included) and
physical footprint at launch and after every scene has opened
(`SCENE_FOOTPRINT`), and the first open of each scene from Single
(`FIRST_OPEN`), for reference.

The `video-still` suite (plan item D2, about 1 s) opens Content → Video and
checks what its caption claims: the caption states that a turn shows a still
frame, and during a drag, while playback advances by more than 0.3 s, the curl
keeps drawing the stored snapshot.

The `peel-reveal` suite (plan item D4, under 1 s here) opens the Peel scene in
a fresh demo: it must not exist before its first open, must open within the
scene-switch budget (handler below 150 ms, next dispatch below 250 ms), add
one GPU surface and fit its rail button. Its note must be pinned at
`PageAnchor.TopLeft` on a square page with the answer underneath, and the
Anchor and Page shape options must be hidden there and must not change it. A
drag from the free (lower-right) corner past halfway must be a forward turn
around the pinned corner, draw on the GPU and, on release, show the answer
(counter `02 / 02`, "Turn complete", answer in the description). Previous
must stick the note back and Next reveal it again through the shared command
path; re-opening the scene must reuse its view.

The `calendar-flip` suite (plan item D5, about 1 s here) opens the Calendar
scene in a fresh demo with the same first-open, budget, GPU-surface and rail
checks as Peel. Its month pages must be bound at `PageAnchor.Top` with the
page-back color, only January and February may be drawn on open, and the
Anchor and Page shape options must be hidden there and must not change it. A
drag from the bottom edge (right half) past halfway must be a forward turn
with the top edge as hinge and the bottom as free edge, drawn on the GPU, and
on release show February (counter `02 / 12`, description). Next must walk to
December (Next disabled there, all twelve months drawn) and Previous back to
January. The suite then resizes the desktop window through its scene's size
restrictions to 320, 390 and 600 points wide (restoring it afterwards): in
the compact layout every scene button must be unsqueezed inside the
scrollable scene row, at least one width must overflow the row, and selecting
each scene, right to the last and back to the first, must scroll its button
fully into view.

The `magazine-spread` suite (plan item D6, about 3 s here) opens the Magazine
scene in a fresh demo with the same first-open, budget, GPU-surface and rail
checks. It must be a `PageSpreadView` with the pictures' 3:4 page shape whose
pages each show one half of their spread's picture (only the first two
pictures drawn on open), and the Anchor and Page shape options must be hidden
there and must not change it. A page must draw no more pixels than its half
of the picture has. Before and after a drag of the right page's outer edge,
the snapshots the library turns (right page, sheet back, next right page,
left page, previous sheet back) are compared on a 12x12 grid reaching 4% from
every edge with the half of the picture that page draws: the mean channel
difference must be at most 12 and at least three times smaller than against
the other half, so every page is full-bleed and each picture continues across
the fold. The drag must draw on the GPU and show the second spread
(`03–04 / 08`); Next must walk to the last spread and Previous back.

The `book-reader` suite (plan item D7, about 4 s here) first checks the
pagination of the bundled excerpt without drawing: every word of the source
must appear in order, no line may be wider than the 20-em measure (widths come
from a fixed table, so every platform gets the same pages), no page may hold
more than 20 lines, each chapter must open a page, and the page count must be
odd. It then opens the Book scene in a fresh demo with the first-open, budget,
GPU-surface and rail checks, and wraps the spread's snapshotter (keeping the
library's capture size) to count every page snapshot. At 1x and 2x the pages
must be whole pixels, their height a multiple of 25 pixels, drawn 1:1 on a
canvas of that size: checked on the open spread and, through the spread's own
fit, for viewports at both scales. SkiaSharp draws a page at a whole number of
pixels and stretches that over the view, so a page of fractional pixel size
would show its text resampled; at 1x, as on the hosted runner's display, that
alone lifts a page of text past the snapshot limit below. The open pages must be
native accessibility elements labelled with their text; the snapshots a drag
turns must differ from the page the style draws at their size by at most 6
(mean channel difference over every second pixel) and by at least twice as
much from another page. The page slider must preview while dragged and move
on release or adjustment, also during an animated turn (which returns first);
the last spread must be the odd final page alone, reached over a blank page,
with Next disabled. Snapshot windowing is checked by count, not process
memory: across the book, at each quiet point (after the spread's refresh
chain drains) the spread must hold exactly one live snapshot per occupied
slot (at most six), every other captured snapshot must be disposed, the page
views must match the occupied slots, and the turn renderer may hold at most
four GPU copies.

The `detail-page` suite (plan item D8, under 0.5 s here) checks that page 7 of
the generated set is still the one 1800x2400 page among 900x1200 pages (so the
scripted 20-turn run and the Benchmark scene keep turning one 2x page) and
that its content needs that size: halving the map region and scaling it back
must lose at least twice as much (mean channel difference over every second
pixel) as the same round trip loses on the page's heading and text. The
earlier text-only page 7 scored 0.72 against 0.90 and would fail. Single and
Benchmark must then show that image as page 07 after six Next commands.

Frame clock probes (plan item R2) settle a turn on the GL view with the
display link, the dispatcher timer and `PreferHighRefreshRate = true`. Each
must create no clock while idle, use a `CADisplayLink` asking for at most 60
(or 120) fps, and leave no link or tick 150 ms after the turn settles. A
teardown mid-settle must dispose the clock and invalidate the link. Toggling
`PreferHighRefreshRate` off, on and off between turns of one view must give
link ranges of 60/60/60, 80/120/120 and 60/60/60 on the same clock. Tick intervals are
logged as `PERF_R2` for reference, not asserted.

Snapshot capture probes (plan item R3) first check that the three-pass
renderer's format uses UIKit's standard (8-bit sRGB) range at the display
scale: with the automatic range, a display with EDR headroom above 1 renders
a 16-bit float extended-sRGB image and pure red comes back as 249. They then
compare the single-pass Apple snapshot with the previous three-pass capture
for solid, transparent, Display P3 and gradient-and-text content at whole and
fractional sizes: sizes must match exactly, solid fills within one level
and rich content within 16 levels per channel. They also cancel a capture before and during its draw
(no image, no retained buffer), check that the image owns its buffer until
disposed and frees it then, and check the internal resolution cap and the
opt-in renderer cap. Capture time and footprint for a 1170 by 1560 pixel
page are logged as `PERF_R3`; the fixture asserts only that the single-pass
median is below the three-pass median. Footprint samples need
`PAGECURL_PERF_R3_FOOTPRINT=1`; hosted runs skip their 2.5 s of settling
waits and 40 extra captures.

Render backend probes (plan item R4) attach the PageCurl handler (what
`UsePageCurl()` registers) to views before they join a layout, with the
layout's MAUI context. `Auto` must host SkiaSharp's GPU view (an `SKMetalView`
on Mac Catalyst) filling the container, paint with a `GRContext`, upload the
R1 copies and complete a turn. Switching to `Software` must host the
`SKCanvasView`, show the front page on screen (snapshot pixel), draw drag
frames at half resolution and the idle frame at full, and complete a turn;
`Auto` must restore the GPU view; teardown must empty the container and keep
caller images. A GPU view that cannot be created falls back to the canvas
view. A shown GPU surface that never paints falls back after the watchdog
timeout (shortened to 0.6 s in the fixture; the neutral checks cover the 3 s
default) while a hidden one is kept. `PAGECURL_PERF_R4_ROUNDS=<n>` adds `n`
timed rounds of GPU, half-resolution and full-resolution software turns of a
1170 by 1560 pixel page, logged as `PERF_R4`; hosted runs skip it to stay within
the runner's 180 s bound. `PAGECURL_FIXTURE_USE_PAGECURL=1` registers
`UsePageCurl()` for the whole fixture, so every suite, demo scenes included,
runs through the PageCurl handler on the GPU.

Metal probes (plan item R5) attach the handler to a view with
`GpuApi = Metal`. It must host the PageCurl `SKMetalView` filling the
container, paint with a Metal `GRContext`, forward context and canvas size,
upload the R1 copies and draw on demand with its touch recognizer attached
(the first-frame latency after attachment is logged). A programmatic turn
must paint more than 10 frames on the display clock (the renderer's largest
per-frame allocation is logged); touches through the recognizer's delivery
path, in points converted to pixels, must drive a drag to a committed turn;
`IgnorePixelScaling` must report point-sized frames over pixel-sized raw
frames and back; `HasRenderLoop` must start and stop MTKView's loop; and once
the 1.5 s recovery retry has run, the idle view must paint nothing for 250 ms.
`GpuApi` must switch at runtime to SkiaSharp's GPU view (releasing the Metal
view and its recognizer) and back, and teardown must empty the container and
keep caller images. `PAGECURL_PERF_R5_ROUNDS=<n>` adds `n` timed rounds of
turns of a 1170 by 1560 pixel page through SkiaSharp's GPU view and the Metal
surface (paint time, frames, frame interval, allocation), logged as
`PERF_R5`. `PAGECURL_FIXTURE_METAL=1` registers `UsePageCurl()` and resolves
`GpuApi.Auto` to Metal for the whole fixture, so every suite runs on the
Metal surface, and adds one check that `Auto` hosts it.

Metal-default probes (plan item R6, under 0.1 s) set `AutoGpuApi` to Metal
for their own views. `Auto` must host the PageCurl Metal surface and paint
with a Metal context; `GpuApi = OpenGL` must restore SkiaSharp's GPU view,
which must paint; a handler whose Metal surface cannot be created must host
SkiaSharp's view on the GPU (not the canvas), record the failure and paint.
The demo's "Metal drawing" switch must request `Metal` or `OpenGL` explicitly
on the Single, Spread and Content renderers while the overlay shows and `Auto` once it hides.

Lighting probes (plan item R7, under 0.1 s here) check the shipped paint
path: a `PageTurnView` on SkiaSharp's GPU view must leave its active GPU
frames unlit with `Auto` and light them once the same view is set to
`Shader`, and the demo's "Lighting effects" switch must request `Shader` on
the Single, Spread and Content renderers while the overlay shows and `Auto` once it is off
or the overlay hides. `PAGECURL_PERF_R7=1` adds the evidence checks (about
0.6 s here, most of a second on the hosted runner, hence not in CI): on an
offscreen Metal context, four turns (edge at two progresses, early spread,
pinned corner) must light only when asked (pixels brighter and darker than
the vertex-lit Metal frame), and the lit Metal frame may differ from the CPU
lighting reference in at most 1% more pixels (by more than 8 per channel)
than the vertex-lit Metal and CPU frames differ; then interleaved timings of
lit and vertex-lit 1170 by 1560 Metal frames (grid and adaptive, edge and
corner), logged as `R7_TIMING`.

Window stop/resume notifications must cancel turns without changing navigation,
restore commands, pause video and resume only an active video scene.
Video paused before handler attachment must remain paused after native loading,
then play when explicitly activated. Layout-wait
probes cancel or disconnect unarranged content without false readiness or a
capture failure. Replacement spread pages must wait for native layout.

Timing probes switch immediately after real GL drag frames, during settling,
after completion and while spread capture is pending. Worker-queued probes
include time waiting for the UI handler, verify native capture overlap and record
actual release-to-request delay. Queue/handler latency must stay below 150 ms;
next dispatch and the visible Single scene's first paint must stay below 250 ms.
Destination snapshot readiness is recorded separately. Tests also prohibit idle
cancellation redraws and rebuilding Single's unchanged Page back.
The rapid-switch ordering check ("automatic capture blocked scene dispatch")
probes the first UI dispatch at least 1 ms after the switch handler returns by
yielding on the UI queue (2026-12-06). Its earlier `Task.Delay(1)` probe
failed intermittently on CI: when .NET timer delivery was late by about 15 ms,
the library's own 16 ms coalescing timer was serviced first and its capture ran
before the probe, although the capture still waited the full delay. The
yielding probe depends only on UI-queue order; removing the library's delay
still fails 12 of the 16 checks.
See the [rapid scene switching record](validation/scene-switch-performance-2026-10-06/README.md#follow-up-intermittent-ordering-failure-2026-12-05).

Five live-counter inputs must produce one capture of the latest value. Exact
pixel and resolution comparison with an explicit native capture protects visual
quality. Gated providers cover content-kind/scene replacement and re-entry,
window stop, and input during an unfinished capture, including image disposal.
These checks distinguish queued demo updates from legitimate wrapper refreshes.

The native driver removes stale evidence, bounds execution and requires exit 0,
no failed assertions and the final `PASS all native suites` marker. Its tests
reject timeout, missing/partial output and contradictory exit/result cases.
`PAGECURL_TEST_OUTPUT` selects the fixture log; a native build alone does not run
its assertions. CI runs Core, isolated consumption and driver/replay tests on
Linux, plus neutral MAUI and native assertions on macOS, retaining failure logs.
Verify runs on pull requests to `master` and on manual dispatch
(`gh workflow run verify.yml --ref <branch>`); pushes to branches, including
merges to `master`, no longer run it. A newer run for the same ref (the pull
request, or the dispatched branch) cancels the one still in progress, except on
`master`, whose runs are never cancelled.
The native host runs in Release with the demo's XAML source generation so timing
checks exercise the shipping configuration. The fixture logs each suite's wall
time (`SUITE_TIME`) and its own timer lateness at start and end
(`FIXTURE_TIMERS`); CI also retains `runner-load.log`, the runner's load
average and busiest processes every 2 s. Hosted runners have 3 vCPUs and
start the step with system daemons busy (load average 34-49 on 2026-12-06).
The fixture turns off AVKit frame analysis and Now Playing updates for its
video players: frame analysis kept mediaanalysisd at 26-32 % during the
scene-switch timing checks; with it off, mediaanalysisd no longer appears.
siriactionsd and BackgroundShortcutRunner still run briefly at launch and
after the video suites. Spotlight indexing (mds_stores up to 105 % CPU,
mdsync up to 57 %) overlapped the Metal pre-upload timing window, so the
mobile job runs `sudo mdutil -a -i off` on the ephemeral hosted runner before
the native assertions (maintainer-approved; the step never fails the job).
Remaining timing failures on CI should be read
against `runner-load.log`. Microsoft also recommends
[Release builds for profiling](https://learn.microsoft.com/en-us/dotnet/maui/fundamentals/profiling?view=net-maui-10.0).

### Hosted timing policy

Response budgets are the same everywhere: queue and handler below 150 ms,
next dispatch and first paint below 250 ms, and for a scene's first open
handler below 150 ms and next dispatch below 250 ms. Only how a run's samples
are judged differs (`tests/PageCurl.Apple.Tests/TimingBudget.cs`):

- **Locally and on manual dispatch** (`PAGECURL_FIXTURE_HOSTED_TIMING`
  unset): every single sample must stay within budget, as before.
- **Hosted pull-request CI** (`PAGECURL_FIXTURE_HOSTED_TIMING=median`, set by
  the mobile job of `verify.yml` for `pull_request` events): each repeated
  check is judged by the median of its samples in that run against the same
  budgets. The queued Spread->Single switch (six delays), each queued
  Single->destination switch (six delays per destination), the queued switch
  during a spread capture and the live-refresh burst are repeated checks;
  the last two take one sample locally and five on hosted CI. Every
  over-budget sample is still logged as
  `WARN <check> <sample> over budget (hosted, judged by median): ...`, and each
  check logs its medians as `TIMING_MEDIAN`.
- **First opens** (Spread, Content, Calendar, Peel, Magazine, Book) take one
  sample per run and cannot be repeated meaningfully: the first open in a
  process pays one-time type loading, static initialization and caches that a
  later open on a fresh demo page does not, so extra samples would measure a
  warmer path. On hosted CI an over-budget first open is therefore logged as
  `WARN <check> over budget (hosted, single sample, warning only): ...` and
  does not fail the job; locally and on dispatch it still fails.

The fixture logs the active mode as `TIMING_JUDGING` and runs a deterministic
`timing-policy` suite first (strict judging fails on one outlier; a median
within budget passes; a median over budget fails). The demo regression's
immediate-switch check is not covered and stays strict everywhere. The
evidence for this policy is in the
[rapid scene switching record](validation/scene-switch-performance-2026-10-06/README.md#follow-up-hosted-timing-failures-at-f0c60fc-2026-12-08).

## Performance benchmarks

`tests/PageCurl.Benchmarks` is a Stopwatch harness (no extra package
dependencies) for `Build` on edge, spread and cone poses at 64 by 64 and 24 by
32, `PageCurlRenderer` frames on a 1170 by 1560 CPU raster surface, idle
frames, `SKVertices` copies and controller drag and settle loops, plus the
renderer's adaptive mode and `cpu frame` scenarios that render onto an
`SKNoDrawCanvas` (mesh build, vertex conversion and vertex copy without
rasterization, the work a GPU backend leaves on the UI thread), and the
software backend's `software frame` (turns in motion at half resolution) and
`software full` scenarios, with grid-cone alternatives. It reports
median and p95 per operation over 41 samples taken round-robin across
scenarios, allocated bytes per operation, vertex counts and the host load
average. On macOS it requests user-interactive QoS so the thread prefers
performance cores. Run it in Release on a quiet machine:

```bash
dotnet run --project tests/PageCurl.Benchmarks/PageCurl.Benchmarks.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0 -- --markdown before.md
```

Compare two reports with `-- --compare before.md after.md`; it fails when a
scenario is more than 5% slower. Add `--symmetric` to check that two runs of
the same build agree within 5% before trusting a comparison. `--quick` and
`--filter <text>` shorten exploratory runs. Shared CI runners are too noisy
for a timing gate, so CI does not run it. Background load (emulators,
simulators, builds) moves medians by 5 to 20%; record the load average with
every result. Recorded numbers live in
[the performance baseline](validation/perf-baseline-2026-11/README.md).

## Visual and device checks

The native fixture also checks texture pre-upload on real contexts: on the
demo's GL surface an idle paint holds texture-backed copies, replacing an
image releases only its copy, and handler teardown disposes the copies while
caller images survive; on an offscreen Metal context, idle and active frames
with copies equal frames without them byte for byte, and it logs
`PERF_R1_METAL` (median idle, first-turn and second-turn frame ms with and
without pre-upload, each including a synchronous flush).

The native fixture compiles the exact five-page reader recipe from
`docs/site/spreads.md`. It covers snapshot readiness, distinct slot views,
animated navigation, rapid commands, both boundaries, odd-page mapping, gesture
commit/rollback, window/page lifecycle, failed capture, retry overlap and compact
layout. Text-fit checks cover 600, 390 and 320-point widths without shrinking
fonts; scrolled text must match the turning sheet's native pixels. A deferred
UI continuation tests an old retry completing during a new activation's pending
retry, before recovery can mask the result.
Native label/ancestor flags also reject page text hidden by accessible container
grouping. Before these assertions, the fixture queries its own native AX tree
on a worker, with bounded messaging and traversal, and logs a plain UIKit label
baseline. This initializes accessibility on a fresh hosted Mac without changing
system settings. The original reader-label and ancestor assertions remain
mandatory; this does not replace screen-reader usability checks.
The shared extractor rejects missing or ambiguous examples and preserves
unchanged output files; fixture and quick-start compilation cannot drift from the
guide. Reader preview mode (`PAGECURL_READER_PREVIEW=1`) opens that same recipe for
visual inspection; it does not execute or certify the assertion suite.

Reserve computer control for actual pointer routing, accessibility-tree
inspection and visible rendering/layout behavior that automated assertions
cannot establish. Load [pagecurl-checks.js](../tests/computer-control/pagecurl-checks.js)
in a runtime providing `cua`:

| Replay | Checks |
| --- | --- |
| `runPageCurlChecks(cua, absoluteAppPath, scenes?)` | Fresh AX navigation, counters, boundaries and compact Options; temporarily enables then restores reduced motion |
| `runPageCurlLiveContentCheck(cua, absoluteAppPath)` | Interactive counter, automatic and explicit refresh in either layout |
| `runPageCurlGestureCheck(cua, absoluteAppPath, from, to, counter, status)` | Real pointer input using points from a fresh screenshot |
| `runPageCurlAccessibilityCheck(cua, absoluteAppPath)` | Accessible names and roles; closes compact Options when it opened them |

Run `node --test tests/computer-control/pagecurl-checks.test.js` to validate the
replay, including false positives and failure cleanup. The [showcase skill](../.claude/skills/pagecurl-showcase-checks/SKILL.md)
provides the visual workflow. Inspect edges/corners, reversal, snap-back,
backward and gutter-crossing turns, all lock modes, large pages, light/dark,
compact/wide layouts, rotation, reduced motion, background/foreground, live
controls, local video/poster fallback, failure and repeated image replacement.
AX counters cannot establish pixel quality; visual changes need a reproducible
scenario or before/after evidence.

The demo reads two launch variables for evidence runs (on a simulator, set
them with the `SIMCTL_CHILD_` prefix before `tools/ios-smoke.sh` or
`xcrun simctl launch`): `PAGECURL_DEMO_GPU_API=Metal` or `OpenGL` starts with
the performance overlay on and that GPU view, requested explicitly so the run
does not depend on what `Auto` resolves to, so screenshots show the backend
line, and `PAGECURL_DEMO_SCRIPTED_TURNS=<n>` also runs `n` scripted turns on
the first page and prints the overlay and run report to standard output
(`PAGECURL_DEMO_RUN ...`). `PAGECURL_DEMO_SCENE=Benchmark` opens the
Benchmark scene instead and applies `PAGECURL_DEMO_MESH=Auto|Grid|Adaptive`,
`PAGECURL_DEMO_BACKEND=Auto|Gpu|Software`, `PAGECURL_DEMO_GPU_API` and
`PAGECURL_DEMO_LIGHTING=Auto|Vertex|Shader` and
`PAGECURL_DEMO_HIGH_REFRESH=true|false` to that scene's renderer only;
the scripted turns then run there.

The iOS smoke records drags and extracts an active-gesture frame to expose
missing stationary pages, blank backs or underside bands. It terminates its app,
stops recording, removes temporary movies and shuts down simulators it boots,
also on failure. Existing simulator appearance and boot state are preserved.
Fixture passes do not satisfy physical-device or unavailable interaction gates.

## Motion preview

`tools/record-motion-preview.sh` records the linked demo in the native assertion
host. It needs an unlocked Mac, macOS 15 or later, screen-recording access,
the pinned MAUI toolchain, and `ffmpeg`/`ffprobe`. Set `PAGECURL_DOTNET` to an
explicit workload-enabled CLI if needed. The script records only its own app
window, without audio or a cursor, and closes that app on success or failure.

The sequence checks committed drag, snap-back, spread navigation, a live counter
update and cancellation when switching scenes during a turn. Input runs at
normal speed through the demo's handlers. Spread frame geometry must fit before
and after its recorded turn. This is a presentation asset, not
pointer-routing or performance certification. Media checks decode sampled frames
and reject short, frozen or audio-bearing clips before replacing the published
movie and poster. Visual review still establishes presentation quality. Capture
and application logs stay under `.artifacts/motion-preview/`; the web assets live under
`docs/site/images/`.

## Distribution and documentation

Product builds pin the .NET 10 analyzer rules. Core uses Microsoft's
`recommended` mode; MAUI and the demo use `minimum`, which Microsoft recommends
for build enforcement, plus `recommended` globalization rules. Compiler and
enabled analyzer warnings fail these builds. Existing public `pointer` parameter
names retain named-argument compatibility through a localized CA1720 exception.
Test projects keep their existing analyzer settings so interface-contract tests
are not rewritten merely to satisfy concrete-type performance suggestions.
See Microsoft's [analysis modes](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/overview).

Packing Core and MAUI runs the SDK's [package validation](https://learn.microsoft.com/en-us/dotnet/fundamentals/apicompat/package-validation/overview).
MAUI also requires equal public APIs and parameter names across compatible
frameworks in each host's package. Android's generated resource class is internal;
it is not part of the controls' public contract.

Both packages also validate against the published `0.1.2` baseline
(`PackageValidationBaselineVersion`), which restore downloads from nuget.org.
Removing or changing a public member, or renaming a parameter, fails `pack`.
A pack that includes `net10.0` serves every baseline framework; the
Windows-only pack ignores the baseline frameworks it cannot build, which the
macOS pack covers. Messages that baseline platform references (WinUI, iOS,
Android) cannot be resolved on another host are informational. Update the
baseline version and the ignored framework names together after each release.
Package inspection also checks the published icon metadata and square PNG asset.

The distribution job combines unsigned macOS/Windows inputs, requires all five
frameworks and matching package/symbol/release identities, then restores an
isolated consumer. Tool tests reject mixed versions/revisions, missing assets,
conflicting shared files, malformed ZIP/OPC structure, unsafe/colliding paths,
signed inputs and stale output directories. Validated output is renamed from a
sibling temporary directory as one tree. Signing follows assembly. Inspection
requires platform assemblies, XML documentation and the Core dependency.

The Windows job also builds a separate app from its packed MAUI and Core
packages using an empty cache. It registers SkiaSharp, references Core
transitively and requires the app's WinUI resource index. This catches packaging
errors that a project-reference build can miss; it does not establish Windows
runtime behavior.

Verify runs pinned `actionlint`. Run the same check before pushing workflow changes:

```bash
go run github.com/rhysd/actionlint/cmd/actionlint@v1.7.12 -shellcheck= -pyflakes=
```

Script syntax and reference checks complement validation of GitHub expressions.
The documentation build treats DocFX warnings as errors and checks local links,
anchors, local build paths and publication boundaries. See [documentation
publishing](documentation.md).

## Completed validation records

- [Holistic review](validation/holistic-review-2026-10-10/README.md): constructor settings, hidden spread commands, native resizing and aligned presentation evidence.
- [Public release](validation/public-release-2026-10-10/README.md): complete hosted distribution, Windows consumer and fresh NuGet.org consumption.
- [Small reader example](validation/reader-example-2026-10-08/README.md): exact guide compilation, native journeys, phone text fit and scroll snapshot agreement.
- [Motion preview](validation/motion-preview-2026-10-08/README.md): unlocked native recording, media guards and visual review.
- [Microsoft guidance](validation/microsoft-guidance-2026-10-07/README.md): analyzer enforcement, strict package APIs and Release native assertions.
- [Runtime cleanup](validation/runtime-cleanup-2026-10-07/README.md): numerical edges, capture races, readiness and native video.
- [Requirements](validation/requirements-2026-10-05/README.md): failures, fixes, repeated runs and visible observations.
- [Test quality](validation/test-quality-2026-10-05/README.md): removed/strengthened tests and hosted Actions fixes.
- [Showcase polish](validation/showcase-polish-2026-10-05/README.md): page copy, contrast and replay assertions.
- [Production hardening](validation/production-hardening-2026-10-06/README.md): interruption, teardown, layout waits and navigation.
- [Public launch](validation/public-launch-review-2026-10-06/README.md): timers, window/video lifecycle, assembly and adoption.
- [Queued scene switching](validation/queued-scene-switching-2026-10-06/README.md): queue wait, first paint, coalescing and pixel equivalence.
- [Interaction and Rider](validation/rider-and-interaction-2026-10-04/README.md): regressions, platform builds and environment limits.
