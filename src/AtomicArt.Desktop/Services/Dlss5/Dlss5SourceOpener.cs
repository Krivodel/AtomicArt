using AtomicArt.Desktop.ViewModels.Dlss5;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;

namespace AtomicArt.Desktop.Services.Dlss5;

public sealed class Dlss5SourceOpener : IDlss5SourceOpener
{
    private readonly Func<Dlss5SessionViewModel> _sessionFactory;
    private readonly TiffAtlasPreviewCache _collections;

    public Dlss5SourceOpener(Func<Dlss5SessionViewModel> sessionFactory, TiffAtlasPreviewCache collections)
    {
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
        _collections = collections ?? throw new ArgumentNullException(nameof(collections));
    }

    public async Task<bool> OpenFromImagePathAsync(string imagePath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        if (GeneratedImageTiff.IsTiffFile(imagePath))
        {
            imagePath = await _collections.GetFullAtlasAsync(imagePath, ct);
        }

        Dlss5SessionViewModel session = _sessionFactory();
        return await session.OpenFromImagePathAsync(imagePath, ct);
    }
}
