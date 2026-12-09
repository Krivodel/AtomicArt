using Microsoft.Extensions.DependencyInjection;

using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests.TestDoubles;

namespace AtomicArt.Desktop.Tests.Services.Generation.LocalCodex;

public sealed class LocalCodexSkillCatalogTests
{
    [Fact]
    public void Constructor_WithAdditionalDefinitions_CreatesAnIndependentOrderedSnapshot()
    {
        TestLocalCodexSkillDefinition first = new("alpha", "Test.Skills.Alpha");
        TestLocalCodexSkillDefinition second = new("zeta", "Test.Skills.Zeta");
        List<ILocalCodexSkillDefinition> definitions = [second, first];

        LocalCodexSkillCatalog catalog = new(definitions);
        definitions.Clear();

        catalog.Skills.Select(skill => skill.Id).Should().Equal(first.Id, second.Id);
        catalog.Find(first.Id).Should().Be(new LocalCodexSkill(first.Id, first.LocalizationKey));
        catalog.Find(second.Id).Should().Be(new LocalCodexSkill(second.Id, second.LocalizationKey));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(LocalCodexSkill.None)]
    [InlineData("removed-skill")]
    [InlineData("IMAGEGEN")]
    public void Find_WithUnregisteredChoice_ReturnsNoSkill(string? id)
    {
        LocalCodexSkillCatalog catalog = LocalCodexTestFactory.CreateSkillCatalog();

        LocalCodexSkill? skill = catalog.Find(id);

        skill.Should().BeNull();
    }

    [Theory]
    [InlineData("", "Test.Skills.Name")]
    [InlineData(" ", "Test.Skills.Name")]
    [InlineData(LocalCodexSkill.None, "Test.Skills.Name")]
    [InlineData("test-skill", "")]
    [InlineData("test-skill", " ")]
    public void Constructor_WithInvalidDefinition_RejectsTheRegistration(string id, string localizationKey)
    {
        ILocalCodexSkillDefinition[] definitions = [new TestLocalCodexSkillDefinition(id, localizationKey)];

        Action create = () => new LocalCodexSkillCatalog(definitions);

        create.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Constructor_WithDuplicateIds_RejectsAmbiguousRegistrations()
    {
        ILocalCodexSkillDefinition[] definitions =
        [
            new TestLocalCodexSkillDefinition("test-skill", "Test.Skills.First"),
            new TestLocalCodexSkillDefinition("test-skill", "Test.Skills.Second")
        ];

        Action create = () => new LocalCodexSkillCatalog(definitions);

        create.Should().Throw<ArgumentException>().WithMessage("*test-skill*");
    }

    [Fact]
    public void AddLocalCodexSkills_WithApplicationDefinitions_DiscoversAndSharesAllImplementations()
    {
        ServiceCollection services = new();
        services.AddLocalCodexSkills();
        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        ILocalCodexSkillDefinition[] definitions = provider.GetServices<ILocalCodexSkillDefinition>().ToArray();
        LocalCodexSkillCatalog catalog = provider.GetRequiredService<LocalCodexSkillCatalog>();

        definitions.Select(definition => definition.GetType()).Should()
            .BeEquivalentTo(DesktopTypeDiscovery.FindPublicImplementations(typeof(ILocalCodexSkillDefinition)));
        definitions.OfType<ImageGenCodexSkillDefinition>().Should().ContainSingle().Which.Should()
            .BeSameAs(provider.GetRequiredService<ImageGenCodexSkillDefinition>());
        catalog.Skills.Should().BeEquivalentTo(definitions.Select(definition =>
            new LocalCodexSkill(definition.Id, definition.LocalizationKey)));
    }
}
