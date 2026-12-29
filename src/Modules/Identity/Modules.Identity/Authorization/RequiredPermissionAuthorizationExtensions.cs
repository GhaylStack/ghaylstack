using GhaylStack.Framework.Shared.Constants;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GhaylStack.Modules.Identity.Authorization;

public static class RequiredPermissionDefaults
{
    public const string PolicyName = PermissionConstants.RequiredPermissionPolicyName;
}

public static class RequiredPermissionAuthorizationExtensions
{
    public static AuthorizationPolicyBuilder RequireRequiredPermissions(this AuthorizationPolicyBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddRequirements(new PermissionAuthorizationRequirement());
    }

    public static AuthorizationBuilder AddRequiredPermissionPolicy(this AuthorizationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return RegisterPolicy(builder, BuildPolicy());
    }

    internal static AuthorizationBuilder RegisterPolicy(AuthorizationBuilder builder, AuthorizationPolicy policy)
    {
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IAuthorizationHandler, RequiredPermissionAuthorizationHandler>());
        return builder.AddPolicy(RequiredPermissionDefaults.PolicyName, policy);
    }

    internal static AuthorizationPolicy BuildPolicy()
    {
        var builder = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser();
        return RequireRequiredPermissions(builder).Build();
    }
}
