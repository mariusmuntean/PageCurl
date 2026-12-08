namespace PageCurl.Demo;

internal readonly record struct DemoPageCopy(string Title, string Eyebrow, string Body)
{
    public static IReadOnlyList<DemoPageCopy> Pages { get; } = Array.AsReadOnly(new DemoPageCopy[]
    {
        new("Drag to turn the page.", "PAGE TURNS", "Start at an edge or corner. Release to finish the turn or let the page return."),
        new("Choose an anchor.", "ANCHORS", "Hold an edge in place, or pin one corner. Drag from a free edge to turn the page."),
        new("Read in either direction.", "NAVIGATION", "Drag a page, or use Previous and Next to move through the book."),
        new("Try the interactive page.", "LIVE CONTENT", "Choose Content, then View. Tap the counter button, then turn the page."),
        new("Choose the page back.", "REVERSE SIDE", "In Single, use Options to compare the front reversed, a plain color and the next page."),
        new("Adjust the turn.", "RELEASE", "Set how far to drag before changing pages. Enable flicks to turn with a quick gesture."),
        new("Read the fine print.", "MAP DETAIL", "Single and Benchmark draw this page as a map at twice the resolution. Read its smallest labels during the turn."),
        new("Explore the sample.", "PAGECURL.MAUI", "Compare the scenes and adjust the options. The source includes each example."),
    });

    // The high-detail page (plan item D8): drawn at twice the pixel size of
    // the others, with a town map (DetailMapPage) that needs the resolution.
    public const int DetailPageIndex = 6;
}

// The Peel scene's sticky note (plan item D4): a question on the note and the
// answer underneath it.
internal static class PeelNoteCopy
{
    public const string Question = "What has a spine but no bones?";
    public const string Answer = "A book.";
    public const string NoteHint = "Peel from the lower-right corner.";
    public const string AnswerHint = "Previous sticks the note back.";
}

// The Calendar scene's wall calendar (plan item D5): one month per page,
// bound along the top edge.
internal static class CalendarCopy
{
    public const int Year = 2027;
    public const string Weekdays = "MTWTFSS";

    public static IReadOnlyList<string> Months { get; } = Array.AsReadOnly(new[]
    {
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December",
    });

    public static string Description(int monthIndex) => monthIndex < Months.Count - 1
        ? $"Wall calendar, {Months[monthIndex]} {Year}. Lift the bottom edge, or use Next, to see {Months[monthIndex + 1]}."
        : $"Wall calendar, {Months[monthIndex]} {Year}, the last month. Use Previous to go back.";
}

// The Magazine scene's issue (plan item D6): one story per spread, each with
// a full-bleed picture drawn in code (MagazineSpreadImages) that runs across
// both pages. The text sits on the left page, clear of the fold.
internal readonly record struct MagazineStory(string Kicker, string Headline, string Caption);

internal static class MagazineCopy
{
    public const string Masthead = "FIELD NOTES";
    public const string Credit = "Generated illustration";

    public static IReadOnlyList<MagazineStory> Stories { get; } = Array.AsReadOnly(new MagazineStory[]
    {
        new("COAST", "Dawn on the coast", "One picture fills both pages and runs across the fold."),
        new("DUNES", "Wind-cut dunes", "This half arrived on the back of the page you turned."),
        new("LAKE", "A still alpine lake", "Drag the left page's outer edge to turn back."),
        new("AURORA", "Northern lights", "The last spread. Drag the left edge, or use Previous, to go back."),
    });

    // Two pages per story.
    public static int PageCount => Stories.Count * 2;

    public static string Description(int spreadIndex) => spreadIndex < Stories.Count - 1
        ? $"Magazine spread {spreadIndex + 1} of {Stories.Count}: {Stories[spreadIndex].Headline}. One picture runs across both pages. Drag the right page's outer edge, or use Next, to see {Stories[spreadIndex + 1].Headline}."
        : $"Magazine spread {spreadIndex + 1} of {Stories.Count}: {Stories[spreadIndex].Headline}, the last spread. One picture runs across both pages. Use Previous to go back.";
}

// The Book scene (plan item D7): two chapters of a public-domain novel set
// into pages (BookPagination); see THIRD-PARTY-NOTICES.md for the source.
internal static class BookCopy
{
    public const string Title = "Alice’s Adventures in Wonderland";
    public const string Author = "Lewis Carroll";
    public const string Edition = "Chapters I and II";
    public const string Published = "First published 1865. Public domain.";
    public const string ScrubberDescription = "Go to page";

    // The page range a spread shows, as in the page counter.
    public static string Pages(int leftPageIndex, int pageCount) => leftPageIndex + 1 < pageCount
        ? $"{leftPageIndex + 1}–{leftPageIndex + 2}"
        : $"{leftPageIndex + 1}";

    public static string ScrubberValue(int leftPageIndex, int pageCount, string chapterLabel) =>
        $"Pages {Pages(leftPageIndex, pageCount)} of {pageCount}, {chapterLabel}";
}
