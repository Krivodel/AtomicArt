using System.Text.Json;

namespace AtomicArt.Desktop.Services.Generation;

public sealed record GenerationChatToolEvent(string Method, DateTime ReceivedAtUtc, JsonElement Parameters);
