using SkiaSharp;

namespace PageCurl.Maui;

/// <summary>
/// GPU copies of the caller's page images, uploaded with mipmaps on idle frames
/// so the first frame of a turn does not upload them (plan item R1).
/// </summary>
/// <remarks>
/// Copies are keyed by the source reference and by the GPU context they were
/// made for. A source is never disposed or read after it leaves a slot: a
/// replaced source only releases the copy made from it. Copies are owned here
/// and disposed when their source leaves every slot, when the context changes
/// or is abandoned, and on <see cref="Clear"/>. Every method runs on the render
/// thread except <see cref="Clear"/>, which the renderer also calls on teardown.
/// </remarks>
internal sealed class PageTextureCache
{
    /// <summary>Creates a GPU copy of <paramref name="source"/> for <paramref name="context"/>, or returns null.</summary>
    internal delegate SKImage? Uploader(SKImage source, object context);

    internal const int FrontSlot = 0;
    internal const int BackSlot = 1;
    internal const int UnderPageSlot = 2;
    internal const int PreviousPageSlot = 3;
    private const int SlotCount = 4;

    private static readonly Uploader GpuUploader = static (source, context) =>
        source.ToTextureImage((GRContext)context, mipmapped: true);

    private readonly Uploader _upload;
    private readonly SKImage?[] _sources = new SKImage?[SlotCount];
    private readonly SKImage?[] _copies = new SKImage?[SlotCount];
    private readonly bool[] _attempted = new bool[SlotCount];
    private readonly SKImage?[] _nextSources = new SKImage?[SlotCount];
    private readonly SKImage?[] _nextCopies = new SKImage?[SlotCount];
    private readonly bool[] _nextAttempted = new bool[SlotCount];
    private object? _context;

    public PageTextureCache()
        : this(GpuUploader)
    {
    }

    /// <summary>Test seam: <paramref name="upload"/> replaces <see cref="SKImage.ToTextureImage(GRContext, bool)"/>.</summary>
    internal PageTextureCache(Uploader upload)
    {
        ArgumentNullException.ThrowIfNull(upload);
        _upload = upload;
    }

    /// <summary>Number of distinct copies currently owned.</summary>
    internal int CopyCount
    {
        get
        {
            var count = 0;
            for (var i = 0; i < SlotCount; i++)
            {
                if (_copies[i] is { } copy && FirstSlotOf(_copies, copy) == i) count++;
            }

            return count;
        }
    }

    /// <summary>Total number of copies disposed by this cache.</summary>
    internal int DisposedCopyCount { get; private set; }

    /// <summary>Total number of uploads attempted by this cache.</summary>
    internal int UploadCount { get; private set; }

    /// <summary>The copy drawn for a slot, or null when the slot draws its source.</summary>
    internal SKImage? CopyAt(int slot) => _copies[slot];

    /// <summary>
    /// Synchronizes the slots with this frame's sources. A null
    /// <paramref name="context"/> means no GPU copies (raster surfaces, or the
    /// feature switched off). Uploads happen only when <paramref name="idle"/>.
    /// Returns true when it disposed a copy, so callers can drop shaders that
    /// still reference one.
    /// </summary>
    public bool Update(object? context, bool idle, SKImage? front, SKImage? back, SKImage? underPage, SKImage? previousPage)
    {
        var disposed = false;
        if (!ReferenceEquals(context, _context))
        {
            // Copies belong to the context that made them; a new or lost
            // context invalidates all of them.
            disposed = Clear();
            _context = context;
        }

        if (!ReferenceEquals(_sources[FrontSlot], front)
            || !ReferenceEquals(_sources[BackSlot], back)
            || !ReferenceEquals(_sources[UnderPageSlot], underPage)
            || !ReferenceEquals(_sources[PreviousPageSlot], previousPage))
        {
            disposed |= Rebind(front, back, underPage, previousPage);
        }

        if (idle && _context is not null)
        {
            UploadMissing();
        }

        return disposed;
    }

    /// <summary>Returns the copy made from <paramref name="source"/>, or <paramref name="source"/> itself.</summary>
    public SKImage? Resolve(SKImage? source)
    {
        if (source is null) return null;
        for (var i = 0; i < SlotCount; i++)
        {
            if (ReferenceEquals(_sources[i], source) && _copies[i] is { } copy) return copy;
        }

        return source;
    }

    /// <summary>Disposes every copy and forgets every source. Returns true when it disposed a copy.</summary>
    public bool Clear()
    {
        var disposed = false;
        for (var i = 0; i < SlotCount; i++)
        {
            var copy = _copies[i];
            if (copy is not null && FirstSlotOf(_copies, copy) == i)
            {
                copy.Dispose();
                DisposedCopyCount++;
                disposed = true;
            }
        }

        for (var i = 0; i < SlotCount; i++)
        {
            _copies[i] = null;
            _sources[i] = null;
            _attempted[i] = false;
        }

        _context = null;
        return disposed;
    }

    private bool Rebind(SKImage? front, SKImage? back, SKImage? underPage, SKImage? previousPage)
    {
        _nextSources[FrontSlot] = front;
        _nextSources[BackSlot] = back;
        _nextSources[UnderPageSlot] = underPage;
        _nextSources[PreviousPageSlot] = previousPage;
        for (var i = 0; i < SlotCount; i++)
        {
            _nextCopies[i] = null;
            _nextAttempted[i] = false;
            var source = _nextSources[i];
            if (source is null) continue;
            for (var j = 0; j < SlotCount; j++)
            {
                if (ReferenceEquals(_sources[j], source))
                {
                    _nextCopies[i] = _copies[j];
                    _nextAttempted[i] = _attempted[j];
                    break;
                }
            }
        }

        var disposed = false;
        for (var i = 0; i < SlotCount; i++)
        {
            var copy = _copies[i];
            if (copy is null || FirstSlotOf(_copies, copy) != i || FirstSlotOf(_nextCopies, copy) >= 0) continue;
            copy.Dispose();
            DisposedCopyCount++;
            disposed = true;
        }

        for (var i = 0; i < SlotCount; i++)
        {
            _sources[i] = _nextSources[i];
            _copies[i] = _nextCopies[i];
            _attempted[i] = _nextAttempted[i];
            _nextSources[i] = null;
            _nextCopies[i] = null;
        }

        return disposed;
    }

    private void UploadMissing()
    {
        for (var i = 0; i < SlotCount; i++)
        {
            var source = _sources[i];
            if (source is null || _attempted[i]) continue;
            SKImage? copy = null;
            // A caller's GPU image is drawn as is. ToTextureImage can return
            // the source itself (same native object, same managed wrapper);
            // that is never treated as an owned copy.
            if (!source.IsTextureBacked)
            {
                UploadCount++;
                copy = _upload(source, _context!);
                if (copy is not null && (ReferenceEquals(copy, source) || copy.Handle == source.Handle))
                {
                    copy = null;
                }
            }

            for (var j = i; j < SlotCount; j++)
            {
                if (!ReferenceEquals(_sources[j], source)) continue;
                _copies[j] = copy;
                _attempted[j] = true;
            }
        }
    }

    private static int FirstSlotOf(SKImage?[] copies, SKImage copy)
    {
        for (var i = 0; i < SlotCount; i++)
        {
            if (ReferenceEquals(copies[i], copy)) return i;
        }

        return -1;
    }
}
