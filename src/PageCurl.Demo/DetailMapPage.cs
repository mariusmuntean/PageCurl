using System.Globalization;
using SkiaSharp;

namespace PageCurl.Demo;

// The high-detail page (plan item D8): page 7 of the generated set is drawn
// at twice the pixel size of the others, so it carries a town map whose
// street names, contour labels, legend and fine print are too small to read
// at the ordinary size. The town is fictional and drawn entirely in code.
// Coordinates are in page units (a 900 x 1200 page); the caller scales them.
internal static class DetailMapPage
{
    // The map's frame on the page, below the page's title and text.
    public static readonly SKRect Frame = new(84, 540, 816, 1088);

    public const string TownName = "Ostrel Ford";
    public const string FinePrint =
        "Ostrel Ford is a fictional town drawn in code. Contour interval 10 m. Grid squares 120 m. Not for navigation.";

    private static readonly string[] AvenueNames =
    {
        "Tanner Row", "Mill Lane", "Chapel Street", "Weavers Walk", "Granary Road", "Lantern Way", "Orchard Close",
    };

    private static readonly string[] CrossStreetNames =
    {
        "Ferry Street", "Bell Yard", "Market Hill", "Cooper Lane", "Saltings Road", "Kiln Street",
    };

    private static readonly (float X, float Y, float Step, int Rings, float Phase, int Base)[] Hills =
    {
        (215f, 655f, 13f, 14, 0.4f, 40),
        (705f, 975f, 12f, 12, 1.9f, 30),
        (760f, 600f, 11f, 8, 3.1f, 20),
    };

    private static readonly float[] RailDashes = { 4f, 4f };

    private static readonly SKColor Land = new(238, 239, 224);
    private static readonly SKColor Wood = new(214, 228, 196);
    private static readonly SKColor Tree = new(150, 184, 128);
    private static readonly SKColor Contour = new(176, 132, 84);
    private static readonly SKColor WaterEdge = new(112, 160, 196);
    private static readonly SKColor Water = new(170, 206, 228);
    private static readonly SKColor WaterText = new(44, 98, 150);
    private static readonly SKColor Casing = new(150, 144, 132);
    private static readonly SKColor Street = new(255, 255, 252);
    private static readonly SKColor MainRoad = new(243, 210, 112);
    private static readonly SKColor Building = new(196, 168, 150);
    private static readonly SKColor Ink = new(28, 33, 31);
    private static readonly SKColor Muted = new(92, 98, 94);
    private static readonly SKColor GridLine = new(120, 128, 140, 70);

    public static void Draw(SKCanvas canvas, float scale)
    {
        canvas.Save();
        canvas.Scale(scale);
        var frame = Frame;
        canvas.Save();
        canvas.ClipRect(frame);

        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var regular = new SKFont(SKTypeface.Default, 7) { Subpixel = true };
        using var italicFace = SKTypeface.FromFamilyName(null, SKFontStyle.Italic) ?? SKTypeface.Default;
        using var italic = new SKFont(italicFace, 8) { Subpixel = true };
        using var boldFace = SKTypeface.FromFamilyName(null, SKFontStyle.Bold) ?? SKTypeface.Default;
        using var bold = new SKFont(boldFace, 9) { Subpixel = true };
        using var text = new SKPaint { IsAntialias = true, Color = Ink };
        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, Color = Land, StrokeJoin = SKStrokeJoin.Round };

        fill.Color = Land;
        canvas.DrawRect(frame, fill);
        DrawWood(canvas, fill);
        DrawContours(canvas, stroke, regular, text, halo);
        DrawRiver(canvas, stroke, italic, text, halo);
        DrawRailway(canvas, stroke, regular, text, halo);
        DrawTown(canvas, fill, stroke, regular, bold, text, halo);
        DrawMainRoad(canvas, fill, stroke, regular, bold, text);
        DrawGrid(canvas, stroke, regular, text);
        canvas.Restore();

        DrawLegend(canvas, fill, stroke, regular, bold, text);
        DrawScaleAndNorth(canvas, fill, stroke, regular, bold, text);
        stroke.Color = Ink;
        stroke.StrokeWidth = 1.2f;
        canvas.DrawRect(frame, stroke);
        regular.Size = 5.5f;
        text.Color = Muted;
        canvas.DrawText(FinePrint, frame.Left, frame.Bottom + 9, SKTextAlign.Left, regular, text);
        canvas.Restore();
    }

    // A wood on the western hill, filled with small tree marks.
    private static void DrawWood(SKCanvas canvas, SKPaint fill)
    {
        using var woodBuilder = new SKPathBuilder();
        woodBuilder.MoveTo(96, 580);
        woodBuilder.CubicTo(170, 552, 290, 560, 330, 610);
        woodBuilder.CubicTo(360, 650, 330, 720, 270, 745);
        woodBuilder.CubicTo(210, 770, 120, 760, 96, 720);
        woodBuilder.Close();
        using var wood = woodBuilder.Detach();
        fill.Color = Wood;
        canvas.DrawPath(wood, fill);
        fill.Color = Tree;
        var bounds = wood.Bounds;
        for (var y = bounds.Top + 4; y < bounds.Bottom; y += 7)
        {
            for (var x = bounds.Left + 4; x < bounds.Right; x += 7)
            {
                var jx = x + (Hash(x, y) - 0.5f) * 3.5f;
                var jy = y + (Hash(y, x) - 0.5f) * 3.5f;
                if (wood.Contains(jx, jy)) canvas.DrawCircle(jx, jy, 1.3f, fill);
            }
        }
    }

    // Two hills as wobbled rings, one every 10 m, every fifth ring bold and labelled.
    private static void DrawContours(SKCanvas canvas, SKPaint stroke, SKFont font, SKPaint text, SKPaint halo)
    {
        font.Size = 5.5f;
        stroke.Color = Contour;
        foreach (var hill in Hills)
        {
            for (var k = 1; k <= hill.Rings; k++)
            {
                using var ringBuilder = new SKPathBuilder();
                var radius = hill.Step * k;
                for (var i = 0; i <= 96; i++)
                {
                    var a = i / 96f * 2 * MathF.PI;
                    var r = radius * (1 + 0.13f * MathF.Sin(3 * a + hill.Phase + k * 0.05f) + 0.06f * MathF.Sin(5 * a - hill.Phase));
                    var x = hill.X + r * MathF.Cos(a) * 1.25f;
                    var y = hill.Y + r * MathF.Sin(a);
                    if (i == 0) ringBuilder.MoveTo(x, y);
                    else ringBuilder.LineTo(x, y);
                }

                ringBuilder.Close();
                using var ring = ringBuilder.Detach();
                var index = k % 5 == 0;
                stroke.StrokeWidth = index ? 0.9f : 0.45f;
                canvas.DrawPath(ring, stroke);
                if (index)
                {
                    var height = (hill.Base + (hill.Rings - k) * 10).ToString(CultureInfo.InvariantCulture);
                    var a = 0.6f + hill.Phase;
                    var r = radius * (1 + 0.13f * MathF.Sin(3 * a + hill.Phase + k * 0.05f) + 0.06f * MathF.Sin(5 * a - hill.Phase));
                    var lx = hill.X + r * MathF.Cos(a) * 1.25f;
                    var ly = hill.Y + r * MathF.Sin(a) + 2;
                    text.Color = Contour;
                    canvas.DrawText(height, lx, ly, SKTextAlign.Center, font, halo);
                    canvas.DrawText(height, lx, ly, SKTextAlign.Center, font, text);
                }
            }

            // The summit: a spot height beside a small triangle.
            text.Color = Ink;
            using var summitBuilder = new SKPathBuilder();
            summitBuilder.MoveTo(hill.X, hill.Y - 2.5f);
            summitBuilder.LineTo(hill.X + 2.2f, hill.Y + 1.3f);
            summitBuilder.LineTo(hill.X - 2.2f, hill.Y + 1.3f);
            summitBuilder.Close();
            using var summit = summitBuilder.Detach();
            canvas.DrawPath(summit, text);
            canvas.DrawText((hill.Base + hill.Rings * 10 + 4).ToString(CultureInfo.InvariantCulture), hill.X + 3.5f, hill.Y + 1.8f, SKTextAlign.Left, font, text);
        }
    }

    private static void DrawRiver(SKCanvas canvas, SKPaint stroke, SKFont font, SKPaint text, SKPaint halo)
    {
        using var riverBuilder = new SKPathBuilder();
        riverBuilder.MoveTo(70, 842);
        riverBuilder.CubicTo(190, 790, 260, 905, 380, 850);
        riverBuilder.CubicTo(480, 805, 560, 760, 640, 790);
        riverBuilder.CubicTo(720, 820, 770, 720, 830, 700);
        using var river = riverBuilder.Detach();
        stroke.Color = WaterEdge;
        stroke.StrokeWidth = 13;
        canvas.DrawPath(river, stroke);
        stroke.Color = Water;
        stroke.StrokeWidth = 10.5f;
        canvas.DrawPath(river, stroke);

        // A stream feeding the river from the southern hill.
        using var streamBuilder = new SKPathBuilder();
        streamBuilder.MoveTo(812, 1090);
        streamBuilder.CubicTo(790, 960, 700, 880, 655, 786);
        using var stream = streamBuilder.Detach();
        stroke.Color = WaterEdge;
        stroke.StrokeWidth = 2.2f;
        canvas.DrawPath(stream, stroke);

        font.Size = 8;
        text.Color = WaterText;
        DrawRotated(canvas, "River Ostrel", 300, 878, -8, font, text, halo);
        font.Size = 5.5f;
        DrawRotated(canvas, "Kell Brook", 752, 925, 55, font, text, halo);
        text.Color = Ink;
    }

    private static void DrawRailway(SKCanvas canvas, SKPaint stroke, SKFont font, SKPaint text, SKPaint halo)
    {
        using var railBuilder = new SKPathBuilder();
        railBuilder.MoveTo(560, 530);
        railBuilder.CubicTo(600, 650, 640, 720, 690, 800);
        railBuilder.CubicTo(730, 870, 780, 900, 830, 920);
        using var rail = railBuilder.Detach();
        stroke.Color = Ink;
        stroke.StrokeWidth = 2.4f;
        canvas.DrawPath(rail, stroke);
        stroke.Color = Street;
        stroke.StrokeWidth = 1.2f;
        using var dashes = SKPathEffect.CreateDash(RailDashes, 0);
        stroke.PathEffect = dashes;
        canvas.DrawPath(rail, stroke);
        stroke.PathEffect = null;
        font.Size = 5.5f;
        text.Color = Muted;
        DrawRotated(canvas, "Ostrel Valley Railway", 628, 668, 62, font, text, halo);
        text.Color = Ink;
    }

    // The town: a rotated street grid with named streets and buildings in each block.
    private static void DrawTown(SKCanvas canvas, SKPaint fill, SKPaint stroke, SKFont font, SKFont bold, SKPaint text, SKPaint halo)
    {
        const float originX = 340, originY = 862, angle = -8, block = 40;
        var columns = AvenueNames.Length - 1;
        var rows = CrossStreetNames.Length - 1;
        canvas.Save();
        canvas.Translate(originX, originY);
        canvas.RotateDegrees(angle);

        // Buildings: a ring of plots inside every block.
        fill.Color = Building;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var left = column * block + 4;
                var top = row * block + 4;
                var size = block - 8;
                for (var p = 0; p < 5; p++)
                {
                    var w = 3.2f + Hash(column * 7 + p, row) * 2.4f;
                    var offset = p * (size / 5f);
                    canvas.DrawRect(left + offset + 0.4f, top + 0.4f, w, 5.5f, fill);
                    canvas.DrawRect(left + offset + 0.4f, top + size - 5.9f, w, 5.5f, fill);
                }

                for (var p = 1; p < 4; p++)
                {
                    var h = 3.2f + Hash(row * 5 + p, column) * 2.2f;
                    var offset = p * (size / 5f);
                    canvas.DrawRect(left + 0.4f, top + offset + 0.4f, 5.5f, h, fill);
                    canvas.DrawRect(left + size - 5.9f, top + offset + 0.4f, 5.5f, h, fill);
                }
            }
        }

        // The market square in the middle block.
        fill.Color = new SKColor(226, 218, 196);
        canvas.DrawRect(block + 3, 2 * block + 3, block - 6, block - 6, fill);

        var width = columns * block;
        var height = rows * block;
        stroke.Color = Casing;
        stroke.StrokeWidth = 5.2f;
        for (var c = 0; c <= columns; c++) canvas.DrawLine(c * block, -6, c * block, height + 6, stroke);
        for (var r = 0; r <= rows; r++) canvas.DrawLine(-6, r * block, width + 6, r * block, stroke);
        stroke.Color = Street;
        stroke.StrokeWidth = 4;
        for (var c = 0; c <= columns; c++) canvas.DrawLine(c * block, -6, c * block, height + 6, stroke);
        for (var r = 0; r <= rows; r++) canvas.DrawLine(-6, r * block, width + 6, r * block, stroke);

        font.Size = 4.2f;
        text.Color = Ink;
        for (var r = 0; r <= rows; r++)
        {
            // The main road runs along the fourth avenue, so labels keep clear of it.
            foreach (var c in new[] { 0, 1, 4 })
            {
                canvas.DrawText(CrossStreetNames[r], (c + 0.5f) * block, r * block + 1.2f, SKTextAlign.Center, font, text);
            }
        }

        for (var c = 0; c <= columns; c++)
        {
            if (c == 3) continue;
            for (var r = (c % 2); r < rows; r += 2)
            {
                canvas.Save();
                canvas.Translate(c * block + 1.2f, (r + 0.5f) * block);
                canvas.RotateDegrees(-90);
                canvas.DrawText(AvenueNames[c], 0, 0, SKTextAlign.Center, font, text);
                canvas.Restore();
            }
        }

        // Places in town, each with a small symbol and a fine label.
        font.Size = 4.6f;
        DrawPlace(canvas, "St Ann's", 0.5f * block, 0.5f * block, '+', fill, font, text, halo);
        DrawPlace(canvas, "School", 4.5f * block, 3.5f * block, 'S', fill, font, text, halo);
        DrawPlace(canvas, "Library", 4.5f * block, 0.5f * block, 'L', fill, font, text, halo);
        DrawPlace(canvas, "Post Office", 0.5f * block, 3.5f * block, 'P', fill, font, text, halo);
        DrawPlace(canvas, "Town Hall", 1.5f * block, 2.5f * block, 'H', fill, font, text, halo);
        canvas.Restore();

        bold.Size = 10;
        text.Color = Ink;
        var labelX = originX - 78;
        var labelY = originY + 100;
        canvas.DrawText(TownName.ToUpperInvariant(), labelX, labelY, SKTextAlign.Center, bold, halo);
        canvas.DrawText(TownName.ToUpperInvariant(), labelX, labelY, SKTextAlign.Center, bold, text);
    }

    private static void DrawMainRoad(SKCanvas canvas, SKPaint fill, SKPaint stroke, SKFont font, SKFont bold, SKPaint text)
    {
        using var roadBuilder = new SKPathBuilder();
        roadBuilder.MoveTo(440, 520);
        roadBuilder.CubicTo(480, 680, 450, 800, 465, 880);
        roadBuilder.CubicTo(475, 960, 440, 1050, 420, 1110);
        using var road = roadBuilder.Detach();
        stroke.Color = Casing;
        stroke.StrokeWidth = 7.5f;
        canvas.DrawPath(road, stroke);
        stroke.Color = MainRoad;
        stroke.StrokeWidth = 5.8f;
        canvas.DrawPath(road, stroke);

        // Route shields.
        bold.Size = 5.5f;
        foreach (var (x, y) in new[] { (459f, 612f), (448f, 1076f) })
        {
            fill.Color = new SKColor(46, 125, 84);
            canvas.DrawRoundRect(x - 9, y - 5, 18, 8, 1.5f, 1.5f, fill);
            text.Color = SKColors.White;
            canvas.DrawText("B 214", x, y + 1, SKTextAlign.Center, bold, text);
        }

        text.Color = Ink;
        font.Size = 4.6f;
        canvas.DrawText("Ford Bridge", 476, 812, SKTextAlign.Left, font, text);
    }

    // A 120 m reference grid with letters along the top and numbers down the side.
    private static void DrawGrid(SKCanvas canvas, SKPaint stroke, SKFont font, SKPaint text)
    {
        var frame = Frame;
        stroke.Color = GridLine;
        stroke.StrokeWidth = 0.4f;
        const float cell = 122;
        font.Size = 6;
        text.Color = Muted;
        var index = 0;
        for (var x = frame.Left; x <= frame.Right + 0.5f; x += cell, index++)
        {
            canvas.DrawLine(x, frame.Top, x, frame.Bottom, stroke);
            if (x + cell <= frame.Right + 0.5f)
                canvas.DrawText(((char)('A' + index)).ToString(), x + cell / 2, frame.Top + 8, SKTextAlign.Center, font, text);
        }

        index = 0;
        for (var y = frame.Top; y <= frame.Bottom + 0.5f; y += cell * 0.9f, index++)
        {
            canvas.DrawLine(frame.Left, y, frame.Right, y, stroke);
            if (y + cell * 0.9f <= frame.Bottom + 0.5f)
                canvas.DrawText((index + 1).ToString(CultureInfo.InvariantCulture), frame.Left + 4, y + cell * 0.45f, SKTextAlign.Left, font, text);
        }

        text.Color = Ink;
    }

    private static void DrawLegend(SKCanvas canvas, SKPaint fill, SKPaint stroke, SKFont font, SKFont bold, SKPaint text)
    {
        var box = new SKRect(Frame.Left + 10, Frame.Bottom - 92, Frame.Left + 118, Frame.Bottom - 10);
        fill.Color = new SKColor(255, 255, 252, 236);
        canvas.DrawRect(box, fill);
        stroke.Color = Muted;
        stroke.StrokeWidth = 0.5f;
        canvas.DrawRect(box, stroke);
        bold.Size = 6;
        text.Color = Ink;
        canvas.DrawText("LEGEND", box.Left + 6, box.Top + 10, SKTextAlign.Left, bold, text);
        font.Size = 5;
        var y = box.Top + 20;
        void Row(string label, Action<float, float> symbol)
        {
            symbol(box.Left + 6, y);
            canvas.DrawText(label, box.Left + 28, y + 1.8f, SKTextAlign.Left, font, text);
            y += 10;
        }

        Row("Main road (B 214)", (x, cy) => { stroke.Color = MainRoad; stroke.StrokeWidth = 4; canvas.DrawLine(x, cy, x + 16, cy, stroke); });
        Row("Street", (x, cy) => { stroke.Color = Casing; stroke.StrokeWidth = 3.5f; canvas.DrawLine(x, cy, x + 16, cy, stroke); stroke.Color = Street; stroke.StrokeWidth = 2.4f; canvas.DrawLine(x, cy, x + 16, cy, stroke); });
        Row("Railway", (x, cy) => { stroke.Color = Ink; stroke.StrokeWidth = 2; canvas.DrawLine(x, cy, x + 16, cy, stroke); });
        Row("River and stream", (x, cy) => { stroke.Color = Water; stroke.StrokeWidth = 4; canvas.DrawLine(x, cy, x + 16, cy, stroke); });
        Row("Contour, 10 m", (x, cy) => { stroke.Color = Contour; stroke.StrokeWidth = 0.6f; canvas.DrawLine(x, cy, x + 16, cy, stroke); });
        Row("Woodland", (x, cy) => { fill.Color = Wood; canvas.DrawRect(x, cy - 3, 16, 6, fill); });
        Row("Building", (x, cy) => { fill.Color = Building; canvas.DrawRect(x + 4, cy - 3, 8, 6, fill); });
        stroke.StrokeWidth = 0.5f;
    }

    private static void DrawScaleAndNorth(SKCanvas canvas, SKPaint fill, SKPaint stroke, SKFont font, SKFont bold, SKPaint text)
    {
        // 122 units is 120 m, so 0-300 m spans 305 units; draw 0-200 m.
        const float metre = 122f / 120f;
        var left = Frame.Right - 230;
        var top = Frame.Bottom - 22;
        for (var i = 0; i < 8; i++)
        {
            fill.Color = i % 2 == 0 ? Ink : SKColors.White;
            canvas.DrawRect(left + i * 25 * metre, top, 25 * metre, 3, fill);
        }

        stroke.Color = Ink;
        stroke.StrokeWidth = 0.4f;
        canvas.DrawRect(left, top, 200 * metre, 3, stroke);
        font.Size = 5;
        text.Color = Ink;
        for (var m = 0; m <= 200; m += 50)
        {
            canvas.DrawText(m.ToString(CultureInfo.InvariantCulture), left + m * metre, top - 2, SKTextAlign.Center, font, text);
        }

        canvas.DrawText("metres", left + 200 * metre + 4, top + 3, SKTextAlign.Left, font, text);

        var nx = Frame.Right - 18;
        var ny = Frame.Top + 22;
        using var arrowBuilder = new SKPathBuilder();
        arrowBuilder.MoveTo(nx, ny - 12);
        arrowBuilder.LineTo(nx + 5, ny + 6);
        arrowBuilder.LineTo(nx, ny + 2);
        arrowBuilder.LineTo(nx - 5, ny + 6);
        arrowBuilder.Close();
        using var arrow = arrowBuilder.Detach();
        fill.Color = Ink;
        canvas.DrawPath(arrow, fill);
        bold.Size = 7;
        canvas.DrawText("N", nx, ny + 15, SKTextAlign.Center, bold, text);
    }

    private static void DrawPlace(SKCanvas canvas, string name, float x, float y, char symbol, SKPaint fill, SKFont font, SKPaint text, SKPaint halo)
    {
        fill.Color = Ink;
        canvas.DrawCircle(x, y, 3, fill);
        text.Color = SKColors.White;
        canvas.DrawText(symbol.ToString(), x, y + 1.6f, SKTextAlign.Center, font, text);
        text.Color = Ink;
        canvas.DrawText(name, x, y + 8.5f, SKTextAlign.Center, font, halo);
        canvas.DrawText(name, x, y + 8.5f, SKTextAlign.Center, font, text);
    }

    private static void DrawRotated(SKCanvas canvas, string label, float x, float y, float degrees, SKFont font, SKPaint text, SKPaint halo)
    {
        canvas.Save();
        canvas.Translate(x, y);
        canvas.RotateDegrees(degrees);
        canvas.DrawText(label, 0, 0, SKTextAlign.Center, font, halo);
        canvas.DrawText(label, 0, 0, SKTextAlign.Center, font, text);
        canvas.Restore();
    }

    // A fixed pseudo-random value in [0, 1) for a point, so the page is identical every time.
    private static float Hash(float x, float y)
    {
        unchecked
        {
            var h = (uint)(BitConverter.SingleToInt32Bits(x) * 73856093) ^ (uint)(BitConverter.SingleToInt32Bits(y) * 19349663);
            h ^= h >> 13;
            h *= 0x5bd1e995;
            h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }
    }
}
