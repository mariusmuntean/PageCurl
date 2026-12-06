using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using PageCurl.Core;
using PageCurl.Maui;
using SkiaSharp.Views.Maui.Controls.Hosting;

namespace PageCurl.Package.Windows.Tests;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp() => MauiApp.CreateBuilder()
        .UseMauiApp<ConsumerApp>()
        .UseSkiaSharp()
        .Build();

    // The optional PageCurl handler and its backend selection, compiled
    // against the Windows package assets.
    public static MauiApp CreatePageCurlHandlerApp() => MauiApp.CreateBuilder()
        .UseMauiApp<ConsumerApp>()
        .UseSkiaSharp()
        .UsePageCurl()
        .Build();

    public static PageRenderBackend SelectSoftware(PageTurnView view)
    {
        view.RenderBackend = PageRenderBackend.Software;
        return view.ActiveRenderBackend;
    }

    // Windows has no Metal surface; the request compiles and keeps the GL view.
    public static PageGpuApi SelectMetal(PageTurnView view)
    {
        view.GpuApi = PageGpuApi.Metal;
        return view.GpuApi;
    }

    // Shader lighting (plan item R7) compiles against the Windows assets too.
    public static PageLightingQuality SelectShaderLighting(PageTurnView view)
    {
        view.LightingQuality = PageLightingQuality.Shader;
        return view.ActiveLightingQuality;
    }
}

public sealed class ConsumerApp : Application
{
    protected override Window CreateWindow(IActivationState? activationState) => new(new ContentPage
    {
        Content = new PageCurlView
        {
            LockedAnchor = PageAnchor.TopLeft,
            FrontContent = new Label { Text = "Windows package consumer" },
        },
    });
}
