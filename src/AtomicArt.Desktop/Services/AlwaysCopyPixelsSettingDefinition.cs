using AtomicArt.Desktop.Resources;

namespace AtomicArt.Desktop.Services;

public sealed class AlwaysCopyPixelsSettingDefinition : IDisplaySettingDefinition
{
    public const string KeyValue = "clipboard.alwaysCopyPixels";
    public const bool DefaultValue = false;

    public string Key => KeyValue;
    public int Order => 310;
    public string DisplayNameKey => SettingsLocalizationKeys.AlwaysCopyPixels.Label;
    public SettingsSection Section => SettingsSections.StorageAndPerformance;
}
