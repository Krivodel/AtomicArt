namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

public sealed class ImageGenCodexSkillDefinition : ILocalCodexSkillDefinition
{
    public const string SkillId = "imagegen";
    public const string NameLocalizationKey = "Generation.Skill.ImageGen";

    public string Id => SkillId;
    public string LocalizationKey => NameLocalizationKey;
}
