using Microsoft.Extensions.DependencyInjection;

using Moq;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Paths;
using AtomicArt.Desktop.Tests.Services;

namespace AtomicArt.Desktop.Tests.Common;

internal static class DesktopTestServiceCollectionExtensions
{
    internal static void AddMainWindowTestServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(TestApiConfiguration.Create());
        services.AddIsolatedDesktopServices();
        services.AddSingleton(Mock.Of<ITrayService>(tray => tray.IsExitRequested));
    }

    internal static void AddIsolatedDesktopServices(this IServiceCollection services, string? dataRoot = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        string root = dataRoot ?? DesktopTestDirectories.CreateUniqueDirectoryPath();
        services.AddSingleton(new AtomicArtDataPathProvider(root));
        services.AddDesktopServices();
        services.AddSingleton(new AtomicArtDataRootBootstrapStore(Path.Combine(root, "Bootstrap"), root));
    }
}
