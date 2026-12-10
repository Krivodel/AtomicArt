namespace AtomicArt.Desktop.Services.Gallery.State;

public sealed class GalleryOrderTimestampNormalizer
{
    private readonly GalleryOrderTimestampPolicy _timestampPolicy;

    public GalleryOrderTimestampNormalizer(
        GalleryOrderTimestampPolicy timestampPolicy)
    {
        _timestampPolicy = timestampPolicy
            ?? throw new ArgumentNullException(nameof(timestampPolicy));
    }

    public IReadOnlyList<GalleryItemState> Normalize(
        IReadOnlyList<GalleryItemState> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        GalleryItemState[] normalizedItems = items.ToArray();
        DateTime? olderTimestampUtc = null;

        for (int index = normalizedItems.Length - 1; index >= 0; index--)
        {
            GalleryItemState item = normalizedItems[index];
            DateTime candidateTimestampUtc = item.GalleryOrderTimestampUtc
                ?? item.CreatedAtUtc;
            DateTime normalizedTimestampUtc = olderTimestampUtc.HasValue
                ? _timestampPolicy.EnsureNewer(
                    candidateTimestampUtc,
                    olderTimestampUtc.Value)
                : GalleryOrderTimestampPolicy.ToUtc(candidateTimestampUtc);

            if (item.GalleryOrderTimestampUtc != normalizedTimestampUtc)
            {
                normalizedItems[index] =
                    GalleryItemStateMapper.WithGalleryOrderTimestamp(
                        item,
                        normalizedTimestampUtc);
            }

            olderTimestampUtc = normalizedTimestampUtc;
        }

        return normalizedItems;
    }
}
