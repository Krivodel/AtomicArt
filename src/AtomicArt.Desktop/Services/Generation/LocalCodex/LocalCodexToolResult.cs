using System.Text.Json;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal static class LocalCodexToolResult
{
    internal static JsonElement Create(bool success, string text)
    {
        return JsonSerializer.SerializeToElement(new
        {
            success,
            contentItems = new[] { new { type = "inputText", text } }
        });
    }
}
