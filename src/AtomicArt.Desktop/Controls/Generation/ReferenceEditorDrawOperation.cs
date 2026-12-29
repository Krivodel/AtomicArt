using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;

using SkiaSharp;

namespace AtomicArt.Desktop.Controls.Generation;

internal sealed class ReferenceEditorDrawOperation(Rect bounds, SKPicture picture) : ICustomDrawOperation
{
    public Rect Bounds => bounds;

    public bool HitTest(Point point)
    {
        return Bounds.Contains(point);
    }

    public bool Equals(ICustomDrawOperation? other)
    {
        return ReferenceEquals(this, other);
    }

    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is { } feature)
        {
            using ISkiaSharpApiLease lease = feature.Lease();
            lease.SkCanvas.DrawPicture(picture);
        }
    }

    public void Dispose()
    {
        picture.Dispose();
    }
}
