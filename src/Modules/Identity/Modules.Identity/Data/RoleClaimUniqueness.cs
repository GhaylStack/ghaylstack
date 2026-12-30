using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace GhaylStack.Modules.Identity.Data;

internal static partial class RoleClaimUniqueness
{
    internal const string IndexName = "IX_RoleClaims_RoleId_ClaimType_ClaimValue";

    internal static bool IsDuplicateRoleClaim(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: IndexName
        };

    [LoggerMessage(2, LogLevel.Information,
        "Another writer supplied role claims for {Role} in tenant {Tenant}. Checking the remaining permissions.")]
    internal static partial void LogRoleClaimsAlreadyInserted(this ILogger logger, string? role, string? tenant);
}
