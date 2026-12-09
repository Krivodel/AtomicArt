using Microsoft.Extensions.DependencyInjection;

namespace AtomicArt.Desktop.Services;

internal static class ServiceCollectionImplementationRegistrationExtensions
{
    internal static IServiceCollection AddSharedSingletonImplementationsByConvention(
        this IServiceCollection services,
        Type serviceType,
        Type markerType,
        Func<Type, IEnumerable<Type>> findImplementationTypes)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(markerType);
        ArgumentNullException.ThrowIfNull(findImplementationTypes);

        foreach (Type implementationType in findImplementationTypes(markerType))
        {
            services.AddSharedSingletonImplementation(serviceType, implementationType);
        }

        return services;
    }

    internal static IServiceCollection AddSharedSingletonImplementation(
        this IServiceCollection services,
        Type serviceType,
        Type implementationType)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(implementationType);

        services.AddSingleton(implementationType);
        services.AddSingleton(
            serviceType,
            provider => provider.GetRequiredService(implementationType));

        return services;
    }

    internal static IServiceCollection AddSharedSingletonAliases<TImplementation>(
        this IServiceCollection services,
        params Type[] serviceTypes)
        where TImplementation : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serviceTypes);

        services.AddSingleton<TImplementation>();

        foreach (Type serviceType in serviceTypes)
        {
            ArgumentNullException.ThrowIfNull(serviceType);
            services.AddSingleton(
                serviceType,
                provider => provider.GetRequiredService<TImplementation>());
        }

        return services;
    }

    internal static IServiceCollection AddSingletonImplementations(
        this IServiceCollection services,
        Type serviceType,
        IReadOnlyCollection<Type> implementationTypes)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(implementationTypes);

        foreach (Type implementationType in implementationTypes)
        {
            ArgumentNullException.ThrowIfNull(implementationType);
            services.AddSingleton(serviceType, implementationType);
        }

        return services;
    }
}
