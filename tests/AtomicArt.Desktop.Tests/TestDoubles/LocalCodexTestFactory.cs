using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests.Services;

namespace AtomicArt.Desktop.Tests.TestDoubles;

internal static class LocalCodexTestFactory
{
    public static IEnumerable<object[]> RegisteredSkillIds => CreateSkillCatalog().Skills
        .Select(skill => new object[] { skill.Id });

    internal static LocalCodexSkillCatalog CreateSkillCatalog()
    {
        ServiceCollection services = new();
        services.AddLocalCodexSkills();
        using ServiceProvider provider = services.BuildServiceProvider();

        return provider.GetRequiredService<LocalCodexSkillCatalog>();
    }

    internal static LocalCodexAppServer CreateAppServer()
    {
        return new LocalCodexAppServer(NullLogger<LocalCodexAppServer>.Instance, CreateReferenceTool());
    }

    internal static LocalCodexImageReader CreateImageReader()
    {
        return new LocalCodexImageReader(TestApiConfiguration.CreateTrustedFileStreamFactory());
    }

    internal static LocalCodexProtocol CreateProtocol(TextReader input, TextWriter output, string? systemPrompt = null)
    {
        return new LocalCodexProtocol(input, output, CreateReferenceTool(), systemPrompt);
    }

    internal static LocalCodexSkillReferenceTool CreateReferenceTool()
    {
        return new LocalCodexSkillReferenceTool(
            TestApiConfiguration.CreateTrustedFileStreamFactory(), NullLogger<LocalCodexSkillReferenceTool>.Instance);
    }
}
