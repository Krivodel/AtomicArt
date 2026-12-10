using ImageMagick;
using SkiaSharp;

using AtomicArt.Desktop.Services.Generation;

namespace AtomicArt.Desktop.Tests.Services.Generation;

internal static class TiffTestImages
{
    internal static async Task<byte[]> CreateAsync(params byte[][] images)
    {
        Stream[] sources = images.Select(bytes => (Stream)new MemoryStream(bytes, writable: false)).ToArray();

        try
        {
            using MemoryStream output = new();
            await GeneratedImageTiff.WriteAsync(sources, output, CancellationToken.None);
            return output.ToArray();
        }
        finally
        {
            foreach (Stream source in sources)
            {
                source.Dispose();
            }
        }
    }

    internal static SKBitmap DecodePage(byte[] content, int index)
    {
        using MagickImageCollection pages = new(content);
        byte[] png = pages[index].ToByteArray(MagickFormat.Png);
        using SKManagedStream input = new(new MemoryStream(png));
        using SKCodec codec = SKCodec.Create(input)
            ?? throw new InvalidDataException("Invalid test image.");
        SKBitmap bitmap = new(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            bitmap.Dispose();
            throw new InvalidDataException("Invalid test image pixels.");
        }

        return bitmap;
    }
}
