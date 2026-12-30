using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Billing.Contracts.Authorization;

public static class BillingPermissions
{
    public const string Resource = "Billing";
    private const string Prefix = "Permissions." + Resource + ".";

    public const string View = Prefix + ActionConstants.View;
    public const string Manage = Prefix + nameof(Manage);

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("View billing details", nameof(View), Resource, IsBasic: true),
        new("Manage billing", nameof(Manage), Resource),
    ];
}
