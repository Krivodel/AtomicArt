using System.Text.Json;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal sealed class LocalCodexImageOutput
{
    internal const string ToolName = "atomic_attach_images";

    internal IReadOnlyList<JsonElement> Images => _images;
    internal IReadOnlyList<string> ImageFilePaths => _imageFilePaths;

    private readonly List<JsonElement> _images = [];
    private readonly List<string> _imageFilePaths = [];
    private readonly Dictionary<string, JsonElement> _availableImages =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly HashSet<string> _generatedIds = new(StringComparer.Ordinal);
    private long _encodedLength;
    private int _generatedCount;
    private bool _hasExplicitAttachments;

    internal LocalCodexImageOutput(IReadOnlyList<object> inputs)
    {
        IEnumerable<string> paths = inputs.Select(input => JsonSerializer.SerializeToElement(input))
            .Where(input => LocalCodexProtocol.GetOptionalString(input, "type") == "localImage")
            .Select(input => LocalCodexProtocol.GetOptionalString(input, "path"))
            .OfType<string>();

        foreach (string path in paths)
        {
            RegisterImageFile(path);
        }
    }

    internal object CreateDefinition()
    {
        return new
        {
            type = "function",
            name = ToolName,
            description = "Attach image files to the response in the listed order. Accepts paths of input images, generated images, and images opened with the image viewer. When used, only explicitly attached images are returned.",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    paths = new
                    {
                        type = "array",
                        items = new { type = "string" },
                        minItems = 1,
                        maxItems = ProviderResponseImageBuffer.MaximumImageCount
                    }
                },
                required = new[] { "paths" },
                additionalProperties = false
            },
            deferLoading = false
        };
    }

    internal void RecordGeneratedImage(JsonElement image)
    {
        if (LocalCodexProtocol.GetOptionalString(image, "id") is { } id && !_generatedIds.Add(id))
        {
            return;
        }

        _encodedLength += LocalCodexProtocol.GetOptionalString(image, "result")?.Length ?? 0;

        if (_generatedCount >= ProviderResponseImageBuffer.MaximumImageCount
            || _encodedLength > LocalCodexImageLimits.MaximumResponseBase64Length)
        {
            throw LocalCodexImageReader.CreateInvalidImageException();
        }

        _generatedCount++;

        if (LocalCodexProtocol.GetOptionalString(image, "savedPath") is { } path
            && GetFullImagePath(path) is { } fullPath)
        {
            _availableImages[fullPath] = image.Clone();
        }

        if (!_hasExplicitAttachments)
        {
            _images.Add(image.Clone());
        }
    }

    internal void RecordViewedImage(JsonElement image)
    {
        if (LocalCodexProtocol.GetOptionalString(image, "path") is { } path)
        {
            RegisterImageFile(path);
        }
    }

    internal JsonElement? TryHandle(JsonElement request, string threadId, string? turnId)
    {
        if (LocalCodexProtocol.GetOptionalString(request, "method") != "item/tool/call"
            || !request.TryGetProperty("params", out JsonElement parameters)
            || parameters.ValueKind != JsonValueKind.Object
            || LocalCodexProtocol.GetOptionalString(parameters, "tool") != ToolName
            || LocalCodexProtocol.GetOptionalString(parameters, "namespace") is not null
            || LocalCodexProtocol.GetOptionalString(parameters, "threadId") != threadId
            || LocalCodexProtocol.GetOptionalString(parameters, "turnId") is not { } requestedTurnId
            || (turnId is not null && requestedTurnId != turnId))
        {
            return null;
        }

        if (!parameters.TryGetProperty("arguments", out JsonElement arguments)
            || arguments.ValueKind != JsonValueKind.Object
            || arguments.EnumerateObject().Any(property => property.Name != "paths")
            || !arguments.TryGetProperty("paths", out JsonElement paths)
            || paths.ValueKind != JsonValueKind.Array
            || paths.GetArrayLength() == 0
            || paths.GetArrayLength() > ProviderResponseImageBuffer.MaximumImageCount - (_hasExplicitAttachments ? _images.Count : 0))
        {
            return LocalCodexToolResult.Create(false, "Provide a non-empty paths array of image file paths.");
        }

        List<JsonElement> selected = [];

        foreach (JsonElement file in paths.EnumerateArray())
        {
            if (file.ValueKind != JsonValueKind.String || file.GetString() is not { } path
                || GetFullImagePath(path) is not { } fullPath
                || !_availableImages.TryGetValue(fullPath, out JsonElement image))
            {
                return LocalCodexToolResult.Create(false, "Use an input image, a generated image, or open the image with the image viewer first.");
            }

            selected.Add(image);
        }

        if (!_hasExplicitAttachments)
        {
            _images.Clear();
            _hasExplicitAttachments = true;
        }

        _images.AddRange(selected);
        return LocalCodexToolResult.Create(true, $"Attached {selected.Count} images.");
    }

    private static string? GetFullImagePath(string path)
    {
        return Path.IsPathFullyQualified(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
            ? Path.GetFullPath(path)
            : null;
    }

    private void RegisterImageFile(string path)
    {
        if (GetFullImagePath(path) is not { } fullPath)
        {
            return;
        }

        if (_availableImages.ContainsKey(fullPath))
        {
            return;
        }

        _availableImages.Add(fullPath, JsonSerializer.SerializeToElement(new { imageFileIndex = _imageFilePaths.Count }));
        _imageFilePaths.Add(fullPath);
    }
}
