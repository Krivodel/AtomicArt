using System.Globalization;

using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;

using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.Converters;

public sealed class GenerationParameterNameToIconConverter : IValueConverter
{
    private static readonly IReadOnlyDictionary<string, string> IconResourceKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [GenerationParameterNames.Background] = "AppBackgroundIcon",
        [GenerationParameterNames.ReferenceDetail] = "AppSearchIcon"
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string name
            || !IconResourceKeys.TryGetValue(name, out string? resourceKey)
            || Application.Current is not Application application)
        {
            return AvaloniaProperty.UnsetValue;
        }

        return application.TryGetResource(resourceKey, application.ActualThemeVariant, out object? icon)
            ? icon
            : AvaloniaProperty.UnsetValue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return BindingOperations.DoNothing;
    }
}
