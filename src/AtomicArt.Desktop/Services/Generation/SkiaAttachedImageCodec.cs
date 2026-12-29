using Microsoft.Extensions.Options;

using SkiaSharp;

namespace AtomicArt.Desktop.Services.Generation;

public sealed class SkiaAttachedImageCodec : IAttachedImageCodec
{
    private readonly AttachedImageCompressionOptions _fastCompressionOptions;
    private readonly AttachedImageCompressionOptions _maximumCompressionOptions;

    public SkiaAttachedImageCodec(
        IOptions<GenerationClientOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _fastCompressionOptions = new AttachedImageCompressionOptions(
            options.Value.FastLosslessWebpCompressionEffort,
            new SKPngEncoderOptions(
                SKPngEncoderFilterFlags.AllFilters,
                options.Value.FastPngCompressionLevel));
        _maximumCompressionOptions = new AttachedImageCompressionOptions(
            options.Value.MaximumLosslessWebpCompressionEffort,
            new SKPngEncoderOptions(
                SKPngEncoderFilterFlags.AllFilters,
                options.Value.MaximumPngCompressionLevel));
    }

    public AttachedImageCodecInfo? ReadInfo(byte[]? content)
    {
        return SkiaAttachedImageDecoder.ReadInfo(content);
    }

    public SKBitmap? Decode(byte[]? content, CancellationToken ct)
    {
        return SkiaAttachedImageDecoder.Decode(content, ct);
    }

    public byte[]? EncodeLosslessly(
        SKBitmap bitmap,
        AttachedImageEncodingFormat format,
        AttachedImageCompressionEffort effort,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        return format switch
        {
            AttachedImageEncodingFormat.Webp => EncodeWebp(
                bitmap,
                SKWebpEncoderCompression.Lossless,
                ResolveCompressionOptions(effort).WebpEffort,
                ct),
            AttachedImageEncodingFormat.Png => EncodePng(
                bitmap,
                ResolveCompressionOptions(effort).PngEncoderOptions,
                ct),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
        };
    }

    public byte[]? EncodeWithLoss(
        SKBitmap bitmap,
        AttachedImageEncodingFormat format,
        int quality,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentOutOfRangeException.ThrowIfLessThan(quality, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quality, 100);

        return format switch
        {
            AttachedImageEncodingFormat.Webp => EncodeWebp(
                bitmap,
                SKWebpEncoderCompression.Lossy,
                quality,
                ct),
            AttachedImageEncodingFormat.Jpeg => EncodeJpeg(bitmap, quality, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
        };
    }

    public SKBitmap Resize(SKBitmap sourceBitmap, SKSizeI targetSize)
    {
        return SkiaAttachedImageDecoder.Resize(sourceBitmap, targetSize);
    }

    internal static byte[]? EncodePng(
        SKBitmap bitmap,
        SKPngEncoderOptions options,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        return EncodePixels(bitmap, pixmap => pixmap.Encode(options), ct);
    }

    private static byte[]? EncodeWebp(
        SKBitmap bitmap,
        SKWebpEncoderCompression compression,
        float quality,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        SKWebpEncoderOptions options = new(compression, quality);

        return EncodePixels(bitmap, pixmap => pixmap.Encode(options), ct);
    }

    private static byte[]? EncodeJpeg(SKBitmap bitmap, int quality, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        return EncodePixels(
            bitmap,
            pixmap => pixmap.Encode(new SKJpegEncoderOptions(quality)),
            ct);
    }

    private static byte[]? EncodePixels(
        SKBitmap bitmap,
        Func<SKPixmap, SKData?> encoder,
        CancellationToken ct)
    {
        using SKPixmap pixmap = bitmap.PeekPixels();
        using SKData? data = encoder(pixmap);
        ct.ThrowIfCancellationRequested();

        return data?.ToArray();
    }

    private AttachedImageCompressionOptions ResolveCompressionOptions(
        AttachedImageCompressionEffort effort)
    {
        return effort switch
        {
            AttachedImageCompressionEffort.Fast => _fastCompressionOptions,
            AttachedImageCompressionEffort.Maximum => _maximumCompressionOptions,
            _ => throw new ArgumentOutOfRangeException(nameof(effort), effort, null)
        };
    }

    private sealed record AttachedImageCompressionOptions(
        float WebpEffort,
        SKPngEncoderOptions PngEncoderOptions);
}
