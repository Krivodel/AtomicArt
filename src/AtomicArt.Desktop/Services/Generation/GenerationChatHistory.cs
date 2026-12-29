using System.Text.Json.Serialization;

namespace AtomicArt.Desktop.Services.Generation;

public sealed record GenerationChatHistory
{
    [JsonInclude]
    public Guid Id { get; private set; }
    public IReadOnlyList<GenerationChatMessage> Messages { get; }
    public bool IncludesCardTurn { get; }
    [JsonIgnore]
    public IReadOnlyList<string> ReferenceHashes { get; }

    public GenerationChatHistory(IReadOnlyList<GenerationChatMessage> messages, bool includesCardTurn = false)
        : this(Freeze(messages), includesCardTurn, Guid.NewGuid())
    {
    }

    private GenerationChatHistory(IReadOnlyList<GenerationChatMessage> messages, bool includesCardTurn, Guid id)
    {
        Id = id;
        Messages = messages;
        IncludesCardTurn = includesCardTurn;
        ReferenceHashes = Array.AsReadOnly(messages.SelectMany(message => message.Images).Select(image => image.Hash)
            .Distinct(StringComparer.Ordinal).ToArray());
    }

    internal GenerationChatHistory AppendTurn(GenerationChatMessage prompt, GenerationChatMessage reply)
    {
        IReadOnlyList<GenerationChatMessage> turn = Freeze(new GenerationChatMessage[] { prompt, reply });

        return new GenerationChatHistory(Array.AsReadOnly(Messages.Concat(turn).ToArray()), true, Guid.NewGuid());
    }

    internal GenerationChatHistory EditMessage(int index, GenerationChatMessage snapshot)
    {
        GenerationChatMessage[] messages = Messages.ToArray();
        messages[index] = messages[index] with
        {
            Text = snapshot.Text,
            Images = Array.AsReadOnly(snapshot.Images.ToArray()),
            Failed = snapshot.Failed
        };

        return new GenerationChatHistory(Array.AsReadOnly(messages), IncludesCardTurn, Guid.NewGuid());
    }

    internal GenerationChatHistory ForCard(Guid cardId, Guid? responseId = null)
    {
        if (Messages.LastOrDefault() is not { IsAssistant: true } last)
        {
            return this;
        }

        responseId ??= last.ResponseId;

        if (last.SourceCardId == cardId && last.ResponseId == responseId)
        {
            return this;
        }

        GenerationChatMessage[] messages = Messages.ToArray();
        messages[^1] = last with { SourceCardId = cardId, ResponseId = responseId };

        return new GenerationChatHistory(Array.AsReadOnly(messages), IncludesCardTurn, Guid.NewGuid());
    }

    internal GenerationChatHistory ReplaceImage(string hash, IReadOnlyList<GenerationReference> replacements)
    {
        if (!ReferenceHashes.Contains(hash))
        {
            return this;
        }

        GenerationChatMessage[] messages = Messages.Select(message => message with
        {
            Images = Array.AsReadOnly(message.Images.SelectMany(image => image.Hash == hash
                ? replacements : new GenerationReference[] { image }).ToArray())
        }).ToArray();

        return new GenerationChatHistory(Array.AsReadOnly(messages), IncludesCardTurn, Id);
    }

    private static IReadOnlyList<GenerationChatMessage> Freeze(IReadOnlyList<GenerationChatMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);

        return Array.AsReadOnly(messages.Select(message => message with
        {
            Images = Array.AsReadOnly(message.Images.ToArray()),
            ToolEvents = message.ToolEvents is { } events
                ? Array.AsReadOnly(events.Select(toolEvent => toolEvent with
                {
                    Parameters = toolEvent.Parameters.Clone()
                }).ToArray())
                : null
        }).ToArray());
    }
}
