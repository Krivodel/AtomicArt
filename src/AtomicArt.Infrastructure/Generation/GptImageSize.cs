using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;

namespace AtomicArt.Infrastructure.Generation;

internal static class GptImageSize
{
    private const int MinimumEdge = 256;
    private const int OneKImagePixelBudget = 1024 * 1024;
    private const int TwoKImagePixelBudget = 2560 * 1440;

    public static string Resolve(StreamingGenerationProviderContext context)
    {
        StreamingImageGenerationRequest request = context.Request;
        int pixelBudget = request.Resolution switch
        {
            "1K" => OneKImagePixelBudget,
            "2K" => TwoKImagePixelBudget,
            "4K" => GptImageLimits.MaximumPixels,
            _ => throw new InvalidOperationException("Unsupported GPT Image resolution.")
        };
        double ratio = ResolveAspectRatio(request);
        if (context.Provider == GenerationProviderIds.OpenAI)
        {
            ratio = Math.Clamp(ratio, 1d / GptImageLimits.MaximumAspectRatio, GptImageLimits.MaximumAspectRatio);
        }

        double width = Math.Sqrt(pixelBudget * ratio);
        double height = Math.Sqrt(pixelBudget / ratio);
        double scale = Math.Min(1d, GptImageLimits.MaximumEdge / Math.Max(width, height));
        int horizontal = RoundEdge(width * scale);
        int vertical = RoundEdge(height * scale);

        if (context.Provider == GenerationProviderIds.OpenAI)
        {
            int shorterEdge = Math.Min(horizontal, vertical);
            int limit = Math.Min(GptImageLimits.MaximumPixels / shorterEdge, shorterEdge * GptImageLimits.MaximumAspectRatio);
            limit -= limit % GptImageLimits.EdgeStep;
            horizontal = Math.Min(horizontal, limit);
            vertical = Math.Min(vertical, limit);
        }

        return $"{horizontal}x{vertical}";
    }

    private static double ResolveAspectRatio(StreamingImageGenerationRequest request)
    {
        string aspectRatio = request.AspectRatio;

        if (GenerationAspectRatios.IsAuto(aspectRatio))
        {
            if (request.Attachments.FirstOrDefault()?.Metadata is { PixelWidth: > 0, PixelHeight: > 0 } source)
            {
                return (double)source.PixelWidth / source.PixelHeight;
            }

            aspectRatio = GenerationAspectRatios.GptAutoFallback;
        }

        string[] components = aspectRatio.Split(':', StringSplitOptions.TrimEntries);

        if (components.Length != 2
            || !int.TryParse(components[0], out int width)
            || !int.TryParse(components[1], out int height)
            || width <= 0 || height <= 0)
        {
            throw new InvalidOperationException("Invalid GPT Image aspect ratio.");
        }

        return (double)width / height;
    }

    private static int RoundEdge(double value)
    {
        int rounded = checked((int)Math.Round(value / GptImageLimits.EdgeStep, MidpointRounding.AwayFromZero)
            * GptImageLimits.EdgeStep);
        return Math.Clamp(rounded, MinimumEdge, GptImageLimits.MaximumEdge);
    }
}
