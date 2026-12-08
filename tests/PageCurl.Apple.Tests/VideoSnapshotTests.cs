using System.Reflection;
using AVFoundation;
using AVKit;
using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Views;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Demo;
using PageCurl.Demo.Views;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using UIKit;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

// Plan item D2: the Video caption says what a turn shows, and it is true: the
// curl draws the stored still while the video keeps playing.
internal static class VideoSnapshotTests
{
    public static async Task RunAsync(Window window, List<string> results)
    {
        var page = new MainPage();
        window.Page = page;
        try
        {
            await A_video_turn_shows_the_stored_still(page, results);
        }
        finally
        {
            window.Page = new ContentPage();
        }
    }

    private static async Task A_video_turn_shows_the_stored_still(MainPage page, List<string> results)
    {
        await WaitUntilAsync(() => page.FindByName<Button>("NextButton").IsEnabled);
        Click(page, "ContentSceneButton");
        Click(page, "VideoContentButton");
        var content = page.FindByName<PageCurlView>("ContentPageView");
        var video = (VideoPosterPageView)content.FrontContent!;
        var layers = (Grid)video.Content;
        var media = layers.Children.OfType<MediaElement>().Single();
        await WaitUntilAsync(() => SnapshotReady(content) && media.CurrentState == MediaElementState.Playing);

        var note = layers.Children.OfType<Border>().Single().Content is VerticalStackLayout stack
            ? stack.Children.OfType<Label>().SingleOrDefault(label => label.Text == VideoPosterPageView.TurnNote)
            : null;
        Require(note is { IsVisible: true } && note.Width > 0 && note.Height > 0,
            "The Video caption does not say what a turn shows.");

        var player = ((UIView)media.Handler!.PlatformView!).Subviews.Select(view => view.NextResponder)
            .OfType<AVPlayerViewController>().Single().Player!;
        var still = content.Renderer.FrontImage!;
        var zone = ((IVisualTreeElement)content).GetVisualTreeDescendants().OfType<SKCanvasView>()
            .Single(view => view.BindingContext is PageAnchor.Right);
        var canvas = zone.CanvasSize;
        var playedBefore = player.CurrentTime.Seconds;
        Touch(content, zone, SKTouchAction.Pressed, new SKPoint(canvas.Width - 1, canvas.Height / 2));
        try
        {
            Touch(content, zone, SKTouchAction.Moved, new SKPoint(-canvas.Width * 2, canvas.Height / 2));
            Require(content.Renderer.Controller.Snapshot.State == PageTurnState.Dragging && content.Renderer.IsVisible,
                "The Video page did not start a turn.");
            await WaitUntilAsync(() => player.CurrentTime.Seconds > playedBefore + .3);
            Require(content.Renderer.Controller.Snapshot.State == PageTurnState.Dragging
                    && ReferenceEquals(content.Renderer.FrontImage, still),
                "The turn did not draw the stored still while the video played.");
        }
        finally
        {
            Touch(content, zone, SKTouchAction.Cancelled, new SKPoint(-canvas.Width * 2, canvas.Height / 2));
        }
        await WaitUntilAsync(() => content.Renderer.Controller.Snapshot.State == PageTurnState.Idle);
        results.Add(FormattableString.Invariant(
            $"PASS D2 the Video caption says a turn shows a still, and a turn draws the stored still while playback advances ({playedBefore:F2} s to {player.CurrentTime.Seconds:F2} s)"));
    }

    private static void Touch(PageCurlView view, SKCanvasView zone, SKTouchAction action, SKPoint point) =>
        typeof(PageCurlView).GetMethod("OnActivationTouch", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(view, [zone, new SKTouchEventArgs(1, action, point, action is SKTouchAction.Pressed or SKTouchAction.Moved)]);
}
