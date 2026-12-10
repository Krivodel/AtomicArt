using System.Text.Json;

using ImageMagick;
using SkiaSharp;

using FluentAssertions;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Generation.LocalCodex;

public sealed class LocalCodexImageReaderTests
{
    private const string ThreadId = "11111111-1111-1111-1111-111111111111";

    [Fact]
    public async Task ReadAsync_WithEightReturnedInputCopies_PreservesEveryPageAndAlpha()
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexImageReaderTests), nameof(ReadAsync_WithEightReturnedInputCopies_PreservesEveryPageAndAlpha));
        string path = Path.Combine(directory.DirectoryPath, "reference.png");
        SKColor color = new(25, 50, 75, 127);
        byte[] source = EncodedImageTestData.Create(2, 1, color);
        await File.WriteAllBytesAsync(path, source);
        LocalCodexTurnResult turn = CreateTurn(Enumerable.Repeat(
            JsonSerializer.SerializeToElement(new { imageFileIndex = 0 }), 8).ToArray()) with
        {
            ImageFilePaths = new[] { path }
        };
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();

        byte[] content = await reader.ReadAsync(directory.DirectoryPath, turn, CancellationToken.None)
            ?? throw new InvalidOperationException("The image collection must be returned.");

        using MemoryStream stream = new(content, writable: false);
        using MagickImageCollection pages = GeneratedImageTiff.ReadMetadata(stream, CancellationToken.None);
        pages.Should().HaveCount(9);

        for (int i = 1; i < pages.Count; i++)
        {
            using SKBitmap page = TiffTestImages.DecodePage(content, i);
            page.Width.Should().Be(2);
            page.Height.Should().Be(1);
            page.GetPixel(0, 0).Alpha.Should().Be(127);
        }

        (await File.ReadAllBytesAsync(path)).Should().Equal(source);
    }

    [Fact]
    public async Task ReadAsync_WithOneReturnedInput_PreservesOriginalBytesWithoutGenerationMetadata()
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexImageReaderTests), nameof(ReadAsync_WithOneReturnedInput_PreservesOriginalBytesWithoutGenerationMetadata));
        string path = Path.Combine(directory.DirectoryPath, "reference.png");
        byte[] source = EncodedImageTestData.Create(2, 1, SKColors.Blue);
        await File.WriteAllBytesAsync(path, source);
        LocalCodexTurnResult turn = CreateTurn(new[] { JsonSerializer.SerializeToElement(new { imageFileIndex = 0 }) }) with
        {
            ImageFilePaths = new[] { path }
        };
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();

        byte[]? content = await reader.ReadAsync(directory.DirectoryPath, turn, CancellationToken.None);

        content.Should().Equal(source);
        turn.GetImageCall("hash").Should().BeNull();
    }

    [Fact]
    public async Task ReadResultAsync_WithMultipleImages_ReturnsTiffMetadataAndFirstPageDimensions()
    {
        LocalCodexTurnResult turn = CreateTurn(new[]
        {
            CreateInlineImage(EncodedImageTestData.Create(2, 1, SKColors.Red)),
            CreateInlineImage(EncodedImageTestData.Create(1, 3, SKColors.Blue))
        });
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();

        EncodedGenerationImage result = await reader.ReadResultAsync(Path.GetTempPath(), turn,
            GenerationImageFormatRegistryTestFactory.Create(), CancellationToken.None)
            ?? throw new InvalidOperationException("The collection must be returned.");

        result.ContentType.Should().Be(GeneratedImageTiff.ContentType);
        result.Extension.Should().Be(GeneratedImageTiff.Extension);
        result.Width.Should().Be(4);
        result.Height.Should().Be(3);
    }

    [Fact]
    public async Task ReadAsync_WithOneImage_PreservesTheOriginalBytes()
    {
        byte[] source = EncodedImageTestData.Create(2, 1, SKColors.Red);
        LocalCodexTurnResult turn = CreateTurn(new[] { CreateInlineImage(source) });
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();

        byte[]? result = await reader.ReadAsync(Path.GetTempPath(), turn, CancellationToken.None);

        result.Should().Equal(source);
        turn.GetImageCall("hash").Should().NotBeNull();
    }

    [Fact]
    public async Task ReadAsync_WithInlineAndSavedImages_CreatesOneTiffInResponseOrder()
    {
        using TemporaryDirectory home = new(typeof(LocalCodexImageReaderTests), nameof(ReadAsync_WithInlineAndSavedImages_CreatesOneTiffInResponseOrder));
        string directory = Directory.CreateDirectory(LocalCodexAppServer.GetGeneratedImageDirectory(home.DirectoryPath, ThreadId)).FullName;
        string path = Path.Combine(directory, "second.png");
        await File.WriteAllBytesAsync(path, EncodedImageTestData.Create(1, 1, SKColors.Blue));
        JsonElement[] images =
        [
            CreateInlineImage(EncodedImageTestData.Create(1, 1, SKColors.Red)),
            JsonSerializer.SerializeToElement(new { fileId = "saved-image", savedPath = path })
        ];
        LocalCodexTurnResult turn = CreateTurn(images);
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();

        byte[] result = await reader.ReadAsync(home.DirectoryPath, turn, CancellationToken.None)
            ?? throw new InvalidOperationException("The image collection must be returned.");

        using SKBitmap first = TiffTestImages.DecodePage(result, 1);
        using SKBitmap second = TiffTestImages.DecodePage(result, 2);
        first.Width.Should().Be(1);
        first.GetPixel(0, 0).Should().Be(SKColors.Red);
        second.GetPixel(0, 0).Should().Be(SKColors.Blue);
        turn.GetImageCall("atlas").Should().BeNull();
        File.Exists(path).Should().BeTrue();
    }

    [Fact]
    public async Task ReadAsync_WithDamagedSecondImage_RejectsTheWholeCollection()
    {
        JsonElement[] images =
        [
            CreateInlineImage(EncodedImageTestData.Create(1, 1, SKColors.Red)),
            CreateInlineImage(new byte[] { 1, 2, 3 })
        ];
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();

        Func<Task> read = () => reader.ReadAsync(Path.GetTempPath(), CreateTurn(images), CancellationToken.None);

        (await read.Should().ThrowAsync<GenerationAttemptException>()).Which.SafeErrorCode.Should()
            .Be(GenerationProviderFailureErrorCodes.InvalidResponse);
    }

    [Fact]
    public async Task ReadAsync_WithDecodedPixelsLargerThanEncodedByteBudget_PreservesAllPages()
    {
        JsonElement image = CreateInlineImage(EncodedImageTestData.Create(1024, 1024, SKColors.Red));
        LocalCodexTurnResult turn = CreateTurn(Enumerable.Repeat(image, 9).ToArray());
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();

        byte[] content = await reader.ReadAsync(Path.GetTempPath(), turn, CancellationToken.None)
            ?? throw new InvalidOperationException("The image collection must be returned.");

        using MemoryStream source = new(content, writable: false);
        using MagickImageCollection pages = GeneratedImageTiff.ReadMetadata(source, CancellationToken.None);
        pages.Should().HaveCount(10);
        pages[0].Width.Should().Be(3072);
        pages[0].Height.Should().Be(3072);
        pages.Skip(1).Should().OnlyContain(page => page.Width == 1024 && page.Height == 1024);
    }

    [Fact]
    public async Task ReadAsync_WithFileFromAnotherThread_RejectsTheWholeCollection()
    {
        using TemporaryDirectory home = new(typeof(LocalCodexImageReaderTests), nameof(ReadAsync_WithFileFromAnotherThread_RejectsTheWholeCollection));
        string directory = Directory.CreateDirectory(LocalCodexAppServer.GetGeneratedImageDirectory(
            home.DirectoryPath, "22222222-2222-2222-2222-222222222222")).FullName;
        string path = Path.Combine(directory, "other.png");
        await File.WriteAllBytesAsync(path, EncodedImageTestData.Create(1, 1, SKColors.Blue));
        JsonElement[] images =
        [
            CreateInlineImage(EncodedImageTestData.Create(1, 1, SKColors.Red)),
            JsonSerializer.SerializeToElement(new { savedPath = path })
        ];
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();

        Func<Task> read = () => reader.ReadAsync(home.DirectoryPath, CreateTurn(images), CancellationToken.None);

        (await read.Should().ThrowAsync<GenerationAttemptException>()).Which.SafeErrorCode.Should()
            .Be(GenerationProviderFailureErrorCodes.InvalidResponse);
        File.Exists(path).Should().BeTrue();
    }

    [Fact]
    public async Task ReadAsync_WithCanceledRequest_PropagatesCancellation()
    {
        LocalCodexTurnResult turn = CreateTurn(new[] { CreateInlineImage(EncodedImageTestData.Create(1, 1, SKColors.Red)) });
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        Func<Task> read = () => reader.ReadAsync(Path.GetTempPath(), turn, cancellation.Token);

        (await read.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(cancellation.Token);
    }

    private static LocalCodexTurnResult CreateTurn(IReadOnlyList<JsonElement> images)
    {
        return new LocalCodexTurnResult(ThreadId, "sol", images, "Done");
    }

    private static JsonElement CreateInlineImage(byte[] bytes)
    {
        return JsonSerializer.SerializeToElement(new { result = Convert.ToBase64String(bytes) });
    }
}
