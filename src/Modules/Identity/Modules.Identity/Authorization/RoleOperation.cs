using System.Net;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.AspNetCore.Identity;

namespace GhaylStack.Modules.Identity.Authorization;

internal static class RoleOperation
{
    internal static string RequireTenant(
        IMultiTenantContextAccessor<AppTenantInfo> accessor,
        ICurrentUser actor,
        bool userOperation = false)
    {
        var tenant = accessor.MultiTenantContext?.TenantInfo?.Id;
        var subjectTenant = actor.GetTenant();
        if (string.IsNullOrWhiteSpace(tenant) ||
            (!string.IsNullOrWhiteSpace(subjectTenant) && !string.Equals(subjectTenant, tenant, StringComparison.Ordinal)))
        {
            throw userOperation ? MissingUser() : MissingRole();
        }

        return tenant;
    }

    internal static CustomException MissingRole() =>
        new NotFoundException("Role not found.").Localized<IdentityResources>("Identity.RoleNotFound");

    internal static CustomException MissingUser() =>
        new NotFoundException("User not found.").Localized<IdentityResources>("Identity.UserNotFound");

    internal static CustomException Invalid(string message) =>
        new CustomException(message, Array.Empty<string>(), HttpStatusCode.BadRequest);

    internal static void EnsureSucceeded(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            var details = result.Errors.Select(static error => error.Description).ToArray();
            throw new CustomException("The identity operation failed.", details, HttpStatusCode.BadRequest)
                .Localized<IdentityResources>("Identity.OperationFailed", string.Join(", ", details));
        }
    }
}
