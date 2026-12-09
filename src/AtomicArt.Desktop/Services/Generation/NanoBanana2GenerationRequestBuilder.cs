using System.Text.Json;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services.Generation.LocalCodex;

namespace AtomicArt.Desktop.Services.Generation;

public sealed class NanoBanana2GenerationRequestBuilder : IGenerationModelService
{
    private readonly LocalCodexSkillCatalog _codexSkills;

    public NanoBanana2GenerationRequestBuilder(LocalCodexSkillCatalog codexSkills)
    {
        _codexSkills = codexSkills ?? throw new ArgumentNullException(nameof(codexSkills));
    }

    public ImageGenerationRequestDto CreateValidatedRequest(
        ImageModelOption selectedModel,
        string prompt,
        string aspectRatio,
        string resolution,
        double temperature,
        int generationCount,
        IReadOnlyList<AttachedImageDto> attachedImages,
        string? thinkingLevel = null,
        string? quality = null,
        bool includeTemperature = true,
        string? complexity = null,
        IReadOnlyDictionary<string, JsonElement>? additionalParameters = null)
    {
        ValidateRequestParameters(
            selectedModel,
            prompt,
            aspectRatio,
            resolution,
            temperature,
            generationCount,
            attachedImages);

        string? validatedThinkingLevel = ResolveThinkingLevel(thinkingLevel, selectedModel);

        return new ImageGenerationRequestDto(
            selectedModel.Id,
            prompt,
            aspectRatio,
            resolution,
            temperature,
            generationCount,
            attachedImages,
            validatedThinkingLevel,
            quality,
            includeTemperature,
            complexity,
            additionalParameters);
    }

    internal ImageGenerationRequestDto CreateValidatedRequest(NanoBanana2GenerationParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        return CreateValidatedRequest(
            parameters.SelectedModel,
            parameters.Prompt,
            parameters.AspectRatio,
            parameters.Resolution,
            parameters.Temperature,
            parameters.GenerationCount,
            parameters.AttachedImages,
            parameters.ThinkingLevel,
            parameters.Quality,
            parameters.IncludeTemperature,
            parameters.Complexity,
            parameters.AdditionalParameters);
    }

    internal GenerationStartSnapshot CreateStartSnapshot(
        ImageGenerationRequestDto request,
        NanoBanana2GenerationParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(parameters);

        if (!string.Equals(request.ModelId, parameters.SelectedModel.Id, StringComparison.Ordinal))
        {
            throw new ArgumentException("Request and model metadata must refer to the same model.", nameof(parameters));
        }

        Dictionary<string, GenerationSavedParameter> savedParameters = GenerationWireParameters
            .Create(request)
            .ToDictionary(
                parameter => parameter.Key,
                parameter => GenerationParameterText.Describe(
                    parameter.Key,
                    parameter.Value,
                    parameters.SelectedModel),
                StringComparer.Ordinal);
        bool isLocalCodex = LocalCodexImageModel.Matches(request.ModelId);
        LocalCodexTurnOptions? codexOptions = isLocalCodex ? parameters.CodexTurnOptions : null;

        if (codexOptions?.ReasoningEffort is { } effort)
        {
            savedParameters[GenerationParameterNames.ThinkingLevel] = GenerationParameterText.Describe(
                GenerationParameterNames.ThinkingLevel,
                JsonSerializer.SerializeToElement(effort),
                parameters.SelectedModel);
        }

        if (codexOptions?.SkillId is { } skillId)
        {
            LocalCodexSkill skill = _codexSkills.Find(skillId)
                ?? throw new ArgumentException($"The Codex skill '{skillId}' is not registered.", nameof(parameters));
            savedParameters[LocalCodexSkill.ParameterName] = new GenerationSavedParameter(
                JsonSerializer.SerializeToElement(skill.Id), GenerationUiLocalizationKeys.Skill.Label, skill.LocalizationKey);
        }

        GenerationRequestSettings settings = new(savedParameters, codexOptions?.ModelId);

        return new GenerationStartSnapshot(
            request.ModelId,
            isLocalCodex
                ? LocalCodexImageModel.FormatDisplayName(codexOptions?.ModelDisplayName)
                : parameters.ModelDisplayName,
            request.Prompt,
            request.AspectRatio,
            request.Resolution,
            request.GenerationCount,
            request.AttachedImages.Count,
            DateTime.UtcNow,
            settings);
    }

    private static void ValidateRequestParameters(
        ImageModelOption selectedModel,
        string prompt,
        string aspectRatio,
        string resolution,
        double temperature,
        int generationCount,
        IReadOnlyList<AttachedImageDto> attachedImages)
    {
        ArgumentNullException.ThrowIfNull(selectedModel);
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(aspectRatio);
        ArgumentException.ThrowIfNullOrWhiteSpace(resolution);
        ArgumentNullException.ThrowIfNull(attachedImages);

        bool temperatureWasReset = GenerationPanelOptionCompatibility.ResolveTemperature(
                temperature,
                selectedModel.Temperature)
            .WasReset;

        if (temperatureWasReset)
        {
            throw new ArgumentOutOfRangeException(
                nameof(temperature),
                "Temperature must match the selected model metadata.");
        }

        if (generationCount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(generationCount),
                GenerationRequestValidationMessages.PositiveGenerationCountRequired);
        }
    }

    private static string? ResolveThinkingLevel(
        string? thinkingLevel,
        ImageModelOption selectedModel)
    {
        (string? value, bool wasReset) = GenerationPanelOptionCompatibility.ResolveThinkingLevel(
            thinkingLevel,
            selectedModel.Thinking);

        if (wasReset)
        {
            throw new ArgumentOutOfRangeException(
                nameof(thinkingLevel),
                "Thinking level must match the selected model metadata.");
        }

        return value;
    }
}
