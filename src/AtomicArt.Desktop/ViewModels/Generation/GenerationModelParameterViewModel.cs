using System.Text.Json;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Localization;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed partial class GenerationModelParameterViewModel : ObservableObject
{
    public string Name { get; }
    public string Label => _textProvider.Get(_labelLocalizationKey);
    public string Description => _textProvider.Get(Name switch
    {
        GenerationParameterNames.Background => ToolTipLocalizationKeys.Generation.Background,
        GenerationParameterNames.ReferenceDetail => ToolTipLocalizationKeys.Generation.ReferenceDetail,
        _ => _labelLocalizationKey
    });
    public IReadOnlyList<GenerationOptionViewModel> Options { get; }
    public JsonElement Value => JsonSerializer.SerializeToElement(SelectedOption.Value);

    private readonly string _labelLocalizationKey;
    private readonly string _defaultValue;
    private readonly ILocalizationTextProvider _textProvider;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Value))]
    private GenerationOptionViewModel _selectedOption;

    public GenerationModelParameterViewModel(
        GenerationModelParameterMetadataDto metadata,
        ILocalizationTextProvider textProvider)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _textProvider = textProvider ?? throw new ArgumentNullException(nameof(textProvider));
        Name = metadata.Name;
        _labelLocalizationKey = metadata.Presentation?.LabelLocalizationKey ?? metadata.Name;
        Options = metadata.AllowedValues?.Select(value => value.GetString()
                ?? throw new InvalidOperationException("Generation option must be a string."))
            .Select(value => new GenerationOptionViewModel(
                value, GenerationParameterText.GetOptionLocalizationKey(metadata, value), textProvider))
            .ToArray() ?? throw new InvalidOperationException("Generation options are missing.");

        if (Options.Count == 0)
        {
            throw new InvalidOperationException("Generation options must not be empty.");
        }

        string preferredDefault = metadata.DefaultValue is { ValueKind: JsonValueKind.String } defaultValue
            ? defaultValue.GetString() ?? Options[0].Value
            : Options[0].Value;
        _selectedOption = Options.FirstOrDefault(option => string.Equals(option.Value, preferredDefault, StringComparison.Ordinal))
            ?? Options[0];
        _defaultValue = _selectedOption.Value;
    }

    public void ApplyValue(string? value)
    {
        SelectedOption = Options.FirstOrDefault(option => string.Equals(option.Value, value, StringComparison.Ordinal))
            ?? Options.First(option => string.Equals(option.Value, _defaultValue, StringComparison.Ordinal));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Description));

        foreach (GenerationOptionViewModel option in Options)
        {
            option.RefreshLocalization();
        }
    }

    [RelayCommand]
    private void Reset()
    {
        ApplyValue(null);
    }
}
