using AtomicArt.Desktop.Services;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed record GenerationModelChoice(
    ImageModelOption Model,
    ImageModelOption? ApiImageModel,
    GenerationOptionViewModel Label);
