namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

public sealed record LocalCodexSkill(string Id, string LocalizationKey)
{
    public const string None = "none";
    public const string ParameterName = "codexSkill";
}
