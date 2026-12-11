using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Settings;

namespace AtomicArt.Desktop.ViewModels.Settings;

public sealed partial class ToolTipsSettingViewModel : SettingItemViewModel, IDisposable
{
    public decimal MaximumDelay => ToolTipsSettingDefinition.MaximumDelaySeconds;
    public bool IsInputEnabled => IsEnabled && !IsLoading;
    public string SecondsText => TextProvider.Get(ToolTipLocalizationKeys.Settings.Seconds);

    protected override IRelayCommand OperationCommand => ApplyCommand;

    private readonly ToolTipsSettingDefinition _definition;
    private readonly ToolTipSettings _settings;
    private readonly ISettingsStateService _state;
    private bool _isSynchronizing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInputEnabled))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _isEnabled;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private decimal? _delaySeconds;

    public ToolTipsSettingViewModel(ToolTipsSettingDefinition definition, ToolTipSettings settings,
        ISettingsStateService state, IViewModelErrorHandler errorHandler, ILocalizationTextProvider textProvider)
        : base(definition, errorHandler, textProvider)
    {
        _definition = definition;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _isEnabled = settings.IsEnabled;
        _delaySeconds = settings.DelaySeconds;
        _settings.ValueChanged += OnValueChanged;
    }

    public override void RefreshLocalization()
    {
        base.RefreshLocalization();
        OnPropertyChanged(nameof(SecondsText));
    }

    public void Dispose()
    {
        _settings.ValueChanged -= OnValueChanged;
    }

    protected override void NotifyOperationCanExecuteChanged()
    {
        base.NotifyOperationCanExecuteChanged();
        ToggleCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsInputEnabled));
    }

    [RelayCommand(CanExecute = nameof(CanToggle))]
    private void Toggle()
    {
        IsEnabled = !IsEnabled;
    }

    private bool CanToggle()
    {
        return !IsLoading;
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync(CancellationToken ct)
    {
        if (!CanApply())
        {
            return;
        }

        await RunOperationAsync(async () =>
        {
            decimal delay = DelaySeconds is decimal value && ToolTipSettings.IsValidDelay(value)
                ? value : _settings.DelaySeconds;
            _settings.SetOptions(IsEnabled, delay);
            await _state.SaveValueAsync(_definition, _settings.GetSerializedValue(), ct);
        }, ct, nameof(ApplyAsync));
    }

    private bool CanApply()
    {
        return !IsLoading
            && (!IsEnabled || (DelaySeconds is decimal delay && ToolTipSettings.IsValidDelay(delay)))
            && (IsEnabled != _settings.IsEnabled || DelaySeconds != _settings.DelaySeconds);
    }

    private void OnValueChanged(object? sender, EventArgs e)
    {
        _isSynchronizing = true;

        try
        {
            IsEnabled = _settings.IsEnabled;
            DelaySeconds = _settings.DelaySeconds;
        }
        finally
        {
            _isSynchronizing = false;
        }
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (!_isSynchronizing && ApplyCommand.CanExecute(null))
        {
            ApplyCommand.Execute(null);
        }
    }
}
