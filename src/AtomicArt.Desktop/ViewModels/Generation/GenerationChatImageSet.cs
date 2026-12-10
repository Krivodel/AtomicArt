using CommunityToolkit.Mvvm.ComponentModel;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed partial class GenerationChatImageSet : ObservableObject
{
    public IReadOnlyList<GenerationChatImageViewModel> Images { get; }
    public int ColumnCount => Math.Clamp(Images.Count, 1, MaximumColumnCount);

    private const int MaximumColumnCount = 3;

    [ObservableProperty]
    private bool _isCurrent = true;

    public GenerationChatImageSet(IReadOnlyList<GenerationChatImageViewModel> images)
    {
        Images = images ?? throw new ArgumentNullException(nameof(images));
    }
}
