using Avalonia;
using Avalonia.Controls;

namespace AtomicArt.Desktop.Services.Settings;

internal sealed class ToolTipResourceBinding : IDisposable
{
    private const string EnabledResourceKey = "ToolTipsEnabled";
    private const string DelayResourceKey = "ToolTipShowDelay";
    private const decimal MillisecondsPerSecond = 1000m;

    private readonly IResourceDictionary _resources;
    private readonly ToolTipSettings _settings;

    static ToolTipResourceBinding()
    {
        ToolTip.ServiceEnabledProperty.Changed.AddClassHandler<Control>(OnServiceEnabledChanged);
    }

    internal ToolTipResourceBinding(IResourceDictionary resources, ToolTipSettings settings)
    {
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _settings.ValueChanged += OnValueChanged;
        Apply();
    }

    public void Dispose()
    {
        _settings.ValueChanged -= OnValueChanged;
    }

    private static void OnServiceEnabledChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        if (control.Classes.Contains("has-tooltip") && !ToolTip.GetServiceEnabled(control))
        {
            ToolTip.SetIsOpen(control, false);
        }
    }

    private void Apply()
    {
        _resources[EnabledResourceKey] = _settings.IsEnabled;
        _resources[DelayResourceKey] = (int)decimal.Round(_settings.DelaySeconds * MillisecondsPerSecond);
    }

    private void OnValueChanged(object? sender, EventArgs e)
    {
        Apply();
    }
}
