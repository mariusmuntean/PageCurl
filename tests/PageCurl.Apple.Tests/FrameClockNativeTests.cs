using System.Diagnostics;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

/// <summary>
/// Plan item R2 on Mac Catalyst: settling runs on a CADisplayLink capped at
/// 60 frames per second, the link exists only while a turn settles, and handler
/// teardown invalidates it. Tick intervals are recorded for the display link,
/// the old dispatcher timer and (informational) the public 120 Hz opt-in,
/// <see cref="PageTurnView.PreferHighRefreshRate"/>.
/// </summary>
internal static class FrameClockNativeTests
{
    private const int Width = 600;
    private const int Height = 800;

    public static async Task RunAsync(Window window, List<string> results)
    {
        var display = await SettleAsync(window, useDisplayClock: true, highRefresh: false, results);
        var timer = await SettleAsync(window, useDisplayClock: false, highRefresh: false, results);
        var high = await SettleAsync(window, useDisplayClock: true, highRefresh: true, results);
        results.Add(FormattableString.Invariant(
            $"PERF_R2 display_link: {display} dispatcher_timer: {timer} display_link_120: {high}"));
        await TeardownInvalidatesTheLinkAsync(window, results);
        await PreferHighRefreshRateChangesTheNextLinkAsync(window, results);
    }

    private static async Task<TickStats> SettleAsync(Window window, bool useDisplayClock, bool highRefresh, List<string> results)
    {
        var previousDisplay = FrameClock.UseDisplayClockByDefault;
        FrameClock.UseDisplayClockByDefault = useDisplayClock;
        using var front = CreatePage(SKColors.IndianRed);
        using var under = CreatePage(SKColors.SteelBlue);
        var ticks = new List<long>();
        var view = new PageTurnView { FrontImage = front, UnderPageImage = under, PreferHighRefreshRate = highRefresh };
        var painted = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, _) => painted++;
        view.PaintSurface += onPaint;
        var completed = 0;
        view.PageTurnCompleted += (_, _) => completed++;
        window.Page = new ContentPage { Content = view };
        try
        {
            await WaitUntilAsync(() => painted > 0 && view.Width > 0);
            Require(view.ActiveFrameClock is null, "An idle view created a frame clock.");

            var recording = false;
            view.AnimationTimestampProvider = () =>
            {
                var timestamp = Stopwatch.GetTimestamp();
                if (recording) ticks.Add(timestamp);
                return timestamp;
            };
            var paintedBefore = painted;
            recording = true;
            var started = Stopwatch.GetTimestamp();
            Require(view.TryTurn(PageTurnDirection.Forward), "The settle probe turn did not start.");
            var clock = view.ActiveFrameClock;
            Require(clock is { IsRunning: true }, "The turn did not start a frame clock.");
            if (useDisplayClock)
            {
                var link = (clock as DisplayLinkFrameClock)?.ActiveLink;
                Require(link is not null, $"Mac Catalyst used {clock!.Name}, not a display link.");
                var expectedMaximum = highRefresh ? 120f : 60f;
                Require(link!.PreferredFrameRateRange.Maximum == expectedMaximum,
                    $"The display link asked for up to {link.PreferredFrameRateRange.Maximum} fps.");
            }
            else
            {
                Require(clock is DispatcherFrameClock, $"The switch kept {clock!.Name}.");
            }

            await WaitUntilAsync(() => completed == 1);
            var elapsed = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
            recording = false;
            Require(!clock.IsRunning, "The frame clock kept running after the turn settled.");
            if (clock is DisplayLinkFrameClock displayClock)
            {
                Require(displayClock.ActiveLink is null, "The display link survived the settled turn.");
            }

            var tickCount = ticks.Count;
            await Task.Delay(150);
            Require(ticks.Count == tickCount && view.Controller.Snapshot.State == PageTurnState.Idle,
                "An idle view kept ticking.");
            var label = useDisplayClock ? (highRefresh ? "display link (120 Hz allowed)" : "display link") : "dispatcher timer";
            results.Add($"PASS R2 {label} settles a turn and stops when idle");
            return TickStats.From(ticks, elapsed, painted - paintedBefore);
        }
        finally
        {
            FrameClock.UseDisplayClockByDefault = previousDisplay;
            view.PaintSurface -= onPaint;
            window.Page = new ContentPage();
            view.Handler?.DisconnectHandler();
        }
    }

    private static async Task TeardownInvalidatesTheLinkAsync(Window window, List<string> results)
    {
        using var front = CreatePage(SKColors.SeaGreen);
        var ticks = 0;
        var view = new PageTurnView { FrontImage = front };
        var painted = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, _) => painted++;
        view.PaintSurface += onPaint;
        window.Page = new ContentPage { Content = view };
        try
        {
            await WaitUntilAsync(() => painted > 0 && view.Width > 0);
            view.AnimationTimestampProvider = () =>
            {
                ticks++;
                return Stopwatch.GetTimestamp();
            };
            Require(view.TryTurn(PageTurnDirection.Forward), "The teardown probe turn did not start.");
            var clock = (DisplayLinkFrameClock)view.ActiveFrameClock!;
            await WaitUntilAsync(() => ticks >= 3);
            Require(clock.ActiveLink is not null && view.Controller.Snapshot.State == PageTurnState.Settling,
                "The probe turn finished before teardown.");

            window.Page = new ContentPage();
            view.Handler?.DisconnectHandler();
            Require(view.Handler is null, "The view kept its handler.");
            Require(clock.IsDisposed && !clock.IsRunning && clock.ActiveLink is null,
                "Handler teardown left the display link running.");
            Require(view.ActiveFrameClock is null, "Handler teardown kept a frame clock.");
            var after = ticks;
            await Task.Delay(150);
            Require(ticks == after, "A torn-down view kept ticking.");
            results.Add("PASS R2 handler teardown mid-settle invalidates the display link");
        }
        finally
        {
            view.PaintSurface -= onPaint;
        }
    }

    // The public opt-in applies to the next turn on the same view and clock:
    // off by default (60/60/60), on (80/120/120), off again.
    private static async Task PreferHighRefreshRateChangesTheNextLinkAsync(Window window, List<string> results)
    {
        using var front = CreatePage(SKColors.Goldenrod);
        using var under = CreatePage(SKColors.SlateGray);
        var view = new PageTurnView { FrontImage = front, UnderPageImage = under };
        var painted = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, _) => painted++;
        view.PaintSurface += onPaint;
        var completed = 0;
        view.PageTurnCompleted += (_, _) => completed++;
        window.Page = new ContentPage { Content = view };
        try
        {
            await WaitUntilAsync(() => painted > 0 && view.Width > 0);
            Require(!view.PreferHighRefreshRate, "PreferHighRefreshRate is on by default.");
            DisplayLinkFrameClock? first = null;
            var steps = new (bool Prefer, PageTurnDirection Direction)[]
            {
                (false, PageTurnDirection.Forward), (true, PageTurnDirection.Backward), (false, PageTurnDirection.Forward),
            };
            foreach (var (prefer, direction) in steps)
            {
                view.PreferHighRefreshRate = prefer;
                Require(view.Controller.Snapshot.State == PageTurnState.Idle && !(view.ActiveFrameClock?.IsRunning ?? false),
                    "Changing PreferHighRefreshRate started a frame clock.");
                var before = completed;
                Require(view.TryTurn(direction), "The opt-in probe turn did not start.");
                var clock = view.ActiveFrameClock as DisplayLinkFrameClock;
                Require(clock?.ActiveLink is not null, "The opt-in probe did not run on a display link.");
                first ??= clock;
                Require(ReferenceEquals(first, clock), "Changing PreferHighRefreshRate replaced the frame clock.");
                var range = clock!.ActiveLink!.PreferredFrameRateRange;
                var expected = prefer ? (Minimum: 80f, Maximum: 120f) : (Minimum: 60f, Maximum: 60f);
                Require(range.Minimum == expected.Minimum && range.Maximum == expected.Maximum && range.Preferred == expected.Maximum,
                    $"PreferHighRefreshRate={prefer} asked for {range.Minimum}/{range.Maximum}/{range.Preferred} fps.");
                await WaitUntilAsync(() => completed == before + 1);
                Require(!clock.IsRunning && clock.ActiveLink is null, "The display link survived the settled opt-in turn.");
            }

            results.Add("PASS R2 PreferHighRefreshRate sets the display link range on the next turn without a new clock");
        }
        finally
        {
            view.PaintSurface -= onPaint;
            window.Page = new ContentPage();
            view.Handler?.DisconnectHandler();
        }
    }

    private static SKImage CreatePage(SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height));
        surface.Canvas.Clear(color);
        return surface.Snapshot();
    }

    private readonly record struct TickStats(int Ticks, double MeanMs, double P95Ms, double MaxMs, double StdDevMs, double SettleMs, int Paints)
    {
        public static TickStats From(List<long> ticks, double settleMs, int paints)
        {
            // The first sample is the loop's start time; intervals follow.
            var intervals = ticks.Zip(ticks.Skip(1), (a, b) => (b - a) * 1000d / Stopwatch.Frequency)
                .Skip(1).OrderBy(value => value).ToArray();
            if (intervals.Length == 0) return new TickStats(ticks.Count, 0, 0, 0, 0, settleMs, paints);
            var mean = intervals.Average();
            var p95 = intervals[(int)Math.Min(intervals.Length - 1, Math.Ceiling(intervals.Length * 0.95) - 1)];
            var stdDev = Math.Sqrt(intervals.Sum(value => (value - mean) * (value - mean)) / intervals.Length);
            return new TickStats(ticks.Count - 1, mean, p95, intervals[^1], stdDev, settleMs, paints);
        }

        public override string ToString() => FormattableString.Invariant(
            $"ticks={Ticks} mean_ms={MeanMs:F2} p95_ms={P95Ms:F2} max_ms={MaxMs:F2} sd_ms={StdDevMs:F2} settle_ms={SettleMs:F0} paints={Paints}");
    }
}
