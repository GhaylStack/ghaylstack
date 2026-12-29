namespace GhaylStack.Framework.Shared.Identity.Authorization;

public interface IRequiredPermissionMetadata
{
    HashSet<string> RequiredPermissions { get; }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequiredPermissionAttribute : Attribute, IRequiredPermissionMetadata
{
    public RequiredPermissionAttribute(string? requiredPermission, params string[]? additionalRequiredPermissions)
    {
        RequiredPermission = requiredPermission;
        AdditionalRequiredPermissions = additionalRequiredPermissions;

        if (!string.IsNullOrWhiteSpace(requiredPermission))
        {
            RequiredPermissions.Add(requiredPermission);
        }

        if (additionalRequiredPermissions is not null)
        {
            RequiredPermissions.UnionWith(additionalRequiredPermissions.Where(static p => !string.IsNullOrWhiteSpace(p)));
        }
    }

    public string? RequiredPermission { get; }

    public string[]? AdditionalRequiredPermissions { get; }

    public HashSet<string> RequiredPermissions { get; } = new(StringComparer.OrdinalIgnoreCase);
}
