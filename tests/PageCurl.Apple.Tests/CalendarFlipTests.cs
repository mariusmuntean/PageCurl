using System.Reflection;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Demo;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using CoreGraphics;
using UIKit;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

// Plan item D5: the Calendar scene is a wall calendar bound along its top
// edge. It is created on first open; a drag from the bottom edge flips the
// month up over the binding, and Next and Previous move through the year on
// the same completion path. The compact scene row must let every scene button
// be reached: selecting a scene scrolls its button fully into view.
internal static class CalendarFlipTests
{
    public static async Task RunAsync(Window window, List<string> results)
    {
        var page = new MainPage();
        window.Width = 1728;
        window.Height = 1000;
        window.Page = page;
        try
        {
            await Calendar_is_created_on_first_open_with_a_top_binding(page, results);
            await Dragging_the_bottom_edge_flips_the_month_upward(page, results);
            await Next_and_previous_move_through_the_year(page, results);
            Leaving_calendar_keeps_its_anchor_and_hides_it(page, results);
            await Compact_scene_row_reveals_every_scene_button(window, page, results);
        }
        finally
        {
            window.Page = new ContentPage();
        }
    }

    private static async Task Calendar_is_created_on_first_open_with_a_top_binding(MainPage page, List<string> results)
    {
        var single = page.FindByName<PageTurnView>("SinglePageView");
        var stage = page.FindByName<Grid>("StageHost");
        await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        Require(page.FindByName<View>("CalendarPageView") is null && SceneFootprintTests.GpuSurfaces(page) == 1,
            $"The demo created the Calendar view before it was opened ({SceneFootprintTests.GpuSurfaces(page)} GPU surfaces).");

        foreach (var name in new[] { "CalendarSceneButton", "MobileCalendarSceneButton" })
        {
            var button = page.FindByName<Button>(name);
            if (!button.IsVisible) continue;
            var desired = ((IView)button).Measure(double.PositiveInfinity, button.Height).Width;
            Require(desired <= button.Width + 0.5, $"\"{button.Text}\" needs {desired:F0} of {button.Width:F0} points in the scene rail.");
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Click(page, "CalendarSceneButton");
        var handler = watch.Elapsed.TotalMilliseconds;
        do await Task.Yield();
        while (watch.Elapsed.TotalMilliseconds < handler + 1);
        var dispatch = watch.Elapsed.TotalMilliseconds;
        Require(TimingBudget.Once(TimingBudget.Judging, "First open of Calendar", results, TimingBudget.FirstOpenLimits, handler, dispatch),
            $"First open of Calendar exceeded the scene-switch budget: handler={handler:F1} dispatch={dispatch:F1}.");

        var calendar = page.FindByName<PageTurnView>("CalendarPageView");
        var images = Images(page);
        Require(calendar is not null && calendar.IsVisible && ReferenceEquals(calendar.Parent, stage) && !single.IsVisible,
            "Opening Calendar did not create and show its view alone.");
        Require(calendar!.LockedAnchor == PageAnchor.Top && calendar.PageAspectRatio == CalendarPageImages.AspectRatio
                && calendar.BacksideMode == PageBacksideMode.SolidColor
                && ReferenceEquals(calendar.FrontImage, images[0]) && ReferenceEquals(calendar.UnderPageImage, images[1])
                && images.CreatedCount == 2,
            $"Calendar opened with anchor {calendar.LockedAnchor}, ratio {calendar.PageAspectRatio}, back {calendar.BacksideMode}, {images.CreatedCount} months drawn, or without January over February.");
        Require(!page.FindByName<VerticalStackLayout>("AnchorOptions").IsVisible && !page.FindByName<VerticalStackLayout>("RatioOptions").IsVisible
                && page.FindByName<Label>("SceneTitleLabel").Text == "Calendar flip"
                && page.FindByName<Label>("PageCounterLabel").Text == "01 / 12"
                && SemanticProperties.GetDescription(calendar) == CalendarCopy.Description(0),
            "Calendar shows options it ignores, or its title, counter or description is wrong.");
        await WaitUntilAsync(() => SceneFootprintTests.GpuSurfaces(page) == 2 && calendar.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        results.Add(FormattableString.Invariant(
            $"PASS D5 Calendar is created on first open (handler {handler:F1} ms, dispatch {dispatch:F1} ms) bound at its top edge, drawing only January and February"));
    }

    private static async Task Dragging_the_bottom_edge_flips_the_month_upward(MainPage page, List<string> results)
    {
        var calendar = page.FindByName<PageTurnView>("CalendarPageView");
        var images = Images(page);
        var viewport = calendar.LastContentViewport;
        var x = viewport.Origin.X + viewport.Size.X * .75f;
        var bottom = new SKPoint(x, viewport.Origin.Y + viewport.Size.Y - 1);
        var target = new SKPoint(x, viewport.Origin.Y + viewport.Size.Y * .1f);
        var painted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, _) =>
        {
            if (calendar.Controller.Snapshot.State == PageTurnState.Dragging) painted.TrySetResult();
        };
        calendar.PaintSurface += onPaint;
        try
        {
            SendTouch(calendar, SKTouchAction.Pressed, bottom);
            SendTouch(calendar, SKTouchAction.Moved, new SKPoint(x, (bottom.Y + target.Y) / 2));
            SendTouch(calendar, SKTouchAction.Moved, target);
            await painted.Task.WaitAsync(UiTimeout);
            var drag = calendar.Controller.Snapshot;
            Require(drag.State == PageTurnState.Dragging && drag.LockedAnchor == PageAnchor.Top
                    && drag.HingeEdge == PageEdge.Top && drag.FreeEdge == PageEdge.Bottom
                    && drag.Direction == PageTurnDirection.Forward && drag.Progress >= 0.5f,
                $"The drag from the bottom edge did not flip the month up over the top binding: {drag}.");
            Require(calendar.ActiveRenderBackend == PageRenderBackend.Gpu && calendar.RenderBackendFailure is null,
                $"The flip did not draw on the GPU: {calendar.ActiveRenderBackend}, {calendar.RenderBackendFailure}.");
            SendTouch(calendar, SKTouchAction.Released, target);
        }
        finally
        {
            calendar.PaintSurface -= onPaint;
        }

        await WaitUntilAsync(() => calendar.Controller.Snapshot.State == PageTurnState.Idle);
        Require(page.FindByName<Label>("PageCounterLabel").Text == "02 / 12" && page.FindByName<Label>("StatusLabel").Text == "Turn complete"
                && ReferenceEquals(calendar.FrontImage, images[1]) && ReferenceEquals(calendar.PreviousPageImage, images[0])
                && ReferenceEquals(calendar.UnderPageImage, images[2])
                && SemanticProperties.GetDescription(calendar) == CalendarCopy.Description(1)
                && page.FindByName<Button>("NextButton").IsEnabled && page.FindByName<Button>("PreviousButton").IsEnabled,
            $"Releasing the flipped month ended on {page.FindByName<Label>("PageCounterLabel").Text} ({page.FindByName<Label>("StatusLabel").Text}) without February.");
        results.Add("PASS D5 dragging the bottom edge flips January up over the top binding on the GPU and shows February");
    }

    private static async Task Next_and_previous_move_through_the_year(MainPage page, List<string> results)
    {
        var calendar = page.FindByName<PageTurnView>("CalendarPageView");
        var images = Images(page);
        var counter = page.FindByName<Label>("PageCounterLabel");
        var next = page.FindByName<Button>("NextButton");
        var previous = page.FindByName<Button>("PreviousButton");
        var motion = page.FindByName<Switch>("ReduceMotionSwitch");
        motion.IsToggled = true;
        try
        {
            Click(page, "PreviousButton");
            await WaitUntilAsync(() => calendar.Controller.Snapshot.State == PageTurnState.Idle && counter.Text == "01 / 12");
            Require(ReferenceEquals(calendar.FrontImage, images[0]) && next.IsEnabled && !previous.IsEnabled,
                "Previous did not return to January.");
            for (var month = 1; month < 12; month++)
            {
                Require(next.IsEnabled, $"Next unavailable before month {month + 1}.");
                Click(page, "NextButton");
                var expected = $"{month + 1:00} / 12";
                await WaitUntilAsync(() => calendar.Controller.Snapshot.State == PageTurnState.Idle && counter.Text == expected);
                Require(ReferenceEquals(calendar.FrontImage, images[month]) && page.FindByName<Label>("StatusLabel").Text == "Turn complete"
                        && SemanticProperties.GetDescription(calendar) == CalendarCopy.Description(month),
                    $"Next did not show {CalendarCopy.Months[month]}.");
            }

            Require(!next.IsEnabled && previous.IsEnabled && images.CreatedCount == 12,
                $"December is not the last month ({images.CreatedCount} months drawn).");
            for (var month = 10; month >= 0; month--)
            {
                Click(page, "PreviousButton");
                var expected = $"{month + 1:00} / 12";
                await WaitUntilAsync(() => calendar.Controller.Snapshot.State == PageTurnState.Idle && counter.Text == expected);
            }

            Require(ReferenceEquals(calendar.FrontImage, images[0]) && next.IsEnabled && !previous.IsEnabled,
                "Previous did not return through the year to January.");
        }
        finally
        {
            motion.IsToggled = false;
        }

        Require(calendar.LockedAnchor == PageAnchor.Top, $"The Calendar anchor changed to {calendar.LockedAnchor}.");
        results.Add("PASS D5 Next and Previous move through all twelve months to both ends through the shared completion path");
    }

    private static void Leaving_calendar_keeps_its_anchor_and_hides_it(MainPage page, List<string> results)
    {
        var calendar = page.FindByName<PageTurnView>("CalendarPageView");
        Click(page, "SingleSceneButton");
        page.FindByName<Picker>("AnchorPicker").SelectedIndex = 4;
        page.FindByName<Picker>("RatioPicker").SelectedIndex = 3;
        Require(!calendar.IsVisible && page.FindByName<PageTurnView>("SinglePageView").LockedAnchor == PageAnchor.Left
                && calendar.LockedAnchor == PageAnchor.Top && calendar.PageAspectRatio == CalendarPageImages.AspectRatio,
            $"Leaving Calendar left it shown, or the anchor and shape options changed it ({calendar.LockedAnchor}, {calendar.PageAspectRatio}).");
        Click(page, "CalendarSceneButton");
        Require(calendar.IsVisible && ReferenceEquals(page.FindByName<PageTurnView>("CalendarPageView"), calendar) && SceneFootprintTests.GpuSurfaces(page) == 2,
            "Re-opening Calendar created another view.");
        page.FindByName<Picker>("AnchorPicker").SelectedIndex = 0;
        page.FindByName<Picker>("RatioPicker").SelectedIndex = 2;
        Click(page, "SingleSceneButton");
        results.Add("PASS D5 Calendar keeps its top binding and page shape when the Anchor and Page shape options change, and re-opening reuses it");
    }

    // Every compact scene button must be reachable: none is squeezed, all lie
    // inside the scrollable row, and selecting a scene scrolls its button
    // fully into view, including the last one at phone width. The desktop
    // window is resized through its scene's size restrictions (Window setters
    // do not resize it), so the row is laid out by the real layout pass.
    private static async Task Compact_scene_row_reveals_every_scene_button(Window window, MainPage page, List<string> results)
    {
        var restrictions = ((UIWindow)window.Handler!.PlatformView!).WindowScene!.SizeRestrictions!;
        var (minimum, maximum) = (restrictions.MinimumSize, restrictions.MaximumSize);
        var uiWindow = (UIWindow)window.Handler!.PlatformView!;
        var original = uiWindow.Bounds.Size;
        var scroll = page.FindByName<ScrollView>("MobileSceneScroll");
        var row = page.FindByName<HorizontalStackLayout>("MobileSceneRow");
        var names = Enum.GetNames<ShowcaseScene>();
        var overflowed = false;
        async Task Resize(double width, double height)
        {
            restrictions.MinimumSize = restrictions.MaximumSize = new CGSize(width, height);
            // The window may settle a point off the requested size; the page follows it.
            bool Settled() => Math.Abs(uiWindow.Bounds.Width - width) <= 2 && Math.Abs(page.Width - uiWindow.Bounds.Width) < 1;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!Settled() && watch.Elapsed < UiTimeout) await Task.Delay(10);
            Require(Settled(), $"The window did not resize to {width}x{height}: page {page.Width}x{page.Height}, window {uiWindow.Bounds}.");
        }

        try
        {
            foreach (var width in new[] { 320d, 390d, 600d })
            {
                await Resize(width, 750);
                await WaitUntilAsync(() => scroll.Width > 0 && row.Children.All(child => child.Frame.Width > 0));
                Require(page.FindByName<Grid>("MobileFooter").IsVisible && !page.FindByName<Border>("DesktopSceneRail").IsVisible,
                    $"A {width}-point page did not use the compact layout.");
                overflowed |= row.Width > scroll.Width + 0.5;
                Require(row.Children.Count == names.Length, $"The compact scene row has {row.Children.Count} buttons for {names.Length} scenes.");
                // Walk right to the last scene, then back to the first, so both edges of the row are exercised.
                foreach (var name in names.Concat(names.Reverse()))
                {
                    var button = page.FindByName<Button>($"Mobile{name}SceneButton");
                    var desired = ((IView)button).Measure(double.PositiveInfinity, button.Height).Width;
                    Require(button.IsVisible && desired <= button.Width + 0.5 && button.Bounds.Right <= row.Width + 0.5,
                        $"\"{button.Text}\" at {width} points is squeezed or outside the scene row (needs {desired:F0}, has {button.Width:F0}, ends at {button.Bounds.Right:F0} of {row.Width:F0}).");
                    ((IButtonController)button).SendClicked();
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    while (!(scroll.ScrollX <= button.X + 0.5 && button.X + button.Width <= scroll.ScrollX + scroll.Width + 0.5))
                    {
                        Require(watch.Elapsed < UiTimeout,
                            $"Selecting \"{button.Text}\" at {width} points left it outside the visible row: button {button.X:F0}-{button.X + button.Width:F0}, visible {scroll.ScrollX:F0}-{scroll.ScrollX + scroll.Width:F0}, row {row.Width:F0}.");
                        await Task.Delay(10);
                    }
                }
            }
        }
        finally
        {
            ((IButtonController)page.FindByName<Button>("SingleSceneButton")).SendClicked();
            await Resize(original.Width, original.Height);
            restrictions.MinimumSize = minimum;
            restrictions.MaximumSize = maximum;
        }

        Require(overflowed, "No tested compact width made the scene row scroll, so the check proved nothing.");
        results.Add($"PASS D5 compact scene row at 320, 390 and 600 points: all {names.Length} scene buttons fit unsqueezed and selecting each scrolls it fully into view");
    }

    private static CalendarPageImages Images(MainPage page) =>
        (CalendarPageImages)typeof(MainPage).GetField("_calendarImages", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static void SendTouch(PageTurnView view, SKTouchAction action, SKPoint point) =>
        typeof(PageTurnView).GetMethod("OnTouch", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!
            .Invoke(view, [view, new SKTouchEventArgs(1, action, point, action != SKTouchAction.Released)]);
}
