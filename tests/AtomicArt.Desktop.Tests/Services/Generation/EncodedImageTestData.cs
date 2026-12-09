using SkiaSharp;

namespace AtomicArt.Desktop.Tests.Services.Generation;

internal static class EncodedImageTestData
{
    public static byte[] Create(
        int width,
        int height,
        SKColor color,
        SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using SKBitmap bitmap = new(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        bitmap.Erase(color);
        using SKPixmap pixels = bitmap.PeekPixels();
        using SKData data = pixels.Encode(format, 100)
            ?? throw new InvalidOperationException("Test image could not be encoded.");
        return data.ToArray();
    }
}
