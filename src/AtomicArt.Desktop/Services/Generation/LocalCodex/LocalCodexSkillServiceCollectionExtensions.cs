using Microsoft.Extensions.DependencyInjection;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal static class LocalCodexSkillServiceCollectionExtensions
{
    internal static IServiceCollection AddLocalCodexSkills(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSharedSingletonImplementationsByConvention(
            typeof(ILocalCodexSkillDefinition),
            typeof(ILocalCodexSkillDefinition),
            type => DesktopTypeDiscovery.FindPublicImplementations(type));
        services.AddSingleton<LocalCodexSkillCatalog>();

        return services;
    }
}
