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

// Plan item D7: the Book scene sets two public-domain chapters into pages,
// turns them as a spread with an odd final page, jumps with a page slider,
// and keeps memory bounded however many pages are visited: only the six
// pages around the open spread exist as views, and the spread holds one
// snapshot per occupied slot. Snapshots are counted (not process memory) by
// wrapping the spread's snapshotter, which keeps the library's capture size.
internal static class BookReaderTests
{
    private const int SlotCount = 6;
    private static readonly FieldInfo SnapshotterField = typeof(PageSpreadView).GetField("_snapshotter", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo[] SnapshotStates = new[] { "_currentSnapshots", "_destinationSnapshots", "_sheetBackSnapshots" }
        .Select(name => typeof(PageSpreadView).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!)
        .ToArray();
    private static readonly MethodInfo DrainMethod = typeof(PageSpreadView).GetMethod("DrainSnapshotRefreshAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

    public static async Task RunAsync(Window window, List<string> results)
    {
        Pagination_keeps_every_word_in_order(results);
        var page = new MainPage();
        window.Width = 1728;
        window.Height = 1000;
        window.Page = page;
        try
        {
            var snapshots = await Book_is_created_on_first_open(page, results);
            await Pages_are_whole_pixels(page, results);
            await Pages_show_their_text(page, results);
            await Slider_and_odd_final_page(page, results);
            await Snapshots_stay_bounded_over_the_whole_book(page, snapshots, results);
        }
        finally
        {
            window.Page = new ContentPage();
        }
    }

    // The pages hold every word of the excerpt in order, no line is wider
    // than the measure, no page has more lines than fit, every chapter opens
    // a page, and the book ends on an odd page.
    private static void Pagination_keeps_every_word_in_order(List<string> results)
    {
        var source = BookPagination.ReadSourceText();
        var book = BookPagination.Load();
        var sourceLines = source.Split('\n').Select(line => line.TrimEnd()).ToArray();
        var expected = new List<string>();
        for (var i = 0; i < sourceLines.Length; i++)
        {
            if (sourceLines[i].StartsWith("CHAPTER ", StringComparison.Ordinal))
            {
                i++;
                continue;
            }

            if (sourceLines[i].Trim().All(c => c is '*' or ' ')) continue;
            expected.AddRange(sourceLines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        var actual = book.Pages.SelectMany(p => p.Lines)
            .Where(line => line.Kind is BookLineKind.Body or BookLineKind.Verse)
            .SelectMany(line => line.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToList();
        var mismatch = Enumerable.Range(0, Math.Min(expected.Count, actual.Count)).FirstOrDefault(i => expected[i] != actual[i], -1);
        Require(expected.Count == actual.Count && mismatch < 0,
            $"The pages hold {actual.Count} of {expected.Count} words; first difference at word {mismatch}: \"{(mismatch >= 0 ? actual[mismatch] : "")}\" for \"{(mismatch >= 0 ? expected[mismatch] : "")}\".");
        var widest = book.Pages.SelectMany(p => p.Lines).Where(line => line.Kind is BookLineKind.Body or BookLineKind.Verse).Max(BookPagination.Advance);
        Require(widest <= BookPagination.LineUnits && book.Pages.All(p => p.Lines.Count <= BookPagination.LinesPerPage),
            $"A line is {widest / (double)BookPagination.EmUnits:F2} ems wide or a page has more than {BookPagination.LinesPerPage} lines.");
        var openings = book.Pages.Where(p => p.IsChapterOpening).ToList();
        Require(book.Pages[0].IsTitlePage && book.Chapters.Count == 2 && openings.Count == book.Chapters.Count
                && openings.Select((p, i) => p.ChapterIndex == i && p.Lines[2].Kind == BookLineKind.ChapterLabel && p.Lines[3].Text == book.Chapters[i].Title).All(ok => ok)
                && openings.All(p => book.Pages[p.Index - 1].ChapterIndex != p.ChapterIndex),
            "The title page or a chapter's opening page is missing.");
        Require(book.PageCount % 2 == 1 && book.Pages[^1].Lines.Any(line => line.Kind == BookLineKind.Body),
            $"The book has {book.PageCount} pages; the last must be an odd page with text.");
        Require(book.Pages.Skip(1).All(p => p.AccessibleText.StartsWith($"Page {p.Number}.", StringComparison.Ordinal) && !p.AccessibleText.Contains('_', StringComparison.Ordinal)),
            "A page's screen-reader text lacks its number or keeps italic markers.");
        results.Add($"PASS D7 the {expected.Count}-word excerpt is set into {book.PageCount} pages (odd) with every word in order, no line wider than {BookPagination.LineUnits / BookPagination.EmUnits} ems, at most {BookPagination.LinesPerPage} lines a page, and each chapter opening a page");
    }

    private static async Task<TrackingSnapshotter> Book_is_created_on_first_open(MainPage page, List<string> results)
    {
        var single = page.FindByName<PageTurnView>("SinglePageView");
        var stage = page.FindByName<Grid>("StageHost");
        await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        Require(page.FindByName<View>("BookScene") is null && SceneFootprintTests.GpuSurfaces(page) == 1,
            $"The demo created the Book view before it was opened ({SceneFootprintTests.GpuSurfaces(page)} GPU surfaces).");

        foreach (var name in new[] { "BookSceneButton", "MobileBookSceneButton" })
        {
            var button = page.FindByName<Button>(name);
            if (!button.IsVisible) continue;
            var desired = ((IView)button).Measure(double.PositiveInfinity, button.Height).Width;
            Require(desired <= button.Width + 0.5, $"\"{button.Text}\" needs {desired:F0} of {button.Width:F0} points in the scene rail.");
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Click(page, "BookSceneButton");
        var handler = watch.Elapsed.TotalMilliseconds;
        var book = page.FindByName<PageSpreadView>("BookPageView");
        // Count every snapshot from here on; captures start after layout.
        var snapshots = new TrackingSnapshotter(book);
        SnapshotterField.SetValue(book, snapshots);
        do await Task.Yield();
        while (watch.Elapsed.TotalMilliseconds < handler + 1);
        var dispatch = watch.Elapsed.TotalMilliseconds;
        Require(TimingBudget.Once(TimingBudget.Judging, "First open of Book", results, TimingBudget.FirstOpenLimits, handler, dispatch),
            $"First open of Book exceeded the scene-switch budget: handler={handler:F1} dispatch={dispatch:F1}.");

        var scene = page.FindByName<Grid>("BookScene");
        var scrubber = page.FindByName<Slider>("BookScrubber");
        var style = Style(page);
        Require(scene.IsVisible && book.IsVisible && ReferenceEquals(scene.Parent, stage) && !single.IsVisible,
            "Opening Book did not create and show its spread alone.");
        Require(book.PageAspectRatio == BookPageStyle.PageAspectRatio
                && Shows(book.LeftContent, 0) && Shows(book.RightContent, 1) && Shows(book.NextLeftContent, 2) && Shows(book.NextRightContent, 3)
                && book.PreviousLeftContent is null && book.PreviousRightContent is null,
            "Book did not open on the title page and the first chapter, with the next two pages ready.");
        var count = style.Book.PageCount;
        Require(!page.FindByName<VerticalStackLayout>("AnchorOptions").IsVisible && !page.FindByName<VerticalStackLayout>("RatioOptions").IsVisible
                && page.FindByName<Label>("SceneTitleLabel").Text == "Book reader"
                && page.FindByName<Label>("PageCounterLabel").Text == $"01–02 / {count:00}"
                && scrubber.Minimum == 0 && scrubber.Maximum == (count + 1) / 2 - 1 && scrubber.Value == 0
                && page.FindByName<Label>("BookScrubberLabel").Text == "1–2 · CHAPTER I",
            $"Book shows options it ignores, or its title, counter ({page.FindByName<Label>("PageCounterLabel").Text}) or slider ({scrubber.Value}/{scrubber.Maximum}, {page.FindByName<Label>("BookScrubberLabel").Text}) is wrong.");
        await WaitUntilAsync(() => SceneFootprintTests.GpuSurfaces(page) == 2 && book.CanTurnForward && page.FindByName<Button>("NextButton").IsEnabled);
        Require(scrubber.Height >= 44 && scrubber.Bounds.Bottom <= scene.Height + 0.5 && book.Height > scene.Height * 0.8,
            $"The page slider is {scrubber.Height:F0} points tall or outside the scene ({scrubber.Bounds.Bottom:F0} of {scene.Height:F0}).");
        results.Add(FormattableString.Invariant(
            $"PASS D7 Book is created on first open (handler {handler:F1} ms, dispatch {dispatch:F1} ms) on pages 1-2 of {count}, with a page slider under the spread"));
        return snapshots;
    }

    // SkiaSharp draws a page at a whole number of pixels and stretches that
    // over the view, so a page of fractional pixel size shows its text
    // resampled, on screen and in the turn's snapshots (at 1x, as on the
    // hosted runner's display, enough to blur a page of text well past the
    // snapshot check's limit). At 1x and 2x the Book's pages are whole pixels,
    // their height a multiple of 25 pixels: checked here through the spread's
    // own fit for viewports at both scales, and on the open spread.
    private static async Task Pages_are_whole_pixels(MainPage page, List<string> results)
    {
        static bool Whole(double pixels) => pixels == Math.Floor(pixels);
        var viewports = new[] { (1728.0, 1000.0), (1152.0, 803.5), (1414.4, 1040.0), (1394.6, 1100.3), (600.3, 455.25), (374.0, 520.0), (343.7, 262.2) };
        foreach (var scale in new[] { 1.0, 2.0 })
        {
            foreach (var (width, height) in viewports)
            {
                var pageHeight = BookPageStyle.WholePixelPageHeight(width, height, scale);
                Require(pageHeight is not null, $"No whole-pixel page height for {width}x{height} at {scale}x.");
                // As the demo pads the spread and the spread fits its pages.
                var padding = (height - pageHeight!.Value) / 2;
                var spread = PageAspectLayout.Fit(new System.Numerics.Vector2((float)width, (float)(height - 2 * padding)), BookPageStyle.PageAspectRatio * 2, System.Numerics.Vector2.Zero, 1.5f);
                var fit = Math.Min(height, width / (2 * (double)BookPageStyle.PageAspectRatio));
                Require(Whole(spread.Size.X / 2 * scale) && Whole(spread.Size.Y * scale) && spread.Size.Y * scale % 25 == 0
                        && spread.Size.Y <= fit && spread.Size.Y > fit - 25 / scale - 1,
                    FormattableString.Invariant($"At {scale}x a {width}x{height} viewport gets {spread.Size.X / 2}x{spread.Size.Y}-point pages, not whole pixels within one step of {fit:F2}."));
            }
        }

        Require(BookPageStyle.WholePixelPageHeight(1728, 1000, 3) is null, "At 3x the page should keep the plain fit.");
        var book = page.FindByName<PageSpreadView>("BookPageView");
        await book.RefreshSnapshotAsync();
        var display = (double)((UIKit.UIView)book.Handler!.PlatformView!).TraitCollection.DisplayScale;
        var views = new[] { book.LeftContent, book.RightContent, book.NextLeftContent, book.NextRightContent }.OfType<BookPageView>().ToList();
        Require(views.Count == 4 && (display is not (1 or 2) || views.All(view =>
                Whole(view.Width * display) && Whole(view.Height * display) && view.Height * display % 25 == 0
                && view.CanvasSize == new SKSize((float)(view.Width * display), (float)(view.Height * display)))),
            FormattableString.Invariant($"At {display}x the open pages are {string.Join(", ", views.Select(view => $"{view.Width}x{view.Height} (canvas {view.CanvasSize.Width}x{view.CanvasSize.Height})"))}, not whole pixels drawn 1:1."));
        var shown = views[0];
        results.Add(FormattableString.Invariant(
            $"PASS D7 the pages are whole pixels ({shown.Width}x{shown.Height} points drawn on a {shown.CanvasSize.Width}x{shown.CanvasSize.Height} canvas at {display}x here; {viewports.Length} viewports at 1x and 2x through the spread's fit), so a page's text is not stretched over its view or its snapshot"));
    }

    // The pages are accessible as text, and the snapshots the library turns
    // show the pages the style draws.
    private static async Task Pages_show_their_text(MainPage page, List<string> results)
    {
        var book = page.FindByName<PageSpreadView>("BookPageView");
        var style = Style(page);
        foreach (var content in new[] { book.LeftContent, book.RightContent }.OfType<BookPageView>())
        {
            var native = (UIKit.UIView)content.Handler!.PlatformView!;
            var text = style.Book.Pages[content.PageIndex].AccessibleText;
            Require(native.IsAccessibilityElement && native.AccessibilityLabel == text,
                $"Page {content.PageIndex + 1} is not read as its text: element={native.IsAccessibilityElement}, label={native.AccessibilityLabel?[..Math.Min(40, native.AccessibilityLabel.Length)] ?? "<null>"}.");
        }

        await book.RefreshSnapshotAsync();
        var overlay = book.Overlay;
        var checks = new List<string>();
        var (zone, grab, pulled) = Drag(book, .7f);
        Touch(book, zone, SKTouchAction.Pressed, grab);
        Require(overlay.Controller.Snapshot.State == PageTurnState.Dragging, "The right page's outer edge did not start a turn.");
        checks.Add(Matches("right page", overlay.FrontImage, style, 1, 3));
        checks.Add(Matches("sheet back", overlay.BackImage, style, 2, 4));
        checks.Add(Matches("next right page", overlay.UnderPageImage, style, 3, 1));
        Touch(book, zone, SKTouchAction.Moved, pulled);
        Touch(book, zone, SKTouchAction.Released, pulled);
        await WaitUntilAsync(() => overlay.Controller.Snapshot.State == PageTurnState.Idle);
        var count = style.Book.PageCount;
        Require(page.FindByName<Label>("PageCounterLabel").Text == $"03–04 / {count:00}" && page.FindByName<Label>("StatusLabel").Text == "Turn complete"
                && Shows(book.LeftContent, 2) && Shows(book.PreviousRightContent, 1) && page.FindByName<Slider>("BookScrubber").Value == 1,
            $"Dragging the right page ended on {page.FindByName<Label>("PageCounterLabel").Text} ({page.FindByName<Label>("StatusLabel").Text}).");
        results.Add($"PASS D7 pages are read as their text, and the turn's snapshots show the pages drawn ({string.Join("; ", checks)}); the drag shows pages 3-4");
    }

    private static async Task Slider_and_odd_final_page(MainPage page, List<string> results)
    {
        var book = page.FindByName<PageSpreadView>("BookPageView");
        var scrubber = page.FindByName<Slider>("BookScrubber");
        var label = page.FindByName<Label>("BookScrubberLabel");
        var counter = page.FindByName<Label>("PageCounterLabel");
        var next = page.FindByName<Button>("NextButton");
        var previous = page.FindByName<Button>("PreviousButton");
        var motion = page.FindByName<Switch>("ReduceMotionSwitch");
        var count = Style(page).Book.PageCount;
        var last = (count + 1) / 2 - 1;
        motion.IsToggled = true;
        try
        {
            // A keyboard or screen-reader adjustment moves the book at once.
            scrubber.Value = last - 1;
            Require(counter.Text == $"{count - 2:00}–{count - 1:00} / {count:00}" && page.FindByName<Label>("StatusLabel").Text == "Moved"
                    && Shows(book.LeftContent, count - 3) && Shows(book.NextLeftContent, count - 1)
                    && book.NextRightContent is BookPageView { IsBlank: true },
                $"The slider did not move to the second-last spread with a blank page under the last ({counter.Text}).");

            // While dragged the slider only previews; letting go moves the book.
            var slider = (ISliderController)scrubber;
            slider.SendDragStarted();
            scrubber.Value = 5;
            Require(counter.Text == $"{count - 2:00}–{count - 1:00} / {count:00}" && label.Text.StartsWith("11–12 · ", StringComparison.Ordinal),
                $"Dragging the slider moved the book early or did not preview pages 11-12 ({counter.Text}, {label.Text}).");
            slider.SendDragCompleted();
            Require(counter.Text == $"11–12 / {count:00}" && Shows(book.LeftContent, 10), $"Letting go of the slider did not move to pages 11-12 ({counter.Text}).");

            // The odd final page: one left page, no right page, Next disabled.
            scrubber.Value = last - 1;
            await WaitUntilAsync(() => next.IsEnabled);
            Click(page, "NextButton");
            await WaitUntilAsync(() => counter.Text == $"{count:00} / {count:00}" && previous.IsEnabled);
            Require(Shows(book.LeftContent, count - 1) && book.RightContent is null && !next.IsEnabled && !book.TryTurnForward()
                    && scrubber.Value == last && label.Text == $"{count} · CHAPTER II",
                $"The last spread is not a single odd page with Next disabled ({counter.Text}, slider {scrubber.Value}, {label.Text}).");
            Click(page, "PreviousButton");
            await WaitUntilAsync(() => counter.Text == $"{count - 2:00}–{count - 1:00} / {count:00}" && next.IsEnabled);

            // Moving the slider during an animated turn returns the turn
            // first, so no completion lands on the new spread.
            motion.IsToggled = false;
            Click(page, "NextButton");
            Require(book.Overlay.Controller.Snapshot.State != PageTurnState.Idle, "Next did not start a turn.");
            scrubber.Value = 0;
            Require(book.Overlay.Controller.Snapshot.State == PageTurnState.Idle && counter.Text == $"01–02 / {count:00}",
                $"Moving the slider during a turn left the turn running or moved elsewhere ({counter.Text}).");
            await Task.Delay(50);
            await WaitUntilAsync(() => next.IsEnabled && !previous.IsEnabled);
            Require(counter.Text == $"01–02 / {count:00}" && Shows(book.LeftContent, 0), $"A cancelled turn changed the spread the slider chose ({counter.Text}).");
        }
        finally
        {
            motion.IsToggled = false;
        }

        results.Add($"PASS D7 the slider previews while dragged and moves on release or adjustment, even during a turn; the last spread is page {count} alone over a blank page, with Next disabled");
    }

    // Walk the book (slider jumps from the first spread to the odd last page,
    // then Next turns): at each quiet point the spread holds exactly one live
    // snapshot per occupied slot, every snapshot captured earlier and no
    // longer held is disposed, there are as many page views as occupied
    // slots (at most six) and at most four GPU copies. Captures cost about
    // 45 ms each here, so the walk samples the book rather than every spread;
    // the suite's other journeys add pages 3-4, 11-12 and 27-29.
    private static async Task Snapshots_stay_bounded_over_the_whole_book(MainPage page, TrackingSnapshotter snapshots, List<string> results)
    {
        var book = page.FindByName<PageSpreadView>("BookPageView");
        var scrubber = page.FindByName<Slider>("BookScrubber");
        var motion = page.FindByName<Switch>("ReduceMotionSwitch");
        var next = page.FindByName<Button>("NextButton");
        var count = Style(page).Book.PageCount;
        var last = (count + 1) / 2 - 1;
        var maxLive = 0;
        var maxCopies = 0;
        var visited = new SortedSet<int>();
        var checkpoints = 0;

        async Task Check()
        {
            await (Task)DrainMethod.Invoke(book, [CancellationToken.None])!;
            var held = SnapshotStates.Select(field => field.GetValue(book)!)
                .SelectMany(state => new[] { (SKImage?)state.GetType().GetProperty("Front")!.GetValue(state), (SKImage?)state.GetType().GetProperty("Back")!.GetValue(state) })
                .OfType<SKImage>().ToList();
            var slots = new[] { book.LeftContent, book.RightContent, book.PreviousLeftContent, book.PreviousRightContent, book.NextLeftContent, book.NextRightContent };
            var occupied = slots.Count(slot => slot is not null);
            var views = book.GetVisualTreeDescendants().OfType<BookPageView>().Count();
            var live = snapshots.Live;
            var copies = book.Overlay.PageRenderer.Textures.CopyCount;
            var left = ((BookPageView)book.LeftContent!).PageIndex;
            Require(held.All(snapshots.Tracks) && live == held.Count && held.Count == occupied && occupied <= SlotCount && views == occupied && copies <= 4,
                $"At page {left + 1}: {live} live snapshots of {snapshots.Captured} captured, {held.Count} held, {occupied} occupied slots, {views} page views, {copies} GPU copies.");
            maxLive = Math.Max(maxLive, live);
            maxCopies = Math.Max(maxCopies, copies);
            visited.Add(left / 2);
            checkpoints++;
        }

        motion.IsToggled = true;
        try
        {
            await Check();
            foreach (var spread in new[] { last / 2, last, last - 3 })
            {
                scrubber.Value = spread;
                await Check();
            }

            await WaitUntilAsync(() => next.IsEnabled);
            Click(page, "NextButton");
            await WaitUntilAsync(() => scrubber.Value == last - 2 && book.Overlay.Controller.Snapshot.State == PageTurnState.Idle);
            await Check();
        }
        finally
        {
            motion.IsToggled = false;
        }

        Require(visited.Min == 0 && visited.Max == last && snapshots.Captured >= maxLive * 5,
            $"The walk visited spreads {string.Join(", ", visited)} and captured {snapshots.Captured} snapshots.");
        results.Add($"PASS D7 across the book (pages 1 to {count}, {visited.Count} spreads checked, {snapshots.Captured} page snapshots captured in this suite), the spread held one live snapshot per occupied slot at each of {checkpoints} checks (at most {maxLive}), every earlier one was disposed, page views matched the occupied slots (at most {SlotCount}) and the turn renderer held {maxCopies} GPU copies (limit 4)");
    }

    private static BookPageStyle Style(MainPage page) =>
        (BookPageStyle)typeof(MainPage).GetField("_bookStyle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static bool Shows(View? content, int pageIndex) => content is BookPageView view && view.PageIndex == pageIndex;

    // The snapshot against the page the style draws at the snapshot's size,
    // and against another page: mean channel difference over every second pixel.
    private static string Matches(string name, SKImage? snapshot, BookPageStyle style, int pageIndex, int otherPageIndex)
    {
        Require(snapshot is not null, $"The {name} has no snapshot.");
        var right = MeanDifference(snapshot!, style, pageIndex);
        var wrong = MeanDifference(snapshot!, style, otherPageIndex);
        Require(right <= 6 && wrong >= right * 2,
            FormattableString.Invariant($"The {name} snapshot does not show page {pageIndex + 1}: difference {right:F2} from it, {wrong:F2} from page {otherPageIndex + 1}."));
        return FormattableString.Invariant($"{name} {right:F2} vs {wrong:F2}");
    }

    private static double MeanDifference(SKImage snapshot, BookPageStyle style, int pageIndex)
    {
        using var shown = SKBitmap.FromImage(snapshot);
        using var drawn = new SKBitmap(shown.Width, shown.Height);
        using (var canvas = new SKCanvas(drawn)) style.Draw(canvas, drawn.Width, drawn.Height, pageIndex);
        double total = 0;
        var samples = 0;
        for (var y = 0; y < shown.Height; y += 2)
        {
            for (var x = 0; x < shown.Width; x += 2)
            {
                var a = shown.GetPixel(x, y);
                var b = drawn.GetPixel(x, y);
                total += (Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue)) / 3.0;
                samples++;
            }
        }

        return total / samples;
    }

    private static (SKCanvasView Zone, SKPoint Grab, SKPoint Pulled) Drag(PageSpreadView spread, float progress)
    {
        var frame = (Grid)spread.Children.Single();
        var zone = frame.Children.OfType<SKCanvasView>().Single(view => Equals(view.BindingContext, PageTurnDirection.Forward));
        var scale = zone.CanvasSize.Width > 0 ? zone.CanvasSize.Width / zone.Width : 1;
        var grab = new SKPoint((float)((zone.Width - 1) * scale), (float)(zone.Height * .5 * scale));
        return (zone, grab, new SKPoint(grab.X - (float)(frame.Width * progress * scale), grab.Y));
    }

    private static void Touch(PageSpreadView spread, SKCanvasView zone, SKTouchAction action, SKPoint point) =>
        typeof(PageSpreadView).GetMethod("OnActivationTouch", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(spread, [zone, new SKTouchEventArgs(71, action, point, action is SKTouchAction.Pressed or SKTouchAction.Moved)]);

    // Captures through the library's own snapshotter (with the size cap the
    // spread applies to it) and remembers every image, so the test can count
    // the ones not yet disposed.
    private sealed class TrackingSnapshotter(PageSpreadView spread) : IPageContentSnapshotter
    {
        private readonly PageContentSnapshotter _inner = new();
        private readonly List<SKImage> _images = new();

        public int Captured => _images.Count;

        public int Live => _images.Count(image => image.Handle != IntPtr.Zero);

        public bool Tracks(SKImage image) => _images.Any(tracked => ReferenceEquals(tracked, image));

        public async Task<SKImage> CaptureAsync(View content, CancellationToken cancellationToken)
        {
            PageContentSnapshotter.ApplyRendererCap(_inner, spread);
            var image = await _inner.CaptureAsync(content, cancellationToken);
            _images.Add(image);
            return image;
        }
    }
}
