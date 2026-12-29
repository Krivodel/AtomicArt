using System.Buffers;
using System.Text.Json;

using AtomicArt.Application.Features.Generation.Interfaces;
using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;

namespace AtomicArt.Infrastructure.Generation.OpenAI;

internal sealed class OpenAIImageGenerationStream(
    HttpResponseMessage response,
    GenerationModelTransportLimitsDto limits) : IProviderGenerationStream
{
    public string ContentType => "application/json";
    public ProviderGenerationSummary? Summary { get; private set; }

    private const int ResponseBufferSize = 64 * 1024;

    public async Task CopyToAsync(Stream destination, long maximumBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destination);

        using JsonStreamingResponseFilter filter = new(
            new Dictionary<string, (string ReplacementValue, bool Sanitize)>(StringComparer.Ordinal)
            {
                ["b64_json"] = (string.Empty, false),
                ["encrypted_edit_state"] = (string.Empty, true)
            },
            limits.MaxStatisticsBytes,
            InvalidResponse);
        long remaining = Math.Min(limits.MaxResponseBytes, maximumBytes);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(ResponseBufferSize);

        try
        {
            Stream input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            int read;

            while ((read = await input.ReadAsync(buffer.AsMemory(0, ResponseBufferSize), ct).ConfigureAwait(false)) > 0)
            {
                remaining -= read;

                if (remaining < 0)
                {
                    throw InvalidResponse("The generation provider response exceeded its limit.");
                }

                int written = filter.AppendAndSanitize(buffer.AsSpan(0, read));
                await destination.WriteAsync(buffer.AsMemory(0, written), ct).ConfigureAwait(false);
            }

            using JsonDocument document = JsonDocument.Parse(
                filter.Complete(),
                new JsonDocumentOptions { MaxDepth = limits.MaxStructureDepth });
            JsonElement root = document.RootElement;
            int count = ImageApiResponse.ReadImages(root, InvalidResponse).GetArrayLength();

            if (count > limits.MaxResultCount
                || (root.TryGetProperty("output_format", out JsonElement format)
                    && (format.ValueKind != JsonValueKind.String || !format.ValueEquals("png"))))
            {
                throw InvalidResponse("Unexpected image count or format.");
            }

            Summary = new ProviderGenerationSummary(
                "completed",
                count,
                Enumerable.Repeat(GenerationImageContentTypes.Png, count).ToArray(),
                ReadUsage(root));
        }
        catch (JsonException)
        {
            throw InvalidResponse("The generation provider returned malformed JSON.");
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException && !ct.IsCancellationRequested)
        {
            throw InvalidResponse("The generation provider response was interrupted.");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public ValueTask DisposeAsync()
    {
        response.Dispose();

        return ValueTask.CompletedTask;
    }

    private static GenerationUsageDto? ReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out JsonElement usage)
            || !TryReadTokenCount(usage, "total_tokens", out int total)
            || !TryReadTokenCount(usage, "input_tokens", out int input)
            || !TryReadTokenCount(usage, "output_tokens", out int output))
        {
            return null;
        }

        IReadOnlyList<GenerationModalityTokensDto>? inputDetails = null;

        if (usage.TryGetProperty("input_tokens_details", out JsonElement details)
            && TryReadTokenCount(details, "image_tokens", out int imageTokens)
            && TryReadTokenCount(details, "text_tokens", out int textTokens))
        {
            inputDetails =
            [
                new(GenerationUsageModalityNames.Image, imageTokens),
                new(GenerationUsageModalityNames.Text, textTokens)
            ];
        }

        return new GenerationUsageDto(total, input, output, inputDetails);
    }

    private static bool TryReadTokenCount(JsonElement element, string name, out int tokens)
    {
        tokens = 0;

        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out JsonElement count)
            && count.ValueKind == JsonValueKind.Number
            && count.TryGetInt32(out tokens)
            && tokens >= 0;
    }

    private static ImageGenerationProviderException InvalidResponse(string message)
    {
        return new ImageGenerationProviderException(ImageGenerationProviderFailureKind.InvalidResponse, message);
    }
}
