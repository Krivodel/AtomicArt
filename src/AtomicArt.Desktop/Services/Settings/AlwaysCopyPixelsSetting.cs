using Pica.Viewer.Services;

namespace AtomicArt.Desktop.Services.Settings;

public sealed class AlwaysCopyPixelsSetting :
    BooleanSetting,
    IClipboardImageCopyOverride
{
    public override string SettingKey => AlwaysCopyPixelsSettingDefinition.KeyValue;
    public bool AlwaysCopyPixels => CurrentValue;

    public AlwaysCopyPixelsSetting(IBooleanSettingValueConverter valueConverter)
        : base(valueConverter, AlwaysCopyPixelsSettingDefinition.DefaultValue)
    {
    }
}
