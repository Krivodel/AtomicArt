using Microsoft.Extensions.Logging.Abstractions;

using FluentAssertions;
using SkiaSharp;
using Xunit;

using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Gallery.Thumbnails;

public sealed class TiffAtlasPreviewCacheTests
{
    [Fact]
    public async Task GetPreviewAsync_WithConcurrentReaders_ReusesPersistentPngAndRegeneratesMissingPreview()
    {
        using TemporaryDirectory files = new(typeof(TiffAtlasPreviewCacheTests),
            nameof(GetPreviewAsync_WithConcurrentReaders_ReusesPersistentPngAndRegeneratesMissingPreview));
        string source = await CreateSourceAsync(files.DirectoryPath);
        TiffAtlasPreviewCache cache = TiffAtlasPreviewCacheTestFactory.Create(files.DirectoryPath);

        string[] paths = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => cache.GetPreviewAsync(source, CancellationToken.None)));
        byte[] original = await File.ReadAllBytesAsync(paths[0]);

        paths.Should().OnlyContain(path => path == paths[0]);
        Directory.GetFiles(Path.GetDirectoryName(paths[0]) ?? string.Empty).Should().ContainSingle();
        using SKBitmap preview = SKBitmap.Decode(original);
        preview.Width.Should().Be(512);
        preview.Height.Should().Be(256);
        preview.GetPixel(10, 10).Should().Be(SKColors.Red);
        preview.GetPixel(300, 10).Should().Be(SKColors.Blue);
        preview.GetPixel(400, 100).Alpha.Should().Be(0);

        using (FileStream lockedSource = new(source, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            TiffAtlasPreviewCache reopened = TiffAtlasPreviewCacheTestFactory.Create(files.DirectoryPath);
            (await reopened.GetPreviewAsync(source, CancellationToken.None)).Should().Be(paths[0]);
        }

        File.Delete(paths[0]);
        string regenerated = await cache.GetPreviewAsync(source, CancellationToken.None);
        (await File.ReadAllBytesAsync(regenerated)).Should().Equal(original);
    }

    [Fact]
    public async Task GetPreviewAsync_WhenOneReaderCancels_DoesNotCancelOtherReaders()
    {
        using TemporaryDirectory files = new(typeof(TiffAtlasPreviewCacheTests),
            nameof(GetPreviewAsync_WhenOneReaderCancels_DoesNotCancelOtherReaders));
        string source = await CreateSourceAsync(files.DirectoryPath);
        DataRootAccessCoordinator access = new();
        using DataRootMigrationLease migration = await access.BeginMigrationAsync(CancellationToken.None);
        TiffAtlasPreviewCache cache = new(new AtomicArtDataPathProvider(files.DirectoryPath),
            TestApiConfiguration.CreateTrustedFileStreamFactory(), TestApiConfiguration.CreateGalleryThumbnailSpecification(),
            access, NullLogger<TiffAtlasPreviewCache>.Instance);
        using CancellationTokenSource cancellation = new();

        Task<string> canceled = cache.GetPreviewAsync(source, cancellation.Token);
        Task<string> retained = cache.GetPreviewAsync(source, CancellationToken.None);
        cancellation.Cancel();
        Func<Task> wait = async () => await canceled;
        await wait.Should().ThrowAsync<OperationCanceledException>();
        migration.Dispose();

        File.Exists(await retained).Should().BeTrue();
    }

    private static async Task<string> CreateSourceAsync(string root)
    {
        string path = Path.Combine(root, "collection.tiff");
        byte[] content = await TiffTestImages.CreateAsync(
            EncodedImageTestData.Create(1024, 512, SKColors.Red),
            EncodedImageTestData.Create(256, 256, SKColors.Blue),
            EncodedImageTestData.Create(32, 32, SKColors.Green),
            EncodedImageTestData.Create(16, 16, SKColors.Yellow));
        await File.WriteAllBytesAsync(path, content);
        return path;
    }
}
