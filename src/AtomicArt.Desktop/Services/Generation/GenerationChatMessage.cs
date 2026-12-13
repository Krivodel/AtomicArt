using System.Text.Json.Serialization;

namespace AtomicArt.Desktop.Services.Generation;

public sealed record GenerationChatMessage(
    bool IsAssistant,
    string Text,
    DateTime CreatedAtUtc,
    IReadOnlyList<GenerationReference> Images,
    bool Failed = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GenerationChatImageCall? ImageGeneration = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SourceCardId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ResponseId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GenerationChatToolEvent>? ToolEvents { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GenerationChatSkill? Skill { get; init; }
}
