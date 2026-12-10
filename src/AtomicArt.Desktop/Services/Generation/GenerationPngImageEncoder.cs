using ImageMagick;
using SkiaSharp;

namespace AtomicArt.Desktop.Services.Generation;

internal static class GenerationPngImageEncoder
{
    private const int CompressionLevel = 3;

    internal static async Task<(int Width, int Height)> CopyAsync(
        Stream source,
        Stream destination,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ct.ThrowIfCancellationRequested();
        source.Position = 0;

        try
        {
            SKImageInfo info;
            SKEncodedImageFormat format;

            using (SKManagedStream input = new(source, disposeManagedStream: false))
            using (SKCodec codec = SKCodec.Create(input)
                ?? throw new InvalidDataException("The generated image header is invalid."))
            {
                info = codec.Info;
                format = codec.EncodedFormat;
            }

            if (format is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp))
            {
                throw new InvalidDataException("The generated image format is unsupported.");
            }

            source.Position = 0;

            if (format == SKEncodedImageFormat.Png)
            {
                await source.CopyToAsync(destination, ct).ConfigureAwait(false);
            }
            else
            {
                using MagickImage image = new(source, new MagickReadSettings { FrameIndex = 0, FrameCount = 1 });
                Configure(image);
                await image.WriteAsync(destination, MagickFormat.Png, ct).ConfigureAwait(false);
            }

            return (info.Width, info.Height);
        }
        catch (MagickException exception)
        {
            throw new InvalidDataException("The generated image could not be decoded.", exception);
        }
    }

    internal static void Configure(MagickImage image)
    {
        image.Settings.SetDefine(MagickFormat.Png, "compression-level", CompressionLevel);
        image.Settings.SetDefine(MagickFormat.Png, "exclude-chunks", "date,time");
    }
}
