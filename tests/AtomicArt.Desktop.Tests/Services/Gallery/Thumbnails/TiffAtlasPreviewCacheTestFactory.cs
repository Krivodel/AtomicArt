using Microsoft.Extensions.Logging.Abstractions;

using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.Paths;

namespace AtomicArt.Desktop.Tests.Services.Gallery.Thumbnails;

internal static class TiffAtlasPreviewCacheTestFactory
{
    internal static TiffAtlasPreviewCache Create(string? root = null)
    {
        return new TiffAtlasPreviewCache(new AtomicArtDataPathProvider(root ?? Path.GetTempPath()),
            TestApiConfiguration.CreateTrustedFileStreamFactory(),
            TestApiConfiguration.CreateGalleryThumbnailSpecification(), new DataRootAccessCoordinator(),
            NullLogger<TiffAtlasPreviewCache>.Instance);
    }
}
