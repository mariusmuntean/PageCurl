using System.Numerics;
using PageCurl.Core;
using PageCurl.Maui;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;
using SkiaSharp.Views.Maui.Controls.Hosting;

// This consumer is copied outside the repo before restore. It must resolve
// Core transitively from the MAUI package, without any ProjectReference.
var options = new PageCurlOptions { PageChangeThreshold = .4f, FlickEnabled = false };
var controller = new PageTurnController(options);
var completed = 0;
controller.PageTurnCompleted += (_, args) => { if (args.Committed) completed++; };
if (!controller.BeginProgrammaticTurn(new Vector2(300, 400), PageTurnDirection.Forward, animate: false)
    || completed != 1 || controller.Snapshot.State != PageTurnState.Idle)
    throw new InvalidOperationException("Packaged controller did not complete its public command.");
var mesh = new PageMeshBuffer(options);
PageCurlGeometry.Build(mesh, new(300, 400), controller.GetCurlPose(new(300, 400)), options);
if (mesh.FrontVertexCount == 0 || mesh.BackVertexCount != 0)
    throw new InvalidOperationException("Packaged geometry did not produce an idle front page.");
Console.WriteLine($"PASS package consumer: {typeof(PageTurnView).Assembly.GetName().Name}, transitive Core, command and mesh");

// The optional PageCurl handler is registered only by UsePageCurl(); without it
// PageTurnView keeps SkiaSharp's SKGLView handler.
var without = ConsumerApi.HandlerTypeFor(usePageCurl: false);
var with = ConsumerApi.HandlerTypeFor(usePageCurl: true);
if (without?.Name != "SKGLViewHandler" || with?.Name != "PageTurnViewHandler" || with.Assembly != typeof(PageTurnView).Assembly)
    throw new InvalidOperationException($"Packaged handler registration: without UsePageCurl {without}, with {with}.");
// Views are not constructed here: the Linux lane has no native Skia library.
if (PageTurnView.RenderBackendProperty.DefaultValue is not PageRenderBackend.Auto
    || PageTurnView.ActiveRenderBackendProperty.DefaultValue is not PageRenderBackend.Gpu
    || !PageTurnView.ActiveRenderBackendProperty.IsReadOnly
    || PageTurnView.GpuApiProperty.DefaultValue is not PageGpuApi.Auto
    || PageTurnView.LightingQualityProperty.DefaultValue is not PageLightingQuality.Auto)
    throw new InvalidOperationException("Packaged render backend properties changed.");
Console.WriteLine($"PASS package consumer: {without.Name} without UsePageCurl, {with.Name} with it");

// Compile representative binding, refresh, event and command calls from the
// public consumer surface without requiring a native window in this check.
internal static class ConsumerApi
{
    public static MauiAppBuilder RegisterHandlers(MauiAppBuilder builder) => builder.UseSkiaSharp();

    public static MauiAppBuilder RegisterPageCurlHandler(MauiAppBuilder builder) => builder.UseSkiaSharp().UsePageCurl();

    public static Type? HandlerTypeFor(bool usePageCurl)
    {
        var builder = RegisterHandlers(MauiApp.CreateBuilder());
        if (usePageCurl) builder.UsePageCurl();
        using var app = builder.Build();
        var factory = (IMauiHandlersFactory?)app.Services.GetService(typeof(IMauiHandlersFactory));
        return factory?.GetHandlerType(typeof(PageTurnView));
    }

    public static void UseBackend(PageTurnView view, PageCurlView content, PageSpreadView spread)
    {
        view.RenderBackend = PageRenderBackend.Software;
        content.Renderer.RenderBackend = PageRenderBackend.Gpu;
        spread.Overlay.RenderBackend = PageRenderBackend.Auto;
        view.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PageTurnView.ActiveRenderBackend)) _ = view.ActiveRenderBackend;
        };
        _ = PageTurnView.RenderBackendProperty;
        _ = PageTurnView.ActiveRenderBackendProperty;
    }

    public static void UseGpuApi(PageTurnView view, PageCurlView content, PageSpreadView spread)
    {
        view.GpuApi = PageGpuApi.Metal;
        content.Renderer.GpuApi = PageGpuApi.OpenGL;
        spread.Overlay.GpuApi = PageGpuApi.Auto;
        _ = PageTurnView.GpuApiProperty;
    }

    public static PageLightingQuality UseLighting(PageTurnView view, PageCurlView content, PageSpreadView spread)
    {
        view.LightingQuality = PageLightingQuality.Shader;
        content.Renderer.LightingQuality = PageLightingQuality.Vertex;
        spread.Overlay.LightingQuality = PageLightingQuality.Auto;
        _ = PageTurnView.LightingQualityProperty;
        return view.ActiveLightingQuality;
    }

    public static Task UseContent(PageCurlView view, CancellationToken token)
    {
        view.LockedAnchor = PageAnchor.TopLeft;
        view.PageChangeThreshold = .4f;
        view.ReduceMotion = true;
        view.PageTurnCompleted += OnCompleted;
        view.TryTurn(PageTurnDirection.Backward);
        view.CancelInteraction();
        view.PageTurnCompleted -= OnCompleted;
        return view.RefreshSnapshotAsync(token);
    }

    public static Task UseSpread(PageSpreadView view, CancellationToken token)
    {
        view.BacksideMode = PageBacksideMode.CustomContent;
        if (view.CanTurnForward) view.TryTurnForward();
        if (view.CanTurnBackward) view.TryTurnBackward();
        view.CancelInteraction();
        return view.RefreshSnapshotAsync(token);
    }

    private static void OnCompleted(object? sender, PageTurnCompletedEventArgs args) { }
}
