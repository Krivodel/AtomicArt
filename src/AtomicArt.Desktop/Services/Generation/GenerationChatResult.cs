using System.Text.Json.Serialization;

namespace AtomicArt.Desktop.Services.Generation;

public sealed record GenerationChatResult(string Text, GenerationReference? Image, Guid? StorageLeaseId = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ResponseId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ConversationId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GenerationReference>? Images { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsTextReply { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GenerationChatImageCall? ImageGeneration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GenerationChatToolEvent>? ToolEvents { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GenerationChatSkill? Skill { get; init; }

    public IReadOnlyList<GenerationReference> GetImages()
    {
        return Images ?? (Image is null ? Array.Empty<GenerationReference>() : new GenerationReference[] { Image });
    }

    internal GenerationChatResult WithIdentity(Guid responseId, Guid? conversationId = null)
    {
        return this with { ResponseId = responseId, ConversationId = conversationId ?? responseId };
    }
}
