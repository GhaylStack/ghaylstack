using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GhaylStack.PostgresSchema;

/// <summary>Executes a single owner boundary inside EF's migration transaction.</summary>
internal abstract class PostgresTransition : Migration
{
    private static readonly ConcurrentDictionary<string, string> Statements = new(StringComparer.Ordinal);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
    private static readonly SearchValues<char> NameCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 ");

    private readonly string owner;
    private readonly int ordinal;
    private readonly string historyIds;

    protected PostgresTransition(string owner, int ordinal, string[] ids)
    {
        var context = GetType().GetCustomAttribute<DbContextAttribute>(inherit: false)?.ContextType;
        if (context is null || !context.IsSubclassOf(typeof(DbContext)) || context.Name != owner ||
            !owner.EndsWith(nameof(DbContext), StringComparison.Ordinal) || !owner.All(char.IsAsciiLetterOrDigit))
        {
            throw new InvalidOperationException("Invalid PostgreSQL migration owner.");
        }

        if (ids is null || ordinal < 1 || ordinal > ids.Length ||
            GetType().GetCustomAttribute<MigrationAttribute>(inherit: false)?.Id != ids[ordinal - 1])
        {
            throw new InvalidOperationException($"Invalid migration boundary for {owner}.");
        }

        // Only validated, complete identifiers may become literals in the history predicate.
        // Keep the original spaces and case, and retain no mutable array from the caller.
        for (var i = 0; i < ids.Length; i++)
        {
            if (!IsValidId(ids[i]) || (i > 0 && string.CompareOrdinal(ids[i - 1], ids[i]) >= 0))
            {
                throw new InvalidOperationException($"Invalid migration sequence for {owner}.");
            }
        }

        this.owner = owner;
        this.ordinal = ordinal;
        historyIds = string.Join("', '", ids);
    }

    protected sealed override void Up(MigrationBuilder migrationBuilder) => Apply(migrationBuilder, forward: true);

    protected sealed override void Down(MigrationBuilder migrationBuilder) => Apply(migrationBuilder, forward: false);

    internal static bool IsValidId(string id) =>
        id is { Length: >= 16 and <= 150 } &&
        id[14] == '_' && char.IsAsciiLetter(id[15]) && id[^1] != ' ' &&
        DateTime.TryParseExact(id.AsSpan(0, 14), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
        !id.AsSpan(15).ContainsAnyExcept(NameCharacters);

    private void Apply(MigrationBuilder builder, bool forward)
    {
        if (builder.ActiveProvider != "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            throw new InvalidOperationException($"The migration for {owner} requires the Npgsql provider.");
        }

        var before = forward ? ordinal - 1 : ordinal;
        var after = forward ? ordinal : ordinal - 1;
        var current = ReadStatement(before, "check");
        var transition = ReadStatement(ordinal, forward ? "up" : "down");
        var target = ReadStatement(after, "check");

        builder.Sql(HistoryGuard(before), suppressTransaction: false);
        builder.Sql(current, suppressTransaction: false);
        builder.Sql(transition, suppressTransaction: false);
        builder.Sql(target, suppressTransaction: false);
    }

    private string ReadStatement(int prefix, string action) => ReadStatement(owner, prefix, action);

    internal static string ReadStatement(string owner, int prefix, string action)
    {
        var name = string.Create(CultureInfo.InvariantCulture, $"Schema.{owner}.{prefix:D2}.{action}.sql");
        return Statements.GetOrAdd(name, static (resource, context) =>
        {
            using var stream = typeof(PostgresTransition).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Missing PostgreSQL resource for {context}.");
            using var reader = new StreamReader(stream, StrictUtf8, detectEncodingFromByteOrderMarks: false);
            string sql;
            try
            {
                sql = reader.ReadToEnd();
            }
            catch (DecoderFallbackException)
            {
                throw new InvalidOperationException($"Invalid PostgreSQL resource encoding for {context}.");
            }

            // Npgsql wraps each command in a dollar-quoted block in idempotent scripts.
            if (string.IsNullOrWhiteSpace(sql) || sql.Contains('\0', StringComparison.Ordinal) ||
                sql.Contains("$EF$", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Invalid PostgreSQL resource for {context}.");
            }

            return sql;
        }, owner);
    }

    // A second history outside the search path is still evidence of ambiguous routing.
    internal const string OtherHistory = """
        EXISTS (
            SELECT FROM pg_catalog.pg_class
            WHERE relname = '__EFMigrationsHistory'
              AND relnamespace <> 'public'::pg_catalog.regnamespace
        )
        """;

    // The provider writes two non-null strings to a permanent public table. A
    // matching name alone does not establish uniqueness, visibility or safety.
    internal const string ValidHistory = """
        EXISTS (
            SELECT FROM pg_catalog.pg_class AS c
            WHERE c.oid = pg_catalog.to_regclass('public."__EFMigrationsHistory"')
              AND c.relkind = 'r' AND c.relpersistence = 'p' AND pg_catalog.pg_table_is_visible(c.oid)
              AND NOT c.relrowsecurity AND NOT c.relforcerowsecurity AND NOT c.relhasrules
              AND NOT c.relispartition
              AND NOT EXISTS (SELECT FROM pg_catalog.pg_inherits h
                              WHERE h.inhrelid = c.oid OR h.inhparent = c.oid)
              AND NOT EXISTS (SELECT FROM pg_catalog.pg_trigger t
                              WHERE t.tgrelid = c.oid AND NOT t.tgisinternal)
              AND NOT EXISTS (SELECT FROM pg_catalog.pg_constraint k
                              WHERE k.contype = 'f' AND k.confrelid = c.oid)
              AND 2 = (SELECT pg_catalog.count(*) FROM pg_catalog.pg_attribute a
                       WHERE a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped)
              AND 2 = (SELECT pg_catalog.count(*) FROM pg_catalog.pg_attribute a
                       JOIN pg_catalog.pg_type t ON t.oid = a.atttypid
                       WHERE a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
                         AND a.attnotnull AND NOT a.atthasdef AND a.attidentity = '' AND a.attgenerated = ''
                         AND a.atttypid = 'pg_catalog.varchar'::pg_catalog.regtype
                         AND a.attcollation = t.typcollation
                         AND ((a.attname = 'MigrationId' AND a.atttypmod = 154)
                           OR (a.attname = 'ProductVersion' AND a.atttypmod = 36)))
              AND EXISTS (SELECT FROM pg_catalog.pg_index i
                          JOIN pg_catalog.pg_attribute a ON a.attrelid = i.indrelid AND i.indkey[0] = a.attnum
                          JOIN pg_catalog.pg_constraint k ON k.conindid = i.indexrelid AND k.conrelid = i.indrelid
                          WHERE i.indrelid = c.oid AND i.indisprimary AND i.indisunique
                            AND k.contype = 'p' AND k.convalidated AND k.conenforced
                            AND k.conname = 'PK___EFMigrationsHistory'
                            AND i.indnkeyatts = 1 AND i.indisvalid AND i.indislive AND i.indisready
                            AND i.indimmediate AND a.attname = 'MigrationId')
        )
        """;

    // The history table is shared. Compare only this owner's exact IDs and count each
    // separately so a hole cannot be masked by a later or duplicate row.
    private string HistoryGuard(int prefix) => string.Create(CultureInfo.InvariantCulture, $"""
        DO $gs_history$
        BEGIN
            IF {OtherHistory} OR NOT {ValidHistory} THEN
                RAISE EXCEPTION 'Invalid history target for {owner}.';
            END IF;

            IF EXISTS (
                SELECT 1
                FROM pg_catalog.unnest(ARRAY['{historyIds}']) WITH ORDINALITY AS expected(id, step)
                LEFT JOIN public."__EFMigrationsHistory" AS h
                    ON h."MigrationId" COLLATE pg_catalog."C" = expected.id
                GROUP BY expected.step
                HAVING pg_catalog.count(h."MigrationId") <> CASE WHEN expected.step <= {prefix} THEN 1 ELSE 0 END
            ) THEN
                RAISE EXCEPTION 'Inconsistent history for {owner}.';
            END IF;
        END
        $gs_history$;
        """);
}
