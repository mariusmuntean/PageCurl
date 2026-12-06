using System.Globalization;
using SkiaSharp;

namespace PageCurl.Demo;

// The Calendar scene's month pages (plan item D5): a wall calendar bound
// along its top edge, one month per page. Pages are drawn when first shown
// (at most twelve) so the scene opens within the scene-switch budget. The
// demo owns and disposes them; the renderer only borrows them.
internal sealed class CalendarPageImages : IDisposable
{
    public const int Width = 720;
    public const int Height = 900;
    public const float AspectRatio = (float)Width / Height;
    public static readonly SKColor PaperColor = new(251, 248, 239);
    // The plain back of a month page, seen while it flips up over the binding.
    public static readonly SKColor BackColor = new(226, 221, 207);
    private const float BindingHeight = 64;

    // One accent per season: winter, spring, summer, autumn.
    private static readonly SKColor[] SeasonColors =
    {
        new(49, 87, 213), new(46, 125, 84), new(196, 120, 22), new(170, 64, 44),
    };

    private readonly SKImage?[] _months = new SKImage?[CalendarCopy.Months.Count];
    private bool _disposed;

    public int Count => _months.Length;

    // The number of month pages drawn so far.
    public int CreatedCount => _months.Count(image => image is not null);

    public SKImage this[int monthIndex]
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _months[monthIndex] ??= CreateMonth(monthIndex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        for (var index = 0; index < _months.Length; index++)
        {
            _months[index]?.Dispose();
            _months[index] = null;
        }
    }

    private static SKImage CreateMonth(int monthIndex)
    {
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(PaperColor);
        var accent = SeasonColors[(monthIndex + 1) % 12 / 3];
        using var accentPaint = new SKPaint { Color = accent, IsAntialias = true };
        using var binding = new SKPaint { Color = new SKColor(58, 60, 66), IsAntialias = true };
        using var hole = new SKPaint { Color = new SKColor(214, 208, 192), IsAntialias = true };
        using var ink = new SKPaint { Color = new SKColor(28, 33, 31), IsAntialias = true };
        using var muted = new SKPaint { Color = new SKColor(103, 108, 104), IsAntialias = true };
        using var rule = new SKPaint { Color = new SKColor(222, 216, 201), IsAntialias = true, StrokeWidth = 2 };
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var yearFont = new SKFont(SKTypeface.Default, 28);
        using var monthFont = new SKFont(SKTypeface.Default, 76);
        using var dayHeaderFont = new SKFont(SKTypeface.Default, 24);
        using var dayFont = new SKFont(SKTypeface.Default, 32);

        // The binding along the top edge: the page stays attached here.
        canvas.DrawRect(0, 0, Width, BindingHeight, binding);
        for (var ring = 0; ring < 12; ring++)
        {
            var x = 48 + ring * ((Width - 96f) / 11);
            canvas.DrawCircle(x, BindingHeight * 0.55f, 9, hole);
        }

        // Month header.
        canvas.DrawRect(0, BindingHeight, Width, 200, accentPaint);
        canvas.DrawText(CalendarCopy.Year.ToString(CultureInfo.InvariantCulture), 56, BindingHeight + 62, SKTextAlign.Left, yearFont, white);
        canvas.DrawText(CalendarCopy.Months[monthIndex], 56, BindingHeight + 156, SKTextAlign.Left, monthFont, white);

        // Weekday header (Monday first) and day grid.
        const float left = 40;
        var cell = (Width - 2 * left) / 7;
        var top = BindingHeight + 200 + 70f;
        for (var day = 0; day < 7; day++)
        {
            canvas.DrawText(CalendarCopy.Weekdays[day].ToString(), left + cell * (day + 0.5f), top, SKTextAlign.Center, dayHeaderFont, muted);
        }

        canvas.DrawLine(left, top + 22, Width - left, top + 22, rule);
        var first = new DateTime(CalendarCopy.Year, monthIndex + 1, 1);
        var column = ((int)first.DayOfWeek + 6) % 7;
        var row = 0;
        var rowHeight = 84f;
        for (var day = 1; day <= DateTime.DaysInMonth(CalendarCopy.Year, monthIndex + 1); day++)
        {
            var y = top + 78 + row * rowHeight;
            canvas.DrawText(day.ToString(CultureInfo.InvariantCulture), left + cell * (column + 0.5f), y, SKTextAlign.Center, dayFont,
                column >= 5 ? accentPaint : ink);
            if (++column == 7)
            {
                column = 0;
                row++;
            }
        }

        return SKImage.FromBitmap(bitmap);
    }
}
