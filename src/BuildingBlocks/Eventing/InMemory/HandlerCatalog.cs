using GhaylStack.Framework.Eventing.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Eventing.InMemory;

/// <summary>
/// Framework registrations expose concrete scoped services for independent activation.
/// Preserve exact registration order and fall back to the container for custom factories.
/// </summary>
internal sealed class HandlerCatalog
{
    private readonly Dictionary<Type, Type[]> _implementations;

    internal HandlerCatalog(IServiceCollection services)
    {
        var directlyResolvable = services.Where(x => !x.IsKeyedService && x.ServiceType == x.ImplementationType)
            .Select(x => x.ServiceType).ToHashSet();
        _implementations = services.Where(x => !x.IsKeyedService && IsContract(x.ServiceType))
            .GroupBy(x => x.ServiceType)
            .Where(group => group.All(x => x.ImplementationType is { } type && directlyResolvable.Contains(type)))
            .ToDictionary(group => group.Key, group => group.Select(x => x.ImplementationType!).ToArray());
    }

    internal Type[]? For(Type contract) => _implementations.GetValueOrDefault(contract);

    internal static bool IsContract(Type type) => type.IsConstructedGenericType
        && type.GetGenericTypeDefinition() == typeof(IIntegrationEventHandler<>)
        && !type.ContainsGenericParameters;
}
