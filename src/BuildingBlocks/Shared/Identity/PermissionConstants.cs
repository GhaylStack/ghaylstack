using System.Collections.ObjectModel;

namespace GhaylStack.Framework.Shared.Constants;

public record GhaylPermission(
    string Description,
    string Action,
    string Resource,
    bool IsBasic = false,
    bool IsRoot = false)
{
    public string Name => NameFor(Action, Resource);

    public static string NameFor(string action, string resource) => $"Permissions.{resource}.{action}";
}

/// <summary>Module catalogs publish one consistent snapshot per registration.</summary>
public static class PermissionConstants
{
    public const string RequiredPermissionPolicyName = "RequiredPermission";

    private static readonly Lock RegistrationLock = new();
    private static Catalog _published = new([]);

    public static IReadOnlyList<GhaylPermission> All => Volatile.Read(ref _published).Entries;
    public static IReadOnlyList<GhaylPermission> Root => Volatile.Read(ref _published).RootGrants;
    public static IReadOnlyList<GhaylPermission> Admin => Volatile.Read(ref _published).AdministratorGrants;
    public static IReadOnlyList<GhaylPermission> Basic => Volatile.Read(ref _published).BasicGrants;

    public static void Register(IEnumerable<GhaylPermission> additionalPermissions)
    {
        ArgumentNullException.ThrowIfNull(additionalPermissions);

        // Never run a module's iterator under the publication lock.
        var incoming = additionalPermissions.ToArray();
        if (incoming.Length == 0)
        {
            return;
        }

        lock (RegistrationLock)
        {
            var current = _published.Entries;
            var names = current.Select(static p => p.Name).ToHashSet(StringComparer.Ordinal);
            var additions = incoming.Where(p => names.Add(p.Name)).ToArray();
            if (additions.Length > 0)
            {
                Volatile.Write(ref _published, new Catalog([.. current, .. additions]));
            }
        }
    }

    private sealed class Catalog(GhaylPermission[] entries)
    {
        public ReadOnlyCollection<GhaylPermission> Entries { get; } = Array.AsReadOnly(entries);
        public ReadOnlyCollection<GhaylPermission> RootGrants { get; } = Filter(entries, static p => p.IsRoot);
        public ReadOnlyCollection<GhaylPermission> AdministratorGrants { get; } = Filter(entries, static p => !p.IsRoot);
        public ReadOnlyCollection<GhaylPermission> BasicGrants { get; } = Filter(entries, static p => p.IsBasic);

        private static ReadOnlyCollection<GhaylPermission> Filter(GhaylPermission[] source, Predicate<GhaylPermission> include)
            => Array.AsReadOnly(Array.FindAll(source, include));
    }
}
