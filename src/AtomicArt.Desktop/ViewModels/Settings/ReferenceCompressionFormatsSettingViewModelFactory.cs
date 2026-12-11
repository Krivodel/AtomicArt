using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Localization;
using AtomicArt.Desktop.Services.Settings;

namespace AtomicArt.Desktop.ViewModels.Settings;

public sealed class ReferenceCompressionFormatsSettingViewModelFactory(
    ReferenceCompressionFormatsSetting setting,
    ISettingsStateService settingsStateService,
    IViewModelErrorHandler errorHandler,
    ILocalizationTextProvider textProvider)
    : SettingItemViewModelFactory<ReferenceCompressionFormatsSettingDefinition>("Reference compression formats setting definition expected.")
{
    protected override ISettingItemViewModel CreateItemViewModel(ReferenceCompressionFormatsSettingDefinition definition)
    {
        return new ReferenceCompressionFormatsSettingViewModel(definition, setting, settingsStateService, errorHandler, textProvider);
    }
}
