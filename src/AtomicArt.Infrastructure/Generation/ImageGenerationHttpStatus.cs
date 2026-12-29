using System.Net;

using AtomicArt.Application.Features.Generation.Models;

namespace AtomicArt.Infrastructure.Generation;

internal static class ImageGenerationHttpStatus
{
    public static ImageGenerationProviderFailureKind GetFailureKind(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.BadRequest => ImageGenerationProviderFailureKind.RequestRejected,
            HttpStatusCode.Unauthorized => ImageGenerationProviderFailureKind.Authentication,
            HttpStatusCode.Forbidden => ImageGenerationProviderFailureKind.Authorization,
            HttpStatusCode.NotFound => ImageGenerationProviderFailureKind.ResourceNotFound,
            (HttpStatusCode)429 => ImageGenerationProviderFailureKind.RateLimited,
            HttpStatusCode.InternalServerError => ImageGenerationProviderFailureKind.InternalError,
            HttpStatusCode.BadGateway => ImageGenerationProviderFailureKind.InvalidResponse,
            HttpStatusCode.ServiceUnavailable => ImageGenerationProviderFailureKind.Unavailable,
            HttpStatusCode.GatewayTimeout => ImageGenerationProviderFailureKind.Timeout,
            _ => ImageGenerationProviderFailureKind.Unknown
        };
    }
}
