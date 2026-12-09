namespace AtomicArt.Desktop.Services.Generation;

public sealed class ProviderResponseImageDecodeResult
{
    public bool HasImage { get; private set; }
    public string? ContentType { get; private set; }

    internal void SetContentType(string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ContentType = contentType;
    }

    internal void SetHasImage()
    {
        HasImage = true;
    }
}
