using System.Text;

using FluentAssertions;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Generation;

public sealed class GenerationImageResultWriterTests
{
    [Fact]
    public async Task SaveAsync_WithRepeatedImages_SavesEveryPngWithoutReencoding()
    {
        using TemporaryDirectory directory = new(typeof(GenerationImageResultWriterTests),
            nameof(SaveAsync_WithRepeatedImages_SavesEveryPngWithoutReencoding));
        AtomicArtDataPathProvider paths = new(directory.DirectoryPath);
        GenerationStreamingResultStore store = CreateStore(paths);
        byte[] content = EncodedImageTestData.Create(2, 3, SKColors.Blue.WithAlpha(127));
        using MemoryStream first = new(content, writable: false);
        using MemoryStream second = new(content, writable: false);
        using MemoryStream third = new(content, writable: false);
        Guid batchId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        Guid firstId = Guid.Parse("22222222-2222-2222-2222-222222222222");

        IReadOnlyList<StoredGenerationImage> saved = await GenerationImageResultWriter.SaveAsync(store,
            new Stream[] { first, second, third }, batchId, firstId, CancellationToken.None);

        saved.Should().HaveCount(3);
        saved.Select(image => image.Id).Should().OnlyHaveUniqueItems();
        saved.Should().OnlyContain(image => image.Width == 2 && image.Height == 3 && image.CreatedNewFile);
        Directory.GetFiles(paths.ArtDirectory).Should().BeEquivalentTo(saved.Select(image => image.Path));

        foreach (StoredGenerationImage image in saved)
        {
            Path.GetExtension(image.Path).Should().Be(".png");
            (await File.ReadAllBytesAsync(image.Path)).Should().Equal(content);
        }
    }

    [Fact]
    public async Task SaveAsync_WithDamagedSecondImage_RemovesAllUnpublishedFiles()
    {
        using TemporaryDirectory directory = new(typeof(GenerationImageResultWriterTests),
            nameof(SaveAsync_WithDamagedSecondImage_RemovesAllUnpublishedFiles));
        AtomicArtDataPathProvider paths = new(directory.DirectoryPath);
        byte[] first = EncodedImageTestData.Create(1, 1, SKColors.Red);
        string json = $$"""{"data":[{"b64_json":"{{Convert.ToBase64String(first)}}"},{"b64_json":"AQIDBA=="}]}""";
        using MemoryStream response = new(Encoding.UTF8.GetBytes(json));
        await using ProviderResponseImageBuffer images = new();
        JsonBase64ProviderResponseImageDecoder decoder = new(TestApiConfiguration.CreateGenerationOptionsWrapper());
        await decoder.DecodeAsync(response, images, new ProviderResponseImageDecodeResult(), CancellationToken.None);
        GenerationStreamingResultStore store = CreateStore(paths);

        Func<Task> save = () => GenerationImageResultWriter.SaveAsync(store, images.Images,
            Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None);

        await save.Should().ThrowAsync<InvalidDataException>();
        Directory.GetFiles(paths.ArtDirectory).Should().BeEmpty();
    }

    [Fact]
    public async Task SaveAsync_WhenRestartingConversion_ReusesMatchingFilesWithoutChangingTheirIdentity()
    {
        using TemporaryDirectory directory = new(typeof(GenerationImageResultWriterTests),
            nameof(SaveAsync_WhenRestartingConversion_ReusesMatchingFilesWithoutChangingTheirIdentity));
        AtomicArtDataPathProvider paths = new(directory.DirectoryPath);
        GenerationStreamingResultStore store = CreateStore(paths);
        using MemoryStream first = new(EncodedImageTestData.Create(1, 2, SKColors.Red));
        using MemoryStream second = new(EncodedImageTestData.Create(3, 1, SKColors.Blue));
        Stream[] sources = [first, second];
        Guid batchId = Guid.NewGuid();
        Guid firstId = Guid.NewGuid();
        IReadOnlyList<StoredGenerationImage> initial = await GenerationImageResultWriter.SaveAsync(store,
            sources, batchId, firstId, CancellationToken.None);

        IReadOnlyList<StoredGenerationImage> repeated = await GenerationImageResultWriter.SaveAsync(store,
            sources, batchId, firstId, CancellationToken.None, reuseExisting: true);

        repeated.Select(image => image.Path).Should().Equal(initial.Select(image => image.Path));
        repeated.Should().OnlyContain(image => !image.CreatedNewFile);
        Directory.GetFiles(paths.ArtDirectory).Should().HaveCount(2);
    }

    [Fact]
    public async Task SaveAsync_WithLegacyAtlasTiff_ExtractsOnlyOriginalsAndReusesConvertedPngs()
    {
        using TemporaryDirectory directory = new(typeof(GenerationImageResultWriterTests),
            nameof(SaveAsync_WithLegacyAtlasTiff_ExtractsOnlyOriginalsAndReusesConvertedPngs));
        AtomicArtDataPathProvider paths = new(directory.DirectoryPath);
        GenerationStreamingResultStore store = CreateStore(paths);
        using MemoryStream first = new(EncodedImageTestData.Create(2, 1, SKColors.Red.WithAlpha(127)));
        using MemoryStream second = new(EncodedImageTestData.Create(1, 3, SKColors.Blue.WithAlpha(63)));
        using MemoryStream tiff = new();
        await GeneratedImageTiff.WriteAsync(new Stream[] { first, second }, tiff, CancellationToken.None);
        Guid batchId = Guid.NewGuid();
        Guid firstId = Guid.NewGuid();
        Stream[] sources = [tiff];

        IReadOnlyList<StoredGenerationImage> saved = await GenerationImageResultWriter.SaveAsync(store,
            sources, batchId, firstId, CancellationToken.None);
        IReadOnlyList<StoredGenerationImage> resumed = await GenerationImageResultWriter.SaveAsync(store,
            sources, batchId, firstId, CancellationToken.None, reuseExisting: true);

        saved.Should().HaveCount(2);
        saved.Select(image => (image.Width, image.Height)).Should().Equal((2, 1), (1, 3));
        resumed.Select(image => image.Path).Should().Equal(saved.Select(image => image.Path));
        resumed.Should().OnlyContain(image => !image.CreatedNewFile);
        Directory.GetFiles(paths.ArtDirectory).Should().HaveCount(2);
        using SKBitmap firstPng = SKBitmap.Decode(saved[0].Path) ?? throw new InvalidOperationException();
        using SKBitmap secondPng = SKBitmap.Decode(saved[1].Path) ?? throw new InvalidOperationException();
        firstPng.GetPixel(0, 0).Alpha.Should().Be(127);
        secondPng.GetPixel(0, 0).Alpha.Should().Be(63);
    }

    internal static GenerationStreamingResultStore CreateStore(AtomicArtDataPathProvider paths)
    {
        return new GenerationStreamingResultStore(paths, GenerationImageFormatRegistryTestFactory.Create(),
            new GenerationImageFileNamePolicy(), TestApiConfiguration.CreateTrustedFileStreamFactory());
    }
}
