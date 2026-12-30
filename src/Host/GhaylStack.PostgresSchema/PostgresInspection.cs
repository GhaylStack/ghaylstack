using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Registered = GhaylStack.Migrations.PostgreSQL.Current;

namespace GhaylStack.PostgresSchema;

/// <summary>Checks history and physical state on a caller-owned, open connection.</summary>
public static class PostgresInspection
{
    private const string Tenant = "TenantDbContext";
    private const string Billing = "BillingDbContext";

    private static readonly (string Name, string[] Ids)[] Owners =
    [
        ("AuditDbContext", Registered.Audit.AuditSequence.Ids),
        (Billing, Registered.Billing.BillingSequence.Ids),
        ("CatalogDbContext", Registered.Catalog.CatalogSequence.Ids),
        ("ChatDbContext", Registered.Chat.ChatSequence.Ids),
        ("EventingDbContext", Registered.Eventing.EventingSequence.Ids),
        ("FilesDbContext", Registered.Files.FilesSequence.Ids),
        ("IdentityDbContext", Registered.Identity.IdentitySequence.Ids),
        ("NotificationsDbContext", Registered.Notifications.NotificationsSequence.Ids),
        ("OrganizationsDbContext", Registered.Organizations.OrganizationsSequence.Ids),
        (Tenant, Registered.Tenant.TenantSequence.Ids),
        ("TicketsDbContext", Registered.Tickets.TicketsSequence.Ids),
        ("WebhookDbContext", Registered.Webhook.WebhookSequence.Ids),
        ("WorkflowsDbContext", Registered.Workflows.WorkflowsSequence.Ids)
    ];

    private const string StartInspection = """
        SET TRANSACTION READ ONLY;
        SET LOCAL lock_timeout = '5s';
        SET LOCAL statement_timeout = '30s';
        """;

    // Resolve the original path before trusting any unqualified operator.
    // The default "$user", public path works when it resolves to public alone.
    private const string Target = """
        SELECT pg_catalog.current_database(), SESSION_USER, CURRENT_USER,
               pg_catalog.current_schemas(false), pg_catalog.current_schemas(true),
               pg_catalog.current_setting('server_version_num')::pg_catalog.int4,
               pg_catalog.pg_is_in_recovery(),
               pg_catalog.current_setting('transaction_read_only'),
               pg_catalog.current_setting('transaction_isolation')
        FROM pg_catalog.pg_database
        WHERE datname OPERATOR(pg_catalog.=) pg_catalog.current_database()
          AND datallowconn AND NOT datistemplate
        """;

    // An invalid table or a second history cannot represent an empty installation.
    private const string HistoryState = $"""
        SELECT CASE
            WHEN EXISTS (
                SELECT FROM pg_catalog.pg_class
                WHERE relname = '__EFMigrationsHistory'
                  AND relnamespace <> 'public'::pg_catalog.regnamespace
            ) THEN NULL
            WHEN pg_catalog.to_regclass('public."__EFMigrationsHistory"') IS NULL THEN false
            WHEN {PostgresTransition.ValidHistory} THEN true
            ELSE NULL
        END
        """;

    /// <summary>
    /// Validates one consistent snapshot. The caller retains responsibility for
    /// selecting the endpoint, serializing writers and applying any later upgrade.
    /// </summary>
    public static async Task VerifyAsync(
        NpgsqlConnection connection,
        bool dedicatedTenant,
        bool catalogOnly,
        bool requireComplete,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(connection);
        if (dedicatedTenant && catalogOnly)
        {
            throw new ArgumentException("A dedicated tenant cannot own the platform catalog.");
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromMinutes(2));
        var token = budget.Token;
        var failure = "PostgreSQL inspection requires a matching PostgreSQL 18 or later session and public search path.";
        try
        {
            if (connection.State != ConnectionState.Open || connection.PostgreSqlVersion.Major < 18 ||
                string.IsNullOrWhiteSpace(connection.Database) || string.IsNullOrWhiteSpace(connection.UserName) ||
                string.IsNullOrWhiteSpace(connection.Host) || connection.Port is < 1 or > 65535)
            {
                throw new InvalidOperationException();
            }

            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
            await using (var command = new NpgsqlCommand(StartInspection, connection, transaction) { CommandTimeout = 30 })
            {
                await command.ExecuteNonQueryAsync(token);
            }

            await VerifyTargetAsync(connection, transaction, token);

            failure = "PostgreSQL migration history is invalid, ambiguous or incompatible with this target.";
            var applied = await ReadHistoryAsync(connection, transaction, token);
            var checks = ResolvePrefixes(applied, dedicatedTenant, catalogOnly);
            foreach (var (owner, prefix, _) in checks)
            {
                failure = $"PostgreSQL physical verification failed for {owner}.";
                await VerifyBoundaryAsync(connection, transaction, owner, prefix, admission: false, token);
            }

            // Run data preconditions only after all relevant physical shapes agree.
            foreach (var (owner, prefix, pending) in checks)
            {
                if (!pending)
                {
                    continue;
                }

                if (requireComplete)
                {
                    failure = $"PostgreSQL migrations are pending for {owner}.";
                    throw new InvalidOperationException();
                }

                failure = $"PostgreSQL upgrade preconditions failed for {owner}.";
                await VerifyBoundaryAsync(connection, transaction, owner, prefix, admission: true, token);
            }

            failure = "PostgreSQL inspection could not finish.";
            await transaction.CommitAsync(token);
        }
        catch (Exception error) when (error is not (OutOfMemoryException or AccessViolationException or StackOverflowException))
        {
            // SQL, tenant data and connection details may occur in provider exceptions.
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException(budget.IsCancellationRequested
                ? "PostgreSQL inspection exceeded its time limit."
                : failure);
        }
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Only compiled constants and embedded SQL are executed. No input is interpolated into SQL.")]
    private static async Task VerifyBoundaryAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string owner, int prefix,
        bool admission, CancellationToken token)
    {
        var statement = admission
            ? PostgresAdmission.ForwardGuard(owner, prefix)
            : PostgresTransition.ReadStatement(owner, prefix, "check");
        if (statement is not null)
        {
            await using var command = new NpgsqlCommand(statement, connection, transaction) { CommandTimeout = 30 };
            await command.ExecuteNonQueryAsync(token);
        }
    }

    private static async Task VerifyTargetAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(Target, connection, transaction) { CommandTimeout = 30 };
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token) ||
            reader.GetString(0) != connection.Database ||
            reader.GetString(1) != connection.UserName || reader.GetString(2) != connection.UserName ||
            await reader.GetFieldValueAsync<string[]>(3, token) is not ["public"] ||
            await reader.GetFieldValueAsync<string[]>(4, token) is not ["pg_catalog", "public"] ||
            reader.GetInt32(5) < 180000 || reader.GetBoolean(6) ||
            reader.GetString(7) != "on" || reader.GetString(8) != "repeatable read")
        {
            throw new InvalidOperationException();
        }
    }

    private static async Task<HashSet<string>> ReadHistoryAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        var applied = new HashSet<string>(StringComparer.Ordinal);
        await using var state = new NpgsqlCommand(HistoryState, connection, transaction) { CommandTimeout = 30 };
        if (await state.ExecuteScalarAsync(token) is not bool present)
        {
            throw new InvalidOperationException();
        }

        if (!present)
        {
            return applied;
        }

        const string rows = """
            SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory" LIMIT $1
            """;
        await using var command = new NpgsqlCommand(rows, connection, transaction) { CommandTimeout = 30 };
        command.Parameters.AddWithValue(Owners.Sum(owner => owner.Ids.Length) + 1);
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            if (string.IsNullOrWhiteSpace(reader.GetString(1)) || !applied.Add(reader.GetString(0)))
            {
                throw new InvalidOperationException();
            }
        }

        return applied;
    }

    private static List<(string Owner, int Prefix, bool Pending)> ResolvePrefixes(
        HashSet<string> applied, bool dedicatedTenant, bool catalogOnly)
    {
        var checks = new List<(string, int, bool)>(Owners.Length);
        foreach (var (name, ids) in Owners)
        {
            // Consume only contiguous prefixes. A later row after a gap, or an
            // unknown identifier, remains unconsumed regardless of row order.
            var prefix = 0;
            while (prefix < ids.Length && applied.Remove(ids[prefix]))
            {
                prefix++;
            }

            if (catalogOnly && name != Tenant)
            {
                continue;
            }

            var excluded = dedicatedTenant && name is Tenant or Billing;
            if (excluded && prefix != 0)
            {
                throw new InvalidOperationException();
            }

            // A dedicated database must pass both platform owners' zero-shape checks.
            checks.Add((name, prefix, !excluded && prefix < ids.Length));
        }

        if (applied.Count != 0)
        {
            throw new InvalidOperationException();
        }

        return checks;
    }
}
