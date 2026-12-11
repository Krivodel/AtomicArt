using AtomicArt.Desktop.Resources;

namespace AtomicArt.Desktop.Services;

public sealed class ToolTipsSettingDefinition : IDisplaySettingDefinition
{
    public const string KeyValue = "interface.toolTips";
    public const bool DefaultEnabled = true;
    public const decimal DefaultDelaySeconds = 0.8m;
    public const decimal MaximumDelaySeconds = int.MaxValue / 1000m;

    public string Key => KeyValue;
    public int Order => 228;
    public string DisplayNameKey => ToolTipLocalizationKeys.Settings.Label;
    public SettingsSection Section => SettingsSections.Appearance;
}
