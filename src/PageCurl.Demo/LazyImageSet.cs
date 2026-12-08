using SkiaSharp;

namespace PageCurl.Demo;

// A fixed number of images created on first use by a factory (drawn in code
// or decoded from the app package), so a scene opens without preparing every
// page. The set owns the images and disposes them; views only borrow them.
// Used by the Magazine scene (plan item D6) and meant for the book reader (D7).
internal sealed class LazyImageSet : IDisposable
{
    private readonly Func<int, SKImage> _factory;
    private readonly SKImage?[] _images;
    private bool _disposed;

    public LazyImageSet(int count, Func<int, SKImage> factory)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _images = new SKImage?[count];
    }

    public int Count => _images.Length;

    // The number of images created so far.
    public int CreatedCount => _images.Count(image => image is not null);

    public SKImage this[int index]
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _images[index] ??= _factory(index)
                ?? throw new InvalidOperationException($"The image factory returned no image for index {index}.");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        for (var index = 0; index < _images.Length; index++)
        {
            _images[index]?.Dispose();
            _images[index] = null;
        }
    }
}
