using SkiaSharp;

namespace AtomicArt.Desktop.Services.Generation;

public sealed record AttachedImageCodecInfo(
    int Width,
    int Height,
    SKAlphaType AlphaType,
    SKEncodedOrigin Origin = SKEncodedOrigin.TopLeft)
{
    public SKSizeI OrientedSize => Origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
        or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom
        ? new SKSizeI(Height, Width)
        : new SKSizeI(Width, Height);

    internal static AttachedImageCodecInfo FromCodec(SKCodec codec)
    {
        SKImageInfo info = codec.Info;

        return new AttachedImageCodecInfo(info.Width, info.Height, info.AlphaType, codec.EncodedOrigin);
    }
}
