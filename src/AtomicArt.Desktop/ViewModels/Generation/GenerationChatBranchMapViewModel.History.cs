using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.ViewModels.Gallery;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed partial class GenerationChatBranchMapViewModel
{
    private CancellationTokenSource? _historyLoad;

    internal async Task RestoreDeletedPreviewsAsync(
        IGenerationChatStore chats, IGenerationReferenceStore references, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(chats);
        ArgumentNullException.ThrowIfNull(references);
        _historyLoad?.Cancel();
        using CancellationTokenSource load = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _historyLoad = load;

        try
        {
            IReadOnlyList<GenerationItemViewModel> cards = await LoadRelatedHistoriesAsync(chats, load.Token);
            load.Token.ThrowIfCancellationRequested();
            await RestorePreviewsAsync(cards, references, load.Token);
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
        }
        finally
        {
            if (object.ReferenceEquals(_historyLoad, load))
            {
                _historyLoad = null;
            }
        }
    }

    private IEnumerable<GenerationItemViewModel> GetHistoryCards()
    {
        HashSet<Guid> conversations = [];

        foreach (GenerationItemViewModel card in Nodes.Select(node => node.Card).OfType<GenerationItemViewModel>())
        {
            conversations.Add(GenerationChatIdentity.GetConversationId(card));
            yield return card;
        }

        HashSet<Guid> knownRoots = _routes.Values.Select(route => route[^1]).ToHashSet();

        foreach (GenerationItemViewModel card in _cards)
        {
            if (!card.SupportsChat)
            {
                continue;
            }

            Guid conversationId = GenerationChatIdentity.GetConversationId(card);

            if (conversations.Contains(conversationId) || (card.ChatId is not null && knownRoots.Add(conversationId)))
            {
                yield return card;
            }
        }
    }

    private async Task<IReadOnlyList<GenerationItemViewModel>> LoadRelatedHistoriesAsync(
        IGenerationChatStore chats, CancellationToken ct)
    {
        List<GenerationItemViewModel> cards = [];
        HashSet<Guid> visited = [];

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int start = cards.Count;
            cards.AddRange(GetHistoryCards().Where(card => visited.Add(GenerationChatIdentity.GetResponseId(card)))
                .OrderByDescending(card => object.ReferenceEquals(card, _currentCard))
                .ThenByDescending(card => object.ReferenceEquals(card, _anchorCard)));
            int previousCount = _histories.Count;

            for (int index = start; index < cards.Count; index++)
            {
                GenerationItemViewModel card = cards[index];

                if (card.ChatHistory is not null)
                {
                    continue;
                }

                Guid? id = card.ChatId ?? (card.ChatGroup is { Context: null } group ? group.ContextId : null);

                if (id is Guid historyId && !_histories.ContainsKey(historyId))
                {
                    GenerationChatHistory history = await chats.LoadAsync(historyId, ct);
                    ct.ThrowIfCancellationRequested();
                    _histories.Add(historyId, history);
                }
            }

            if (_histories.Count == previousCount)
            {
                return cards;
            }

            RebuildNodes();
            ObserveCards();
        }
    }

    private async Task RestorePreviewsAsync(
        IReadOnlyList<GenerationItemViewModel> cards, IGenerationReferenceStore references, CancellationToken ct)
    {
        Dictionary<Guid, GenerationChatBranchNodeViewModel> deleted = Nodes.Where(node => node.IsDeleted)
            .ToDictionary(node => node.Id);
        Dictionary<string, string?> paths = new(StringComparer.Ordinal);

        foreach (GenerationItemViewModel card in cards)
        {
            if (deleted.Count == 0)
            {
                return;
            }

            (GenerationChatHistory? history, int end) = GenerationChatBranchRoutes.GetContext(card, _histories);

            if (history is null)
            {
                continue;
            }

            Guid[] route = GetRoute(card);
            Dictionary<Guid, int> indexes = GenerationChatBranchRoutes.GetMessageIndexes(card, history, end);

            for (int index = 0; index < route.Length - 1; index++)
            {
                if (!indexes.TryGetValue(route[index], out int messageIndex)
                    || !deleted.Remove(route[index], out GenerationChatBranchNodeViewModel? node))
                {
                    continue;
                }

                GenerationChatMessage prompt = history.Messages[messageIndex];
                GenerationChatMessage reply = history.Messages[messageIndex + 1];
                GenerationReference? image = reply.Images.FirstOrDefault();
                string? path = null;

                if (image is not null && !paths.TryGetValue(image.Hash, out path))
                {
                    path = await references.GetExistingFilePathAsync(image, ct);
                    ct.ThrowIfCancellationRequested();
                    paths.Add(image.Hash, path);
                }

                GenerationItemViewModel? preview = node.PreviewCard;

                if (preview is null || preview.Prompt != prompt.Text || preview.ImagePath != path
                    || preview.ChatResult?.Text != reply.Text || preview.ChatResult?.Image != image
                    || preview.IsFailed != reply.Failed)
                {
                    node.RestorePreview(card.CreateHistoryPreview(node.Id, prompt, reply, path));
                }
            }
        }
    }

    private Guid[] GetRoute(GenerationItemViewModel card)
    {
        return _routes.GetValueOrDefault(card.Id) ?? GenerationChatBranchRoutes.GetDeclaredRoute(card);
    }
}
