using System.Reflection;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Demo;
using PageCurl.Demo.Views;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

// Plan item D6: the Magazine scene is a spread whose pictures run across both
// pages. It is created on first open; each page shows one half of its
// spread's picture edge to edge, so the turning sheet carries the next
// picture's left half on its back, and Next and Previous walk the issue on
// the same completion path.
internal static class MagazineSpreadTests
{
    public static async Task RunAsync(Window window, List<string> results)
    {
        var page = new MainPage();
        window.Width = 1728;
        window.Height = 1000;
        window.Page = page;
        try
        {
            await Magazine_is_created_on_first_open(page, results);
            await Pictures_run_edge_to_edge_across_the_fold(page, results);
            await Next_and_previous_walk_the_issue(page, results);
            Leaving_magazine_keeps_its_page_shape_and_hides_it(page, results);
        }
        finally
        {
            window.Page = new ContentPage();
        }
    }

    private static async Task Magazine_is_created_on_first_open(MainPage page, List<string> results)
    {
        var single = page.FindByName<PageTurnView>("SinglePageView");
        var stage = page.FindByName<Grid>("StageHost");
        await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        Require(page.FindByName<View>("MagazinePageView") is null && SceneFootprintTests.GpuSurfaces(page) == 1,
            $"The demo created the Magazine view before it was opened ({SceneFootprintTests.GpuSurfaces(page)} GPU surfaces).");

        foreach (var name in new[] { "MagazineSceneButton", "MobileMagazineSceneButton" })
        {
            var button = page.FindByName<Button>(name);
            if (!button.IsVisible) continue;
            var desired = ((IView)button).Measure(double.PositiveInfinity, button.Height).Width;
            Require(desired <= button.Width + 0.5, $"\"{button.Text}\" needs {desired:F0} of {button.Width:F0} points in the scene rail.");
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Click(page, "MagazineSceneButton");
        var handler = watch.Elapsed.TotalMilliseconds;
        do await Task.Yield();
        while (watch.Elapsed.TotalMilliseconds < handler + 1);
        var dispatch = watch.Elapsed.TotalMilliseconds;
        Require(TimingBudget.Once(TimingBudget.Judging, "First open of Magazine", results, TimingBudget.FirstOpenLimits, handler, dispatch),
            $"First open of Magazine exceeded the scene-switch budget: handler={handler:F1} dispatch={dispatch:F1}.");

        var magazine = page.FindByName<PageSpreadView>("MagazinePageView");
        var images = Images(page);
        Require(magazine is not null && magazine.IsVisible && ReferenceEquals(magazine.Parent, stage) && !single.IsVisible,
            "Opening Magazine did not create and show its spread alone.");
        Require(magazine!.PageAspectRatio == MagazineSpreadImages.PageAspectRatio && images.CreatedCount == 2
                && Shows(magazine.LeftContent, images[0], 0) && Shows(magazine.RightContent, images[0], 1)
                && Shows(magazine.NextLeftContent, images[1], 0) && Shows(magazine.NextRightContent, images[1], 1)
                && magazine.PreviousLeftContent is null && magazine.PreviousRightContent is null,
            $"Magazine opened with ratio {magazine.PageAspectRatio}, {images.CreatedCount} pictures drawn, or without the halves of the first two pictures.");
        Require(!page.FindByName<VerticalStackLayout>("AnchorOptions").IsVisible && !page.FindByName<VerticalStackLayout>("RatioOptions").IsVisible
                && page.FindByName<Label>("SceneTitleLabel").Text == "Magazine spread"
                && page.FindByName<Label>("PageCounterLabel").Text == "01–02 / 08"
                && SemanticProperties.GetDescription(magazine) == MagazineCopy.Description(0),
            "Magazine shows options it ignores, or its title, counter or description is wrong.");
        await WaitUntilAsync(() => SceneFootprintTests.GpuSurfaces(page) == 2 && magazine.CanTurnForward && page.FindByName<Button>("NextButton").IsEnabled);
        // A page draws no more pixels than its half of the picture has (here
        // the page is wider than 720 points, so one pixel per point).
        var left = (ImageSliceView)magazine.LeftContent!;
        var native = (UIKit.UIView)left.Handler!.PlatformView!;
        var expected = Math.Clamp(MagazineSpreadImages.Width / 2d / left.Width, 1, (double)native.TraitCollection.DisplayScale);
        Require(Math.Abs((double)native.ContentScaleFactor - expected) < 0.01,
            FormattableString.Invariant($"A {left.Width:F0}-point magazine page draws at {native.ContentScaleFactor:F2}x, not {expected:F2}x."));
        results.Add(FormattableString.Invariant(
            $"PASS D6 Magazine is created on first open (handler {handler:F1} ms, dispatch {dispatch:F1} ms) with one picture per spread, drawing only the first two"));
    }

    // The snapshots the library turns are compared with the halves of the
    // pictures at a 12x12 grid reaching 4% from every edge: each page must
    // show its own half edge to edge (full bleed, no margins), and the wrong
    // half must differ several times more.
    private static async Task Pictures_run_edge_to_edge_across_the_fold(MainPage page, List<string> results)
    {
        var magazine = page.FindByName<PageSpreadView>("MagazinePageView");
        var overlay = magazine.Overlay;
        var images = Images(page);
        var painted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, _) =>
        {
            if (overlay.Controller.Snapshot.State == PageTurnState.Dragging) painted.TrySetResult();
        };
        var checks = new List<string>();
        // Navigation needs only the faces a turn reveals; the sheet's back
        // faces may still be capturing. Wait for every page.
        await magazine.RefreshSnapshotAsync();
        overlay.PaintSurface += onPaint;
        try
        {
            var (zone, grab, pulled) = Drag(magazine, PageTurnDirection.Forward, .7f);
            Touch(magazine, zone, SKTouchAction.Pressed, grab);
            Require(overlay.Controller.Snapshot.State == PageTurnState.Dragging, "The right page's outer edge did not start a turn.");
            checks.Add(Matches("right page", overlay.FrontImage, images[0], 1));
            checks.Add(Matches("sheet back", overlay.BackImage, images[1], 0));
            checks.Add(Matches("next right page", overlay.UnderPageImage, images[1], 1));
            Touch(magazine, zone, SKTouchAction.Moved, pulled);
            await painted.Task.WaitAsync(UiTimeout);
            Require(overlay.ActiveRenderBackend == PageRenderBackend.Gpu && overlay.RenderBackendFailure is null,
                $"The turn did not draw on the GPU: {overlay.ActiveRenderBackend}, {overlay.RenderBackendFailure}.");
            Touch(magazine, zone, SKTouchAction.Released, pulled);
        }
        finally
        {
            overlay.PaintSurface -= onPaint;
        }

        await WaitUntilAsync(() => overlay.Controller.Snapshot.State == PageTurnState.Idle);
        Require(page.FindByName<Label>("PageCounterLabel").Text == "03–04 / 08" && page.FindByName<Label>("StatusLabel").Text == "Turn complete"
                && Shows(magazine.LeftContent, images[1], 0) && Shows(magazine.RightContent, images[1], 1)
                && Shows(magazine.PreviousRightContent, images[0], 1) && images.CreatedCount == 3
                && SemanticProperties.GetDescription(magazine) == MagazineCopy.Description(1),
            $"Releasing the turned sheet ended on {page.FindByName<Label>("PageCounterLabel").Text} ({page.FindByName<Label>("StatusLabel").Text}) without the second picture.");

        // The left page of the new spread continues the picture the sheet's back brought.
        await WaitUntilAsync(() => magazine.CanTurnBackward && magazine.CanTurnForward);
        await magazine.RefreshSnapshotAsync();
        var (backZone, backGrab, _) = Drag(magazine, PageTurnDirection.Backward, .2f);
        Touch(magazine, backZone, SKTouchAction.Pressed, backGrab);
        Require(overlay.Controller.Snapshot.State == PageTurnState.Dragging, "The left page's outer edge did not start a turn.");
        checks.Add(Matches("left page", overlay.FrontImage, images[1], 0));
        checks.Add(Matches("previous sheet back", overlay.BackImage, images[0], 1));
        Touch(magazine, backZone, SKTouchAction.Cancelled, backGrab);
        await WaitUntilAsync(() => overlay.Controller.Snapshot.State == PageTurnState.Idle);
        Require(page.FindByName<Label>("PageCounterLabel").Text == "03–04 / 08", "Cancelling the backward probe changed the spread.");
        results.Add($"PASS D6 every page snapshot shows its half of the picture edge to edge, so pictures run across the fold and the turning sheet carries the next one ({string.Join("; ", checks)})");
    }

    private static async Task Next_and_previous_walk_the_issue(MainPage page, List<string> results)
    {
        var magazine = page.FindByName<PageSpreadView>("MagazinePageView");
        var images = Images(page);
        var counter = page.FindByName<Label>("PageCounterLabel");
        var next = page.FindByName<Button>("NextButton");
        var previous = page.FindByName<Button>("PreviousButton");
        var motion = page.FindByName<Switch>("ReduceMotionSwitch");
        string Counter(int spread) => $"{spread * 2 + 1:00}–{spread * 2 + 2:00} / 08";
        motion.IsToggled = true;
        try
        {
            await WaitUntilAsync(() => previous.IsEnabled);
            Click(page, "PreviousButton");
            await WaitUntilAsync(() => counter.Text == Counter(0) && next.IsEnabled);
            Require(!previous.IsEnabled && Shows(magazine.LeftContent, images[0], 0), "Previous did not return to the first spread.");
            for (var spread = 1; spread < MagazineCopy.Stories.Count; spread++)
            {
                await WaitUntilAsync(() => next.IsEnabled);
                Click(page, "NextButton");
                var expected = Counter(spread);
                await WaitUntilAsync(() => counter.Text == expected && previous.IsEnabled);
                Require(Shows(magazine.LeftContent, images[spread], 0) && Shows(magazine.RightContent, images[spread], 1)
                        && page.FindByName<Label>("StatusLabel").Text == "Turn complete"
                        && SemanticProperties.GetDescription(magazine) == MagazineCopy.Description(spread),
                    $"Next did not show {MagazineCopy.Stories[spread].Headline}.");
            }

            Require(!next.IsEnabled && images.CreatedCount == MagazineCopy.Stories.Count && magazine.NextLeftContent is null,
                $"The last spread is not the end ({images.CreatedCount} pictures drawn).");
            for (var spread = MagazineCopy.Stories.Count - 2; spread >= 0; spread--)
            {
                await WaitUntilAsync(() => previous.IsEnabled);
                Click(page, "PreviousButton");
                var expected = Counter(spread);
                await WaitUntilAsync(() => counter.Text == expected);
            }

            await WaitUntilAsync(() => next.IsEnabled);
            Require(Shows(magazine.LeftContent, images[0], 0) && !previous.IsEnabled, "Previous did not return through the issue to the first spread.");
        }
        finally
        {
            motion.IsToggled = false;
        }

        results.Add($"PASS D6 Next and Previous walk all {MagazineCopy.Stories.Count} spreads to both ends through the shared completion path");
    }

    private static void Leaving_magazine_keeps_its_page_shape_and_hides_it(MainPage page, List<string> results)
    {
        var magazine = page.FindByName<PageSpreadView>("MagazinePageView");
        Click(page, "SingleSceneButton");
        page.FindByName<Picker>("RatioPicker").SelectedIndex = 3;
        Require(!magazine.IsVisible && magazine.PageAspectRatio == MagazineSpreadImages.PageAspectRatio,
            $"Leaving Magazine left it shown, or the Page shape option changed it ({magazine.PageAspectRatio}).");
        Click(page, "MagazineSceneButton");
        Require(magazine.IsVisible && ReferenceEquals(page.FindByName<PageSpreadView>("MagazinePageView"), magazine) && SceneFootprintTests.GpuSurfaces(page) == 2,
            "Re-opening Magazine created another view.");
        page.FindByName<Picker>("RatioPicker").SelectedIndex = 2;
        Click(page, "SingleSceneButton");
        results.Add("PASS D6 Magazine keeps its page shape when the Page shape option changes, and re-opening reuses it");
    }

    private static bool Shows(View? content, SKImage picture, int slice) =>
        content is ImageSliceView view && view.Slice == slice && view.SliceCount == 2
        && ReferenceEquals(typeof(ImageSliceView).GetField("_image", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view), picture);

    private static string Matches(string name, SKImage? snapshot, SKImage picture, int slice)
    {
        Require(snapshot is not null, $"The {name} has no snapshot.");
        var right = MeanDifference(snapshot!, picture, slice);
        var wrong = MeanDifference(snapshot!, picture, 1 - slice);
        Require(right <= 12 && wrong >= right * 3,
            FormattableString.Invariant($"The {name} snapshot does not show its half of the picture edge to edge: difference {right:F1} from it, {wrong:F1} from the other half."));
        return FormattableString.Invariant($"{name} {right:F1} vs {wrong:F1}");
    }

    // Mean per-channel difference between a snapshot and the half of the
    // picture its page draws, sampled on a 12x12 grid.
    private static double MeanDifference(SKImage snapshot, SKImage picture, int slice)
    {
        using var shown = SKBitmap.FromImage(snapshot);
        using var source = SKBitmap.FromImage(picture);
        var crop = ImageSliceView.FillCrop(ImageSliceView.SourceRect(picture, slice, 2), new SKSize(shown.Width, shown.Height));
        double total = 0;
        const int grid = 12;
        for (var i = 0; i < grid; i++)
        {
            for (var j = 0; j < grid; j++)
            {
                var u = .04f + .92f * i / (grid - 1);
                var v = .04f + .92f * j / (grid - 1);
                var a = shown.GetPixel((int)(u * (shown.Width - 1)), (int)(v * (shown.Height - 1)));
                var b = source.GetPixel((int)(crop.Left + u * (crop.Width - 1)), (int)(crop.Top + v * (crop.Height - 1)));
                total += (Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue)) / 3.0;
            }
        }

        return total / (grid * grid);
    }

    private static LazyImageSet Images(MainPage page) =>
        (LazyImageSet)typeof(MainPage).GetField("_magazineImages", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    // A drag from the outer edge of the right (forward) or left (backward) page.
    private static (SKCanvasView Zone, SKPoint Grab, SKPoint Pulled) Drag(PageSpreadView spread, PageTurnDirection direction, float progress)
    {
        var frame = (Grid)spread.Children.Single();
        var zone = frame.Children.OfType<SKCanvasView>().Single(view => Equals(view.BindingContext, direction));
        var scale = zone.CanvasSize.Width > 0 ? zone.CanvasSize.Width / zone.Width : 1;
        var forward = direction == PageTurnDirection.Forward;
        var grab = new SKPoint((float)((forward ? zone.Width - 1 : 1) * scale), (float)(zone.Height * .5 * scale));
        var pull = (float)(frame.Width * progress * scale);
        return (zone, grab, new SKPoint(forward ? grab.X - pull : grab.X + pull, grab.Y));
    }

    private static void Touch(PageSpreadView spread, SKCanvasView zone, SKTouchAction action, SKPoint point) =>
        typeof(PageSpreadView).GetMethod("OnActivationTouch", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(spread, [zone, new SKTouchEventArgs(61, action, point, action is SKTouchAction.Pressed or SKTouchAction.Moved)]);
}
