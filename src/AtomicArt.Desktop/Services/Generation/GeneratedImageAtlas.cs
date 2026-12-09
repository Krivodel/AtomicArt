using SkiaSharp;

namespace AtomicArt.Desktop.Services.Generation;

internal static class GeneratedImageAtlas
{
    private const int BytesPerPixel = 4;

    public static async Task WriteAsync(
        IReadOnlyList<Stream> images,
        Stream destination,
        long maximumBytes,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);

        int cellWidth = 0;
        int cellHeight = 0;

        foreach (Stream image in images)
        {
            ct.ThrowIfCancellationRequested();
            image.Position = 0;
            using SKManagedStream input = new(image, disposeManagedStream: false);
            using SKCodec codec = SKCodec.Create(input)
                ?? throw new InvalidDataException("Provider atlas contains an unsupported image.");
            cellWidth = Math.Max(cellWidth, codec.Info.Width);
            cellHeight = Math.Max(cellHeight, codec.Info.Height);
        }

        (int columns, SKImageInfo info) = CalculateLayout(images.Count, cellWidth, cellHeight, maximumBytes);
        using SKBitmap atlas = new();

        if (!atlas.TryAllocPixels(info))
        {
            throw new InvalidDataException("Provider atlas bitmap could not be allocated.");
        }

        atlas.Erase(SKColors.Transparent);

        for (int index = 0; index < images.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            Stream image = images[index];
            image.Position = 0;
            using SKManagedStream input = new(image, disposeManagedStream: false);
            using SKCodec codec = SKCodec.Create(input)
                ?? throw new InvalidDataException("Provider atlas contains an unsupported image.");
            SKImageInfo sourceInfo = new(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            int x = index % columns * cellWidth;
            int y = index / columns * cellHeight;
            nint offset = checked((nint)((long)y * atlas.RowBytes + (long)x * BytesPerPixel));

            if (codec.GetPixels(sourceInfo, atlas.GetPixels() + offset, atlas.RowBytes, SKCodecOptions.Default)
                != SKCodecResult.Success)
            {
                throw new InvalidDataException("Provider atlas contains damaged image data.");
            }
        }

        ct.ThrowIfCancellationRequested();
        using SKPixmap output = atlas.PeekPixels();
        using SKData encoded = output.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidDataException("Provider atlas could not be encoded as PNG.");

        if (encoded.Size > maximumBytes)
        {
            throw new InvalidDataException("Provider atlas exceeds the configured size limit.");
        }

        using Stream encodedStream = encoded.AsStream();
        await encodedStream.CopyToAsync(destination, ct).ConfigureAwait(false);
    }

    private static (int Columns, SKImageInfo Info) CalculateLayout(
        int count, int cellWidth, int cellHeight, long maximumBytes)
    {
        int columns = 0;
        long bestEdge = long.MaxValue;
        long bestPixels = long.MaxValue;
        SKImageInfo info = default;

        for (int candidate = 1; candidate <= count; candidate++)
        {
            long width = (long)cellWidth * candidate;
            long height = (long)cellHeight * ((count + candidate - 1) / candidate);

            if (width <= 0 || height <= 0 || width > int.MaxValue || height > int.MaxValue
                || width > maximumBytes / BytesPerPixel / height)
            {
                continue;
            }

            long edge = Math.Max(width, height);
            long pixels = width * height;

            if (edge < bestEdge || (edge == bestEdge && pixels <= bestPixels))
            {
                columns = candidate;
                bestEdge = edge;
                bestPixels = pixels;
                info = new SKImageInfo((int)width, (int)height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            }
        }

        if (columns == 0)
        {
            throw new InvalidDataException("Provider atlas dimensions exceed the configured size limit.");
        }

        return (columns, info);
    }
}
