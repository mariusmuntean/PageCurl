# Platform notes

The repository pins .NET SDK 10.0.401 and the .NET 10 MAUI workload line.
`PageCurl.Maui` also exposes a neutral `net10.0` target for source-level checks.
Native demo targets are selected conditionally so a host does not evaluate
platforms it cannot build.

The Windows library accepts the consuming application's runtime identifier so
WinUI can find its PRI resources in the same runtime-specific output layout.
It does not hardcode an architecture; neutral and mobile targets keep their
normal SDK behavior. Windows CI restores and builds the unpackaged Release demo
with matching runtime and self-contained settings.

Use an explicit target framework for platform builds. On macOS, the installed
workload-enabled SDK may live outside the system-wide .NET root; inspect the
selected executable and workload list before diagnosing source. Android needs
the matching SDK platform and JDK. iOS and Mac Catalyst need the matching Xcode
and simulator/device runtimes. Windows validation needs a Windows host.

The project pins `SkiaSharp.Views.Maui.Controls` 4.150.1. Keep SkiaSharp and
MAUI on the same .NET major line when upgrading. Package restore success does
not prove that the native workload, signing, simulator, or device path works.

The rendering paragraphs below describe 0.2.0. The
[0.2.0 release notes](releases/0.2.0.md) list which paths are on by default,
which are opt-in, and why the gated defaults were kept after the device
checks on an iPhone 17 Pro, an iPhone 12, a Galaxy S24 and a Mac
([device record](validation/devices-2026-12/README.md)).

By default the control is drawn by SkiaSharp's `SKGLView` handler, whose
native view is a `GLKView`-based OpenGL ES view on iOS, an `SKMetalView` on
Mac Catalyst, an OpenGL texture view on Android and an ANGLE swap-chain panel
on Windows. Apps that also call `UsePageCurl()` get the PageCurl handler,
which hosts the same GPU view or SkiaSharp's raster `SKCanvasView` (selected by
`PageTurnView.RenderBackend`) inside a plain container view. With `Auto` it
switches to the raster view once when the GPU view cannot be created, paints
without a GPU context, or shows no frame within 3 s of being shown, for example
on emulators, virtual machines or remote sessions without a usable GPU. Raster
frames are drawn on the UI thread; turns in motion are drawn at half
resolution and idle pages at full resolution. Apple OpenGL deprecation, GPU
driver differences, large textures, high-DPI mesh cost, and device thermal
behavior remain platform risks that require measurement.

With the PageCurl handler, `PageTurnView.GpuApi = Metal` opts a view into
SkiaSharp's `SKMetalView` on iOS and Mac Catalyst instead of SkiaSharp's
default GPU view (plan item R5). On iOS this replaces the deprecated OpenGL ES
`GLKView`; on Mac Catalyst SkiaSharp's default view is already a Metal view,
and the difference is that the PageCurl handler hosts and drives the
`SKMetalView` itself. The Metal view draws on demand and, while a turn
settles, once per display-clock tick. Android and Windows ignore the request.
`Auto` keeps SkiaSharp's default view: the iPhone 17 Pro's numbers did not
justify making Metal the Apple default (plan item R6, kept 2026-12-08).

Plan item R6 implements that default behind an internal switch and keeps it
off: on the iPhone 17 Pro Metal was slower than GL (the maintainer kept the
default on 2026-12-08). If it is turned on,
`Auto` hosts the Metal view on iOS and Mac Catalyst for apps that call
`UsePageCurl()` (apps that do not are unaffected), and a Metal view that
`Auto` chose and that cannot be created, paints without a GPU context or shows
no frame within 3 s falls back first to SkiaSharp's default view and only then
to the CPU. To opt back to SkiaSharp's default view (the OpenGL ES `GLKView`
on iOS), set `GpuApi = PageGpuApi.OpenGL` on each `PageTurnView`, on
`PageCurlView.Renderer` and on `PageSpreadView.Overlay`; `Auto`'s CPU fallback
still applies. A view with `GpuApi = Metal` never falls back to GL: a Metal
failure goes to the CPU (`RenderBackend = Auto`) or throws (`Gpu`).

`PageTurnView.LightingQuality = Shader` (plan item R7) adds a GPU lighting
effect on every GPU view: SkiaSharp's GL view, the Metal view and the Windows
ANGLE view, with or without `UsePageCurl()`. It is not drawn by the CPU
backend. Only Mac Catalyst (Metal) has run it; its cost on phones, Android
GPUs and Windows is not measured, so `Auto` keeps per-vertex shading.

Turns settle on a display-synchronized clock: `CADisplayLink` on iOS and Mac
Catalyst, `Choreographer` on Android and `CompositionTarget.Rendering` on
Windows, created per turn and released when the turn settles or the handler
disconnects. By default the library caps settling at 60 frames per second on
every platform, as the previous 16 ms timer did. An app opts a view in to
higher rates with `PageTurnView.PreferHighRefreshRate = true` (for the
wrappers, on `PageCurlView.Renderer` or `PageSpreadView.Overlay`): turns then
follow the screen's refresh rate up to 120 frames per second, at the cost of
more battery and GPU time while pages move. 60 Hz screens are unaffected and
an idle view draws nothing either way. A change applies from the next turn or
settle animation on the same view; one already running keeps its rate. The
shipped default stays off (plan item R2; the maintainer kept it after the
device checks, 2026-12-08).

- **iOS and Mac Catalyst.** The display link asks for 80 to 120 fps
  (`PreferredFrameRateRange`, preferred 120) instead of a fixed 60. An iPhone
  app must also declare `CADisableMinimumFrameDurationOnPhone` (Boolean,
  `true`) in its Info.plist; without the key iOS limits the app's display
  links to 60 Hz and the property has no effect. iPad and Mac need no key. The
  key changes the app's whole frame-rate policy, so add it only when the app
  is ready to render at 120 Hz. Low Power Mode and thermal limits can still
  lower the rate.
- **Android.** `Choreographer` delivers frames at the display's current
  refresh rate and the pacer caps them at 120. The view does not request a
  display mode or frame-rate change, so a device whose screen is in a 60 Hz
  mode stays at 60.
- **Windows.** `CompositionTarget.Rendering` frames are capped at 120 the same
  way; not yet run on a high-refresh Windows display.

The iOS simulator can reject the first on-demand GL draw while its native
window is still becoming active. `PageTurnView` schedules one generation-
guarded retry after handler attachment. This recovers an idle page without a
permanent render loop or a callback that can outlive a disconnected handler.
The retry also runs for the Metal surface: `SKMetalView` skips a draw when
its layer has no drawable, the retry costs one idle frame, and only device
evidence can show that the Metal view never needs it.

The demo initializes CommunityToolkit `MediaElement` on iOS and Mac Catalyst,
and on Android API 26 or newer. Its local H.264 clip has a still image beneath
the native video layer so page snapshots and playback failures do not produce
an empty page. A turn shows the page's last snapshot, not the playing video.
On Mac Catalyst the snapshot taken when Video opens holds the clip's first
frame, and Refresh snapshot captures the playing frame before the first turn;
after a turn, captures kept the pre-turn frame for at least 3 s of playback.
iOS and Android captures of the video layer are not verified on a device (plan
item D2).

A physical iOS build requires the demo `ApplicationId` to match a development
provisioning profile from the selected Apple team. The repository uses
`de.marius.PageCurlDemo`; do not reuse an unrelated application's bundle ID or
profile. Rider and the .NET iOS targets can select an installed matching
profile automatically after Xcode has created or downloaded it.

Apple snapshots draw the view hierarchy once, directly into an explicit sRGB
bitmap context with 8-bit premultiplied BGRA channels whose memory the returned
`SKImage` wraps and frees when it is disposed (plan item R3). Core Graphics
converts grayscale, extended-range and Display P3 colors into that sRGB context
rather than reinterpreting them. Pixel size follows the scale of the format
UIKit picks for an image renderer of the same size. The previous three-pass
path (UIKit renderer, sRGB redraw, Skia copy) remains behind an internal switch;
it held a 16-bit-per-channel intermediate and two further copies per capture.
`afterScreenUpdates` stays `true` so pending layout and content changes are
captured. An internal resolution cap at the control's pixel size exists but is
off by default.

The demo Apple targets declare the MAUI scene configuration and use
`MauiUISceneDelegate`. The configuration name must match MAUI's default key;
otherwise a scene can open without creating the MAUI window. See the
[MAUI scene implementation](https://github.com/dotnet/maui/blob/10.0.20/src/Core/src/Platform/iOS/MauiUISceneDelegate.cs).

## Local builds in Rider and CI

The project pins SDK 10.0.401 and workload set 10.0.401.1 in `global.json`,
with MAUI 10.0.110 packages. This selects Apple SDK 27.0.10722, compatible with
Xcode 27.0. iOS and Mac Catalyst now require platform version 17 or later.
Mac Catalyst 17 corresponds to macOS 14. Keep Xcode's version check enabled.
See the [Microsoft release](https://github.com/dotnet/macios/releases/tag/dotnet-10.0.1xx-xcode27.0-10722).

In Rider's **Toolset and Build**, select the workload-enabled .NET CLI and
**Auto detected** MSBuild. On this machine that CLI is
`/Users/marius/.dotnet/dotnet`. Do not pin an older `MSBuild.dll` path separately;
`global.json` selects the SDK. Use Rider's normal demo project configurations
and choose the emulator, simulator, or Mac target from the toolbar. The
`PageCurl.Maui` project is a library and should not be a launch target.
The Mac app bundle name matches the assembly name so Rider finds it; its
visible title remains Page Curl Demo.

For Android, use JDK 21 and SDK platform 36. For iOS development, select an
available simulator. Physical devices must be unlocked and have Developer
Mode and the matching provisioning profile; a developer-disk-image error on a
locked phone is a deployment failure rather than a project build error.

GitHub uses the `xcode-27` arm64 image, explicitly selects Xcode 27.0, installs
the pinned workload set, and builds Android, the unsigned iOS simulator app,
and Mac Catalyst. It also runs the core and neutral adapter tests. That image
is currently a public preview; the workflow uses an explicit label rather
than relying on the moving `macos-latest` default. Runner image availability
is documented by [GitHub](https://github.com/actions/runner-images#available-images).
The Linux job evaluates only neutral .NET projects and disables the MAUI workload
resolver. This avoids requiring the pinned native workload set for Core and
package-consumer checks; native resolution stays enabled on macOS. The workflow
project checker uses standard Unix tools so it also runs on stock hosted images.
See [compatibility](compatibility.md) for completed hosted evidence.

After tests, terminate the apps and emulator processes started for verification,
shut down newly booted simulators, and remove temporary test files after retaining
concise validation evidence. Preserve unrelated user sessions.
