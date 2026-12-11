using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Localization;
using AtomicArt.Desktop.Services.Settings;

namespace AtomicArt.Desktop.ViewModels.Settings;

public sealed class AlwaysCopyPixelsSettingViewModelFactory(
    AlwaysCopyPixelsSetting setting,
    ISettingsStateService settingsStateService,
    IBooleanSettingValueConverter valueConverter,
    IViewModelErrorHandler errorHandler,
    ILocalizationTextProvider textProvider)
    : SettingItemViewModelFactory<AlwaysCopyPixelsSettingDefinition>("Clipboard setting definition expected.")
{
    protected override ISettingItemViewModel CreateItemViewModel(AlwaysCopyPixelsSettingDefinition definition)
    {
        return new BooleanSettingViewModel(
            definition, setting, settingsStateService, valueConverter, errorHandler, textProvider);
    }
}
