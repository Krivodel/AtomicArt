using System.Text.Json;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal sealed class LocalCodexTurnRecorder
{
    internal GenerationChatSkill? Skill { get; set; }

    private readonly List<GenerationChatToolEvent> _events = [];
    private readonly HashSet<string> _toolIds = new(StringComparer.Ordinal);

    internal static JsonElement GetImageMetadata(JsonElement item)
    {
        Dictionary<string, JsonElement> metadata = item.EnumerateObject()
            .Where(property => property.Name != "result")
            .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);

        return JsonSerializer.SerializeToElement(metadata);
    }

    internal void Record(string method, JsonElement parameters)
    {
        if (method is "item/started" or "item/completed")
        {
            JsonElement item = parameters.GetProperty("item");
            string? type = LocalCodexProtocol.GetOptionalString(item, "type");
            if (type is not ("commandExecution" or "fileChange" or "mcpToolCall" or "dynamicToolCall"
                or "collabAgentToolCall" or "subAgentActivity" or "webSearch" or "imageView"
                or "imageGeneration" or "functionCallOutput" or "sleep"))
            {
                return;
            }

            if (LocalCodexProtocol.GetOptionalString(item, "id") is { } id)
            {
                _toolIds.Add(id);
            }

            if (type == "imageGeneration" && item.TryGetProperty("result", out _))
            {
                parameters = RemoveImageContent(parameters, item);
            }
        }
        else if (!method.StartsWith("item/", StringComparison.Ordinal)
            || LocalCodexProtocol.GetOptionalString(parameters, "itemId") is not { } itemId
            || !_toolIds.Contains(itemId))
        {
            return;
        }

        _events.Add(new GenerationChatToolEvent(method, DateTime.UtcNow, parameters.Clone()));
    }

    internal IReadOnlyList<GenerationChatToolEvent>? CreateSnapshot()
    {
        return _events.Count == 0 ? null : Array.AsReadOnly(_events.ToArray());
    }

    internal GenerationChatResult? CreateResult(GenerationChatResult? reply = null)
    {
        if (reply is null && _events.Count == 0 && Skill is null)
        {
            return null;
        }

        return (reply ?? new GenerationChatResult(string.Empty, null)) with
        {
            ToolEvents = CreateSnapshot() ?? reply?.ToolEvents,
            Skill = Skill ?? reply?.Skill
        };
    }

    private static JsonElement RemoveImageContent(JsonElement parameters, JsonElement item)
    {
        Dictionary<string, JsonElement> recorded = parameters.EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);
        recorded["item"] = GetImageMetadata(item);

        return JsonSerializer.SerializeToElement(recorded);
    }
}
