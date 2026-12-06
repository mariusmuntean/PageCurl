using SkiaSharp;

namespace PageCurl.Demo;

// The Peel scene's two square pages (plan item D4): a sticky note with a
// question and the card it covers with the answer. The demo owns and
// disposes them; the renderer only borrows them.
internal sealed class PeelNoteImages : IDisposable
{
    public const int Size = 900;
    public static readonly SKColor NoteColor = new(255, 226, 122);
    public static readonly SKColor NoteBackColor = new(233, 201, 79);

    private PeelNoteImages(SKImage note, SKImage answer)
    {
        Note = note;
        Answer = answer;
    }

    public SKImage Note { get; }

    public SKImage Answer { get; }

    public static PeelNoteImages Create()
    {
        var note = CreateNote();
        try
        {
            return new PeelNoteImages(note, CreateAnswer());
        }
        catch
        {
            note.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Note.Dispose();
        Answer.Dispose();
    }

    private static SKImage CreateNote()
    {
        using var bitmap = new SKBitmap(Size, Size);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(NoteColor);
        using var band = new SKPaint { Color = new SKColor(245, 211, 96), IsAntialias = true };
        using var ink = new SKPaint { Color = new SKColor(40, 36, 24), IsAntialias = true };
        using var muted = new SKPaint { Color = new SKColor(112, 96, 44), IsAntialias = true };
        using var labelFont = new SKFont(SKTypeface.Default, 30);
        using var questionFont = new SKFont(SKTypeface.Default, 76);
        using var hintFont = new SKFont(SKTypeface.Default, 34);
        // The adhesive strip along the top edge, where the note stays stuck.
        canvas.DrawRect(0, 0, Size, 96, band);
        canvas.DrawText("QUESTION", 84, 190, SKTextAlign.Left, labelFont, muted);
        DrawWrapped(canvas, PeelNoteCopy.Question, 84, 300, Size - 168, 92, questionFont, ink);
        canvas.DrawText(PeelNoteCopy.NoteHint, Size - 84, Size - 84, SKTextAlign.Right, hintFont, muted);
        return SKImage.FromBitmap(bitmap);
    }

    private static SKImage CreateAnswer()
    {
        using var bitmap = new SKBitmap(Size, Size);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(251, 248, 239));
        using var cobalt = new SKPaint { Color = new SKColor(49, 87, 213), IsAntialias = true };
        using var ink = new SKPaint { Color = new SKColor(28, 33, 31), IsAntialias = true };
        using var muted = new SKPaint { Color = new SKColor(103, 108, 104), IsAntialias = true };
        using var labelFont = new SKFont(SKTypeface.Default, 30);
        using var answerFont = new SKFont(SKTypeface.Default, 120);
        using var hintFont = new SKFont(SKTypeface.Default, 34);
        canvas.DrawRect(84, 120, 54, 8, cobalt);
        canvas.DrawText("ANSWER", 84, 190, SKTextAlign.Left, labelFont, cobalt);
        canvas.DrawText(PeelNoteCopy.Answer, 84, 420, SKTextAlign.Left, answerFont, ink);
        canvas.DrawText(PeelNoteCopy.AnswerHint, 84, Size - 84, SKTextAlign.Left, hintFont, muted);
        return SKImage.FromBitmap(bitmap);
    }

    private static void DrawWrapped(SKCanvas canvas, string text, float x, float y, float width, float lineHeight, SKFont font, SKPaint paint)
    {
        var line = string.Empty;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length > 0 && font.MeasureText(candidate) > width)
            {
                canvas.DrawText(line, x, y, SKTextAlign.Left, font, paint);
                y += lineHeight;
                line = word;
            }
            else
            {
                line = candidate;
            }
        }

        if (line.Length > 0) canvas.DrawText(line, x, y, SKTextAlign.Left, font, paint);
    }
}
