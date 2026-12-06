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
        new("Inspect a larger image.", "IMAGE DETAIL", "Single uses a larger image for this page. Compare its text and graphics during the turn."),
        new("Explore the sample.", "PAGECURL.MAUI", "Compare the scenes and adjust the options. The source includes each example."),
    });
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
