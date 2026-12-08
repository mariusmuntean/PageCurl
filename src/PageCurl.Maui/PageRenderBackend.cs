namespace PageCurl.Maui;

/// <summary>
/// How a <see cref="PageTurnView"/> draws its frames. The selection takes
/// effect only when the app registers the PageCurl handler with
/// <see cref="PageCurlAppBuilderExtensions.UsePageCurl"/>; without it the view
/// always draws on the GPU through SkiaSharp's own <c>SKGLView</c> handler.
/// </summary>
public enum PageRenderBackend
{
    /// <summary>
    /// Draw on the GPU and switch once to <see cref="Software"/> when no GPU
    /// surface can be created or it does not paint.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Always draw on the GPU (the surface that <see cref="PageTurnView.GpuApi"/>
    /// selects), without a fallback.
    /// </summary>
    Gpu = 1,

    /// <summary>Always draw on the CPU into a raster canvas.</summary>
    Software = 2,
}
