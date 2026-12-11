using System.Text.Json;

namespace AtomicArt.Desktop.Services.Settings;

public sealed class ToolTipSettings : ISettingsStateApplicator
{
    public string SettingKey => ToolTipsSettingDefinition.KeyValue;
    public bool IsEnabled => _value.IsEnabled;
    public decimal DelaySeconds => _value.DelaySeconds;

    public event EventHandler? ValueChanged;

    private ToolTipSettingValue _value = new();

    public static bool IsValidDelay(decimal delaySeconds)
    {
        return delaySeconds >= 0m && delaySeconds <= ToolTipsSettingDefinition.MaximumDelaySeconds;
    }

    public void Apply(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ToolTipSettingValue? parsed;

        try
        {
            parsed = JsonSerializer.Deserialize<ToolTipSettingValue>(value);
        }
        catch (JsonException)
        {
            return;
        }

        if (parsed is not null && IsValidDelay(parsed.DelaySeconds))
        {
            SetOptions(parsed.IsEnabled, parsed.DelaySeconds);
        }
    }

    public void SetOptions(bool isEnabled, decimal delaySeconds)
    {
        if (!IsValidDelay(delaySeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(delaySeconds), delaySeconds,
                "Tooltip delay must fit a non-negative number of milliseconds.");
        }

        ToolTipSettingValue next = new(isEnabled, delaySeconds);

        if (_value == next)
        {
            return;
        }

        _value = next;

        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    public string GetSerializedValue()
    {
        return JsonSerializer.Serialize(_value);
    }
}
