using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;

namespace AtomicArt.Application.Features.Generation.Services;

public static class GenerationProviderCredentialRequirements
{
    private static readonly GenerationProviderCredentialRequirement ApiKeyRequirement =
        new(true, true);
    private static readonly GenerationProviderCredentialRequirement TestRequirement =
        new(false, false);
    private static readonly GenerationProviderCredentialRequirement OtherRequirement =
        new(true, false);

    public static GenerationProviderCredentialRequirement Resolve(string? provider)
    {
        return provider switch
        {
            GenerationProviderIds.Google or GenerationProviderIds.OpenRouter or GenerationProviderIds.OpenAI
                => ApiKeyRequirement,
            GenerationProviderIds.Test => TestRequirement,
            _ => OtherRequirement
        };
    }
}
