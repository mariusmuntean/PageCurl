using System.Globalization;
using SkiaSharp;

namespace PageCurl.Demo;

// Draws the Book scene's pages (plan item D7). The pages are set once by
// character count (BookPagination); here the type is scaled so the widest
// line of the whole book fits the page, so every page of a size uses the
// same type size and justified lines end at the same margin. Sizes are in
// ems of the body type. One instance per book: it measures every line once.
internal sealed class BookPageStyle
{
    // A paperback page.
    public const float PageAspectRatio = 0.68f;
    public static readonly SKColor Paper = new(0xFB, 0xF7, 0xEE);
    public static readonly SKColor Ink = new(0x24, 0x20, 0x1C);
    public static readonly SKColor Quiet = new(0x7A, 0x72, 0x66);
    private const float LineHeight = 1.42f;
    private const float SideMargin = 2.2f;
    // Above and below the text block, holding the running head and the page number.
    private const float HeadRoom = 3.0f;
    private const float IndentStep = BookPagination.IndentUnits / (float)BookPagination.EmUnits;
    private const float MeasureSize = 100f;
    // A justified gap never grows past this many spaces; such a line stays ragged.
    private const float MaxGapSpaces = 3.5f;

    private readonly SKTypeface _regular;
    private readonly SKTypeface _italic;
    private readonly SKTypeface _bold;

    public BookPageStyle(BookPagination book)
    {
        Book = book ?? throw new ArgumentNullException(nameof(book));
        _regular = Match(SKFontStyle.Normal);
        _italic = Match(SKFontStyle.Italic);
        _bold = Match(SKFontStyle.Bold);
        using var regular = new SKFont(_regular, MeasureSize);
        using var italic = new SKFont(_italic, MeasureSize);
        var widest = 0f;
        foreach (var page in book.Pages)
        {
            foreach (var line in page.Lines)
            {
                if (line.Kind is BookLineKind.Body or BookLineKind.Verse)
                    widest = Math.Max(widest, NaturalWidth(line, regular, italic) / MeasureSize);
            }
        }

        MeasureWidthEm = widest;
    }

    public BookPagination Book { get; }

    // The widest line of the book at a 1-pixel type size: the text block's width in ems.
    public float MeasureWidthEm { get; }

    // The page height, in points, for a book fitted into a viewport of this
    // size, or null where it keeps the plain fit. SkiaSharp draws a page at a
    // whole number of pixels and stretches that over the view, so a page of
    // 707.2 points (1414.4 pixels at 2x) shows its text resampled by a fraction
    // of a pixel, on screen and in the snapshots the turn shows. A height of a
    // whole multiple of 25 pixels makes the 0.68 (17/25) width whole pixels
    // too. Only at 1x and 2x, where such sizes are exact in binary floating
    // point; one point of width stays spare, so the fit is set by the height.
    public static double? WholePixelPageHeight(double viewportWidth, double viewportHeight, double displayScale)
    {
        if (displayScale is not (1 or 2)) return null;
        var fit = Math.Min(viewportHeight, (viewportWidth - 1) / (2 * (double)PageAspectRatio));
        var step = 25 / displayScale;
        var height = Math.Floor(fit / step) * step;
        return height > 0 ? height : null;
    }

    // The body type size that fits the text block on a page of this size.
    public float FontSize(float width, float height) => Math.Max(0, Math.Min(
        width / (MeasureWidthEm + 2 * SideMargin),
        height / (2 * HeadRoom + BookPagination.LinesPerPage * LineHeight)));

    // Draws page `pageIndex`, or a blank sheet of paper past the last page.
    public void Draw(SKCanvas canvas, float width, float height, int pageIndex)
    {
        canvas.Clear(Paper);
        if (pageIndex < 0 || pageIndex >= Book.PageCount || width <= 0 || height <= 0) return;
        var page = Book.Pages[pageIndex];
        var em = FontSize(width, height);
        if (em <= 0) return;
        using var regular = new SKFont(_regular, em) { Subpixel = true, Edging = SKFontEdging.Antialias };
        using var italic = new SKFont(_italic, em) { Subpixel = true, Edging = SKFontEdging.Antialias };
        using var ink = new SKPaint { Color = Ink, IsAntialias = true };
        using var quiet = new SKPaint { Color = Quiet, IsAntialias = true };
        var block = MeasureWidthEm * em;
        var left = (width - block) / 2;
        var top = (height - BookPagination.LinesPerPage * LineHeight * em) / 2;
        if (page.IsTitlePage)
        {
            DrawTitlePage(canvas, width, height, em, ink, quiet);
            return;
        }

        // Running head (not on a chapter's first page) and the page number in the outer corner.
        using var small = new SKFont(_regular, em * 0.72f) { Subpixel = true };
        if (!page.IsChapterOpening)
        {
            var head = page.IsLeft ? BookCopy.Title : Book.Chapters[page.ChapterIndex].Title;
            DrawSpaced(canvas, head.ToUpper(CultureInfo.InvariantCulture), width / 2, top / 2 + em * 0.3f, small, quiet, 0.12f * em);
        }

        var number = page.Number.ToString(CultureInfo.InvariantCulture);
        var footer = height - top / 2 + em * 0.3f;
        canvas.DrawText(number, page.IsLeft ? left : left + block, footer, page.IsLeft ? SKTextAlign.Left : SKTextAlign.Right, small, quiet);

        for (var i = 0; i < page.Lines.Count; i++)
        {
            var line = page.Lines[i];
            var baseline = top + (i + 0.78f) * LineHeight * em;
            switch (line.Kind)
            {
                case BookLineKind.ChapterLabel:
                    DrawSpaced(canvas, line.Text.TrimEnd('.').ToUpper(CultureInfo.InvariantCulture), width / 2, baseline, regular, quiet, 0.18f * em);
                    break;
                case BookLineKind.ChapterTitle:
                    using (var title = new SKFont(_bold, em * 1.4f) { Subpixel = true })
                        canvas.DrawText(line.Text, width / 2, baseline + em * 0.2f, SKTextAlign.Center, title, ink);
                    break;
                case BookLineKind.Break:
                    canvas.DrawText(line.Text, width / 2, baseline, SKTextAlign.Center, regular, quiet);
                    break;
                case BookLineKind.Body or BookLineKind.Verse:
                    DrawLine(canvas, line, left, block, baseline, em, regular, italic, ink);
                    break;
            }
        }
    }

    private void DrawTitlePage(SKCanvas canvas, float width, float height, float em, SKPaint ink, SKPaint quiet)
    {
        using var title = new SKFont(_bold, em * 1.9f) { Subpixel = true };
        using var author = new SKFont(_italic, em * 1.25f) { Subpixel = true };
        using var note = new SKFont(_regular, em * 0.8f) { Subpixel = true };
        var y = height * 0.3f;
        // "Alice’s Adventures" / "in Wonderland"
        var split = BookCopy.Title.IndexOf(" in ", StringComparison.Ordinal);
        canvas.DrawText(BookCopy.Title[..split], width / 2, y, SKTextAlign.Center, title, ink);
        canvas.DrawText(BookCopy.Title[(split + 1)..], width / 2, y + em * 2.3f, SKTextAlign.Center, title, ink);
        canvas.DrawText(BookCopy.Author, width / 2, y + em * 5f, SKTextAlign.Center, author, ink);
        using var rule = new SKPaint { Color = Quiet, StrokeWidth = Math.Max(1, em * 0.06f), IsAntialias = true };
        canvas.DrawLine(width / 2 - em * 2, y + em * 6.6f, width / 2 + em * 2, y + em * 6.6f, rule);
        canvas.DrawText(BookCopy.Edition, width / 2, y + em * 8.2f, SKTextAlign.Center, note, quiet);
        canvas.DrawText(BookCopy.Published, width / 2, height - height * 0.1f, SKTextAlign.Center, note, quiet);
    }

    // One line of prose or verse; justified lines stretch their word gaps to the block's width.
    private static void DrawLine(SKCanvas canvas, BookLine line, float left, float block, float baseline, float em, SKFont regular, SKFont italic, SKPaint ink)
    {
        var words = line.Text.Split(' ');
        var space = regular.MeasureText(" ");
        var indent = line.Indent * IndentStep * em;
        var gap = space;
        if (line.Justify && words.Length > 1)
        {
            var natural = 0f;
            var state = line.StartsItalic;
            foreach (var word in words) natural += WordWidth(word, ref state, regular, italic);
            var stretched = (block - indent - natural) / (words.Length - 1);
            if (stretched >= space && stretched <= space * MaxGapSpaces) gap = stretched;
        }

        var x = left + indent;
        var italicNow = line.StartsItalic;
        foreach (var word in words)
        {
            // Segments between _ markers alternate between roman and italic.
            var start = 0;
            for (var i = 0; i <= word.Length; i++)
            {
                if (i < word.Length && word[i] != '_') continue;
                if (i > start)
                {
                    var font = italicNow ? italic : regular;
                    var segment = word[start..i];
                    canvas.DrawText(segment, x, baseline, SKTextAlign.Left, font, ink);
                    x += font.MeasureText(segment);
                }

                if (i < word.Length) italicNow = !italicNow;
                start = i + 1;
            }

            x += gap;
        }
    }

    private static float WordWidth(string word, ref bool italic, SKFont regular, SKFont italicFont)
    {
        var width = 0f;
        var start = 0;
        for (var i = 0; i <= word.Length; i++)
        {
            if (i < word.Length && word[i] != '_') continue;
            if (i > start) width += (italic ? italicFont : regular).MeasureText(word.AsSpan(start, i - start));
            if (i < word.Length) italic = !italic;
            start = i + 1;
        }

        return width;
    }

    private static float NaturalWidth(BookLine line, SKFont regular, SKFont italic)
    {
        var state = line.StartsItalic;
        var width = line.Indent * IndentStep * regular.Size;
        var words = line.Text.Split(' ');
        foreach (var word in words) width += WordWidth(word, ref state, regular, italic);
        return width + (words.Length - 1) * regular.MeasureText(" ");
    }

    private static void DrawSpaced(SKCanvas canvas, string text, float centerX, float baseline, SKFont font, SKPaint paint, float tracking)
    {
        var total = font.MeasureText(text) + tracking * (text.Length - 1);
        var x = centerX - total / 2;
        foreach (var rune in text.EnumerateRunes())
        {
            var glyph = rune.ToString();
            canvas.DrawText(glyph, x, baseline, SKTextAlign.Left, font, paint);
            x += font.MeasureText(glyph) + tracking;
        }
    }

    // A book face: Georgia on Apple platforms, the system serif elsewhere.
    private static SKTypeface Match(SKFontStyle style) =>
        SKFontManager.Default.MatchFamily("Georgia", style)
        ?? SKFontManager.Default.MatchFamily("serif", style)
        ?? SKTypeface.FromFamilyName(null, style)
        ?? SKTypeface.Default;
}
