using CommunityToolkit.Mvvm.ComponentModel;

using AtomicArt.Desktop.Services.Localization;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed class GenerationOptionViewModel : ObservableObject
{
    public string Value { get; }
    public string? LocalizationKey { get; }
    public string DisplayName => LocalizationKey is null
        ? Value
        : _textProvider.Get(LocalizationKey);
    public string? Description => _descriptionKey is null ? null : _textProvider.Get(_descriptionKey);

    private readonly ILocalizationTextProvider _textProvider;
    private readonly string? _descriptionKey;

    public GenerationOptionViewModel(
        string value,
        string? localizationKey,
        ILocalizationTextProvider textProvider,
        string? descriptionKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        Value = value;
        LocalizationKey = localizationKey;
        _descriptionKey = descriptionKey;
        _textProvider = textProvider ?? throw new ArgumentNullException(nameof(textProvider));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Description));
    }
}
