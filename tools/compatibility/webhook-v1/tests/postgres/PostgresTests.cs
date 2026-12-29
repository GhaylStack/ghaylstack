using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using NpgsqlTypes;
using Xunit;

namespace GhaylStack.WebhookUpgrade.Tests;

public sealed class PostgresTests
{
    [Fact]
    [Trait("Category", "PostgreSQL")]
    public async Task Isolated_snapshot_rehearsal()
    {
        string? password = Environment.GetEnvironmentVariable("GS_WEBHOOK_TEST_ADMIN_PASSWORD");
        if (!int.TryParse(Environment.GetEnvironmentVariable("GS_WEBHOOK_TEST_PORT"), out int port)
            || port is < 1 or > 65535 || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("The disposable loopback PostgreSQL test requires explicit port and administrator password.");

        var token = TestContext.Current.CancellationToken;
        string database = "gs_snapshot_" + Guid.NewGuid().ToString("N");
        string role = "gs_operator_" + Guid.NewGuid().ToString("N");
        string login = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        string phase = "provisioning";
        try
        {
            var settings = new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1", Port = port, Username = "postgres", Password = password,
                Database = "postgres", Pooling = false, Enlist = false,
                IncludeErrorDetail = false, LogParameters = false, Timeout = 10, CommandTimeout = 30
            };
            await using var admin = new NpgsqlConnection(settings.ConnectionString);
            await admin.OpenAsync(token);
            if (admin.PostgreSqlVersion.Major != 18)
                throw new InvalidOperationException();

            // Only random, test-generated identifiers are interpolated. No password in SQL text.
            await CreateOperatorAsync(admin, role, login, token);
            try
            {
                await ExecuteAsync(admin, $"CREATE DATABASE {database}", token);
                try
                {
                    settings.Database = database;
                    await using var owner = new NpgsqlConnection(settings.ConnectionString);
                    await owner.OpenAsync(token);
                    await ExecuteAsync(owner, $"""
                        CREATE SCHEMA webhooks;
                        CREATE TABLE webhooks."Subscriptions" (
                            "Id" uuid PRIMARY KEY, "TenantId" text NOT NULL, "ProtectedSecret" varchar(512),
                            "Created" timestamptz NOT NULL DEFAULT now(), "RowVersion" bigint NOT NULL DEFAULT 11,
                            "Enabled" boolean NOT NULL DEFAULT true, "CreatedBy" text NOT NULL DEFAULT 'synthetic'
                        );
                        GRANT USAGE ON SCHEMA webhooks TO {role};
                        GRANT SELECT, UPDATE ON webhooks."Subscriptions" TO {role};
                        """, token);

                    using var keys = new SyntheticRing();
                    var beforeKeys = keys.Capture();
                    var inventory = new Dictionary<string, int> { ["Acme"] = 3, ["Globex"] = 2 };
                    var scope = new Scope(database, role, port, keys.Path, inventory, "");
                    var samples = Enumerable.Range(0, 7).Select(_ => SyntheticRing.Sample()).ToArray();
                    await InsertAsync(owner, 1, "Acme", keys.Previous.Protect(samples[0]), token);
                    await InsertAsync(owner, 2, "Globex", keys.Previous.Protect(samples[1]), token);
                    await InsertAsync(owner, 3, "Acme", keys.Current.Protect(samples[2]), token);
                    await InsertAsync(owner, 4, "Globex", null, token);
                    await InsertAsync(owner, 5, "Acme", "", token);
                    var before = await ReadAsync(owner, token);

                    phase = "dry run";
                    await RunAsync(scope, login, "plan", "plan complete rows=5 empty=2 already=1 pending=2", token);
                    await RunAsync(scope, login, "verify", null, token, "protected value checks");
                    Assert.True(before.SequenceEqual(await ReadAsync(owner, token)));

                    phase = "authority and tenant rejection";
                    var partial = scope with { Tenants = new() { ["Acme"] = 3 } };
                    await RunAsync(partial, login, "apply", null, token);
                    await RunAsync(scope with { Tenants = new() { ["Acme"] = 3, ["Globex"] = 3 } }, login, "apply", null, token);
                    await ExecuteAsync(owner, $"""REVOKE UPDATE ON webhooks."Subscriptions" FROM {role}""", token);
                    await RunAsync(scope, login, "apply", null, token);
                    await ExecuteAsync(owner, $"""GRANT UPDATE ON webhooks."Subscriptions" TO {role}""", token);
                    Assert.True(before.SequenceEqual(await ReadAsync(owner, token)));

                    phase = "concurrent writer";
                    await using (var writer = await owner.BeginTransactionAsync(token))
                    {
                        await using var command = new NpgsqlCommand(
                            """LOCK TABLE webhooks."Subscriptions" IN ROW EXCLUSIVE MODE""", owner, writer);
                        await command.ExecuteNonQueryAsync(token);
                        await RunAsync(scope, login, "apply", null, token);
                        await writer.RollbackAsync(token);
                    }

                    phase = "wrong key and tampered value";
                    using (var foreign = new SyntheticRing())
                        await RunAsync(scope with { KeyRing = foreign.Path }, login, "apply", null, token, "protected value checks");
                    Assert.True(before.SequenceEqual(await ReadAsync(owner, token)));
                    await SetSecondAsync(owner, SyntheticRing.Tamper(before[1].Secret!), token);
                    var tampered = await ReadAsync(owner, token);
                    await RunAsync(scope, login, "apply", null, token, "protected value checks");
                    Assert.True(tampered.SequenceEqual(await ReadAsync(owner, token)));
                    await SetSecondAsync(owner, before[1].Secret!, token);

                    phase = "atomicity on second update";
                    await ExecuteAsync(owner, """
                        ALTER TABLE webhooks."Subscriptions" ADD CONSTRAINT reject_second
                        CHECK ("Id" <> '00000000-0000-0000-0000-000000000002'::uuid) NOT VALID
                        """, token);
                    await RunAsync(scope, login, "apply", null, token, "update");
                    Assert.True(before.SequenceEqual(await ReadAsync(owner, token)));
                    await ExecuteAsync(owner, """ALTER TABLE webhooks."Subscriptions" DROP CONSTRAINT reject_second""", token);

                    phase = "forward commit and repeat";
                    await RunAsync(scope, login, "apply", "apply complete rows=5 empty=2 already=1 changed=2", token);
                    var forward = await ReadAsync(owner, token);
                    Assert.True(before.Select(x => x.Other).SequenceEqual(forward.Select(x => x.Other)));
                    Assert.True(before.Skip(2).SequenceEqual(forward.Skip(2)));
                    for (int i = 0; i < 3; i++)
                        Assert.True(keys.Current.Unprotect(forward[i].Secret!) == samples[i]);
                    await RunAsync(scope, login, "verify", "verify complete rows=5 empty=2 already=3 pending=0", token);
                    await RunAsync(scope, login, "apply", "apply complete rows=5 empty=2 already=3 changed=0", token);
                    Assert.True(forward.SequenceEqual(await ReadAsync(owner, token)));

                    phase = "mixed reverse including later inserts";
                    await InsertAsync(owner, 6, "Globex", keys.Current.Protect(samples[5]), token);
                    await InsertAsync(owner, 7, "Acme", keys.Previous.Protect(samples[6]), token);
                    var mixed = await ReadAsync(owner, token);
                    await RunAsync(scope, login, "rollback", null, token);
                    inventory["Globex"]++;
                    inventory["Acme"]++;
                    await RunAsync(scope, login, "plan-rollback", "plan-rollback complete rows=7 empty=2 already=1 pending=4", token);
                    Assert.True(mixed.SequenceEqual(await ReadAsync(owner, token)));
                    await RunAsync(scope, login, "rollback", "rollback complete rows=7 empty=2 already=1 changed=4", token);
                    var reversed = await ReadAsync(owner, token);
                    Assert.True(mixed.Select(x => x.Other).SequenceEqual(reversed.Select(x => x.Other)));
                    foreach (int index in new[] { 0, 1, 2, 5, 6 })
                        Assert.True(keys.Previous.Unprotect(reversed[index].Secret!) == samples[index]);
                    Assert.True(mixed[3] == reversed[3] && mixed[4] == reversed[4] && mixed[6] == reversed[6]);
                    await RunAsync(scope, login, "verify-rollback", "verify-rollback complete rows=7 empty=2 already=5 pending=0", token);
                    await RunAsync(scope, login, "rollback", "rollback complete rows=7 empty=2 already=5 changed=0", token);
                    Assert.True(reversed.SequenceEqual(await ReadAsync(owner, token)));

                    phase = "filtered table refusal";
                    await ExecuteAsync(owner, """
                        ALTER TABLE webhooks."Subscriptions" ENABLE ROW LEVEL SECURITY;
                        CREATE POLICY limited ON webhooks."Subscriptions" USING ("TenantId" = 'Acme');
                        """, token);
                    await RunAsync(scope with { Tenants = new() { ["Acme"] = 4 } }, login, "apply", null, token);
                    Assert.True(reversed.SequenceEqual(await ReadAsync(owner, token)));
                    Assert.True(keys.Unchanged(beforeKeys));
                }
                finally
                {
                    await ExecuteAsync(admin, $"DROP DATABASE {database}", CancellationToken.None);
                }
            }
            finally
            {
                await ExecuteAsync(admin, $"DROP ROLE {role}", CancellationToken.None);
            }
        }
        catch (Exception)
        {
            // Never forward database errors, key details or assertion values to CI.
            throw new InvalidOperationException($"Synthetic PostgreSQL rehearsal failed during {phase}.");
        }
    }

    private static async Task CreateOperatorAsync(NpgsqlConnection admin, string role, string login, CancellationToken token)
    {
        await using var transaction = await admin.BeginTransactionAsync(token);
        await using var settings = new NpgsqlCommand(
            "SELECT set_config('gs_test.operator', $1, true), set_config('gs_test.value', $2, true)", admin, transaction);
        settings.Parameters.AddWithValue(NpgsqlDbType.Text, role);
        settings.Parameters.AddWithValue(NpgsqlDbType.Text, login);
        await settings.ExecuteNonQueryAsync(token);
        await using var create = new NpgsqlCommand("""
            DO $body$
            BEGIN
              EXECUTE format('CREATE ROLE %I LOGIN NOSUPERUSER NOBYPASSRLS PASSWORD %L',
                  current_setting('gs_test.operator'), current_setting('gs_test.value'));
            END;
            $body$
            """, admin, transaction);
        await create.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
    }

    private static async Task RunAsync(
        Scope scope, string login, string mode, string? expected, CancellationToken token,
        string failureStage = "authority and scope checks")
    {
        var request = scope with { Confirmation = $"isolated-nonproduction/{mode}/{scope.Database}/{scope.Role}" };
        using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(request));
        using var output = new StringWriter();
        int result = await Program.RunAsync(mode == "plan" ? [] : [mode], input, login, output, token);
        if (expected is null)
        {
            Assert.Equal(1, result);
            Assert.True(output.ToString().Trim() == $"Operation incomplete during {failureStage}. Verify snapshot state before retrying.");
        }
        else
        {
            Assert.Equal(0, result);
            Assert.True(output.ToString().Trim() == expected);
        }
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(token);
    }

    private static async Task InsertAsync(NpgsqlConnection connection, int i, string tenant, string? value, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO webhooks."Subscriptions" ("Id", "TenantId", "ProtectedSecret") VALUES ($1, $2, $3)
            """, connection);
        command.Parameters.AddWithValue(NpgsqlDbType.Uuid, Guid.Parse(i.ToString("D32", CultureInfo.InvariantCulture)));
        command.Parameters.AddWithValue(NpgsqlDbType.Text, tenant);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)value ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(token);
    }

    private static async Task SetSecondAsync(NpgsqlConnection connection, string value, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            UPDATE webhooks."Subscriptions" SET "ProtectedSecret" = $1
            WHERE "Id" = '00000000-0000-0000-0000-000000000002'::uuid
            """, connection);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, value);
        await command.ExecuteNonQueryAsync(token);
    }

    private sealed record View(string Other, string? Secret);

    private static async Task<List<View>> ReadAsync(NpgsqlConnection owner, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT (to_jsonb(s) - 'ProtectedSecret')::text, "ProtectedSecret"
            FROM webhooks."Subscriptions" s ORDER BY "Id"
            """, owner);
        await using var reader = await command.ExecuteReaderAsync(token);
        var rows = new List<View>();
        while (await reader.ReadAsync(token))
            rows.Add(new(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
        return rows;
    }
}
