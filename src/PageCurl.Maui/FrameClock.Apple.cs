using System.Diagnostics;
using CoreAnimation;
using Foundation;
using Microsoft.Maui.Dispatching;

namespace PageCurl.Maui;

/// <summary>
/// A <see cref="CADisplayLink"/> on the main run loop, one per run. The link asks
/// for at most the run's <see cref="FrameClock.MaximumFramesPerSecond"/> through
/// <see cref="CADisplayLink.PreferredFrameRateRange"/>; the shared pacer enforces
/// the same cap if the system delivers more. iPhone apps also need
/// <c>CADisableMinimumFrameDurationOnPhone</c> in Info.plist to go above 60.
/// </summary>
internal sealed class DisplayLinkFrameClock : FrameClock
{
    private readonly IDispatcher _dispatcher;

    // Touched only on the UI thread.
    private CADisplayLink? _link;
    private object? _linkSession;

    public DisplayLinkFrameClock(IDispatcher dispatcher, int maximumFramesPerSecond)
        : base(maximumFramesPerSecond)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public override string Name => "display-link";

    /// <summary>The active link, for the native fixture. UI thread only.</summary>
    internal CADisplayLink? ActiveLink => _link;

    internal static CAFrameRateRange FrameRateRangeFor(int maximumFramesPerSecond) =>
        maximumFramesPerSecond > DefaultMaximumFramesPerSecond
            // Apple's guidance for ProMotion: a floor that still reads as smooth.
            ? CAFrameRateRange.Create(80, maximumFramesPerSecond, maximumFramesPerSecond)
            : CAFrameRateRange.Create(
                DefaultMaximumFramesPerSecond,
                DefaultMaximumFramesPerSecond,
                DefaultMaximumFramesPerSecond);

    protected override void Begin(object session) =>
        RunOnUiThread(_dispatcher, () =>
        {
            if (!IsCurrent(session)) return;
            Invalidate();
            var link = CADisplayLink.Create(() => OnLinkFrame(session));
            link.PreferredFrameRateRange = FrameRateRangeFor(MaximumFramesPerSecondOf(session));
            link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
            _link = link;
            _linkSession = session;
        });

    protected override void End(object session) =>
        RunOnUiThread(_dispatcher, () =>
        {
            if (ReferenceEquals(_linkSession, session)) Invalidate();
        });

    private void OnLinkFrame(object session)
    {
        var link = _link;
        if (link is null || !ReferenceEquals(_linkSession, session)) return;

        var timestamp = (long)(link.Timestamp * Stopwatch.Frequency);
        if (!OnFrame(session, timestamp) && ReferenceEquals(_linkSession, session))
        {
            Invalidate();
        }
    }

    private void Invalidate()
    {
        var link = _link;
        _link = null;
        _linkSession = null;
        // Invalidate releases the link from the run loop. It is not disposed
        // here because this may run inside the link's own callback.
        link?.Invalidate();
    }
}
