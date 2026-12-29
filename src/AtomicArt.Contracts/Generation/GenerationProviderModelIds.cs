namespace AtomicArt.Contracts.Generation;

public static class GenerationProviderModelIds
{
    public const string GptImage2 = "openai/gpt-image-2";
    public const string GptImage25Sunburst = "openai/gpt-image-2.5-sunburst";
    public const string GptImage25Flare = "openai/gpt-image-2.5-flare";
    public const string DirectGptImage26Sunburst = "gpt-image-2.6-sunburst";
    public const string DirectGptImage26Flare = "gpt-image-2.6-flare";
    public const string GptImage26Sunburst = "openai/" + DirectGptImage26Sunburst;
    public const string GptImage26Flare = "openai/" + DirectGptImage26Flare;
    public const string NanoBanana21 = "google/gemini-nano-banana-2.1";
    public const string NanoBanana3 = "google/gemini-nano-banana-3";

    public static bool IsGptImageModel(string? providerModelId)
    {
        return providerModelId is GptImage2 or GptImage25Sunburst or GptImage25Flare
            or GptImage26Sunburst or GptImage26Flare or DirectGptImage26Sunburst or DirectGptImage26Flare;
    }
}
