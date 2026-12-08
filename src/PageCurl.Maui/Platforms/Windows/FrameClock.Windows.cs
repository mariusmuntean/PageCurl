using System.Diagnostics;
using Microsoft.Maui.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace PageCurl.Maui;

/// <summary>
/// Frames from <see cref="CompositionTarget.Rendering"/>, subscribed only while a
/// run is active (the event keeps the UI thread rendering every frame). The event
/// can fire more than once per frame with the same rendering time; the shared
/// pacer delivers one of them and caps the rate at
/// <see cref="FrameClock.MaximumFramesPerSecond"/>.
/// </summary>
internal sealed class CompositionTargetFrameClock : FrameClock
{
    private readonly IDispatcher _dispatcher;

    // Touched only on the UI thread.
    private RenderingSubscription? _subscription;

    public CompositionTargetFrameClock(IDispatcher dispatcher, int maximumFramesPerSecond)
        : base(maximumFramesPerSecond)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public override string Name => "composition-target";

    protected override void Begin(object session) =>
        RunOnUiThread(_dispatcher, () =>
        {
            if (!IsCurrent(session)) return;
            Unsubscribe();
            var subscription = new RenderingSubscription(this, session);
            _subscription = subscription;
            CompositionTarget.Rendering += subscription.Handler;
        });

    protected override void End(object session) =>
        RunOnUiThread(_dispatcher, () =>
        {
            if (_subscription is { } subscription && ReferenceEquals(subscription.Session, session)) Unsubscribe();
        });

    private void OnRendering(RenderingSubscription subscription, object? args)
    {
        if (!ReferenceEquals(_subscription, subscription)) return;

        long? timestamp = args is RenderingEventArgs rendering
            ? (long)(rendering.RenderingTime.Ticks * (Stopwatch.Frequency / (double)TimeSpan.TicksPerSecond))
            : null;
        if (!OnFrame(subscription.Session, timestamp) && ReferenceEquals(_subscription, subscription))
        {
            Unsubscribe();
        }
    }

    private void Unsubscribe()
    {
        var subscription = _subscription;
        _subscription = null;
        if (subscription is not null) CompositionTarget.Rendering -= subscription.Handler;
    }

    private sealed class RenderingSubscription
    {
        public RenderingSubscription(CompositionTargetFrameClock owner, object session)
        {
            Session = session;
            // One delegate instance, so the same one is added and removed.
            Handler = (_, args) => owner.OnRendering(this, args);
        }

        public object Session { get; }

        public EventHandler<object> Handler { get; }
    }
}
