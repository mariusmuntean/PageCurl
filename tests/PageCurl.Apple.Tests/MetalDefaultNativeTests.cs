using Microsoft.Maui.Controls;
using PageCurl.Demo;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using UIKit;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

/// <summary>
/// Plan item R6 on Mac Catalyst: Metal as the Apple default behind the internal
/// switch <c>PageTurnViewHandler.DefaultAutoGpuApi</c>, which stays OpenGL until
/// device evidence opens the gate. The check sets the switch in use to Metal
/// for its own views (it already is with <c>PAGECURL_FIXTURE_METAL=1</c>).
/// </summary>
internal static class MetalDefaultNativeTests
{
    public static async Task RunAsync(Window window, List<string> results)
    {
        await Auto_metal_opts_back_and_fails_over_to_skiasharp_view(window, results);
        Demo_compares_gpu_views_explicitly(results);
    }

    private static async Task Auto_metal_opts_back_and_fails_over_to_skiasharp_view(Window window, List<string> results)
    {
        using var front = CreatePage(SKColors.SeaGreen);
        var previous = PageTurnViewHandler.AutoGpuApi;
        PageTurnViewHandler.AutoGpuApi = PageGpuApi.Metal;
        var host = new Grid
        {
            WidthRequest = 300,
            HeightRequest = 400,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
        };
        window.Page = new ContentPage { Content = host };
        var view = new PageTurnView { FrontImage = front };
        var failing = new PageTurnView { FrontImage = front };
        var metalFrames = 0;
        var gpuFrames = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, e) =>
        {
            if (e.Surface.Context is not GRContext context) return;
            gpuFrames++;
            if (context.Backend == GRBackend.Metal) metalFrames++;
        };
        var failingFrames = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onFailingPaint = (_, e) => { if (e.Surface.Context is GRContext) failingFrames++; };
        view.PaintSurface += onPaint;
        failing.PaintSurface += onFailingPaint;
        try
        {
            await WaitUntilAsync(() => host.Handler?.MauiContext is not null && host.Width > 0);

            // Auto: the PageCurl Metal surface.
            var handler = Attach(host, view);
            await WaitUntilAsync(() => metalFrames > 0);
            Require(view.GpuApi == PageGpuApi.Auto && handler.Surface is PageMetalSurface && handler.SurfaceGpuApi == PageGpuApi.Metal
                    && view.ActiveRenderBackend == PageRenderBackend.Gpu && view.RenderBackendFailure is null,
                $"Auto hosts {handler.Surface?.GetType().Name} for {handler.SurfaceGpuApi} with the R6 switch on.");

            // The release note's opt-back: SkiaSharp's own GPU view paints.
            view.GpuApi = PageGpuApi.OpenGL;
            var container = (UIView)handler.PlatformView;
            Require(handler.Surface is MauiRenderSurface && handler.SurfaceGpuApi == PageGpuApi.OpenGL
                    && container.Subviews.Length == 1 && container.Subviews[0] is SkiaSharp.Views.iOS.SKMetalView,
                $"OpenGL did not restore SkiaSharp's GPU view: {handler.Surface?.GetType().Name}.");
            var before = gpuFrames;
            await WaitUntilAsync(() => gpuFrames > before);
            results.Add("PASS R6 with the switch on, Auto hosts the Metal surface and GpuApi = OpenGL opts back to SkiaSharp's view");

            // Auto's Metal surface cannot be created: SkiaSharp's view, still on the GPU.
            var failingHandler = new PageTurnViewHandler
            {
                SurfaceFactory = (backend, surfaceHost, context, owner) =>
                    backend == PageRenderBackend.Gpu && surfaceHost.GpuApi == PageGpuApi.Metal
                        ? throw new InvalidOperationException("Simulated: no Metal device.")
                        : MauiRenderSurface.Create(backend, surfaceHost, context, owner),
            };
            failingHandler.SetMauiContext(host.Handler!.MauiContext!);
            failing.Handler = failingHandler;
            host.Children.Add(failing);
            Require(ReferenceEquals(failing.Handler, failingHandler), "The layout replaced the PageCurl handler.");
            await WaitUntilAsync(() => failingFrames > 0);
            Require(failingHandler.Surface is MauiRenderSurface && failingHandler.SurfaceGpuApi == PageGpuApi.OpenGL
                    && failingHandler.AutoMetalFailed && !failingHandler.GpuFailed
                    && failing.ActiveRenderBackend == PageRenderBackend.Gpu
                    && failing.RenderBackendFailure?.Contains("Simulated: no Metal device.", StringComparison.Ordinal) == true,
                $"Auto did not fail over to SkiaSharp's view: {failingHandler.Surface?.GetType().Name}, {failing.ActiveRenderBackend}, {failing.RenderBackendFailure}.");
            results.Add("PASS R6 Auto's Metal surface that cannot be created fails over to SkiaSharp's GPU view, not the CPU");
        }
        finally
        {
            PageTurnViewHandler.AutoGpuApi = previous;
            view.PaintSurface -= onPaint;
            failing.PaintSurface -= onFailingPaint;
            host.Children.Clear();
            window.Page = new ContentPage();
            view.Handler?.DisconnectHandler();
            failing.Handler?.DisconnectHandler();
        }

        Require(view.Handler is null && failing.Handler is null, "A view kept its handler.");
        Require(front.Handle != IntPtr.Zero, "Teardown disposed a caller image.");
    }

    // The demo's "Metal drawing" switch chooses both GPU views explicitly, so
    // its comparison holds whatever Auto resolves to; hiding the overlay
    // returns every scene to Auto. No window is needed for the requests.
    private static void Demo_compares_gpu_views_explicitly(List<string> results)
    {
        var page = new MainPage();
        var overlay = page.FindByName<Switch>("PerformanceSwitch");
        var metal = page.FindByName<Switch>("MetalRenderingSwitch");
        // D1: scene views are created on first open; open them before the lookups.
        foreach (var scene in new[] { "Spread", "Content", "Single" }) Click(page, scene + "SceneButton");
        var renderers = new[]
        {
            page.FindByName<PageTurnView>("SinglePageView"),
            page.FindByName<PageSpreadView>("SpreadPageView").Overlay,
            page.FindByName<PageCurlView>("ContentPageView").Renderer,
        };
        string Apis() => string.Join(",", renderers.Select(renderer => renderer.GpuApi));
        Require(Apis() == "Auto,Auto,Auto", $"The demo starts with {Apis()}.");
        overlay.IsToggled = true;
        Require(page.FindByName<Grid>("MetalRenderingOption").IsVisible && Apis() == "Auto,Auto,Auto",
            $"Showing the overlay changed the GPU views to {Apis()}.");
        metal.IsToggled = true;
        Require(Apis() == "Metal,Metal,Metal", $"Metal drawing on requested {Apis()}.");
        metal.IsToggled = false;
        Require(Apis() == "OpenGL,OpenGL,OpenGL", $"Metal drawing off requested {Apis()}.");
        overlay.IsToggled = false;
        Require(Apis() == "Auto,Auto,Auto", $"Hiding the overlay left {Apis()}.");
        overlay.IsToggled = true;
        metal.IsToggled = true;
        overlay.IsToggled = false;
        Require(!metal.IsToggled && Apis() == "Auto,Auto,Auto", $"Hiding the overlay with Metal on left {Apis()}.");
        results.Add("PASS R6 demo Metal drawing chooses Metal or OpenGL explicitly while the overlay shows and Auto otherwise");
    }

    // What UsePageCurl() registers, attached with the layout's own context so
    // the layout reuses it instead of creating SkiaSharp's handler.
    private static PageTurnViewHandler Attach(Grid host, PageTurnView view)
    {
        var handler = new PageTurnViewHandler();
        handler.SetMauiContext(host.Handler!.MauiContext!);
        view.Handler = handler;
        host.Children.Add(view);
        Require(ReferenceEquals(view.Handler, handler), "The layout replaced the PageCurl handler.");
        return handler;
    }

    private static SKImage CreatePage(SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(300, 400));
        surface.Canvas.Clear(color);
        return surface.Snapshot();
    }
}
