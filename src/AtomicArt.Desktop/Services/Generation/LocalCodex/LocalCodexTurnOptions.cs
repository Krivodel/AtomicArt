namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

public sealed record LocalCodexTurnOptions(
    string? ModelId, string? ModelDisplayName, string? ReasoningEffort, string? SkillId = null);
