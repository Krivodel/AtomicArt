namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal static class LocalCodexImageLimits
{
    internal const int MaximumImageBytes = 32 * 1024 * 1024;
    internal const int MaximumBase64Length = (MaximumImageBytes + 2) / 3 * 4;
    internal const int MaximumResponseBase64Length = MaximumBase64Length + (ProviderResponseImageBuffer.MaximumImageCount - 1) * 4;
}
