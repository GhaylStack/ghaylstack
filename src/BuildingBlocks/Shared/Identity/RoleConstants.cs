namespace GhaylStack.Framework.Shared.Constants;

public static class RoleConstants
{
    public const string Admin = "Admin";
    public const string Basic = "Basic";

    public static IReadOnlyList<string> DefaultRoles { get; } = [Admin, Basic];

    /// <summary>Checks the exact stored label. Role membership is evaluated separately.</summary>
    public static bool IsDefault(string roleName) => roleName is Admin or Basic;
}
