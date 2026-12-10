using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.Services.Generation;

internal static class GenerationImageReferenceWriter
{
    internal static async Task<IReadOnlyList<GenerationReference>> SaveAsync(
        IGenerationReferenceStore store, Guid leaseId, IReadOnlyList<StoredGenerationImage> images, CancellationToken ct)
    {
        List<GenerationReference> references = [];

        foreach (StoredGenerationImage image in images)
        {
            byte[] content = await File.ReadAllBytesAsync(image.Path, ct).ConfigureAwait(false);
            AttachedImageDto attachment = new(Path.GetFileName(image.Path), GenerationImageContentTypes.Png, content);
            references.AddRange(await store.SaveAsync(leaseId, new AttachedImageDto[] { attachment }, ct).ConfigureAwait(false));
        }

        return references;
    }
}
