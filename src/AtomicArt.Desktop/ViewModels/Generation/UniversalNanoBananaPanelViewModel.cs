using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Models;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Services.Generation.State;
using AtomicArt.Desktop.Services.Localization;
using AtomicArt.Desktop.Services.State;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed partial class UniversalNanoBananaPanelViewModel :
    ObservableObject,
    IModelPanelViewModel,
    IGenerationPromptTarget,
    IGenerationPanelPresetTarget,
    IAppStateGenerationPanelRestoreTarget,
    IAppStateGenerationPanelFlushTarget,
    IRecipient<LocalizationChangedMessage>,
    IDisposable
{
    public IReadOnlyList<ImageModelOption> AvailableModels { get; private set; } = [];
    public IReadOnlyList<GenerationModelChoice> ModelChoices { get; private set; } = [];
    public string ModelDescription => SelectedModelChoice?.Label.Description is { } description
        ? $"{description}{Environment.NewLine}{_textProvider.Get(ToolTipLocalizationKeys.Generation.CodexImage)}"
        : _textProvider.Get(ToolTipLocalizationKeys.Generation.Model);
    public ReadOnlyObservableCollection<GenerationOptionViewModel> AspectRatioOptions { get; }
    public IReadOnlyList<string> AspectRatios => ImageOptionsModel?.AspectRatios ?? [];
    public IReadOnlyList<string> Resolutions => ImageOptionsModel?.Resolutions ?? [];
    public IReadOnlyList<int> GenerationCounts => SelectedModel?.GenerationCounts ?? [];
    public double MinimumTemperature => SelectedModel?.Temperature.Minimum ?? 0d;
    public double MaximumTemperature => SelectedModel?.Temperature.Maximum ?? 0d;
    public double DefaultTemperature => SelectedModel?.Temperature.Default ?? 0d;
    public double TemperatureStep => SelectedModel?.Temperature.Step ?? 1d;
    public string TemperatureText => GenerationParameterText.FormatTemperature(Temperature, _textProvider);
    public bool SupportsTemperature => (SelectedModel?.SupportsTemperature ?? true)
        && !UsesGptImageQuality;
    public IReadOnlyList<GenerationOptionViewModel> QualityLevels { get; private set; } = [];
    public bool SupportsQuality => QualityLevels.Count > 0;
    public IReadOnlyList<GenerationOptionViewModel> ComplexityLevels { get; private set; } =
        Array.Empty<GenerationOptionViewModel>();
    public bool SupportsComplexity => ComplexityLevels.Count > 0;
    public bool UsesGptImageQuality => ImageOptionsModel is { Provider: GenerationProviderIds.OpenRouter or GenerationProviderIds.OpenAI } model
        && GenerationProviderModelIds.IsGptImageModel(model.ProviderModelId);
    public bool SupportsGenerationOptions => IsLocalCodexSelected || SupportsTemperature || SupportsThinkingLevel
        || SupportsQuality || SupportsComplexity || AdditionalOptions.Count > 0;
    public IReadOnlyList<GenerationModelThinkingLevelMetadataDto> ThinkingLevels =>
        SelectedModel?.Thinking?.Levels ?? [];
    public bool SupportsThinkingLevel => SelectedModel?.Thinking is not null;
    public ReferenceEditorViewModel ReferenceEditor { get; }
    public ReadOnlyObservableCollection<AttachedImageViewModel> AttachedImages => _attachmentsViewModel.AttachedImages;
    public NanoBanana2QuoteViewModel Quote { get; }
    public string PanelId => GenerationPanelIds.NanoBanana;
    public string ModelId => SelectedModel?.Id ?? string.Empty;
    public string DisplayName => SelectedModel?.DisplayName ?? string.Empty;
    public int MaxAttachedImageBytes => SelectedModel?.MaxAttachedImageBytes ?? 0;
    public int AttachmentInputByteLimit => SelectedModel is null
        ? 0
        : (int)Math.Min(int.MaxValue, SelectedModel.MaxTotalAttachedImageBytes);
    public bool IsAttachmentLimitReached => SelectedModel is not null
        && AttachedImages.Count >= SelectedModel.MaxAttachedImages;
    public string AttachmentCounterText => _textFormatter.FormatAttachmentCounterText(
        AttachedImages.Count,
        SelectedModel?.MaxAttachedImages ?? 0);
    public string GenerateButtonText => RequiresChatBranchSelection
        ? _textProvider.Get(GenerationChatLocalizationKeys.ChooseBranch)
        : Quote.GenerateButtonText;
    public double PromptTextSize => _promptTextSizeController.CurrentTextSize;
    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsAttaching => _attachmentsViewModel.HasPendingAttachments;
    public bool IsLocalCodexSelected => LocalCodexImageModel.Matches(SelectedModel?.Id);
    public bool HasLoadedCatalog => SelectedModel is not null
        && (IsLocalCodexSelected || (_imageModelOptionCatalog.IsLoaded && !IsCatalogLoading));
    public ImageModelOption? SelectedModel
    {
        get => SelectedModelChoice?.Model;
        set => SelectModel(value);
    }
    public GenerationModelChoice? SelectedModelChoice
    {
        get => _selectedModelChoice;
        set
        {
            if (value is null && ModelChoices.Count > 0)
            {
                return;
            }

            if (SetProperty(ref _selectedModelChoice, value))
            {
                OnPropertyChanged(nameof(SelectedModel));
                OnSelectedModelChanged(value?.Model);
            }
        }
    }
    public GenerationOptionViewModel? SelectedAspectRatioOption
    {
        get => _selectedAspectRatioOption;
        set
        {
            if (SetProperty(ref _selectedAspectRatioOption, value)
                && !_isSynchronizingAspectRatioOption
                && value is not null)
            {
                SelectedAspectRatio = value.Value;
            }
        }
    }

    public event EventHandler<PropertyChangedEventArgs>? SelectionValueReset;

    public event EventHandler? PresetAvailabilityChanged;

    private const string SelectedModelNotInitializedMessage =
        "Selected model is not initialized.";

    private GenerationModelParameterMetadataDto? QualityParameter =>
        FindParameter(GenerationParameterNames.Quality);
    private GenerationModelParameterMetadataDto? ComplexityParameter =>
        FindParameter(GenerationParameterNames.Complexity);
    private bool CanSubmitGeneration => HasLoadedCatalog
        && !IsAttaching
        && (!IsLocalCodexSelected || _codexModelLoad is null)
        && Chat?.IsLoading != true
        && (Chat?.IsExpanded != true || Chat.CanSubmit);
    private bool CanRunCommand => CanSubmitGeneration && !RequiresChatBranchSelection
        && !string.IsNullOrWhiteSpace(Prompt);
    private bool CanAddVariants => CanSubmitGeneration && RequiresChatBranchSelection && Chat?.RepeatPrompt is not null;
    private bool CanLoadModelCatalog => !IsLoading && !IsCatalogLoading && !_imageModelOptionCatalog.IsLoaded;
    private bool CanPickImage => !IsLoading
                                 && HasLoadedCatalog
                                 && !IsAttachmentLimitReached;

    private static readonly string[] DescendingQualityLevels = ["Max", "Xhigh", "High", "Medium", "Low"];

    private readonly IGenerationModelCatalogApiClient _generationModelCatalogApiClient;
    private readonly IImageModelOptionCatalog _imageModelOptionCatalog;
    private readonly IApiEndpointService _apiEndpointService;
    private readonly IUiThreadDispatcher _uiThreadDispatcher;
    private readonly IFilePickerService _filePickerService;
    private readonly ProviderCredentialResolver _providerCredentialResolver;
    private readonly UniversalNanoBananaPanelModelScope _modelScope;
    private readonly NanoBanana2AttachmentsViewModel _attachmentsViewModel;
    private readonly INanoBanana2GenerationRunner _generationRunner;
    private readonly IGenerationPanelStateService _generationPanelStateService;
    private readonly IImageViewerService _imageViewerService;
    private readonly IPromptTextSizeController _promptTextSizeController;
    private readonly IViewModelErrorHandler _errorHandler;
    private readonly ILocalizationTextProvider _textProvider;
    private readonly NanoBanana2PanelTextFormatter _textFormatter;
    private readonly CancellationTokenSource _disposeCancellationSource = new();
    private readonly ObservableCollection<GenerationOptionViewModel> _aspectRatioOptions = [];
    private readonly TimeSpan _promptStateSaveDelay;
    private string? _rememberedThinkingLevelValue;
    private GenerationModelChoice? _selectedModelChoice;
    private GenerationOptionViewModel? _selectedAspectRatioOption;
    private CancellationTokenSource? _promptStateSaveCancellation;
    private CancellationTokenSource? _catalogReloadCancellation;
    private long _catalogLoadOperationId;
    private bool _acceptApiEndpointChanges;
    private bool _isDisposed;
    private bool _suppressPricePreviewRefresh;
    private bool _suppressPanelStateSave;
    private bool _suppressSelectionValueResetNotifications;
    private bool _hasRestoredPanelState;
    private bool _hasTemperatureValue;
    private bool _isSynchronizingAspectRatioOption;
    private string? _localizedErrorKey;
    [ObservableProperty]
    private string _selectedAspectRatio = string.Empty;
    [ObservableProperty]
    private string _selectedResolution = string.Empty;
    [ObservableProperty]
    private int _generationCount;
    [ObservableProperty]
    private double _temperature;
    [ObservableProperty]
    private string _selectedQuality = GenerationParameterText.AutomaticValue;
    [ObservableProperty]
    private GenerationOptionViewModel? _selectedQualityOption;
    [ObservableProperty]
    private string? _selectedComplexity;
    [ObservableProperty]
    private GenerationOptionViewModel? _selectedComplexityOption;
    [ObservableProperty]
    private GenerationModelThinkingLevelMetadataDto? _selectedThinkingLevel;
    [ObservableProperty]
    private string _prompt = string.Empty;
    [ObservableProperty]
    private bool _isLoading;
    [ObservableProperty]
    private bool _isCatalogLoading;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    private string? _errorMessage;

    public UniversalNanoBananaPanelViewModel(
        IFilePickerService filePickerService,
        ProviderCredentialResolver providerCredentialResolver,
        IGenerationModelCatalogApiClient generationModelCatalogApiClient,
        IImageModelOptionCatalog imageModelOptionCatalog,
        IApiEndpointService apiEndpointService,
        IUiThreadDispatcher uiThreadDispatcher,
        UniversalNanoBananaPanelModelScope modelScope,
        NanoBanana2AttachmentsViewModel attachmentsViewModel,
        INanoBanana2GenerationRunner generationRunner,
        IGenerationPanelStateService generationPanelStateService,
        IImageViewerService imageViewerService,
        IPromptTextSizeController promptTextSizeController,
        NanoBanana2QuoteViewModel quote,
        IMessenger messenger,
        IViewModelErrorHandler errorHandler,
        ILocalizationTextProvider textProvider,
        NanoBanana2PanelTextFormatter textFormatter,
        StateWritePolicy stateWritePolicy,
        LocalCodexAppServer? codexAppServer = null,
        LocalCodexSettings? codexSettings = null)
    {
        ArgumentNullException.ThrowIfNull(filePickerService);
        ArgumentNullException.ThrowIfNull(providerCredentialResolver);
        ArgumentNullException.ThrowIfNull(generationModelCatalogApiClient);
        ArgumentNullException.ThrowIfNull(imageModelOptionCatalog);
        ArgumentNullException.ThrowIfNull(apiEndpointService);
        ArgumentNullException.ThrowIfNull(uiThreadDispatcher);
        ArgumentNullException.ThrowIfNull(modelScope);
        ArgumentNullException.ThrowIfNull(attachmentsViewModel);
        ArgumentNullException.ThrowIfNull(generationRunner);
        ArgumentNullException.ThrowIfNull(generationPanelStateService);
        ArgumentNullException.ThrowIfNull(imageViewerService);
        ArgumentNullException.ThrowIfNull(promptTextSizeController);
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(messenger);
        ArgumentNullException.ThrowIfNull(errorHandler);
        ArgumentNullException.ThrowIfNull(textProvider);
        ArgumentNullException.ThrowIfNull(textFormatter);
        ArgumentNullException.ThrowIfNull(stateWritePolicy);

        _generationModelCatalogApiClient = generationModelCatalogApiClient;
        _imageModelOptionCatalog = imageModelOptionCatalog;
        _apiEndpointService = apiEndpointService;
        _uiThreadDispatcher = uiThreadDispatcher;
        AspectRatioOptions =
            new ReadOnlyObservableCollection<GenerationOptionViewModel>(
                _aspectRatioOptions);
        Quote = quote;
        _filePickerService = filePickerService;
        _providerCredentialResolver = providerCredentialResolver;
        _codexAppServer = codexAppServer;
        _codexSettings = codexSettings;

        if (_codexSettings is not null)
        {
            _codexSettings.ConnectionChanged += OnCodexConnectionChanged;
        }

        _modelScope = modelScope;
        _attachmentsViewModel = attachmentsViewModel;
        _generationRunner = generationRunner;
        _generationPanelStateService = generationPanelStateService;
        _imageViewerService = imageViewerService;
        _promptTextSizeController = promptTextSizeController;
        _errorHandler = errorHandler;
        _textProvider = textProvider;
        ReferenceEditor = new ReferenceEditorViewModel(errorHandler, textProvider);
        _textFormatter = textFormatter;
        _promptStateSaveDelay = stateWritePolicy.DeferredWriteDelay;
        Quote.PropertyChanged += OnQuoteChanged;
        _attachmentsViewModel.AttachmentStateChanged += OnAttachmentStateChanged;
        _modelScope.VisibleModelsChanged += OnVisibleModelsChanged;
        _modelScope.LocalCodexAvailabilityChanged += OnLocalCodexAvailabilityChanged;
        _apiEndpointService.BaseAddressChanged += OnApiBaseAddressChanged;
        _promptTextSizeController.TextSizeChanged += OnPromptTextSizeChanged;
        messenger.Register<LocalizationChangedMessage>(this);
        ApplyCatalogSnapshot(imageModelOptionCatalog.GetModels());
    }

    public bool SupportsModel(string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);

        return FindAvailableModelOrDefault(modelId) is not null;
    }

    public bool CanApplyPreset(GenerationPanelPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        return SupportsModel(preset.ModelId);
    }

    public async Task<bool> TryApplyPresetAsync(GenerationPanelPreset preset, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(preset);

        ImageModelOption? model = FindAvailableModelOrDefault(preset.ModelId);

        if (model is null)
        {
            return false;
        }

        if (preset.References is not null && !await _attachmentsViewModel.TryReplaceAsync(
            PanelId, model, preset.References, ct))
        {
            return false;
        }

        bool wasPanelStateSaveSuppressed = _suppressPanelStateSave;
        bool wasPricePreviewRefreshSuppressed = _suppressPricePreviewRefresh;
        bool wasSelectionValueResetNotificationsSuppressed = _suppressSelectionValueResetNotifications;
        _suppressPanelStateSave = true;
        _suppressPricePreviewRefresh = true;
        _suppressSelectionValueResetNotifications = true;

        try
        {
            GenerationRequestSettings? settings = preset.RequestSettings;
            SelectModel(model, settings?.GetString(LocalCodexTurnOptions.ImageSourceParameter));

            if (IsLocalCodexSelected)
            {
                ApplyCodexPreset(settings);
            }

            ImageModelOption imageModel = ImageOptionsModel ?? model;
            ApplyCompatibleImageSize(
                imageModel,
                settings?.GetString(GenerationParameterNames.AspectRatio) ?? preset.AspectRatio,
                settings?.GetString(GenerationParameterNames.Resolution) ?? preset.Resolution);

            if (settings is not null && (!IsLocalCodexSelected || IsCodexApi))
            {
                ApplyPresetParameters(imageModel, settings);
            }

            if (preset.Prompt is { } prompt)
            {
                Prompt = prompt;
            }
        }
        finally
        {
            _suppressPanelStateSave = wasPanelStateSaveSuppressed;
            _suppressPricePreviewRefresh = wasPricePreviewRefreshSuppressed;
            _suppressSelectionValueResetNotifications = wasSelectionValueResetNotificationsSuppressed;
        }

        RefreshPricePreviewUnlessSuppressed();
        await SavePanelStateAsync(nameof(TryApplyPresetAsync), ct);

        return true;
    }

    public async Task PrepareStateRestoreAsync(CancellationToken ct)
    {
        _acceptApiEndpointChanges = true;

        if (LoadModelCatalogCommand.CanExecute(null))
        {
            await LoadModelCatalogCommand.ExecuteAsync(null);
        }
    }

    public async Task RestoreStateAsync(CancellationToken ct)
    {
        if (RestorePanelStateCommand.CanExecute(null))
        {
            await RestorePanelStateCommand.ExecuteAsync(null);
        }
    }

    public async Task CommitPendingStateAsync(CancellationToken ct)
    {
        CancelPendingPromptStateSave();
        await SavePanelStateAsync(nameof(CommitPendingStateAsync), ct);
    }

    public void Receive(LocalizationChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        Quote.RefreshLocalization();
        OnPropertyChanged(nameof(TemperatureText));
        OnPropertyChanged(nameof(ModelDescription));
        OnPropertyChanged(nameof(AttachmentCounterText));

        foreach (GenerationModelParameterViewModel option in AdditionalOptions)
        {
            option.RefreshLocalization();
        }

        foreach (GenerationOptionViewModel option in AspectRatioOptions)
        {
            option.RefreshLocalization();
        }

        foreach (GenerationOptionViewModel option in QualityLevels.Concat(ComplexityLevels)
            .Concat(CodexReasoningEfforts).Concat(ModelChoices.Select(choice => choice.Label)))
        {
            option.RefreshLocalization();
        }

        if (_localizedErrorKey is not null)
        {
            ErrorMessage = _textProvider.Get(_localizedErrorKey);
        }
    }

    public void Dispose()
    {
        DisconnectChat();

        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;

        foreach (GenerationModelParameterViewModel option in AdditionalOptions)
        {
            option.PropertyChanged -= OnAdditionalOptionChanged;
        }

        ReferenceEditor.Dispose();
        Quote.PropertyChanged -= OnQuoteChanged;

        if (_codexSettings is not null)
        {
            _codexSettings.ConnectionChanged -= OnCodexConnectionChanged;
        }

        CancelCodexModelLoad();
        _attachmentsViewModel.AttachmentStateChanged -= OnAttachmentStateChanged;
        _modelScope.VisibleModelsChanged -= OnVisibleModelsChanged;
        _modelScope.LocalCodexAvailabilityChanged -= OnLocalCodexAvailabilityChanged;
        _modelScope.Dispose();
        _apiEndpointService.BaseAddressChanged -= OnApiBaseAddressChanged;
        _promptTextSizeController.TextSizeChanged -= OnPromptTextSizeChanged;
        _disposeCancellationSource.Cancel();
        CancelCatalogReload();
        CancelPendingPromptStateSave();
        _disposeCancellationSource.Dispose();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if ((e.PropertyName == nameof(IsLoading))
            || (e.PropertyName == nameof(IsCatalogLoading)))
        {
            NotifyCatalogStateChanged();
        }
    }

    private static GenerationModelThinkingLevelMetadataDto? ResolveThinkingLevelOption(
        string? value,
        ImageModelOption selectedModel)
    {
        string? resolvedValue = GenerationPanelOptionCompatibility.ResolveThinkingLevel(
            value,
            selectedModel.Thinking)
            .Value;

        if (resolvedValue is null || selectedModel.Thinking is null)
        {
            return null;
        }

        return selectedModel.Thinking.Levels.Single(level =>
                    string.Equals(level.Value, resolvedValue, StringComparison.Ordinal));
    }

    private ImageModelOption? FindAvailableModelOrDefault(string modelId)
    {
        return AvailableModels.FirstOrDefault(model =>
            string.Equals(model.Id, modelId, StringComparison.Ordinal)
            && _modelScope.SupportsModel(model));
    }

    [RelayCommand(CanExecute = nameof(CanLoadModelCatalog))]
    private async Task LoadModelCatalogAsync(CancellationToken ct)
    {
        await LoadModelCatalogCoreAsync(false, ct);
    }

    private async Task LoadModelCatalogCoreAsync(
        bool clearExistingCatalog,
        CancellationToken ct)
    {
        long endpointRevision = _apiEndpointService.Revision;
        long operationId = ++_catalogLoadOperationId;

        try
        {
            IsCatalogLoading = true;
            _imageModelOptionCatalog.SetLoading(true);
            ClearErrorMessage();

            if (clearExistingCatalog)
            {
                _imageModelOptionCatalog.Clear();
                ApplyCatalogSnapshot(_imageModelOptionCatalog.GetModels(), preserveSelection: IsLocalCodexSelected);
            }

            GenerationModelCatalogDto catalog = await _generationModelCatalogApiClient.GetCatalogAsync(ct);

            if (!IsCurrentCatalogLoad(operationId, endpointRevision))
            {
                return;
            }

            _imageModelOptionCatalog.Initialize(catalog);
            ApplyCatalogSnapshot(_imageModelOptionCatalog.GetModels(), preserveSelection: IsLocalCodexSelected);
            await RestorePanelStateCoreAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (IsCurrentCatalogLoad(operationId, endpointRevision))
            {
                ClearErrorMessage();
            }
        }
        catch (Exception ex)
        {
            if (IsCurrentCatalogLoad(operationId, endpointRevision))
            {
                _errorHandler.Log(ex, nameof(LoadModelCatalogAsync));

                if (!IsLocalCodexSelected)
                {
                    SetLocalizedErrorMessage(GenerationUiLocalizationKeys.Errors.ModelCatalogLoadFailed);
                }
            }
        }
        finally
        {
            if (IsCurrentCatalogLoad(operationId, endpointRevision))
            {
                IsCatalogLoading = false;
                _imageModelOptionCatalog.SetLoading(false);

                if (HasLoadedCatalog)
                {
                    RefreshPricePreview();
                }
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanPickImage))]
    private async Task PickImageAsync(CancellationToken ct)
    {
        await ExecuteAttachmentOperationAsync(PickImageAndAttachAsync, nameof(PickImageAsync), ct);
    }

    [RelayCommand]
    private async Task AdjustPromptTextSizeAsync(
        TextSizeAdjustment adjustment,
        CancellationToken ct)
    {
        await ExecuteOperationAsync(
            operationCt => _promptTextSizeController.AdjustAsync(adjustment, operationCt),
            nameof(AdjustPromptTextSizeAsync),
            ct);
    }

    [RelayCommand(CanExecute = nameof(CanAttachImages), AllowConcurrentExecutions = true)]
    private async Task AttachImagesAsync(
        IReadOnlyList<AttachedImageDto>? attachedImages,
        CancellationToken ct)
    {
        await ExecuteAttachmentOperationAsync(
            operationCt => AttachImagesCoreAsync(attachedImages, operationCt),
            nameof(AttachImagesAsync),
            ct);
    }

    [RelayCommand(CanExecute = nameof(CanAttachImageInputs), AllowConcurrentExecutions = true)]
    private async Task AttachImageInputsAsync(
        IReadOnlyList<ImageAttachmentInput>? inputs,
        CancellationToken ct)
    {
        await ExecuteAttachmentOperationAsync(
            operationCt => AttachImageInputsCoreAsync(inputs, operationCt),
            nameof(AttachImageInputsAsync),
            ct);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RemoveAttachmentAsync(
        AttachedImageViewModel? attachedImage,
        CancellationToken ct)
    {
        if (attachedImage is null)
        {
            return;
        }

        await ExecuteAttachmentOperationAsync(
            operationCt => _attachmentsViewModel.RemoveAttachmentAsync(PanelId, attachedImage, operationCt),
            nameof(RemoveAttachmentAsync),
            ct);
    }

    [RelayCommand]
    private async Task ResetPanelAsync(CancellationToken ct)
    {
        await ExecuteAttachmentOperationAsync(
            ResetPanelCoreAsync,
            nameof(ResetPanelAsync),
            ct);
    }

    private async Task ResetPanelCoreAsync(CancellationToken ct)
    {
        bool wasPanelStateSaveSuppressed = _suppressPanelStateSave;

        _suppressPanelStateSave = true;

        try
        {
            CancelPendingPromptStateSave();
            Prompt = string.Empty;
            await _attachmentsViewModel.ClearAsync(PanelId, ct);
        }
        finally
        {
            _suppressPanelStateSave = wasPanelStateSaveSuppressed;
        }

        await SavePanelStateAsync(nameof(ResetPanelAsync), ct);
    }

    [RelayCommand]
    private async Task ReorderAttachmentAsync(
        AttachedImageReorderRequest? request,
        CancellationToken ct)
    {
        if (request is null)
        {
            return;
        }

        await ExecuteOperationAsync(
            operationCt => ReorderAttachmentCoreAsync(request, operationCt),
            nameof(ReorderAttachmentAsync),
            ct);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenAttachmentAsync(
        AttachedImageViewModel? attachedImage,
        CancellationToken ct)
    {
        if (attachedImage is null)
        {
            return;
        }

        if (!attachedImage.IsReady)
        {
            return;
        }

        if (!AttachedImages.Contains(attachedImage))
        {
            return;
        }

        await ExecuteOperationAsync(
            operationCt => OpenAttachmentCoreAsync(attachedImage, operationCt),
            nameof(OpenAttachmentAsync),
            ct);
    }

    private IReadOnlyList<GalleryImageViewerItem> CreateAttachedImageViewerItems()
    {
        return _attachmentsViewModel
            .GetReadyAttachedImages()
            .Select(CreateAttachedImageViewerItem)
            .ToList();
    }

    private GalleryImageViewerItem CreateAttachedImageViewerItem(AttachedImageViewModel image)
    {
        return new GalleryImageViewerItem(
            image.Id,
            new GalleryAttachedImageViewerSource(PanelId, image.GetRequiredState()));
    }

    [RelayCommand]
    private async Task RestorePanelStateAsync(CancellationToken ct)
    {
        await RestorePanelStateCoreAsync(ct);
    }

    [RelayCommand]
    private async Task CommitPromptAsync(CancellationToken ct)
    {
        CancelPendingPromptStateSave();
        await SavePanelStateAsync(nameof(CommitPromptAsync), ct);
    }

    [RelayCommand(CanExecute = nameof(CanReplacePrompt))]
    private void ReplacePrompt(string? prompt)
    {
        if (prompt is null)
        {
            return;
        }

        Prompt = prompt;
    }

    private bool CanReplacePrompt(string? prompt)
    {
        return prompt is not null;
    }

    [RelayCommand]
    private void ResetTemperature()
    {
        if (SelectedModel is null)
        {
            return;
        }

        _hasTemperatureValue = true;
        Temperature = GenerationPanelOptionDefaults.GetDefaultTemperature(SelectedModel);
    }

    [RelayCommand]
    private void ResetQuality()
    {
        if (!SupportsQuality)
        {
            return;
        }

        SelectedQuality = ResolveQuality(null);
    }

    [RelayCommand]
    private void ResetThinkingLevel()
    {
        if (IsLocalCodexSelected)
        {
            ResetCodexReasoningEffort();

            return;
        }

        if (SelectedModel?.Thinking is null)
        {
            return;
        }

        SelectedThinkingLevel = ResolveThinkingLevelOption(
            SelectedModel.Thinking.Default,
            SelectedModel);
    }

    [RelayCommand(CanExecute = nameof(CanRunCommand), AllowConcurrentExecutions = true)]
    private Task GenerateAsync(CancellationToken ct)
    {
        if (RequiresChatBranchSelection)
        {
            return Task.CompletedTask;
        }

        return RunGenerationAsync(ct);
    }

    [RelayCommand(CanExecute = nameof(CanAddVariants))]
    private Task AddVariantsAsync(CancellationToken ct)
    {
        return CanAddVariants ? RunGenerationAsync(ct) : Task.CompletedTask;
    }

    private async Task RunGenerationAsync(CancellationToken ct)
    {
        try
        {
            ClearErrorMessage();
            GenerationChatViewModel? chat = Chat;
            long? conversationVersion = chat?.ConversationVersion;
            bool addingVariants = RequiresChatBranchSelection;
            NanoBanana2GenerationParameters parameters = CreateGenerationParameters();
            GenerationChatViewModel.Submission? submission = chat?.CaptureSubmission(parameters);
            await SavePanelStateAsync(nameof(GenerateAsync), ct);
            ImageModelOption selectedModel = parameters.SelectedModel;
            ProviderCredentialResolution credentialResolution = await _providerCredentialResolver
                .ResolveAsync(parameters.CodexTurnOptions?.ApiImageModel ?? selectedModel, ct);

            if (credentialResolution.MissingCredentialMessageKey is not null)
            {
                SetLocalizedErrorMessage(credentialResolution.MissingCredentialMessageKey);
                return;
            }

            string providerCredential = credentialResolution.Credential ?? string.Empty;

            if (addingVariants && submission?.Session.CanAddVariants != true)
            {
                return;
            }

            if (chat is not null && submission is not null)
            {
                await chat.SubmitAsync(submission,
                    (chatParameters, token) => _generationRunner.RunAsync(chatParameters, providerCredential, token), ct);

                if (!addingVariants && ReferenceEquals(Chat, chat) && chat.IsExpanded
                    && chat.ConversationVersion == conversationVersion && !RequiresChatBranchSelection
                    && string.Equals(Prompt, parameters.Prompt, StringComparison.Ordinal))
                {
                    Prompt = string.Empty;
                }
            }
            else
            {
                if (ReferenceEquals(Chat, chat) && chat is { IsExpanded: false } && chat.ConversationVersion == conversationVersion)
                {
                    chat.Detach();
                }

                await _generationRunner.RunAsync(parameters, providerCredential, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            HandleGenerationException(ex);
        }
    }

    private bool CanAttachImages(IReadOnlyList<AttachedImageDto>? attachedImages)
    {
        return !IsLoading && HasLoadedCatalog;
    }

    private bool CanAttachImageInputs(IReadOnlyList<ImageAttachmentInput>? inputs)
    {
        return !IsLoading && HasLoadedCatalog;
    }

    private async Task AttachImagesCoreAsync(
        IReadOnlyList<AttachedImageDto>? images,
        CancellationToken ct)
    {
        if (images?.Any(image => image is null) == true)
        {
            SetLocalizedErrorMessage(
                GenerationUiLocalizationKeys.Attachments.Failed);

            return;
        }

        IReadOnlyList<ImageAttachmentInput>? inputs = images?
                    .Select(ImageAttachmentInput.FromImage)
                    .ToList();
        await AttachImageInputsCoreAsync(inputs, ct);
    }

    private async Task AttachImageInputsCoreAsync(
        IReadOnlyList<ImageAttachmentInput>? inputs,
        CancellationToken ct)
    {
        if (SelectedModel is null)
        {
            SetLocalizedErrorMessage(
                GenerationUiLocalizationKeys.Errors.ModelCatalogLoadFailed);
            DisposeInputs(inputs);

            return;
        }

        if (IsAttachmentLimitReached)
        {
            SetLocalizedErrorMessage(
                GenerationUiLocalizationKeys.Attachments.NoSlots);
            DisposeInputs(inputs);

            return;
        }

        await _attachmentsViewModel.AttachInputsAsync(PanelId, SelectedModel, inputs, ct);
    }

    private async Task PickImageAndAttachAsync(CancellationToken ct)
    {
        IReadOnlyList<ImageAttachmentInput> inputs = await _filePickerService.PickImagesAsync(
            AttachmentInputByteLimit,
            ct);

        await AttachImageInputsCoreAsync(inputs, ct);
    }

    private async Task ReorderAttachmentCoreAsync(
        AttachedImageReorderRequest request,
        CancellationToken ct)
    {
        _attachmentsViewModel.MoveAttachment(request.AttachedImage, request.TargetIndex);
        SynchronizeEditorReference();

        await SavePanelStateAsync(nameof(ReorderAttachmentAsync), ct);
    }

    private async Task OpenAttachmentCoreAsync(
        AttachedImageViewModel attachedImage,
        CancellationToken ct)
    {
        GalleryImageViewerRequest request = new(
            new GalleryDelegateImageViewerItemsSource(CreateAttachedImageViewerItems),
            attachedImage.Id,
            AttachImagesCommand,
            AttachImageInputsCommand);

        await _imageViewerService.OpenAsync(request, ct);
    }

    private async Task ExecuteAttachmentOperationAsync(
        Func<CancellationToken, Task> operation,
        string operationName,
        CancellationToken ct)
    {
        try
        {
            await ExecuteOperationAsync(operation, operationName, ct);
        }
        finally
        {
            RefreshAttachmentState();
        }
    }

    private async Task ExecuteOperationAsync(
        Func<CancellationToken, Task> operation,
        string operationName,
        CancellationToken ct)
    {
        ClearErrorMessage();

        await ViewModelAsyncOperation.ExecuteAsync(
            _errorHandler,
            SetOperationErrorMessage,
            localizationKey => _localizedErrorKey = localizationKey,
            operation,
            operationName,
            ct);
    }

    private string ResolveQuality(string? quality)
    {
        if (!SupportsQuality)
        {
            return GenerationParameterText.NormalizeOptionValue(quality);
        }

        string[] supportedValues = QualityLevels.Select(level => level.Value).ToArray();
        string preferredDefault = UsesGptImageQuality
            ? DescendingQualityLevels.FirstOrDefault(supportedValues.Contains) ?? supportedValues[^1]
            : QualityParameter?.DefaultValue is { ValueKind: JsonValueKind.String } value
                ? GenerationParameterText.NormalizeOptionValue(value.GetString())
                : supportedValues[0];
        string defaultValue = GenerationPanelOptionCompatibility.ResolveString(
            preferredDefault, supportedValues, supportedValues[0]).Value;

        return GenerationPanelOptionCompatibility.ResolveString(
            quality,
            supportedValues,
            defaultValue).Value;
    }

    private void UpdateQualityOptions()
    {
        QualityLevels = CreateParameterOptions(QualityParameter)
            .Where(option => !UsesGptImageQuality
                || !string.Equals(
                    option.Value,
                    GenerationParameterText.AutomaticValue,
                    StringComparison.Ordinal))
            .ToArray();
        OnPropertyChanged(nameof(QualityLevels));
    }

    private GenerationModelParameterMetadataDto? FindParameter(string name)
    {
        return ImageOptionsModel?.Parameters?.FirstOrDefault(parameter => string.Equals(
            parameter.Name,
            name,
            StringComparison.Ordinal));
    }

    private IReadOnlyList<GenerationOptionViewModel> CreateParameterOptions(
        GenerationModelParameterMetadataDto? parameter)
    {
        if (parameter?.AllowedValues is not { } allowedValues)
        {
            return Array.Empty<GenerationOptionViewModel>();
        }

        return allowedValues
                    .Where(value => value.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(value.GetString()))
                    .Select(value => GenerationParameterText.NormalizeOptionValue(value.GetString()))
                    .Select(value => new GenerationOptionViewModel(
                        value,
                        GenerationParameterText.GetOptionLocalizationKey(parameter, value),
                        _textProvider))
                    .ToArray();
    }

    private void UpdateComplexityOptions()
    {
        ComplexityLevels = CreateParameterOptions(ComplexityParameter);
        OnPropertyChanged(nameof(ComplexityLevels));

        if (SupportsComplexity)
        {
            SelectedComplexity = ResolveComplexity(SelectedComplexity);
        }

        SynchronizeSelectedComplexityOption();
    }

    private string? ResolveComplexity(string? complexity)
    {
        if (!SupportsComplexity)
        {
            return complexity;
        }

        string[] supportedValues = ComplexityLevels.Select(level => level.Value).ToArray();
        string defaultValue = ComplexityParameter?.DefaultValue is { ValueKind: JsonValueKind.String } value
            ? GenerationParameterText.NormalizeOptionValue(value.GetString())
            : supportedValues[0];

        return GenerationPanelOptionCompatibility.ResolveString(
            complexity,
            supportedValues,
            defaultValue).Value;
    }

    private void SynchronizeSelectedComplexityOption()
    {
        SelectedComplexityOption = ComplexityLevels.FirstOrDefault(level => string.Equals(
            level.Value,
            SelectedComplexity,
            StringComparison.Ordinal));
    }

    [RelayCommand]
    private void ResetComplexity()
    {
        if (SupportsComplexity)
        {
            SelectedComplexity = ResolveComplexity(null);
        }
    }

    private void SynchronizeSelectedQualityOption()
    {
        SelectedQualityOption = QualityLevels.FirstOrDefault(level => string.Equals(
            level.Value,
            SelectedQuality,
            StringComparison.Ordinal));
    }

    private NanoBanana2GenerationParameters CreateGenerationParameters()
    {
        ImageModelOption selectedModel = SelectedModel
            ?? throw new InvalidOperationException(SelectedModelNotInitializedMessage);

        return new NanoBanana2GenerationParameters(
            selectedModel,
            DisplayName,
            Prompt,
            SelectedAspectRatio,
            SelectedResolution,
            Temperature,
            GenerationCount,
            _attachmentsViewModel.GetAttachedImageDtos(),
            SelectedThinkingLevel?.Value,
            SupportsQuality ? SelectedQuality.ToLowerInvariant() : null,
            SupportsTemperature,
            SupportsComplexity ? SelectedComplexity?.ToLowerInvariant() : null,
            CreateCodexTurnOptions(),
            AdditionalParameters: AdditionalOptions.Count > 0 ? GetAdditionalParameterValues() : null,
            EditLayer: ReferenceEditor.AppliedLayer);
    }

    private void SynchronizeEditorReference()
    {
        AttachedImageViewModel? first = ImageOptionsModel?.Provider == GenerationProviderIds.OpenAI
            ? AttachedImages.FirstOrDefault()
            : null;
        ReferenceEditor.SetReference(first is { IsReady: true } ? first : null);
    }

    private void RefreshAttachmentState()
    {
        SynchronizeEditorReference();
        OnPropertyChanged(nameof(AttachmentCounterText));
        OnPropertyChanged(nameof(IsAttachmentLimitReached));
        PickImageCommand.NotifyCanExecuteChanged();
        AttachImagesCommand.NotifyCanExecuteChanged();
        AttachImageInputsCommand.NotifyCanExecuteChanged();
        RefreshPricePreview();
    }

    private void ClearErrorMessage()
    {
        _localizedErrorKey = null;
        ErrorMessage = null;
    }

    private void SetLocalizedErrorMessage(string localizationKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localizationKey);

        _localizedErrorKey = localizationKey;
        ErrorMessage = _textProvider.Get(localizationKey);
    }

    private void SetOperationErrorMessage(string? errorMessage)
    {
        ErrorMessage = errorMessage;
    }

    private void RefreshPricePreview()
    {
        if (!CanRefreshPricePreview() || SelectedModel is null)
        {
            return;
        }

        try
        {
            Quote.Refresh(SelectedModel.Pricing, Prompt, SelectedResolution, GenerationCount, AttachedImages.Count);
        }
        catch (Exception ex)
        {
            _errorHandler.Log(ex, nameof(RefreshPricePreview));
        }
    }

    private void RefreshPricePreviewUnlessSuppressed()
    {
        if (_suppressPricePreviewRefresh)
        {
            return;
        }

        RefreshPricePreview();
    }

    private bool CanRefreshPricePreview()
    {
        return HasLoadedCatalog
            && !string.IsNullOrWhiteSpace(SelectedAspectRatio)
            && !string.IsNullOrWhiteSpace(SelectedResolution)
            && GenerationCount > 0;
    }

    private bool IsCurrentCatalogLoad(long operationId, long endpointRevision)
    {
        return operationId == _catalogLoadOperationId
            && endpointRevision == _apiEndpointService.Revision;
    }

    private async Task DispatchCatalogReloadAsync()
    {
        await ViewModelUiDispatch.RunAsync(
            _uiThreadDispatcher,
            ReloadCatalogAsync,
            _disposeCancellationSource.Token,
            _errorHandler,
            nameof(DispatchCatalogReloadAsync));
    }

    private async Task ReloadCatalogAsync()
    {
        LoadModelCatalogCommand.Cancel();
        CancelCatalogReload();

        CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            _disposeCancellationSource.Token);
        _catalogReloadCancellation = cancellation;

        try
        {
            await LoadModelCatalogCoreAsync(true, cancellation.Token);
        }
        finally
        {
            if (ReferenceEquals(_catalogReloadCancellation, cancellation))
            {
                _catalogReloadCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private void CancelCatalogReload()
    {
        _catalogReloadCancellation?.Cancel();
    }

    private void HandleGenerationException(Exception exception)
    {
        _errorHandler.Log(exception, nameof(GenerateAsync));
        SetLocalizedErrorMessage(_errorHandler.GetUserMessageKey(exception));
    }

    private void ApplyCatalogSnapshot(IReadOnlyList<ImageModelOption> models, bool preserveSelection = false)
    {
        ArgumentNullException.ThrowIfNull(models);

        string? selectedModelId = preserveSelection ? SelectedModel?.Id : null;
        string? selectedApiId = preserveSelection ? CodexApiImageModel?.Id : null;
        AvailableModels = models.Where(_modelScope.SupportsModel).ToArray();
        ModelChoices = CreateModelChoices();
        OnPropertyChanged(nameof(AvailableModels));
        OnPropertyChanged(nameof(ModelChoices));

        bool wasPanelStateSaveSuppressed = _suppressPanelStateSave;
        bool wasSelectionValueResetNotificationsSuppressed = _suppressSelectionValueResetNotifications;
        _suppressPanelStateSave = true;
        _suppressSelectionValueResetNotifications = true;

        try
        {
            ImageModelOption? model = AvailableModels.Count > 0
                ? AvailableModels.FirstOrDefault(option => option.Id == selectedModelId)
                    ?? GenerationPanelOptionDefaults.GetDefaultModel(AvailableModels)
                : null;
            SelectModel(model, selectedApiId);
        }
        finally
        {
            _suppressPanelStateSave = wasPanelStateSaveSuppressed;
            _suppressSelectionValueResetNotifications = wasSelectionValueResetNotificationsSuppressed;
        }

        if (SelectedModel is not null)
        {
            ClearErrorMessage();
        }

        NotifyCatalogStateChanged();
    }

    private async Task RestorePanelStateCoreAsync(CancellationToken ct)
    {
        if (_hasRestoredPanelState || !CanRestorePanelState())
        {
            return;
        }

        try
        {
            GenerationPanelState state = await _generationPanelStateService.LoadAsync(PanelId, ct);
            await ApplyPanelStateAsync(state, ct);
            _hasRestoredPanelState = true;
            RestorePanelStateCommand.NotifyCanExecuteChanged();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _errorHandler.Log(ex, nameof(RestorePanelStateCoreAsync));
            SetLocalizedErrorMessage(_errorHandler.GetUserMessageKey(ex));
        }
    }

    private bool CanRestorePanelState()
    {
        return SelectedModel is not null && (_imageModelOptionCatalog.IsLoaded || IsLocalCodexSelected);
    }

    private async Task ApplyPanelStateAsync(GenerationPanelState state, CancellationToken ct)
    {
        ImageModelOption? selectedModel = AvailableModels.FirstOrDefault(model =>
            string.Equals(model.Id, state.SelectedModelId, StringComparison.Ordinal));

        if (selectedModel is null)
        {
            return;
        }

        bool wasPanelStateSaveSuppressed = _suppressPanelStateSave;
        bool wasPricePreviewRefreshSuppressed = _suppressPricePreviewRefresh;
        bool wasSelectionValueResetNotificationsSuppressed = _suppressSelectionValueResetNotifications;
        _suppressPanelStateSave = true;
        _suppressPricePreviewRefresh = true;
        _suppressSelectionValueResetNotifications = true;

        try
        {
            _rememberedThinkingLevelValue = state.ThinkingLevel;
            RestoreCodexSelection(state.CodexTextModelId, state.CodexReasoningEffort);
            SelectModel(selectedModel, state.CodexImageModelId);
            SelectedQuality = ResolveQuality(state.Quality);
            SelectedComplexity = ResolveComplexity(state.Complexity);
            ApplyAdditionalParameterValues(state.AdditionalParameters);
            ApplyCompatibleImageSize(ImageOptionsModel ?? selectedModel, state.AspectRatio, state.Resolution);
            Temperature = GenerationPanelOptionCompatibility.ResolveTemperature(
                state.Temperature,
                selectedModel.Temperature)
                .Value;
            _hasTemperatureValue = true;
            SelectedThinkingLevel = ResolveThinkingLevelOption(
                state.ThinkingLevel,
                selectedModel);
            GenerationCount = GenerationPanelOptionCompatibility.ResolveGenerationCount(
                state.GenerationCount,
                selectedModel)
                .Value;
            Prompt = state.Prompt;
            await _attachmentsViewModel.RestoreAsync(PanelId, selectedModel, state.Attachments, ct);
        }
        finally
        {
            _suppressPanelStateSave = wasPanelStateSaveSuppressed;
            _suppressPricePreviewRefresh = wasPricePreviewRefreshSuppressed;
            _suppressSelectionValueResetNotifications = wasSelectionValueResetNotificationsSuppressed;
        }

        RefreshAttachmentState();
        RefreshPricePreview();
    }

    private void SchedulePanelStateSave(string operationName)
    {
        if (_suppressPanelStateSave || !HasLoadedCatalog)
        {
            return;
        }

        _ = SavePanelStateAsync(operationName, CancellationToken.None);
    }

    private void SchedulePromptStateSave()
    {
        if (_suppressPanelStateSave || !HasLoadedCatalog)
        {
            return;
        }

        CancelPendingPromptStateSave();

        CancellationTokenSource cancellation = new();
        _promptStateSaveCancellation = cancellation;
        _ = SavePromptStateAfterDelayAsync(cancellation);
    }

    private async Task SavePromptStateAfterDelayAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(_promptStateSaveDelay, cancellation.Token);

            if (!ReferenceEquals(_promptStateSaveCancellation, cancellation))
            {
                return;
            }

            await SavePanelStateAsync(nameof(SavePromptStateAfterDelayAsync), cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_promptStateSaveCancellation, cancellation))
            {
                _promptStateSaveCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private void CancelPendingPromptStateSave()
    {
        CancellationTokenSource? cancellation = _promptStateSaveCancellation;

        if (cancellation is null)
        {
            return;
        }

        _promptStateSaveCancellation = null;
        cancellation.Cancel();
    }

    private async Task SavePanelStateAsync(string operationName, CancellationToken ct)
    {
        if (_suppressPanelStateSave || !HasLoadedCatalog)
        {
            return;
        }

        try
        {
            await _generationPanelStateService.SaveAsync(
                PanelId,
                CreatePanelStateSnapshot(),
                ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _errorHandler.Log(ex, operationName);
        }
    }

    private GenerationPanelState CreatePanelStateSnapshot()
    {
        return new GenerationPanelState
        {
            PanelId = PanelId,
            SelectedModelId = SelectedModel?.Id ?? string.Empty,
            AspectRatio = SelectedAspectRatio,
            Resolution = SelectedResolution,
            Temperature = SupportsTemperature ? Temperature : null,
            Quality = SelectedQuality.ToLowerInvariant(),
            Complexity = SelectedComplexity?.ToLowerInvariant(),
            AdditionalParameters = AdditionalOptions.Count > 0 ? GetAdditionalParameterValues() : null,
            ThinkingLevel = SelectedThinkingLevel?.Value
                ?? _rememberedThinkingLevelValue,
            CodexTextModelId = _savedCodexModelId,
            CodexReasoningEffort = _savedCodexEffort,
            CodexImageModelId = CodexApiImageModel?.Id,
            GenerationCount = GenerationCount,
            Prompt = Prompt,
            Attachments = _attachmentsViewModel.GetAttachmentStates()
        };
    }

    private void ApplyCompatibleSelectionValues(
        ImageModelOption selectedModel,
        string previousAspectRatio,
        string previousResolution,
        double? previousTemperature,
        string? previousThinkingLevel,
        int previousGenerationCount)
    {
        (bool aspectRatioWasReset, bool resolutionWasReset) = ApplyCompatibleImageSize(
            selectedModel,
            previousAspectRatio,
            previousResolution);
        double temperature = GenerationPanelOptionCompatibility.ResolveTemperature(
            previousTemperature,
            selectedModel.Temperature)
            .Value;
        GenerationModelThinkingLevelMetadataDto? thinkingLevel = ResolveThinkingLevelOption(
            previousThinkingLevel,
            selectedModel);
        (int generationCount, bool generationCountWasReset) =
            GenerationPanelOptionCompatibility.ResolveGenerationCount(
                previousGenerationCount,
                selectedModel);

        Temperature = temperature;
        _hasTemperatureValue = true;
        SelectedThinkingLevel = thinkingLevel;
        GenerationCount = generationCount;

        NotifySelectionValueReset(aspectRatioWasReset, resolutionWasReset, generationCountWasReset);
    }

    private (bool AspectRatioWasReset, bool ResolutionWasReset) ApplyCompatibleImageSize(
        ImageModelOption model,
        string aspectRatio,
        string resolution)
    {
        (string selectedAspectRatio, bool aspectRatioWasReset) =
            GenerationPanelOptionCompatibility.ResolveString(
                aspectRatio,
                model.AspectRatios,
                GenerationPanelOptionDefaults.GetDefaultAspectRatio(model));
        (string selectedResolution, bool resolutionWasReset) =
            GenerationPanelOptionCompatibility.ResolveString(
                resolution,
                model.Resolutions,
                GenerationPanelOptionDefaults.GetDefaultResolution(model));

        SelectedAspectRatio = selectedAspectRatio;
        SelectedResolution = selectedResolution;

        return (aspectRatioWasReset, resolutionWasReset);
    }

    private void NotifySelectionValueReset(
        bool aspectRatioWasReset,
        bool resolutionWasReset,
        bool generationCountWasReset)
    {
        if (_suppressSelectionValueResetNotifications)
        {
            return;
        }

        if (aspectRatioWasReset)
        {
            SelectionValueReset?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(SelectedAspectRatio)));
        }

        if (resolutionWasReset)
        {
            SelectionValueReset?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(SelectedResolution)));
        }

        if (generationCountWasReset)
        {
            SelectionValueReset?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(GenerationCount)));
        }
    }

    private void ResetSelectedModelValues()
    {
        UpdateAspectRatioOptions(null);
        UpdateQualityOptions();
        UpdateComplexityOptions();
        UpdateAdditionalOptions();

        try
        {
            _suppressPricePreviewRefresh = true;
            SelectedAspectRatio = string.Empty;
            SelectedResolution = string.Empty;
            _hasTemperatureValue = false;
            Temperature = 0d;
            SelectedQuality = GenerationParameterText.AutomaticValue;
            SynchronizeSelectedQualityOption();
            SelectedComplexity = null;
            SynchronizeSelectedComplexityOption();
            _rememberedThinkingLevelValue = null;
            SelectedThinkingLevel = null;
            GenerationCount = 0;
        }
        finally
        {
            _suppressPricePreviewRefresh = false;
        }

        NotifySelectedModelMetadataChanged();
        NotifyCatalogStateChanged();
    }

    private void NotifyCatalogStateChanged()
    {
        OnPropertyChanged(nameof(HasLoadedCatalog));
        LoadModelCatalogCommand.NotifyCanExecuteChanged();
        NotifyGenerationCommandsCanExecuteChanged();
        PickImageCommand.NotifyCanExecuteChanged();
        AttachImagesCommand.NotifyCanExecuteChanged();
        AttachImageInputsCommand.NotifyCanExecuteChanged();
        PresetAvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    private void NotifySelectedModelMetadataChanged()
    {
        OnPropertyChanged(nameof(ModelId));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(IsLocalCodexSelected));
        OnPropertyChanged(nameof(IsCodexApi));
        OnPropertyChanged(nameof(ModelDescription));
        OnPropertyChanged(nameof(AspectRatios));
        OnPropertyChanged(nameof(AspectRatioOptions));
        OnPropertyChanged(nameof(Resolutions));
        OnPropertyChanged(nameof(GenerationCounts));
        OnPropertyChanged(nameof(MinimumTemperature));
        OnPropertyChanged(nameof(MaximumTemperature));
        OnPropertyChanged(nameof(DefaultTemperature));
        OnPropertyChanged(nameof(TemperatureStep));
        OnPropertyChanged(nameof(SupportsTemperature));
        OnPropertyChanged(nameof(ThinkingLevels));
        OnPropertyChanged(nameof(SupportsThinkingLevel));
        OnPropertyChanged(nameof(SupportsQuality));
        OnPropertyChanged(nameof(SupportsComplexity));
        OnPropertyChanged(nameof(UsesGptImageQuality));
        OnPropertyChanged(nameof(SupportsGenerationOptions));
        OnPropertyChanged(nameof(AttachmentCounterText));
        OnPropertyChanged(nameof(MaxAttachedImageBytes));
        OnPropertyChanged(nameof(AttachmentInputByteLimit));
        OnPropertyChanged(nameof(IsAttachmentLimitReached));
    }

    private void UpdateAspectRatioOptions(ImageModelOption? model)
    {
        _aspectRatioOptions.Clear();

        if (model is null)
        {
            SynchronizeSelectedAspectRatioOption(string.Empty);

            return;
        }

        foreach (GenerationModelOptionMetadataDto option in model.AspectRatioOptions)
        {
            _aspectRatioOptions.Add(new GenerationOptionViewModel(
                option.Value,
                option.LocalizationKey,
                _textProvider));
        }

        SynchronizeSelectedAspectRatioOption(SelectedAspectRatio);
    }

    private void SynchronizeSelectedAspectRatioOption(string value)
    {
        GenerationOptionViewModel? option = _aspectRatioOptions
            .FirstOrDefault(candidate => string.Equals(
                candidate.Value,
                value,
                StringComparison.Ordinal));
        _isSynchronizingAspectRatioOption = true;

        try
        {
            SelectedAspectRatioOption = option;
        }
        finally
        {
            _isSynchronizingAspectRatioOption = false;
        }
    }

    private void DisposeInputs(IEnumerable<ImageAttachmentInput>? inputs)
    {
        if (inputs is null)
        {
            return;
        }

        foreach (ImageAttachmentInput input in inputs)
        {
            input.Dispose();
        }
    }

    private IReadOnlyList<GenerationModelChoice> CreateModelChoices()
    {
        List<GenerationModelChoice> choices = AvailableModels.Select(CreateModelChoice).ToList();
        ImageModelOption? codex = AvailableModels.FirstOrDefault(model => LocalCodexImageModel.Matches(model.Id));
        if (codex is null)
        {
            return choices;
        }

        foreach (ImageModelOption source in AvailableModels.OrderByDescending(
            model => model.ProviderModelId == GenerationProviderModelIds.DirectGptImage26Sunburst))
        {
            if (LocalCodexImageModel.GetImageSourceKeys(source) is { } keys)
            {
                choices.Add(new GenerationModelChoice(codex, source,
                    new GenerationOptionViewModel(source.Id, keys.Label, _textProvider, keys.ToolTip)));
            }
        }

        return choices;
    }

    private GenerationModelChoice CreateModelChoice(ImageModelOption model)
    {
        return new GenerationModelChoice(
            model, null, new GenerationOptionViewModel(model.DisplayName, null, _textProvider));
    }

    private void SelectModel(ImageModelOption? model, string? apiImageModelId = null)
    {
        if (model is null)
        {
            SelectedModelChoice = null;
            return;
        }

        GenerationModelChoice? apiChoice = LocalCodexImageModel.Matches(model.Id) && apiImageModelId is not null
            ? ModelChoices.FirstOrDefault(choice => choice.ApiImageModel?.Id == apiImageModelId)
            : null;
        SelectedModelChoice = apiChoice ?? ModelChoices.FirstOrDefault(choice => choice.Model == model)
            ?? CreateModelChoice(model);
    }

    private void OnSelectedModelChanged(ImageModelOption? value)
    {
        RefreshChatState();
        if (Chat?.HasChat == true && !Chat.IsForModel(value?.Id))
        {
            Chat.Detach();
        }

        EnsureCodexModelsLoaded();
        RefreshImageOptions();
    }

    private void RefreshImageOptions()
    {
        SynchronizeEditorReference();
        if (ImageOptionsModel is not { } imageModel)
        {
            ResetSelectedModelValues();

            return;
        }

        string previousAspectRatio = SelectedAspectRatio;
        string previousResolution = SelectedResolution;
        double? previousTemperature = _hasTemperatureValue ? Temperature : null;
        string? previousThinkingLevel = SelectedThinkingLevel?.Value
            ?? _rememberedThinkingLevelValue;
        int previousGenerationCount = GenerationCount;

        UpdateAspectRatioOptions(imageModel);

        bool wasPanelStateSaveSuppressed = _suppressPanelStateSave;
        bool wasPricePreviewRefreshSuppressed = _suppressPricePreviewRefresh;

        try
        {
            _suppressPricePreviewRefresh = true;
            _suppressPanelStateSave = true;
            UpdateQualityOptions();

            if (SupportsQuality)
            {
                SelectedQuality = ResolveQuality(SelectedQuality);
            }

            SynchronizeSelectedQualityOption();
            UpdateComplexityOptions();
            UpdateAdditionalOptions();
            NotifySelectedModelMetadataChanged();

            ApplyCompatibleSelectionValues(
                imageModel,
                previousAspectRatio,
                previousResolution,
                previousTemperature,
                previousThinkingLevel,
                previousGenerationCount);
        }
        finally
        {
            _suppressPanelStateSave = wasPanelStateSaveSuppressed;
            _suppressPricePreviewRefresh = wasPricePreviewRefreshSuppressed;
        }

        PickImageCommand.NotifyCanExecuteChanged();
        AttachImagesCommand.NotifyCanExecuteChanged();
        AttachImageInputsCommand.NotifyCanExecuteChanged();
        NotifyGenerationCommandsCanExecuteChanged();
        RefreshPricePreviewUnlessSuppressed();
        SchedulePanelStateSave(nameof(RefreshImageOptions));
    }

    partial void OnSelectedAspectRatioChanged(string value)
    {
        SynchronizeSelectedAspectRatioOption(value);
        RefreshPricePreviewUnlessSuppressed();
        SchedulePanelStateSave(nameof(OnSelectedAspectRatioChanged));
    }

    partial void OnSelectedResolutionChanged(string value)
    {
        RefreshPricePreviewUnlessSuppressed();
        SchedulePanelStateSave(nameof(OnSelectedResolutionChanged));
    }

    partial void OnGenerationCountChanged(int value)
    {
        RefreshPricePreviewUnlessSuppressed();
        SchedulePanelStateSave(nameof(OnGenerationCountChanged));
    }

    partial void OnTemperatureChanged(double value)
    {
        OnPropertyChanged(nameof(TemperatureText));
        SchedulePanelStateSave(nameof(OnTemperatureChanged));
    }

    partial void OnSelectedQualityChanged(string value)
    {
        SynchronizeSelectedQualityOption();
        SchedulePanelStateSave(nameof(OnSelectedQualityChanged));
    }

    partial void OnSelectedComplexityChanged(string? value)
    {
        SynchronizeSelectedComplexityOption();
        SchedulePanelStateSave(nameof(OnSelectedComplexityChanged));
    }

    partial void OnSelectedComplexityOptionChanged(GenerationOptionViewModel? value)
    {
        if (value is not null)
        {
            SelectedComplexity = value.Value;
        }
    }

    partial void OnSelectedQualityOptionChanged(GenerationOptionViewModel? value)
    {
        if (value is not null)
        {
            SelectedQuality = value.Value;
        }
    }

    partial void OnSelectedThinkingLevelChanged(GenerationModelThinkingLevelMetadataDto? value)
    {
        if (value is not null)
        {
            _rememberedThinkingLevelValue = value.Value;
        }

        SchedulePanelStateSave(nameof(OnSelectedThinkingLevelChanged));
    }

    partial void OnPromptChanged(string value)
    {
        RefreshPricePreviewUnlessSuppressed();
        NotifyGenerationCommandsCanExecuteChanged();
        SchedulePromptStateSave();
    }

    private void OnAttachmentStateChanged(object? sender, AttachmentStateChangedEventArgs e)
    {
        _ = sender;

        OnPropertyChanged(nameof(IsAttaching));
        NotifyGenerationCommandsCanExecuteChanged();
        RefreshAttachmentState();

        if (e.Kind is AttachmentStateChangeKind.Completed or AttachmentStateChangeKind.Removed)
        {
            SchedulePanelStateSave(nameof(OnAttachmentStateChanged));
        }

        if (e.Kind != AttachmentStateChangeKind.Failed)
        {
            return;
        }

        if (e.Exception is null)
        {
            SetLocalizedErrorMessage(
                IsAttachmentLimitReached
                    ? GenerationUiLocalizationKeys.Attachments.NoSlots
                    : GenerationUiLocalizationKeys.Attachments.Failed);

            return;
        }

        _errorHandler.Log(e.Exception, nameof(AttachImageInputsAsync));
        SetLocalizedErrorMessage(_errorHandler.GetUserMessageKey(e.Exception));
    }

    private void OnApiBaseAddressChanged(object? sender, EventArgs e)
    {
        if (!_acceptApiEndpointChanges || _isDisposed)
        {
            return;
        }

        _ = DispatchCatalogReloadAsync();
    }

    private void OnVisibleModelsChanged(object? sender, EventArgs e)
    {
        if (!_isDisposed)
        {
            ApplyCatalogSnapshot(_imageModelOptionCatalog.GetModels(), preserveSelection: IsLocalCodexSelected);
        }
    }

    private void OnLocalCodexAvailabilityChanged(object? sender, EventArgs e)
    {
        if (!_isDisposed)
        {
            ApplyCatalogSnapshot(_imageModelOptionCatalog.GetModels(), preserveSelection: true);
        }
    }

    private void OnPromptTextSizeChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(PromptTextSize));
    }
}
