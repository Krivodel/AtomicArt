using SkiaSharp;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;

namespace AtomicArt.Desktop.Services.Generation.Editing;

internal static class ReferenceLayerRenderer
{
    private const float ArrowHeadAngle = MathF.PI / 6;
    private const float ArrowHeadWidthMultiplier = 3.5f;
    private const int AlphaOffset = 3;
    private static readonly SKColor MaskColor = new(255, 66, 104);
    private static readonly SKPngEncoderOptions PngOptions = new(SKPngEncoderFilterFlags.AllFilters, 6);

    internal static (GenerationEditLayerDto? Layer, string? ErrorKey) Encode(
        int width,
        int height,
        GenerationEditLayerKind kind,
        IReadOnlyList<ReferenceEditStroke> strokes,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (strokes.Count == 0)
        {
            return (null, null);
        }

        if (kind == GenerationEditLayerKind.Markup && (long)width * height > GptImageLimits.MaximumMarkupPixels)
        {
            return (null, GenerationUiLocalizationKeys.Editor.MarkupSize);
        }

        using SKBitmap bitmap = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using SKCanvas canvas = new(bitmap);
        canvas.Clear(SKColors.Transparent);
        Draw(canvas, kind, strokes);

        if (kind == GenerationEditLayerKind.Mask)
        {
            canvas.DrawColor(SKColors.White, SKBlendMode.SrcOut);
        }

        ct.ThrowIfCancellationRequested();
        (bool hasClear, bool hasInk) = ReadCoverage(bitmap);

        if (kind == GenerationEditLayerKind.Markup && !hasClear)
        {
            return (null, GenerationUiLocalizationKeys.Editor.MarkupOpaque);
        }

        if (kind == GenerationEditLayerKind.Mask ? !hasClear : !hasInk)
        {
            return (null, GenerationUiLocalizationKeys.Editor.Empty);
        }

        byte[] content = SkiaAttachedImageCodec.EncodePng(bitmap, PngOptions, ct)
            ?? throw new InvalidDataException("Failed to encode the edit layer.");

        if (kind == GenerationEditLayerKind.Mask && content.Length >= GptImageLimits.MaximumMaskBytes)
        {
            return (null, GenerationUiLocalizationKeys.Editor.MaskSize);
        }

        if (kind == GenerationEditLayerKind.Markup && content.Length >= GptImageLimits.MaximumMarkupBytes)
        {
            return (null, GenerationUiLocalizationKeys.Editor.MarkupSize);
        }

        return (new GenerationEditLayerDto(kind, content), null);
    }

    internal static void Draw(
        SKCanvas canvas,
        GenerationEditLayerKind kind,
        IReadOnlyList<ReferenceEditStroke> strokes)
    {
        using SKPaint paint = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round
        };

        foreach (ReferenceEditStroke stroke in strokes)
        {
            paint.Color = kind == GenerationEditLayerKind.Mask ? MaskColor : stroke.Color;
            paint.StrokeWidth = stroke.Width;
            paint.BlendMode = stroke.Tool == ReferenceEditTool.Eraser ? SKBlendMode.Clear : SKBlendMode.SrcOver;
            DrawStroke(canvas, paint, stroke);
        }
    }

    private static (bool HasClear, bool HasInk) ReadCoverage(SKBitmap bitmap)
    {
        ReadOnlySpan<byte> pixels = bitmap.GetPixelSpan();
        bool clear = false;
        bool ink = false;

        for (int index = AlphaOffset; index < pixels.Length && !(clear && ink); index += bitmap.BytesPerPixel)
        {
            clear |= pixels[index] == 0;
            ink |= pixels[index] > 0;
        }

        return (clear, ink);
    }

    private static void DrawStroke(SKCanvas canvas, SKPaint paint, ReferenceEditStroke stroke)
    {
        SKPoint start = stroke.Points[0];
        SKPoint end = stroke.Points[^1];
        SKRect bounds = new SKRect(start.X, start.Y, end.X, end.Y).Standardized;

        switch (stroke.Tool)
        {
            case ReferenceEditTool.Rectangle:
                canvas.DrawRect(bounds, paint);
                break;
            case ReferenceEditTool.Ellipse:
                canvas.DrawOval(bounds, paint);
                break;
            case ReferenceEditTool.Arrow:
                DrawArrow(canvas, paint, start, end);
                break;
            default:
                DrawBrush(canvas, paint, stroke);
                break;
        }
    }

    private static void DrawBrush(SKCanvas canvas, SKPaint paint, ReferenceEditStroke stroke)
    {
        if (stroke.Points.Length == 1)
        {
            canvas.DrawPoint(stroke.Points[0], paint);
            return;
        }

        using SKPath path = new();
        path.MoveTo(stroke.Points[0]);

        for (int index = 1; index < stroke.Points.Length; index++)
        {
            path.LineTo(stroke.Points[index]);
        }

        canvas.DrawPath(path, paint);
    }

    private static void DrawArrow(SKCanvas canvas, SKPaint paint, SKPoint start, SKPoint end)
    {
        float angle = MathF.Atan2(end.Y - start.Y, end.X - start.X);
        float length = MathF.Min(paint.StrokeWidth * ArrowHeadWidthMultiplier, SKPoint.Distance(start, end) / 2);
        canvas.DrawLine(start, end, paint);

        for (int direction = -1; direction <= 1; direction += 2)
        {
            float side = angle + direction * ArrowHeadAngle;
            canvas.DrawLine(end.X, end.Y, end.X - MathF.Cos(side) * length, end.Y - MathF.Sin(side) * length, paint);
        }
    }
}
