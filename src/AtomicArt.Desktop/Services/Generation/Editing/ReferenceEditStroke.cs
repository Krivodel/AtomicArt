using System.Collections.Immutable;

using SkiaSharp;

namespace AtomicArt.Desktop.Services.Generation.Editing;

public sealed record ReferenceEditStroke(
    ReferenceEditTool Tool,
    float Width,
    SKColor Color,
    ImmutableArray<SKPoint> Points);
