# Interaction and rendering

## Gesture contract

`PageTurnView` accepts drags from every free edge and corner. `LockedAnchor`
selects the stationary hinge; points on that edge, including its corners, do
not start a drag. `LockedEdge` is a legacy compatibility facade; prefer
`LockedAnchor`. The selected free edge sets the turn direction: Right turns
Forward, Left turns Backward. Presses outside a letterboxed page frame are
rejected whether `PageAspectRatio` or `AspectFit` letterboxes it. `Auto` resolves a corner from the first meaningful inward
movement. One pointer owns the gesture until release or cancellation.

The page follows the pointer directly during a drag. Curl progress is
measured from the grab point, so a drag that starts in the middle of a page
begins flat and the sheet curls only while the pointer moves. Releasing
before or after `PageChangeThreshold` settles to the corresponding endpoint.
The value is a page-travel fraction from `0` to `1`; `SnapThreshold` is a legacy
alias; prefer `PageChangeThreshold`. A directional flick can override the threshold when `FlickEnabled`
is true.
`FlickVelocityThreshold` controls the required normalized progress velocity.
The controller caps only the velocity carried into settling, so a fast gesture
still leaves visible motion. Diagonal rollback keeps its release trajectory.

`PageChangeThresholdCrossed` fires when a drag enters or leaves commit intent.
Repeated samples on one side do not repeat the event. The event carries the
turn direction, normalized progress, and current commit-candidate state.

`TryTurn` uses the same completion path as gestures. `ReduceMotion` skips
settling but preserves page-model completion and event semantics. Pose queries
scale material coordinates from the input page size to the requested render
size, keeping programmatic turns aligned on high-DPI surfaces.

The platform-free controller also accepts `PageAnchor`. Edge values match
`PageEdge`; corner values pin one point. The exact pin cannot start a drag, but
the remaining page boundary can. Controller snapshots and curl poses retain
the selected anchor.

`PageSpreadView` enables `PageCurlOptions.TurnAcrossHinge`: the grab travels
from its starting point to its reflection across the spine, and progress covers
that entire distance. The pointer may leave the starting page. At the default
50% threshold, release chooses the nearer endpoint (unless an enabled flick
overrides it). Diagonal pulls orient the bend; rigid rotation around the spine
provides complete cross-page travel while keeping the attachment stationary.
This option is for edge hinges; pinned-corner cones retain the original travel
contract. Low-level single-page turns keep their original progress convention.

`CancelInteraction()` completes rollback immediately and releases pointer
ownership before a view can be hidden or recycled. Touch cancellation can still
animate when reduced motion is disabled. The demo ignores completion events from inactive scenes.

## Paper model

Edge anchors use a direct, developable cylinder. Corner anchors use an analytic
developable cone centered on the pin. Both preserve sheet distance, respond in
the pointer frame, and keep no particle state. The single-page cylinder axis
follows the pull direction. Spread turns combine an angled cylinder with a
rotation around the spine. The bend stays outside the attached edge. The radius
never drops below six percent of the shorter page
dimension, which keeps the curl round instead of forming a crease.

The selected hinge stays stationary. A single-page pull nearly parallel to the
hinge can leave the grab behind it along the pull; the fold then starts at the
hinge, so only the material beyond it bends. When a drag exceeds the reachable curl,
the mapping remains bounded instead of stretching the page. Near the turn
endpoints, the preferred radius relaxes toward a flat sheet.

The default mesh is 64 by 64 cells. Front/back transitions do not snap to that
grid: triangles crossing a cylinder tangent split at the analytic tangent and
share one straight seam. Cone triangles follow the surface orientation and use
pin-aligned diagonals. The renderer depth-sorts both streams without a z-buffer,
so the nearer underside covers the front during a deep curl. Extra clipping
storage grows with rows plus columns rather than with every cell; only cells
crossed by the straight facing seam need additional vertices.

The adaptive strip mesh (`PageCurlGeometry.BuildAdaptive`, single-page edge
turns) bounds texture error instead of cell count: no rendered point of a bend
chord samples the page more than 0.01 page units from its exact material point.
Near the tangent the sheet is seen edge-on, so a small screen error moves the
sampled texture a long way; the steps are finest there and grow away from it.
At most 96 steps are used on each side of the tangent; when a very large page
or radius would need more, the tolerance is loosened until the steps fit. On a
1170 by 1560 page this gives about 1.2k vertices instead of 25k. Spread
strips use the same
steps around the spread mapping's tangent and the same rigid hinge rotation
as the grid. Pinned-corner wedges bound the same texture
error on each wedge's far chord: a wedge of screen angle d is off by at most
about rho times d squared times (1 minus the cone sine squared) over 8, with
rho bounded by the page diagonal. Steps are at most pi/8 of screen angle, and
at most 192 wedges are used, loosening the tolerance like the strips. Near
the minimum cone sine the grid's large cells at the apex reverse orientation
and, in the generated test poses, sample the page over 2,000 page units off;
while the budget holds the wedges stay within the tolerance plus float
precision.

Renderers draw the grid unless `PageCurlOptions.Tessellation` is
`PageMeshTessellation.Adaptive`; the default, `Auto`, currently means the grid
and switches to adaptive meshes only after device measurements confirm them.
Adaptive frames render the 31 golden poses within the same tolerance as the
grid. On a CPU raster surface the mesh's shape matters as much as its size:
the rasterizer walks every triangle one scanline at a time, and the long, thin
wedge triangles of a pinned-corner turn cross about 60% more scanlines than the
grid's compact cells for the same area, so a cone frame rasterizes about 9%
slower on the CPU even though building and submitting it is about 30 times
cheaper. Edge and spread strips do not show this. On the iPhone 17 Pro's GPU
the adaptive pinned-corner runs had a 23% higher median worst frame than the
grid, one reason the maintainer kept `Grid` as the default (G4,
[device record](validation/devices-2026-12/README.md)).

`PageAspectLayout.Fit` uses width divided by height. Pass a positive explicit
ratio, `0` for intrinsic content size, or let the `0.75` fallback apply when no
intrinsic size exists.

Per-vertex shade provides restrained curvature light. Physically complete
self-shadowing, perspective, collision, and multi-sheet contact are outside the
current renderer. Add them only after representative device profiling.

`PageTurnView.LightingQuality = Shader` (plan item R7, opt-in) keeps that
shade and adds three effects on GPU frames. A specular band along the bend is
an SkSL color filter evaluated per pixel: the front mesh is drawn a second
time with its vertex colors, whose red channel carries the interpolated shade,
and the filter adds white where the shade marks the bend (0.905 to 0.995,
peak 0.95: about a quarter turn into a cylinder curl, the steepest part of a
spread's gentle bend, along a cone's bent generators). A shadow of the turning
sheet (its front and flap silhouettes blurred twice, wide and faint plus
narrow and darker) is drawn before the sheet, so only the uncovered page
underneath keeps it; a single page clips it to the page, a spread sheet may
shadow the facing page. A narrow edge shadow of the flap is drawn after the
front page, so it falls along the flap's edges on the page it lies on. The
flap's underside and flat paper are drawn exactly as with vertex shading.
Because the highlight reads the interpolated shade, grid and adaptive meshes
place it slightly differently. `Auto` resolves to `Vertex` (internal
`PageCurlRenderer.AutoLightingQuality`); the maintainer kept that default
after the device checks (R7, 2026-12-08).
The software backend and raster canvases always shade per vertex, and so does
a renderer whose effect fails to compile (`ActiveLightingQuality` reports
`Vertex`).


For spreads, the bend relaxes at each endpoint and a rigid hinge rotation
places the fully turned sheet flat on the opposite page.
The analytic mapping preserves material lengths instead of stretching the mesh
or stopping when the pointer reaches the gutter.

Snapshot-backed controls fit their live content inside a page frame and render
curls across the enclosing stage. The GL surface is not limited to the flat
page rectangle. Custom backs flip texture coordinates on the turning axis so
text is readable when the sheet lands.

Skia vertex copies are explicitly disposed after each draw. Reusable arrays
clear only vertices used by the previous frame, retaining a transparent tail.
The public Skia API still copies whole arrays and allocates a native vertex
wrapper per draw; the core geometry and controller remain allocation-free.

Automatic snapshots wait for content attachment and layout, coalesce changes,
and skip hidden controls. Spread captures yield between pages so input can be
dispatched during preparation. Explicit refresh remains available for changes
that do not affect layout. The demo retains spread content when its page index
has not changed; it does not force another capture on scene selection.
