using Avalonia.Controls;
using Avalonia.VisualTree;

namespace AtomicArt.Desktop.Views.Generation;

internal sealed class GenerationParameterWidths
{
    public bool IsEmpty => _fields.Count == 0;

    private readonly List<(ComboBox Field, double Regular, double Compact)> _fields = [];
    private double _totalSpacing;

    public void Capture(Grid row, Grid optionsSlot, StackPanel optionsPanel)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(optionsSlot);
        ArgumentNullException.ThrowIfNull(optionsPanel);

        foreach (Control child in row.Children)
        {
            if (child is ComboBox field)
            {
                CaptureField(field);
            }
            else if (child == optionsSlot)
            {
                foreach (ComboBox option in optionsPanel.GetVisualDescendants().OfType<ComboBox>())
                {
                    CaptureField(option);
                }
            }
        }
    }

    public void MeasureCompactWidths()
    {
        for (int i = 0; i < _fields.Count; i++)
        {
            (ComboBox field, double regular, _) = _fields[i];
            double compact = Math.Min(regular, GetWidth(field));
            _fields[i] = (field, regular, compact);
            _totalSpacing += regular - compact;
        }
    }

    public void Distribute(double availableSpacing)
    {
        if (_totalSpacing <= 0d)
        {
            return;
        }

        double fraction = Math.Clamp(availableSpacing / _totalSpacing, 0d, 1d);
        double spacing = 0d;
        foreach ((ComboBox field, double regular, double compact) in _fields)
        {
            double previous = Math.Floor(spacing);
            spacing += (regular - compact) * fraction;
            field.Width = compact + Math.Floor(spacing) - previous;
        }
    }

    public void Reset()
    {
        foreach ((ComboBox field, _, _) in _fields)
        {
            field.ClearValue(ComboBox.WidthProperty);
        }

        _fields.Clear();
        _totalSpacing = 0d;
    }

    private void CaptureField(ComboBox field)
    {
        if (field.IsVisible && field.DesiredSize.Width > 0d)
        {
            _fields.Add((field, GetWidth(field), 0d));
        }
    }

    private static double GetWidth(ComboBox field)
    {
        return field.DesiredSize.Width - field.Margin.Left - field.Margin.Right;
    }
}
