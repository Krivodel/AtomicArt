using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.Services.Generation;

internal static class GenerationImageReferenceWriter
{
    internal static async Task<IReadOnlyList<GenerationReference>> SaveAsync(
        IGenerationReferenceStore store, Guid leaseId, IEnumerable<string> paths, CancellationToken ct)
    {
        List<GenerationReference> references = [];

        foreach (string path in paths)
        {
            byte[] content = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            AttachedImageDto attachment = new(Path.GetFileName(path), GenerationImageContentTypes.Png, content);
            references.AddRange(await store.SaveAsync(leaseId, [attachment], ct).ConfigureAwait(false));
        }

        return references;
    }
}
