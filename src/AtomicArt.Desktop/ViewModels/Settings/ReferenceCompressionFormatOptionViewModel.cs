using CommunityToolkit.Mvvm.ComponentModel;

using AtomicArt.Desktop.Services;

namespace AtomicArt.Desktop.ViewModels.Settings;

public sealed partial class ReferenceCompressionFormatOptionViewModel : ObservableObject
{
    public string ContentType { get; }
    public string DisplayName { get; }

    [ObservableProperty]
    private bool _isAllowed;

    public ReferenceCompressionFormatOptionViewModel(ReferenceCompressionFormat format, bool isAllowed)
    {
        ArgumentNullException.ThrowIfNull(format);
        ContentType = format.ContentType;
        DisplayName = format.DisplayName;
        _isAllowed = isAllowed;
    }
}
