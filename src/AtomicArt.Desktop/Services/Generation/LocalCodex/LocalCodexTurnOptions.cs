namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

public sealed record LocalCodexTurnOptions(
    string? ModelId, string? ModelDisplayName, string? ReasoningEffort, ImageModelOption? ApiImageModel = null)
{
    internal const string ImageSourceParameter = "codexImageSource";
    internal const string ImageGenSkill = "imagegen";

    internal string? SkillId => ApiImageModel is null ? ImageGenSkill : null;
}
