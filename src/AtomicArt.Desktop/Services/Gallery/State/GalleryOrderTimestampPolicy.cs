using Microsoft.Extensions.Options;

namespace AtomicArt.Desktop.Services.Gallery.State;

public sealed class GalleryOrderTimestampPolicy
{
    private readonly TimeSpan _timestampInterval;

    public GalleryOrderTimestampPolicy(IOptions<GalleryOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _timestampInterval = TimeSpan.FromMilliseconds(
            options.Value.OrderTimestampIntervalMilliseconds);
    }

    public IReadOnlyList<DateTime> CreateForPrependedItems(
        DateTime requestedAtUtc,
        DateTime? currentNewestTimestampUtc,
        int itemCount)
    {
        if (itemCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(itemCount));
        }

        DateTime oldestNewTimestampUtc = Normalize(requestedAtUtc);

        if (currentNewestTimestampUtc.HasValue)
        {
            DateTime normalizedCurrentNewestTimestampUtc =
                Normalize(currentNewestTimestampUtc.Value);

            if (oldestNewTimestampUtc <= normalizedCurrentNewestTimestampUtc)
            {
                oldestNewTimestampUtc = AddInterval(
                    normalizedCurrentNewestTimestampUtc);
            }
        }

        DateTime[] timestamps = new DateTime[itemCount];

        for (int index = 0; index < itemCount; index++)
        {
            int newerPositionCount = itemCount - index - 1;
            timestamps[index] = AddIntervals(
                oldestNewTimestampUtc,
                newerPositionCount);
        }

        return timestamps;
    }

    public DateTime Normalize(DateTime timestamp)
    {
        DateTime utcTimestamp = ToUtc(timestamp);
        long normalizedTicks = utcTimestamp.Ticks
            - (utcTimestamp.Ticks % _timestampInterval.Ticks);

        return new DateTime(normalizedTicks, DateTimeKind.Utc);
    }

    public IReadOnlyList<DateTime> CreateForInsertedItems(DateTime precedingTimestampUtc, DateTime? followingTimestampUtc, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        long intervalTicks = followingTimestampUtc is { } following
            ? Math.Max(1L, (precedingTimestampUtc.Ticks - following.Ticks) / (count + 1L))
            : _timestampInterval.Ticks;
        DateTime[] timestamps = new DateTime[count];

        for (int index = 0; index < count; index++)
        {
            timestamps[index] = new DateTime(precedingTimestampUtc.Ticks - (intervalTicks * (index + 1L)), DateTimeKind.Utc);
        }

        return timestamps;
    }

    public DateTime EnsureNewer(DateTime candidateUtc, DateTime olderUtc)
    {
        DateTime normalizedCandidateUtc = ToUtc(candidateUtc);
        DateTime normalizedOlderUtc = ToUtc(olderUtc);

        return normalizedCandidateUtc > normalizedOlderUtc
            ? normalizedCandidateUtc
            : AddInterval(normalizedOlderUtc);
    }

    internal static DateTime ToUtc(DateTime timestamp)
    {
        return timestamp.Kind switch
        {
            DateTimeKind.Utc => timestamp,
            DateTimeKind.Local => timestamp.ToUniversalTime(),
            _ => DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)
        };
    }

    private DateTime AddInterval(DateTime timestampUtc)
    {
        return AddIntervals(timestampUtc, 1);
    }

    private DateTime AddIntervals(DateTime timestampUtc, int intervalCount)
    {
        long ticksToAdd = checked(_timestampInterval.Ticks * intervalCount);

        return timestampUtc.AddTicks(ticksToAdd);
    }
}
