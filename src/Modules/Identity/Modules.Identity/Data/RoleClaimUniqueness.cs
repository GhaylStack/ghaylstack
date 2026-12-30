using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace GhaylStack.Modules.Identity.Data;

internal static partial class RoleClaimUniqueness
{
    internal const string IndexName = "IX_RoleClaims_RoleId_ClaimType_ClaimValue";

    internal static bool IsDuplicateRoleClaim(DbUpdateException exception)
    {
        // Only the immediate provider error identifies the failed write.
        // Callers still need to check which entries participated in the batch.
        return exception.InnerException is PostgresException error
            && (error.SqlState, error.ConstraintName) is (PostgresErrorCodes.UniqueViolation, IndexName);
    }

    [LoggerMessage(
        EventId = 2,
        EventName = nameof(LogRoleClaimsAlreadyInserted),
        Level = LogLevel.Information,
        Message = "Another writer supplied role claims for {Role} in tenant {Tenant}. Checking the remaining permissions.")]
    internal static partial void LogRoleClaimsAlreadyInserted(this ILogger logger, string? role, string? tenant);
}
