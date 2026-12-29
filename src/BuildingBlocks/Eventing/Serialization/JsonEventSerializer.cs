using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using GhaylStack.Framework.Eventing.Abstractions;

namespace GhaylStack.Framework.Eventing.Serialization;

public sealed class JsonEventSerializer : IEventSerializer
{
    private static readonly ConcurrentDictionary<string, Type> KnownContracts = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public string Serialize(IIntegrationEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        return JsonSerializer.Serialize(@event, @event.GetType(), Format);
    }

    public IIntegrationEvent? Deserialize(string payload, string eventTypeName)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(eventTypeName);
        var type = KnownContracts.TryGetValue(eventTypeName, out var known) ? known : ResolveEvent(eventTypeName);
        if (type is null || type.IsAbstract || type.ContainsGenericParameters || !typeof(IIntegrationEvent).IsAssignableFrom(type))
        {
            return null;
        }

        // Cache canonical names only. Historical version strings cannot grow the cache.
        if (known is null)
        {
            KnownContracts.TryAdd(type.AssemblyQualifiedName!, type);
        }

        // Deliberately preserve JsonException for corrupt payloads of known contracts.
        return (IIntegrationEvent?)JsonSerializer.Deserialize(payload, type, Format);
    }

    private static Type? ResolveEvent(string name)
    {
        try
        {
            // Never load a plugin from a persisted string. The host loads the contracts it supports.
            return Type.GetType(name, ResolveAssembly, ResolveType, throwOnError: false);
        }
        catch (Exception ex) when (ex is ArgumentException or TypeLoadException or FileLoadException or FileNotFoundException)
        {
            return null;
        }
    }

    private static Assembly? ResolveAssembly(AssemblyName requested)
    {
        Assembly? compatible = null;
        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            var actual = loaded.GetName();
            if (!string.Equals(requested.Name, actual.Name, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(requested.CultureName ?? string.Empty, actual.CultureName ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                || !(requested.GetPublicKeyToken() ?? []).AsSpan().SequenceEqual(actual.GetPublicKeyToken() ?? []))
            {
                continue;
            }

            if (actual.Version == requested.Version)
            {
                return loaded;
            }

            compatible = loaded;
        }

        return compatible;
    }

    private static Type? ResolveType(Assembly? assembly, string typeName, bool ignoreCase)
    {
        if (assembly is not null)
        {
            return assembly.GetType(typeName, throwOnError: false, ignoreCase);
        }

        var matches = AppDomain.CurrentDomain.GetAssemblies()
            .Select(item => item.GetType(typeName, throwOnError: false, ignoreCase))
            .OfType<Type>().Distinct().Take(2).ToArray();
        return matches is [var unique] ? unique : null;
    }
}
