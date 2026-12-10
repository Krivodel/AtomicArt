namespace AtomicArt.Desktop.Services.Gallery.Thumbnails;

public interface IGalleryThumbnailGenerator
{
    Task<GalleryThumbnailResult> CreateThumbnailAsync(string imagePath, CancellationToken ct);
}
