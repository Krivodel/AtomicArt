using System.Text;
using System.Text.Json;

using FluentAssertions;
using Xunit;

using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;
using AtomicArt.Infrastructure.Generation.OpenRouter;

namespace AtomicArt.Infrastructure.Tests.Generation.OpenRouter;

public sealed class OpenRouterChatCompletionResponseTransformerTests
{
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
