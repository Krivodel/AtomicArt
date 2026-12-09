namespace AtomicArt.Contracts.Generation;

public sealed record GenerationModelMetadataDto(
    string Id,
    string DisplayName,
    string Provider,
    string ProviderModelId,
    string PanelId,
    int ContextWindowTokens,
    int MaxOutputTokens,
    int MaxPromptLength,
    IReadOnlyList<GenerationModelOptionMetadataDto> AspectRatios,
    IReadOnlyList<string> Resolutions,
    IReadOnlyList<int> GenerationCounts,
    GenerationModelTemperatureMetadataDto Temperature,
    GenerationModelAttachmentMetadataDto Attachments,
    GenerationModelPricingMetadataDto Pricing,
    GenerationModelThinkingMetadataDto? Thinking = null,
    IReadOnlyList<GenerationModelParameterMetadataDto>? Parameters = null,
    GenerationModelTransportLimitsDto? TransportLimits = null,
    bool SupportsTemperature = true,
    bool ExtendDefaultParameters = false);
