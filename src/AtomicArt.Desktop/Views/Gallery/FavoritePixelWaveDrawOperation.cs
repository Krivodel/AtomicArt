using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;

using SkiaSharp;

namespace AtomicArt.Desktop.Views.Gallery;

internal sealed class FavoritePixelWaveDrawOperation(Rect bounds, double progress) : ICustomDrawOperation
{
    public Rect Bounds => bounds;

    private const int Columns = 18;
    private static readonly SKColor Blue = new(88, 116, 236);
    private static readonly SKColor Purple = new(149, 97, 255);
    private static readonly SKColor Gold = new(255, 187, 57);

    public bool HitTest(Point point)
    {
        return false;
    }

    public bool Equals(ICustomDrawOperation? other)
    {
        return ReferenceEquals(this, other);
    }

    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature)
        {
            return;
        }

        using ISkiaSharpApiLease lease = feature.Lease();
        using SKPaint paint = new() { IsAntialias = true };
        double opacity = byte.MaxValue * lease.CurrentOpacity;
        DrawPixels(lease.SkCanvas, paint, opacity * 0.46d);
        DrawSparks(lease.SkCanvas, paint, opacity * 0.9d);
    }

    public void Dispose()
    {
    }

    private void DrawPixels(SKCanvas canvas, SKPaint paint, double opacity)
    {
        double step = Bounds.Width / Columns;
        int rows = (int)Math.Ceiling(Bounds.Height / step);
        for (int row = 0; row < rows; row++)
        {
            double phase = progress - 0.045d - (row * 0.61d / rows);
            if (phase <= 0d || phase >= 0.4d)
            {
                continue;
            }

            for (int column = 0; column < Columns; column++)
            {
                double seed = ((column * 31 + row * 17 + column * row * 3) % 23) / 23d;
                double age = (phase - seed * 0.17d) / 0.23d;
                if (age <= 0d || age >= 1d)
                {
                    continue;
                }

                double intensity = Math.Sin(Math.PI * age);
                double side = (step - 1.6d) * intensity;
                double left = (column + 0.5d) * step - side / 2d;
                double top = Bounds.Height - (row + 0.5d) * step - side / 2d;
                SKColor color = seed > 0.82d ? Gold : seed > 0.48d ? Purple : Blue;
                paint.Color = color.WithAlpha((byte)(opacity * intensity));
                canvas.DrawRoundRect((float)left, (float)top, (float)side, (float)side, 2f, 2f, paint);
            }
        }
    }

    private void DrawSparks(SKCanvas canvas, SKPaint paint, double opacity)
    {
        for (int i = 0; i < 16; i++)
        {
            double age = (progress - 0.065d - (i * 13 % 17) * 0.0175d) / 0.56d;
            if (age <= 0d || age >= 1d)
            {
                continue;
            }

            double intensity = Math.Sin(Math.PI * age);
            double size = (1d + i % 4) * intensity;
            double left = (Bounds.Width - 8d) * (i * 7 % 17) / 17d + 4d;
            double top = Bounds.Height - 4d - (12d + i % 5 * 3d) * intensity;
            SKColor color = i % 3 == 0 ? Purple : Gold;
            paint.Color = color.WithAlpha((byte)(opacity * intensity));
            canvas.DrawRect((float)left, (float)top, (float)size, (float)size, paint);
        }
    }
}
