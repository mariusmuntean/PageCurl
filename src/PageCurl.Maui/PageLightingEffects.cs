using SkiaSharp;

namespace PageCurl.Maui;

/// <summary>
/// The Skia objects behind <see cref="PageLightingQuality.Shader"/> (plan item
/// R7), owned by one <see cref="PageCurlRenderer"/>: the compiled SkSL effect,
/// its color filter, the shadow filters and four paints. Nothing here changes
/// per frame; the shadow filters are rebuilt only when the page size changes.
/// </summary>
/// <remarks>
/// <para>
/// Skia hands the interpolated vertex colors of a mesh draw to the paint's
/// color pipeline, not to a runtime shader, which sees only the texture
/// coordinates. The renderer already writes each vertex's shade into those
/// colors, so the highlight is an SkSL <em>color filter</em> applied when the
/// front mesh is drawn a second time with its vertex colors: it reads the
/// shade per pixel and adds a narrow specular band where the shade marks the
/// bend. Per-frame data travels in the vertex arrays the renderer fills anyway,
/// so no effect, shader or uniform block is created per frame.
/// </para>
/// <para>
/// The shadows are drop-shadow-only image filters over mesh silhouettes. The
/// sheet shadow blurs the whole turning sheet (front and flap) twice, wide
/// and faint plus narrow and darker, and is drawn before the sheet, so only
/// the uncovered page underneath keeps it. The edge shadow blurs the flap
/// narrowly and is drawn after the front page, so it falls along the flap's
/// edges on the page it lies on.
/// </para>
/// </remarks>
internal sealed class PageLightingEffects : IDisposable
{
    /// <summary>
    /// The highlight color filter. Input: the front mesh's premultiplied vertex
    /// color, whose red channel is the vertex shade (white times shade). Output:
    /// premultiplied white with the highlight as alpha, drawn source-over.
    /// The band covers shades 0.905 to 0.995 and peaks at 0.95: the bent part of
    /// the sheet facing the viewer for cylinder, spread and cone turns (about a
    /// quarter turn into a cylinder curl, the steepest part of a spread's
    /// gentler bend). Flat paper (shade 1) gets none.
    /// </summary>
    internal const string HighlightSource = """
        const half kPeakShade = 0.95;
        const half kHalfWidth = 0.045;
        const half kIntensity = 0.32;

        half4 main(half4 color) {
            half shade = color.a > 0.0 ? color.r / color.a : 0.0;
            half band = 1.0 - smoothstep(0.0, kHalfWidth, abs(shade - kPeakShade));
            half highlight = kIntensity * band;
            return half4(highlight, highlight, highlight, highlight);
        }
        """;

    /// <summary>Wide, faint part of the sheet shadow: blur as a fraction of the shorter page side.</summary>
    internal const float CastShadowSigmaFraction = 0.03f;

    /// <summary>Narrow, darker shadows along edges: blur as a fraction of the shorter page side.</summary>
    internal const float EdgeShadowSigmaFraction = 0.008f;

    internal static readonly SKColor CastShadowColor = new(0, 0, 0, 72);

    internal static readonly SKColor EdgeShadowColor = new(0, 0, 0, 96);

    private readonly SKRuntimeEffect _effect;
    private readonly SKColorFilter _highlightFilter;
    private SKImageFilter? _castShadowFilter;
    private SKImageFilter? _sheetEdgeFilter;
    private SKImageFilter? _sheetShadowFilter;
    private SKImageFilter? _edgeShadowFilter;
    private float _shadowExtent = float.NaN;

    private PageLightingEffects(SKRuntimeEffect effect, SKColorFilter highlightFilter)
    {
        _effect = effect;
        _highlightFilter = highlightFilter;
        // Without a shader a mesh draw blends the paint color with the vertex
        // colors; white passes the vertex colors through unchanged.
        HighlightPaint = new SKPaint { Color = SKColors.White, IsAntialias = true, ColorFilter = highlightFilter };
        SilhouettePaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        SheetShadowPaint = new SKPaint();
        EdgeShadowPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
    }

    /// <summary>Draws the front mesh's vertex colors through the highlight filter.</summary>
    public SKPaint HighlightPaint { get; }

    /// <summary>Draws a mesh silhouette into the sheet shadow layer.</summary>
    public SKPaint SilhouettePaint { get; }

    /// <summary>Layer paint: the turning sheet's wide and narrow shadow on the page underneath.</summary>
    public SKPaint SheetShadowPaint { get; }

    /// <summary>Draws the flap mesh as the narrow shadow along its edges.</summary>
    public SKPaint EdgeShadowPaint { get; }

    /// <summary>The shorter page side the shadow filters were built for.</summary>
    internal float ShadowExtent => _shadowExtent;

    /// <summary>
    /// Compiles <paramref name="source"/> as an SkSL color filter. Returns null
    /// and the reason when Skia rejects it; the caller then shades per vertex.
    /// </summary>
    public static PageLightingEffects? TryCreate(string source, out string? failure)
    {
        SKRuntimeEffect? effect = null;
        try
        {
            effect = SKRuntimeEffect.CreateColorFilter(source, out var errors);
            if (effect is null)
            {
                failure = string.IsNullOrWhiteSpace(errors) ? "The lighting effect did not compile." : errors;
                return null;
            }

            var filter = effect.ToColorFilter();
            if (filter is null)
            {
                effect.Dispose();
                failure = "The lighting effect produced no color filter.";
                return null;
            }

            failure = null;
            return new PageLightingEffects(effect, filter);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            effect?.Dispose();
            failure = exception.Message;
            return null;
        }
    }

    /// <summary>
    /// Sizes the shadow blurs to the page: rebuilt only when the shorter page
    /// side changes, never per frame.
    /// </summary>
    public void UpdateShadows(float pageExtent)
    {
        // Exact comparison on purpose: the extent of a page only changes on a
        // resize, and an equal float rebuilds nothing.
        if (pageExtent == _shadowExtent) return;
        _shadowExtent = pageExtent;
        SheetShadowPaint.ImageFilter = null;
        EdgeShadowPaint.ImageFilter = null;
        DisposeFilters();
        var castSigma = MathF.Max(0.5f, pageExtent * CastShadowSigmaFraction);
        var edgeSigma = MathF.Max(0.5f, pageExtent * EdgeShadowSigmaFraction);
        _castShadowFilter = SKImageFilter.CreateDropShadowOnly(0, 0, castSigma, castSigma, CastShadowColor);
        _sheetEdgeFilter = SKImageFilter.CreateDropShadowOnly(0, 0, edgeSigma, edgeSigma, EdgeShadowColor);
        _sheetShadowFilter = SKImageFilter.CreateMerge(_castShadowFilter, _sheetEdgeFilter);
        _edgeShadowFilter = SKImageFilter.CreateDropShadowOnly(0, 0, edgeSigma, edgeSigma, EdgeShadowColor);
        SheetShadowPaint.ImageFilter = _sheetShadowFilter;
        EdgeShadowPaint.ImageFilter = _edgeShadowFilter;
    }

    private void DisposeFilters()
    {
        _sheetShadowFilter?.Dispose();
        _sheetShadowFilter = null;
        _castShadowFilter?.Dispose();
        _castShadowFilter = null;
        _sheetEdgeFilter?.Dispose();
        _sheetEdgeFilter = null;
        _edgeShadowFilter?.Dispose();
        _edgeShadowFilter = null;
    }

    public void Dispose()
    {
        HighlightPaint.Dispose();
        SilhouettePaint.Dispose();
        SheetShadowPaint.Dispose();
        EdgeShadowPaint.Dispose();
        DisposeFilters();
        _highlightFilter.Dispose();
        _effect.Dispose();
    }
}
