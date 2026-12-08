using System.Globalization;
using PageCurl.Core;
using PageCurl.Maui;
using SkiaSharp.Views.Maui;

namespace PageCurl.Demo;

/// <summary>
/// Reads the visible renderer's public performance counters for the demo
/// overlay. It only runs while the overlay is enabled; idle views keep no loop.
/// </summary>
internal sealed class PerformanceMonitor
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(250);
    private PageTurnView? _target;
    private PageMeshBuffer? _sampleBuffer;
    private PageAdaptiveMeshBuffer? _adaptiveSampleBuffer;
    private PageCurlOptions? _sampleOptions;
    private IDispatcherTimer? _timer;
    private double _worstFrameMilliseconds;
    private int _lastVertexCount;
    private bool _wasEnabled;

    public event EventHandler? Updated;

    public bool IsEnabled => _timer is not null;

    public PageTurnView? Target => _target;

    /// <summary>Worst paint since the last reset, in milliseconds.</summary>
    public double WorstFrameMilliseconds => _worstFrameMilliseconds;

    /// <summary>Vertices in the most recent sampled active mesh.</summary>
    public int LastVertexCount => _lastVertexCount;

    public int VertexCapacity => _target?.ActiveTessellation == PageMeshTessellation.Adaptive
        ? AdaptiveSampleBuffer.FrontVertices.Length
        : _sampleOptions is null ? 0 : GridSampleBuffer.FrontVertices.Length;

    // The mesh can change with the backend (the CPU path draws adaptive
    // meshes), so both sample buffers are created on demand.
    private PageMeshBuffer GridSampleBuffer => _sampleBuffer ??= new PageMeshBuffer(_sampleOptions!);

    private PageAdaptiveMeshBuffer AdaptiveSampleBuffer => _adaptiveSampleBuffer ??= new PageAdaptiveMeshBuffer();

    public void Start(IDispatcher dispatcher, PageTurnView target)
    {
        if (_timer is null)
        {
            _timer = dispatcher.CreateTimer();
            _timer.Interval = RefreshInterval;
            _timer.Tick += OnTick;
            _timer.Start();
        }

        Attach(target);
    }

    public void Stop()
    {
        Detach();
        if (_timer is null) return;
        _timer.Stop();
        _timer.Tick -= OnTick;
        _timer = null;
    }

    /// <summary>Follows the renderer of the newly visible scene.</summary>
    public void Attach(PageTurnView target)
    {
        if (_timer is null || ReferenceEquals(_target, target)) return;
        Detach();
        _target = target;
        _wasEnabled = target.PerformanceDiagnosticsEnabled;
        target.PerformanceDiagnosticsEnabled = true;
        target.PaintSurface += OnPaintSurface;
        if (!ReferenceEquals(_sampleOptions, target.Options))
        {
            _sampleOptions = target.Options;
            _sampleBuffer = null;
        }

        Reset();
    }

    public void Reset()
    {
        _target?.ResetPerformanceSnapshot();
        _worstFrameMilliseconds = 0;
        _lastVertexCount = 0;
        Updated?.Invoke(this, EventArgs.Empty);
    }

    public string Describe()
    {
        if (_target is null) return "No renderer";
        var snapshot = _target.PerformanceSnapshot;
        var options = _target.Options;
        var culture = CultureInfo.InvariantCulture;
        var vertices = _lastVertexCount == 0
            ? "flat when idle"
            : string.Format(culture, "{0:N0} of {1:N0}", _lastVertexCount, VertexCapacity);
        return string.Join(
            Environment.NewLine,
            string.Format(culture, "Frames painted: {0:N0}", snapshot.FrameCount),
            string.Format(culture, "Paint: {0:F1} ms last, {1:F1} avg, {2:F1} worst",
                snapshot.LastFrameMilliseconds, snapshot.AverageFrameMilliseconds, _worstFrameMilliseconds),
            string.Format(culture, "Max allocation per frame: {0:N0} B", snapshot.MaxFrameAllocatedBytes),
            DescribeBackend(_target.RenderBackend, _target.ActiveRenderBackend, _target.GpuApi),
            DescribeMesh(_target.ActiveTessellation, options),
            "Last active vertices: " + vertices,
            DescribeLighting(_target.LightingQuality, _target.ActiveLightingQuality),
            DescribeFrameRate(_target.PreferHighRefreshRate, DisplayMaximumFramesPerSecond(_target)));
    }

    /// <summary>The cap PageTurnView applies to turns: 120 with PreferHighRefreshRate, else 60.</summary>
    internal static int RequestedFrameRateCap(bool preferHighRefreshRate) => preferHighRefreshRate ? 120 : 60;

    // Plan item R2: the cap the view asks for, and the rate it can reach here,
    // which the screen (or, on iPhone, the missing Info.plist key) may lower.
    internal static string DescribeFrameRate(bool preferHighRefreshRate, int? displayMaximum)
    {
        var requested = RequestedFrameRateCap(preferHighRefreshRate);
        if (displayMaximum is not > 0) return string.Format(CultureInfo.InvariantCulture, "Frame cap: {0} fps requested", requested);
        return string.Format(CultureInfo.InvariantCulture, "Frame cap: {0} fps requested, {1} active ({2} Hz screen)",
            requested, Math.Min(requested, displayMaximum.Value), displayMaximum.Value);
    }

    // The highest rate the view's screen offers this app, or null where it is
    // not known. iOS keeps iPhone apps at 60 Hz without
    // CADisableMinimumFrameDurationOnPhone in Info.plist; Android reports the
    // display's current rate, which Choreographer follows.
    internal static int? DisplayMaximumFramesPerSecond(View view)
    {
#if IOS || MACCATALYST
        if (view.Handler?.PlatformView is not UIKit.UIView native || native.Window?.WindowScene?.Screen is not { } screen) return null;
        var maximum = (int)screen.MaximumFramesPerSecond;
        if (OperatingSystem.IsIOS() && !OperatingSystem.IsMacCatalyst()
            && UIKit.UIDevice.CurrentDevice.UserInterfaceIdiom == UIKit.UIUserInterfaceIdiom.Phone
            && !(Foundation.NSBundle.MainBundle.ObjectForInfoDictionary("CADisableMinimumFrameDurationOnPhone") is Foundation.NSNumber allowed && allowed.BoolValue))
        {
            maximum = Math.Min(maximum, 60);
        }

        return maximum > 0 ? maximum : null;
#elif ANDROID
        var rate = (view.Handler?.PlatformView as Android.Views.View)?.Display?.RefreshRate ?? 0;
        return rate > 0 ? (int)Math.Round(rate) : null;
#else
        return null;
#endif
    }

    /// <summary>Whether the PageCurl handler can host its Metal view: iOS and Mac Catalyst.</summary>
    internal static bool MetalAvailable => OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst();

    // The surface that draws the visible renderer. Without UsePageCurl() the
    // view is always SkiaSharp's GL view. A Metal request that cannot be met
    // falls back to the CPU (Auto) or throws (Gpu), so a GPU view with a
    // Metal request on Apple platforms is the Metal view.
    internal static string DescribeBackend(PageRenderBackend requested, PageRenderBackend active, PageGpuApi gpuApi) => active switch
    {
        PageRenderBackend.Software when requested == PageRenderBackend.Software => "Backend: CPU (SKCanvasView)",
        PageRenderBackend.Software => "Backend: CPU (SKCanvasView), GPU fallback",
        _ when gpuApi == PageGpuApi.Metal && MetalAvailable => "Backend: Metal (SKMetalView)",
        _ => "Backend: GL (SKGLView)",
    };

    // The mesh the renderer draws, after resolving PageMeshTessellation.Auto.
    internal static string DescribeMesh(PageMeshTessellation active, PageCurlOptions options)
    {
        var mesh = active == PageMeshTessellation.Adaptive
            ? "adaptive (strips and wedges)"
            : string.Format(CultureInfo.InvariantCulture, "grid {0}×{1}", options.MeshColumns, options.MeshRows);
        return options.Tessellation == PageMeshTessellation.Auto
            ? $"Mesh: {mesh}, auto"
            : $"Mesh: {mesh}";
    }

    // The lighting the renderer draws with. A shader request that cannot be
    // met (CPU backend, or an effect that did not compile) shades per vertex.
    internal static string DescribeLighting(PageLightingQuality requested, PageLightingQuality active) => active switch
    {
        PageLightingQuality.Shader => "Lighting: shader (GPU)",
        _ when requested == PageLightingQuality.Shader => "Lighting: per vertex, shader unavailable",
        _ when requested == PageLightingQuality.Auto => "Lighting: per vertex, auto",
        _ => "Lighting: per vertex",
    };

    private void Detach()
    {
        if (_target is null) return;
        _target.PaintSurface -= OnPaintSurface;
        _target.PerformanceDiagnosticsEnabled = _wasEnabled;
        _target = null;
    }

    // Runs after the renderer's own paint handler, so the snapshot already
    // holds this frame's duration.
    private void OnPaintSurface(object? sender, SKPaintGLSurfaceEventArgs e)
    {
        if (_target is null) return;
        _worstFrameMilliseconds = Math.Max(_worstFrameMilliseconds, _target.PerformanceSnapshot.LastFrameMilliseconds);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        SampleVertexCount();
        Updated?.Invoke(this, EventArgs.Empty);
    }

    // Rebuilds the current pose into a separate buffer outside the measured
    // paint; the renderer's own mesh is internal.
    private void SampleVertexCount()
    {
        if (_target is null) return;
        var controller = _target.Controller;
        if (controller.Snapshot.State == PageTurnState.Idle) return;
        var size = _target.LastContentViewport.Size;
        if (size.X <= 0 || size.Y <= 0) return;
        var pose = controller.GetCurlPose(size);
        if (_target.ActiveTessellation == PageMeshTessellation.Adaptive)
        {
            var adaptive = AdaptiveSampleBuffer;
            PageCurlGeometry.BuildAdaptive(adaptive, size, pose, _target.Options);
            _lastVertexCount = adaptive.FrontVertexCount + adaptive.BackVertexCount;
        }
        else
        {
            var grid = GridSampleBuffer;
            PageCurlGeometry.Build(grid, size, pose, _target.Options);
            _lastVertexCount = grid.FrontVertexCount + grid.BackVertexCount;
        }
    }
}
