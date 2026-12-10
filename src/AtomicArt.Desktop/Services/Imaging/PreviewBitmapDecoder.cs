using Avalonia;
using Avalonia.Media.Imaging;

using SkiaSharp;

using AtomicArt.Desktop.Services.Generation;

namespace AtomicArt.Desktop.Services.Imaging;

internal static class PreviewBitmapDecoder
{
    internal static Bitmap Decode(
        Stream stream,
        int maximumShortSidePixels,
        CancellationToken ct,
        int? maximumLongSidePixels = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (!stream.CanSeek)
        {
            throw new ArgumentException(
                "Preview image stream must support seeking.",
                nameof(stream));
        }

        ct.ThrowIfCancellationRequested();
        if (GeneratedImageTiff.IsTiff(stream))
        {
            using SKData png = GeneratedImageTiff.CreateAtlasPng(stream,
                maximumShortSidePixels, ct, maximumLongSidePixels);
            using Stream encoded = png.AsStream();
            return new Bitmap(encoded);
        }

        PixelSize pixelSize = ReadPixelSize(stream, ct);
        PixelSize decodeSize = ImagePreviewSizeCalculator.Calculate(
            pixelSize.Width,
            pixelSize.Height,
            maximumShortSidePixels,
            maximumLongSidePixels);
        stream.Position = 0;
        Bitmap bitmap = decodeSize != pixelSize
            ? DecodeReducedBitmap(stream, pixelSize, decodeSize, maximumLongSidePixels.HasValue)
            : new Bitmap(stream);

        if (ct.IsCancellationRequested)
        {
            bitmap.Dispose();
            ct.ThrowIfCancellationRequested();
        }

        return bitmap;
    }

    internal static PixelSize ReadPixelSize(Stream stream, CancellationToken ct)
    {
        if (GeneratedImageTiff.IsTiff(stream))
        {
            SKSizeI size = GeneratedImageTiff.ReadAtlasSize(stream, ct);
            return new PixelSize(size.Width, size.Height);
        }

        ct.ThrowIfCancellationRequested();
        using SKManagedStream managedStream = new(stream);
        using SKCodec codec = SKCodec.Create(managedStream)
            ?? throw new InvalidDataException(
                "Preview image dimensions could not be read.");
        SKImageInfo imageInfo = codec.Info;
        bool swapDimensions = codec.EncodedOrigin is SKEncodedOrigin.LeftTop
            or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom
            or SKEncodedOrigin.LeftBottom;
        ct.ThrowIfCancellationRequested();

        return swapDimensions
            ? new PixelSize(imageInfo.Height, imageInfo.Width)
            : new PixelSize(imageInfo.Width, imageInfo.Height);
    }

    private static Bitmap DecodeReducedBitmap(
        Stream stream,
        PixelSize pixelSize,
        PixelSize decodeSize,
        bool useLongSide)
    {
        bool useWidth = useLongSide
            ? pixelSize.Width >= pixelSize.Height
            : pixelSize.Width < pixelSize.Height;

        if (useWidth)
        {
            return Bitmap.DecodeToWidth(
                stream,
                decodeSize.Width,
                BitmapInterpolationMode.MediumQuality);
        }

        return Bitmap.DecodeToHeight(
            stream,
            decodeSize.Height,
            BitmapInterpolationMode.MediumQuality);
    }
}
