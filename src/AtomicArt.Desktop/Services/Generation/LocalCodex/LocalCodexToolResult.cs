using System.Text.Json;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal static class LocalCodexToolResult
{
    internal static bool TryReadCall(
        JsonElement request, string name, string threadId, string? turnId, out JsonElement parameters)
    {
        parameters = default;
        return LocalCodexProtocol.GetOptionalString(request, "method") == "item/tool/call"
            && request.TryGetProperty("params", out parameters)
            && parameters.ValueKind == JsonValueKind.Object
            && LocalCodexProtocol.GetOptionalString(parameters, "tool") == name
            && LocalCodexProtocol.GetOptionalString(parameters, "namespace") is null
            && LocalCodexProtocol.GetOptionalString(parameters, "threadId") == threadId
            && LocalCodexProtocol.GetOptionalString(parameters, "turnId") is { } requestedTurnId
            && (turnId is null || requestedTurnId == turnId);
    }

    internal static JsonElement Create(bool success, string text)
    {
        return JsonSerializer.SerializeToElement(new
        {
            success,
            contentItems = new[] { new { type = "inputText", text } }
        });
    }
}
