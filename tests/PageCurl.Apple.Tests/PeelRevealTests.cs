using System.Reflection;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Demo;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

// Plan item D4: the Peel scene is a sticky note pinned at its top-left corner.
// It is created on first open; a drag from the free corner peels the note
// around the pinned corner (a cone) to reveal the answer, and Next and
// Previous reveal and restore it through the same completion path.
internal static class PeelRevealTests
{
    public static async Task RunAsync(Window window, List<string> results)
    {
        var page = new MainPage();
        window.Width = 1728;
        window.Height = 1000;
        window.Page = page;
        try
        {
            await Peel_is_created_on_first_open_with_a_pinned_corner(page, results);
            await Dragging_the_free_corner_peels_the_note_to_reveal_the_answer(page, results);
            await Next_and_previous_reveal_and_restore_the_note(page, results);
            Leaving_peel_keeps_its_anchor_and_hides_it(page, results);
        }
        finally
        {
            window.Page = new ContentPage();
        }
    }

    private static async Task Peel_is_created_on_first_open_with_a_pinned_corner(MainPage page, List<string> results)
    {
        var single = page.FindByName<PageTurnView>("SinglePageView");
        var stage = page.FindByName<Grid>("StageHost");
        await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        Require(page.FindByName<View>("PeelPageView") is null && SceneFootprintTests.GpuSurfaces(page) == 1,
            $"The demo created the Peel view before it was opened ({SceneFootprintTests.GpuSurfaces(page)} GPU surfaces).");

        foreach (var name in new[] { "PeelSceneButton", "MobilePeelSceneButton" })
        {
            var button = page.FindByName<Button>(name);
            if (!button.IsVisible) continue;
            var desired = ((IView)button).Measure(double.PositiveInfinity, button.Height).Width;
            Require(desired <= button.Width + 0.5, $"\"{button.Text}\" needs {desired:F0} of {button.Width:F0} points in the scene rail.");
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Click(page, "PeelSceneButton");
        var handler = watch.Elapsed.TotalMilliseconds;
        do await Task.Yield();
        while (watch.Elapsed.TotalMilliseconds < handler + 1);
        var dispatch = watch.Elapsed.TotalMilliseconds;
        Require(TimingBudget.Once(TimingBudget.Judging, "First open of Peel", results, TimingBudget.FirstOpenLimits, handler, dispatch),
            $"First open of Peel exceeded the scene-switch budget: handler={handler:F1} dispatch={dispatch:F1}.");

        var peel = page.FindByName<PageTurnView>("PeelPageView");
        var images = Images(page);
        Require(peel is not null && peel.IsVisible && ReferenceEquals(peel.Parent, stage) && !single.IsVisible,
            "Opening Peel did not create and show its view alone.");
        Require(peel!.LockedAnchor == PageAnchor.TopLeft && peel.PageAspectRatio == 1f
                && peel.BacksideMode == PageBacksideMode.SolidColor
                && ReferenceEquals(peel.FrontImage, images.Note) && ReferenceEquals(peel.UnderPageImage, images.Answer),
            $"Peel opened with anchor {peel.LockedAnchor}, ratio {peel.PageAspectRatio}, back {peel.BacksideMode}, or without the note over the answer.");
        Require(!page.FindByName<VerticalStackLayout>("AnchorOptions").IsVisible && !page.FindByName<VerticalStackLayout>("RatioOptions").IsVisible
                && page.FindByName<Label>("SceneTitleLabel").Text == "Peel to reveal"
                && page.FindByName<Label>("PageCounterLabel").Text == "01 / 02"
                && SemanticProperties.GetDescription(peel)?.Contains(PeelNoteCopy.Question, StringComparison.Ordinal) == true,
            "Peel shows options it ignores, or its title, counter or description is wrong.");
        await WaitUntilAsync(() => SceneFootprintTests.GpuSurfaces(page) == 2 && peel.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        results.Add(FormattableString.Invariant(
            $"PASS D4 Peel is created on first open (handler {handler:F1} ms, dispatch {dispatch:F1} ms) with the note pinned at its top-left corner over the answer"));
    }

    private static async Task Dragging_the_free_corner_peels_the_note_to_reveal_the_answer(MainPage page, List<string> results)
    {
        var peel = page.FindByName<PageTurnView>("PeelPageView");
        var images = Images(page);
        var viewport = peel.LastContentViewport;
        var corner = new SKPoint(viewport.Origin.X + viewport.Size.X - 1, viewport.Origin.Y + viewport.Size.Y - 1);
        var target = new SKPoint(viewport.Origin.X + viewport.Size.X * .15f, viewport.Origin.Y + viewport.Size.Y * .15f);
        var painted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, _) =>
        {
            if (peel.Controller.Snapshot.State == PageTurnState.Dragging) painted.TrySetResult();
        };
        peel.PaintSurface += onPaint;
        try
        {
            SendTouch(peel, SKTouchAction.Pressed, corner);
            SendTouch(peel, SKTouchAction.Moved, new SKPoint((corner.X + target.X) / 2, (corner.Y + target.Y) / 2));
            SendTouch(peel, SKTouchAction.Moved, target);
            await painted.Task.WaitAsync(UiTimeout);
            var drag = peel.Controller.Snapshot;
            Require(drag.State == PageTurnState.Dragging && drag.LockedAnchor == PageAnchor.TopLeft
                    && drag.Direction == PageTurnDirection.Forward && drag.Progress >= 0.5f,
                $"The drag from the free corner did not peel forward around the pinned corner: {drag}.");
            Require(peel.ActiveRenderBackend == PageRenderBackend.Gpu && peel.RenderBackendFailure is null,
                $"The peel did not draw on the GPU: {peel.ActiveRenderBackend}, {peel.RenderBackendFailure}.");
            SendTouch(peel, SKTouchAction.Released, target);
        }
        finally
        {
            peel.PaintSurface -= onPaint;
        }

        await WaitUntilAsync(() => peel.Controller.Snapshot.State == PageTurnState.Idle);
        Require(page.FindByName<Label>("PageCounterLabel").Text == "02 / 02" && page.FindByName<Label>("StatusLabel").Text == "Turn complete"
                && ReferenceEquals(peel.FrontImage, images.Answer) && ReferenceEquals(peel.PreviousPageImage, images.Note)
                && SemanticProperties.GetDescription(peel)?.Contains(PeelNoteCopy.Answer, StringComparison.Ordinal) == true
                && !page.FindByName<Button>("NextButton").IsEnabled && page.FindByName<Button>("PreviousButton").IsEnabled,
            $"Releasing the peeled note ended on {page.FindByName<Label>("PageCounterLabel").Text} ({page.FindByName<Label>("StatusLabel").Text}) without the answer.");
        results.Add("PASS D4 dragging the free corner peels the note around its pinned top-left corner on the GPU and reveals the answer");
    }

    private static async Task Next_and_previous_reveal_and_restore_the_note(MainPage page, List<string> results)
    {
        var peel = page.FindByName<PageTurnView>("PeelPageView");
        var images = Images(page);
        var counter = page.FindByName<Label>("PageCounterLabel");
        var motion = page.FindByName<Switch>("ReduceMotionSwitch");
        motion.IsToggled = true;
        try
        {
            Click(page, "PreviousButton");
            await WaitUntilAsync(() => peel.Controller.Snapshot.State == PageTurnState.Idle && counter.Text == "01 / 02");
            Require(ReferenceEquals(peel.FrontImage, images.Note) && page.FindByName<Button>("NextButton").IsEnabled
                    && !page.FindByName<Button>("PreviousButton").IsEnabled
                    && SemanticProperties.GetDescription(peel)?.Contains(PeelNoteCopy.Question, StringComparison.Ordinal) == true,
                "Previous did not stick the note back.");
            Click(page, "NextButton");
            await WaitUntilAsync(() => peel.Controller.Snapshot.State == PageTurnState.Idle && counter.Text == "02 / 02");
            Require(ReferenceEquals(peel.FrontImage, images.Answer) && page.FindByName<Label>("StatusLabel").Text == "Turn complete",
                "Next did not reveal the answer.");
            Click(page, "PreviousButton");
            await WaitUntilAsync(() => peel.Controller.Snapshot.State == PageTurnState.Idle && counter.Text == "01 / 02");
        }
        finally
        {
            motion.IsToggled = false;
        }

        Require(peel.LockedAnchor == PageAnchor.TopLeft, $"The Peel anchor changed to {peel.LockedAnchor}.");
        results.Add("PASS D4 Next reveals the answer and Previous sticks the note back through the shared completion path");
    }

    private static void Leaving_peel_keeps_its_anchor_and_hides_it(MainPage page, List<string> results)
    {
        var peel = page.FindByName<PageTurnView>("PeelPageView");
        Click(page, "SingleSceneButton");
        page.FindByName<Picker>("AnchorPicker").SelectedIndex = 1;
        page.FindByName<Picker>("RatioPicker").SelectedIndex = 1;
        Require(!peel.IsVisible && page.FindByName<PageTurnView>("SinglePageView").LockedAnchor == PageAnchor.Top
                && peel.LockedAnchor == PageAnchor.TopLeft && peel.PageAspectRatio == 1f,
            $"Leaving Peel left it shown, or the anchor and shape options changed it ({peel.LockedAnchor}, {peel.PageAspectRatio}).");
        Click(page, "PeelSceneButton");
        Require(peel.IsVisible && ReferenceEquals(page.FindByName<PageTurnView>("PeelPageView"), peel) && SceneFootprintTests.GpuSurfaces(page) == 2,
            "Re-opening Peel created another view.");
        page.FindByName<Picker>("AnchorPicker").SelectedIndex = 0;
        page.FindByName<Picker>("RatioPicker").SelectedIndex = 2;
        Click(page, "SingleSceneButton");
        results.Add("PASS D4 Peel keeps its pinned corner and square shape when the Anchor and Page shape options change, and re-opening reuses it");
    }

    private static PeelNoteImages Images(MainPage page) =>
        (PeelNoteImages)typeof(MainPage).GetField("_peelImages", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static void SendTouch(PageTurnView view, SKTouchAction action, SKPoint point) =>
        typeof(PageTurnView).GetMethod("OnTouch", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!
            .Invoke(view, [view, new SKTouchEventArgs(1, action, point, action != SKTouchAction.Released)]);
}
