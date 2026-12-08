namespace PageCurl.Maui;

/// <summary>
/// The graphics API of the GPU surface that the PageCurl handler hosts while a
/// <see cref="PageTurnView"/> draws on the GPU. The selection takes effect only
/// when the app registers the PageCurl handler with
/// <see cref="PageCurlAppBuilderExtensions.UsePageCurl"/>; without it the view
/// always uses SkiaSharp's own <c>SKGLView</c> handler.
/// </summary>
public enum PageGpuApi
{
    /// <summary>
    /// The library's choice. Currently <see cref="OpenGL"/> on every platform.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// SkiaSharp's own GPU view (its <c>SKGLView</c> handler): OpenGL ES on iOS
    /// and Android, OpenGL ES through ANGLE on Windows. Mac Catalyst has no
    /// OpenGL; SkiaSharp's view there draws with Metal.
    /// </summary>
    OpenGL = 1,

    /// <summary>
    /// SkiaSharp's <c>SKMetalView</c>, hosted by the PageCurl handler on iOS and
    /// Mac Catalyst. It draws on demand and, while a turn settles, once per
    /// display frame. Other platforms use <see cref="OpenGL"/>.
    /// </summary>
    Metal = 2,
}
