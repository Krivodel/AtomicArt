using System.Text.Json;

using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;

namespace AtomicArt.Infrastructure.Generation.OpenRouter;

internal sealed class OpenRouterImageResponseMetadataReader : IDisposable
{
    private readonly JsonStreamingResponseFilter _filter;
    private readonly int _maximumStructureDepth;

    public OpenRouterImageResponseMetadataReader(int maximumMetadataBytes, int maximumStructureDepth)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumStructureDepth, 1);
        _maximumStructureDepth = maximumStructureDepth;
        _filter = new JsonStreamingResponseFilter(
            new Dictionary<string, (string ReplacementValue, bool Sanitize)>(StringComparer.Ordinal)
            {
                ["b64_json"] = (string.Empty, false)
            },
            maximumMetadataBytes,
            CreateInvalidResponseException);
    }

    public void Append(ReadOnlySpan<byte> responseBytes)
    {
        _filter.Append(responseBytes);
    }

    public string ReadContentType()
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(
                _filter.Complete(),
                new JsonDocumentOptions { MaxDepth = _maximumStructureDepth });
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("data", out JsonElement images)
                || images.ValueKind != JsonValueKind.Array
                || images.GetArrayLength() == 0)
            {
                throw CreateInvalidResponseException("The OpenRouter image response did not contain images.");
            }

            string contentType = GenerationImageContentTypes.Png;

            foreach (JsonElement image in images.EnumerateArray())
            {
                if (image.ValueKind != JsonValueKind.Object
                    || !image.TryGetProperty("b64_json", out JsonElement imageData)
                    || imageData.ValueKind != JsonValueKind.String)
                {
                    throw CreateInvalidResponseException("The OpenRouter image response contains invalid image data.");
                }

                if (!image.TryGetProperty("media_type", out JsonElement mediaType))
                {
                    contentType = GenerationImageContentTypes.Png;
                    continue;
                }

                string? declaredContentType = mediaType.ValueKind == JsonValueKind.String ? mediaType.GetString() : null;

                if (!GenerationImageFileFormats.All.Any(format =>
                        string.Equals(format.ContentType, declaredContentType, StringComparison.Ordinal)))
                {
                    throw CreateInvalidResponseException("The OpenRouter image response declared an unsupported image type.");
                }

                contentType = declaredContentType
                    ?? throw CreateInvalidResponseException("The OpenRouter image type is missing.");
            }

            return images.GetArrayLength() == 1 ? contentType : GenerationImageContentTypes.Png;
        }
        catch (JsonException exception)
        {
            throw new OpenRouterImageException(
                ImageGenerationProviderFailureKind.InvalidResponse,
                "The OpenRouter image response contained malformed JSON.",
                false,
                exception);
        }
    }

    public void Dispose()
    {
        _filter.Dispose();
    }

    private static OpenRouterImageException CreateInvalidResponseException(string message)
    {
        return new OpenRouterImageException(ImageGenerationProviderFailureKind.InvalidResponse, message);
    }
}
