using System.Text.Json;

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
    public async Task ReadAsync_WithInlineAndSavedImages_CreatesOneAtlasInResponseOrder()
    {
        using TemporaryDirectory home = new(typeof(LocalCodexImageReaderTests), nameof(ReadAsync_WithInlineAndSavedImages_CreatesOneAtlasInResponseOrder));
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
            ?? throw new InvalidOperationException("The image atlas must be returned.");

        using SKBitmap atlas = SKBitmap.Decode(result);
        atlas.Width.Should().Be(2);
        atlas.Height.Should().Be(1);
        atlas.GetPixel(0, 0).Should().Be(SKColors.Red);
        atlas.GetPixel(1, 0).Should().Be(SKColors.Blue);
        turn.GetImageCall("atlas").Should().BeNull();
        File.Exists(path).Should().BeTrue();
    }

    [Fact]
    public async Task ReadAsync_WithDamagedSecondImage_RejectsTheWholeAtlas()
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
    public async Task ReadAsync_WithAtlasExceedingPixelLimit_ReportsInvalidResponse()
    {
        JsonElement image = CreateInlineImage(EncodedImageTestData.Create(1024, 1024, SKColors.Red));
        LocalCodexTurnResult turn = CreateTurn(Enumerable.Repeat(image, 9).ToArray());
        LocalCodexImageReader reader = LocalCodexTestFactory.CreateImageReader();

        Func<Task> read = () => reader.ReadAsync(Path.GetTempPath(), turn, CancellationToken.None);

        (await read.Should().ThrowAsync<GenerationAttemptException>()).Which.SafeErrorCode.Should()
            .Be(GenerationProviderFailureErrorCodes.InvalidResponse);
    }

    [Fact]
    public async Task ReadAsync_WithFileFromAnotherThread_RejectsTheWholeAtlas()
    {
        using TemporaryDirectory home = new(typeof(LocalCodexImageReaderTests), nameof(ReadAsync_WithFileFromAnotherThread_RejectsTheWholeAtlas));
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
