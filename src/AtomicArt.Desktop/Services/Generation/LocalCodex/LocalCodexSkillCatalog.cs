namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

public sealed class LocalCodexSkillCatalog
{
    public IReadOnlyList<LocalCodexSkill> Skills { get; }

    private readonly Dictionary<string, LocalCodexSkill> _skills;

    public LocalCodexSkillCatalog(IEnumerable<ILocalCodexSkillDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        _skills = new Dictionary<string, LocalCodexSkill>(StringComparer.Ordinal);

        foreach (ILocalCodexSkillDefinition definition in definitions)
        {
            ArgumentNullException.ThrowIfNull(definition);
            ArgumentException.ThrowIfNullOrWhiteSpace(definition.Id, nameof(definitions));
            ArgumentException.ThrowIfNullOrWhiteSpace(definition.LocalizationKey, nameof(definitions));

            if (definition.Id == LocalCodexSkill.None)
            {
                throw new ArgumentException("The no-skill choice cannot be registered as a Codex skill.", nameof(definitions));
            }

            LocalCodexSkill skill = new(definition.Id, definition.LocalizationKey);

            if (!_skills.TryAdd(skill.Id, skill))
            {
                throw new ArgumentException($"The Codex skill '{skill.Id}' is registered more than once.", nameof(definitions));
            }
        }

        Skills = Array.AsReadOnly(_skills.Values.OrderBy(skill => skill.Id, StringComparer.Ordinal).ToArray());
    }

    public LocalCodexSkill? Find(string? id)
    {
        return id is not null && _skills.TryGetValue(id, out LocalCodexSkill? skill) ? skill : null;
    }
}
