using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.PostgresSchema;
using Npgsql;

namespace GhaylStack.DbMigrator;

/// <summary>Checks each physical destination before writes and before acknowledging its completion.</summary>
internal sealed class UpgradeChecks(NpgsqlConnectionStringBuilder platform)
{
    public Task VerifyCatalogAsync(CancellationToken cancellationToken) =>
        InspectAsync(platform, dedicated: false, catalogOnly: true, complete: true, cancellationToken);

    public Task VerifyPlatformAsync(bool catalogOnly, bool complete, CancellationToken cancellationToken) =>
        InspectAsync(platform, dedicated: false, catalogOnly, complete, cancellationToken);

    public async Task VerifySelectionAsync(
        IReadOnlyList<AppTenantInfo> selection, bool seedingOnly, CancellationToken cancellationToken)
    {
        // Check all known dedicated targets before starting any module initializer.
        // Configuration strings are never sent to telemetry or recorded in receipts.
        var destinations = selection.Select(tenant =>
            string.IsNullOrWhiteSpace(tenant.ConnectionString) ? null : tenant.ConnectionString);
        foreach (string? destination in destinations.Distinct(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (destination is null)
            {
                await VerifyPlatformAsync(catalogOnly: false, complete: seedingOnly, cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            var target = new NpgsqlConnectionStringBuilder(destination);
            try
            {
                await InspectAsync(target, IsDedicated(platform, target), catalogOnly: false,
                    complete: seedingOnly, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException error) when (!seedingOnly && IsDedicated(platform, target) &&
                error.SqlState == PostgresErrorCodes.InvalidCatalogName)
            {
                // A new dedicated database has no history yet. The existing initializer owns
                // creation. A receipt still requires full verification on that target.
            }
        }
    }

    public Task VerifyAppliedAsync(AppTenantInfo tenant, CancellationToken cancellationToken)
    {
        var target = string.IsNullOrWhiteSpace(tenant.ConnectionString)
            ? platform : new NpgsqlConnectionStringBuilder(tenant.ConnectionString);
        return InspectAsync(target, IsDedicated(platform, target), catalogOnly: false, complete: true, cancellationToken);
    }

    internal static bool IsDedicated(NpgsqlConnectionStringBuilder platform, NpgsqlConnectionStringBuilder target) =>
        platform.Port != target.Port ||
        !string.Equals(platform.Host, target.Host, StringComparison.OrdinalIgnoreCase) ||
        !string.Equals(platform.Database, target.Database, StringComparison.Ordinal);

    private static async Task InspectAsync(NpgsqlConnectionStringBuilder settings, bool dedicated,
        bool catalogOnly, bool complete, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(settings.Host) || string.IsNullOrWhiteSpace(settings.Database))
        {
            throw new MigrationRefusedException("The inspection target is incomplete.", "بيانات وجهة الفحص ناقصة.");
        }

        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await PostgresInspection.VerifyAsync(connection, dedicated, catalogOnly, complete, cancellationToken)
            .ConfigureAwait(false);
    }
}
