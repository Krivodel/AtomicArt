using System.Net.Http.Headers;

using AtomicArt.Application.Features.Generation.Interfaces;
using AtomicArt.Application.Features.Generation.Models;
using AtomicArt.Contracts.Generation;

namespace AtomicArt.Infrastructure.Generation.OpenAI;

internal sealed class OpenAIImageGenerationProvider(HttpClient httpClient) : IProviderStreamingImageGenerationProvider
{
    public string Provider => GenerationProviderIds.OpenAI;

    public async Task<IProviderGenerationStream> CreateStreamAsync(
        StreamingGenerationProviderContext context,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Provider != Provider || string.IsNullOrWhiteSpace(context.ProviderCredential))
        {
            throw new ImageGenerationProviderException(
                ImageGenerationProviderFailureKind.Authentication,
                "The temporary provider credential was not supplied.");
        }

        GenerationModelTransportLimitsDto limits = context.TransportLimits
            ?? throw new InvalidOperationException("The selected model has no transport limits.");
        using HttpRequestMessage request = new() { Method = HttpMethod.Post };
        await OpenAIImageRequest.PrepareAsync(request, context, ct).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.ProviderCredential.Trim());

        try
        {
            HttpResponseMessage response = await httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                ImageGenerationProviderFailureKind failure = ImageGenerationHttpStatus.GetFailureKind(response.StatusCode);
                int statusCode = (int)response.StatusCode;
                response.Dispose();

                throw new ImageGenerationProviderException(
                    failure,
                    $"OpenAI Images returned HTTP {statusCode}.");
            }

            return new OpenAIImageGenerationStream(response, limits);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ImageGenerationProviderException(
                ImageGenerationProviderFailureKind.Timeout,
                "The generation provider response timed out.");
        }
        catch (HttpRequestException)
        {
            throw new ImageGenerationProviderException(
                ImageGenerationProviderFailureKind.Unavailable,
                "The generation provider is temporarily unavailable.");
        }
    }
}
