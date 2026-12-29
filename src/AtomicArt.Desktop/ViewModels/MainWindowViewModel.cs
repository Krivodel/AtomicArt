using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Dlss5;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Localization;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Services.State;
using AtomicArt.Desktop.ViewModels.Dialogs;
using AtomicArt.Desktop.ViewModels.Dlss5;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Generation;
using AtomicArt.Desktop.ViewModels.Settings;
using AtomicArt.Desktop.ViewModels.Updates;

namespace AtomicArt.Desktop.ViewModels;

public sealed partial class MainWindowViewModel :
    ObservableObject,
    IAppStateRestoreTarget,
    IAppStateFlushTarget,
    IDataRootMigrationTarget,
    IRecipient<LocalizationChangedMessage>,
    IDisposable
{
    public GalleryViewModel Gallery { get; }
    public GenerationChatViewModel? Chat { get; }
    public ErrorDialogViewModel ErrorDialog { get; }
    public IModelPanelViewModel ActiveGenerationPanel { get; }
    public ReferenceEditorViewModel? ReferenceEditor =>
        (ActiveGenerationPanel as UniversalNanoBananaPanelViewModel)?.ReferenceEditor;
    public IRelayCommand<string?>? ReplaceGenerationPromptCommand =>
        (ActiveGenerationPanel as IGenerationPromptTarget)?.ReplacePromptCommand;
    public SettingsViewModel Settings => _settings;
    public ApplicationUpdateViewModel ApplicationUpdate { get; }
    public Dlss5SessionViewModel Dlss5 { get; }
    public OpenRouterBalanceViewModel OpenRouterBalance { get; }
    public int WindowImageInputByteLimit => Dlss5.IsOpen
        ? Dlss5FeatureDefinition.MaxSourceImageBytes
        : ActiveGenerationPanel.AttachmentInputByteLimit;
    public bool IsWindowAttachmentLimitReached =>
        (!Dlss5.IsOpen) && ActiveGenerationPanel.IsAttachmentLimitReached;
    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);

    private readonly IAppStateBootstrapper _appStateBootstrapper;
    private readonly IReadOnlyList<IAppStateGenerationPanelRestoreTarget> _stateRestorePanels;
    private readonly IReadOnlyList<IAppStateGenerationPanelFlushTarget> _stateFlushPanels;
    private readonly ITrayService _trayService;
    private readonly IUiScaleService _uiScaleService;
    private readonly IWindowStateService _windowStateService;
    private readonly IViewModelErrorHandler _errorHandler;
    private readonly ILocalizationTextProvider _textProvider;
    private readonly SettingsViewModel _settings;
    private string? _errorLocalizationKey;
    [ObservableProperty]
    private bool _isSettingsOpen;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreAppStateCommand))]
    private bool _isLoading;
    [ObservableProperty]
    private double _uiScale;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    private string? _errorMessage;

    public MainWindowViewModel(
        GalleryViewModel gallery,
        ErrorDialogViewModel errorDialog,
        SettingsViewModel settings,
        IEnumerable<IModelPanelViewModel> modelPanels,
        DesktopModelPanelRegistry desktopModelPanelRegistry,
        IUiScaleService uiScaleService,
        ITrayService trayService,
        IWindowStateService windowStateService,
        IAppStateBootstrapper appStateBootstrapper,
        ApplicationUpdateViewModel applicationUpdate,
        Dlss5SessionViewModel dlss5,
        OpenRouterBalanceViewModel openRouterBalance,
        IMessenger messenger,
        IViewModelErrorHandler errorHandler,
        ILocalizationTextProvider textProvider,
        GenerationChatViewModel? chat = null)
    {
        ArgumentNullException.ThrowIfNull(gallery);
        ArgumentNullException.ThrowIfNull(errorDialog);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(modelPanels);
        ArgumentNullException.ThrowIfNull(desktopModelPanelRegistry);
        ArgumentNullException.ThrowIfNull(uiScaleService);
        ArgumentNullException.ThrowIfNull(trayService);
        ArgumentNullException.ThrowIfNull(windowStateService);
        ArgumentNullException.ThrowIfNull(appStateBootstrapper);
        ArgumentNullException.ThrowIfNull(applicationUpdate);
        ArgumentNullException.ThrowIfNull(dlss5);
        ArgumentNullException.ThrowIfNull(openRouterBalance);
        ArgumentNullException.ThrowIfNull(messenger);
        ArgumentNullException.ThrowIfNull(errorHandler);
        ArgumentNullException.ThrowIfNull(textProvider);

        IReadOnlyList<IModelPanelViewModel> panels = modelPanels.ToList();
        Gallery = gallery;
        Chat = chat;
        ErrorDialog = errorDialog;
        ActiveGenerationPanel = desktopModelPanelRegistry.GetDefaultPanel(panels);
        Gallery.ConfigureImageViewerAttachments(
            ActiveGenerationPanel.AttachImagesCommand,
            ActiveGenerationPanel.AttachImageInputsCommand);

        if (ActiveGenerationPanel is IGenerationPanelPresetTarget presetTarget)
        {
            Gallery.ConfigureGenerationPresetTarget(presetTarget);
            Chat?.Connect(Gallery, presetTarget);
        }

        if (Chat is not null && ActiveGenerationPanel is UniversalNanoBananaPanelViewModel panel)
        {
            panel.ConnectChat(Chat);
            Gallery.ConfigureChat(Chat);
        }

        _stateRestorePanels = panels
                    .OfType<IAppStateGenerationPanelRestoreTarget>()
                    .ToList();
        _stateFlushPanels = panels
            .OfType<IAppStateGenerationPanelFlushTarget>()
            .ToList();
        UiScale = uiScaleService.CurrentScale;
        _settings = settings;
        _appStateBootstrapper = appStateBootstrapper;
        _uiScaleService = uiScaleService;
        _trayService = trayService;
        _windowStateService = windowStateService;
        _errorHandler = errorHandler;
        _textProvider = textProvider;
        ApplicationUpdate = applicationUpdate;
        Dlss5 = dlss5;
        OpenRouterBalance = openRouterBalance;
        Dlss5.PropertyChanged += OnAttachmentTargetChanged;

        if (ActiveGenerationPanel is INotifyPropertyChanged observablePanel)
        {
            observablePanel.PropertyChanged += OnAttachmentTargetChanged;
        }

        SubscribeToEvents();
        messenger.Register<LocalizationChangedMessage>(this);
    }

    public async Task RestoreGenerationPanelsAsync(CancellationToken ct)
    {
        foreach (IAppStateGenerationPanelRestoreTarget panel in _stateRestorePanels)
        {
            await panel.PrepareStateRestoreAsync(ct);
            await panel.RestoreStateAsync(ct);
        }
    }

    public Task RestoreGalleryAsync(IReadOnlyList<GalleryItemState> items, CancellationToken ct)
    {
        return Gallery.RestoreStateAsync(items, ct);
    }

    public async Task CommitPendingStateAsync(CancellationToken ct)
    {
        foreach (IAppStateGenerationPanelFlushTarget panel in _stateFlushPanels)
        {
            await panel.CommitPendingStateAsync(ct);
        }
    }

    public void PrepareForDataRootMigration()
    {
        Dlss5.PrepareForDataRootMigration();
    }

    public Task RebaseDataRootAsync(
        string sourceRootDirectory,
        string destinationRootDirectory,
        CancellationToken ct)
    {
        return Gallery.RebaseDataRootAsync(
            sourceRootDirectory,
            destinationRootDirectory,
            ct);
    }

    public void Receive(LocalizationChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (_errorLocalizationKey is not null)
        {
            ErrorMessage = _textProvider.Get(_errorLocalizationKey);
        }
    }

    public void Dispose()
    {
        Dlss5.PropertyChanged -= OnAttachmentTargetChanged;

        if (ActiveGenerationPanel is INotifyPropertyChanged observablePanel)
        {
            observablePanel.PropertyChanged -= OnAttachmentTargetChanged;
        }

        _settings.CloseRequested -= OnSettingsCloseRequested;
        _settings.Dispose();
        _uiScaleService.ScaleChanged -= OnUiScaleChanged;
        ApplicationUpdate.Dispose();
        OpenRouterBalance.Dispose();
    }

    [RelayCommand]
    private void OpenSettings()
    {
        IsSettingsOpen = true;
    }

    [RelayCommand]
    private async Task OpenDlss5Async(CancellationToken ct)
    {
        await Dlss5.OpenAsync(ct);
    }

    [RelayCommand]
    private void HandleEscape()
    {
        if (Chat?.BranchMap.IsOpen == true)
        {
            Chat.BranchMap.CloseCommand.Execute(null);

            return;
        }

        if (Dlss5.IsOpen)
        {
            Dlss5.BackCommand.Execute(null);

            return;
        }

        if (Chat?.IsExpanded == true)
        {
            Chat.Collapse();

            return;
        }

        Gallery.ExitSelectionModeCommand.Execute(null);
    }

    [RelayCommand]
    private void HideToTray()
    {
        _trayService.HideToTray();
    }

    [RelayCommand]
    private void Minimize()
    {
        _windowStateService.Minimize();
    }

    [RelayCommand]
    private void ToggleWindowState()
    {
        _windowStateService.ToggleWindowState();
    }

    [RelayCommand]
    private void HandleExternalInputError(Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        _errorHandler.Log(exception, nameof(HandleExternalInputError));
    }

    [RelayCommand(CanExecute = nameof(CanRestoreAppState))]
    private async Task RestoreAppStateAsync(CancellationToken ct)
    {
        await ViewModelAsyncOperation.RunAsync(
            async () =>
            {
                await _appStateBootstrapper.RestoreAsync(this, ct);
                await Dlss5.RestoreAsync(ct);
            },
            ct,
            _errorHandler,
            nameof(RestoreAppStateAsync),
            value => IsLoading = value,
            value => ErrorMessage = value,
            value => _errorLocalizationKey = value);
    }

    [RelayCommand]
    private async Task AttachWindowImagesAsync(IReadOnlyList<ImageAttachmentInput>? inputs)
    {
        IAsyncRelayCommand<IReadOnlyList<ImageAttachmentInput>?> command = Dlss5.IsOpen
            ? Dlss5.AttachSourceImagesCommand
            : ActiveGenerationPanel.AttachImageInputsCommand;

        if (command.CanExecute(inputs))
        {
            await command.ExecuteAsync(inputs);

            return;
        }

        if (inputs is not null)
        {
            foreach (ImageAttachmentInput input in inputs)
            {
                input.Dispose();
            }
        }
    }

    private void SubscribeToEvents()
    {
        _settings.CloseRequested += OnSettingsCloseRequested;
        _uiScaleService.ScaleChanged += OnUiScaleChanged;
    }

    private bool CanRestoreAppState()
    {
        return !IsLoading;
    }

    private void OnAttachmentTargetChanged(object? sender, PropertyChangedEventArgs args)
    {
        if ((args.PropertyName == nameof(Dlss5SessionViewModel.IsOpen))
            || (args.PropertyName == nameof(IModelPanelViewModel.AttachmentInputByteLimit))
            || (args.PropertyName == nameof(IModelPanelViewModel.IsAttachmentLimitReached)))
        {
            OnPropertyChanged(nameof(WindowImageInputByteLimit));
            OnPropertyChanged(nameof(IsWindowAttachmentLimitReached));
        }
    }

    private void OnSettingsCloseRequested(object? sender, EventArgs eventArgs)
    {
        IsSettingsOpen = false;
    }

    private void OnUiScaleChanged(object? sender, EventArgs eventArgs)
    {
        UiScale = _uiScaleService.CurrentScale;
    }
}
