using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using FluentAssertions;
using Moq;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Gallery;
using AtomicArt.Desktop.Services.Gallery.Deletion;
using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Tests.Services.Generation;
using AtomicArt.Desktop.Tests.ViewModels.Gallery;
using AtomicArt.Desktop.ViewModels.Gallery;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Gallery;

public sealed class GalleryTiffMigrationServiceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task MigrateAsync_WithAtlasTiff_ConvertsOriginalsAndPreservesCodexChatTransparencyAndFileOrder(int deletedIndex)
    {
        using TemporaryDirectory directory = new(typeof(GalleryTiffMigrationServiceTests),
            nameof(MigrateAsync_WithAtlasTiff_ConvertsOriginalsAndPreservesCodexChatTransparencyAndFileOrder));
        AtomicArtDataPathProvider paths = new(directory.DirectoryPath);
        TrustedImageFileService trusted = CreateTrustedFiles(paths);
        Guid id = Guid.Parse("11111111-1111-1111-1111-111111111111");
        Guid batchId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        string sourcePath = Path.Combine(paths.ArtDirectory, new GenerationImageFileNamePolicy().BuildFileName(batchId, id, ".tiff"));
        using MemoryStream first = new(EncodedImageTestData.Create(2, 1, SKColors.Red.WithAlpha(127)));
        using MemoryStream second = new(EncodedImageTestData.Create(1, 3, SKColors.Blue.WithAlpha(63)));
        using MemoryStream third = new(EncodedImageTestData.Create(1, 1, SKColors.Green));

        await using (FileStream destination = File.Create(sourcePath))
        {
            await GeneratedImageTiff.WriteAsync(new Stream[] { first, second, third }, destination, CancellationToken.None);
        }

        string sourceHash = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(sourcePath)));
        GenerationReference oldImage = new(sourceHash, "result.tiff", GeneratedImageTiff.ContentType);
        DateTime created = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
        GenerationChatHistory originalHistory = new(new GenerationChatMessage[]
        {
            new(false, "Separate objects", created, Array.Empty<GenerationReference>()),
            new(true, "Two objects", created, new GenerationReference[] { oldImage }) { SourceCardId = id }
        }, includesCardTurn: true);
        GalleryItemState original = new()
        {
            Id = id,
            ModelId = LocalCodexImageModel.Id,
            ModelDisplayName = "Codex",
            Prompt = "Separate objects",
            AspectRatio = "auto",
            Resolution = "1K",
            CreatedAtUtc = created,
            GalleryOrderTimestampUtc = created,
            Status = GenerationItemStatus.Generated,
            ImagePath = sourcePath,
            ChatId = originalHistory.Id,
            ChatReferenceHashes = originalHistory.ReferenceHashes,
            ChatResult = new GenerationChatResult("Two objects", oldImage),
            IsFavorite = true
        };
        GalleryItemsController items = new(trusted, GenerationItemStatusDescriptorRegistryTestFactory.Create(),
            TestApiConfiguration.CreateGalleryOrderTimestampPolicy(), TestLocalizationTextProvider.Default);
        items.RestoreItems(new GalleryItemState[] { original });
        GalleryLifecycleViewStateController view = new(new ImmediateUiThreadDispatcher(),
            Mock.Of<IAnimatedGalleryOperations>(), items);
        Mock<IGalleryStateService> state = new();
        IReadOnlyList<GalleryItemState>? persisted = null;
        state.Setup(service => service.SaveLatestAsync(It.IsAny<Func<CancellationToken, Task<IReadOnlyList<GalleryItemState>>>>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<IReadOnlyList<GalleryItemState>>> snapshot, CancellationToken ct) =>
            {
                if (persisted is null)
                {
                    File.Exists(sourcePath).Should().BeTrue();
                }
                persisted = await snapshot(ct);
            });
        Mock<IGenerationChatStore> chats = new();
        chats.Setup(store => store.LoadAsync(originalHistory.Id, It.IsAny<CancellationToken>())).ReturnsAsync(originalHistory);
        GalleryStatePathConverter converter = new(paths, trusted, NullLogger<GalleryStatePathConverter>.Instance);
        GalleryFileOrderSynchronizer order = new(new DataRootAccessCoordinator(), converter,
            new GenerationImageFileNamePolicy(), NullLogger<GalleryFileOrderSynchronizer>.Instance);
        GenerationReferenceStore references = GenerationReferenceStoreTests.CreateStore(directory.DirectoryPath);
        using GalleryTiffMigrationService migration = new(GenerationImageResultWriterTests.CreateStore(paths), references,
            chats.Object, trusted, Mock.Of<IGalleryThumbnailStorage>(), state.Object, order, paths,
            new DataRootAccessCoordinator(), Mock.Of<IWindowPresentationService>(), Mock.Of<IImageViewerService>(),
            new GenerationImageFileNamePolicy(), NullLogger<GalleryTiffMigrationService>.Instance,
            new GenerationAdmissionGate());

        await migration.MigrateAsync(view, CancellationToken.None);

        items.Items.Should().HaveCount(3).And.OnlyContain(item => item.IsFavorite && item.IsGenerated);
        File.Exists(sourcePath).Should().BeFalse();
        persisted.Should().HaveCount(3);
        string[] results = items.Items.Select(item => item.ImagePath ?? throw new InvalidOperationException()).ToArray();
        Directory.GetFiles(paths.ArtDirectory).Should().BeEquivalentTo(results);
        results.Should().OnlyContain(path => Path.GetExtension(path) == ".png");
        using SKBitmap firstImage = SKBitmap.Decode(results[0]) ?? throw new InvalidOperationException();
        using SKBitmap secondImage = SKBitmap.Decode(results[1]) ?? throw new InvalidOperationException();
        firstImage.Width.Should().Be(2);
        firstImage.Height.Should().Be(1);
        firstImage.GetPixel(0, 0).Alpha.Should().Be(127);
        secondImage.Width.Should().Be(1);
        secondImage.Height.Should().Be(3);
        secondImage.GetPixel(0, 0).Alpha.Should().Be(63);
        results.OrderByDescending(File.GetLastWriteTimeUtc).Should().Equal(results);

        if (OperatingSystem.IsWindows())
        {
            results.OrderByDescending(File.GetCreationTimeUtc).Should().Equal(results);
        }

        foreach (GenerationItemViewModel item in items.Items)
        {
            GenerationChatHistory history = item.ChatHistory ?? throw new InvalidOperationException();
            history.Messages.Last().Images.Should().HaveCount(3).And.OnlyContain(image => image.ContentType == "image/png");
            history.Messages.Last().Text.Should().Be("Two objects");
            history.ReferenceHashes.Should().NotContain(sourceHash);

            foreach (GenerationReference image in history.Messages.Last().Images)
            {
                (await references.LoadAsync(image, CancellationToken.None)).Should().NotBeNull();
            }
        }

        await migration.MigrateAsync(view, CancellationToken.None);
        items.Items.Should().HaveCount(3);
        Directory.GetFiles(paths.ArtDirectory).Should().HaveCount(3);

        GenerationItemViewModel removed = items.Items[deletedIndex];
        GalleryItemDeletionService deletion = new(trusted, new GenerationImageFileNamePolicy(),
            new DataRootAccessCoordinator(), NullLogger<GalleryItemDeletionService>.Instance);
        await deletion.DeleteFilesAsync(new GalleryItemDeletionRequest(removed.Id, removed.ModelId,
            removed.ImagePath, removed.ThumbnailPath), CancellationToken.None);
        items.Delete(removed);
        await state.Object.SaveLatestAsync(view.CreateStateSnapshotAsync, CancellationToken.None);
        items.Items.Should().HaveCount(2);
        File.Exists(results[deletedIndex]).Should().BeFalse();
        items.Items.Should().OnlyContain(item => File.Exists(item.ImagePath));
        GenerationChatHistory remainingHistory = items.Items[0].ChatHistory ?? throw new InvalidOperationException();
        await references.PruneAsync(remainingHistory.ReferenceHashes.ToHashSet(), CancellationToken.None);
        GenerationChatHistory reopened = JsonSerializer.Deserialize<GenerationChatHistory>(JsonSerializer.Serialize(remainingHistory))
            ?? throw new InvalidOperationException();
        reopened.Messages.Last().Images.Should().HaveCount(3);

        foreach (GenerationReference image in reopened.Messages.Last().Images)
        {
            (await references.LoadAsync(image, CancellationToken.None)).Should().NotBeNull();
        }
    }

    private static TrustedImageFileService CreateTrustedFiles(AtomicArtDataPathProvider paths)
    {
        return new TrustedImageFileService(paths, GenerationImageFormatRegistryTestFactory.Create(),
            NullLogger<TrustedImageFileService>.Instance, TestApiConfiguration.CreateGenerationOptionsWrapper(),
            TestApiConfiguration.CreateTrustedFileStreamFactory());
    }
}
