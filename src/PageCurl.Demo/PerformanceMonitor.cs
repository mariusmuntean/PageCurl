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
        ? _adaptiveSampleBuffer?.FrontVertices.Length ?? 0
        : _sampleBuffer?.FrontVertices.Length ?? 0;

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
            var adaptive = target.ActiveTessellation == PageMeshTessellation.Adaptive;
            _sampleBuffer = adaptive ? null : new PageMeshBuffer(target.Options);
            _adaptiveSampleBuffer = adaptive ? new PageAdaptiveMeshBuffer() : null;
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
            "Backend: GL (SKGLView)",
            DescribeMesh(_target.ActiveTessellation, options),
            "Last active vertices: " + vertices);
    }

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
        if (_adaptiveSampleBuffer is not null)
        {
            PageCurlGeometry.BuildAdaptive(_adaptiveSampleBuffer, size, pose, _target.Options);
            _lastVertexCount = _adaptiveSampleBuffer.FrontVertexCount + _adaptiveSampleBuffer.BackVertexCount;
        }
        else if (_sampleBuffer is not null)
        {
            PageCurlGeometry.Build(_sampleBuffer, size, pose, _target.Options);
            _lastVertexCount = _sampleBuffer.FrontVertexCount + _sampleBuffer.BackVertexCount;
        }
    }
}
