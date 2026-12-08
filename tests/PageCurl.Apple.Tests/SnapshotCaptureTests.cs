using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using CoreGraphics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using PageCurl.Maui;
using SkiaSharp;
using UIKit;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

/// <summary>
/// Plan item R3 on Mac Catalyst: the single-pass snapshot (one draw straight into
/// the sRGB BGRA buffer the image wraps) matches the previous three-pass capture
/// in size and pixels, keeps cancellation, owns and frees its buffer, honours the
/// optional resolution cap, and is timed against the three-pass path.
/// </summary>
internal static class SnapshotCaptureTests
{
    private static readonly FieldInfo SnapshotterField =
        typeof(PageCurlView).GetField("_snapshotter", BindingFlags.Instance | BindingFlags.NonPublic)!;

    public static async Task RunAsync(Window window, List<string> results)
    {
        var singlePass = PageContentSnapshotter.SinglePassByDefault;
        var afterUpdates = PageContentSnapshotter.AfterScreenUpdatesByDefault;
        var rendererCap = PageContentSnapshotter.CapToRendererPixelSizeByDefault;
        Require(singlePass && afterUpdates && !rendererCap, "R3 defaults changed.");
        try
        {
            Three_pass_format_uses_the_standard_range(results);
            await Single_pass_matches_three_pass(window, results);
            await Cancellation_during_the_draw_is_unchanged(window, results);
            await Single_pass_image_owns_and_frees_its_pixels(window, results);
            await Resolution_cap_fits_the_image(window, results);
            await Renderer_cap_is_opt_in(window, results);
            await Capture_timing(window, results);
        }
        finally
        {
            PageContentSnapshotter.SinglePassByDefault = singlePass;
            PageContentSnapshotter.AfterScreenUpdatesByDefault = afterUpdates;
            PageContentSnapshotter.CapToRendererPixelSizeByDefault = rendererCap;
        }
    }

    /// <summary>
    /// The three-pass renderer must render 8-bit sRGB: with UIKit's automatic
    /// range, a display with EDR headroom gives a 16-bit float extended-sRGB
    /// image whose conversion turns pure red into 249. Deterministic on any host.
    /// </summary>
    private static void Three_pass_format_uses_the_standard_range(List<string> results)
    {
        foreach (var size in new[] { new CGSize(100, 100), new CGSize(333.3333, 211.6667) })
        {
            using var format = PageContentSnapshotter.ThreePassFormat(size);
            Require(format.PreferredRange == UIGraphicsImageRendererFormatRange.Standard,
                $"three-pass format {size}: range {format.PreferredRange}, expected Standard.");
            Require(format.Scale == PageContentSnapshotter.DisplayScale(size),
                $"three-pass format {size}: scale {format.Scale}, display scale {PageContentSnapshotter.DisplayScale(size)}.");
        }
        results.Add("PASS three-pass snapshot format uses the standard (8-bit sRGB) range at the display scale");
    }

    private static async Task Single_pass_matches_three_pass(Window window, List<string> results)
    {
        var sizes = new[] { (W: 100d, H: 100d), (W: 100.5, H: 77.25), (W: 333.3333, H: 211.6667) };
        var worstSolid = 0;
        var worstRich = 0;
        var maxRichFraction = 0d;
        foreach (var size in sizes)
        {
            foreach (var (name, solid, make) in Contents())
            {
                var (content, configure) = make();
                content.WidthRequest = size.W;
                content.HeightRequest = size.H;
                var native = await HostAsync(window, content);
                configure?.Invoke(native);
                await Task.Delay(30);
                using var single = Capture(content, singlePass: true);
                using var three = Capture(content, singlePass: false);
                Require(single.Width == three.Width && single.Height == three.Height,
                    $"{name} {native.Bounds.Size}: single pass {single.Width}x{single.Height}, three pass {three.Width}x{three.Height}.");
                var (max, fraction) = Compare(single, three);
                if (solid)
                {
                    Require(max <= 1, $"{name} {native.Bounds.Size}: single pass differs by {max}.");
                    worstSolid = Math.Max(worstSolid, max);
                }
                else
                {
                    // Text and gradients are rasterized once into sRGB instead of
                    // through UIKit's renderer format and a second conversion, so
                    // gradient steps and antialiased edges may round differently
                    // by a few levels; swapped channels, stride, flip, scale or
                    // offset errors move text and borders by far more.
                    Require(max <= 16,
                        $"{name} {native.Bounds.Size}: single pass max diff {max}, {fraction:P2} of channels differ.");
                    worstRich = Math.Max(worstRich, max);
                    maxRichFraction = Math.Max(maxRichFraction, fraction);
                }
            }
        }
        results.Add(Invariant($"PASS single-pass snapshot matches three-pass size and pixels (solid max diff {worstSolid}, rich max diff {worstRich}, at most {maxRichFraction:P3} of channels differ)"));
    }

    private static IEnumerable<(string Name, bool Solid, Func<(View, Action<UIView>?)> Make)> Contents()
    {
        yield return ("red", true, () => (new Grid { BackgroundColor = Colors.Red }, null));
        yield return ("half-red", true, () => (new Grid { BackgroundColor = new Color(1f, 0f, 0f, 0.5f) }, null));
        yield return ("gray", true, () => (new Grid { BackgroundColor = Colors.Gray }, null));
        yield return ("transparent", true, () => (new Grid(), null));
        yield return ("display-p3", true, () => (new Grid(), view => view.BackgroundColor = UIColor.FromDisplayP3(1, 0, 0, 1)));
        yield return ("rich", false, () => (RichContent(), null));
    }

    private static View RichContent() => new Border
    {
        StrokeShape = new RoundRectangle { CornerRadius = 12 },
        Stroke = Colors.DarkSlateBlue,
        StrokeThickness = 3,
        Background = new LinearGradientBrush(
            [new GradientStop(Colors.LightYellow, 0), new GradientStop(Color.FromRgba(30, 90, 200, 160), 1)],
            new Point(0, 0), new Point(1, 1)),
        Content = new VerticalStackLayout
        {
            Padding = 6,
            Children =
            {
                new Label { Text = "Single pass", FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = Colors.Black },
                new Label { Text = "The quick brown fox jumps over the lazy dog.", FontSize = 11, TextColor = Colors.DarkRed },
            },
        },
    };

    private static async Task Cancellation_during_the_draw_is_unchanged(Window window, List<string> results)
    {
        foreach (var singlePass in new[] { true, false })
        {
            var content = new Grid { BackgroundColor = Colors.Teal, WidthRequest = 120, HeightRequest = 90 };
            var native = await HostAsync(window, content);
            using var before = new CancellationTokenSource();
            before.Cancel();
            PageContentSnapshotter.SinglePassByDefault = singlePass;
            try
            {
                Require(await Throws<OperationCanceledException>(() =>
                        new PageContentSnapshotter().CaptureAsync(content, before.Token)),
                    $"Pre-cancelled capture did not cancel (single pass {singlePass}).");

                // A subview drawn during the capture's screen update cancels the
                // token mid-capture: the capture must throw and return no image.
                var liveBefore = PageContentSnapshotter.LiveBuffers;
                using var during = new CancellationTokenSource();
                var probe = new CancellingView(during) { Frame = new CGRect(0, 0, 20, 20) };
                native.AddSubview(probe);
                try
                {
                    await Task.Delay(50);
                    probe.Armed = true;
                    probe.SetNeedsDisplay();
                    Require(await Throws<OperationCanceledException>(() =>
                            new PageContentSnapshotter().CaptureAsync(content, during.Token)),
                        $"Capture cancelled during its draw returned an image (single pass {singlePass}, drawn {probe.DrawnWhileArmed}).");
                    Require(probe.DrawnWhileArmed, $"The cancelling probe was not drawn by the capture (single pass {singlePass}).");
                    Require(PageContentSnapshotter.LiveBuffers == liveBefore,
                        $"A cancelled capture kept its buffer (single pass {singlePass}).");
                }
                finally
                {
                    probe.RemoveFromSuperview();
                }
            }
            finally
            {
                PageContentSnapshotter.SinglePassByDefault = true;
            }
        }
        results.Add("PASS snapshot cancellation before and during the draw is unchanged in both capture paths");
    }

    private static async Task Single_pass_image_owns_and_frees_its_pixels(Window window, List<string> results)
    {
        // 585 by 780 points: a 1170 by 1560 pixel page at 2x, 7.3 MB per image.
        var content = new Grid { BackgroundColor = Colors.Red, WidthRequest = 585, HeightRequest = 780 };
        await HostAsync(window, content);
        var image = Capture(content, singlePass: true);
        try
        {
            using (var raster = image.PeekPixels())
                Require(!image.IsTextureBacked && raster is not null, "Single-pass snapshot is not a raster image.");
            content.BackgroundColor = Colors.Blue;
            window.Page = new ContentPage();
            await Task.Delay(50);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var bitmap = SKBitmap.FromImage(image);
            var pixel = bitmap.GetPixel(image.Width / 2, image.Height / 2);
            Require(pixel.Red >= 247 && pixel.Blue <= 8 && pixel.Alpha == 255,
                $"Snapshot pixels changed after the view changed and left the window: {pixel}.");
        }
        finally
        {
            image.Dispose();
        }

        content.BackgroundColor = Colors.Red;
        await HostAsync(window, content);
        // Skia frees the buffer when the image is disposed: the live count
        // tracks held images exactly and returns to its baseline.
        var baseline = PageContentSnapshotter.LiveBuffers;
        const int held = 10;
        var images = new List<SKImage>();
        for (var i = 0; i < held; i++) images.Add(Capture(content, singlePass: true));
        var whileHeld = PageContentSnapshotter.LiveBuffers - baseline;
        foreach (var heldImage in images) heldImage.Dispose();
        var afterDispose = PageContentSnapshotter.LiveBuffers - baseline;
        for (var i = 0; i < 60; i++) Capture(content, singlePass: true).Dispose();
        var afterChurn = PageContentSnapshotter.LiveBuffers - baseline;
        Require(whileHeld == held && afterDispose == 0 && afterChurn == 0,
            $"Snapshot buffers: {whileHeld} live while {held} held, {afterDispose} after dispose, {afterChurn} after 60 captures.");
        results.Add("PASS single-pass snapshot owns its pixels until disposed and frees them on dispose");
    }

    private static async Task Resolution_cap_fits_the_image(Window window, List<string> results)
    {
        var content = new Grid { BackgroundColor = Colors.Red, WidthRequest = 100, HeightRequest = 100 };
        var native = await HostAsync(window, content);
        using var full = Capture(content, singlePass: true);
        var snapshotter = new PageContentSnapshotter { MaximumPixelSize = new SKSizeI(60, 40) };
        using (var capped = await snapshotter.CaptureAsync(content, default))
        {
            Require(capped.Width == 40 && capped.Height == 40, $"Capped capture is {capped.Width}x{capped.Height}, expected 40x40.");
            using var bitmap = SKBitmap.FromImage(capped);
            var pixel = bitmap.GetPixel(20, 20);
            Require(pixel.Red >= 247 && pixel.Blue <= 8 && pixel.Alpha == 255, $"Capped capture pixel {pixel}.");
        }
        snapshotter.MaximumPixelSize = new SKSizeI(full.Width + 10, full.Height + 10);
        using (var loose = await snapshotter.CaptureAsync(content, default))
        {
            Require(loose.Width == full.Width && loose.Height == full.Height, "A cap above the native size changed the capture.");
        }

        content.WidthRequest = 100.5;
        content.HeightRequest = 77.25;
        native = await HostAsync(window, content);
        snapshotter.MaximumPixelSize = new SKSizeI(101, 1000);
        using (var fractional = await snapshotter.CaptureAsync(content, default))
        {
            var expectedHeight = native.Bounds.Height / native.Bounds.Width * 101;
            Require(fractional.Width == 101 && Math.Abs(fractional.Height - (double)expectedHeight) <= 1,
                $"Fractional capped capture is {fractional.Width}x{fractional.Height} for {native.Bounds.Size}.");
        }
        results.Add("PASS snapshot resolution cap lowers the scale uniformly and only when exceeded");
    }

    private static async Task Renderer_cap_is_opt_in(Window window, List<string> results)
    {
        foreach (var enabled in new[] { false, true })
        {
            PageContentSnapshotter.CapToRendererPixelSizeByDefault = enabled;
            // Content larger than the control: only the cap can shrink it.
            var view = new PageCurlView
            {
                WidthRequest = 200,
                HeightRequest = 150,
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start,
                FrontContent = new Grid { BackgroundColor = Colors.Red, WidthRequest = 400, HeightRequest = 300 },
            };
            var snapshotter = (PageContentSnapshotter)SnapshotterField.GetValue(view)!;
            window.Page = new ContentPage { Content = view };
            await WaitUntilAsync(() => view.Width > 0 && view.Renderer.FrontImage is not null);
            await view.RefreshSnapshotAsync();
            var image = view.Renderer.FrontImage!;
            var native = (UIView)view.FrontContent!.Handler!.PlatformView!;
            var full = PageContentSnapshotter.PixelSize(native.Bounds.Size, PageContentSnapshotter.DisplayScale(native.Bounds.Size));
            var expected = PageContentSnapshotter.PixelSize(new CGSize(view.Width, view.Height),
                PageContentSnapshotter.DisplayScale(new CGSize(view.Width, view.Height)));
            if (enabled)
            {
                Require(snapshotter.MaximumPixelSize == expected && image.Width <= expected.Width && image.Height <= expected.Height
                        && (image.Width < full.Width || image.Height < full.Height),
                    $"Renderer cap: cap {snapshotter.MaximumPixelSize}, expected {expected}, image {image.Width}x{image.Height}, full {full}.");
            }
            else
            {
                Require(snapshotter.MaximumPixelSize.IsEmpty && image.Width == full.Width && image.Height == full.Height,
                    $"Renderer cap applied while off: cap {snapshotter.MaximumPixelSize}, image {image.Width}x{image.Height}, full {full}.");
            }
        }
        PageContentSnapshotter.CapToRendererPixelSizeByDefault = false;
        window.Page = new ContentPage();
        results.Add("PASS renderer pixel-size snapshot cap is off by default and caps at the control's pixel size when on");
    }

    private static async Task Capture_timing(Window window, List<string> results)
    {
        var content = TimingPage();
        var native = await HostAsync(window, content);
        await Task.Delay(100);
        var paths = new (string Name, bool SinglePass, bool AfterUpdates)[]
        {
            ("three_pass", false, true), ("single_pass", true, true), ("single_pass_no_update", true, false),
        };
        var timings = paths.ToDictionary(path => path.Name, _ => new List<double>());
        for (var trial = -3; trial < 21; trial++)
        {
            foreach (var path in trial % 2 == 0 ? paths : paths.AsEnumerable().Reverse().ToArray())
            {
                PageContentSnapshotter.AfterScreenUpdatesByDefault = path.AfterUpdates;
                var watch = Stopwatch.StartNew();
                using var image = Capture(content, path.SinglePass);
                watch.Stop();
                if (trial >= 0) timings[path.Name].Add(watch.Elapsed.TotalMilliseconds);
            }
        }
        PageContentSnapshotter.AfterScreenUpdatesByDefault = true;

        // The renderer's intermediate bitmap format decides the three-pass memory.
        using var probe = new UIGraphicsImageRenderer(native.Bounds.Size);
        using var rendered = probe.CreateImage(_ => native.DrawViewHierarchy(native.Bounds, true));
        var cg = rendered.CGImage!;
        var skiaBytes = (long)cg.Width * cg.Height * 4;
        var rendererBytes = (long)cg.BytesPerRow * cg.Height;
        // Footprint of ten held captures per path, after the run loop has had
        // time to drain autoreleased intermediates (informational; the kernel
        // updates the footprint lazily, so values are approximate).
        // Evidence only (PAGECURL_PERF_R3_FOOTPRINT=1): hosted runs skip its
        // 2.5 s of settling waits and 40 extra captures to stay within the
        // runner's 120 s bound, as they skip the PERF_R4 and PERF_R5 rounds.
        var footprints = new Dictionary<bool, List<double>> { [false] = new(), [true] = new() };
        var footprintModes = Environment.GetEnvironmentVariable("PAGECURL_PERF_R3_FOOTPRINT") == "1"
            ? new[] { false, true, false, true } : [];
        foreach (var mode in footprintModes)
        {
            await Task.Delay(500);
            var before = Footprint();
            var images = new List<SKImage>();
            for (var i = 0; i < 10; i++) images.Add(Capture(content, mode));
            footprints[mode].Add((Footprint() - before) / 10d / 1048576d);
            foreach (var image in images) image.Dispose();
        }
        if (footprintModes.Length > 0) await Task.Delay(500);
        using var noUpdate = CaptureWith(content, afterUpdates: false);
        using var withUpdate = CaptureWith(content, afterUpdates: true);
        var (noUpdateMax, noUpdateFraction) = Compare(noUpdate, withUpdate);

        var single = Median(timings["single_pass"]);
        var three = Median(timings["three_pass"]);
        Require(single < three, Invariant($"Single-pass capture median {single:F2} ms is not below three-pass {three:F2} ms."));
        results.Add(Invariant(
            $"PERF_R3 page={cg.Width}x{cg.Height} trials={timings["single_pass"].Count} three_pass: {Stats(timings["three_pass"])} single_pass: {Stats(timings["single_pass"])} single_pass_no_update: {Stats(timings["single_pass_no_update"])} ")
            + Invariant($"renderer_format=bpc{cg.BitsPerComponent}/bpp{cg.BitsPerPixel} transient_bytes three_pass={rendererBytes + skiaBytes} single_pass=0 retained_bytes={skiaBytes} footprint_mb_per_held_capture three_pass={Footprints(footprints[false])} single_pass={Footprints(footprints[true])} no_update_vs_update max_diff={noUpdateMax} differing={noUpdateFraction:P3}"));
        results.Add(Invariant($"PASS single-pass capture is faster than three-pass ({single:F2} vs {three:F2} ms median)"));
        window.Page = new ContentPage();
    }

    private static string Footprints(List<double> values) => values.Count == 0
        ? "skipped" : string.Join("/", values.Select(v => v.ToString("F1", CultureInfo.InvariantCulture)));

    private static View TimingPage()
    {
        var stack = new VerticalStackLayout { Padding = 24, Spacing = 6 };
        stack.Children.Add(new Label { Text = "Chapter 3", FontSize = 32, FontAttributes = FontAttributes.Bold, TextColor = Colors.Black });
        for (var i = 0; i < 24; i++)
        {
            stack.Children.Add(new Label
            {
                Text = "Line " + i.ToString(CultureInfo.InvariantCulture) + ": the quick brown fox jumps over the lazy dog, again and again.",
                FontSize = 16,
                TextColor = Colors.DarkSlateGray,
            });
        }
        return new Border
        {
            WidthRequest = 585,
            HeightRequest = 780,
            StrokeThickness = 0,
            Background = new LinearGradientBrush(
                [new GradientStop(Colors.White, 0), new GradientStop(Colors.Wheat, 1)], new Point(0, 0), new Point(0, 1)),
            Content = stack,
        };
    }

    private static async Task<UIView> HostAsync(Window window, View content)
    {
        content.HorizontalOptions = LayoutOptions.Start;
        content.VerticalOptions = LayoutOptions.Start;
        if (content.Parent is Layout parent) parent.Children.Remove(content);
        window.Page = new ContentPage { Content = new Grid { Children = { content } } };
        await WaitUntilAsync(() => content.Handler?.PlatformView is UIView view && view.Bounds.Width > 0 && view.Window is not null);
        await Task.Delay(30);
        return (UIView)content.Handler!.PlatformView!;
    }

    private static SKImage Capture(View content, bool singlePass)
    {
        var previous = PageContentSnapshotter.SinglePassByDefault;
        PageContentSnapshotter.SinglePassByDefault = singlePass;
        try
        {
            return new PageContentSnapshotter().CaptureAsync(content, default).GetAwaiter().GetResult();
        }
        finally
        {
            PageContentSnapshotter.SinglePassByDefault = previous;
        }
    }

    private static SKImage CaptureWith(View content, bool afterUpdates)
    {
        PageContentSnapshotter.AfterScreenUpdatesByDefault = afterUpdates;
        try { return Capture(content, singlePass: true); }
        finally { PageContentSnapshotter.AfterScreenUpdatesByDefault = true; }
    }

    private static (int Max, double Fraction) Compare(SKImage left, SKImage right)
    {
        using var a = left.PeekPixels();
        using var b = right.PeekPixels();
        Require(a is not null && b is not null && a.RowBytes == b.RowBytes, "Snapshots are not comparable raster images.");
        var x = a!.GetPixelSpan();
        var y = b!.GetPixelSpan();
        var max = 0;
        var differing = 0;
        for (var i = 0; i < x.Length; i++)
        {
            var diff = Math.Abs(x[i] - y[i]);
            if (diff == 0) continue;
            differing++;
            if (diff > max) max = diff;
        }
        return (max, differing / (double)x.Length);
    }

    private static async Task<bool> Throws<T>(Func<Task<SKImage>> capture) where T : Exception
    {
        try
        {
            using var image = await capture();
            return false;
        }
        catch (T)
        {
            return true;
        }
    }

    // Physical footprint (what Jetsam and Xcode's memory gauge count). Resident
    // size is not used: freed malloc pages marked reusable can stay resident.
    private static long Footprint()
    {
        var info = new byte[512];
        Require(proc_pid_rusage(Environment.ProcessId, 0, info) == 0, "proc_pid_rusage failed.");
        return (long)BitConverter.ToUInt64(info, 72); // rusage_info_v0.ri_phys_footprint
    }

    [System.Runtime.InteropServices.DllImport("/usr/lib/libSystem.dylib")]
    private static extern int proc_pid_rusage(int pid, int flavor, byte[] buffer);

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private static string Stats(List<double> values)
    {
        var sorted = values.Order().ToArray();
        var p95 = sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * 0.95) - 1)];
        return Invariant($"median_ms={Median(values):F2} p95_ms={p95:F2} max_ms={sorted[^1]:F2}");
    }

    private static string Invariant(FormattableString value) => FormattableString.Invariant(value);

    private sealed class CancellingView(CancellationTokenSource cancellation) : UIView
    {
        public bool Armed { get; set; }
        public bool DrawnWhileArmed { get; private set; }

        public override void Draw(CGRect rect)
        {
            base.Draw(rect);
            if (!Armed) return;
            DrawnWhileArmed = true;
            cancellation.Cancel();
        }
    }
}
