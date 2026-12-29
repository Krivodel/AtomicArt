using System.ComponentModel;
using System.Text.Json;

using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed partial class UniversalNanoBananaPanelViewModel
{
    public IReadOnlyList<GenerationModelParameterViewModel> AdditionalOptions { get; private set; } = Array.Empty<GenerationModelParameterViewModel>();
    public bool HasAdditionalOptions => AdditionalOptions.Count > 0;

    private static readonly HashSet<string> BuiltInParameterNames =
    [
        GenerationParameterNames.AspectRatio, GenerationParameterNames.Resolution,
        GenerationParameterNames.Temperature, GenerationParameterNames.ThinkingLevel,
        GenerationParameterNames.Quality, GenerationParameterNames.Complexity
    ];

    private void UpdateAdditionalOptions()
    {
        IReadOnlyDictionary<string, JsonElement> values = GetAdditionalParameterValues();

        foreach (GenerationModelParameterViewModel option in AdditionalOptions)
        {
            option.PropertyChanged -= OnAdditionalOptionChanged;
        }

        AdditionalOptions = ImageOptionsModel?.Parameters?
            .Where(parameter => !BuiltInParameterNames.Contains(parameter.Name)
                && string.Equals(parameter.Type, GenerationParameterTypes.String, StringComparison.Ordinal)
                && parameter.AllowedValues is { Count: > 0 })
            .Select(parameter => new GenerationModelParameterViewModel(parameter, _textProvider))
            .ToArray() ?? Array.Empty<GenerationModelParameterViewModel>();

        ApplyAdditionalParameterValues(values);

        foreach (GenerationModelParameterViewModel option in AdditionalOptions)
        {
            option.PropertyChanged += OnAdditionalOptionChanged;
        }

        OnPropertyChanged(nameof(AdditionalOptions));
        OnPropertyChanged(nameof(HasAdditionalOptions));
        OnPropertyChanged(nameof(SupportsGenerationOptions));
    }

    private IReadOnlyDictionary<string, JsonElement> GetAdditionalParameterValues()
    {
        return AdditionalOptions.ToDictionary(option => option.Name, option => option.Value, StringComparer.Ordinal);
    }

    private void ApplyAdditionalParameterValues(IReadOnlyDictionary<string, JsonElement>? values)
    {
        foreach (GenerationModelParameterViewModel option in AdditionalOptions)
        {
            string? value = values is not null
                && values.TryGetValue(option.Name, out JsonElement stored)
                && stored.ValueKind == JsonValueKind.String
                    ? stored.GetString()
                    : null;
            option.ApplyValue(value);
        }
    }

    private void OnAdditionalOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GenerationModelParameterViewModel.SelectedOption))
        {
            SchedulePanelStateSave(nameof(OnAdditionalOptionChanged));
        }
    }
}
