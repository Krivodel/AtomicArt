using System.Text.Json;

namespace AtomicArt.Infrastructure.Generation;

internal static class ImageApiResponse
{
    public static JsonElement ReadImages(JsonElement root, Func<string, Exception> invalidResponse)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("data", out JsonElement images)
            || images.ValueKind != JsonValueKind.Array
            || images.GetArrayLength() == 0)
        {
            throw invalidResponse("The image response did not contain images.");
        }

        foreach (JsonElement image in images.EnumerateArray())
        {
            if (image.ValueKind != JsonValueKind.Object
                || !image.TryGetProperty("b64_json", out JsonElement imageData)
                || imageData.ValueKind != JsonValueKind.String)
            {
                throw invalidResponse("The image response contains invalid image data.");
            }
        }

        return images;
    }
}
