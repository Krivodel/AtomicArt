namespace AtomicArt.Desktop.Services.Settings;

internal sealed record ToolTipSettingValue(
    bool IsEnabled = ToolTipsSettingDefinition.DefaultEnabled,
    decimal DelaySeconds = ToolTipsSettingDefinition.DefaultDelaySeconds);
