using System.Text.Json;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;

namespace AtomicArt.Desktop.Services.Generation;

public sealed record NanoBanana2GenerationParameters(
    ImageModelOption SelectedModel,
    string ModelDisplayName,
    string Prompt,
    string AspectRatio,
    string Resolution,
    double Temperature,
    int GenerationCount,
    IReadOnlyList<AttachedImageDto> AttachedImages,
    string? ThinkingLevel = null,
    string? Quality = null,
    bool IncludeTemperature = true,
    string? Complexity = null,
    LocalCodexTurnOptions? CodexTurnOptions = null,
    GenerationChatBatch? ChatBatch = null,
    IReadOnlyDictionary<string, JsonElement>? AdditionalParameters = null,
    GenerationEditLayerDto? EditLayer = null);
