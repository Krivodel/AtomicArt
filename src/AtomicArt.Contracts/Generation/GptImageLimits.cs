namespace AtomicArt.Contracts.Generation;

public static class GptImageLimits
{
    public const int EdgeStep = 16;
    public const int MaximumEdge = 3840;
    public const int MaximumAspectRatio = 3;
    public const int MaximumPixels = 8_294_400;
    public const int MaximumMarkupPixels = 16_777_216;
    public const int MaximumMarkupBytes = 50_000_000;
    public const int MaximumMaskBytes = 4_000_000;
}
