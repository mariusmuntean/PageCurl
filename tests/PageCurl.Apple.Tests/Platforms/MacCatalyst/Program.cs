using Foundation;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;
using SkiaSharp.Views.Maui.Controls.Hosting;
using UIKit;
using AVKit;
using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Core.Handlers;
using PageCurl.Maui;

namespace PageCurl.Apple.Tests;

public static class Program
{
    public static void Main(string[] args) => UIApplication.Main(args, null, typeof(TestDelegate));
}

[Register("TestDelegate")]
public sealed class TestDelegate : MauiUIApplicationDelegate
{
    protected override MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder()
            .UseMauiApp<TestApp>().UseSkiaSharp().UseMauiCommunityToolkitMediaElement();
        // Optional second pass: every PageTurnView (demo scenes included) through
        // the PageCurl handler that UsePageCurl() registers (plan item R4).
        // PAGECURL_FIXTURE_METAL=1 also resolves GpuApi.Auto to the Metal
        // surface, so every view draws through it (plan item R5).
        var metal = Environment.GetEnvironmentVariable("PAGECURL_FIXTURE_METAL") == "1";
        if (metal || Environment.GetEnvironmentVariable("PAGECURL_FIXTURE_USE_PAGECURL") == "1") builder.UsePageCurl();
        if (metal) PageTurnViewHandler.AutoGpuApi = PageGpuApi.Metal;
        // The fixture measures PageCurl, not AVKit. On the hosted runner,
        // mediaanalysisd (Live Text/Visual Look Up frame analysis of paused
        // native video) and siriactionsd/BackgroundShortcutRunner took 26-58 %
        // of the 3 vCPUs right after the video suites, while the queued
        // scene-switch checks ran. Turn off frame analysis and Now Playing
        // publication for the fixture's players; playback is unchanged.
        MediaElementHandler.PropertyMapper.AppendToMapping("PageCurlFixtureSystemServices", (handler, _) =>
        {
            foreach (var view in handler.PlatformView.Subviews)
            {
                if (view.NextResponder is not AVPlayerViewController controller) continue;
                controller.AllowsVideoFrameAnalysis = false;
                controller.UpdatesNowPlayingInfoCenter = false;
            }
        });
        return builder.Build();
    }
}

public sealed class TestApp : PageCurl.Demo.App
{
    protected override Window CreateWindow(IActivationState? activationState) =>
        Environment.GetEnvironmentVariable("PAGECURL_READER_PREVIEW") is not null
            ? new Window(new ReaderApp.ReaderPage()) { Title = "Small reader", Width = 1000, Height = 800 }
            : new Window(new FixturePage());
}

[Register("FixtureSceneDelegate")]
public sealed class FixtureSceneDelegate : MauiUISceneDelegate { }
