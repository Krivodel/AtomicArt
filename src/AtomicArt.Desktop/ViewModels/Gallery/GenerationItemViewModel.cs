using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using Pica.Viewer.Services;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Services.Localization;
using AtomicArt.Desktop.Services.Paths;

namespace AtomicArt.Desktop.ViewModels.Gallery;

public sealed partial class GenerationItemViewModel :
    ObservableObject,
    IGalleryItemViewModel,
    IGalleryItemStateSource
{
    public Guid? CorrelationId { get; private set; }
    public int? GenerationOrdinal { get; private set; }
    public DateTime? GalleryOrderTimestampUtc { get; private set; }
    public string? FailureCode { get; private set; }
    public GenerationRequestSettings? RequestSettings { get; private init; }
    public IReadOnlyList<GenerationReference>? References { get; private init; }
    public Guid? ChatId { get; private set; }
    public IReadOnlyList<string>? ChatReferenceHashes { get; private set; }
    public GenerationChatHistory? ChatHistory { get; internal set; }
    public GenerationChatGroup? ChatGroup { get; private init; }
    public GenerationChatResult? ChatResult { get; private set; }
    public bool SupportsChat => LocalCodexImageModel.Matches(ModelId);
    public string DisplayImagePath => ImagePath ?? string.Empty;
    public string DisplayThumbnailPath => ThumbnailPath
        ?? (ImagePath is { } path && GeneratedImageTiff.IsTiffFile(path) ? path : string.Empty);
    public bool HasDisplayImagePath => !string.IsNullOrWhiteSpace(DisplayImagePath);
    public string Status => StatusDescriptor.DisplayText;
    public bool IsGenerated => StatusDescriptor.VisualState == GenerationItemVisualState.Generated;
    public bool IsGenerating => StatusDescriptor.VisualState == GenerationItemVisualState.Generating;
    public bool IsFailed => StatusDescriptor.VisualState == GenerationItemVisualState.Failed;
    public bool ShowsGeneratedImage => HasDisplayImagePath && !IsFailed;
    public bool ShowsGenerationProgress => IsGenerating && !HasDisplayImagePath && !IsFailed;
    public string? TextReplyPreview => IsGenerated && ChatResult is { IsTextReply: true } reply ? reply.Text : null;
    public bool ShowsEmptyPreview => !ShowsGeneratedImage && !ShowsGenerationProgress && !IsFailed;
    public string FavoriteActionLocalizationKey =>
        GalleryLocalizationKeys.Actions.GetImbaActionKey(IsFavorite);

    internal IReadOnlyList<OpenWithApplication> OpenWithApplications { get; set; } =
        Array.Empty<OpenWithApplication>();

    private IGenerationItemStatusDescriptor StatusDescriptor => _statusDescriptorRegistry.Get(StatusKind);

    private readonly IGenerationItemStatusDescriptorRegistry _statusDescriptorRegistry;
    private readonly ILocalizationTextProvider _textProvider;
    [ObservableProperty]
    private Guid _id;
    [ObservableProperty]
    private string _modelId = string.Empty;
    [ObservableProperty]
    private string _modelDisplayName = string.Empty;
    [ObservableProperty]
    private string _prompt = string.Empty;
    [ObservableProperty]
    private string _resolution = string.Empty;
    [ObservableProperty]
    private string _aspectRatio = string.Empty;
    [ObservableProperty]
    private DateTime _createdAtUtc;
    [ObservableProperty]
    private DateTime? _completedAtUtc;
    [ObservableProperty]
    private TimeSpan? _generationDuration;
    [ObservableProperty]
    private GenerationPriceDto? _price;
    [ObservableProperty]
    private GenerationUsageDto? _usage;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayImagePath))]
    [NotifyPropertyChangedFor(nameof(DisplayThumbnailPath))]
    [NotifyPropertyChangedFor(nameof(HasDisplayImagePath))]
    [NotifyPropertyChangedFor(nameof(ShowsGeneratedImage))]
    [NotifyPropertyChangedFor(nameof(ShowsGenerationProgress))]
    [NotifyPropertyChangedFor(nameof(ShowsEmptyPreview))]
    private string? _imagePath;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayThumbnailPath))]
    private string? _thumbnailPath;
    [ObservableProperty]
    private string _elapsedText = string.Empty;
    [ObservableProperty]
    private int _attachedImagesCount;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteActionLocalizationKey))]
    private bool _isFavorite;
    [ObservableProperty]
    private bool _isSelected;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    [NotifyPropertyChangedFor(nameof(IsGenerated))]
    [NotifyPropertyChangedFor(nameof(IsGenerating))]
    [NotifyPropertyChangedFor(nameof(IsFailed))]
    [NotifyPropertyChangedFor(nameof(ShowsGeneratedImage))]
    [NotifyPropertyChangedFor(nameof(ShowsGenerationProgress))]
    [NotifyPropertyChangedFor(nameof(ShowsEmptyPreview))]
    private GenerationItemStatus _statusKind;

    public GenerationItemViewModel(
        GenerationItemDto item,
        int attachedImagesCount,
        string? imagePath,
        IGenerationItemStatusDescriptorRegistry statusDescriptorRegistry,
        ILocalizationTextProvider textProvider)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(statusDescriptorRegistry);
        ArgumentNullException.ThrowIfNull(textProvider);

        _statusDescriptorRegistry = statusDescriptorRegistry;
        _textProvider = textProvider;

        CreatedAtUtc = item.CreatedAtUtc;
        ApplyResultMetadata(item);
        GalleryOrderTimestampUtc = item.CreatedAtUtc;
        ImagePath = imagePath;
        AttachedImagesCount = attachedImagesCount;
        RefreshElapsedText(DateTime.UtcNow);
    }

    private GenerationItemViewModel(
        GenerationStartSnapshot start,
        Guid correlationId,
        int generationOrdinal,
        DateTime galleryOrderTimestampUtc,
        IGenerationItemStatusDescriptorRegistry statusDescriptorRegistry,
        ILocalizationTextProvider textProvider)
    {
        ArgumentNullException.ThrowIfNull(statusDescriptorRegistry);
        ArgumentNullException.ThrowIfNull(textProvider);

        _statusDescriptorRegistry = statusDescriptorRegistry;
        _textProvider = textProvider;
        Id = Guid.NewGuid();
        ModelId = start.ModelId;
        ModelDisplayName = start.ModelDisplayName;
        Prompt = start.Prompt;
        Resolution = start.Resolution;
        AspectRatio = start.AspectRatio;
        RequestSettings = start.RequestSettings;
        References = start.References;
        ChatGroup = start.ChatGroup;
        ChatHistory = start.ChatHistory is { } history
            ? new GenerationChatHistory(history.Messages, history.IncludesCardTurn)
            : null;
        CreatedAtUtc = start.RequestedAtUtc;
        GalleryOrderTimestampUtc = galleryOrderTimestampUtc;
        CompletedAtUtc = null;
        GenerationDuration = null;
        Price = null;
        Usage = null;
        FailureCode = null;
        StatusKind = GenerationItemStatus.Generating;
        AttachedImagesCount = start.AttachedImagesCount;
        CorrelationId = correlationId;
        GenerationOrdinal = generationOrdinal;
        RefreshElapsedText(DateTime.UtcNow);
    }

    public static GenerationItemViewModel CreatePlaceholder(
        GenerationStartSnapshot start,
        Guid correlationId,
        int generationOrdinal,
        DateTime galleryOrderTimestampUtc,
        IGenerationItemStatusDescriptorRegistry statusDescriptorRegistry,
        ILocalizationTextProvider textProvider)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(statusDescriptorRegistry);
        ArgumentNullException.ThrowIfNull(textProvider);

        return new GenerationItemViewModel(
            start,
            correlationId,
            generationOrdinal,
            galleryOrderTimestampUtc,
            statusDescriptorRegistry,
            textProvider);
    }

    public static GenerationItemViewModel Restore(
        GalleryItemState state,
        string? imagePath,
        string? thumbnailPath,
        IGenerationItemStatusDescriptorRegistry statusDescriptorRegistry,
        ILocalizationTextProvider textProvider)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(statusDescriptorRegistry);
        ArgumentNullException.ThrowIfNull(textProvider);

        GalleryItemState normalizedState = GalleryItemStateMapper.NormalizeForViewModel(
            state,
            imagePath,
            thumbnailPath);
        GenerationItemDto item = GalleryItemStateMapper.ToGenerationItemDto(normalizedState);
        GenerationItemViewModel viewModel = new(
            item,
            normalizedState.AttachedImagesCount,
            normalizedState.ImagePath,
            statusDescriptorRegistry,
            textProvider)
        {
            CorrelationId = normalizedState.CorrelationId,
            GenerationOrdinal = normalizedState.GenerationOrdinal,
            GalleryOrderTimestampUtc = normalizedState.GalleryOrderTimestampUtc,
            ThumbnailPath = normalizedState.ThumbnailPath,
            FailureCode = normalizedState.FailureCode,
            RequestSettings = normalizedState.RequestSettings,
            References = normalizedState.References,
            ChatId = normalizedState.ChatId,
            ChatReferenceHashes = normalizedState.ChatReferenceHashes,
            ChatHistory = normalizedState.ChatHistory,
            ChatGroup = normalizedState.ChatGroup,
            ChatResult = normalizedState.ChatResult,
            IsFavorite = normalizedState.IsFavorite
        };

        return viewModel;
    }

    public GalleryItemState CreateState()
    {
        return GalleryItemStateMapper.FromSource(this);
    }

    internal GenerationItemViewModel CreateSibling(int generationOrdinal)
    {
        GenerationStartSnapshot start = new(ModelId, ModelDisplayName, Prompt, AspectRatio, Resolution,
            1, AttachedImagesCount, CreatedAtUtc, RequestSettings)
        {
            References = References,
            ChatGroup = ChatGroup
        };
        GenerationItemViewModel sibling = CreatePlaceholder(start, CorrelationId ?? Id, generationOrdinal,
            GalleryOrderTimestampUtc ?? CreatedAtUtc, _statusDescriptorRegistry, _textProvider);
        sibling.ChatHistory = ChatHistory;
        sibling.IsFavorite = IsFavorite;

        return sibling;
    }

    internal void ReplaceChatHistory(GenerationChatHistory history)
    {
        ChatHistory = history;
        ChatId = history.Id;
        ChatReferenceHashes = history.ReferenceHashes;
    }

    public void UpdateFromResult(
        GenerationItemDto item,
        string? imagePath,
        string? thumbnailPath,
        GenerationChatResult? chatResult = null)
    {
        ArgumentNullException.ThrowIfNull(item);

        ChatResult = chatResult;
        ApplyResultMetadata(item);
        ImagePath = imagePath;
        ThumbnailPath = thumbnailPath;
        CorrelationId = null;
        GenerationOrdinal = null;

        UpdateChatHistory(chatResult);
        RefreshComputedState();
    }

    public void MarkFailed(string failureCode, GenerationChatResult? chatResult = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureCode);

        FailureCode = GenerationFailureCodeResolver.Normalize(failureCode);

        if (chatResult is not null)
        {
            ChatResult = chatResult;
        }

        StatusKind = GenerationItemStatus.Failed;
        ImagePath = null;
        ThumbnailPath = null;
        UpdateChatHistory(chatResult);
        RefreshComputedState();
    }

    public void RefreshElapsedText(DateTime utcNow)
    {
        DateTime createdAtUtc = CreatedAtUtc;

        if (utcNow < createdAtUtc)
        {
            utcNow = createdAtUtc;
        }

        TimeSpan elapsed = utcNow - createdAtUtc;

        int totalSeconds = Math.Max(1, (int)elapsed.TotalSeconds);

        if (totalSeconds < 60)
        {
            ElapsedText = FormatElapsed(
                totalSeconds,
                CommonLocalizationKeys.TimeUnits.SecondShort);

            return;
        }

        int totalMinutes = Math.Max(1, (int)elapsed.TotalMinutes);

        if (totalMinutes < 60)
        {
            ElapsedText = FormatElapsed(
                totalMinutes,
                CommonLocalizationKeys.TimeUnits.MinuteShort);

            return;
        }

        int totalHours = Math.Max(1, (int)elapsed.TotalHours);

        if (totalHours < 24)
        {
            ElapsedText = FormatElapsed(
                totalHours,
                CommonLocalizationKeys.TimeUnits.HourShort);

            return;
        }

        int fullMonths = (utcNow.Year - createdAtUtc.Year) * 12 + utcNow.Month - createdAtUtc.Month;

        if (createdAtUtc.AddMonths(fullMonths) > utcNow)
        {
            fullMonths--;
        }

        if (fullMonths < 1)
        {
            int totalDays = Math.Max(1, (int)elapsed.TotalDays);
            ElapsedText = FormatElapsed(
                totalDays,
                CommonLocalizationKeys.TimeUnits.DayShort);

            return;
        }

        if (fullMonths < 12)
        {
            ElapsedText = FormatElapsed(
                fullMonths,
                CommonLocalizationKeys.TimeUnits.MonthShort);

            return;
        }

        int fullYears = fullMonths / 12;
        ElapsedText = FormatElapsed(
            fullYears,
            CommonLocalizationKeys.TimeUnits.YearShort);
    }

    public void RefreshLocalization(DateTime utcNow)
    {
        RefreshElapsedText(utcNow);
        RefreshComputedState();
    }

    public void RebaseDataRootPaths(
        string sourceRootDirectory,
        string destinationRootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationRootDirectory);

        ImagePath = DataRootPathRebaser.RebaseOrOriginal(
            ImagePath,
            sourceRootDirectory,
            destinationRootDirectory);
        ThumbnailPath = DataRootPathRebaser.RebaseOrOriginal(
            ThumbnailPath,
            sourceRootDirectory,
            destinationRootDirectory);
        RefreshComputedState();
    }

    internal GenerationChatHistory BuildChatHistory(GenerationReference? image)
    {
        if (ChatHistory is { IncludesCardTurn: true } complete)
        {
            return complete.ForCard(GenerationChatIdentity.GetConversationId(this), GenerationChatIdentity.GetResponseId(this));
        }

        GenerationChatMessage prompt = new(false, Prompt, CreatedAtUtc, References ?? Array.Empty<GenerationReference>());
        GenerationChatMessage reply = new(true, ChatResult?.Text ?? string.Empty,
            CompletedAtUtc ?? CreatedAtUtc, ChatResult?.Images ?? (image is null ? Array.Empty<GenerationReference>() : new GenerationReference[] { image }),
            IsFailed, ChatResult?.ImageGeneration)
        {
            SourceCardId = GenerationChatIdentity.GetConversationId(this),
            ResponseId = GenerationChatIdentity.GetResponseId(this),
            ToolEvents = ChatResult?.ToolEvents,
            Skill = ChatResult?.Skill
        };

        return ChatHistory is { } prefix
            ? prefix.AppendTurn(prompt, reply)
            : new GenerationChatHistory(new GenerationChatMessage[] { prompt, reply }, includesCardTurn: true);
    }

    internal GenerationItemViewModel CreateHistoryPreview(
        Guid id, GenerationChatMessage prompt, GenerationChatMessage reply, string? imagePath)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(reply);
        GenerationItemDto item = new(id, ModelId, ModelDisplayName, prompt.Text, AspectRatio, Resolution,
            prompt.CreatedAtUtc, reply.Failed ? GenerationItemStatus.Failed : GenerationItemStatus.Generated,
            imagePath, CompletedAtUtc: reply.CreatedAtUtc);

        return new GenerationItemViewModel(item, prompt.Images.Count, imagePath, _statusDescriptorRegistry, _textProvider)
        {
            ThumbnailPath = imagePath,
            ChatResult = new GenerationChatResult(reply.Text, reply.Images.FirstOrDefault())
            {
                IsTextReply = reply.Images.Count == 0 && !reply.Failed,
                ImageGeneration = reply.ImageGeneration,
                ToolEvents = reply.ToolEvents,
                Skill = reply.Skill
            }
        };
    }

    internal void SetGalleryOrderTimestamp(DateTime galleryOrderTimestampUtc)
    {
        GalleryOrderTimestampUtc = galleryOrderTimestampUtc;
    }

    internal void UpdateTextReply(string text)
    {
        if (ChatResult is { IsTextReply: true } reply && reply.Text != text)
        {
            ChatResult = reply with { Text = text };
            OnPropertyChanged(nameof(TextReplyPreview));
        }
    }

    private void UpdateChatHistory(GenerationChatResult? result)
    {
        if (SupportsChat && result is not null)
        {
            ChatHistory = BuildChatHistory(result.Image);
            ChatId = ChatHistory.Id;
            ChatReferenceHashes = ChatHistory.ReferenceHashes;
        }
    }

    private string FormatElapsed(int value, string unitKey)
    {
        return string.Concat(
            value.ToString(CultureInfo.CurrentCulture),
            _textProvider.Get(unitKey));
    }

    private void ApplyResultMetadata(GenerationItemDto item)
    {
        Id = item.Id;
        ModelId = item.ModelId;
        ModelDisplayName = item.ModelDisplayName;
        Prompt = item.Prompt;
        Resolution = item.Resolution;
        AspectRatio = item.AspectRatio;
        CompletedAtUtc = item.CompletedAtUtc;
        GenerationDuration = item.GenerationDuration;
        Price = item.Price;
        Usage = item.Usage;
        FailureCode = item.Status == GenerationItemStatus.Failed
            ? GenerationClientFailureCodes.Unknown
            : null;
        StatusKind = item.Status;
    }

    private void RefreshComputedState()
    {
        OnPropertyChanged(nameof(DisplayImagePath));
        OnPropertyChanged(nameof(DisplayThumbnailPath));
        OnPropertyChanged(nameof(HasDisplayImagePath));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsGenerated));
        OnPropertyChanged(nameof(IsGenerating));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(ShowsGeneratedImage));
        OnPropertyChanged(nameof(ShowsGenerationProgress));
        OnPropertyChanged(nameof(ShowsEmptyPreview));
        OnPropertyChanged(nameof(TextReplyPreview));
    }
}
