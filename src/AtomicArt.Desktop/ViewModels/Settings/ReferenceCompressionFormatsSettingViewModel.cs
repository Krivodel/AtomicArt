using System.ComponentModel;

using CommunityToolkit.Mvvm.Input;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Localization;
using AtomicArt.Desktop.Services.Settings;

namespace AtomicArt.Desktop.ViewModels.Settings;

public sealed partial class ReferenceCompressionFormatsSettingViewModel : SettingItemViewModel, IDisposable
{
    public IReadOnlyList<ReferenceCompressionFormatOptionViewModel> Options { get; }

    protected override IRelayCommand OperationCommand => SaveCommand;

    private readonly ReferenceCompressionFormatsSettingDefinition _definition;
    private readonly ReferenceCompressionFormatsSetting _setting;
    private readonly ISettingsStateService _settingsStateService;
    private bool _isSynchronizing;

    public ReferenceCompressionFormatsSettingViewModel(
        ReferenceCompressionFormatsSettingDefinition definition,
        ReferenceCompressionFormatsSetting setting,
        ISettingsStateService settingsStateService,
        IViewModelErrorHandler errorHandler,
        ILocalizationTextProvider textProvider)
        : base(definition, errorHandler, textProvider)
    {
        _definition = definition;
        _setting = setting ?? throw new ArgumentNullException(nameof(setting));
        _settingsStateService = settingsStateService ?? throw new ArgumentNullException(nameof(settingsStateService));
        Options = ReferenceCompressionFormatsSettingDefinition.Formats
            .Select(format => new ReferenceCompressionFormatOptionViewModel(format,
                setting.AllowedContentTypes.Contains(format.ContentType))).ToArray();

        foreach (ReferenceCompressionFormatOptionViewModel option in Options)
        {
            option.PropertyChanged += OnOptionChanged;
        }

        _setting.ValueChanged += OnValueChanged;
    }

    public void Dispose()
    {
        _setting.ValueChanged -= OnValueChanged;

        foreach (ReferenceCompressionFormatOptionViewModel option in Options)
        {
            option.PropertyChanged -= OnOptionChanged;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken ct)
    {
        await RunOperationAsync(async () =>
        {
            _setting.SetAllowedFormats(Options.Where(option => option.IsAllowed).Select(option => option.ContentType));
            await _settingsStateService.SaveValueAsync(_definition, _setting.GetSerializedValue(), ct);
        }, ct, nameof(SaveAsync));
    }

    private bool CanSave()
    {
        return !IsLoading;
    }

    private void OnOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isSynchronizing && e.PropertyName == nameof(ReferenceCompressionFormatOptionViewModel.IsAllowed))
        {
            SaveCommand.Execute(null);
        }
    }

    private void OnValueChanged(object? sender, EventArgs e)
    {
        _isSynchronizing = true;

        try
        {
            foreach (ReferenceCompressionFormatOptionViewModel option in Options)
            {
                option.IsAllowed = _setting.AllowedContentTypes.Contains(option.ContentType);
            }
        }
        finally
        {
            _isSynchronizing = false;
        }
    }
}
