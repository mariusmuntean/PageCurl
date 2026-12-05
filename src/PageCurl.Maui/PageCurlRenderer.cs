using PageCurl.Core;
using SkiaSharp;

namespace PageCurl.Maui;

/// <summary>Per-frame inputs for <see cref="PageCurlRenderer"/>.</summary>
internal readonly record struct PageCurlRenderFrame(
    SKColor SurfaceColor,
    PageViewportRect ContentViewport,
    SKImage? FrontImage,
    SKImage? BackImage,
    SKImage? UnderPageImage,
    SKImage? PreviousPageImage,
    PageBacksideMode BacksideMode,
    float BacksideDimFactor,
    SKColor BacksideColor,
    PageTurnSnapshot Snapshot,
    CurlPose Pose);

/// <summary>
/// Draws one page-turn frame onto any <see cref="SKCanvas"/>. It owns the
/// paints, shaders, mesh buffer and Skia vertex arrays; images stay caller-owned.
/// </summary>
internal sealed class PageCurlRenderer
{
    private static readonly SKSamplingOptions ImageSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    // Software backend (plan item R4): no mipmaps for raster page images.
    private static readonly SKSamplingOptions ImageSamplingWithoutMipmaps = new(SKFilterMode.Linear, SKMipmapMode.None);

    /// <summary>
    /// Internal switch: the tessellation that <see cref="PageMeshTessellation.Auto"/>
    /// resolves to. Adaptive meshes become the default only with device
    /// evidence (plan item G4); until then the shipped default stays the grid.
    /// </summary>
    internal const PageMeshTessellation AutoTessellation = PageMeshTessellation.Grid;

    /// <summary>
    /// Internal switch for plan item R1: whether renderers upload GPU copies of
    /// the page images, with mipmaps, on idle frames. It applies only when a
    /// frame has a live <see cref="GRContext"/>; raster surfaces never upload.
    /// </summary>
    internal const bool PreUploadTexturesByDefault = true;

    private static readonly AdaptiveMeshBuilder PublicAdaptiveBuilder = PageCurlGeometry.BuildAdaptive;
    private readonly PageCurlOptions _options;
    private PageMeshBuffer? _meshBuffer;
    private readonly PageAdaptiveMeshBuffer? _adaptiveMeshBuffer;
    private readonly AdaptiveMeshBuilder? _edgeAdaptiveBuilder;
    private readonly AdaptiveMeshBuilder? _spreadAdaptiveBuilder;
    private readonly AdaptiveMeshBuilder? _coneAdaptiveBuilder;
    private SKPaint? _frontPaint;
    private SKPaint? _backPaint;
    private SKPaint? _imagePaint;
    private SKPaint? _placeholderPaint;
    private readonly SKPoint[] _frontPoints;
    private readonly SKPoint[] _frontTexturePoints;
    private readonly SKColor[] _frontColors;
    private readonly SKPoint[] _backPoints;
    private readonly SKPoint[] _backTexturePoints;
    private readonly SKColor[] _backColors;
    private SKShader? _frontShader;
    private SKShader? _backShader;
    private SKImage? _frontShaderImage;
    private SKImage? _backShaderImage;
    private int _previousFrontVertexCount;
    private int _previousBackVertexCount;
    private PageTextureCache _textures = new();

    /// <summary>Draws the mesh selected by <see cref="PageCurlOptions.Tessellation"/>.</summary>
    public PageCurlRenderer(PageCurlOptions options)
        : this(options, TessellationOf(options))
    {
    }

    /// <summary>
    /// Draws the given tessellation; <see cref="PageMeshTessellation.Auto"/>
    /// resolves to <see cref="AutoTessellation"/>. In adaptive mode every
    /// active turn (edge, spread and pinned corner) uses
    /// <see cref="PageCurlGeometry.BuildAdaptive"/>, and the Skia arrays are
    /// sized to the adaptive capacity instead of the grid's.
    /// </summary>
    internal PageCurlRenderer(PageCurlOptions options, PageMeshTessellation tessellation)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (tessellation is < PageMeshTessellation.Auto or > PageMeshTessellation.Adaptive)
        {
            throw new ArgumentOutOfRangeException(nameof(tessellation));
        }

        _options = options;
        Tessellation = tessellation == PageMeshTessellation.Auto ? AutoTessellation : tessellation;
        int capacity;
        if (Tessellation == PageMeshTessellation.Adaptive)
        {
            _adaptiveMeshBuffer = new PageAdaptiveMeshBuffer();
            // Validates the options at construction, as the grid buffer does;
            // an inactive pose writes a flat quad.
            PageCurlGeometry.BuildAdaptive(_adaptiveMeshBuffer, System.Numerics.Vector2.One, default, options);
            _edgeAdaptiveBuilder = PublicAdaptiveBuilder;
            _spreadAdaptiveBuilder = PublicAdaptiveBuilder;
            _coneAdaptiveBuilder = PublicAdaptiveBuilder;
            capacity = Math.Max(_adaptiveMeshBuffer.FrontVertices.Length, _adaptiveMeshBuffer.BackVertices.Length);
        }
        else
        {
            _meshBuffer = new PageMeshBuffer(options);
            capacity = Math.Max(_meshBuffer.FrontVertices.Length, _meshBuffer.BackVertices.Length);
        }

        _frontPoints = new SKPoint[capacity];
        _frontTexturePoints = new SKPoint[capacity];
        _frontColors = new SKColor[capacity];
        _backPoints = new SKPoint[capacity];
        _backTexturePoints = new SKPoint[capacity];
        _backColors = new SKColor[capacity];
        EnsureResources();
    }

    /// <summary>
    /// Comparison switch used by tests and benchmarks since G1. With
    /// <paramref name="useAdaptiveMesh"/>, single-page edge turns use
    /// <see cref="PageCurlGeometry.BuildAdaptive"/>; other turns keep the grid.
    /// </summary>
    internal PageCurlRenderer(PageCurlOptions options, bool useAdaptiveMesh)
        : this(options, useAdaptiveMesh, spreadAdaptiveBuilder: null)
    {
    }

    /// <summary>
    /// As the comparison switch above; spread turns also use adaptive meshes when
    /// <paramref name="spreadAdaptiveBuilder"/> is given. Tests and benchmarks
    /// pass a Core builder here; the public
    /// <see cref="PageCurlGeometry.BuildAdaptive"/> builds the same spread strips.
    /// </summary>
    internal PageCurlRenderer(PageCurlOptions options, bool useAdaptiveMesh, AdaptiveMeshBuilder? spreadAdaptiveBuilder)
        : this(options, useAdaptiveMesh, spreadAdaptiveBuilder, coneAdaptiveBuilder: null)
    {
    }

    /// <summary>
    /// As above; pinned-corner (cone) turns also use adaptive meshes when
    /// <paramref name="coneAdaptiveBuilder"/> is given. The public
    /// <see cref="PageCurlGeometry.BuildAdaptive"/> builds the same cone wedges.
    /// This comparison mode keeps the grid as a fallback, so it allocates both
    /// buffers and sizes the Skia arrays to the larger (grid) capacity.
    /// </summary>
    internal PageCurlRenderer(
        PageCurlOptions options,
        bool useAdaptiveMesh,
        AdaptiveMeshBuilder? spreadAdaptiveBuilder,
        AdaptiveMeshBuilder? coneAdaptiveBuilder)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        Tessellation = useAdaptiveMesh ? PageMeshTessellation.Adaptive : PageMeshTessellation.Grid;
        _edgeAdaptiveBuilder = useAdaptiveMesh ? PublicAdaptiveBuilder : null;
        _spreadAdaptiveBuilder = useAdaptiveMesh ? spreadAdaptiveBuilder : null;
        _coneAdaptiveBuilder = useAdaptiveMesh ? coneAdaptiveBuilder : null;
        _meshBuffer = new PageMeshBuffer(options);
        _adaptiveMeshBuffer = useAdaptiveMesh ? new PageAdaptiveMeshBuffer() : null;
        var frontCapacity = Math.Max(_meshBuffer.FrontVertices.Length, _adaptiveMeshBuffer?.FrontVertices.Length ?? 0);
        var backCapacity = Math.Max(_meshBuffer.BackVertices.Length, _adaptiveMeshBuffer?.BackVertices.Length ?? 0);
        _frontPoints = new SKPoint[frontCapacity];
        _frontTexturePoints = new SKPoint[frontCapacity];
        _frontColors = new SKColor[frontCapacity];
        _backPoints = new SKPoint[backCapacity];
        _backTexturePoints = new SKPoint[backCapacity];
        _backColors = new SKColor[backCapacity];
        EnsureResources();
    }

    /// <summary>The resolved tessellation: <see cref="PageMeshTessellation.Grid"/> or <see cref="PageMeshTessellation.Adaptive"/>.</summary>
    internal PageMeshTessellation Tessellation { get; }

    /// <summary>
    /// The grid buffer. Adaptive renderers do not draw it and create it only
    /// when it is first requested here.
    /// </summary>
    public PageMeshBuffer MeshBuffer => _meshBuffer ??= new PageMeshBuffer(_options);

    /// <summary>The adaptive buffer, when adaptive meshes are enabled.</summary>
    internal PageAdaptiveMeshBuffer? AdaptiveMeshBuffer => _adaptiveMeshBuffer;

    /// <summary>Length of each Skia vertex array (front and back).</summary>
    internal int SkiaVertexCapacity => Math.Max(_frontPoints.Length, _backPoints.Length);

    /// <summary>Whether the last active frame was drawn from the adaptive buffer.</summary>
    internal bool LastFrameUsedAdaptiveMesh { get; private set; }

    /// <summary>
    /// Whether idle frames with a live <see cref="GRContext"/> upload GPU copies
    /// of the page images (plan item R1). Defaults to <see cref="PreUploadTexturesByDefault"/>.
    /// </summary>
    internal bool PreUploadTextures { get; set; } = PreUploadTexturesByDefault;

    /// <summary>The GPU copies this renderer owns.</summary>
    internal PageTextureCache Textures => _textures;

    /// <summary>
    /// Whether whole-page images are sampled with mipmaps (the default). The
    /// software backend turns this off: on a raster canvas a mipmapped draw
    /// builds and caches a mipmap chain on the CPU (plan item R4).
    /// </summary>
    internal bool UseMipmaps { get; set; } = true;

    /// <summary>Test seam: replaces the GPU uploader. Disposes the current copies.</summary>
    internal void UseTextureCache(PageTextureCache textures)
    {
        ArgumentNullException.ThrowIfNull(textures);
        ReleaseShaders();
        _textures.Clear();
        _textures = textures;
    }

    /// <summary>Builds an adaptive mesh with the signature of <see cref="PageCurlGeometry.BuildAdaptive"/>.</summary>
    internal delegate void AdaptiveMeshBuilder(
        PageAdaptiveMeshBuffer buffer,
        System.Numerics.Vector2 pageSize,
        CurlPose pose,
        PageCurlOptions options);

    private static PageMeshTessellation TessellationOf(PageCurlOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Tessellation;
    }

    /// <summary>
    /// Draws a frame. <paramref name="context"/> is the surface's GPU context,
    /// or null for raster surfaces. With a live <see cref="GRContext"/>, idle
    /// frames upload mipmapped GPU copies of the page images and later frames
    /// draw those copies; the pixels are the same.
    /// </summary>
    public void Render(SKCanvas canvas, GRRecordingContext? context, in PageCurlRenderFrame frame) =>
        RenderWithTextureContext(canvas, TextureContextOf(context), in frame);

    /// <summary>
    /// Draws a frame with an explicit texture context: the object the cache
    /// keys GPU copies by and passes to its uploader, or null for no copies.
    /// </summary>
    internal void RenderWithTextureContext(SKCanvas canvas, object? textureContext, in PageCurlRenderFrame frame)
    {
        EnsureResources();
        var snapshot = frame.Snapshot;
        if (_textures.Update(
                PreUploadTextures ? textureContext : null,
                snapshot.State == PageTurnState.Idle,
                frame.FrontImage,
                frame.BackImage,
                frame.UnderPageImage,
                frame.PreviousPageImage))
        {
            // A shader may still reference a disposed copy.
            ReleaseShaders();
        }

        var frontImage = _textures.Resolve(frame.FrontImage);
        canvas.Clear(frame.SurfaceColor);

        var viewport = frame.ContentViewport;
        var pageRect = ToSkRect(viewport);
        var pageSize = viewport.Size;
        var underPageImage = snapshot.Direction == PageTurnDirection.Backward
            ? frame.PreviousPageImage ?? frame.UnderPageImage
            : frame.UnderPageImage;
        DrawImage(canvas, _textures.Resolve(underPageImage), pageRect);

        if (snapshot.State == PageTurnState.Idle)
        {
            DrawImage(canvas, frontImage, pageRect);
            return;
        }

        MeshVertex[] frontVertices;
        int frontVertexCount;
        MeshVertex[] backVertices;
        int backVertexCount;
        var isCone = frame.Pose.LockedAnchor.IsCorner();
        var adaptiveBuilder = _adaptiveMeshBuffer is null
            ? null
            : isCone
                ? _coneAdaptiveBuilder
                : _options.TurnAcrossHinge ? _spreadAdaptiveBuilder : _edgeAdaptiveBuilder;
        if (adaptiveBuilder is not null)
        {
            adaptiveBuilder(_adaptiveMeshBuffer!, pageSize, frame.Pose, _options);
            frontVertices = _adaptiveMeshBuffer!.FrontVertices;
            frontVertexCount = _adaptiveMeshBuffer.FrontVertexCount;
            backVertices = _adaptiveMeshBuffer.BackVertices;
            backVertexCount = _adaptiveMeshBuffer.BackVertexCount;
            LastFrameUsedAdaptiveMesh = true;
        }
        else
        {
            var meshBuffer = _meshBuffer!;
            PageCurlGeometry.Build(meshBuffer, pageSize, frame.Pose, _options);
            frontVertices = meshBuffer.FrontVertices;
            frontVertexCount = meshBuffer.FrontVertexCount;
            backVertices = meshBuffer.BackVertices;
            backVertexCount = meshBuffer.BackVertexCount;
            LastFrameUsedAdaptiveMesh = false;
        }

        var offset = new SKPoint(viewport.Origin.X, viewport.Origin.Y);
        DrawMesh(
            canvas,
            frontVertices,
            frontVertexCount,
            frontImage,
            PageBacksideMode.CustomContent,
            1,
            SKColors.White,
            _frontPaint!,
            ref _frontShader,
            ref _frontShaderImage,
            _frontPoints,
            _frontTexturePoints,
            _frontColors,
            offset,
            PageEdge.Auto,
            ref _previousFrontVertexCount);
        var backsideImage = frame.BacksideMode switch
        {
            PageBacksideMode.MirroredFront => frontImage,
            PageBacksideMode.CustomContent => _textures.Resolve(frame.BackImage) ?? frontImage,
            _ => null,
        };
        DrawMesh(
            canvas,
            backVertices,
            backVertexCount,
            backsideImage,
            frame.BacksideMode,
            frame.BacksideDimFactor,
            frame.BacksideColor,
            _backPaint!,
            ref _backShader,
            ref _backShaderImage,
            _backPoints,
            _backTexturePoints,
            _backColors,
            offset,
            snapshot.FreeEdge,
            ref _previousBackVertexCount);
    }

    public void EnsureResources()
    {
        _frontPaint ??= new SKPaint { IsAntialias = true };
        _backPaint ??= new SKPaint { IsAntialias = true };
        _imagePaint ??= new SKPaint { Color = SKColors.White, IsAntialias = true };
        _placeholderPaint ??= new SKPaint { Color = new SKColor(250, 250, 250), IsAntialias = true };
    }

    public void ReleaseResources()
    {
        ReleaseShaders();
        // Internal GPU copies only; caller images are never disposed.
        _textures.Clear();
        _frontPaint?.Dispose();
        _frontPaint = null;
        _backPaint?.Dispose();
        _backPaint = null;
        _imagePaint?.Dispose();
        _imagePaint = null;
        _placeholderPaint?.Dispose();
        _placeholderPaint = null;
    }

    private void ReleaseShaders()
    {
        _frontShader?.Dispose();
        _frontShader = null;
        _frontShaderImage = null;
        _backShader?.Dispose();
        _backShader = null;
        _backShaderImage = null;
    }

    // Copies need a direct context that can still create textures. Any other
    // recording context, and an abandoned one, draws the caller's images.
    private static GRContext? TextureContextOf(GRRecordingContext? context) =>
        context is GRContext direct && !direct.IsAbandoned ? direct : null;

    private void DrawImage(SKCanvas canvas, SKImage? image, SKRect destination)
    {
        if (image is null)
        {
            canvas.DrawRect(destination, _placeholderPaint!);
            return;
        }

        canvas.DrawImage(image, destination, UseMipmaps ? ImageSampling : ImageSamplingWithoutMipmaps, _imagePaint!);
    }

    internal static void DrawMesh(
        SKCanvas canvas,
        MeshVertex[] vertices,
        int count,
        SKImage? image,
        PageBacksideMode backsideMode,
        float dimFactor,
        SKColor solidColor,
        SKPaint paint,
        ref SKShader? shader,
        ref SKImage? shaderImage,
        SKPoint[] points,
        SKPoint[] texturePoints,
        SKColor[] colors,
        SKPoint offset,
        PageEdge freeEdge,
        ref int previousCount)
    {
        if (count < 3)
        {
            return;
        }

        EnsureShader(image, ref shader, ref shaderImage);
        paint.Shader = shader;
        var imageWidth = image?.Width ?? 1;
        var imageHeight = image?.Height ?? 1;
        for (var i = 0; i < count; i++)
        {
            var vertex = vertices[i];
            points[i] = new SKPoint(vertex.Position.X + offset.X, vertex.Position.Y + offset.Y);
            var texture = vertex.TextureCoordinate;
            if (backsideMode == PageBacksideMode.CustomContent)
            {
                texture = freeEdge switch
                {
                    PageEdge.Left or PageEdge.Right => new(1 - texture.X, texture.Y),
                    PageEdge.Top or PageEdge.Bottom => new(texture.X, 1 - texture.Y),
                    _ => texture,
                };
            }
            var sample = PageBacksideMapping.Map(
                backsideMode,
                texture,
                vertex.Shade,
                dimFactor);
            texturePoints[i] = new SKPoint(
                sample.TextureCoordinate.X * imageWidth,
                sample.TextureCoordinate.Y * imageHeight);
            var shade = Math.Clamp(sample.Shade, 0, 1);
            colors[i] = sample.UsesTexture && image is not null
                ? ShadeColor(SKColors.White, shade)
                : ShadeColor(solidColor, shade);
        }

        // The public Skia API consumes whole arrays. Only the previously used
        // tail needs clearing; untouched storage is already transparent.
        for (var i = count; i < previousCount; i++)
        {
            points[i] = default;
            texturePoints[i] = default;
            colors[i] = SKColors.Transparent;
        }

        previousCount = count;
        // The array draw overload leaves the native vertex copy to finalization.
        // Own that copy explicitly so large frames release it promptly.
        using var mesh = SKVertices.CreateCopy(SKVertexMode.Triangles, points, texturePoints, colors);
        canvas.DrawVertices(mesh, SKBlendMode.Modulate, paint);
        paint.Shader = null;
    }

    private static void EnsureShader(SKImage? image, ref SKShader? shader, ref SKImage? shaderImage)
    {
        if (ReferenceEquals(image, shaderImage))
        {
            return;
        }

        shader?.Dispose();
        shader = image?.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
        shaderImage = image;
    }

    private static SKRect ToSkRect(PageViewportRect viewport) => new(
        viewport.Origin.X,
        viewport.Origin.Y,
        viewport.Origin.X + viewport.Size.X,
        viewport.Origin.Y + viewport.Size.Y);

    private static SKColor ShadeColor(SKColor color, float shade) => new(
        (byte)Math.Clamp((int)MathF.Round(color.Red * shade), 0, 255),
        (byte)Math.Clamp((int)MathF.Round(color.Green * shade), 0, 255),
        (byte)Math.Clamp((int)MathF.Round(color.Blue * shade), 0, 255),
        color.Alpha);
}
