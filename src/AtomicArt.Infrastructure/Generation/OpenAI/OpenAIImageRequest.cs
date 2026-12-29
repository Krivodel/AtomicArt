using System.Net.Http.Headers;
using System.Net.Http.Json;

using AtomicArt.Application.Features.Generation.Interfaces;
using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;

namespace AtomicArt.Infrastructure.Generation.OpenAI;

internal static class OpenAIImageRequest
{
    internal static async Task PrepareAsync(
        HttpRequestMessage message,
        StreamingGenerationProviderContext context,
        CancellationToken ct)
    {
        StreamingImageGenerationRequest request = context.Request;
        Dictionary<string, string> fields = new(StringComparer.Ordinal)
        {
            ["model"] = context.ProviderModelId,
            ["prompt"] = request.Prompt,
            ["size"] = GptImageSize.Resolve(context),
            ["quality"] = request.Parameters[GenerationParameterNames.Quality].GetString() ?? "auto",
            ["complexity"] = request.Parameters[GenerationParameterNames.Complexity].GetString() ?? "high",
            ["background"] = request.Parameters[GenerationParameterNames.Background].GetString() ?? "auto",
            ["output_format"] = "png",
            ["moderation"] = "low"
        };

        if (request.Attachments.Count == 0)
        {
            message.RequestUri = new Uri("generations", UriKind.Relative);
            message.Content = JsonContent.Create(fields);
            return;
        }

        MultipartFormDataContent content = new();
        message.RequestUri = new Uri("edits", UriKind.Relative);
        message.Content = content;

        foreach ((string name, string value) in fields)
        {
            content.Add(new StringContent(value), name);
        }

        foreach (IGenerationAttachmentSource source in request.Attachments)
        {
            await AddImageAsync(content, "image[]", source, ct).ConfigureAwait(false);
        }

        if (request.EditLayer is { } layer)
        {
            string field = layer.Metadata.EditLayer switch
            {
                GenerationEditLayerKind.Mask => "mask",
                GenerationEditLayerKind.Markup => "markup",
                _ => throw new InvalidOperationException("Unsupported image edit layer.")
            };
            await AddImageAsync(content, field, layer, ct).ConfigureAwait(false);
        }
    }

    private static async Task AddImageAsync(
        MultipartFormDataContent content,
        string name,
        IGenerationAttachmentSource source,
        CancellationToken ct)
    {
        GenerationAttachmentMetadataDto descriptor = source.Metadata;
        string extension = GenerationImageFileFormats.All
            .First(format => format.ContentType == descriptor.ContentType).Extensions[0];
        StreamContent file = new(await source.OpenReadAsync(ct).ConfigureAwait(false));
        file.Headers.ContentType = new MediaTypeHeaderValue(descriptor.ContentType);
        content.Add(file, name, $"image-{descriptor.Index}{extension}");
    }
}
