using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.Services.Generation;

public sealed class GenerationPricePreviewEstimator
{
    private const decimal TokenPriceUnit = 1_000_000m;

    public GenerationPriceDto? Estimate(NanoBanana2GenerationParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        return Estimate(
            parameters.SelectedModel.Pricing,
            parameters.Prompt,
            parameters.Resolution,
            parameters.GenerationCount,
            parameters.AttachedImages.Count);
    }

    internal GenerationPriceDto? Estimate(
        GenerationModelPricingMetadataDto pricing,
        string prompt,
        string resolution,
        int generationCount,
        int attachmentCount)
    {
        if (generationCount <= 0 || pricing.ImageInputTokenUsdPerMillion.HasValue)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(resolution)
            || !pricing.OutputImageTokensByResolution.TryGetValue(
                resolution.Trim(),
                out int outputImageTokens))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(pricing.CurrencyCode))
        {
            return null;
        }

        decimal inputTokens = EstimatePromptTokens(
                prompt,
                pricing.EstimatedCharactersPerTextToken)
            + ((decimal)attachmentCount * pricing.InputImageTokens);
        decimal outputTokens = (decimal)generationCount * outputImageTokens;
        decimal amount = CalculateTokenPrice(inputTokens, pricing.InputTokenUsdPerMillion)
            + CalculateTokenPrice(outputTokens, pricing.ImageOutputTokenUsdPerMillion);

        return new GenerationPriceDto(
            amount,
            pricing.CurrencyCode,
            GenerationPriceSources.EstimatedModelMetadata);
    }

    private static decimal EstimatePromptTokens(
        string? prompt,
        decimal estimatedCharactersPerTextToken)
    {
        if (string.IsNullOrEmpty(prompt))
        {
            return 0m;
        }

        return Math.Ceiling(
            prompt.Length / estimatedCharactersPerTextToken);
    }

    private static decimal CalculateTokenPrice(decimal tokens, decimal usdPerMillion)
    {
        return tokens * usdPerMillion / TokenPriceUnit;
    }
}
