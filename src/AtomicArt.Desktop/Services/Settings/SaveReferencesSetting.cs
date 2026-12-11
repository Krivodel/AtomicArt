namespace AtomicArt.Desktop.Services.Settings;

public sealed class SaveReferencesSetting : BooleanSetting
{
    public override string SettingKey => SaveReferencesSettingDefinition.KeyValue;

    public SaveReferencesSetting(IBooleanSettingValueConverter valueConverter)
        : base(valueConverter, SaveReferencesSettingDefinition.DefaultValue)
    {
    }
}
