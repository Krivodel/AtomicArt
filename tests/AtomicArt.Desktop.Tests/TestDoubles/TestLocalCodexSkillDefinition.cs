using AtomicArt.Desktop.Services.Generation.LocalCodex;

namespace AtomicArt.Desktop.Tests.TestDoubles;

internal sealed record TestLocalCodexSkillDefinition(string Id, string LocalizationKey) : ILocalCodexSkillDefinition;
