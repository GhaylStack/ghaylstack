using System.Reflection;

namespace GhaylStack.Framework.Core;

/// <summary>Preserves a durable identifier when a CLR class changes name.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class StoredNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    public static string For(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.GetCustomAttribute<StoredNameAttribute>(inherit: false)?.Name ?? type.Name;
    }
}
