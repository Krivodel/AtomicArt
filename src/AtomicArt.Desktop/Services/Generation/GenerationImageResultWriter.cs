using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.Services.Generation;

internal static class GenerationImageResultWriter
{
    internal static Task<IReadOnlyList<StoredGenerationImage>> SaveAsync(
        IGenerationStreamingResultStore store,
        IReadOnlyList<Stream> sources,
        Guid batchId,
        Guid firstItemId,
        CancellationToken ct,
        bool reuseExisting = false)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(sources);

        return Task.Run(() => SaveCoreAsync(store, sources, batchId, firstItemId, ct, reuseExisting), ct);
    }

    private static async Task<IReadOnlyList<StoredGenerationImage>> SaveCoreAsync(
        IGenerationStreamingResultStore store,
        IReadOnlyList<Stream> sources,
        Guid batchId,
        Guid firstItemId,
        CancellationToken ct,
        bool reuseExisting)
    {
        List<GenerationTemporaryResult> pending = [];
        List<StoredGenerationImage> saved = [];
        await using ProviderResponseImageBuffer expandedTiffs = new();
        bool completed = false;

        try
        {
            List<Stream> expandedSources = [];

            foreach (Stream source in sources)
            {
                if (GeneratedImageTiff.IsTiff(source))
                {
                    int firstImage = expandedTiffs.Count;
                    await GeneratedImageTiff.ExtractOriginalPagesAsync(source, expandedTiffs, ct).ConfigureAwait(false);
                    expandedSources.AddRange(expandedTiffs.Images.Skip(firstImage));
                }
                else
                {
                    expandedSources.Add(source);
                }
            }

            for (int index = 0; index < expandedSources.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                GenerationTemporaryResult temporary = store.CreateTemporaryResult();
                pending.Add(temporary);
                (int width, int height) = await GenerationPngImageEncoder
                    .CopyAsync(expandedSources[index], temporary.Stream, ct).ConfigureAwait(false);
                Guid itemId = GenerationImageIdentity.Create(firstItemId, index);
                if (reuseExisting)
                {
                    await temporary.CommitOrReuseAsync(batchId, itemId, GenerationImageContentTypes.Png, ct).ConfigureAwait(false);
                }
                else
                {
                    await temporary.CommitAsync(batchId, itemId, GenerationImageContentTypes.Png, ct).ConfigureAwait(false);
                }

                string path = temporary.FinalPath
                    ?? throw new InvalidOperationException("The saved generation image path is missing.");
                saved.Add(new StoredGenerationImage(itemId, path, width, height, temporary.CreatedNewFile));
            }

            completed = true;

            return saved;
        }
        finally
        {
            foreach (GenerationTemporaryResult temporary in pending)
            {
                await temporary.DisposeAsync().ConfigureAwait(false);

                if (!completed && temporary.CreatedNewFile && temporary.FinalPath is { } path)
                {
                    File.Delete(path);
                }
            }
        }
    }
}
