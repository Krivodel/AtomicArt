using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;

namespace AtomicArt.Desktop.Services;

public sealed class ReferenceCompressionFormatsSettingDefinition : IDisplaySettingDefinition
{
    public const string KeyValue = "references.compressionFormats";

    public static IReadOnlyList<ReferenceCompressionFormat> Formats { get; } =
    [
        new(GenerationImageContentTypes.Png, "PNG"),
        new(GenerationImageContentTypes.Jpeg, "JPEG"),
        new(GenerationImageContentTypes.Webp, "WebP")
    ];

    public string Key => KeyValue;
    public int Order => 270;
    public string DisplayNameKey => SettingsLocalizationKeys.ReferenceCompressionFormats.Label;
    public string DescriptionKey => ToolTipLocalizationKeys.Settings.CompressionFormats;
    public SettingsSection Section => SettingsSections.References;
}
