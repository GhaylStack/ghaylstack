using System.Data;
using Npgsql;
using NpgsqlTypes;

namespace GhaylStack.WebhookUpgrade;

internal sealed record Subscription(Guid Id, string Tenant, string? Secret);

internal sealed record Plan(List<Subscription> Expected, int Empty, int Pending)
{
    internal int Total => Expected.Count;
    internal int Already => Total - Empty - Pending;

    internal static Plan Build(
        List<Subscription> rows, Scope scope, Transform transform, CancellationToken token)
    {
        var remaining = new Dictionary<string, int>(scope.Tenants, StringComparer.Ordinal);
        var identities = new HashSet<Guid>();
        var expected = new List<Subscription>(rows.Count);
        int empty = 0, pending = 0;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.Id == Guid.Empty || !identities.Add(row.Id)
                || !remaining.TryGetValue(row.Tenant, out var count) || count == 0)
                throw new InvalidDataException();

            remaining[row.Tenant] = count - 1;
            var replacement = transform.Convert(row.Secret);
            if (string.IsNullOrEmpty(row.Secret))
                empty++;
            if (row.Secret != replacement)
                pending++;
            expected.Add(row with { Secret = replacement });
        }

        if (remaining.Values.Any(count => count != 0))
            throw new InvalidDataException();

        return new(expected, empty, pending);
    }
}

internal static class Snapshot
{
    // Reject even owner-visible RLS tables, views, partitions, custom triggers, rules
    // and generated columns. Their effects could exceed the declared field scope.
    private const string Authority = """
        SELECT current_database()::text COLLATE "C" = $1
           AND current_user::text COLLATE "C" = $2 AND current_user = session_user
           AND current_setting('row_security') = 'on'
           AND current_setting('server_encoding') = 'UTF8'
           AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolbypassrls
           AND NOT pg_has_role(c.relowner, 'USAGE')
           AND has_table_privilege(c.oid, 'SELECT') AND has_table_privilege(c.oid, 'UPDATE')
           AND c.relkind = 'r' AND NOT c.relrowsecurity AND NOT c.relforcerowsecurity
           AND NOT EXISTS (SELECT FROM pg_inherits WHERE inhrelid = c.oid OR inhparent = c.oid)
           AND NOT EXISTS (SELECT FROM pg_trigger WHERE tgrelid = c.oid AND NOT tgisinternal)
           AND NOT EXISTS (SELECT FROM pg_constraint fk JOIN pg_attribute a ON a.attrelid = fk.confrelid
                           WHERE fk.confrelid = c.oid AND a.attname = 'ProtectedSecret'
                             AND a.attnum = ANY(fk.confkey))
           AND NOT EXISTS (SELECT FROM pg_rewrite WHERE ev_class = c.oid)
           AND NOT EXISTS (SELECT FROM pg_attribute WHERE attrelid = c.oid AND attgenerated <> '')
           AND EXISTS (SELECT FROM pg_attribute WHERE attrelid = c.oid
                       AND attname = 'Id' AND atttypid = 'uuid'::regtype AND attnotnull)
           AND EXISTS (SELECT FROM pg_attribute WHERE attrelid = c.oid
                       AND attname = 'TenantId' AND atttypid IN ('text'::regtype, 'varchar'::regtype))
           AND EXISTS (SELECT FROM pg_attribute WHERE attrelid = c.oid AND attname = 'ProtectedSecret'
                       AND NOT attnotnull AND atttypid IN ('text'::regtype, 'varchar'::regtype)
                       AND atttypmod IN (-1, 516))
        FROM pg_class c CROSS JOIN pg_roles r
        WHERE c.oid = 'webhooks."Subscriptions"'::regclass AND r.rolname = current_user
        """;

    internal static async Task<Plan> ExecuteAsync(
        Scope scope, string password, Operation operation, Transform transform,
        Action<string> stage, CancellationToken token)
    {
        stage("connection");
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = scope.Port, Database = scope.Database,
            Username = scope.Role, Password = password, Enlist = false, Pooling = false,
            IncludeErrorDetail = false, LogParameters = false, SearchPath = "pg_catalog",
            ClientEncoding = "UTF8", Timeout = 10, CommandTimeout = 60
        };
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);

        // Take the lock before observing data. No waiting behind another writer or operator.
        stage("authority and scope checks");
        await using (var command = new NpgsqlCommand(
            """LOCK TABLE ONLY webhooks."Subscriptions" IN SHARE ROW EXCLUSIVE MODE NOWAIT""",
            connection, transaction))
            await command.ExecuteNonQueryAsync(token);

        await using (var command = new NpgsqlCommand(Authority, connection, transaction))
        {
            command.Parameters.AddWithValue(NpgsqlDbType.Text, scope.Database);
            command.Parameters.AddWithValue(NpgsqlDbType.Text, scope.Role);
            if (await command.ExecuteScalarAsync(token) is not true)
                throw new InvalidDataException();
        }
        await CheckInventoryAsync(connection, transaction, scope, token);

        stage("protected value checks");
        var rows = await ReadAsync(connection, transaction, token);
        var plan = Plan.Build(rows, scope, transform, token);
        if (operation.Kind == ActionKind.Verify && plan.Pending != 0)
            throw new InvalidDataException();

        if (operation.Kind != ActionKind.Apply)
        {
            await transaction.RollbackAsync(token);
            return plan;
        }

        stage("update");
        await WriteAsync(connection, transaction, rows, plan.Expected, token);
        stage("readback");
        if (!plan.Expected.SequenceEqual(await ReadAsync(connection, transaction, token)))
            throw new InvalidDataException();

        stage("commit");
        token.ThrowIfCancellationRequested();
        await transaction.CommitAsync(token);
        return plan;
    }

    private static async Task CheckInventoryAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Scope scope, CancellationToken token)
    {
        // Check exact ordinal membership and counts before fetching any protected value.
        const string sql = """
            SELECT left("TenantId", 513) COLLATE "C", count(*)
            FROM ONLY webhooks."Subscriptions" GROUP BY 1
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(token);
        var expected = new Dictionary<string, int>(scope.Tenants, StringComparer.Ordinal);
        while (await reader.ReadAsync(token))
        {
            if (!expected.Remove(reader.GetString(0), out int count) || reader.GetInt64(1) != count)
                throw new InvalidDataException();
        }
        if (expected.Count != 0)
            throw new InvalidDataException();
    }

    private static async Task<List<Subscription>> ReadAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        // One extra character suffices to reject over-length values without loading unbounded text.
        const string sql = """
            SELECT "Id", "TenantId", left("ProtectedSecret", 513)
            FROM ONLY webhooks."Subscriptions" ORDER BY "Id"
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(token);
        var rows = new List<Subscription>();
        while (await reader.ReadAsync(token))
        {
            if (rows.Count >= Scope.MaximumRows)
                throw new InvalidDataException();
            rows.Add(new(reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        }
        return rows;
    }

    private static async Task WriteAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, List<Subscription> before,
        List<Subscription> after, CancellationToken token)
    {
        const string sql = """
            UPDATE ONLY webhooks."Subscriptions" SET "ProtectedSecret" = $1
            WHERE "Id" = $2 AND "TenantId" COLLATE "C" = $3 AND "ProtectedSecret" COLLATE "C" = $4
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text });
        for (int index = 0; index < before.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var row = before[index];
            if (row.Secret == after[index].Secret)
                continue;

            command.Parameters[0].Value = after[index].Secret!;
            command.Parameters[1].Value = row.Id;
            command.Parameters[2].Value = row.Tenant;
            command.Parameters[3].Value = row.Secret!;
            if (await command.ExecuteNonQueryAsync(token) != 1)
                throw new InvalidDataException();
        }
    }
}
