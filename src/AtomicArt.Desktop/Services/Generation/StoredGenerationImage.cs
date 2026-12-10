namespace AtomicArt.Desktop.Services.Generation;

internal sealed record StoredGenerationImage(Guid Id, string Path, int Width, int Height, bool CreatedNewFile);
