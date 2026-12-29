using System.Net;

using AtomicArt.Application.Features.Generation.Models;

namespace AtomicArt.Infrastructure.Generation.OpenRouter;

internal sealed class OpenRouterImageFailureClassifier
{
    public ImageGenerationProviderFailureKind GetFailureKind(HttpStatusCode statusCode)
    {
        return ImageGenerationHttpStatus.GetFailureKind(statusCode);
    }

    public bool IsRetryable(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;
    }
}
