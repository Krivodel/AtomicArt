using SkiaSharp;

namespace AtomicArt.Desktop.Services.Generation.Editing;

public sealed class ReferenceEditSource : IDisposable
{
    public int Width { get; }
    public int Height { get; }

    private readonly SKImage _image;
    private readonly SKEncodedOrigin _origin;

    private ReferenceEditSource(SKImage image, AttachedImageCodecInfo info)
    {
        _image = image;
        _origin = info.Origin;
        Width = info.OrientedSize.Width;
        Height = info.OrientedSize.Height;
    }

    internal static ReferenceEditSource Decode(byte[] content, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using MemoryStream stream = new(content, writable: false);
        using SKManagedStream input = new(stream);
        using SKCodec codec = SKCodec.Create(input) ?? throw new InvalidDataException("Invalid reference image.");
        AttachedImageCodecInfo info = AttachedImageCodecInfo.FromCodec(codec);
        using SKBitmap bitmap = SKBitmap.Decode(codec) ?? throw new InvalidDataException("Cannot decode reference image.");
        ct.ThrowIfCancellationRequested();
        bitmap.SetImmutable();

        return new ReferenceEditSource(SKImage.FromBitmap(bitmap), info);
    }

    internal void Draw(SKCanvas canvas)
    {
        canvas.Save();

        switch (_origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Translate(Width, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.Translate(Width, Height);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Translate(0, Height);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.RotateDegrees(90);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(Width, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(Width, Height);
                canvas.RotateDegrees(90);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, Height);
                canvas.RotateDegrees(-90);
                break;
        }

        canvas.DrawImage(_image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        canvas.Restore();
    }

    public void Dispose()
    {
        _image.Dispose();
    }
}
