using System.Globalization;
using SkiaSharp;

namespace PageCurl.Demo;

// The Magazine scene's pictures (plan item D6): one landscape per spread,
// drawn in code (no image files, no downloads), twice as wide as a page so
// the left half fills the left page and the right half the right page. Each
// carries its story's text on the left page and the page numbers. Seeded, so
// every run draws the same pixels. Created on first use through a
// LazyImageSet, which owns and disposes them.
internal static class MagazineSpreadImages
{
    public const int Width = 1440;
    public const int Height = 960;
    // One page: half a picture (720x960, 3:4).
    public const float PageAspectRatio = Width / 2f / Height;
    private static readonly float[] ScrimStops = { 0f, 0.7f, 1f };

    public static LazyImageSet CreateSet() => new(MagazineCopy.Stories.Count, Create);

    public static SKImage Create(int spreadIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(spreadIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(spreadIndex, MagazineCopy.Stories.Count);
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        switch (spreadIndex % 4)
        {
            case 0: DrawCoast(canvas); break;
            case 1: DrawDunes(canvas); break;
            case 2: DrawLake(canvas); break;
            default: DrawAurora(canvas); break;
        }

        DrawText(canvas, spreadIndex);
        return SKImage.FromBitmap(bitmap);
    }

    private static void DrawCoast(SKCanvas canvas)
    {
        const float horizon = Height * 0.58f;
        FillVertical(canvas, 0, horizon, new SKColor(38, 52, 110), new SKColor(246, 160, 110), new SKColor(255, 211, 140));
        // The sun rises on the right page.
        var sun = new SKPoint(Width * 0.78f, horizon - 40);
        using (var glow = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(sun, 260, new[] { new SKColor(255, 236, 170, 200), new SKColor(255, 200, 120, 0) }, SKShaderTileMode.Clamp),
        })
        {
            canvas.DrawCircle(sun, 260, glow);
        }

        using (var disc = new SKPaint { IsAntialias = true, Color = new SKColor(255, 244, 205) }) canvas.DrawCircle(sun, 62, disc);
        FillVertical(canvas, horizon, Height, new SKColor(52, 82, 120), new SKColor(18, 34, 64));
        // The sun's path on the water.
        var random = new Random(11);
        using (var shimmer = new SKPaint { IsAntialias = true, Color = new SKColor(255, 222, 160, 170), StrokeCap = SKStrokeCap.Round })
        {
            for (var y = horizon + 8; y < Height; y += 14)
            {
                var spread = 30 + (y - horizon) * 0.45f;
                var width = (float)(spread * (0.4 + random.NextDouble() * 0.6));
                shimmer.StrokeWidth = 3 + (y - horizon) / 90;
                var x = sun.X + (float)((random.NextDouble() - 0.5) * spread * 0.6);
                canvas.DrawLine(x - width / 2, y, x + width / 2, y, shimmer);
            }
        }

        // Cliffs on the left page, a far headland on the right.
        using var cliff = new SKPaint { IsAntialias = true, Color = new SKColor(24, 26, 38) };
        using (var path = new SKPathBuilder())
        {
            path.MoveTo(0, Height * 0.42f);
            path.LineTo(Width * 0.10f, Height * 0.45f);
            path.LineTo(Width * 0.18f, Height * 0.50f);
            path.LineTo(Width * 0.26f, Height * 0.55f);
            path.LineTo(Width * 0.36f, Height * 0.64f);
            path.LineTo(Width * 0.31f, Height);
            path.LineTo(0, Height);
            path.Close();
            Fill(canvas, path, cliff);
        }

        using var far = new SKPaint { IsAntialias = true, Color = new SKColor(96, 76, 110) };
        using (var path = new SKPathBuilder())
        {
            path.MoveTo(Width * 0.84f, horizon);
            path.QuadTo(Width * 0.92f, horizon - 46, Width, horizon - 58);
            path.LineTo(Width, horizon);
            path.Close();
            Fill(canvas, path, far);
        }
    }

    private static void DrawDunes(SKCanvas canvas)
    {
        FillVertical(canvas, 0, Height * 0.6f, new SKColor(70, 140, 205), new SKColor(196, 222, 236));
        // A high sun over the left page.
        var sun = new SKPoint(Width * 0.22f, Height * 0.16f);
        using (var glow = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(sun, 190, new[] { new SKColor(255, 252, 230, 230), new SKColor(255, 252, 230, 0) }, SKShaderTileMode.Clamp),
        })
        {
            canvas.DrawCircle(sun, 190, glow);
        }

        // Ridges from back to front; each has a lit face and a shaded face.
        var ridges = new[]
        {
            (Base: Height * 0.52f, Amplitude: 40f, Phase: 0.4f, Light: new SKColor(232, 184, 128), Shade: new SKColor(196, 138, 92)),
            (Base: Height * 0.64f, Amplitude: 70f, Phase: 2.1f, Light: new SKColor(226, 164, 98), Shade: new SKColor(170, 104, 64)),
            (Base: Height * 0.80f, Amplitude: 90f, Phase: 4.0f, Light: new SKColor(214, 140, 76), Shade: new SKColor(140, 78, 46)),
        };
        foreach (var ridge in ridges)
        {
            using var lit = new SKPathBuilder();
            using var shade = new SKPathBuilder();
            lit.MoveTo(0, Height);
            shade.MoveTo(0, Height);
            for (var x = 0; x <= Width; x += 8)
            {
                var t = x / (float)Width;
                var crest = ridge.Base - ridge.Amplitude * MathF.Sin((t * 2.6f * MathF.PI) + ridge.Phase)
                    - 0.5f * ridge.Amplitude * MathF.Sin((t * 5.3f * MathF.PI) + ridge.Phase * 1.7f);
                lit.LineTo(x, crest);
                // The shaded face lies just below the crest, wider to the right (the sun is on the left).
                shade.LineTo(x, crest + 18 + 60 * t);
            }

            lit.LineTo(Width, Height);
            lit.Close();
            shade.LineTo(Width, Height);
            shade.Close();
            using var light = new SKPaint { IsAntialias = true, Color = ridge.Light };
            using var dark = new SKPaint { IsAntialias = true, Color = ridge.Shade };
            Fill(canvas, lit, light);
            Fill(canvas, shade, dark);
        }
    }

    private static void DrawLake(SKCanvas canvas)
    {
        const float shore = Height * 0.60f;
        FillVertical(canvas, 0, shore, new SKColor(120, 170, 220), new SKColor(214, 230, 240));
        var random = new Random(23);
        using var range = new SKPathBuilder();
        range.MoveTo(0, shore);
        for (var x = 0f; x <= Width; x += 90)
        {
            range.LineTo(x + (float)(random.NextDouble() * 40), shore - 110 - (float)(random.NextDouble() * 170));
            range.LineTo(x + 45, shore - 50 - (float)(random.NextDouble() * 80));
        }

        range.LineTo(Width, shore);
        range.Close();
        using var rangePath = range.Detach();
        using var rock = new SKPaint { IsAntialias = true, Color = new SKColor(78, 92, 118) };
        canvas.DrawPath(rangePath, rock);
        // Snow above a ragged line, on the rock only.
        canvas.Save();
        canvas.ClipPath(rangePath, SKClipOperation.Intersect, antialias: true);
        using (var snow = new SKPaint { IsAntialias = true, Color = new SKColor(240, 244, 248) })
        using (var snowLine = new SKPathBuilder())
        {
            snowLine.MoveTo(0, 0);
            for (var x = 0; x <= Width; x += 45)
            {
                snowLine.LineTo(x, shore - 200 + (x / 45 % 2 == 0 ? 0 : 26));
            }

            snowLine.LineTo(Width, 0);
            snowLine.Close();
            Fill(canvas, snowLine, snow);
        }

        canvas.Restore();

        // The water mirrors the range, darker and slightly blurred.
        FillVertical(canvas, shore, Height, new SKColor(70, 110, 150), new SKColor(24, 52, 80));
        canvas.Save();
        canvas.ClipRect(new SKRect(0, shore, Width, Height));
        canvas.Scale(1, -0.8f, 0, shore);
        using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4))
        using (var reflection = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(46, 64, 92, 170),
            MaskFilter = blur,
        })
        {
            canvas.DrawPath(rangePath, reflection);
        }

        canvas.Restore();
        // Pines on the near shore of the left page.
        using var pine = new SKPaint { IsAntialias = true, Color = new SKColor(16, 40, 34) };
        for (var index = 0; index < 7; index++)
        {
            var x = 20 + index * 62f + (float)(random.NextDouble() * 20);
            DrawPine(canvas, x, Height + 10, 220 + (float)(random.NextDouble() * 160), pine);
        }
    }

    private static void DrawAurora(SKCanvas canvas)
    {
        FillVertical(canvas, 0, Height, new SKColor(6, 12, 34), new SKColor(16, 34, 60));
        var random = new Random(37);
        using (var star = new SKPaint { IsAntialias = true })
        {
            for (var index = 0; index < 260; index++)
            {
                star.Color = new SKColor(255, 255, 255, (byte)(90 + random.Next(166)));
                canvas.DrawCircle((float)(random.NextDouble() * Width), (float)(random.NextDouble() * Height * 0.7), (float)(0.8 + random.NextDouble() * 1.8), star);
            }
        }

        // Curtains of light sweep across both pages.
        var bands = new[]
        {
            (Base: Height * 0.34f, Color: new SKColor(70, 230, 160), Phase: 0.2f),
            (Base: Height * 0.46f, Color: new SKColor(60, 200, 210), Phase: 1.6f),
            (Base: Height * 0.26f, Color: new SKColor(150, 110, 230), Phase: 3.1f),
        };
        foreach (var band in bands)
        {
            using var path = new SKPathBuilder();
            for (var x = 0; x <= Width; x += 10)
            {
                var t = x / (float)Width;
                var y = band.Base + 70 * MathF.Sin((t * 2.2f * MathF.PI) + band.Phase) + 30 * MathF.Sin((t * 6.1f * MathF.PI) + band.Phase);
                if (x == 0) path.MoveTo(x, y);
                else path.LineTo(x, y);
            }

            using var curve = path.Detach();
            using var wide = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 26);
            using var narrow = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6);
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 70,
                Color = band.Color.WithAlpha(120),
                MaskFilter = wide,
            };
            canvas.DrawPath(curve, paint);
            paint.StrokeWidth = 10;
            paint.Color = band.Color.WithAlpha(200);
            paint.MaskFilter = narrow;
            canvas.DrawPath(curve, paint);
        }

        // A dark hill and pines along the bottom.
        using var ground = new SKPaint { IsAntialias = true, Color = new SKColor(4, 8, 14) };
        using (var hill = new SKPathBuilder())
        {
            hill.MoveTo(0, Height * 0.86f);
            hill.QuadTo(Width * 0.35f, Height * 0.76f, Width * 0.6f, Height * 0.84f);
            hill.QuadTo(Width * 0.82f, Height * 0.9f, Width, Height * 0.8f);
            hill.LineTo(Width, Height);
            hill.LineTo(0, Height);
            hill.Close();
            Fill(canvas, hill, ground);
        }

        for (var index = 0; index < 9; index++)
        {
            var x = Width * 0.55f + index * 70 + (float)(random.NextDouble() * 30);
            DrawPine(canvas, x, Height * 0.9f, 120 + (float)(random.NextDouble() * 90), ground);
        }
    }

    // Kicker, headline and caption on the left page over a dark scrim; the
    // page numbers and the credit along the bottom of each page.
    private static void DrawText(SKCanvas canvas, int spreadIndex)
    {
        var story = MagazineCopy.Stories[spreadIndex];
        const float page = Width / 2f;
        const float margin = 56;
        using (var top = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 420),
                new[] { new SKColor(0, 0, 0, 160), new SKColor(0, 0, 0, 110), new SKColor(0, 0, 0, 0) },
                ScrimStops, SKShaderTileMode.Clamp),
        })
        {
            // Across both pages, so nothing stops at the fold.
            canvas.DrawRect(0, 0, Width, 420, top);
        }

        using (var bottom = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, Height - 140), new SKPoint(0, Height),
                new[] { new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 120) }, SKShaderTileMode.Clamp),
        })
        {
            canvas.DrawRect(0, Height - 140, Width, 140, bottom);
        }

        using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var soft = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, 215) };
        using var accent = new SKPaint { IsAntialias = true, Color = new SKColor(255, 210, 120) };
        using var kickerFont = new SKFont(SKTypeface.Default, 24);
        using var headlineFont = new SKFont(SKTypeface.Default, 62);
        using var captionFont = new SKFont(SKTypeface.Default, 27);
        using var folioFont = new SKFont(SKTypeface.Default, 24);

        canvas.DrawRect(margin, 64, 48, 6, accent);
        canvas.DrawText($"{MagazineCopy.Masthead} · {story.Kicker}", margin, 112, SKTextAlign.Left, kickerFont, accent);
        var y = DrawWrapped(canvas, story.Headline, margin, 186, page - 2 * margin, 70, headlineFont, white);
        DrawWrapped(canvas, story.Caption, margin, y + 18, page - 2 * margin, 36, captionFont, soft);

        var left = (spreadIndex * 2) + 1;
        canvas.DrawText(left.ToString("00", CultureInfo.InvariantCulture), margin, Height - 44, SKTextAlign.Left, folioFont, soft);
        canvas.DrawText((left + 1).ToString("00", CultureInfo.InvariantCulture), Width - margin, Height - 44, SKTextAlign.Right, folioFont, soft);
        canvas.DrawText(MagazineCopy.Credit, page + margin, Height - 44, SKTextAlign.Left, folioFont, soft);
    }

    // Returns the baseline below the last line drawn.
    private static float DrawWrapped(SKCanvas canvas, string text, float x, float y, float width, float lineHeight, SKFont font, SKPaint paint)
    {
        var line = string.Empty;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length == 0 || font.MeasureText(candidate) <= width)
            {
                line = candidate;
                continue;
            }

            canvas.DrawText(line, x, y, SKTextAlign.Left, font, paint);
            y += lineHeight;
            line = word;
        }

        if (line.Length > 0)
        {
            canvas.DrawText(line, x, y, SKTextAlign.Left, font, paint);
            y += lineHeight;
        }

        return y;
    }

    private static void Fill(SKCanvas canvas, SKPathBuilder builder, SKPaint paint)
    {
        using var path = builder.Detach();
        canvas.DrawPath(path, paint);
    }

    private static void FillVertical(SKCanvas canvas, float top, float bottom, params SKColor[] colors)
    {
        using var paint = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, bottom), colors, SKShaderTileMode.Clamp),
        };
        canvas.DrawRect(0, top, Width, bottom - top, paint);
    }

    private static void DrawPine(SKCanvas canvas, float x, float baseY, float height, SKPaint paint)
    {
        using var path = new SKPathBuilder();
        const int tiers = 4;
        for (var tier = 0; tier < tiers; tier++)
        {
            var tierTop = baseY - height + (tier * height / (tiers + 1));
            var tierBottom = tierTop + (height / 2.2f);
            var half = height * (0.10f + 0.05f * tier);
            path.MoveTo(x, tierTop);
            path.LineTo(x + half, tierBottom);
            path.LineTo(x - half, tierBottom);
            path.Close();
        }

        path.AddRect(new SKRect(x - height * 0.025f, baseY - height * 0.2f, x + height * 0.025f, baseY));
        Fill(canvas, path, paint);
    }
}
