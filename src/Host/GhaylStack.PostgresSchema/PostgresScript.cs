using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GhaylStack.PostgresSchema;

/// <summary>
/// Exports a conditional provider script for a complete owner upgrade or an empty-system downgrade.
/// The operator must stop on the first SQL error and fence concurrent DDL and writers.
/// </summary>
public static class PostgresScript
{
    private static readonly string[] Registered = typeof(PostgresTransition).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(PostgresTransition)) && !t.IsAbstract)
        .Select(t => t.GetCustomAttribute<MigrationAttribute>()!.Id)
        .Order(StringComparer.Ordinal).ToArray();

    public static string Export(DbContext database, bool reverse = false)
    {
        ArgumentNullException.ThrowIfNull(database);
        var assembly = database.GetService<IMigrationsAssembly>();
        var owner = database.GetType().Name;
        if (database.Database.ProviderName != "Npgsql.EntityFrameworkCore.PostgreSQL" ||
            assembly.Assembly != typeof(PostgresTransition).Assembly || database.Database.HasPendingModelChanges() ||
            !owner.All(char.IsAsciiLetterOrDigit) || assembly.Migrations.Count == 0 ||
            assembly.Migrations.Values.Any(t => !t.IsSubclassOf(typeof(PostgresTransition))))
        {
            throw new InvalidOperationException("The provider, registered migrations and current model must agree.");
        }

        var ids = assembly.Migrations.Keys.Order(StringComparer.Ordinal).ToArray();
        var provider = database.GetService<IMigrator>();
        string script = provider.GenerateScript(reverse ? ids[^1] : "0", reverse ? "0" : ids[^1],
            MigrationsSqlGenerationOptions.Idempotent);
        return Preflight(owner, ids, reverse) + script;
    }

    private static string Literals(string[] ids)
    {
        if (ids.Length == 0 || !ids.All(PostgresTransition.IsValidId) ||
            ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
        {
            throw new InvalidOperationException("Invalid PostgreSQL history declaration.");
        }

        return "ARRAY['" + string.Join("', '", ids) + "']::pg_catalog.text[]";
    }

    // EF omits every operation for an applied ID, including its shape assertions.
    // Inspect the actual starting prefix independently, before a single step can commit.
    private static string Preflight(string owner, string[] ids, bool reverse)
    {
        var sql = new StringBuilder($"""
            DO $gs_preflight$
            DECLARE
                expected CONSTANT text[] := {Literals(ids)};
                applied text[] := ARRAY[]::text[];
            BEGIN
                IF pg_catalog.current_setting('server_version_num')::int < 180000 OR
                   pg_catalog.current_schema() IS DISTINCT FROM 'public' OR
                   pg_catalog.to_regclass('"__EFMigrationsHistory"') IS DISTINCT FROM
                   pg_catalog.to_regclass('public."__EFMigrationsHistory"') THEN
                    RAISE EXCEPTION 'Unsupported PostgreSQL target or search path';
                END IF;
                IF {PostgresTransition.OtherHistory} THEN
                    RAISE EXCEPTION 'Ambiguous migration history';
                END IF;
                IF pg_catalog.to_regclass('public."__EFMigrationsHistory"') IS NOT NULL THEN
                    IF NOT {PostgresTransition.ValidHistory} THEN
                        RAISE EXCEPTION 'Invalid history target for {owner}.';
                    END IF;
                    IF EXISTS (
                        SELECT FROM public."__EFMigrationsHistory"
                        WHERE "MigrationId" COLLATE pg_catalog."C" <> ALL({Literals(Registered)})
                           OR "ProductVersion" !~ '[^[:space:]]'
                    ) THEN
                        RAISE EXCEPTION 'Unknown or malformed migration history';
                    END IF;
                    SELECT COALESCE(pg_catalog.array_agg("MigrationId"::text ORDER BY "MigrationId" COLLATE pg_catalog."C"),
                                    ARRAY[]::text[])
                      INTO applied
                      FROM public."__EFMigrationsHistory"
                     WHERE "MigrationId" COLLATE pg_catalog."C" = ANY(expected);
                    IF applied IS DISTINCT FROM expected[1:pg_catalog.cardinality(applied)] THEN
                        RAISE EXCEPTION 'Inconsistent history for {owner}.';
                    END IF;
                END IF;
                CASE pg_catalog.cardinality(applied)
            """);
        for (int prefix = 0; prefix <= ids.Length; prefix++)
        {
            sql.AppendLine().Append("        WHEN ").Append(prefix.ToString(CultureInfo.InvariantCulture)).AppendLine(" THEN");
            AddCheck(sql, PostgresTransition.ReadStatement(owner, prefix, "check"));
            if (!reverse && PostgresAdmission.ForwardGuard(owner, prefix) is { } admission)
            {
                AddCheck(sql, admission);
            }
        }

        sql.AppendLine("    END CASE;");
        if (reverse)
        {
            AddCheck(sql, PostgresAdmission.RequireEmptyOwner(owner));
        }
        sql.AppendLine("END;").AppendLine("$gs_preflight$;");
        return sql.ToString();
    }

    private static void AddCheck(StringBuilder sql, string check)
    {
        if (check.Contains("$gs_preflight$", StringComparison.Ordinal) ||
            check.Contains("$gs_nested$", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Invalid nested PostgreSQL statement.");
        }

        sql.Append("            EXECUTE $gs_nested$").Append(check).AppendLine("$gs_nested$;");
    }
}
