using System.Text.Json;

using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;

namespace AtomicArt.Infrastructure.Generation.OpenRouter;

internal sealed class OpenRouterChatCompletionResponseTransformer : IDisposable
{
    private readonly MemoryStream _response = new();

    public Task AppendAsync(ReadOnlyMemory<byte> responseBytes, CancellationToken ct)
    {
        return _response.WriteAsync(responseBytes, ct).AsTask();
    }

    public async Task<string> CompleteAsync(Stream destination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destination);

        using JsonDocument document = JsonDocument.Parse(
            _response.GetBuffer().AsMemory(0, checked((int)_response.Length)));

        List<(string ContentType, string Base64Content)> images = [];

        if (document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("choices", out JsonElement choices)
            && choices.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement choice in choices.EnumerateArray())
            {
                if (choice.ValueKind != JsonValueKind.Object
                    || !choice.TryGetProperty("message", out JsonElement message)
                    || message.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (document.RootElement.TryGetProperty("model", out JsonElement model)
                    && model.ValueKind == JsonValueKind.String
                    && string.Equals(model.GetString(), GenerationProviderModelIds.NanoBanana3, StringComparison.Ordinal)
                    && choice.TryGetProperty("finish_reason", out JsonElement finishReason)
                    && finishReason.ValueKind == JsonValueKind.String
                    && string.Equals(finishReason.GetString(), "length", StringComparison.Ordinal))
                {
                    throw new OpenRouterImageException(
                        ImageGenerationProviderFailureKind.InvalidResponse,
                        "The OpenRouter image response was truncated at its output token limit.");
                }

                if (message.TryGetProperty("images", out JsonElement messageImages)
                    && messageImages.ValueKind == JsonValueKind.Array
                    && messageImages.GetArrayLength() > 0)
                {
                    FindImages(messageImages, images, ct);
                }
                else if (message.TryGetProperty("content", out JsonElement content))
                {
                    FindImages(content, images, ct);
                }
            }
        }

        if (images.Count == 0)
        {
            throw new OpenRouterImageException(
                ImageGenerationProviderFailureKind.InvalidResponse,
                "The OpenRouter chat response did not contain an image data URL.");
        }

        await using Utf8JsonWriter writer = new(destination);
        writer.WriteStartObject();
        writer.WriteStartArray("data");

        foreach ((string contentType, string base64Content) in images)
        {
            ct.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            writer.WriteString("b64_json", base64Content);
            writer.WriteString("media_type", contentType);
            writer.WriteEndObject();
            await writer.FlushAsync(ct).ConfigureAwait(false);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        await writer.FlushAsync(ct).ConfigureAwait(false);

        return images.Count == 1 ? images[0].ContentType : GenerationImageContentTypes.Png;
    }

    public void Dispose()
    {
        _response.Dispose();
    }

    private static void FindImages(
        JsonElement element,
        List<(string ContentType, string Base64Content)> images,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("thought", out JsonElement thought)
                && thought.ValueKind == JsonValueKind.True)
            {
                return;
            }

            foreach (JsonProperty property in element.EnumerateObject())
            {
                FindImages(property.Value, images, ct);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                FindImages(item, images, ct);
            }

            return;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return;
        }

        string? value = element.GetString();

        if (value is not null
            && TryParseImageDataUrl(value, out string? contentType, out string? base64Content)
            && contentType is not null
            && base64Content is not null)
        {
            images.Add((contentType, base64Content));
        }
    }

    private static bool TryParseImageDataUrl(
        string value,
        out string? contentType,
        out string? base64Content)
    {
        const string DataUrlPrefix = "data:";
        const string Base64Separator = ";base64,";
        contentType = null;
        base64Content = null;

        if (!value.StartsWith(DataUrlPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int separatorIndex = value.IndexOf(
            Base64Separator,
            DataUrlPrefix.Length,
            StringComparison.OrdinalIgnoreCase);

        if (separatorIndex <= DataUrlPrefix.Length
            || separatorIndex + Base64Separator.Length >= value.Length)
        {
            return false;
        }

        string candidateContentType = value[
            DataUrlPrefix.Length..separatorIndex];

        if (!IsSupportedContentType(candidateContentType))
        {
            return false;
        }

        contentType = candidateContentType;
        base64Content = value[(separatorIndex + Base64Separator.Length)..];
        return true;
    }

    private static bool IsSupportedContentType(string contentType)
    {
        return GenerationImageFileFormats.All.Any(format =>
            string.Equals(format.ContentType, contentType, StringComparison.Ordinal));
    }
}
