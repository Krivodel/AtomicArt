using FluentAssertions;
using Moq;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Tests.Services.Gallery.Thumbnails;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Generation;

public sealed class GenerationChatMediaServiceTests
{
    [Theory]
    [InlineData(2, 1024, 1)]
    [InlineData(1, 1024, 1)]
    [InlineData(0, 1024, 0)]
    [InlineData(2, 1, 0)]
    public async Task PrepareAsync_WithTiff_AttachesAtlasAsOneReferenceWithinLimits(int slots, long bytes, int expectedCount)
    {
        byte[] content = await TiffTestImages.CreateAsync(
            EncodedImageTestData.Create(2, 1, SKColors.Red), EncodedImageTestData.Create(1, 2, SKColors.Blue));
        ImageAttachmentInput input = ImageAttachmentInput.FromImage(new AttachedImageDto("result.tiff", "application/octet-stream", content));
        GenerationChatMediaService service = GenerationChatMediaServiceTestFactory.Create(Mock.Of<IGenerationReferenceStore>(),
            new AtomicArtDataPathProvider(Path.GetTempPath()), preparation: new PassThroughAttachedImagePreparationService());

        IReadOnlyList<AttachedImageDto> images = await service.PrepareAsync(LocalCodexImageModel.Option,
            new[] { input }, slots, bytes, CancellationToken.None);

        images.Should().HaveCount(expectedCount);
        images.Should().OnlyContain(image => image.ContentType == GenerationImageContentTypes.Png);
    }

    [Theory]
    [InlineData("Art", false, true)]
    [InlineData("Art", true, false)]
    [InlineData("Thumbnails", false, false)]
    public async Task ReadResultAsync_WithTrustedAndUntrustedImages_ValidatesContentWithoutWritingReferences(
        string directory, bool invalidSignature, bool expectedImage)
    {
        string root = TestDirectories.GetUniqueDirectoryPath(typeof(GenerationChatMediaServiceTests));

        try
        {
            string folder = Path.Combine(root, directory);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "result.png");
            byte[] content = invalidSignature ? new byte[] { 1, 2, 3 } : GalleryThumbnailTestImages.CreatePngBytes(120, 80);
            await File.WriteAllBytesAsync(path, content);
            Mock<IGenerationReferenceStore> references = new(MockBehavior.Strict);
            GenerationChatMediaService service = GenerationChatMediaServiceTestFactory.Create(
                references.Object, new AtomicArtDataPathProvider(root), content.Length);

            AttachedImageDto? image = await service.ReadResultAsync(path, CancellationToken.None);

            (image is not null).Should().Be(expectedImage);
            image?.Content.Should().Equal(content);
            references.VerifyNoOtherCalls();
        }
        finally
        {
            TestDirectories.DeleteIfExists(root);
        }
    }
}
