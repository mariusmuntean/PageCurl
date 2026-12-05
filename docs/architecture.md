# Architecture

PageCurl keeps interaction, geometry, rendering, and presentation separate.

- `PageCurl.Core` targets `net10.0`. `PageTurnController` owns gestures and
  settling. `PageCurlGeometry` fills reusable mesh buffers. `PageNavigationState`
  provides optional page-index rules for samples and consumers.
- `PageCurl.Maui` adapts the core to MAUI with `PageTurnView`, a SkiaSharp
  `SKGLView`. It owns bindable properties, touch capture, lifecycle,
  invalidation, and the 60 Hz settle timer. An internal `PageCurlRenderer`
  draws each frame onto any `SKCanvas`; it owns the paints, shaders, mesh
  buffer and fixed Skia vertex arrays. `PageCurlView` adds live MAUI content and owned
  snapshots. `PageSpreadView` places one full-width renderer over two live
  pages and a gutter.
- `PageCurl.Demo` owns generated sample images and shows gesture, command,
  reduced-motion, edge-lock, and diagnostics behavior.
- `PageCurl.Core.Tests` is a dependency-free executable test runner.
- `PageCurl.Maui.Tests` runs wrapper and snapshot lifecycle checks against the
  neutral MAUI target.

On each active frame, the view maps the pointer into the aspect-fitted page
viewport. The controller produces a curl pose. The geometry layer maps the
flat sheet onto a rotated developable cylinder for edge anchors or an analytic
cone for pinned corners. One internal reference mapping per pose turns a
material point into position, depth, shade and facing; mesh construction
uses it for every vertex, so alternative tessellations can share it. It clips cylinder triangles at the exact front/back
tangent, classifies cone triangles by surface orientation, and sorts each
stream by depth. The renderer draws the destination page, then the outgoing
page front and turned underside.

`PageCurlGeometry.BuildAdaptive` is a second, additive tessellation for
single-page edge turns. It writes `PageAdaptiveMeshBuffer`, a fixed-capacity
buffer independent of `MeshColumns` and `MeshRows`. Because the cylinder
mapping depends only on a point's projection onto the pull direction, the page
is cut into strips parallel to the curl axis: at the curl start, at bend steps
that get finer towards the front/back tangent, exactly at the tangent and at
the end of the half turn. Each strip is the page rectangle clipped by two
parallel lines and fan-triangulated; every vertex comes from the reference
mapping, and strips are emitted far to near, so no sort is needed. The public
entry point throws `NotSupportedException` for pinned corners and spreads.

Spread (across-hinge) strips exist behind the internal
`PageCurlGeometry.BuildAdaptiveCore(..., allowTurnAcrossHinge: true)`; the
public `BuildAdaptive` still throws `NotSupportedException` for spreads,
because accepting them changes an existing G1 assertion and needs maintainer
approval. The rigid hinge rotation is applied to every strip vertex after the
cylinder mapping, as in `Build`. Each stream records its strips; when the
rotation breaks non-decreasing mean depth, the few strips are reordered
through a fixed scratch array. Each stream lies on one side of the tangent,
so its strips never overlap on screen and the reorder is a safeguard rather
than a visible change. The shipped views still use `Build`; `PageCurlRenderer`
has an internal switch, used only by tests and benchmarks, that draws
adaptive meshes, and spreads only when a spread builder is passed to it.

Pinned-corner (cone) wedges exist behind the same internal entry point
(`allowPinnedCorners: true`). The cone mapping is linear along each material
ray from the pinned corner, and its shade depends on the angle alone, so the
page is cut into wedges around the apex: exact rays along both page edges and
to the far corner, angular steps sized from the same texture-error bound, and
one ring cut close to the apex, because the reference mapping gives the apex
itself full shade. Each wedge is three triangles. The mapping preserves
orientation, so wedges classified by projected orientation, as the grid
classifies its triangles, always face front. Where a small cone sine wraps
the page around the apex the overlapping layers have equal depth, so the
wedges need no sort. The renderer uses wedges only when a cone builder is
passed to its internal switch.
`PageCurl.Core` exposes its internals to `PageCurl.Maui.Tests` and
`PageCurl.Benchmarks` for that purpose; never to `PageCurl.Maui`.

The core contains no MAUI, SkiaSharp, dispatcher, or device dependency. A
future renderer can consume the same pose and mesh without changing gesture or
navigation semantics.

Mesh, triangle, Skia point, UV, and color arrays are allocated at construction.
The idle view does not run an animation loop. The active path uses bounded
geometry and an allocation-free in-place sort.

`PageCurlView` lays out one page with the same width/height ratio used by the
renderer. Eight narrow Skia touch zones cover its edges and corners; the center
remains available to child controls. Native snapshotters capture Android,
Apple, and Windows views after layout. The wrapper clears renderer references
before disposing owned snapshots on handler teardown.

Live wrappers start turns only with current required snapshots. Explicit
refreshes wait for native layout and active turns; layout waits are cancellable
and end when the presentation is hidden or disconnected. Automatic refreshes
coalesce layout changes without cancelling an explicit request. Optional sheet
backs use the configured fallback when their current capture is unavailable.

`PageSpreadView` lays out two equal page cells. Its renderer spans both cells,
then aligns one page mesh to the left or right half. Forward turns hide the
right live page and reveal the next-right destination; backward turns do the
same on the left. One subtle shadow marks the gutter below the moving sheet.
