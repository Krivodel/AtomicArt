using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using AtomicArt.Desktop.Services.Paths;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

public sealed class LocalCodexSkillReferenceTool
{
    internal const string Name = "atomic_read_skill_reference";
    internal const int MaximumReferenceBytes = 256 * 1024;

    internal static string Instructions =>
        $"You may use {Name} to read the selected skill's Markdown reference documents as needed. "
        + $"Pass paths relative to the skill directory, such as {ReferencesDirectoryName}/prompting.md. "
        + "This reference-reading tool is allowed; do not run commands or modify files.";

    private const string ReferencesDirectoryName = "references";
    private const string UnavailableMessage = "The skill reference document could not be read.";
    private static readonly UTF8Encoding ReferenceEncoding = new(false, true);

    private readonly TrustedFileStreamFactory _streams;
    private readonly ILogger<LocalCodexSkillReferenceTool> _logger;

    public LocalCodexSkillReferenceTool(
        TrustedFileStreamFactory streams, ILogger<LocalCodexSkillReferenceTool> logger)
    {
        _streams = streams ?? throw new ArgumentNullException(nameof(streams));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    internal static object CreateDefinition()
    {
        return new
        {
            type = "function",
            name = Name,
            description = Instructions,
            inputSchema = new
            {
                type = "object",
                properties = new { path = new { type = "string" } },
                required = new[] { "path" },
                additionalProperties = false
            },
            deferLoading = false
        };
    }

    internal async Task<JsonElement?> TryHandleAsync(
        JsonElement request, string skillPath, string threadId, string? turnId, CancellationToken ct)
    {
        if (LocalCodexProtocol.GetOptionalString(request, "method") != "item/tool/call"
            || !request.TryGetProperty("params", out JsonElement parameters) || parameters.ValueKind != JsonValueKind.Object
            || LocalCodexProtocol.GetOptionalString(parameters, "tool") != Name
            || LocalCodexProtocol.GetOptionalString(parameters, "namespace") is not null
            || LocalCodexProtocol.GetOptionalString(parameters, "threadId") != threadId
            || LocalCodexProtocol.GetOptionalString(parameters, "turnId") is not { } requestedTurnId
            || (turnId is not null && requestedTurnId != turnId))
        {
            return null;
        }

        if (!parameters.TryGetProperty("arguments", out JsonElement arguments) || arguments.ValueKind != JsonValueKind.Object
            || arguments.EnumerateObject().Any(property => property.Name != "path")
            || LocalCodexProtocol.GetOptionalString(arguments, "path") is not { } path || string.IsNullOrWhiteSpace(path))
        {
            return CreateResult(false, "Provide a JSON object with a non-empty path string.");
        }

        try
        {
            return await ReadReferenceAsync(skillPath, path, ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _logger.LogWarning(exception, "Could not read the selected Codex skill reference document.");

            return CreateResult(false, UnavailableMessage);
        }
    }

    private static JsonElement CreateResult(bool success, string text)
    {
        return JsonSerializer.SerializeToElement(new
        {
            success,
            contentItems = new[] { new { type = "inputText", text } }
        });
    }

    private async Task<JsonElement> ReadReferenceAsync(string skillPath, string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string? skillDirectory = Path.GetDirectoryName(Path.GetFullPath(skillPath));

        if (skillDirectory is null || (Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path)))
        {
            return CreateResult(false, UnavailableMessage);
        }

        string references = Path.Combine(skillDirectory, ReferencesDirectoryName);
        string fullPath = Path.GetFullPath(Path.Combine(skillDirectory, path));

        if (!string.Equals(Path.GetExtension(fullPath), ".md", StringComparison.OrdinalIgnoreCase)
            || !TrustedPathGuard.IsInsideDirectory(references, fullPath))
        {
            return CreateResult(false, "Only Markdown files inside the selected skill's references directory are available.");
        }

        if (!_streams.TryOpenExistingFileForRead(
            fullPath, new[] { references }, skillDirectory, UnavailableMessage, out FileStream? stream, out _)
            || stream is null)
        {
            return CreateResult(false, UnavailableMessage);
        }

        await using (stream.ConfigureAwait(false))
        {
            if (stream.Length > MaximumReferenceBytes)
            {
                return CreateResult(false, "The skill reference document is too large to read.");
            }

            byte[] content = await LimitedContentReader.ReadAsync(stream, MaximumReferenceBytes, UnavailableMessage, ct)
                .ConfigureAwait(false);

            return CreateResult(true, ReferenceEncoding.GetString(content));
        }
    }
}
