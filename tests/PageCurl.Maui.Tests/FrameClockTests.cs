using System.Diagnostics;
using System.Numerics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using PageCurl.Core;

namespace PageCurl.Maui.Tests;

/// <summary>
/// Plan item R2: settling is driven by a frame clock that runs only while a turn
/// settles, is paced to the display, and stops deterministically when idle, when
/// stopped from any thread and on handler teardown. Native clocks are covered by
/// the native fixture; these checks drive a manual clock and the neutral
/// dispatcher fallback.
/// </summary>
internal static class FrameClockTests
{
    private static readonly long Frequency = Stopwatch.Frequency;

    public static void RunAll()
    {
        Defaults_keep_a_sixty_frame_cap_and_the_neutral_dispatcher_timer();
        Pacer_caps_display_frames_and_stays_on_vsync();
        Pacer_allows_high_refresh_only_when_enabled();
        Dispatcher_fallback_ignores_the_frame_rate_cap();
        Pacer_does_not_burst_after_a_stall_or_repeat_a_vsync();
        Clock_runs_until_the_frame_callback_returns_false();
        Stop_ends_the_run_and_ignores_stale_native_frames();
        Start_refuses_a_second_run_and_dispose_refuses_all_runs();
        Frame_callback_can_stop_and_restart_the_clock();
        Stop_from_another_thread_during_a_frame_does_not_block_or_continue();
        Concurrent_start_stop_and_dispose_leave_no_native_run();
        Steady_frames_allocate_nothing();

        // Views need a dispatcher to run any loop; the manual one never fires.
        var previousDispatcher = DispatcherProvider.Current;
        DispatcherProvider.SetCurrent(new ManualDispatcherProvider(new ManualDispatcher()));
        try
        {
            Idle_view_runs_no_frame_clock();
            Programmatic_and_gesture_turns_share_one_clock_that_stops_when_idle();
            Handler_teardown_stops_and_disposes_the_frame_clock();
            Cancelling_a_settle_stops_the_clock_at_once();
            Prefer_high_refresh_rate_is_off_by_default_and_follows_the_global_default();
            Prefer_high_refresh_rate_sets_the_cap_of_the_next_run_on_the_same_clock();
            Prefer_high_refresh_rate_doubles_delivered_frames_only_on_a_fast_display();
        }
        finally
        {
            DispatcherProvider.SetCurrent(previousDispatcher);
        }

        Dispatcher_fallback_timer_stops_on_teardown_without_advancing();
    }

    private static void Defaults_keep_a_sixty_frame_cap_and_the_neutral_dispatcher_timer()
    {
        TestAssert.True(FrameClock.UseDisplayClockByDefault, "Display-synchronized clocks are not the default.");
        TestAssert.False(FrameClock.HighRefreshRateByDefault, "The gated 120 Hz path is on by default.");
        TestAssert.Equal(60, FrameClock.MaximumFramesPerSecondForDefaults);

        var dispatcher = new ManualDispatcher();
        using var clock = FrameClock.CreateDefault(dispatcher);
        TestAssert.True(clock is DispatcherFrameClock, $"The neutral target created {clock.Name}.");
        TestAssert.False(clock.IsRunning);
        TestAssert.True(clock.Start(() => true));
        TestAssert.Equal(TimeSpan.FromMilliseconds(16), dispatcher.Timer!.Interval);

        var previous = FrameClock.UseDisplayClockByDefault;
        FrameClock.UseDisplayClockByDefault = false;
        try
        {
            using var fallback = FrameClock.CreateDefault(dispatcher);
            TestAssert.True(fallback is DispatcherFrameClock, "The switch did not restore the dispatcher timer.");
        }
        finally
        {
            FrameClock.UseDisplayClockByDefault = previous;
        }
    }

    private static void Pacer_caps_display_frames_and_stays_on_vsync()
    {
        foreach (var hz in new[] { 60.0, 59.94, 75.0, 90.0, 120.0, 144.0, 165.0, 240.0 })
        {
            var delivered = Deliveries(hz, maximumFramesPerSecond: 60, seconds: 2, out var total, out var vsyncGaps);
            TestAssert.True(delivered <= 2 * 60 + 1, $"{hz} Hz delivered {delivered} frames in 2 s with a 60 fps cap.");
            // Never more than two display intervals between frames above 60 Hz,
            // so the cap does not halve the rate (45 fps or worse) on 90 Hz screens.
            var expectedMinimum = hz <= 60 ? total : (int)(2 * 60 * 0.95);
            TestAssert.True(delivered >= expectedMinimum,
                $"{hz} Hz delivered only {delivered} of {total} frames in 2 s.");
            TestAssert.True(vsyncGaps.Max() <= Math.Ceiling(hz / 60.0) + (hz % 60 == 0 ? 0 : 1),
                $"{hz} Hz skipped {vsyncGaps.Max()} vsyncs in a row.");
        }

        // A 60 Hz (or slightly faster) display whose callbacks jitter around the
        // vsync grid delivers every frame for far longer than any settle.
        foreach (var hz in new[] { 60.0, 60.05 })
        {
            var pacer = new FramePacer(60);
            var random = new Random(7);
            for (var frame = 0; frame < 120; frame++)
            {
                var timestamp = (long)(Frequency * (frame / hz + (random.NextDouble() - 0.5) * 0.0015));
                TestAssert.True(pacer.ShouldDeliver(timestamp, Frequency), $"A jittered {hz} Hz frame {frame} was skipped.");
            }
        }

        // 120 Hz with the default cap delivers exactly every other vsync.
        var halfRate = new FramePacer(60);
        for (var frame = 0; frame < 240; frame++)
        {
            var expected = frame % 2 == 0;
            TestAssert.Equal(expected, halfRate.ShouldDeliver(frame * Frequency / 120, Frequency));
        }
    }

    private static void Pacer_allows_high_refresh_only_when_enabled()
    {
        TestAssert.Equal(240, Deliveries(120, maximumFramesPerSecond: 120, seconds: 2, out _, out _));
        TestAssert.True(Deliveries(144, maximumFramesPerSecond: 120, seconds: 2, out _, out _) <= 241,
            "A 120 fps cap was exceeded on a 144 Hz display.");
        TestAssert.Equal(288, Deliveries(144, maximumFramesPerSecond: 0, seconds: 2, out _, out _));

        // A 60 Hz screen is unaffected by the higher cap: every vsync, no more.
        TestAssert.Equal(120, Deliveries(60, maximumFramesPerSecond: 120, seconds: 2, out _, out _));
        TestAssert.Equal(120, Deliveries(60, maximumFramesPerSecond: 60, seconds: 2, out _, out _));
        TestAssert.Equal(180, Deliveries(90, maximumFramesPerSecond: 120, seconds: 2, out _, out _));
        TestAssert.Equal(60, FrameClock.MaximumFramesPerSecondFor(false));
        TestAssert.Equal(120, FrameClock.MaximumFramesPerSecondFor(true));

        var previous = FrameClock.HighRefreshRateByDefault;
        FrameClock.HighRefreshRateByDefault = true;
        try
        {
            TestAssert.Equal(120, FrameClock.MaximumFramesPerSecondForDefaults);
        }
        finally
        {
            FrameClock.HighRefreshRateByDefault = previous;
        }
    }

    private static void Dispatcher_fallback_ignores_the_frame_rate_cap()
    {
        var dispatcher = new ManualDispatcher();
        using var clock = new DispatcherFrameClock(dispatcher);
        TestAssert.Equal(0, clock.MaximumFramesPerSecond);
        clock.MaximumFramesPerSecond = FrameClock.HighRefreshMaximumFramesPerSecond;
        TestAssert.Equal(0, clock.MaximumFramesPerSecond);
        TestAssert.True(clock.Start(() => true));
        TestAssert.Equal(TimeSpan.FromMilliseconds(16), dispatcher.Timer!.Interval);
        TestAssert.Equal(0, clock.ActiveMaximumFramesPerSecond!.Value);
        clock.Stop();
        TestAssert.Null(clock.ActiveMaximumFramesPerSecond);
    }

    private static void Prefer_high_refresh_rate_is_off_by_default_and_follows_the_global_default()
    {
        TestAssert.False(new PageTurnView().PreferHighRefreshRate, "PreferHighRefreshRate is on by default.");
        TestAssert.False((bool)PageTurnView.PreferHighRefreshRateProperty.DefaultValue);

        var previous = FrameClock.HighRefreshRateByDefault;
        FrameClock.HighRefreshRateByDefault = true;
        try
        {
            TestAssert.True(new PageTurnView().PreferHighRefreshRate, "A view ignored the global default.");
            var optedOut = new PageTurnView { PreferHighRefreshRate = false };
            TestAssert.False(optedOut.PreferHighRefreshRate, "An explicit false lost to the global default.");
        }
        finally
        {
            FrameClock.HighRefreshRateByDefault = previous;
        }

        TestAssert.False(new PageTurnView().PreferHighRefreshRate);
    }

    private static void Prefer_high_refresh_rate_sets_the_cap_of_the_next_run_on_the_same_clock()
    {
        var clocks = new List<ManualFrameClock>();
        var view = CreateView(_ =>
        {
            var created = new ManualFrameClock();
            clocks.Add(created);
            return created;
        }, out var timestamp);
        try
        {
            // Default: a 60 frames per second cap.
            TestAssert.True(view.TryTurn(PageTurnDirection.Forward, new(400, 500)));
            var clock = clocks.Single();
            TestAssert.Equal(60, clock.ActiveMaximumFramesPerSecond!.Value);
            SettleWithClock(view, clock, timestamp);

            // Opting in on an idle view starts nothing and paints nothing.
            var runs = clock.Runs.Count;
            view.PreferHighRefreshRate = true;
            TestAssert.False(clock.IsRunning, "Changing PreferHighRefreshRate started the frame clock.");
            TestAssert.Equal(runs, clock.Runs.Count);
            TestAssert.Equal(PageTurnState.Idle, view.Controller.Snapshot.State);

            // The next turn runs at up to 120 on the same clock, without a new view or clock.
            TestAssert.True(view.TryTurn(PageTurnDirection.Backward, new(400, 500)));
            TestAssert.Equal(1, clocks.Count);
            TestAssert.Equal(120, clock.ActiveMaximumFramesPerSecond!.Value);

            // A change during a settle applies from the next animation.
            view.PreferHighRefreshRate = false;
            TestAssert.Equal(120, clock.ActiveMaximumFramesPerSecond!.Value);
            SettleWithClock(view, clock, timestamp);
            TestAssert.Null(clock.ActiveMaximumFramesPerSecond);
            TestAssert.True(view.TryTurn(PageTurnDirection.Forward, new(400, 500)));
            TestAssert.Equal(60, clock.ActiveMaximumFramesPerSecond!.Value);
            SettleWithClock(view, clock, timestamp);

            // A released drag settles through the same path and honors the setting.
            view.PreferHighRefreshRate = true;
            TestAssert.True(view.TryBeginInteraction(new(390, 250), new(400, 500), view.LockedAnchor));
            view.UpdateInteraction(new(200, 250));
            TestAssert.False(clock.IsRunning, "Dragging started the frame clock.");
            view.EndInteraction(cancelled: false);
            TestAssert.Equal(120, clock.ActiveMaximumFramesPerSecond!.Value);
            SettleWithClock(view, clock, timestamp);
            TestAssert.Equal(1, clocks.Count);
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Prefer_high_refresh_rate_doubles_delivered_frames_only_on_a_fast_display()
    {
        // The manual clock reports 120 Hz display timestamps; count the frames the
        // view receives over the same 60 display frames with each setting.
        foreach (var (prefer, expected) in new[] { (false, 30), (true, 60) })
        {
            ManualFrameClock? clock = null;
            var frames = 0;
            var view = CreateView(_ => clock = new ManualFrameClock { UseDisplayTimestamps = true }, out var timestamp);
            view.PreferHighRefreshRate = prefer;
            view.AnimationTimestampProvider = () =>
            {
                frames++;
                return timestamp.Value;
            };
            try
            {
                TestAssert.True(view.TryTurn(PageTurnDirection.Forward, new(400, 500)));
                frames = 0;
                for (var vsync = 0; vsync < 60 && clock!.IsRunning; vsync++)
                {
                    // Tiny steps keep the settle running for all 60 display frames.
                    timestamp.Value += Frequency / 10_000;
                    clock.Fire();
                }

                TestAssert.True(clock!.IsRunning, "The probe settle finished early.");
                TestAssert.Equal(expected, frames);
            }
            finally
            {
                view.Handler = null;
            }
        }
    }

    private static void Pacer_does_not_burst_after_a_stall_or_repeat_a_vsync()
    {
        var pacer = new FramePacer(60);
        var step = Frequency / 120;
        var t = 0L;
        for (var frame = 0; frame < 20; frame++, t += step) pacer.ShouldDeliver(t, Frequency);

        // A 250 ms stall, then 120 Hz again: delivery resumes every other vsync.
        t += Frequency / 4;
        TestAssert.True(pacer.ShouldDeliver(t, Frequency), "The first frame after a stall was skipped.");
        var pattern = new List<bool>();
        for (var frame = 0; frame < 8; frame++)
        {
            t += step;
            pattern.Add(pacer.ShouldDeliver(t, Frequency));
        }

        TestAssert.Equal("01010101", string.Concat(pattern.Select(value => value ? '1' : '0')));

        // CompositionTarget.Rendering can repeat a rendering time within one frame.
        var repeated = new FramePacer(60);
        TestAssert.True(repeated.ShouldDeliver(1000, Frequency));
        TestAssert.False(repeated.ShouldDeliver(1000, Frequency), "A repeated timestamp was delivered twice.");
        TestAssert.False(repeated.ShouldDeliver(900, Frequency), "An out-of-order timestamp was delivered.");
    }

    private static void Clock_runs_until_the_frame_callback_returns_false()
    {
        using var clock = new ManualFrameClock();
        var remaining = 3;
        var calls = 0;
        TestAssert.True(clock.Start(() =>
        {
            calls++;
            return --remaining > 0;
        }));
        TestAssert.True(clock.IsRunning);
        TestAssert.Equal(1, clock.ActiveNativeRuns);

        for (var frame = 0; frame < 10; frame++) clock.Fire();

        TestAssert.Equal(3, calls);
        TestAssert.False(clock.IsRunning, "The clock kept running after the view went idle.");
        TestAssert.Equal(0, clock.ActiveNativeRuns);
        TestAssert.Equal(1, clock.SelfEndedRuns);
        TestAssert.Equal(0, clock.EndCalls);
    }

    private static void Stop_ends_the_run_and_ignores_stale_native_frames()
    {
        using var clock = new ManualFrameClock { EndIgnored = true };
        var calls = 0;
        TestAssert.True(clock.Start(() => ++calls > 0));
        clock.Fire();
        var stale = clock.Runs[0];

        clock.Stop();
        TestAssert.False(clock.IsRunning);
        TestAssert.Equal(1, clock.EndCalls);
        // A source that keeps firing (like the lazy dispatcher timer) ends itself.
        TestAssert.False(clock.FireRun(stale), "A stale native frame asked to continue.");
        TestAssert.Equal(1, calls);

        clock.Stop();
        TestAssert.Equal(1, clock.EndCalls);
    }

    private static void Start_refuses_a_second_run_and_dispose_refuses_all_runs()
    {
        var clock = new ManualFrameClock();
        TestAssert.True(clock.Start(() => true));
        TestAssert.False(clock.Start(() => true), "A second run started while one was active.");
        TestAssert.Equal(1, clock.Runs.Count);

        clock.Stop();
        TestAssert.True(clock.Start(() => true), "A run could not start after Stop.");
        TestAssert.Equal(2, clock.Runs.Count);

        clock.Dispose();
        TestAssert.False(clock.IsRunning);
        TestAssert.Equal(0, clock.ActiveNativeRuns);
        TestAssert.True(clock.Disposed);
        TestAssert.False(clock.Start(() => true), "A disposed clock started a run.");
        clock.Dispose();
        clock.Stop();
    }

    private static void Frame_callback_can_stop_and_restart_the_clock()
    {
        using var clock = new ManualFrameClock();
        var replacementCalls = 0;
        var firstCalls = 0;
        TestAssert.True(clock.Start(() =>
        {
            firstCalls++;
            clock.Stop();
            TestAssert.True(clock.Start(() => ++replacementCalls > 0), "A frame callback could not start a new run.");
            return true;
        }));

        clock.Fire();
        TestAssert.Equal(1, firstCalls);
        TestAssert.True(clock.IsRunning);
        TestAssert.Equal(1, clock.ActiveNativeRuns);
        clock.Fire();
        clock.Fire();
        TestAssert.Equal(1, firstCalls);
        TestAssert.Equal(2, replacementCalls);
    }

    private static void Stop_from_another_thread_during_a_frame_does_not_block_or_continue()
    {
        using var clock = new ManualFrameClock();
        using var inFrame = new ManualResetEventSlim();
        using var stopped = new ManualResetEventSlim();
        var calls = 0;
        TestAssert.True(clock.Start(() =>
        {
            calls++;
            inFrame.Set();
            // The frame callback runs outside the clock's lock, so Stop returns.
            TestAssert.True(stopped.Wait(TimeSpan.FromSeconds(10)), "Stop blocked behind a running frame.");
            return true;
        }));

        var stopper = Task.Run(() =>
        {
            inFrame.Wait();
            clock.Stop();
            stopped.Set();
        });
        var continued = clock.FireRun(clock.Runs[0]);
        TestAssert.True(stopper.Wait(TimeSpan.FromSeconds(10)), "Stop did not complete.");
        TestAssert.False(continued, "A frame stopped from another thread asked to continue.");
        TestAssert.False(clock.IsRunning);
        clock.Fire();
        TestAssert.Equal(1, calls);
    }

    private static void Concurrent_start_stop_and_dispose_leave_no_native_run()
    {
        for (var round = 0; round < 20; round++)
        {
            var clock = new ManualFrameClock();
            var frames = 0L;
            var started = 0;
            using var go = new ManualResetEventSlim();
            var done = 0;
            var workers = Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
            {
                go.Wait();
                var random = new Random(round * 31 + worker);
                for (var i = 0; i < 2000; i++)
                {
                    if (random.Next(2) == 0)
                    {
                        if (clock.Start(() => Interlocked.Increment(ref frames) > 0)) Interlocked.Increment(ref started);
                    }
                    else
                    {
                        clock.Stop();
                    }
                }

                Interlocked.Increment(ref done);
            })).ToArray();
            var ui = Task.Run(() =>
            {
                go.Wait();
                while (Volatile.Read(ref done) < workers.Length) clock.Fire();
            });

            go.Set();
            TestAssert.True(Task.WaitAll([.. workers, ui], TimeSpan.FromSeconds(30)), "Concurrent clock calls deadlocked.");
            TestAssert.Equal(started, clock.Runs.Count);

            clock.Dispose();
            var before = Interlocked.Read(ref frames);
            clock.Fire();
            TestAssert.Equal(before, Interlocked.Read(ref frames));
            TestAssert.False(clock.IsRunning);
            TestAssert.Equal(0, clock.ActiveNativeRuns);
            TestAssert.False(clock.Start(() => true));
        }
    }

    private static void Steady_frames_allocate_nothing()
    {
        using var clock = new ManualFrameClock { UseDisplayTimestamps = true };
        var calls = 0;
        TestAssert.True(clock.Start(() => ++calls > 0));
        for (var frame = 0; frame < 32; frame++) clock.Fire();

        long allocated;
        using (AllocationWindow.Begin())
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var frame = 0; frame < 256; frame++) clock.Fire();
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        TestAssert.Equal(0L, allocated);
        TestAssert.True(calls > 100, $"Only {calls} paced frames were delivered.");
    }

    private static void Idle_view_runs_no_frame_clock()
    {
        var created = 0;
        var view = CreateView(dispatcher => { created++; return new ManualFrameClock(); }, out _);
        try
        {
            view.InvalidateSurface();
            view.BackgroundColor = Colors.Beige;
            TestAssert.Equal(0, created);
            TestAssert.Null(view.ActiveFrameClock);

            // A drag paints on demand; only the settle after release runs a clock.
            TestAssert.True(view.TryBeginInteraction(new(390, 250), new(400, 500), view.LockedAnchor));
            view.UpdateInteraction(new(300, 250));
            TestAssert.Equal(0, created);
            view.CancelInteraction();
            TestAssert.Equal(0, created);
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Programmatic_and_gesture_turns_share_one_clock_that_stops_when_idle()
    {
        var clocks = new List<ManualFrameClock>();
        var view = CreateView(_ =>
        {
            var created = new ManualFrameClock();
            clocks.Add(created);
            return created;
        }, out var timestamp);
        var completions = new List<PageTurnCompletedEventArgs>();
        view.PageTurnCompleted += (_, e) => completions.Add(e);
        try
        {
            TestAssert.True(view.TryTurn(PageTurnDirection.Forward, new(400, 500)));
            var clock = clocks.Single();
            TestAssert.Same(clock, view.ActiveFrameClock!);
            TestAssert.True(clock.IsRunning);
            SettleWithClock(view, clock, timestamp);
            TestAssert.Equal(1, completions.Count);
            TestAssert.False(clock.IsRunning, "The clock kept running after the turn settled.");
            TestAssert.Equal(0, clock.ActiveNativeRuns);

            clock.Fire();
            TestAssert.Equal(0, clock.ActiveNativeRuns);

            // A released drag settles on the same clock and completion path.
            TestAssert.True(view.TryBeginInteraction(new(390, 250), new(400, 500), view.LockedAnchor));
            foreach (var x in new[] { 300f, 200f, 100f })
            {
                timestamp.Value += Frequency / 60;
                view.UpdateInteraction(new(x, 250));
            }

            TestAssert.False(clock.IsRunning, "Dragging started the frame clock.");
            view.EndInteraction(cancelled: false);
            TestAssert.Equal(1, clocks.Count);
            TestAssert.True(clock.IsRunning);
            SettleWithClock(view, clock, timestamp);
            TestAssert.Equal(2, completions.Count);
            TestAssert.True(completions.All(e => e.Committed));
            TestAssert.False(clock.IsRunning);
            TestAssert.Equal(0, clock.ActiveNativeRuns);
            TestAssert.Equal(2, clock.Runs.Count);
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Handler_teardown_stops_and_disposes_the_frame_clock()
    {
        var clocks = new List<ManualFrameClock>();
        var view = CreateView(_ =>
        {
            var created = new ManualFrameClock { EndIgnored = true };
            clocks.Add(created);
            return created;
        }, out var timestamp);
        try
        {
            TestAssert.True(view.TryTurn(PageTurnDirection.Forward, new(400, 500)));
            timestamp.Value += Frequency / 60;
            clocks[0].Fire();
            var run = clocks[0].Runs[0];

            view.Handler = null;
            TestAssert.True(clocks[0].Disposed, "Handler teardown left the frame clock alive.");
            TestAssert.False(clocks[0].IsRunning);
            TestAssert.Null(view.ActiveFrameClock);
            TestAssert.Equal(PageTurnState.Idle, view.Controller.Snapshot.State);

            // A native frame that was already queued neither advances nor continues.
            TestAssert.False(clocks[0].FireRun(run), "A torn-down clock asked for another frame.");
            TestAssert.Equal(PageTurnState.Idle, view.Controller.Snapshot.State);
            TestAssert.False(view.TryTurn(PageTurnDirection.Forward, new(400, 500)));

            // Reconnecting creates a fresh clock on the next turn.
            view.Handler = new ManualViewHandler(view);
            TestAssert.Equal(1, clocks.Count);
            TestAssert.True(view.TryTurn(PageTurnDirection.Forward, new(400, 500)));
            TestAssert.Equal(2, clocks.Count);
            TestAssert.True(clocks[1].IsRunning);
            SettleWithClock(view, clocks[1], timestamp);
            TestAssert.False(clocks[1].IsRunning);
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Cancelling_a_settle_stops_the_clock_at_once()
    {
        ManualFrameClock? clock = null;
        var view = CreateView(_ => clock = new ManualFrameClock(), out var timestamp);
        try
        {
            TestAssert.True(view.TryTurn(PageTurnDirection.Forward, new(400, 500)));
            timestamp.Value += Frequency / 60;
            clock!.Fire();
            view.CancelInteraction();
            TestAssert.False(clock.IsRunning, "Cancelling left the frame clock running.");
            TestAssert.Equal(0, clock.ActiveNativeRuns);
            TestAssert.Equal(1, clock.EndCalls);
            TestAssert.False(clock.Disposed, "Cancelling disposed the view's clock.");
            TestAssert.Same(clock, view.ActiveFrameClock!);
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Dispatcher_fallback_timer_stops_on_teardown_without_advancing()
    {
        var previousDispatcher = DispatcherProvider.Current;
        var dispatcher = new ManualDispatcher();
        DispatcherProvider.SetCurrent(new ManualDispatcherProvider(dispatcher));
        var timestamp = 0L;
        var view = new PageTurnView { AnimationTimestampProvider = () => timestamp };
        try
        {
            view.Handler = new ManualViewHandler(view);
            TestAssert.True(view.TryTurn(PageTurnDirection.Forward, new(400, 500)));
            var clock = view.ActiveFrameClock!;
            TestAssert.True(clock is DispatcherFrameClock);
            var timer = dispatcher.Timer!;
            timestamp += Frequency / 60;
            timer.Fire();
            var progress = view.Controller.Snapshot.Progress;
            TestAssert.True(progress > 0);

            view.Handler = null;
            TestAssert.False(clock.IsRunning);
            timestamp += Frequency / 10;
            timer.Fire();
            TestAssert.False(timer.IsRunning, "The dispatcher timer kept running after teardown.");
            TestAssert.Equal(PageTurnState.Idle, view.Controller.Snapshot.State);

            // Idle: the fallback creates no timer until the next turn.
            view.Handler = new ManualViewHandler(view);
            TestAssert.Same(timer, dispatcher.Timer!);
            TestAssert.Equal(1, dispatcher.TimersCreated);
        }
        finally
        {
            view.Handler = null;
            DispatcherProvider.SetCurrent(previousDispatcher);
        }
    }

    private static int Deliveries(double hz, int maximumFramesPerSecond, int seconds, out int total, out List<int> vsyncGaps)
    {
        var pacer = new FramePacer(maximumFramesPerSecond);
        total = (int)Math.Round(hz * seconds);
        vsyncGaps = new List<int>();
        var delivered = 0;
        var sinceLast = 0;
        for (var frame = 0; frame < total; frame++)
        {
            var timestamp = (long)Math.Round(frame * Frequency / hz);
            sinceLast++;
            if (!pacer.ShouldDeliver(timestamp, Frequency)) continue;
            delivered++;
            if (frame > 0) vsyncGaps.Add(sinceLast);
            sinceLast = 0;
        }

        return delivered;
    }

    private static PageTurnView CreateView(Func<IDispatcher, IFrameClock> factory, out StrongBox<long> timestamp)
    {
        var box = new StrongBox<long>(0);
        timestamp = box;
        var view = new PageTurnView
        {
            ContentScale = PageContentScale.Fill,
            AnimationTimestampProvider = () => box.Value,
            FrameClockFactory = factory,
        };
        view.Handler = new ManualViewHandler(view);
        return view;
    }

    private static void SettleWithClock(PageTurnView view, ManualFrameClock clock, StrongBox<long> timestamp)
    {
        for (var frame = 0; frame < 600 && clock.IsRunning; frame++)
        {
            timestamp.Value += Frequency / 60;
            clock.Fire();
        }

        TestAssert.Equal(PageTurnState.Idle, view.Controller.Snapshot.State);
    }

    internal sealed class StrongBox<T>(T value)
    {
        public T Value = value;
    }

    /// <summary>
    /// A frame clock whose native source is a list of runs. <see cref="Fire"/>
    /// delivers one frame to every native run that has not ended, the way a
    /// display link that has not been invalidated keeps calling back.
    /// </summary>
    private sealed class ManualFrameClock() : FrameClock(maximumFramesPerSecond: 60)
    {
        private readonly object _runsGate = new();
        private readonly List<NativeRun> _runs = new();
        private NativeRun[] _snapshot = new NativeRun[8];
        private long _displayTimestamp;
        private int _endCalls;
        private int _selfEnded;

        public override string Name => "manual";

        public bool EndIgnored { get; init; }

        public bool UseDisplayTimestamps { get; init; }

        public bool Disposed => IsDisposed;

        public int EndCalls => Volatile.Read(ref _endCalls);

        public int SelfEndedRuns => Volatile.Read(ref _selfEnded);


        public IReadOnlyList<NativeRun> Runs
        {
            get
            {
                lock (_runsGate) return _runs.ToArray();
            }
        }

        public int ActiveNativeRuns
        {
            get
            {
                lock (_runsGate) return _runs.Count(run => !run.Ended);
            }
        }

        public void Fire()
        {
            int count;
            lock (_runsGate)
            {
                count = 0;
                foreach (var run in _runs)
                {
                    if (run.Ended) continue;
                    if (count == _snapshot.Length) Array.Resize(ref _snapshot, count * 2);
                    _snapshot[count++] = run;
                }
            }

            _displayTimestamp += Frequency / 120;
            for (var i = 0; i < count; i++) FireRun(_snapshot[i]);
        }

        public bool FireRun(NativeRun run)
        {
            if (run.Ended) return false;
            var continued = OnFrame(run.Session, UseDisplayTimestamps ? _displayTimestamp : null);
            if (!continued)
            {
                lock (_runsGate)
                {
                    if (!run.Ended)
                    {
                        run.Ended = true;
                        _selfEnded++;
                    }
                }
            }

            return continued;
        }

        protected override void Begin(object session)
        {
            lock (_runsGate)
            {
                _runs.Add(new NativeRun(session));
            }
        }

        protected override void End(object session)
        {
            Interlocked.Increment(ref _endCalls);
            if (EndIgnored) return;
            lock (_runsGate)
            {
                foreach (var run in _runs)
                {
                    if (ReferenceEquals(run.Session, session)) run.Ended = true;
                }
            }
        }

        public sealed class NativeRun(object session)
        {
            public object Session { get; } = session;

            public volatile bool Ended;
        }
    }

    private sealed class ManualDispatcherProvider(IDispatcher dispatcher) : IDispatcherProvider
    {
        public IDispatcher GetForCurrentThread() => dispatcher;
    }

    private sealed class ManualDispatcher : IDispatcher
    {
        public ManualTimer? Timer { get; private set; }

        public int TimersCreated { get; private set; }

        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer()
        {
            TimersCreated++;
            return Timer = new ManualTimer();
        }
    }

    private sealed class ManualTimer : IDispatcherTimer
    {
        public TimeSpan Interval { get; set; }

        public bool IsRepeating { get; set; }

        public bool IsRunning { get; private set; }

        public event EventHandler? Tick;

        public void Start() => IsRunning = true;

        public void Stop() => IsRunning = false;

        public void Fire()
        {
            TestAssert.True(IsRunning, "The animation timer did not start.");
            Tick?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class ManualViewHandler(IView view) : IViewHandler
    {
        public object PlatformView { get; } = new object();

        public IView VirtualView => view;

        IElement IElementHandler.VirtualView => view;

        public IMauiContext MauiContext => null!;

        public bool HasContainer { get; set; }

        public object? ContainerView => null;

        public void SetMauiContext(IMauiContext mauiContext) { }

        public void SetVirtualView(IElement view) { }

        public void UpdateValue(string property) { }

        public void Invoke(string command, object? args) { }

        public void DisconnectHandler() { }

        public Size GetDesiredSize(double widthConstraint, double heightConstraint) => Size.Zero;

        public void PlatformArrange(Rect frame) { }
    }
}
