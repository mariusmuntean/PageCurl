using System.Diagnostics;
using Microsoft.Maui.Dispatching;

namespace PageCurl.Maui;

/// <summary>
/// Drives the settle animation of one view. A clock runs only between
/// <see cref="Start"/> and the first of <see cref="Stop"/>, <see cref="IDisposable.Dispose"/>
/// or a frame callback returning <see langword="false"/>; an idle view runs no loop.
/// </summary>
/// <remarks>
/// <see cref="Start"/>, <see cref="Stop"/> and <see cref="IDisposable.Dispose"/> are
/// thread-safe. Frame callbacks run on the UI thread, one at a time. After
/// <see cref="Stop"/> or <see cref="IDisposable.Dispose"/> returns, no new callback
/// for the stopped run begins; a callback already running on another thread may finish.
/// </remarks>
internal interface IFrameClock : IDisposable
{
    /// <summary>A short name for diagnostics, such as <c>display-link</c>.</summary>
    string Name { get; }

    /// <summary>Whether a run is active.</summary>
    bool IsRunning { get; }

    /// <summary>
    /// Starts a run that calls <paramref name="onFrame"/> once per frame until it
    /// returns <see langword="false"/>. Returns <see langword="false"/> when a run is
    /// already active or the clock is disposed.
    /// </summary>
    bool Start(Func<bool> onFrame);

    /// <summary>Ends the active run, if any.</summary>
    void Stop();
}

/// <summary>
/// Shared run bookkeeping for frame clocks. Each run gets a session token; native
/// callbacks pass their token back, and a callback whose token is no longer current
/// ends its native source instead of calling the view. All native work happens in
/// <see cref="Begin"/>, <see cref="End"/> and the native callbacks.
/// </summary>
internal abstract class FrameClock : IFrameClock
{
    /// <summary>
    /// The frame-rate cap used when <see cref="HighRefreshRateByDefault"/> is
    /// <see langword="false"/>: the rate of the dispatcher timer the clocks replace.
    /// </summary>
    internal const int DefaultMaximumFramesPerSecond = 60;

    /// <summary>The frame-rate cap used when high refresh rates are allowed.</summary>
    internal const int HighRefreshMaximumFramesPerSecond = 120;

    /// <summary>
    /// Internal switch: use the display-synchronized clock of the platform (display
    /// link, Choreographer, CompositionTarget.Rendering). <see langword="false"/>
    /// restores the 16 ms dispatcher timer everywhere.
    /// </summary>
    internal static bool UseDisplayClockByDefault { get; set; } = true;

    /// <summary>
    /// Internal switch, gated on device evidence (plan item R2): allow settling above
    /// 60 frames per second on high-refresh displays. Off by default, so every clock
    /// keeps today's 60 frames per second cap.
    /// </summary>
    internal static bool HighRefreshRateByDefault { get; set; }

    private readonly object _gate = new();
    private Session? _session;
    private bool _disposed;

    protected FrameClock(int maximumFramesPerSecond)
    {
        MaximumFramesPerSecond = maximumFramesPerSecond;
    }

    public abstract string Name { get; }

    /// <summary>The cap applied to display frames; 0 or less disables pacing.</summary>
    public int MaximumFramesPerSecond { get; }

    public bool IsRunning
    {
        get
        {
            lock (_gate) return _session is not null;
        }
    }

    internal bool IsDisposed
    {
        get
        {
            lock (_gate) return _disposed;
        }
    }

    /// <summary>The token of the active run, for tests and native callbacks.</summary>
    internal object? CurrentSession
    {
        get
        {
            lock (_gate) return _session;
        }
    }

    internal static int MaximumFramesPerSecondForDefaults =>
        HighRefreshRateByDefault ? HighRefreshMaximumFramesPerSecond : DefaultMaximumFramesPerSecond;

    /// <summary>
    /// Creates the clock a view uses on this platform. Falls back to the dispatcher
    /// timer on the neutral target, when <see cref="UseDisplayClockByDefault"/> is off,
    /// or when the platform clock is unavailable.
    /// </summary>
    internal static IFrameClock CreateDefault(IDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (UseDisplayClockByDefault)
        {
#if IOS || MACCATALYST
            return new DisplayLinkFrameClock(dispatcher, MaximumFramesPerSecondForDefaults);
#elif ANDROID
            return new ChoreographerFrameClock(dispatcher, MaximumFramesPerSecondForDefaults);
#elif WINDOWS
            return new CompositionTargetFrameClock(dispatcher, MaximumFramesPerSecondForDefaults);
#endif
        }

        return new DispatcherFrameClock(dispatcher);
    }

    public bool Start(Func<bool> onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        Session session;
        lock (_gate)
        {
            if (_disposed || _session is not null) return false;
            session = new Session(onFrame, MaximumFramesPerSecond);
            _session = session;
        }

        // Begin outside the lock: a native source may marshal to the UI thread.
        // A Stop that races this Begin ends the session first; the native source
        // then sees a stale token on its first callback and ends itself.
        Begin(session);
        return true;
    }

    public void Stop()
    {
        Session? session;
        lock (_gate)
        {
            session = _session;
            _session = null;
        }

        if (session is not null) End(session);
    }

    public void Dispose()
    {
        Session? session;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            session = _session;
            _session = null;
        }

        if (session is not null) End(session);
        OnDisposed();
    }

    /// <summary>Whether <paramref name="session"/> is the active run.</summary>
    protected bool IsCurrent(object session)
    {
        lock (_gate) return ReferenceEquals(_session, session);
    }

    /// <summary>
    /// Called by a native source for each frame of <paramref name="session"/>, on the
    /// UI thread. <paramref name="frameTimestamp"/> is the display timestamp in
    /// <see cref="Stopwatch"/> ticks, or <see langword="null"/> when the source is not
    /// display-paced. Returns <see langword="false"/> when the native source must stop
    /// delivering frames for this session.
    /// </summary>
    protected bool OnFrame(object session, long? frameTimestamp)
    {
        var run = (Session)session;
        lock (_gate)
        {
            if (!ReferenceEquals(_session, run)) return false;
            if (frameTimestamp is { } timestamp && !run.Pacer.ShouldDeliver(timestamp, Stopwatch.Frequency))
            {
                // Skipped display frame: keep the native source running.
                return true;
            }
        }

        // The view runs outside the lock so its handlers may start or stop runs.
        var active = run.OnFrame();
        lock (_gate)
        {
            if (!ReferenceEquals(_session, run)) return false;
            if (active) return true;
            _session = null;
            return false;
        }
    }

    /// <summary>Starts native frame delivery for <paramref name="session"/>.</summary>
    protected abstract void Begin(object session);

    /// <summary>
    /// Ends native frame delivery for <paramref name="session"/>, which is no longer
    /// current. Must be idempotent; the native source may already have ended itself.
    /// </summary>
    protected abstract void End(object session);

    /// <summary>Releases clock-wide native resources after the last run ended.</summary>
    protected virtual void OnDisposed()
    {
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread, inline when already there.</summary>
    protected static void RunOnUiThread(IDispatcher dispatcher, Action action)
    {
        if (dispatcher.IsDispatchRequired)
        {
            dispatcher.Dispatch(action);
        }
        else
        {
            action();
        }
    }

    private sealed class Session(Func<bool> onFrame, int maximumFramesPerSecond)
    {
        public Func<bool> OnFrame { get; } = onFrame;

        public FramePacer Pacer = new(maximumFramesPerSecond);
    }
}

/// <summary>
/// Caps display-synchronized frames at a maximum rate while staying on vsync.
/// A frame is delivered when it is within half a display interval of the next due
/// time; the due time advances by a fixed step, so the average rate never exceeds
/// the cap (a 120 Hz display delivers every other frame, a 90 Hz display two of
/// three) and a stall does not cause a burst of catch-up frames.
/// </summary>
internal struct FramePacer
{
    private readonly int _maximumFramesPerSecond;
    private long _previousTimestamp;
    private long _nextDue;
    private bool _started;

    public FramePacer(int maximumFramesPerSecond)
    {
        _maximumFramesPerSecond = maximumFramesPerSecond;
        _previousTimestamp = 0;
        _nextDue = 0;
        _started = false;
    }

    /// <summary>
    /// Returns whether the display frame at <paramref name="timestamp"/> (in units of
    /// <paramref name="ticksPerSecond"/>) should be delivered.
    /// </summary>
    public bool ShouldDeliver(long timestamp, long ticksPerSecond)
    {
        if (_maximumFramesPerSecond <= 0 || ticksPerSecond <= 0) return true;

        var step = ticksPerSecond / _maximumFramesPerSecond;
        if (!_started)
        {
            _started = true;
            _previousTimestamp = timestamp;
            _nextDue = timestamp + step;
            return true;
        }

        var interval = timestamp - _previousTimestamp;
        if (interval <= 0)
        {
            // Duplicate or out-of-order timestamp: never deliver twice for one vsync.
            return false;
        }

        _previousTimestamp = timestamp;
        var halfInterval = interval / 2;
        if (timestamp + halfInterval < _nextDue) return false;

        // After a stall (due time more than one step behind) the schedule
        // restarts from this frame instead of delivering a catch-up burst.
        if (_nextDue < timestamp - step) _nextDue = timestamp;
        _nextDue += step;
        return true;
    }
}

/// <summary>
/// The neutral fallback and today's behavior: a repeating 16 ms dispatcher timer.
/// A stopped run's timer stops on its next tick, as before.
/// </summary>
internal sealed class DispatcherFrameClock : FrameClock
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(16);

    private readonly IDispatcher _dispatcher;

    public DispatcherFrameClock(IDispatcher dispatcher)
        : base(maximumFramesPerSecond: 0)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public override string Name => "dispatcher-timer";

    protected override void Begin(object session) =>
        _dispatcher.StartTimer(Interval, () => OnFrame(session, frameTimestamp: null));

    protected override void End(object session)
    {
        // The timer returns false on its next tick, when it sees the stale session.
    }
}
