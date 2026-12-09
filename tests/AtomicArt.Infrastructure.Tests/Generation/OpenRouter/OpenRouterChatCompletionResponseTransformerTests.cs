using System.Text;
using System.Text.Json;

using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;
using AtomicArt.Infrastructure.Generation.OpenRouter;

namespace AtomicArt.Infrastructure.Tests.Generation.OpenRouter;

public sealed class OpenRouterChatCompletionResponseTransformerTests
{
    [Fact]
    public async Task CompleteAsync_WithLargeImagesAndAsynchronousResponseStream_WritesAllImagesWithoutSynchronousIo()
    {
        const int ImageByteCount = 32768;
        string base64Content = Convert.ToBase64String(new byte[ImageByteCount]);
        string responseJson = JsonSerializer.Serialize(new
        {
            choices = new[]
            {
                new
                {
                    message = new
                    {
                        images = new[]
                        {
                            new { image_url = new { url = $"data:image/png;base64,{base64Content}" } },
                            new { image_url = new { url = "data:image/png;base64,AQIDBA==" } }
                        }
                    }
                }
            }
        });
        using OpenRouterChatCompletionResponseTransformer transformer = new();
        await transformer.AppendAsync(Encoding.UTF8.GetBytes(responseJson), CancellationToken.None);
        using MemoryStream output = new();
        Mock<Stream> destination = new(MockBehavior.Strict);
        destination.SetupGet(stream => stream.CanWrite).Returns(true);
        destination.Setup(stream => stream.Write(It.IsAny<byte[]>(), It.IsAny<int>(), It.IsAny<int>()))
            .Throws(new InvalidOperationException("Synchronous writes are not supported by the HTTP response."));
        destination.Setup(stream => stream.Flush())
            .Throws(new InvalidOperationException("Synchronous flushes are not supported by the HTTP response."));
        destination.Setup(stream => stream.WriteAsync(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .Returns((ReadOnlyMemory<byte> bytes, CancellationToken ct) => output.WriteAsync(bytes, ct));
        destination.Setup(stream => stream.FlushAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        string contentType = await transformer.CompleteAsync(destination.Object, CancellationToken.None);

        contentType.Should().Be(GenerationImageContentTypes.Png);
        using JsonDocument document = JsonDocument.Parse(output.ToArray());
        JsonElement images = document.RootElement.GetProperty("data");
        images.GetArrayLength().Should().Be(2);
        images[0].GetProperty("b64_json").GetString().Should().Be(base64Content);
        images[1].GetProperty("b64_json").GetString().Should().Be("AQIDBA==");
    }

    [Fact]
    public async Task CompleteAsync_WithMultipleImages_WritesAllImagesInResponseOrder()
    {
        byte[] imageBytes = [1, 2, 3, 4];
        byte[] duplicateImageBytes = [5, 6, 7, 8];
        string responseJson = $$"""
        {
          "choices": [
            {
              "message": {
                "content": "Created image.",
                "images": [
                  { "image_url": { "url": "data:image/webp;base64,{{Convert.ToBase64String(imageBytes)}}" } },
                  { "image_url": { "url": "data:image/png;base64,{{Convert.ToBase64String(duplicateImageBytes)}}" } }
                ]
              }
            }
          ]
        }
        """;
        byte[] responseBytes = Encoding.UTF8.GetBytes(responseJson);
        OpenRouterChatCompletionResponseTransformer transformer = new();
        using MemoryStream destination = new();

        for (int index = 0; index < responseBytes.Length; index++)
        {
            await transformer.AppendAsync(responseBytes.AsMemory(index, 1), CancellationToken.None);
        }

        string contentType = await transformer.CompleteAsync(destination, CancellationToken.None);

        contentType.Should().Be(GenerationImageContentTypes.Png);
        using JsonDocument document = JsonDocument.Parse(destination.ToArray());
        JsonElement images = document.RootElement.GetProperty("data");

        images.GetArrayLength().Should().Be(2);
        images[0].GetProperty("b64_json").GetString()
            .Should().Be(Convert.ToBase64String(imageBytes));
        images[0].GetProperty("media_type").GetString().Should().Be("image/webp");
        images[1].GetProperty("b64_json").GetString()
            .Should().Be(Convert.ToBase64String(duplicateImageBytes));
        images[1].GetProperty("media_type").GetString().Should().Be("image/png");
    }

    [Theory]
    [InlineData(GenerationImageContentTypes.Jpeg)]
    [InlineData(GenerationImageContentTypes.Webp)]
    [InlineData(GenerationImageContentTypes.Png)]
    public async Task CompleteAsync_WithSingleImage_PreservesOriginalBytesAndFormat(string contentType)
    {
        const string Base64Content = "AQIDBA==";
        using OpenRouterChatCompletionResponseTransformer transformer = new();
        using MemoryStream destination = new();
        string responseJson = JsonSerializer.Serialize(new
        {
            choices = new[]
            {
                new { message = new { images = new[] { new { image_url = new { url = $"data:{contentType};base64,{Base64Content}" } } } } }
            }
        });
        await transformer.AppendAsync(Encoding.UTF8.GetBytes(responseJson), CancellationToken.None);

        string resultContentType = await transformer.CompleteAsync(destination, CancellationToken.None);

        resultContentType.Should().Be(contentType);
        using JsonDocument document = JsonDocument.Parse(destination.ToArray());
        JsonElement images = document.RootElement.GetProperty("data");
        images.GetArrayLength().Should().Be(1);
        images[0].GetProperty("b64_json").GetString().Should().Be(Base64Content);
        images[0].GetProperty("media_type").GetString().Should().Be(contentType);
    }

    [Fact]
    public async Task CompleteAsync_WithDuplicatedContentAndReasoningImage_UsesOnlyGeneratedImages()
    {
        using OpenRouterChatCompletionResponseTransformer transformer = new();
        using MemoryStream destination = new();
        string responseJson = """
        {"choices":[{"message":{
          "content":[{"image_url":{"url":"data:image/png;base64,AQIDBA=="}}],
          "images":[{"image_url":{"url":"data:image/png;base64,AQIDBA=="}}],
          "reasoning_details":[{"image_url":{"url":"data:image/png;base64,BQYHCA=="}}]
        }}]}
        """;
        await transformer.AppendAsync(Encoding.UTF8.GetBytes(responseJson), CancellationToken.None);

        await transformer.CompleteAsync(destination, CancellationToken.None);

        using JsonDocument document = JsonDocument.Parse(destination.ToArray());
        JsonElement images = document.RootElement.GetProperty("data");
        images.GetArrayLength().Should().Be(1);
        images[0].GetProperty("b64_json").GetString().Should().Be("AQIDBA==");
    }

    [Fact]
    public async Task CompleteAsync_WithTruncatedLayerResponse_RejectsPartialBackground()
    {
        using OpenRouterChatCompletionResponseTransformer transformer = new();
        using MemoryStream destination = new();
        await transformer.AppendAsync(
            Encoding.UTF8.GetBytes($$$"""{"model":"{{{GenerationProviderModelIds.NanoBanana3}}}","choices":[{"finish_reason":"length","message":{"images":[{"image_url":{"url":"data:image/png;base64,AQIDBA=="}}]}}]}"""),
            CancellationToken.None);

        Func<Task> act = () => transformer.CompleteAsync(destination, CancellationToken.None);

        await act.Should().ThrowAsync<OpenRouterImageException>();
        destination.Length.Should().Be(0);
    }

    [Fact]
    public async Task CompleteAsync_WithOtherModelAndTruncatedText_PreservesGeneratedImage()
    {
        using OpenRouterChatCompletionResponseTransformer transformer = new();
        using MemoryStream destination = new();
        await transformer.AppendAsync(
            """{"model":"google/gemini-3.1-flash-image-preview","choices":[{"finish_reason":"length","message":{"images":[{"image_url":{"url":"data:image/png;base64,AQIDBA=="}}]}}]}"""u8.ToArray(),
            CancellationToken.None);

        string contentType = await transformer.CompleteAsync(destination, CancellationToken.None);

        contentType.Should().Be(GenerationImageContentTypes.Png);
        using JsonDocument document = JsonDocument.Parse(destination.ToArray());
        document.RootElement.GetProperty("data")[0].GetProperty("b64_json").GetString().Should().Be("AQIDBA==");
    }

    [Fact]
    public async Task CompleteAsync_WithoutImageDataUrl_ThrowsInvalidResponse()
    {
        OpenRouterChatCompletionResponseTransformer transformer = new();
        using MemoryStream destination = new();

        await transformer.AppendAsync(
            "{\"choices\":[{\"message\":{\"content\":\"No image\"}}]}"u8.ToArray(),
            CancellationToken.None);

        Func<Task> act = async () =>
            await transformer.CompleteAsync(destination, CancellationToken.None);

        OpenRouterImageException exception = (await act
            .Should()
            .ThrowAsync<OpenRouterImageException>())
            .Which;
        exception.FailureKind.Should().Be(
            ImageGenerationProviderFailureKind.InvalidResponse);
    }
}
