namespace AtomicArt.Desktop.Services.Generation;

internal sealed record EncodedGenerationImage(byte[] Content, string ContentType, string Extension, int Width, int Height);
