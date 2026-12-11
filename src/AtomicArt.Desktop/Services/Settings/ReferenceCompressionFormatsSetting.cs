using System.Collections.Frozen;
using System.Text.Json;

namespace AtomicArt.Desktop.Services.Settings;

public sealed class ReferenceCompressionFormatsSetting : ISettingsStateApplicator
{
    public string SettingKey => ReferenceCompressionFormatsSettingDefinition.KeyValue;
    public IReadOnlySet<string> AllowedContentTypes => Volatile.Read(ref _allowedContentTypes);

    public event EventHandler? ValueChanged;

    private FrozenSet<string> _allowedContentTypes = ReferenceCompressionFormatsSettingDefinition.Formats
        .Select(format => format.ContentType).ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public void Apply(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string[]? formats;

        try
        {
            formats = JsonSerializer.Deserialize<string[]>(value);
        }
        catch (JsonException)
        {
            return;
        }

        if (formats is not null)
        {
            SetAllowedFormats(formats);
        }
    }

    public void SetAllowedFormats(IEnumerable<string> contentTypes)
    {
        ArgumentNullException.ThrowIfNull(contentTypes);
        FrozenSet<string> allowed = contentTypes.Where(contentType =>
                ReferenceCompressionFormatsSettingDefinition.Formats.Any(format =>
                    string.Equals(format.ContentType, contentType, StringComparison.OrdinalIgnoreCase)))
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

        if (AllowedContentTypes.SetEquals(allowed))
        {
            return;
        }

        Volatile.Write(ref _allowedContentTypes, allowed);
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    public string GetSerializedValue()
    {
        return JsonSerializer.Serialize(AllowedContentTypes.Order(StringComparer.Ordinal));
    }
}
