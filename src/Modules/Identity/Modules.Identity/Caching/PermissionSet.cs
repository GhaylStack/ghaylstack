using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace GhaylStack.Modules.Identity.Caching;

[ImmutableObject(true)]
internal sealed class PermissionSet
{
    public static PermissionSet Empty { get; } = new([]);

    [JsonConstructor]
    public PermissionSet(ImmutableArray<string> values)
    {
        Values = values.IsDefault ? [] : values;
    }

    public ImmutableArray<string> Values { get; }

    public bool Contains(string permission) => Values.Contains(permission, StringComparer.Ordinal);
}
