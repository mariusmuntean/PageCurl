# Platform support

PageCurl uses .NET 10, MAUI 10 and SkiaSharp.Views.Maui.Controls 4.150.1.

| Target | Minimum | Validation scope |
| --- | --- | --- |
| Core and neutral MAUI | .NET 10 | Deterministic tests and isolated package consumer |
| Android | API 24 | Hosted Release build; recorded emulator launch |
| iOS | iOS 17 | Hosted simulator build; recorded simulator launch |
| Mac Catalyst | macOS 14 / Catalyst 17 | Hosted build and native rendering/lifecycle assertions; recorded pointer interaction |
| Windows | Windows 10.0.17763 | Hosted Release demo build and native package checks; runtime validation still required |

Minimum OS values come from the projects. A compile target such as
`net10.0-windows10.0.19041.0` is not the minimum runtime OS version.

## Frame pacing

Turns settle on the display's own clock (display link, Choreographer or
CompositionTarget) at up to 60 frames per second, and no loop runs while the
page is idle. To let a view follow 90 and 120 Hz screens, set
`PreferHighRefreshRate` to `true` on the `PageTurnView` (or on
`PageCurlView.Renderer` and `PageSpreadView.Overlay`). Turns then run at up to
120 frames per second, which uses more battery; 60 Hz screens are unaffected,
and a change applies from the next turn.

```csharp
var view = new PageTurnView { PreferHighRefreshRate = true };
```

iPhone apps must also set the `CADisableMinimumFrameDurationOnPhone`
Info.plist key to `true`; iOS keeps an app at 60 Hz without it. iPad and Mac
need no key. On Android, frames follow the display's current refresh rate.
The default stays at 60: after device measurements on iPhone and Android the
maintainer kept it, so 120 Hz is an opt-in.

## Rendering choices

Version 0.2.0 adds these choices. Their defaults draw as 0.1.2 did; the
library may change what `Auto` means once device measurements justify it,
so set an explicit value if you need a fixed behavior.

| Setting | `Auto` today | Other values |
| --- | --- | --- |
| `PageCurlOptions.Tessellation` | `Grid` (64 by 64 mesh) on GPU views; adaptive on CPU drawing | `Grid`, `Adaptive` (strips and wedges that follow the curl, about a twentieth of the vertices) |
| `PageTurnView.RenderBackend` (needs `UsePageCurl()`) | GPU, switching once to CPU drawing when the GPU view fails | `Gpu` (no fallback), `Software` (always CPU; turns in motion at half resolution) |
| `PageTurnView.GpuApi` (needs `UsePageCurl()`) | SkiaSharp's view: OpenGL ES on iOS, Metal on Mac Catalyst, OpenGL on Android, ANGLE on Windows | `OpenGL` (SkiaSharp's view), `Metal` (iOS and Mac Catalyst; ignored elsewhere) |
| `PageTurnView.LightingQuality` | `Vertex` (per-vertex shading) | `Shader` (GPU highlight and shadows; CPU drawing keeps per-vertex shading) |

`ActiveRenderBackend`, `ActiveTessellation` and `ActiveLightingQuality` report
what a view actually draws with. `PageCurlView.Renderer` and
`PageSpreadView.Overlay` expose the same properties. Adaptive meshes, Metal and
shader lighting have device numbers from an iPhone 17 Pro, an iPhone 12, a
Galaxy S24 and a Mac, but no mid-range Android phone, no iPhone with an A13 or
older chip and no Windows run; measure them on your own devices before
enabling them. See the
[0.2.0 release notes](https://github.com/mariusmuntean/PageCurl/blob/master/docs/releases/0.2.0.md).

## Before shipping your reader

Test on your supported hardware and OS versions. Measure frame pacing, memory
and texture lifetime during long reading sessions, particularly on low-end
Android and current iOS devices. Test VoiceOver/TalkBack, rotation, safe areas,
background/foreground transitions, reduced motion and video poster behavior.

Validate your app's signing, archives and store package independently. This
library's unsigned CI builds and neutral package consumer do not certify store
submission or hardware performance. Windows has passed its build gate, but has no recorded
Windows UI or snapshot-pixel certification yet.
