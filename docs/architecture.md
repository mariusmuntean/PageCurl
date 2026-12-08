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
edge, spread and pinned-corner turns. It writes `PageAdaptiveMeshBuffer`, a fixed-capacity
buffer independent of `MeshColumns` and `MeshRows`. Because the cylinder
mapping depends only on a point's projection onto the pull direction, the page
is cut into strips parallel to the curl axis: at the curl start, at bend steps
that get finer towards the front/back tangent, exactly at the tangent and at
the end of the half turn. Each strip is the page rectangle clipped by two
parallel lines and fan-triangulated; every vertex comes from the reference
mapping, and strips are emitted far to near, so no sort is needed. Spreads and
pinned corners are described below.

Spread (across-hinge) strips are built by the same public `BuildAdaptive`
(since 2026-12-05, with maintainer approval; G2 first reached them only
through the internal `BuildAdaptiveCore`, whose per-kind switches remain for
tests). The rigid hinge rotation is applied to every strip vertex after the
cylinder mapping, as in `Build`. Each stream records its strips; when the
rotation breaks non-decreasing mean depth, the few strips are reordered
through a fixed scratch array. Each stream lies on one side of the tangent,
so its strips never overlap on screen and the reorder is a safeguard rather
than a visible change.

Pinned-corner (cone) wedges are built by the public `BuildAdaptive` as well
(internal `allowPinnedCorners: true` before 2026-12-05). The cone mapping is
linear along each material ray from the pinned corner, and its shade depends on the angle alone, so the
page is cut into wedges around the apex: exact rays along both page edges and
to the far corner, angular steps sized from the same texture-error bound, and
one ring cut close to the apex, because the reference mapping gives the apex
itself full shade. Each wedge is three triangles. The mapping preserves
orientation, so wedges classified by projected orientation, as the grid
classifies its triangles, always face front. Where a small cone sine wraps
the page around the apex the overlapping layers have equal depth, so the
wedges need no sort.

`PageCurlOptions.Tessellation` selects the renderer's mesh:
`PageMeshTessellation.Grid` (`Build`), `Adaptive` (`BuildAdaptive`) or `Auto`,
the default, which lets the library choose. `PageCurlRenderer` resolves
`Auto` through the internal constant `PageCurlRenderer.AutoTessellation`,
which is `Grid`. After the device checks the maintainer kept that default
(plan item G4, 2026-12-08), so the shipped views draw the grid exactly as
before; `PageTurnView.ActiveTessellation` reports the resolved choice. In
adaptive mode the renderer builds every active turn (edge, spread and pinned
corner) with the public `BuildAdaptive`, allocates no grid buffer, and sizes
its Skia point, UV and color arrays to the adaptive capacity (2,376 vertices
per stream instead of 26,112 for the 64 by 64 grid), so each frame converts
and copies about a tenth of the data. `PageCurlView` and `PageSpreadView`
create their renderers with default options and so use `Auto`. The option
does not change `Build`, `BuildAdaptive` or `PageMeshBuffer`.
The renderer keeps the G1 to G3 comparison constructors (grid fallback,
grid-sized arrays) for tests and benchmarks. `PageCurl.Core` exposes its
internals to `PageCurl.Maui.Tests` and `PageCurl.Benchmarks` for that purpose;
never to `PageCurl.Maui`.

On a GPU surface the renderer pre-uploads the page images (plan item R1).
`PageCurlRenderer` keeps a `PageTextureCache` with one slot each for the
front, back, under and previous page. On an idle frame whose surface has a
live `GRContext`, it creates a mipmapped texture copy of each raster image it
has not uploaded yet (`SKImage.ToTextureImage(context, mipmapped: true)`),
once per distinct image, and every later frame draws the copy instead of the
caller's image. The first frame of a turn therefore no longer uploads the
back or previous page. Copies are keyed by the source reference and by the
context. The library owns them and disposes one when its image leaves every
slot, all of them when the context changes or is abandoned, and all of them in
`ReleaseResources` (handler teardown); shaders that may reference a disposed
copy are dropped with it. Caller images are never disposed or modified; a
caller's texture-backed image is drawn as is. Raster surfaces (the golden
tests, the benchmarks, the software backend) have no `GRContext` and never
upload. The internal constant `PageCurlRenderer.PreUploadTexturesByDefault`
(true) and the per-renderer `PreUploadTextures` switch turn the path off for
comparisons. `PageCurl.Maui` exposes its internals to `PageCurl.Apple.Tests`
so the native fixture can check copies on real GL and Metal contexts.

Shader lighting (plan item R7) lives in `PageLightingEffects`, owned by one
renderer: the compiled SkSL color filter, the drop-shadow-only image filters
and four paints. The renderer compiles it when `LightingQuality` resolves to
`Shader` (at the request, or on the first lit frame after `ReleaseResources`)
and disposes it in `ReleaseResources`; the shadow filters are rebuilt only
when the shorter page side changes. Nothing is created per frame: per-frame
data reaches SkSL through the vertex colors the renderer fills anyway (Skia
gives a runtime shader only the texture coordinates of a mesh, so the effect
is a color filter), and a lit frame creates the same two `SKVertices` as a
vertex-lit frame. A frame is lit only when it has a GPU context, the request
resolves to `Shader` and the effect compiled; a compile failure is recorded
(`LightingFailure`) and the renderer shades per vertex from then on. The
software backend's renderer is never asked for lighting. The lighting works
with or without `UsePageCurl()`, on any GPU view.

Settling is driven by an internal frame clock (`IFrameClock`, plan item R2)
that runs only between the start of a settle and its end, cancellation or
handler teardown; an idle view runs no loop. `FrameClock.CreateDefault` picks
a display-synchronized clock per platform: a `CADisplayLink` on iOS and Mac
Catalyst (with `PreferredFrameRateRange`), the UI thread's `Choreographer` on
Android and `CompositionTarget.Rendering` on Windows. The neutral target keeps
the 16 ms dispatcher timer, which the internal switch
`FrameClock.UseDisplayClockByDefault = false` restores everywhere. Each run
creates its own native source (link, frame callback or event handler) and a
session token; a native callback with a stale token ends its source instead
of reaching the view, so a stopped run cannot advance a new one. `Start`,
`Stop` and `Dispose` are thread-safe: run state is guarded by a lock, native
work is marshalled to the UI thread, and the view's frame callback runs
outside the lock so completion handlers may stop or start runs. Display frames
pass through `FramePacer`, which keeps delivered frames on vsync and caps
their average rate (every other frame at 120 Hz, two of three at 90 Hz) and
does not burst after a stall. The cap is 60 frames per second, today's rate,
or 120 for a view with the public opt-in `PageTurnView.PreferHighRefreshRate`.
The view sets the clock's cap from that property each time a run starts, so a
change applies from the next animation on the same clock; a run keeps the cap
it started with, and the dispatcher timer ignores the cap. The property's
default comes from the internal `FrameClock.HighRefreshRateByDefault`
(false; the maintainer kept it after R2's device checks). Physics are
unchanged: each tick samples `AnimationTimestampProvider` and passes the
elapsed time to `PageTurnController.Tick`, as the timer did.

Render backends (plan item R4) are chosen by a handler, not by the view.
`PageTurnView` remains an `SKGLView`, and an app that only calls
`UseSkiaSharp()` keeps SkiaSharp's `SKGLViewHandler` exactly as before. The
optional `UsePageCurl()` builder extension registers the internal
`PageTurnViewHandler` for `PageTurnView` (and so for the renderers inside
`PageCurlView` and `PageSpreadView`). Its native view is a plain container
(`UIView`, `FrameLayout`, `Grid`) that hosts one surface at a time: SkiaSharp's
own `SKGLView` or `SKCanvasView` handler on an inner element that is not part
of the MAUI tree, so touch handling and pixel scaling remain SkiaSharp's.
GPU frames arrive as the view's own `PaintSurface`; raster frames raise the
same event with a raster surface whose context and render target are null.
Touches go to the view's touch handler (one gesture and completion path), and
`InvalidateSurface`, touch, pixel-scaling and render-loop settings follow to
the hosted surface. The public `PageTurnView.RenderBackend` (`Auto`, `Gpu`,
`Software`) selects the surface and the read-only, bindable
`ActiveRenderBackend` reports it. `Auto` hosts the GPU surface and switches
once per handler connection to the raster canvas when the GPU surface cannot
be created, paints without a GPU context, or has not painted 3 s after it was
shown (in a window, not hidden or transparent, with a size); the switch is
dispatched to the UI thread, never made inside the surface's own draw.
`Gpu` never falls back. Switching creates the new surface before releasing the
old one, so a forced backend that cannot be created leaves the current one.
On the software backend the view draws with `PageSoftwareRenderer`: a
`PageCurlRenderer` with adaptive meshes (also for pinned corners, which R4
measured no slower than the grid at the motion scale), no mipmaps and no
texture uploads. While a turn is in motion it draws at half resolution into an
owned raster surface and replicates each pixel two by two; idle frames are
drawn at full resolution. Bilinear upscaling cost more on the CPU than the
smaller frame saved. The owned surface is released on teardown and when the
view returns to the GPU; caller images are never disposed.

The GPU surface's graphics API (plan item R5) is a separate, additive
selection: `PageTurnView.GpuApi` (`Auto`, `OpenGL`, `Metal`), read by the same
handler while the view draws on the GPU. `Auto` resolves to `OpenGL`, which
means SkiaSharp's own GPU view through its `SKGLView` handler (on Mac Catalyst
SkiaSharp's view already draws with Metal). `Metal` makes the handler host
SkiaSharp's `SKMetalView` directly on iOS and Mac Catalyst
(`PageMetalSurface`); other platforms keep SkiaSharp's view. The Metal view
draws on demand (`Paused` with `EnableSetNeedsDisplay`): every invalidation,
including each tick of the display-synchronized clock while a turn settles,
marks it for the next display pass, so idle views run no loop;
`HasRenderLoop` maps to MTKView's own loop. Its frames and touches take the
paths of SkiaSharp's MAUI views (the same event arguments, `IgnorePixelScaling`
on a scaled canvas, touches in pixels, unhandled presses ignored); the touch
recognizer re-implements SkiaSharp's internal Apple touch handler. The view
creates and owns its `GRContext`, as SkiaSharp's Metal view does. Changing
`GpuApi` at runtime replaces the surface like a backend change. `Auto`'s
fallback triggers and the watchdog cover the Metal surface, a GPU failure on
either API ends on the raster canvas for that connection, and a forced `Gpu`
backend throws when the Metal view cannot be created. The internal
`PageTurnViewHandler.AutoGpuApi` (default `OpenGL`) is the switch for plan
item R6; the native fixture sets it to run every view on Metal.

Plan item R6 (Metal as the Apple default) is that switch: the constant
`PageTurnViewHandler.DefaultAutoGpuApi`, which stays `OpenGL` (the
maintainer kept it after the device checks, 2026-12-08; `AutoGpuApi` is the
value in use; tests and the fixture set it). With it at `Metal`, `Auto` resolves to the Metal surface on
iOS and Mac Catalyst and to SkiaSharp's view elsewhere, and a Metal surface
that `Auto` chose fails over to SkiaSharp's own GPU view before the CPU: on
creation failure (under the `Auto` and `Gpu` backends), on a frame without a
GPU context (dispatched to the UI thread like any GPU failure) and on the
first-paint watchdog. The replacement gets its own first-paint watch, only
its failure gives up the GPU, and the failover lasts for the handler
connection. Under a forced `Gpu`, a property change that can create neither
view throws and keeps the current surface; a failure reported by a frame
records itself and keeps the failed surface, since nothing can be thrown to a
caller there. A Metal surface the app asked for (`GpuApi = Metal`) fails like
any GPU surface, and `GpuApi = OpenGL` is the opt-back to SkiaSharp's view
with the CPU fallback kept. The 1.5 s
surface-recovery retry stays for Metal: `SKMetalView` also skips a draw when
no drawable is available, the retry costs one idle frame, and its removal
needs device evidence.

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
