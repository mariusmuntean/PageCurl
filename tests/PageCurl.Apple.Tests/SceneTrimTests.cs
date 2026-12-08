using System.Reflection;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Demo;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

// Plan item D1: the Spread and Content views are created on first open, within
// the scene-switch budget and with the current settings, so a launch owns one
// GPU surface. Single carries the former Backside scene's page-back choices:
// every backside mode is chosen, drawn on the GPU during a drag and kept
// through a completed turn.
internal static class SceneTrimTests
{
    public static async Task RunAsync(Window window, List<string> results)
    {
        var page = new MainPage();
        window.Width = 1728;
        window.Height = 1000;
        window.Page = page;
        try
        {
            await Scene_views_are_created_on_first_open(page, results);
            await Single_offers_every_backside_mode(page, results);
        }
        finally
        {
            window.Page = new ContentPage();
        }

        Scenes_opened_later_take_the_current_settings(results);
    }

    private static async Task Scene_views_are_created_on_first_open(MainPage page, List<string> results)
    {
        var single = page.FindByName<PageTurnView>("SinglePageView");
        var stage = page.FindByName<Grid>("StageHost");
        await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        Require(page.FindByName<View>("SpreadPageView") is null && page.FindByName<View>("ContentPageView") is null
                && stage.Children.Count(child => child is PageTurnView or PageSpreadView or PageCurlView) == 1,
            "The demo created a scene view before its scene was opened.");
        Require(SceneFootprintTests.GpuSurfaces(page) == 1,
            $"The demo launched with {SceneFootprintTests.GpuSurfaces(page)} GPU surfaces.");

        var timings = new List<string>();
        var surfaces = 1;
        foreach (var scene in new[] { "Spread", "Content" })
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Click(page, scene + "SceneButton");
            var handler = watch.Elapsed.TotalMilliseconds;
            // The first UI dispatch at least 1 ms after the handler returned.
            do await Task.Yield();
            while (watch.Elapsed.TotalMilliseconds < handler + 1);
            var dispatch = watch.Elapsed.TotalMilliseconds;
            Require(TimingBudget.Once(TimingBudget.Judging, $"First open of {scene}", results, TimingBudget.FirstOpenLimits, handler, dispatch),
                $"First open of {scene} exceeded the scene-switch budget: handler={handler:F1} dispatch={dispatch:F1}.");
            var view = page.FindByName<View>(scene + "PageView");
            Require(view is not null && view.IsVisible && ReferenceEquals(view.Parent, stage),
                $"Opening {scene} did not create and show its view.");
            surfaces++;
            await WaitUntilAsync(() => SceneFootprintTests.GpuSurfaces(page) == surfaces && page.FindByName<Button>("NextButton").IsEnabled);
            timings.Add(FormattableString.Invariant($"{scene} handler {handler:F1} ms, dispatch {dispatch:F1} ms"));
        }

        Click(page, "SingleSceneButton");
        Click(page, "SpreadSceneButton");
        Require(ReferenceEquals(page.FindByName<View>("SpreadPageView").Parent, stage)
                && stage.Children.Count(child => child is PageSpreadView) == 1 && SceneFootprintTests.GpuSurfaces(page) == 3,
            "Re-opening Spread created another view.");
        Click(page, "SingleSceneButton");
        results.Add($"PASS D1 the demo launches with one GPU surface; Spread and Content create their views on first open within the scene-switch budget ({string.Join("; ", timings)})");
    }

    // Settings changed before a scene first opens apply to its new view.
    private static void Scenes_opened_later_take_the_current_settings(List<string> results)
    {
        var page = new MainPage();
        page.FindByName<Picker>("AnchorPicker").SelectedIndex = 1;
        page.FindByName<Slider>("ThresholdSlider").Value = 0.3;
        page.FindByName<Switch>("FlickSwitch").IsToggled = false;
        page.FindByName<Switch>("ReduceMotionSwitch").IsToggled = true;
        page.FindByName<Picker>("RatioPicker").SelectedIndex = 3;
        page.FindByName<Switch>("PerformanceSwitch").IsToggled = true;
        page.FindByName<Switch>("SoftwareRenderingSwitch").IsToggled = true;
        page.FindByName<Switch>("MetalRenderingSwitch").IsToggled = true;
        page.FindByName<Switch>("ShaderLightingSwitch").IsToggled = true;
        Click(page, "SpreadSceneButton");
        var spread = page.FindByName<PageSpreadView>("SpreadPageView");
        Require(Math.Abs(spread.PageChangeThreshold - 0.3f) < 1e-4 && !spread.FlickEnabled && spread.ReduceMotion
                && spread.PageAspectRatio == 1f && spread.GutterWidth == 2,
            $"Spread opened with threshold {spread.PageChangeThreshold}, flicks {spread.FlickEnabled}, reduced motion {spread.ReduceMotion}, ratio {spread.PageAspectRatio}.");
        Require(Describe(spread.Overlay) == "Software/Metal/Shader", $"Spread opened with {Describe(spread.Overlay)}.");
        Click(page, "ContentSceneButton");
        var content = page.FindByName<PageCurlView>("ContentPageView");
        Require(content.LockedAnchor == PageAnchor.Top && Math.Abs(content.PageChangeThreshold - 0.3f) < 1e-4 && !content.FlickEnabled
                && content.ReduceMotion && content.PageAspectRatio == 1f && content.FrontContent is PageCurl.Demo.Views.InteractivePageView,
            $"Content opened with anchor {content.LockedAnchor}, threshold {content.PageChangeThreshold}, ratio {content.PageAspectRatio}, content {content.FrontContent?.GetType().Name}.");
        Require(Describe(content.Renderer) == "Software/Metal/Shader",
            $"Content opened with {Describe(content.Renderer)}.");
        page.FindByName<Switch>("PerformanceSwitch").IsToggled = false;
        Require(Describe(spread.Overlay) == "Auto/Auto/Auto" && Describe(content.Renderer) == "Auto/Auto/Auto",
            "Hiding the overlay did not return the scenes opened later to Auto.");
        results.Add("PASS D1 scenes opened after a settings change take the anchor, turn distance, flicks, motion, page shape, drawing, graphics view and lighting");

        static string Describe(PageTurnView renderer) => $"{renderer.RenderBackend}/{renderer.GpuApi}/{renderer.LightingQuality}";
    }

    private static async Task Single_offers_every_backside_mode(MainPage page, List<string> results)
    {
        var single = page.FindByName<PageTurnView>("SinglePageView");
        var options = page.FindByName<VerticalStackLayout>("BacksideOptions");
        var counter = page.FindByName<Label>("PageCounterLabel");
        var status = page.FindByName<Label>("StatusLabel");
        var motion = page.FindByName<Switch>("ReduceMotionSwitch");
        var pages = ((DemoPageSet)typeof(MainPage).GetField("_pageSet", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!).Pages;
        await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);

        Require(page.FindByName<Button>("BacksideSceneButton") is null && page.FindByName<Button>("MobileBacksideSceneButton") is null
                && page.FindByName<View>("BacksidePageView") is null,
            "The Backside scene is still present.");
        Require(options.IsVisible && single.BacksideMode == PageBacksideMode.MirroredFront && ReferenceEquals(single.BackImage, pages[0]),
            "Single does not start with its page-back options and the front reversed.");
        foreach (var scene in new[] { "Spread", "Content", "Benchmark" })
        {
            Click(page, scene + "SceneButton");
            Require(!options.IsVisible, $"The page-back options show in {scene}.");
        }
        Click(page, "SingleSceneButton");
        Require(options.IsVisible, "The page-back options are hidden in Single.");

        var selected = (Style)Application.Current!.Resources["CobaltButton"];
        foreach (var (button, mode) in new[]
        {
            ("ColorBackButton", PageBacksideMode.SolidColor),
            ("CustomBackButton", PageBacksideMode.CustomContent),
            ("MirrorBackButton", PageBacksideMode.MirroredFront),
        })
        {
            Click(page, button);
            var back = mode == PageBacksideMode.CustomContent ? 1 : 0;
            Require(single.BacksideMode == mode && ReferenceEquals(single.FrontImage, pages[0]) && ReferenceEquals(single.BackImage, pages[back])
                    && ReferenceEquals(page.FindByName<Button>(button).Style, selected),
                $"{button} set {single.BacksideMode} with back page {pages.ToList().IndexOf(single.BackImage!) + 1}.");
            if (mode == PageBacksideMode.SolidColor)
                Require(string.Equals(single.BacksideColor.ToArgbHex(), "#D5CBAF", StringComparison.OrdinalIgnoreCase), $"Color back is {single.BacksideColor.ToArgbHex()}.");

            // A drawn frame past the threshold shows the back on the GPU.
            await WaitUntilAsync(() => page.FindByName<Button>("NextButton").IsEnabled);
            var viewport = single.LastContentViewport;
            var grab = new SKPoint(viewport.Origin.X + viewport.Size.X - 1, viewport.Origin.Y + viewport.Size.Y * .5f);
            var painted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, _) =>
            {
                if (single.Controller.Snapshot.State == PageTurnState.Dragging) painted.TrySetResult();
            };
            single.PaintSurface += onPaint;
            try
            {
                SendTouch(single, SKTouchAction.Pressed, grab);
                SendTouch(single, SKTouchAction.Moved, new SKPoint(grab.X - viewport.Size.X * .7f, grab.Y + viewport.Size.Y * .1f));
                await painted.Task.WaitAsync(UiTimeout);
            }
            finally
            {
                single.PaintSurface -= onPaint;
                single.CancelInteraction();
            }
            Require(single.ActiveRenderBackend == PageRenderBackend.Gpu && single.RenderBackendFailure is null,
                $"{mode} back did not draw on the GPU: {single.ActiveRenderBackend}, {single.RenderBackendFailure}.");

            motion.IsToggled = true;
            try
            {
                await WaitUntilAsync(() => page.FindByName<Button>("NextButton").IsEnabled);
                Click(page, "NextButton");
                Require(counter.Text == "02 / 08" && status.Text == "Turn complete" && single.BacksideMode == mode
                        && ReferenceEquals(single.FrontImage, pages[1]) && ReferenceEquals(single.BackImage, pages[1 + back]),
                    $"{mode}: the turn ended on {counter.Text} ({status.Text}) with {single.BacksideMode}.");
                await WaitUntilAsync(() => page.FindByName<Button>("PreviousButton").IsEnabled);
                Click(page, "PreviousButton");
                Require(counter.Text == "01 / 08" && ReferenceEquals(single.BackImage, pages[back]),
                    $"{mode}: the return ended on {counter.Text}.");
            }
            finally { motion.IsToggled = false; }
            results.Add($"PASS D1 Single {mode} back is chosen, drawn on the GPU and kept through a turn");
        }
    }

    private static void SendTouch(PageTurnView view, SKTouchAction action, SKPoint point) =>
        typeof(PageTurnView).GetMethod("OnTouch", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!
            .Invoke(view, [view, new SKTouchEventArgs(1, action, point, action != SKTouchAction.Released)]);
}
