using CommunityToolkit.Mvvm.ComponentModel;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed partial class UniversalNanoBananaPanelViewModel
{
    public IReadOnlyList<GenerationOptionViewModel> CodexImageSources { get; private set; } = [];
    public bool IsCodexApi => CodexApiImageModel is not null;
    public bool HasCodexImageChoice => IsLocalCodexSelected && CodexImageSources.Count > 1;

    public string CodexImageSourceDescription
    {
        get
        {
            string description = _textProvider.Get(ToolTipLocalizationKeys.Generation.CodexImage);
            return SelectedCodexImageSource?.Description is { } model
                ? $"{model}{Environment.NewLine}{description}"
                : description;
        }
    }

    private ImageModelOption? CodexApiImageModel =>
        LocalCodexImageModel.ResolveApiModel(SelectedModel, SelectedCodexImageSource?.Value, AvailableModels);

    private ImageModelOption? ImageOptionsModel => CodexApiImageModel ?? SelectedModel;

    private readonly LocalCodexAppServer? _codexAppServer;
    private readonly LocalCodexSettings? _codexSettings;
    private CancellationTokenSource? _codexModelLoad;
    private string? _defaultCodexModelId;
    private string? _configuredDefaultCodexEffort;
    private string? _savedCodexModelId;
    private string? _savedCodexEffort;
    private bool _updatingCodexSelection;

    [ObservableProperty]
    private IReadOnlyList<LocalCodexTextModel> _codexTextModels = Array.Empty<LocalCodexTextModel>();

    [ObservableProperty]
    private LocalCodexTextModel? _selectedCodexTextModel;

    [ObservableProperty]
    private IReadOnlyList<GenerationOptionViewModel> _codexReasoningEfforts = Array.Empty<GenerationOptionViewModel>();

    [ObservableProperty]
    private GenerationOptionViewModel? _selectedCodexReasoningEffort;

    [ObservableProperty]
    private GenerationOptionViewModel? _selectedCodexImageSource;

    private void EnsureCodexModelsLoaded()
    {
        if (!_isDisposed && IsLocalCodexSelected && _codexAppServer is not null
            && _codexSettings?.Current is { Enabled: true } options
            && _codexModelLoad is null && CodexTextModels.Count == 0)
        {
            CancellationTokenSource load = CancellationTokenSource.CreateLinkedTokenSource(_disposeCancellationSource.Token);
            _codexModelLoad = load;
            NotifyGenerationCommandsCanExecuteChanged();
            _ = LoadCodexModelsAsync(_codexAppServer, options, load);
        }
    }

    private async Task LoadCodexModelsAsync(LocalCodexAppServer appServer, LocalCodexOptions options, CancellationTokenSource load)
    {
        try
        {
            (IReadOnlyList<LocalCodexTextModel> models, string? defaultModel, string? defaultEffort) =
                await appServer.ListTextModelsAsync(options, load.Token);
            if (!load.IsCancellationRequested)
            {
                _defaultCodexModelId = defaultModel;
                _configuredDefaultCodexEffort = defaultEffort;
                ApplyCodexSelection(models);
            }
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _errorHandler.Log(ex, nameof(LoadCodexModelsAsync));
        }
        finally
        {
            if (ReferenceEquals(_codexModelLoad, load))
            {
                _codexModelLoad = null;
                NotifyGenerationCommandsCanExecuteChanged();
            }

            load.Dispose();
        }
    }

    private void CancelCodexModelLoad()
    {
        CancellationTokenSource? load = _codexModelLoad;
        _codexModelLoad = null;
        load?.Cancel();
    }

    private void ApplyCodexSelection(IReadOnlyList<LocalCodexTextModel> models)
    {
        _updatingCodexSelection = true;
        try
        {
            CodexTextModels = models;
            SelectedCodexTextModel = models.FirstOrDefault(model => model.Id == _savedCodexModelId)
                ?? models.FirstOrDefault(model => model.Id == _defaultCodexModelId)
                ?? models.FirstOrDefault();
            UpdateCodexReasoningEfforts();
        }
        finally
        {
            _updatingCodexSelection = false;
        }
    }

    private void UpdateCodexReasoningEfforts()
    {
        LocalCodexTextModel? model = SelectedCodexTextModel;
        CodexReasoningEfforts = model?.ReasoningEfforts.Select(effort => new GenerationOptionViewModel(
            effort,
            LocalCodexReasoningEffort.GetLocalizationKey(effort),
            _textProvider)).ToArray() ?? Array.Empty<GenerationOptionViewModel>();
        SelectedCodexReasoningEffort = CodexReasoningEfforts.FirstOrDefault(effort => effort.Value == _savedCodexEffort)
            ?? GetDefaultCodexReasoningEffort();
    }

    private GenerationOptionViewModel? GetDefaultCodexReasoningEffort()
    {
        LocalCodexTextModel? model = SelectedCodexTextModel;
        string? defaultEffort = model?.Id == _defaultCodexModelId
            ? _configuredDefaultCodexEffort
            : null;
        return CodexReasoningEfforts.FirstOrDefault(effort => effort.Value == LocalCodexReasoningEffort.Default)
            ?? CodexReasoningEfforts.FirstOrDefault(effort => effort.Value == defaultEffort)
            ?? CodexReasoningEfforts.FirstOrDefault(effort => effort.Value == model?.DefaultReasoningEffort)
            ?? CodexReasoningEfforts.FirstOrDefault();
    }

    private void ResetCodexReasoningEffort()
    {
        GenerationOptionViewModel? defaultEffort = GetDefaultCodexReasoningEffort();
        if (defaultEffort is null)
        {
            return;
        }

        SelectedCodexReasoningEffort = defaultEffort;
    }

    private LocalCodexTurnOptions? CreateCodexTurnOptions()
    {
        return IsLocalCodexSelected
            ? new LocalCodexTurnOptions(SelectedCodexTextModel?.Id, SelectedCodexTextModel?.DisplayName,
                SelectedCodexReasoningEffort?.Value, CodexApiImageModel)
            : null;
    }

    private void UpdateCodexImageSources()
    {
        string? selectedId = SelectedCodexImageSource?.Value;
        CodexImageSources = AvailableModels
            .Select(model => LocalCodexImageModel.GetImageSourceKeys(model) is { } keys
                ? new GenerationOptionViewModel(model.Id, keys.Label, _textProvider, keys.ToolTip)
                : null)
            .OfType<GenerationOptionViewModel>()
            .OrderByDescending(option => LocalCodexImageModel.Matches(option.Value))
            .ToArray();
        OnPropertyChanged(nameof(CodexImageSources));
        RestoreCodexImageSource(selectedId);
    }

    private void RestoreCodexImageSource(string? imageModelId)
    {
        SelectedCodexImageSource = CodexImageSources.FirstOrDefault(option => option.Value == imageModelId)
            ?? CodexImageSources.FirstOrDefault(option => LocalCodexImageModel.Matches(option.Value));
    }

    private void RestoreCodexSelection(string? modelId, string? effort)
    {
        _savedCodexModelId = modelId;
        _savedCodexEffort = effort;
        ApplyCodexSelection(CodexTextModels);
    }

    private void ApplyCodexPreset(GenerationRequestSettings? settings)
    {
        RestoreCodexImageSource(settings?.GetString(LocalCodexTurnOptions.ImageSourceParameter));

        if (settings?.CodexTextModelId is not { } modelId)
        {
            return;
        }

        RestoreCodexSelection(modelId, settings.GetString(GenerationParameterNames.ThinkingLevel));
    }

    private void OnCodexConnectionChanged(object? sender, EventArgs e)
    {
        CancelCodexModelLoad();
        ApplyCodexSelection(Array.Empty<LocalCodexTextModel>());
        EnsureCodexModelsLoaded();
        NotifyGenerationCommandsCanExecuteChanged();
    }

    partial void OnSelectedCodexTextModelChanged(LocalCodexTextModel? value)
    {
        if (!_updatingCodexSelection && value is not null)
        {
            _savedCodexModelId = value.Id;
            _updatingCodexSelection = true;
            try
            {
                UpdateCodexReasoningEfforts();
            }
            finally
            {
                _updatingCodexSelection = false;
            }

            if (_savedCodexEffort != SelectedCodexReasoningEffort?.Value)
            {
                _savedCodexEffort = null;
            }

            SchedulePanelStateSave(nameof(OnSelectedCodexTextModelChanged));
        }
    }

    partial void OnSelectedCodexReasoningEffortChanged(GenerationOptionViewModel? value)
    {
        if (!_updatingCodexSelection && value is not null)
        {
            _savedCodexEffort = value == GetDefaultCodexReasoningEffort() ? null : value.Value;
            SchedulePanelStateSave(nameof(OnSelectedCodexReasoningEffortChanged));
        }
    }

    partial void OnSelectedCodexImageSourceChanged(GenerationOptionViewModel? value)
    {
        if (IsLocalCodexSelected && value is not null)
        {
            RefreshImageOptions();
        }
    }
}
