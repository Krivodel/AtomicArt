using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using FluentAssertions;
using Moq;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Tests.Common;
using AtomicArt.Desktop.Tests.Services.Generation;

using static AtomicArt.Desktop.Tests.Common.DesktopTestDirectories;

namespace AtomicArt.Desktop.Tests.Services.Gallery.Thumbnails;

public sealed class GalleryThumbnailStorageTests
{
    private const string ModelId = "test-model";

    private static readonly Guid BatchId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ItemId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task SaveAsync_WithTiff_PersistsPngAtlasAndResolvesItAfterReopeningStorage()
    {
        string root = CreateCleanDirectory(nameof(SaveAsync_WithTiff_PersistsPngAtlasAndResolvesItAfterReopeningStorage));
        AtomicArtDataPathProvider paths = new(root);
        paths.EnsureDirectoryExists(paths.ArtDirectory);
        string source = Path.Combine(paths.ArtDirectory, "collection.tiff");
        byte[] content = await TiffTestImages.CreateAsync(
            EncodedImageTestData.Create(2, 2, SKColors.Red), EncodedImageTestData.Create(1, 1, SKColors.Blue));
        await File.WriteAllBytesAsync(source, content);
        GalleryThumbnailStorage storage = CreateStorage(paths, CreateGenerator());

        await storage.SaveAsync(BatchId, ItemId, ModelId, source, CancellationToken.None);
        GalleryThumbnailStorage reopened = CreateStorage(paths, CreateGenerator());
        string path = reopened.GetThumbnailPathOrDefault(BatchId, ItemId, ModelId)
            ?? throw new InvalidOperationException("The TIFF preview must be persisted.");

        Path.GetExtension(path).Should().Be(GenerationImageFileFormats.PngExtension);
        using SKBitmap preview = SKBitmap.Decode(path);
        preview.Width.Should().Be(4);
        preview.Height.Should().Be(2);
        preview.GetPixel(3, 1).Alpha.Should().Be(0);
        (await File.ReadAllBytesAsync(source)).Should().Equal(content);
    }

    [Fact]
    public async Task SaveAsync_WithGeneratedImage_WritesThumbnailToThumbnailsDirectory()
    {
        StorageTestContext context = await CreateContextAsync(
            nameof(SaveAsync_WithGeneratedImage_WritesThumbnailToThumbnailsDirectory));

        string? thumbnailPath = await SaveAndGetThumbnailPathAsync(context);

        thumbnailPath.Should().NotBeNull();
        File.Exists(thumbnailPath).Should().BeTrue();
        Path.GetDirectoryName(thumbnailPath).Should().Be(
            Path.GetFullPath(context.PathProvider.ThumbnailsDirectory));
    }

    [Fact]
    public async Task SaveAsync_WithGeneratedImage_UsesJpegFileExtension()
    {
        StorageTestContext context = await CreateContextAsync(
            nameof(SaveAsync_WithGeneratedImage_UsesJpegFileExtension));

        string? thumbnailPath = await SaveAndGetThumbnailPathAsync(context);

        thumbnailPath.Should().NotBeNull();
        Path.GetExtension(thumbnailPath).Should().Be(
            GenerationImageFileFormats.JpegExtension);
    }

    [Fact]
    public async Task SaveAsync_WithExistingThumbnail_ReplacesThumbnail()
    {
        byte[] redThumbnail = GalleryThumbnailTestImages.CreateJpegBytes(
            TestApiConfiguration.ThumbnailShortSidePixels,
            TestApiConfiguration.ThumbnailShortSidePixels,
            SKColors.Red);
        byte[] blueThumbnail = GalleryThumbnailTestImages.CreateJpegBytes(
            TestApiConfiguration.ThumbnailShortSidePixels,
            TestApiConfiguration.ThumbnailShortSidePixels,
            SKColors.Blue);
        Mock<IGalleryThumbnailGenerator> generatorMock = new();
        StorageTestContext context = await CreateContextAsync(
            nameof(SaveAsync_WithExistingThumbnail_ReplacesThumbnail),
            sourceImagePath =>
            {
                generatorMock
                    .SetupSequence(generator => generator.CreateThumbnailAsync(
                        sourceImagePath,
                        It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new GalleryThumbnailResult(redThumbnail, GenerationImageFileFormats.JpegExtension))
                    .ReturnsAsync(new GalleryThumbnailResult(blueThumbnail, GenerationImageFileFormats.JpegExtension));

                return generatorMock.Object;
            });

        string? firstThumbnailPath = await SaveAndGetThumbnailPathAsync(context);
        string? secondThumbnailPath = await SaveAndGetThumbnailPathAsync(context);

        firstThumbnailPath.Should().Be(secondThumbnailPath);
        secondThumbnailPath.Should().NotBeNull();
        byte[] savedThumbnail = await File.ReadAllBytesAsync(secondThumbnailPath);
        savedThumbnail.Should().Equal(blueThumbnail);
    }

    [Fact]
    public async Task GetThumbnailPathOrDefault_WithSavedThumbnail_ReturnsTrustedPath()
    {
        StorageTestContext context = await CreateContextAsync(
            nameof(GetThumbnailPathOrDefault_WithSavedThumbnail_ReturnsTrustedPath));

        string? thumbnailPath = await SaveAndGetThumbnailPathAsync(context);

        thumbnailPath.Should().NotBeNull();
        thumbnailPath.Should().Be(Path.GetFullPath(thumbnailPath));
        GalleryThumbnailTestImages.ReadSize(thumbnailPath).Width.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task SaveAsync_WhenGeneratorThrows_LogsAndThrows()
    {
        InvalidDataException exception = new("Invalid test image.");
        Mock<IGalleryThumbnailGenerator> generatorMock = new();
        Mock<ILogger<GalleryThumbnailStorage>> loggerMock = new();
        StorageTestContext context = await CreateContextAsync(
            nameof(SaveAsync_WhenGeneratorThrows_LogsAndThrows),
            sourceImagePath =>
            {
                generatorMock
                    .Setup(generator => generator.CreateThumbnailAsync(
                        sourceImagePath,
                        It.IsAny<CancellationToken>()))
                    .ThrowsAsync(exception);

                return generatorMock.Object;
            },
            loggerMock.Object);

        Func<Task> act = () => context.Storage.SaveAsync(
            BatchId,
            ItemId,
            ModelId,
            context.SourceImagePath,
            CancellationToken.None);

        await act.Should().ThrowAsync<InvalidDataException>();
        context.Storage.GetThumbnailPathOrDefault(BatchId, ItemId, ModelId).Should().BeNull();
        VerifyWarningLogged(loggerMock, "Failed to create gallery thumbnail");
    }

    [Fact]
    public async Task BuildFileName_ForFullImageAndThumbnail_UsesGenerationImageFileNamePolicy()
    {
        GenerationImageFileNamePolicy fileNamePolicy = new();
        GalleryThumbnailImageFormat thumbnailImageFormat = new();
        StorageTestContext context = await CreateContextAsync(
            nameof(BuildFileName_ForFullImageAndThumbnail_UsesGenerationImageFileNamePolicy),
            fileNamePolicy: fileNamePolicy,
            thumbnailImageFormat: thumbnailImageFormat);
        string expectedFileName = fileNamePolicy.BuildFileName(
            BatchId,
            ItemId,
            thumbnailImageFormat.Extension);

        string? thumbnailPath = await SaveAndGetThumbnailPathAsync(context);

        thumbnailPath.Should().NotBeNull();
        Path.GetFileName(thumbnailPath).Should().Be(expectedFileName);
    }

    [Fact]
    public async Task SaveAsync_WithEmptyImagePath_LogsAndDoesNotCreateThumbnail()
    {
        string rootDirectory = CreateCleanDirectory(nameof(SaveAsync_WithEmptyImagePath_LogsAndDoesNotCreateThumbnail));
        AtomicArtDataPathProvider pathProvider = new(rootDirectory);

        await AssertSourceRejectedAsync(
            pathProvider,
            string.Empty);
    }

    [Fact]
    public async Task SaveAsync_WithUntrustedImagePath_LogsAndDoesNotCreateThumbnail()
    {
        string rootDirectory = CreateCleanDirectory(
            nameof(SaveAsync_WithUntrustedImagePath_LogsAndDoesNotCreateThumbnail));
        string untrustedDirectory = CreateCleanDirectory(
            string.Concat(nameof(SaveAsync_WithUntrustedImagePath_LogsAndDoesNotCreateThumbnail), "-untrusted"));
        AtomicArtDataPathProvider pathProvider = new(rootDirectory);
        string sourceImagePath = Path.Combine(untrustedDirectory, "source.png");
        await File.WriteAllBytesAsync(
            sourceImagePath,
            GalleryThumbnailTestImages.CreatePngBytes(
                TestApiConfiguration.ThumbnailShortSidePixels,
                TestApiConfiguration.ThumbnailShortSidePixels));

        await AssertSourceRejectedAsync(
            pathProvider,
            sourceImagePath);
    }

    private static GalleryThumbnailStorage CreateStorage(
        AtomicArtDataPathProvider pathProvider,
        IGalleryThumbnailGenerator thumbnailGenerator,
        ILogger<GalleryThumbnailStorage>? logger = null,
        GenerationImageFileNamePolicy? fileNamePolicy = null,
        GalleryThumbnailImageFormat? thumbnailImageFormat = null)
    {
        logger ??= NullLogger<GalleryThumbnailStorage>.Instance;
        fileNamePolicy ??= new GenerationImageFileNamePolicy();
        thumbnailImageFormat ??= new GalleryThumbnailImageFormat();
        TrustedImageFileService trustedImageFileService = new(
            pathProvider,
            GenerationImageFormatRegistryTestFactory.Create(),
            NullLogger<TrustedImageFileService>.Instance,
            TestApiConfiguration.CreateGenerationOptionsWrapper(),
            TestApiConfiguration.CreateTrustedFileStreamFactory());

        return new GalleryThumbnailStorage(
            pathProvider,
            trustedImageFileService,
            fileNamePolicy,
            thumbnailImageFormat,
            thumbnailGenerator,
            new DataRootAccessCoordinator(),
            TestApiConfiguration.CreateTrustedFileStreamFactory(),
            logger);
    }

    private static async Task<StorageTestContext> CreateContextAsync(
        string testName,
        Func<string, IGalleryThumbnailGenerator>? thumbnailGeneratorFactory = null,
        ILogger<GalleryThumbnailStorage>? logger = null,
        GenerationImageFileNamePolicy? fileNamePolicy = null,
        GalleryThumbnailImageFormat? thumbnailImageFormat = null)
    {
        string rootDirectory = CreateCleanDirectory(testName);
        AtomicArtDataPathProvider pathProvider = new(rootDirectory);
        string sourceImagePath = await WriteSourceImageAsync(pathProvider);
        IGalleryThumbnailGenerator thumbnailGenerator =
            thumbnailGeneratorFactory?.Invoke(sourceImagePath)
            ?? CreateGenerator();
        GalleryThumbnailStorage storage = CreateStorage(
            pathProvider,
            thumbnailGenerator,
            logger,
            fileNamePolicy,
            thumbnailImageFormat);

        return new StorageTestContext(
            pathProvider,
            sourceImagePath,
            storage);
    }

    private static GalleryThumbnailGenerator CreateGenerator()
    {
        return TestApiConfiguration.CreateGalleryThumbnailGenerator();
    }

    private static async Task<string> WriteSourceImageAsync(AtomicArtDataPathProvider pathProvider)
    {
        pathProvider.EnsureDirectoryExists(pathProvider.ArtDirectory);
        string sourceImagePath = Path.Combine(pathProvider.ArtDirectory, "source.png");
        await File.WriteAllBytesAsync(
            sourceImagePath,
            GalleryThumbnailTestImages.CreatePngBytes(
                TestApiConfiguration.ThumbnailShortSidePixels * 2,
                TestApiConfiguration.ThumbnailShortSidePixels * 2));

        return sourceImagePath;
    }

    private static async Task<string?> SaveAndGetThumbnailPathAsync(StorageTestContext context)
    {
        await context.Storage
            .SaveAsync(
                BatchId,
                ItemId,
                ModelId,
                context.SourceImagePath,
                CancellationToken.None)
            .ConfigureAwait(false);

        return context.Storage.GetThumbnailPathOrDefault(BatchId, ItemId, ModelId);
    }

    private static async Task AssertSourceRejectedAsync(
        AtomicArtDataPathProvider pathProvider,
        string sourceImagePath)
    {
        Mock<IGalleryThumbnailGenerator> generatorMock = new();
        Mock<ILogger<GalleryThumbnailStorage>> loggerMock = new();
        GalleryThumbnailStorage storage = CreateStorage(
            pathProvider,
            generatorMock.Object,
            loggerMock.Object);

        await storage.SaveAsync(
            BatchId,
            ItemId,
            ModelId,
            sourceImagePath,
            CancellationToken.None);
        string? thumbnailPath = storage.GetThumbnailPathOrDefault(BatchId, ItemId, ModelId);

        thumbnailPath.Should().BeNull();
        generatorMock.Verify(
            generator => generator.CreateThumbnailAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        VerifyWarningLogged(loggerMock, "Gallery thumbnail source image path is not trusted");
    }

    private static void VerifyWarningLogged(
        Mock<ILogger<GalleryThumbnailStorage>> loggerMock,
        string expectedMessage)
    {
        LoggerMockAssertions.VerifyLog(
            loggerMock,
            LogLevel.Warning,
            Times.AtLeastOnce(),
            expectedMessage);
    }

    private sealed class StorageTestContext
    {
        public AtomicArtDataPathProvider PathProvider { get; }
        public string SourceImagePath { get; }
        public GalleryThumbnailStorage Storage { get; }

        public StorageTestContext(
            AtomicArtDataPathProvider pathProvider,
            string sourceImagePath,
            GalleryThumbnailStorage storage)
        {
            PathProvider = pathProvider;
            SourceImagePath = sourceImagePath;
            Storage = storage;
        }
    }
}
