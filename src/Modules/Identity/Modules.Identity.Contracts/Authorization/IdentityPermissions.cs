using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Identity.Contracts.Authorization;

public static class IdentityPermissions
{
    public static class Users
    {
        public const string Resource = ResourceConstants.Users;
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Search = Prefix + ActionConstants.Search;
        public const string Create = Prefix + ActionConstants.Create;
        public const string Update = Prefix + ActionConstants.Update;
        public const string Delete = Prefix + ActionConstants.Delete;
        public const string Export = Prefix + ActionConstants.Export;
        public const string ManageRoles = Prefix + nameof(ManageRoles);
        public const string Impersonate = Prefix + nameof(Impersonate);
        public const string ConfirmEmail = Prefix + nameof(ConfirmEmail);
    }

    public static class UserRoles
    {
        public const string Resource = ResourceConstants.UserRoles;
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Update = Prefix + ActionConstants.Update;
    }

    public static class Roles
    {
        public const string Resource = ResourceConstants.Roles;
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Create = Prefix + ActionConstants.Create;
        public const string Update = Prefix + ActionConstants.Update;
        public const string Delete = Prefix + ActionConstants.Delete;
    }

    public static class RoleClaims
    {
        public const string Resource = ResourceConstants.RoleClaims;
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Update = Prefix + ActionConstants.Update;
    }

    public static class Sessions
    {
        public const string Resource = "Sessions";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Revoke = Prefix + nameof(Revoke);
        public const string ViewAll = Prefix + nameof(ViewAll);
        public const string RevokeAll = Prefix + nameof(RevokeAll);
    }

    public static class Groups
    {
        public const string Resource = "Groups";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Create = Prefix + ActionConstants.Create;
        public const string Update = Prefix + ActionConstants.Update;
        public const string Delete = Prefix + ActionConstants.Delete;
        public const string ManageMembers = Prefix + nameof(ManageMembers);
    }

    public static class Impersonation
    {
        public const string Resource = "Impersonation";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Revoke = Prefix + nameof(Revoke);
    }

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("View user accounts", nameof(Users.View), Users.Resource, IsBasic: true),
        new("Search for users", nameof(Users.Search), Users.Resource),
        new("Create user accounts", nameof(Users.Create), Users.Resource),
        new("Edit user accounts", nameof(Users.Update), Users.Resource),
        new("Delete user accounts", nameof(Users.Delete), Users.Resource),
        new("Export user data", nameof(Users.Export), Users.Resource),
        new("Manage roles for users", nameof(Users.ManageRoles), Users.Resource),
        new("Impersonate users in this tenant", nameof(Users.Impersonate), Users.Resource),
        new("Confirm user email addresses", nameof(Users.ConfirmEmail), Users.Resource),

        new("View role assignments", nameof(UserRoles.View), UserRoles.Resource, IsBasic: true),
        new("Change role assignments", nameof(UserRoles.Update), UserRoles.Resource),

        new("View roles", nameof(Roles.View), Roles.Resource, IsBasic: true),
        new("Create roles", nameof(Roles.Create), Roles.Resource),
        new("Edit roles", nameof(Roles.Update), Roles.Resource),
        new("Delete roles", nameof(Roles.Delete), Roles.Resource),

        new("View role claims", nameof(RoleClaims.View), RoleClaims.Resource, IsBasic: true),
        new("Change role claims", nameof(RoleClaims.Update), RoleClaims.Resource),

        new("View your own sessions", nameof(Sessions.View), Sessions.Resource, IsBasic: true),
        new("Revoke your own sessions", nameof(Sessions.Revoke), Sessions.Resource, IsBasic: true),
        new("View all user sessions", nameof(Sessions.ViewAll), Sessions.Resource),
        new("Revoke any user's sessions", nameof(Sessions.RevokeAll), Sessions.Resource),

        new("View groups", nameof(Groups.View), Groups.Resource, IsBasic: true),
        new("Create groups", nameof(Groups.Create), Groups.Resource),
        new("Edit groups", nameof(Groups.Update), Groups.Resource),
        new("Delete groups", nameof(Groups.Delete), Groups.Resource),
        new("Manage group membership", nameof(Groups.ManageMembers), Groups.Resource),

        new("View impersonation sessions", nameof(Impersonation.View), Impersonation.Resource),
        new("Revoke impersonation sessions", nameof(Impersonation.Revoke), Impersonation.Resource),
    ];
}
