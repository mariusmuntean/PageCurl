using PageCurl.Core;
using SkiaSharp;

namespace PageCurl.Maui;

/// <summary>
/// Draws frames for the software backend (plan item R4): a
/// <see cref="PageCurlRenderer"/> on a CPU raster canvas, with adaptive meshes,
/// no mipmaps and no texture uploads. While a turn is in motion it draws at a
/// reduced resolution into an owned raster surface and scales that up; idle
/// frames are drawn at full resolution. Page images stay caller-owned.
/// </summary>
internal sealed class PageSoftwareRenderer
{
    /// <summary>
    /// Linear scale of frames drawn while a turn is in motion. Rasterization
    /// cost falls with the square of the scale.
    /// </summary>
    internal const float MotionScaleDefault = 0.5f;

    /// <summary>
    /// The tessellation <see cref="PageMeshTessellation.Auto"/> resolves to on
    /// the software backend. Unlike the GPU default (<see cref="PageCurlRenderer.AutoTessellation"/>),
    /// this path is new, so it starts with adaptive meshes.
    /// </summary>
    internal const PageMeshTessellation AutoTessellation = PageMeshTessellation.Adaptive;

    // Nearest-neighbour replication: at half scale each low pixel becomes an
    // exact 2 by 2 block. A bilinear upscale costs more on the CPU rasterizer
    // than the pixels the low-resolution frame saves (measured in R4).
    private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest, SKMipmapMode.None);
    private static readonly SKSamplingOptions LinearSampling = new(SKFilterMode.Linear, SKMipmapMode.None);

    private SKSurface? _motionSurface;
    private SKCanvas? _motionCanvas;
    private SKPaint? _blitPaint;

    /// <summary>
    /// Whether pinned-corner (cone) turns keep the grid when
    /// <see cref="PageMeshTessellation.Auto"/> resolves to adaptive meshes on
    /// this backend. G4 measured cone wedges slower than the grid on the CPU
    /// rasterizer; R4 measures both on this path and picks the faster one.
    /// </summary>
    internal const bool GridForPinnedCornersByDefault = false;

    public PageSoftwareRenderer(PageCurlOptions options)
        : this(options, GridForPinnedCornersByDefault)
    {
    }

    /// <summary>
    /// As above; with <paramref name="gridForPinnedCorners"/>, an
    /// <see cref="PageMeshTessellation.Auto"/> option draws edge and spread
    /// turns with adaptive meshes and pinned corners with the grid (grid-sized
    /// Skia arrays). Explicit tessellation options are always honored.
    /// </summary>
    internal PageSoftwareRenderer(PageCurlOptions options, bool gridForPinnedCorners)
    {
        ArgumentNullException.ThrowIfNull(options);
        var requested = options.Tessellation;
        var resolved = requested == PageMeshTessellation.Auto ? AutoTessellation : requested;
        GridForPinnedCorners = resolved == PageMeshTessellation.Adaptive
            && requested == PageMeshTessellation.Auto
            && gridForPinnedCorners;
        Renderer = GridForPinnedCorners
            ? new PageCurlRenderer(options, useAdaptiveMesh: true, PageCurlGeometry.BuildAdaptive, coneAdaptiveBuilder: null)
            : new PageCurlRenderer(options, resolved);
        Renderer.UseMipmaps = false;
        Renderer.PreUploadTextures = false;
    }

    /// <summary>Whether pinned-corner turns draw the grid while other turns draw adaptive meshes.</summary>
    internal bool GridForPinnedCorners { get; }

    /// <summary>The renderer that draws each frame, for tests and diagnostics.</summary>
    internal PageCurlRenderer Renderer { get; }

    /// <summary>The resolved tessellation: <see cref="PageMeshTessellation.Grid"/> or <see cref="PageMeshTessellation.Adaptive"/>.</summary>
    internal PageMeshTessellation Tessellation => Renderer.Tessellation;

    /// <summary>Scale for frames of a turn in motion, in (0, 1]; 1 draws every frame at full resolution.</summary>
    internal float MotionScale { get; set; } = MotionScaleDefault;

    /// <summary>Comparison switch: upscale frames in motion bilinearly instead of by pixel replication.</summary>
    internal bool LinearUpscale { get; set; }

    /// <summary>The scale the last frame was drawn at: 1 for idle frames.</summary>
    internal float LastFrameScale { get; private set; } = 1;

    /// <summary>Pixel size of the owned reduced-resolution surface, or empty.</summary>
    internal SKSizeI MotionSurfaceSize => _motionSurface is null ? SKSizeI.Empty : new SKSizeI(_motionInfoWidth, _motionInfoHeight);

    private int _motionInfoWidth;
    private int _motionInfoHeight;

    /// <summary>
    /// Draws one frame onto <paramref name="canvas"/>, whose pixel size and
    /// format are <paramref name="info"/>.
    /// </summary>
    public void Render(SKCanvas canvas, SKImageInfo info, in PageCurlRenderFrame frame)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var scale = MotionScale;
        if (frame.Snapshot.State == PageTurnState.Idle
            || !(scale is > 0 and < 1)
            || info.Width <= 0
            || info.Height <= 0)
        {
            LastFrameScale = 1;
            Renderer.Render(canvas, null, in frame);
            return;
        }

        var lowCanvas = EnsureMotionSurface(info, scale);
        lowCanvas.Save();
        lowCanvas.Scale(scale);
        Renderer.Render(lowCanvas, null, in frame);
        lowCanvas.Restore();

        // The low surface replaces every destination pixel it covers (Src),
        // as the full-resolution path's Clear does.
        canvas.Save();
        canvas.Scale(1 / scale);
        _motionSurface!.Draw(canvas, 0, 0, LinearUpscale ? LinearSampling : NearestSampling, _blitPaint);
        canvas.Restore();
        LastFrameScale = scale;
    }

    public void EnsureResources()
    {
        Renderer.EnsureResources();
        _blitPaint ??= new SKPaint { BlendMode = SKBlendMode.Src };
    }

    /// <summary>Releases paints, shaders and the owned surface; never the caller's images.</summary>
    public void ReleaseResources()
    {
        Renderer.ReleaseResources();
        _blitPaint?.Dispose();
        _blitPaint = null;
        ReleaseMotionSurface();
    }

    private SKCanvas EnsureMotionSurface(SKImageInfo info, float scale)
    {
        EnsureResources();
        var width = Math.Max(1, (int)MathF.Ceiling(info.Width * scale));
        var height = Math.Max(1, (int)MathF.Ceiling(info.Height * scale));
        if (_motionSurface is not null && _motionInfoWidth == width && _motionInfoHeight == height)
        {
            return _motionCanvas!;
        }

        ReleaseMotionSurface();
        var colorType = info.ColorType == SKColorType.Unknown ? SKImageInfo.PlatformColorType : info.ColorType;
        _motionSurface = SKSurface.Create(new SKImageInfo(width, height, colorType, SKAlphaType.Premul, info.ColorSpace))
            ?? throw new InvalidOperationException($"Could not create a {width} by {height} raster surface.");
        _motionCanvas = _motionSurface.Canvas;
        _motionInfoWidth = width;
        _motionInfoHeight = height;
        return _motionCanvas;
    }

    private void ReleaseMotionSurface()
    {
        _motionCanvas = null;
        _motionSurface?.Dispose();
        _motionSurface = null;
        _motionInfoWidth = 0;
        _motionInfoHeight = 0;
    }
}
