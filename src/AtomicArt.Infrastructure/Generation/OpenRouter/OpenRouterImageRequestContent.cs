using System.Net;
using System.Text;
using System.Text.Json;

using AtomicArt.Application.Features.Generation.Interfaces;
using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;

namespace AtomicArt.Infrastructure.Generation.OpenRouter;

internal sealed class OpenRouterImageRequestContent : HttpContent
{
    private readonly StreamingGenerationProviderContext _context;
    private readonly byte[] _prefix;
    private readonly IReadOnlyList<byte[]> _attachmentPrefixes;
    private readonly byte[] _suffix = "]}"u8.ToArray();
    private readonly long _contentLength;

    public OpenRouterImageRequestContent(
        StreamingGenerationProviderContext context,
        string? flexProviderTag = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _prefix = CreatePrefix(context, flexProviderTag);
        _attachmentPrefixes = context.Request.Attachments
            .Select((attachment, index) => CreateAttachmentPrefix(attachment, index))
            .ToList();
        _contentLength = CalculateContentLength();
        Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        Headers.ContentLength = _contentLength;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        return SerializeToStreamCoreAsync(stream, CancellationToken.None);
    }

    protected override Task SerializeToStreamAsync(
        Stream stream,
        TransportContext? context,
        CancellationToken ct)
    {
        return SerializeToStreamCoreAsync(stream, ct);
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _contentLength;
        return true;
    }

    private async Task SerializeToStreamCoreAsync(Stream destination, CancellationToken ct)
    {
        await destination.WriteAsync(_prefix, ct).ConfigureAwait(false);

        for (int index = 0; index < _context.Request.Attachments.Count; index++)
        {
            await destination.WriteAsync(_attachmentPrefixes[index], ct).ConfigureAwait(false);
            await OpenRouterAttachmentBase64Writer.WriteAsync(
                    destination,
                    _context.Request.Attachments[index],
                    ct)
                .ConfigureAwait(false);
            await destination.WriteAsync("\"}}"u8.ToArray(), ct).ConfigureAwait(false);
        }

        await destination.WriteAsync(_suffix, ct).ConfigureAwait(false);
    }

    private static byte[] CreatePrefix(
        StreamingGenerationProviderContext context,
        string? flexProviderTag)
    {
        StringBuilder builder = new("{\"model\":");
        builder.Append(JsonSerializer.Serialize(context.ProviderModelId));
        builder.Append(",\"prompt\":");
        builder.Append(JsonSerializer.Serialize(context.Request.Prompt));
        builder.Append(",\"n\":1");

        bool isGptImageModel = GenerationProviderModelIds.IsGptImageModel(
            context.ProviderModelId);

        if (isGptImageModel)
        {
            builder.Append(",\"size\":");
            string size = GptImageSize.Resolve(context);
            builder.Append(JsonSerializer.Serialize(size));
        }
        else
        {
            builder.Append(",\"resolution\":");
            builder.Append(JsonSerializer.Serialize(context.Request.Resolution));
        }

        if (!isGptImageModel && !GenerationAspectRatios.IsAuto(context.Request.AspectRatio))
        {
            builder.Append(",\"aspect_ratio\":");
            builder.Append(JsonSerializer.Serialize(context.Request.AspectRatio));
        }

        if (context.Request.Parameters.TryGetValue(
                GenerationParameterNames.Quality,
                out JsonElement quality))
        {
            builder.Append(",\"quality\":");
            builder.Append(quality.GetRawText());
        }

        bool hasFlexProvider = !string.IsNullOrWhiteSpace(flexProviderTag);
        bool hasComplexity = context.Request.Parameters.TryGetValue(
            GenerationParameterNames.Complexity,
            out JsonElement complexity);

        if (hasFlexProvider)
        {
            builder.Append(",\"service_tier\":\"flex\"");
        }

        if (hasFlexProvider || hasComplexity)
        {
            builder.Append(",\"provider\":{");

            if (hasFlexProvider)
            {
                builder.Append("\"only\":[");
                builder.Append(JsonSerializer.Serialize(flexProviderTag));
                builder.Append("],\"allow_fallbacks\":false");
            }

            if (hasComplexity)
            {
                if (hasFlexProvider)
                {
                    builder.Append(',');
                }

                builder.Append("\"options\":{\"openai\":{\"complexity\":");
                builder.Append(complexity.GetRawText());
                builder.Append("}}");
            }

            builder.Append('}');
        }

        builder.Append(",\"input_references\":[");
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    private static byte[] CreateAttachmentPrefix(
        IGenerationAttachmentSource attachment,
        int index)
    {
        ArgumentNullException.ThrowIfNull(attachment);

        string separator = index == 0 ? string.Empty : ",";
        string dataUrlPrefix =
            $"{separator}{{\"type\":\"image_url\",\"image_url\":{{\"url\":\"data:{attachment.Metadata.ContentType};base64,";
        return Encoding.UTF8.GetBytes(dataUrlPrefix);
    }

    private long CalculateContentLength()
    {
        long length = _prefix.LongLength + _suffix.LongLength;

        for (int index = 0; index < _context.Request.Attachments.Count; index++)
        {
            long attachmentLength = _context.Request.Attachments[index].Metadata.ByteLength;
            long base64Length = OpenRouterAttachmentBase64Writer.GetEncodedLength(attachmentLength);
            length = checked(length + _attachmentPrefixes[index].LongLength + base64Length + 3L);
        }

        return length;
    }
}
