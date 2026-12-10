using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Generation;

namespace AtomicArt.Desktop.ViewModels.Gallery;

public sealed class GalleryLifecycleViewStateController : IGalleryLifecycleViewState
{
    private readonly IUiThreadDispatcher _uiThreadDispatcher;
    private readonly IAnimatedGalleryOperations _animatedGalleryOperations;
    private readonly GalleryItemsController _itemsController;

    public GalleryLifecycleViewStateController(
        IUiThreadDispatcher uiThreadDispatcher,
        IAnimatedGalleryOperations animatedGalleryOperations,
        GalleryItemsController itemsController)
    {
        ArgumentNullException.ThrowIfNull(uiThreadDispatcher);
        ArgumentNullException.ThrowIfNull(animatedGalleryOperations);
        ArgumentNullException.ThrowIfNull(itemsController);

        _uiThreadDispatcher = uiThreadDispatcher;
        _animatedGalleryOperations = animatedGalleryOperations;
        _itemsController = itemsController;
    }

    public Task ApplyStartedAsync(GenerationLifecycleEvent lifecycleEvent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lifecycleEvent);

        return _uiThreadDispatcher.InvokeAsync(
            () =>
            {
                IReadOnlyList<GenerationItemViewModel> placeholders = _itemsController.CreatePlaceholders(lifecycleEvent);
                _itemsController.AddPlaceholders(placeholders);

                return _animatedGalleryOperations.GenerateFrontAsync(placeholders.Cast<object>().ToList(), ct);
            },
            ct);
    }

    public async Task ApplyCompletedAsync(
        Guid correlationId,
        IReadOnlyList<GalleryCompletedItemUpdate> itemUpdates,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(itemUpdates);

        await _uiThreadDispatcher.InvokeAsync(
            () => ApplyCompletedAsync(_itemsController.GetItemsByCorrelationId(correlationId), itemUpdates, ct),
            ct);
    }

    public async Task ApplyStartFailedAsync(Guid correlationId, CancellationToken ct)
    {
        await ApplyMixedMutationAsync(
            () => _itemsController.RemoveItemsByCorrelationId(correlationId),
            ct);
    }

    public Task ApplyFailedAsync(
        Guid correlationId,
        string failureCode,
        GenerationChatResult? chatResult,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureCode);

        return _uiThreadDispatcher.InvokeAsync(
            () => _itemsController.MarkFailedByCorrelationId(
                correlationId,
                failureCode,
                chatResult),
            ct);
    }

    public Task RefreshElapsedTextAsync(DateTime utcNow, CancellationToken ct)
    {
        return _uiThreadDispatcher.InvokeAsync(
            () => _itemsController.RefreshElapsedText(utcNow),
            ct);
    }

    public async Task<IReadOnlyList<GalleryItemState>> CreateStateSnapshotAsync(CancellationToken ct)
    {
        IReadOnlyList<GalleryItemState> snapshot = [];

        await _uiThreadDispatcher.InvokeAsync(
            () => snapshot = _itemsController.CreateStateSnapshot(),
            ct);

        return snapshot;
    }

    public async Task RestoreAsync(IReadOnlyList<GalleryItemState> items, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);

        await _uiThreadDispatcher.InvokeAsync(
            async () =>
            {
                _itemsController.RestoreItems(items);
                IReadOnlyList<object> restoredItems = _itemsController.GetItemsSnapshot();
                await _animatedGalleryOperations.RestoreSnapshotAsync(restoredItems, ct);
            },
            ct);
    }

    public Task GenerateFrontAsync(
        IReadOnlyList<GenerationItemViewModel> items,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);

        return _animatedGalleryOperations.GenerateFrontAsync(items.Cast<object>().ToList(), ct);
    }

    public Task RemoveAsync(Guid itemId, CancellationToken ct)
    {
        return _animatedGalleryOperations.RemoveAsync(itemId, ct);
    }

    public Task RemoveItemsAsync(
        IReadOnlyList<GenerationItemViewModel> items,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);

        return ApplyMixedMutationAsync(
            () => _itemsController.DeleteItems(items),
            ct);
    }

    public Task RebaseDataRootPathsAsync(
        string sourceRootDirectory,
        string destinationRootDirectory,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationRootDirectory);

        return _uiThreadDispatcher.InvokeAsync(
            () => _itemsController.RebaseDataRootPaths(
                sourceRootDirectory,
                destinationRootDirectory),
            ct);
    }

    public async Task<bool> ReplaceResultAsync(Guid itemId, IReadOnlyList<GalleryCompletedItemUpdate> items,
        GenerationChatHistory? history, CancellationToken ct)
    {
        bool replaced = false;
        await _uiThreadDispatcher.InvokeAsync(async () =>
        {
            GenerationItemViewModel? anchor = _itemsController.Items.FirstOrDefault(item => item.Id == itemId);

            if (anchor is null)
            {
                return;
            }

            if (history is not null)
            {
                if (anchor.ChatHistory is { } current && anchor.ChatResult?.Image is { } original
                    && items[0].ChatResult?.Images is { } replacements)
                {
                    history = current.ReplaceImage(original.Hash, replacements);
                }

                anchor.ReplaceChatHistory(history);
            }

            items = items.Select(update => update with
            {
                Item = update.Item with { Prompt = anchor.Prompt },
                ChatResult = anchor.ChatResult is { } latest && update.ChatResult is { } converted
                    ? latest with { Image = converted.Image, Images = converted.Images, StorageLeaseId = null }
                    : update.ChatResult
            }).ToArray();
            _itemsController.RemoveRecoveredResults(items.Skip(1).Select(item => item.Item.Id).ToHashSet());
            await ApplyCompletedAsync(new GenerationItemViewModel[] { anchor }, items, ct);
            replaced = true;
        }, ct);

        return replaced;
    }

    private Task ApplyCompletedAsync(
        IReadOnlyList<GenerationItemViewModel> originalPlaceholders,
        IReadOnlyList<GalleryCompletedItemUpdate> itemUpdates,
        CancellationToken ct)
    {
        IReadOnlyList<GenerationItemViewModel> placeholders =
            _itemsController.ExpandResults(originalPlaceholders, itemUpdates.Count);
        int resultCount = Math.Min(placeholders.Count, itemUpdates.Count);
        GenerationChatHistory? sharedHistory = null;

        for (int index = 0; index < resultCount; index++)
        {
            GalleryCompletedItemUpdate itemUpdate = itemUpdates[index];
            GenerationChatResult? chatResult = itemUpdate.ChatResult;

            if (chatResult?.Images is { } images && index < images.Count)
            {
                chatResult = chatResult with { Image = images[index] };

                if (sharedHistory is not null)
                {
                    placeholders[index].ReplaceChatHistory(sharedHistory.ForCard(itemUpdate.Item.Id));
                }
            }

            placeholders[index].UpdateFromResult(
                itemUpdate.Item,
                itemUpdate.TrustedImagePath,
                itemUpdate.ThumbnailPath,
                chatResult);
            sharedHistory ??= placeholders[index].ChatHistory;
        }

        _itemsController.MarkFailedPlaceholders(
            placeholders,
            resultCount,
            GenerationClientFailureCodes.Unknown);

        return placeholders.Count > originalPlaceholders.Count
            ? _animatedGalleryOperations.ApplyMixedMutationAsync(_itemsController.GetItemsSnapshot(), ct)
            : Task.CompletedTask;
    }

    private Task ApplyMixedMutationAsync(
        Action mutation,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        return _uiThreadDispatcher.InvokeAsync(
            () =>
            {
                mutation();
                IReadOnlyList<object> finalItems = _itemsController.GetItemsSnapshot();

                return _animatedGalleryOperations.ApplyMixedMutationAsync(finalItems, ct);
            },
            ct);
    }
}
