using System.Reflection;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Demo;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

// Plan item D1: Single carries the former Backside scene's page-back choices.
// Every backside mode is chosen, drawn on the GPU during a drag and kept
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
            await Single_offers_every_backside_mode(page, results);
        }
        finally
        {
            window.Page = new ContentPage();
        }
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
