using System.Globalization;

using Avalonia.Data.Converters;

namespace AtomicArt.Desktop.Converters;

public sealed class FlexibleDecimalTextConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string text
            && decimal.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)
                ? number : null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is decimal number ? number.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
    }
}
