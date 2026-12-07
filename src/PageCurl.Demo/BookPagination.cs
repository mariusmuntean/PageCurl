using System.Reflection;
using System.Text;

namespace PageCurl.Demo;

// The Book scene's text (plan item D7): the first two chapters of a
// public-domain novel, bundled with the app (Book/alice-chapters-1-2.txt, see
// THIRD-PARTY-NOTICES.md) and set into pages once. Lines are broken with a
// fixed table of character widths (close to a book face's), not with the
// platform's font, so every platform and window size gets the same pages and
// page numbers, like a printed book; the page view then scales the type to
// fit the page (BookPageStyle). No drawing or MAUI types here, so the layout
// can be checked on its own.
internal enum BookLineKind
{
    // A blank line slot.
    Blank,
    // Prose, justified unless it ends a paragraph.
    Body,
    // A line kept as written (verse, an address), indented by Indent.
    Verse,
    // A section break, drawn as centered asterisks.
    Break,
    // "CHAPTER I." on a chapter's first page.
    ChapterLabel,
    // The chapter's title under its label.
    ChapterTitle,
}

// One line of a page. Text keeps the source's _italic_ markers; StartsItalic
// says whether the line opens inside an italic span that began on an
// earlier line. Indent counts indent steps (BookPagination.IndentUnits each).
internal readonly record struct BookLine(BookLineKind Kind, string Text, int Indent = 0, bool Justify = false, bool StartsItalic = false);

internal sealed class BookPage
{
    public BookPage(int index, int chapterIndex, bool isTitlePage, bool isChapterOpening, IReadOnlyList<BookLine> lines, string accessibleText)
    {
        Index = index;
        ChapterIndex = chapterIndex;
        IsTitlePage = isTitlePage;
        IsChapterOpening = isChapterOpening;
        Lines = lines;
        AccessibleText = accessibleText;
    }

    public int Index { get; }

    // -1 on the title page.
    public int ChapterIndex { get; }

    public bool IsTitlePage { get; }

    public bool IsChapterOpening { get; }

    public IReadOnlyList<BookLine> Lines { get; }

    // What a screen reader announces for the page: its number and its text.
    public string AccessibleText { get; }

    public int Number => Index + 1;

    // Left pages have even indexes: a spread starts on the left (PageSpreadNavigationState).
    public bool IsLeft => Index % 2 == 0;
}

internal sealed record BookChapter(string Label, string Title);

internal sealed class BookPagination
{
    // Widths are in hundredths of an em of the body type.
    public const int EmUnits = 100;
    // The longest line: 20 ems, about 42 characters.
    public const int LineUnits = 2000;
    public const int LinesPerPage = 20;
    // One indent step (a paragraph's first line, a verse indent).
    public const int IndentUnits = 150;
    private const int SpaceUnits = 24;
    private const int UnknownUnits = 60;
    // Advance widths of ' ' to '~' (32-126), in hundredths of an em.
    private static readonly byte[] AsciiUnits =
    {
        24, 33, 41, 64, 61, 82, 71, 22, 38, 38, 47, 64, 27, 37, 27, 47, 61, 43, 56, 55, 56, 53, 57, 50, 60, 57, 31, 31,
        64, 64, 64, 48, 93, 67, 65, 64, 75, 65, 60, 73, 81, 39, 52, 69, 60, 93, 77, 74, 61, 74, 70, 56, 62, 76, 67, 98,
        71, 62, 60, 38, 47, 38, 64, 64, 50, 50, 56, 45, 57, 48, 33, 51, 58, 29, 29, 54, 29, 88, 59, 54, 57, 56, 41, 43,
        35, 58, 50, 74, 50, 49, 44, 43, 38, 43, 64,
    };
    // A chapter opens lower on its page: two blank slots, its label, its title, a blank slot.
    public const int ChapterOpeningLines = 5;
    private const string ResourceName = "PageCurl.Demo.Book.alice-chapters-1-2.txt";

    private BookPagination(IReadOnlyList<BookChapter> chapters, IReadOnlyList<BookPage> pages)
    {
        Chapters = chapters;
        Pages = pages;
    }

    public IReadOnlyList<BookChapter> Chapters { get; }

    public IReadOnlyList<BookPage> Pages { get; }

    public int PageCount => Pages.Count;

    // The bundled excerpt, as shipped.
    public static string ReadSourceText()
    {
        using var stream = typeof(BookPagination).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The book text resource {ResourceName} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static BookPagination Load() => Paginate(ReadSourceText());

    // Source format: chapters start with a "CHAPTER ..." line followed by the
    // title; paragraphs are separated by blank lines; a paragraph of asterisks
    // is a section break; a paragraph with indented lines is kept line by line.
    public static BookPagination Paginate(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var builder = new PageBuilder();
        builder.AddTitlePage();
        var chapters = new List<BookChapter>();
        var previousWasBreak = false;
        foreach (var paragraph in Paragraphs(source))
        {
            if (paragraph[0].StartsWith("CHAPTER ", StringComparison.Ordinal))
            {
                if (paragraph.Count < 2) throw new FormatException($"Chapter \"{paragraph[0]}\" has no title.");
                chapters.Add(new BookChapter(paragraph[0].Trim(), paragraph[1].Trim()));
                builder.StartChapter(chapters.Count - 1, chapters[^1]);
                previousWasBreak = false;
                continue;
            }

            if (chapters.Count == 0) throw new FormatException("The book text must start with a chapter.");
            if (paragraph.All(line => line.Trim().All(c => c is '*' or ' ')))
            {
                // Consecutive rows of asterisks are one break.
                if (!previousWasBreak) builder.AddBreak();
                previousWasBreak = true;
                continue;
            }

            if (paragraph.Any(line => line.Length > 0 && char.IsWhiteSpace(line[0])))
                builder.AddVerse(paragraph);
            else
                builder.AddProse(string.Join(' ', paragraph.Select(line => line.Trim())));
            previousWasBreak = false;
        }

        if (chapters.Count == 0) throw new FormatException("The book text has no chapters.");
        return new BookPagination(chapters, builder.Finish(chapters));
    }

    // The width of a word or line in hundredths of an em: _italic_ markers take no space.
    public static int Advance(string text)
    {
        var width = 0;
        foreach (var c in text)
        {
            if (c != '_') width += Advance(c);
        }

        return width;
    }

    public static int Advance(char c) => c switch
    {
        >= ' ' and <= '~' => AsciiUnits[c - ' '],
        '’' or '‘' => 23,
        '“' or '”' => 41,
        '—' => 86,
        '–' => 64,
        _ => UnknownUnits,
    };

    // The width of a line as set: its indent, its words and one space between each.
    public static int Advance(BookLine line)
    {
        var words = line.Text.Split(' ');
        return line.Indent * IndentUnits + words.Sum(Advance) + (words.Length - 1) * SpaceUnits;
    }

    // The text without italic markers, for screen readers and comparisons.
    public static string Plain(string text) => text.Replace("_", string.Empty, StringComparison.Ordinal);

    private static IEnumerable<List<string>> Paragraphs(string source)
    {
        var current = new List<string>();
        foreach (var raw in source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                if (current.Count > 0) yield return current;
                current = new List<string>();
                continue;
            }

            current.Add(line);
        }

        if (current.Count > 0) yield return current;
    }

    // Collects lines into pages of LinesPerPage slots.
    private sealed class PageBuilder
    {
        private readonly List<(int Chapter, bool Title, bool Opening, List<BookLine> Lines)> _pages = new();
        private List<BookLine>? _lines;
        private int _chapter = -1;
        // The first paragraph of a chapter or after a break is not indented.
        private bool _indentNext;

        public void AddTitlePage() => _pages.Add((-1, true, false, new List<BookLine>()));

        public void StartChapter(int index, BookChapter chapter)
        {
            _chapter = index;
            _lines = new List<BookLine>
            {
                new(BookLineKind.Blank, string.Empty),
                new(BookLineKind.Blank, string.Empty),
                new(BookLineKind.ChapterLabel, chapter.Label),
                new(BookLineKind.ChapterTitle, chapter.Title),
                new(BookLineKind.Blank, string.Empty),
            };
            _pages.Add((index, false, true, _lines));
            _indentNext = false;
        }

        public void AddBreak()
        {
            Add(new BookLine(BookLineKind.Blank, string.Empty));
            Add(new BookLine(BookLineKind.Break, "*   *   *"));
            Add(new BookLine(BookLineKind.Blank, string.Empty));
            _indentNext = false;
        }

        public void AddProse(string text)
        {
            var lines = Wrap(text.Split(' ', StringSplitOptions.RemoveEmptyEntries), _indentNext ? IndentUnits : 0, 0);
            for (var i = 0; i < lines.Count; i++)
            {
                var (words, italic) = lines[i];
                Add(new BookLine(BookLineKind.Body, string.Join(' ', words), i == 0 && _indentNext ? 1 : 0, Justify: i < lines.Count - 1, StartsItalic: italic));
            }

            _indentNext = true;
        }

        // Each source line stays a line; its leading spaces become indent
        // steps. A line too long for the page wraps with one more step.
        public void AddVerse(IReadOnlyList<string> source)
        {
            Add(new BookLine(BookLineKind.Blank, string.Empty));
            var italic = false;
            foreach (var line in source)
            {
                var spaces = line.Length - line.TrimStart().Length;
                var indent = 1 + (spaces + 2) / 4;
                var wrapped = Wrap(line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries), indent * IndentUnits, (indent + 1) * IndentUnits, italic);
                for (var i = 0; i < wrapped.Count; i++)
                {
                    var (words, startsItalic) = wrapped[i];
                    Add(new BookLine(BookLineKind.Verse, string.Join(' ', words), i == 0 ? indent : indent + 1, StartsItalic: startsItalic));
                }

                italic = EndsItalic(line, italic);
            }

            Add(new BookLine(BookLineKind.Blank, string.Empty));
            _indentNext = false;
        }

        public System.Collections.ObjectModel.ReadOnlyCollection<BookPage> Finish(IReadOnlyList<BookChapter> chapters)
        {
            var pages = new List<BookPage>(_pages.Count);
            foreach (var (chapter, title, opening, lines) in _pages)
            {
                // A page never ends on blank slots worth keeping.
                while (lines.Count > 0 && lines[^1].Kind == BookLineKind.Blank) lines.RemoveAt(lines.Count - 1);
                var index = pages.Count;
                pages.Add(new BookPage(index, chapter, title, opening, lines.AsReadOnly(), Describe(index, chapter, title, lines, chapters)));
            }

            return pages.AsReadOnly();
        }

        private void Add(BookLine line)
        {
            // Two blocks that each want a blank slot (stanzas, a break) share one.
            if (line.Kind == BookLineKind.Blank && _lines is { Count: > 0 } && _lines[^1].Kind == BookLineKind.Blank) return;
            if (_lines is null || _lines.Count == LinesPerPage)
            {
                // A new page does not start with blank slots.
                if (line.Kind == BookLineKind.Blank) return;
                _lines = new List<BookLine>(LinesPerPage);
                _pages.Add((_chapter, false, false, _lines));
            }

            _lines.Add(line);
        }

        // Greedy wrapping by width. Returns each line's words and whether it
        // starts inside an italic span.
        private static List<(List<string> Words, bool StartsItalic)> Wrap(string[] words, int firstIndent, int indent, bool italic = false)
        {
            var lines = new List<(List<string>, bool)>();
            var current = new List<string>();
            var startsItalic = italic;
            var length = firstIndent;
            foreach (var word in words)
            {
                var visible = Advance(word);
                if (current.Count > 0 && length + SpaceUnits + visible > LineUnits)
                {
                    lines.Add((current, startsItalic));
                    current = new List<string>();
                    startsItalic = italic;
                    length = indent;
                }

                length += (current.Count > 0 ? SpaceUnits : 0) + visible;
                current.Add(word);
                italic = EndsItalic(word, italic);
            }

            if (current.Count > 0) lines.Add((current, startsItalic));
            return lines;
        }

        private static bool EndsItalic(string text, bool italic)
        {
            foreach (var c in text)
            {
                if (c == '_') italic = !italic;
            }

            return italic;
        }

        private static string Describe(int index, int chapter, bool title, IReadOnlyList<BookLine> lines, IReadOnlyList<BookChapter> chapters)
        {
            if (title) return $"Page {index + 1}. {BookCopy.Title}, by {BookCopy.Author}. {BookCopy.Edition}.";
            var text = new StringBuilder($"Page {index + 1}.");
            foreach (var line in lines)
            {
                switch (line.Kind)
                {
                    case BookLineKind.ChapterLabel:
                        text.Append(' ').Append(chapters[chapter].Label);
                        break;
                    case BookLineKind.ChapterTitle:
                        text.Append(' ').Append(chapters[chapter].Title).Append('.');
                        break;
                    case BookLineKind.Body or BookLineKind.Verse when line.Text.Length > 0:
                        text.Append(' ').Append(Plain(line.Text));
                        break;
                }
            }

            return text.ToString();
        }
    }
}
