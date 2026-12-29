using Microsoft.Extensions.Logging;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Paths;

namespace AtomicArt.Desktop.Services.Gallery;

public sealed class GalleryTiffMigrationService : IDisposable
{
    private static readonly TimeSpan ViewerIdleInterval = TimeSpan.FromSeconds(1);

    private readonly IGenerationStreamingResultStore _results;
    private readonly IGenerationReferenceStore _references;
    private readonly IGenerationChatStore _chats;
    private readonly ITrustedImageFileService _trustedFiles;
    private readonly IGalleryThumbnailStorage _thumbnails;
    private readonly IGalleryStateService _state;
    private readonly IGalleryFileOrderSynchronizer _fileOrder;
    private readonly IAtomicArtDataPathProvider _paths;
    private readonly IDataRootAccessCoordinator _access;
    private readonly IGenerationAdmissionGate _admission;
    private readonly IWindowPresentationService _presentation;
    private readonly IImageViewerService _viewer;
    private readonly GenerationImageFileNamePolicy _fileNames;
    private readonly ILogger<GalleryTiffMigrationService> _logger;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _syncRoot = new();
    private Task? _migration;

    public GalleryTiffMigrationService(IGenerationStreamingResultStore results, IGenerationReferenceStore references,
        IGenerationChatStore chats, ITrustedImageFileService trustedFiles, IGalleryThumbnailStorage thumbnails,
        IGalleryStateService state, IGalleryFileOrderSynchronizer fileOrder, IAtomicArtDataPathProvider paths,
        IDataRootAccessCoordinator access, IWindowPresentationService presentation, IImageViewerService viewer,
        GenerationImageFileNamePolicy fileNames, ILogger<GalleryTiffMigrationService> logger,
        IGenerationAdmissionGate admission)
    {
        _results = results ?? throw new ArgumentNullException(nameof(results));
        _references = references ?? throw new ArgumentNullException(nameof(references));
        _chats = chats ?? throw new ArgumentNullException(nameof(chats));
        _trustedFiles = trustedFiles ?? throw new ArgumentNullException(nameof(trustedFiles));
        _thumbnails = thumbnails ?? throw new ArgumentNullException(nameof(thumbnails));
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _fileOrder = fileOrder ?? throw new ArgumentNullException(nameof(fileOrder));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _access = access ?? throw new ArgumentNullException(nameof(access));
        _admission = admission ?? throw new ArgumentNullException(nameof(admission));
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
        _viewer = viewer ?? throw new ArgumentNullException(nameof(viewer));
        _fileNames = fileNames ?? throw new ArgumentNullException(nameof(fileNames));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public void Start(IGalleryLifecycleViewState viewState)
    {
        ArgumentNullException.ThrowIfNull(viewState);

        lock (_syncRoot)
        {
            CancellationToken ct = _lifetime.Token;
            Task? previous = _migration;
            _migration = Task.Run(async () =>
            {
                if (previous is not null)
                {
                    await previous.ConfigureAwait(false);
                }

                await ObserveMigrationAsync(viewState, ct).ConfigureAwait(false);
            });
        }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    internal async Task MigrateAsync(IGalleryLifecycleViewState viewState, CancellationToken ct)
    {
        IReadOnlyList<GalleryItemState> snapshot = await viewState.CreateStateSnapshotAsync(ct).ConfigureAwait(false);

        foreach (GalleryItemState item in snapshot)
        {
            ct.ThrowIfCancellationRequested();

            if (item.Status != GenerationItemStatus.Generated || item.ImagePath is not { } path
                || !GeneratedImageTiff.IsTiffFile(path))
            {
                continue;
            }

            await WaitForViewerAsync(ct).ConfigureAwait(false);

            try
            {
                await ConvertAsync(viewState, item, ct).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException
                or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                _logger.LogWarning(exception, "Could not convert stored TIFF for gallery item {ItemId}.", item.Id);
            }
        }
    }

    private async Task ObserveMigrationAsync(IGalleryLifecycleViewState viewState, CancellationToken ct)
    {
        try
        {
            await _presentation.WaitUntilPresentedAsync(ct).ConfigureAwait(false);
            await MigrateAsync(viewState, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The stored TIFF conversion could not complete.");
        }
    }

    private async Task ConvertAsync(IGalleryLifecycleViewState viewState, GalleryItemState item, CancellationToken ct)
    {
        using GenerationAdmissionLease admission = await _admission.EnterAsync(ct).ConfigureAwait(false);
        using DataRootAccessLease access = await _access.AcquireAccessAsync(ct).ConfigureAwait(false);
        string path = _trustedFiles.GetTrustedImagePath(item.ImagePath, item.ModelId);
        await using ProviderResponseImageBuffer images = new();
        string hash;

        await using (FileStream source = File.OpenRead(path))
        {
            hash = await GenerationReferenceFilePolicy.HashAsync(source, ct).ConfigureAwait(false)
                ?? throw new InvalidDataException("The stored TIFF identity could not be read.");
            await GeneratedImageTiff.ExtractOriginalPagesAsync(source, images, ct).ConfigureAwait(false);
        }

        if (images.Count == 0)
        {
            throw new InvalidDataException("The stored TIFF does not contain original images.");
        }

        Guid batchId = _fileNames.TryGetBatchIdForItem(Path.GetFileName(path), item.Id, out Guid originalBatchId)
            ? originalBatchId : item.Id;
        IReadOnlyList<StoredGenerationImage> saved = await GenerationImageResultWriter
            .SaveAsync(_results, images.Images, batchId, item.Id, ct, reuseExisting: true).ConfigureAwait(false);
        Guid leaseId = Guid.NewGuid();
        bool publishing = false;

        try
        {
            await _references.RetainReadPathsAsync(leaseId,
                new GenerationReference[] { new(hash, Path.GetFileName(path), GeneratedImageTiff.ContentType) }, ct)
                .ConfigureAwait(false);
            IReadOnlyList<GenerationReference> references = item.ChatResult is not null || item.ChatId is not null
                || item.ChatHistory is not null
                ? await GenerationImageReferenceWriter.SaveAsync(_references, leaseId, saved.Select(image => image.Path), ct).ConfigureAwait(false)
                : Array.Empty<GenerationReference>();
            GenerationChatHistory? history = item.ChatHistory;

            if (history is null && item.ChatId is Guid chatId)
            {
                history = await _chats.LoadAsync(chatId, ct).ConfigureAwait(false);
            }

            history = history?.ReplaceImage(hash, references);
            List<GalleryCompletedItemUpdate> updates = [];
            GenerationItemDto template = GalleryItemStateMapper.ToGenerationItemDto(item);

            for (int index = 0; index < saved.Count; index++)
            {
                StoredGenerationImage image = saved[index];
                await _thumbnails.SaveAsync(batchId, image.Id, item.ModelId, image.Path, ct).ConfigureAwait(false);
                GenerationItemDto result = template with
                {
                    Id = image.Id,
                    ImagePath = image.Path,
                    Resolution = FormattableString.Invariant($"{image.Width}x{image.Height}"),
                    Price = index == 0 ? item.Price : null,
                    Usage = index == 0 ? item.Usage : null
                };
                GenerationChatResult? chatResult = item.ChatResult is { } reply
                    ? reply with { Image = references[index], Images = references, StorageLeaseId = null } : null;
                updates.Add(new GalleryCompletedItemUpdate(result, image.Path,
                    _thumbnails.GetThumbnailPathOrDefault(batchId, image.Id, item.ModelId), chatResult));
            }

            await WaitForViewerAsync(ct).ConfigureAwait(false);
            publishing = true;

            if (!await viewState.ReplaceResultAsync(item.Id, updates, history, ct).ConfigureAwait(false))
            {
                publishing = false;
                return;
            }

            await GalleryStateSnapshotSaver.SynchronizeFilesAndSaveAsync(viewState, _state, _fileOrder, null, ct)
                .ConfigureAwait(false);
            await WaitForViewerAsync(ct).ConfigureAwait(false);

            if (!GenerationReferenceFilePolicy.IsSharedImagePath(_paths, path))
            {
                _trustedFiles.DeleteTrustedImageFileIfExists(path, item.ModelId,
                    resolved => TrustedPathGuard.EnsureInsideDirectory(_paths.ArtDirectory, resolved,
                        "The converted TIFF path must remain inside Art."));
            }

            _logger.LogInformation("Converted stored TIFF for gallery item {ItemId} into {ImageCount} PNG images.",
                item.Id, saved.Count);
        }
        finally
        {
            _references.Release(leaseId);

            if (!publishing)
            {
                foreach (StoredGenerationImage image in saved.Where(image => image.CreatedNewFile))
                {
                    File.Delete(image.Path);
                }
            }
        }
    }

    private async Task WaitForViewerAsync(CancellationToken ct)
    {
        while (_viewer.HasOpenWindows)
        {
            await Task.Delay(ViewerIdleInterval, ct).ConfigureAwait(false);
        }
    }
}
