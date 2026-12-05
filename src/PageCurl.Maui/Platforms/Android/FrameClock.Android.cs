using System.Diagnostics;
using Android.Views;
using Microsoft.Maui.Dispatching;

namespace PageCurl.Maui;

/// <summary>
/// Frame callbacks from the UI thread's <see cref="Choreographer"/>, one callback
/// object per run. Choreographer fires at the display refresh rate; the shared
/// pacer caps delivered frames at <see cref="FrameClock.MaximumFramesPerSecond"/>
/// while staying on vsync.
/// </summary>
internal sealed class ChoreographerFrameClock : FrameClock
{
    private readonly IDispatcher _dispatcher;

    // Touched only on the UI thread.
    private Choreographer? _choreographer;
    private FrameCallback? _callback;

    public ChoreographerFrameClock(IDispatcher dispatcher, int maximumFramesPerSecond)
        : base(maximumFramesPerSecond)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public override string Name => "choreographer";

    protected override void Begin(object session) =>
        RunOnUiThread(_dispatcher, () =>
        {
            if (!IsCurrent(session)) return;
            Remove();
            // Choreographer is per looper thread; this runs on the UI thread.
            var choreographer = _choreographer ??= Choreographer.Instance;
            if (choreographer is null) return;
            var callback = new FrameCallback(this, session);
            _callback = callback;
            choreographer.PostFrameCallback(callback);
        });

    protected override void End(object session) =>
        RunOnUiThread(_dispatcher, () =>
        {
            if (_callback is { } callback && ReferenceEquals(callback.Session, session)) Remove();
        });

    protected override void OnDisposed() =>
        RunOnUiThread(_dispatcher, () =>
        {
            Remove();
            _choreographer = null;
        });

    private void OnChoreographerFrame(FrameCallback callback, long frameTimeNanos)
    {
        if (!ReferenceEquals(_callback, callback)) return;

        var timestamp = (long)(frameTimeNanos * (Stopwatch.Frequency / 1_000_000_000d));
        if (OnFrame(callback.Session, timestamp))
        {
            // A frame callback fires once; post it again for the next vsync.
            if (ReferenceEquals(_callback, callback)) _choreographer?.PostFrameCallback(callback);
        }
        else if (ReferenceEquals(_callback, callback))
        {
            // Not posted again. Callbacks are not disposed here or in Remove:
            // either may run inside the callback's own DoFrame.
            _callback = null;
        }
    }

    private void Remove()
    {
        var callback = _callback;
        _callback = null;
        if (callback is null) return;
        _choreographer?.RemoveFrameCallback(callback);
    }

    private sealed class FrameCallback(ChoreographerFrameClock owner, object session)
        : Java.Lang.Object, Choreographer.IFrameCallback
    {
        public object Session { get; } = session;

        public void DoFrame(long frameTimeNanos) => owner.OnChoreographerFrame(this, frameTimeNanos);
    }
}
