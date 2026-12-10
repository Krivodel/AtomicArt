using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Gallery.State;

namespace AtomicArt.Desktop.Services.Generation;

internal static class GenerationChatIdentity
{
    private static readonly GenerationImageFileNamePolicy FileNames = new();

    internal static Guid GetResponseId(IGalleryItemStateSource card)
    {
        if (card.ChatResult?.ResponseId is Guid responseId)
        {
            return responseId;
        }

        if (card.CorrelationId is Guid pendingId)
        {
            return pendingId;
        }

        if (card.ChatResult?.Images is { Count: > 1 } && card.ImagePath is { } path
            && FileNames.TryGetBatchIdForItem(Path.GetFileName(path), card.Id, out Guid batchId))
        {
            return batchId;
        }

        return card.ChatGroup is { } group && card.ChatResult?.Images is { Count: > 1 }
            ? GenerationImageIdentity.Create(group.Id, group.VariantOrdinal) : card.Id;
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
