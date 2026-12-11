namespace AtomicArt.Desktop.Services.Settings;

public abstract class BooleanSetting : IBooleanSettingValueSource, ISettingsStateApplicator
{
    public abstract string SettingKey { get; }
    public bool CurrentValue => _currentValue;

    public event EventHandler? ValueChanged;

    private readonly IBooleanSettingValueConverter _valueConverter;
    private volatile bool _currentValue;

    protected BooleanSetting(IBooleanSettingValueConverter valueConverter, bool defaultValue)
    {
        _valueConverter = valueConverter ?? throw new ArgumentNullException(nameof(valueConverter));
        _currentValue = defaultValue;
    }

    public void Apply(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (_valueConverter.TryParse(value, out bool parsed) && parsed != _currentValue)
        {
            _currentValue = parsed;
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
