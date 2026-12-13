using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Gallery.State;

namespace AtomicArt.Desktop.Services.Generation;

internal static class GenerationChatIdentity
{
    internal static Guid? GetResponseId(GenerationChatMessage message)
    {
        return message.ResponseId ?? message.SourceCardId;
    }

    internal static Guid GetResponseId(IGalleryItemStateSource card)
    {
        return card.ChatResult?.ResponseId ?? card.CorrelationId ?? card.Id;
    }

    internal static Guid GetConversationId(IGalleryItemStateSource card)
    {
        if (card.ChatResult?.ConversationId is Guid conversationId)
        {
            return conversationId;
        }

        if ((card.CorrelationId is not null || card.StatusKind == GenerationItemStatus.Failed)
            && card.ChatGroup is null && card.ChatHistory is { IncludesCardTurn: false } context
            && context.Messages.LastOrDefault() is { IsAssistant: true, SourceCardId: Guid sourceId })
        {
            return sourceId;
        }

        return GetResponseId(card);
    }
}
