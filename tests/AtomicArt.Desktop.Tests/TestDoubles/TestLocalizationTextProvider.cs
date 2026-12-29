using System.Globalization;

using BuiltInLocalizationCatalog = Krivodeling.Localization.Avalonia.BuiltInLocalizationCatalog;
using LocalizationLangPlugin = Krivodeling.Localization.Avalonia.LocalizationLangPlugin;
using LocalizationTextResolver = Krivodeling.Localization.Avalonia.LocalizationTextResolver;
using Lang.Avalonia;

using AtomicArt.Desktop.Services.Localization;

namespace AtomicArt.Desktop.Tests.TestDoubles;

internal sealed class TestLocalizationTextProvider : ILocalizationTextProvider
{
    public static TestLocalizationTextProvider Default { get; }
    public static TestLocalizationTextProvider Russian { get; }

    private static readonly BuiltInLocalizationCatalog BuiltIns =
        BuiltInLocalizationCatalog.FromAssemblies(typeof(LocalizationService).Assembly);

    private readonly IReadOnlyDictionary<string, string> _strings;

    static TestLocalizationTextProvider()
    {
        Default = new();
        Russian = new(BuiltIns.Russian.Strings);
    }

    public TestLocalizationTextProvider(
        IReadOnlyDictionary<string, string>? strings = null)
    {
        _strings = strings ?? BuiltIns.English.Strings;
    }

    public static void RegisterEnglish()
    {
        LocalizationTextResolver resolver = new(BuiltIns.English, BuiltIns.English);
        LocalizationLangPlugin plugin = new(resolver);

        if (!I18nManager.Instance.Register(plugin, BuiltIns.English.Culture, out string? error))
        {
            throw new InvalidOperationException($"Test localization registration failed: {error}");
        }
    }

    public string Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return _strings.TryGetValue(key, out string? value)
            ? value
            : key;
    }

    public string Format(string key, params object?[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(arguments);

        return string.Format(CultureInfo.CurrentCulture, Get(key), arguments);
    }
}
