using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Settings;

namespace AtomicArt.Desktop.ViewModels.Settings;

public sealed class ToolTipsSettingViewModelFactory(ToolTipSettings settings, ISettingsStateService state,
    IViewModelErrorHandler errorHandler, ILocalizationTextProvider textProvider)
    : SettingItemViewModelFactory<ToolTipsSettingDefinition>("Tooltip setting definition expected.")
{
    protected override ISettingItemViewModel CreateItemViewModel(ToolTipsSettingDefinition definition)
    {
        return new ToolTipsSettingViewModel(definition, settings, state, errorHandler, textProvider);
    }
}
