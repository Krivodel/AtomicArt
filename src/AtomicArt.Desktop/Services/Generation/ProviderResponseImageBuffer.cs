namespace AtomicArt.Desktop.Services.Generation;

internal sealed class ProviderResponseImageBuffer : IAsyncDisposable
{
    public int Count => _images.Count;

    internal const int MaximumImageCount = 64;

    private readonly List<Stream> _images = [];
    private FileStream? _currentImage;

    public async Task AppendAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        _currentImage ??= CreateImageStream();
        await _currentImage.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    public void CompleteImage()
    {
        _currentImage ??= CreateImageStream();
        _images.Add(_currentImage);
        _currentImage = null;
    }

    public async Task CopyToAsync(Stream destination, long maximumBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (_images.Count == 1)
        {
            _images[0].Position = 0;
            await _images[0].CopyToAsync(destination, ct).ConfigureAwait(false);
            return;
        }

        if (_images.Count > 1)
        {
            await Task.Run(
                () => GeneratedImageAtlas.WriteAsync(_images, destination, maximumBytes, ct),
                ct)
                .ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_currentImage is not null)
        {
            await _currentImage.DisposeAsync().ConfigureAwait(false);
        }

        foreach (Stream image in _images)
        {
            await image.DisposeAsync().ConfigureAwait(false);
        }
    }

    private FileStream CreateImageStream()
    {
        if (_images.Count >= MaximumImageCount)
        {
            throw new InvalidDataException("Provider response exceeds the image count limit.");
        }

        return new FileStream(
            Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
            });
    }
}
