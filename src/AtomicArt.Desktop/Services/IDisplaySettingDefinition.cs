namespace AtomicArt.Desktop.Services;

public interface IDisplaySettingDefinition : ISettingsDefinition
{
    string DisplayNameKey { get; }
    string? DescriptionKey => null;
    SettingsSection Section { get; }
}
