using Microsoft.Maui.Hosting;

namespace PageCurl.Maui;

/// <summary>Registers the optional PageCurl handler with a MAUI app.</summary>
public static class PageCurlAppBuilderExtensions
{
    /// <summary>
    /// Registers the PageCurl handler for <see cref="PageTurnView"/> (and the
    /// renderers inside <see cref="PageCurlView"/> and <see cref="PageSpreadView"/>).
    /// It hosts a GPU surface or a CPU raster canvas as
    /// <see cref="PageTurnView.RenderBackend"/> selects, and falls back to the
    /// CPU once when the GPU surface fails. Call it in addition to
    /// <c>UseSkiaSharp()</c>. Apps that do not call it keep SkiaSharp's
    /// <c>SKGLView</c> handler and ignore <see cref="PageTurnView.RenderBackend"/>.
    /// </summary>
    public static MauiAppBuilder UsePageCurl(this MauiAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<PageTurnView, PageTurnViewHandler>());
        return builder;
    }
}
