using System.Reflection;
using Microsoft.Maui.Controls;
using PageCurl.Demo;
using PageCurl.Maui;
using SkiaSharp;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

// Plan item D8: page 7 keeps twice the pixel size of the other generated
// pages (its role in the scripted 20-turn run and the Benchmark scene), and
// now carries a map whose detail needs that size: halving it loses much more
// of the map than of the page's large heading and text.
internal static class DetailPageTests
{
    public static async Task RunAsync(Window window, List<string> results)
    {
        Detail_page_keeps_its_size_and_needs_it(results);
        await Single_and_benchmark_turn_the_detail_page(window, results);
    }

    private static void Detail_page_keeps_its_size_and_needs_it(List<string> results)
    {
        using var pages = DemoPageSet.Create();
        var detail = pages.Pages[DemoPageCopy.DetailPageIndex];
        Require(DemoPageCopy.DetailPageIndex == 6 && detail.Width == 1800 && detail.Height == 2400
                && pages.Pages.Where((_, index) => index != DemoPageCopy.DetailPageIndex).All(page => page.Width == 900 && page.Height == 1200),
            "The high-detail page is no longer page 7 at 1800x2400 beside 900x1200 pages.");

        const int scale = 2;
        var frame = DetailMapPage.Frame;
        var map = SKRectI.Create((int)frame.Left * scale, (int)frame.Top * scale, (int)frame.Width * scale, (int)frame.Height * scale);
        // The heading and text above the map: eyebrow, title, rule and body.
        var text = SKRectI.Create(map.Left, 80 * scale, map.Width, 430 * scale);
        var mapLoss = HalvingLoss(detail, map);
        var textLoss = HalvingLoss(detail, text);
        Require(mapLoss >= textLoss * 2,
            FormattableString.Invariant($"Halving the map loses {mapLoss:F2}, not at least twice the heading and text's {textLoss:F2}."));
        results.Add(FormattableString.Invariant(
            $"PASS D8 page 7 stays 1800x2400 (others 900x1200) and its map needs the size: halving it loses {mapLoss:F2} per channel vs {textLoss:F2} for the heading and text (limit 2x)"));
    }

    // Single and the Benchmark scene show page 7 as the generated 2x image.
    private static async Task Single_and_benchmark_turn_the_detail_page(Window window, List<string> results)
    {
        var page = new MainPage();
        window.Width = 1728;
        window.Height = 1000;
        window.Page = page;
        var motion = page.FindByName<Switch>("ReduceMotionSwitch");
        try
        {
            var single = page.FindByName<PageTurnView>("SinglePageView");
            await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
            motion.IsToggled = true;
            var counter = page.FindByName<Label>("PageCounterLabel");
            var generated = ((DemoPageSet)typeof(MainPage).GetField("_pageSet", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!).Pages;
            var detail = generated[DemoPageCopy.DetailPageIndex];
            foreach (var (scene, view) in new (string, Func<PageTurnView?>)[]
                     {
                         ("SingleSceneButton", () => single), ("BenchmarkSceneButton", () => page.BenchmarkPageView),
                     })
            {
                Click(page, scene);
                await WaitUntilAsync(() => view()?.LastContentViewport.IsValid == true && page.FindByName<Button>("NextButton").IsEnabled);
                for (var turn = 0; turn < 6; turn++)
                {
                    var expected = $"{turn + 2:00} / 08";
                    Click(page, "NextButton");
                    await WaitUntilAsync(() => counter.Text == expected && page.FindByName<Button>("NextButton").IsEnabled);
                }

                Require(ReferenceEquals(view()!.FrontImage, detail) && detail.Width == 1800,
                    $"{scene}: page 07 does not show the 1800x2400 detail page.");
            }

            results.Add("PASS D8 Single and Benchmark show page 07 as the 1800x2400 map page after Next");
        }
        finally
        {
            motion.IsToggled = false;
            window.Page = new ContentPage();
        }
    }

    // Mean channel difference between a region and the same region halved and
    // scaled back up (every second pixel): the detail half resolution loses.
    private static double HalvingLoss(SKImage image, SKRectI region)
    {
        using var subset = image.Subset(region);
        using var full = SKBitmap.FromImage(subset);
        using var half = new SKBitmap(region.Width / 2, region.Height / 2);
        using var back = new SKBitmap(region.Width, region.Height);
        var linear = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        Require(full.ScalePixels(half, linear) && half.ScalePixels(back, linear), "Could not resample the detail page.");
        double sum = 0;
        long count = 0;
        for (var y = 0; y < region.Height; y += 2)
        {
            for (var x = 0; x < region.Width; x += 2)
            {
                var a = full.GetPixel(x, y);
                var b = back.GetPixel(x, y);
                sum += (Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue)) / 3.0;
                count++;
            }
        }

        return sum / count;
    }
}
