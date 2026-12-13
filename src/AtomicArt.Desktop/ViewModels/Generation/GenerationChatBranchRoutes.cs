using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.ViewModels.Gallery;

namespace AtomicArt.Desktop.ViewModels.Generation;

internal static class GenerationChatBranchRoutes
{
    internal const int MessagesPerTurn = 2;

    internal static Dictionary<Guid, Guid[]> Build(
        IReadOnlyList<GenerationItemViewModel> cards, IReadOnlyDictionary<Guid, GenerationChatHistory> histories)
    {
        Dictionary<Guid, Guid> responses = [];

        foreach (GenerationItemViewModel card in cards)
        {
            Guid responseId = GenerationChatIdentity.GetResponseId(card);
            responses[card.Id] = responseId;
            responses.TryAdd(responseId, responseId);
        }

        return cards.ToDictionary(card => card.Id, card =>
        {
            (GenerationChatHistory? history, int end) = GetContext(card, histories);

            return GetRoute(card, history, end).Select(id => responses.GetValueOrDefault(id, id)).Distinct().ToArray();
        });
    }

    internal static Guid[] GetRoute(GenerationItemViewModel card, GenerationChatHistory? history, int end)
    {
        List<Guid> route = GetDeclaredRoute(card).ToList();
        Guid currentId = GenerationChatIdentity.GetResponseId(card);
        int insertionIndex = 0;

        for (int index = 0; history is not null && index + 1 < end; index += MessagesPerTurn)
        {
            if (IsTurn(history, index) && GenerationChatIdentity.GetResponseId(history.Messages[index + 1]) is Guid id
                && id != Guid.Empty && id != currentId)
            {
                int existingIndex = route.IndexOf(id);

                if (existingIndex >= 0)
                {
                    insertionIndex = Math.Max(insertionIndex, existingIndex + 1);
                }
                else
                {
                    route.Insert(Math.Min(insertionIndex, route.Count - 1), id);
                    insertionIndex++;
                }
            }
        }

        return route.ToArray();
    }

    internal static Guid[] GetDeclaredRoute(GenerationItemViewModel card)
    {
        Guid responseId = GenerationChatIdentity.GetResponseId(card);

        return (card.ChatGroup is { } group
            ? group.AncestorCardIds.Append(group.SourceCardId)
            : Enumerable.Empty<Guid>()).Where(id => id != responseId && id != Guid.Empty)
            .Distinct().Append(responseId).ToArray();
    }

    internal static (GenerationChatHistory? History, int End) GetContext(
        GenerationItemViewModel card, IReadOnlyDictionary<Guid, GenerationChatHistory> histories)
    {
        GenerationChatHistory? history = card.ChatHistory
            ?? (card.ChatId is Guid chatId ? histories.GetValueOrDefault(chatId) : null);

        if (history is not null)
        {
            int end = history.Messages.Count - (history.IncludesCardTurn ? MessagesPerTurn : 0);

            return (history, Math.Max(0, end));
        }

        history = card.ChatGroup is { } group ? group.Context ?? histories.GetValueOrDefault(group.ContextId) : null;

        return (history, Math.Max(0, (history?.Messages.Count ?? 1) - 1));
    }

    internal static Dictionary<Guid, int> GetMessageIndexes(GenerationItemViewModel card, GenerationChatHistory history, int end)
    {
        Dictionary<Guid, int> indexes = [];

        for (int index = 0; index + 1 < end; index += MessagesPerTurn)
        {
            if (IsTurn(history, index) && GenerationChatIdentity.GetResponseId(history.Messages[index + 1]) is Guid id && id != Guid.Empty)
            {
                indexes.TryAdd(id, index);
            }
        }

        Guid[] declared = GetDeclaredRoute(card);

        for (int turn = 0; turn < declared.Length - 1; turn++)
        {
            int index = end - ((declared.Length - 1 - turn) * MessagesPerTurn);

            if (IsTurn(history, index) && (GenerationChatIdentity.GetResponseId(history.Messages[index + 1]) is not Guid id
                || id == declared[turn]))
            {
                indexes.TryAdd(declared[turn], index);
            }
        }

        return indexes;
    }

    private static bool IsTurn(GenerationChatHistory history, int index)
    {
        return index >= 0 && index + 1 < history.Messages.Count
            && !history.Messages[index].IsAssistant && history.Messages[index + 1].IsAssistant;
    }
}
