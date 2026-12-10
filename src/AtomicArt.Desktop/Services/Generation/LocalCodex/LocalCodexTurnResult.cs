using System.Text.Json;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal sealed record LocalCodexTurnResult(
    string ThreadId, string? ModelId, IReadOnlyList<JsonElement> Images, string Text)
{
    internal IReadOnlyList<string> ImageFilePaths { get; init; } = Array.Empty<string>();
    internal IReadOnlyList<GenerationChatToolEvent>? ToolEvents { get; init; }
    internal GenerationChatSkill? Skill { get; init; }

    internal GenerationChatImageCall? GetImageCall(string hash)
    {
        if (Images.Count != 1 || Images[0].TryGetProperty("imageFileIndex", out _))
        {
            return null;
        }

        JsonElement image = Images[0];

        return new GenerationChatImageCall(hash, LocalCodexProtocol.GetOptionalString(image, "revisedPrompt"),
            image.TryGetProperty("transparentBackground", out JsonElement transparent)
                && transparent.ValueKind is JsonValueKind.True or JsonValueKind.False ? transparent.GetBoolean() : null,
            LocalCodexProtocol.GetOptionalString(image, "generationId"));
    }
}
